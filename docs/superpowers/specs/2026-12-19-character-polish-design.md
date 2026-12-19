# Character polish (keep the procedural sphere character)

## Why
Look is the weakest area of the game (self-assessment 5/10). The user chose to polish the
existing code-built character rather than replace it with an imported rigged model.

## Goals
- Reads as a finished cartoon character, not "spheres": clear silhouette, toon shading.
- The face tells the player what is happening (hit, stunned, running, winning).
- Motion has follow-through: things lag, bounce and lean instead of moving rigidly.
- A few new moments: win celebration, idle fidgets, arm flailing while falling.

## Non-goals
- No imported model, rig or Animator; no new asset licensing.
- No new gameplay, netcode or protocol change (all of this is client-side visuals).
- No new hats or cosmetics.

## Anti-goals (a failure even if it works)
- Looks like Fall Guys' bean characters (stay an original chibi animal with floating hands/feet).
- Noticeably slower in the web build with many players (no extra draw call per sphere).
- Any of the 12 existing hats break or float off the head.

## Approaches considered
- A. Polish the current procedural character (chosen by the user): no assets, light for the web,
  keeps the hats.
- B. Imported rigged mesh: bigger visual jump, but needs an asset (license, generic look), a
  heavier web build, and refitting all hats. Rejected by the user.

## Design (decided)
1. **Toon look, no extra draw calls.** A character variant of the PartySoft shader: two-step
   (cel) light ramp plus a dark edge from view angle (fresnel). On spheres this gives an
   outline-like rim without a second outline mesh per part. Only the character uses it.
2. **Expressive face.** Face states: normal, running (focused squint), hit (wide eyes, "O"
   mouth), stunned (X eyes), win (happy closed-arc eyes, big smile). Chosen by a small pure
   function from the rig's state, so it can be unit-tested.
3. **Follow-through.** Damped springs: hat and ears lag and bounce on the head; the body leans
   into acceleration and tilts back on stops; the head lags slightly behind the body turning.
4. **New animation clips** in the existing clip system: `cheer` (win), idle fidgets (look
   around, small hop) after standing still a few seconds, a stronger arm flail while falling
   fast.
5. **Win trigger.** On the results screen, winners play `cheer` and show the win face, for the
   local player and remote players, using results data the client already receives.

## Left to the builder
Exact colors, spring constants, timings and keyframes, tuned by eye in a play check.

## Verification
- Unit tests for the face-state choice and the spring math.
- Existing EditMode and PlayMode suites stay green.
- Screenshots from a web build: menu character, running, knocked down, results winner.
