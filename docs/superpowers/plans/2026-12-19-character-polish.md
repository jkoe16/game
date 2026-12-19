# Character Polish Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the procedural sphere character read as a finished cartoon character: toon shading, an expressive face, follow-through motion, new clips and a win pose on the results screen.

**Architecture:** All work is client-side visuals in `CharacterRig` (built from spheres, code keyframe clips). Pure logic (face choice, springs, lean, winners) lives in small static classes with EditMode tests; the rig only reads them. The toon look is two new properties on the existing `PartyWorld/Soft` shader, so the SRP batcher and draw-call count are unchanged.

**Tech Stack:** Unity 6000.7.1f1, URP, C#, NUnit (EditMode/PlayMode), IL2CPP WebGL.

**Spec:** `docs/superpowers/specs/2026-12-19-character-polish-design.md`

## Global Constraints

- No imported model, rig, Animator or new asset; everything stays code-built.
- No netcode, protocol (stays 102) or gameplay change.
- Stay an original chibi animal with floating hands/feet; never a bean body (Fall Guys look).
- No extra draw call per sphere: new face pieces are inactive unless their state shows; no outline mesh.
- All 12 hats (`CharacterRig.Hats`) stay attached to the head, including under `SetHeadScale(2f)`.
- Test command (from `C:/Users/USER/projects/game/unity`): `"$LOCALAPPDATA/Unity/bin/unity.exe" test "C:/Users/USER/projects/game/unity" --mode EditMode|PlayMode [--filter <regex>] --output <xml> --timeout 1200`. Never two Unity processes at once.
- After any build, `git checkout -- unity/Assets/Settings/UniversalRenderPipelineGlobalSettings.asset unity/Data/Plugins/lib_burst_generated.wasm`.
- No push or deploy inside this plan; those need the user's approval afterwards.

## Review Focus

1. A remote player who is knocked while the results screen opens: win face must win over stunned faces (test in Task 2).
2. Low frame rate (dt 0.1 s on a slow phone): springs must not explode (test in Task 1).
3. Big-head event (`SetHeadScale(2f)`) plus hat spring: hat must scale and stay on the head (test in Task 4).
4. Emote or cheer while an idle fidget is running: the emote wins and the fidget stops (test in Task 5).
5. Results rows missing `win` or `peer_id` (old server, coop mode): no exception, nobody cheers wrongly (test in Task 6).

---

### Task 1: Spring and lean math

**Files:**
- Create: `unity/Assets/Scripts/Player/FollowThrough.cs`
- Test: `unity/Assets/Tests/EditMode/FollowThroughTests.cs`

**Interfaces:**
- Produces: `namespace PartyWorld.Player`
  - `public struct Spring { public float Value, Velocity; public void Step(float target, float stiffness, float damping, float dt); }` semi-implicit Euler; sub-steps so no step is longer than 1/60 s.
  - `public static class FollowThrough { public static Vector2 Lean(Vector3 localAccel, float degPerMps2, float maxDeg); }` returns (pitch, roll) in degrees: forward accel (+z) gives positive pitch (lean forward), +x accel gives negative roll; each clamped to ±maxDeg.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void SpringSettlesOnTarget() { var s = new Spring(); for (int i = 0; i < 120; i++) s.Step(1f, 120f, 14f, 1f / 60f); Assert.AreEqual(1f, s.Value, 0.01f); }
[Test] public void SpringOvershootsOnceWhenUnderdamped() { var s = new Spring(); float max = 0; for (int i = 0; i < 120; i++) { s.Step(1f, 120f, 8f, 1f / 60f); max = Mathf.Max(max, s.Value); } Assert.Greater(max, 1.02f); Assert.Less(max, 1.6f); }
[Test] public void SpringStaysStableAtTenFps() { var s = new Spring(); for (int i = 0; i < 50; i++) s.Step(1f, 300f, 20f, 0.1f); Assert.AreEqual(1f, s.Value, 0.05f); }
[Test] public void LeansForwardWhenSpeedingUpAndClamps() { Vector2 l = FollowThrough.Lean(new Vector3(0, 0, 10f), 1.5f, 12f); Assert.AreEqual(12f, l.x, 1e-4f); Assert.AreEqual(0f, l.y, 1e-4f); Assert.Less(FollowThrough.Lean(new Vector3(0, 0, -2f), 1.5f, 12f).x, 0f); }
[Test] public void RollsAgainstSidewaysAcceleration() { Assert.Less(FollowThrough.Lean(new Vector3(2f, 0, 0), 1.5f, 12f).y, 0f); }
```

- [ ] **Step 2: Run** `--mode EditMode --filter FollowThroughTests`. Expected: compile failure (types missing).
- [ ] **Step 3: Implement** `Spring` and `FollowThrough.Lean` as in Interfaces.
- [ ] **Step 4: Run** the same filter. Expected: 5/5 pass.
- [ ] **Step 5: Commit** `feat(character): spring and lean math for follow-through`.

### Task 2: Face state choice and face pieces

**Files:**
- Create: `unity/Assets/Scripts/Player/CharacterFace.cs`
- Modify: `unity/Assets/Scripts/Player/CharacterRig.cs` (`BuildModel`, `UpdateBlink`, `LateUpdate`, `OnKnocked`)
- Test: `unity/Assets/Tests/EditMode/CharacterFaceTests.cs`, `unity/Assets/Tests/PlayMode/CharacterPolishPlayTests.cs` (new)

**Interfaces:**
- Produces: `public enum FaceState { Normal, Running, Hit, Stunned, Win }`;
  `public static class CharacterFace { public const float HitSeconds = 0.35f; public const float RunRatio = 0.8f; public static FaceState Choose(bool winning, bool stunned, float sinceKnock, float speedRatio, bool grounded); }`
  Priority: winning → Win; stunned and sinceKnock < HitSeconds → Hit; stunned → Stunned; grounded and speedRatio ≥ RunRatio → Running; else Normal.
- Produces on the rig: `public FaceState Face { get; }` (state shown this frame); `public void SetWinning(bool on)` (only stores the flag here; Task 6 adds the cheer).

- [ ] **Step 1: Write failing EditMode tests** — one per priority row, plus `WinBeatsStunned` (`Choose(true, true, 0f, 0f, true) == Win`) and `RunningNeedsGround` (`Choose(false,false,9,1,false) == Normal`).
- [ ] **Step 2: Run** `--mode EditMode --filter CharacterFaceTests`. Expected: compile failure.
- [ ] **Step 3: Implement** `CharacterFace.Choose`.
- [ ] **Step 4: Run** the same filter. Expected: all pass.
- [ ] **Step 5: Write failing PlayMode test** `FaceShowsHitThenStunnedThenNormal` in `CharacterPolishPlayTests`: build a rig, `OnKnocked(); SetStunned(true)`, after 1 frame `rig.Face == Hit` and a child named `FaceHit` is active; after 0.5 s `Face == Stunned` and `FaceStunned` active, normal eyes inactive; `SetStunned(false)`, next frame `Face == Normal`, normal eyes active and both `FaceHit`/`FaceStunned` inactive. Also `SetWinning(true)` gives `FaceWin` active.
- [ ] **Step 6: Run** `--mode PlayMode --filter CharacterPolishPlayTests`. Expected: FAIL (no `Face`).
- [ ] **Step 7: Implement in the rig.** Build four inactive groups under the head: `FaceRun` (eyes squashed to a squint, y scale ~0.55, small flat mouth), `FaceHit` (bigger round eyes, "O" mouth ring of ~8 small spheres), `FaceStunned` (two crossed flattened spheres per eye), `FaceWin` (upside-down arcs of small spheres per eye and a wider smile). The current eyes + mouth become group `FaceNormal`; `FaceRun` reuses the normal eyes by scale, so only its mouth is a new group. Track `_sinceKnock` (reset in `OnKnocked`). Each `LateUpdate` call `CharacterFace.Choose` and toggle `SetActive` only when the state changes. Blink only runs for Normal and Running.
- [ ] **Step 8: Run** PlayMode filter. Expected: pass. Also run `--filter OfflinePracticePlayTests` (hat and head tests still pass).
- [ ] **Step 9: Commit** `feat(character): expressive face states`.

### Task 3: Toon look on the shared shader

**Files:**
- Modify: `unity/Assets/Resources/Shaders/PartySoft.shader` (properties, CBUFFER, `Frag`)
- Modify: `unity/Assets/Scripts/Player/CharacterRig.cs` (`Mat`)
- Test: `CharacterPolishPlayTests`

**Interfaces:**
- Produces: shader properties `_Toon` (0 = current soft ramp, 1 = two-step cel ramp) and `_Edge` (0..1 darkness of the view-angle edge). Defaults 0, so map materials look exactly as before. Both go in `UnityPerMaterial` so the SRP batcher still batches every material.

- [ ] **Step 1: Write failing PlayMode test** `CharacterUsesToonMapDoesNot`: every `MeshRenderer` under a built rig has `sharedMaterial.GetFloat("_Toon") == 1` and `_Edge > 0`; `GameMap.NewLit(Color.gray).GetFloat("_Toon") == 0`; the rig's total renderers that are active-in-hierarchy equals the count before this task (record the number from the current build in the test: count spheres in the normal face + body + hat for hat 0).
- [ ] **Step 2: Run** filter. Expected: FAIL (`_Toon` missing → GetFloat returns 0).
- [ ] **Step 3: Implement.** In `Frag`: `lit = lerp(lit, step(0.5h, lit) * 0.85h + 0.15h * step(0.15h, lit), _Toon)` style two bands (exact thresholds by eye); `edge = smoothstep(0.55h, 0.8h, 1.0h - saturate(dot(n, view))) * _Edge`; `col *= 1.0h - edge * 0.75h` before fog. In `Mat()` set `_Toon` 1 and `_Edge` ~0.55 (eye/mouth/shine materials: `_Edge` 0 so the face stays clean).
- [ ] **Step 4: Run** filter. Expected: pass.
- [ ] **Step 5: Commit** `feat(character): toon ramp and edge darkening`.

### Task 4: Follow-through (hat spring, body lean, head lag)

**Files:**
- Modify: `unity/Assets/Scripts/Player/CharacterRig.cs` (`BuildModel`/`BuildHat`, `UpdateMotion`, `LateUpdate`)
- Test: `CharacterPolishPlayTests`

**Interfaces:**
- Consumes: `Spring`, `FollowThrough.Lean` (Task 1).
- Produces: hat parts built under one new head child `HatPivot` (at the head's top, `G(0, 0.38, 0)`, parts offset back so world positions are unchanged). Rig fields `_hatPitch/_hatRoll` springs, `_lean` springs (pitch, roll), `_headYaw` spring.

- [ ] **Step 1: Write failing PlayMode tests.**
  - `HatsStayOnTheHeadWhileMoving`: for each of the 12 hats, build a rig, drive `UpdateMotion` with velocity ramping 0 → 6 m/s forward over 0.3 s then a stop, then `SetHeadScale(2f)`; every frame the `HatPivot` world position stays within 0.15 × head scale of the head's top point, and its tilt never exceeds 25°. Also assert that `HatPivot` exists and tilts at least 3° at some point (proves the spring runs).
  - `BodyLeansIntoAcceleration`: ramp forward speed; `Body` local pitch goes forward (sign check) within 0.2 s; after a sudden stop it tips back past 0, then settles to |pitch| < 1° within 1 s.
- [ ] **Step 2: Run** filter. Expected: FAIL (no `HatPivot`).
- [ ] **Step 3: Implement.** In `UpdateMotion` compute acceleration from the previous `_vel` (rig-local via `transform.InverseTransformDirection`). In `LateUpdate`, after the pose is applied and before `ApplyShove`: lean springs toward `FollowThrough.Lean(accel, …)` and add them to `Body` and `Rig` rotation; hat springs follow the negative of the lean plus a bounce on landing; head yaw spring lags the model's yaw change (`transform.eulerAngles.y` delta) by up to ~15°. Springs are skipped (reset to 0) while stunned or diving, so tumble/dive poses stay as they are.
- [ ] **Step 4: Run** filter plus `OfflinePracticePlayTests` (`HeadScaleScalesHatToo` takes `head.GetChild(last)`, now `HatPivot`; it still scales with the head). Expected: pass.
- [ ] **Step 5: Commit** `feat(character): hat bounce, body lean and head lag`.

### Task 5: New clips — cheer, idle fidgets, falling flail

**Files:**
- Modify: `unity/Assets/Scripts/Player/CharacterRig.cs` (`EnsureClips`, `LateUpdate`, `PlayEmote`)
- Test: `CharacterPolishPlayTests`

**Interfaces:**
- Produces: clips `cheer` (looping, ~1.2 s: hop, both hands up), `fidget_look` (~1.4 s: head turns left then right), `fidget_hop` (~0.8 s: small hop); `flail` (looping, arms windmilling above shoulder height). Constants `FidgetAfter = 4f` s, `FlailSpeed = 7f` m/s. `cheer` is not added to `EmoteClips` (network emote ids unchanged).

- [ ] **Step 1: Write failing PlayMode tests.**
  - `IdleFidgetAfterStandingStill`: rig standing still (`UpdateMotion(Vector3.zero, true, dt)` each frame); before 3.5 s head local rotation stays within 3° of the idle pose; between 4 s and 6.5 s the head yaw goes past 10° at least once.
  - `EmoteStopsFidget`: during a fidget, `PlayEmote("wave")`; next frames the fidget is gone (head yaw returns under 3° by the emote's end) and the wave hand rises.
  - `FlailWhenFallingFast`: airborne with vy = −10 for 0.5 s; both hands' local y above the head's local y at least once; with vy = −2 they stay below.
- [ ] **Step 2: Run** filter. Expected: FAIL.
- [ ] **Step 3: Implement.** Idle timer counts while grounded, speed ratio < 0.05, not stunned and no emote; at `FidgetAfter` start a random fidget one-shot and reset the timer to a random 4–7 s. `PlayEmote` and `SetWinning(true)` cancel a running fidget. In the air branch blend `flail` over `fall` by `InverseLerp(-4, -FlailSpeed, vy)`.
- [ ] **Step 4: Run** filter. Expected: pass.
- [ ] **Step 5: Commit** `feat(character): cheer, idle fidgets and falling flail`.

### Task 6: Winners cheer on the results screen

**Files:**
- Create: `unity/Assets/Scripts/Game/ResultPoses.cs`
- Modify: `unity/Assets/Scripts/Player/CharacterRig.cs` (`SetWinning` plays `cheer` in a loop while on), `unity/Assets/Scripts/Player/PlayerVisual.cs` (`public void SetWinning(bool on)` → rig), `unity/Assets/Scripts/Game/GameClient.cs` (`ApplyModeState`)
- Test: `unity/Assets/Tests/EditMode/ResultPosesTests.cs`, `CharacterPolishPlayTests`

**Interfaces:**
- Produces: `public static class ResultPoses { public static HashSet<long> Winners(Dictionary<string, object> modeState); }` — empty unless `phase == "results"` and `results` is a list; includes a row's `peer_id` only when `win` is `true` and `peer_id` is present.
- `GameClient.ApplyModeState`: compute `Winners(st)`; call `SetWinning(winners.Contains(id))` on `_localVisual` (id `MyId`) and on each `_remotes` visual whenever the winner set changes (entering, leaving results).

- [ ] **Step 1: Write failing EditMode tests:** `WinnersOnlyInResultsPhase` (phase `playing` → empty), `PicksRowsWithWinTrue`, `IgnoresRowsWithoutWinOrPeerId` (rows `{peer_id:2}` and `{win:true}` → empty, no exception), `EmptyWhenResultsMissing`.
- [ ] **Step 2: Run** `--mode EditMode --filter ResultPosesTests`. Expected: compile failure.
- [ ] **Step 3: Implement** `ResultPoses.Winners` with `MiniJson` helpers.
- [ ] **Step 4: Run.** Expected: pass.
- [ ] **Step 5: Write failing PlayMode test** `WinnerCheersAndShowsWinFace`: `SetWinning(true)` → within 0.3 s `Face == Win` and both hands rise above the head; still cheering after 3 s (loops); `SetWinning(false)` → back to idle within 0.5 s and `Face == Normal`. Also `SetWinning(true)` while stunned shows the win face.
- [ ] **Step 6: Run, see it fail; implement** the loop in the rig (`_winning` keeps re-starting `cheer` through the emote slot with no fade-out gap) and the `PlayerVisual` / `GameClient` wiring.
- [ ] **Step 7: Run** PlayMode filter. Expected: pass.
- [ ] **Step 8: Commit** `feat(character): winners cheer on the results screen`.

### Task 7: Full verification and look check

**Files:** none new (screenshots go to the scratchpad).

- [ ] **Step 1:** Full suites: `--mode EditMode` and `--mode PlayMode`. Expected: 0 failed (baseline before this plan: EditMode 85/85, PlayMode 109 passed / 37 skipped, plus the new tests).
- [ ] **Step 2:** Local WebGL build (`unity run unity -- -buildTarget WebGL -executeMethod PartyWorld.EditorTools.ProjectTools.BuildWebGL`, ~7 min), revert the two build-touched files, serve `unity/Builds/WebGL` with `npx http-server -p 8765`, open in Chrome.
- [ ] **Step 3:** Screenshots: menu character (toon + edge), offline practice running (lean, squint), knocked (hit → X eyes), results winner (cheer + win face), each of a few hats. Check by eye against the anti-goals: no bean look, hats on heads, frame rate similar to before (compare `Application.targetFrameRate` HUD/FPS if shown, else feel).
- [ ] **Step 4:** Tune constants by eye if needed, re-run the PlayMode filter, commit `polish(character): tune follow-through and toon values`.
- [ ] **Step 5:** Report to the user with screenshots; ask before any push or deploy.
