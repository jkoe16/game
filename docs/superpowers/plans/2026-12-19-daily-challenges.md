# Daily Challenges Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Three server-counted daily missions per day (KST) that pay bonus XP once, shown on the menu and on the results screen.

**Architecture:** A pure shared core (`DailyMissions`) holds the day key, the pool, today's pick and the progress math. The server loads `daily` from `stats/{uid}` at join, applies each round's counters in memory, attaches the update to the player's results row, and saves progress + XP in one Firestore commit through a small `IStatsStore` seam (fakeable in tests). Transfers to another server wait (≤3 s) for that save. The client reads `stats.daily` and the results row.

**Tech Stack:** Unity 6000.7.1f1 C# (client + dedicated server share `unity/Assets/Scripts`), Firestore REST, NUnit EditMode/PlayMode.

**Spec:** `docs/superpowers/specs/2026-12-19-daily-challenges-design.md`

## Global Constraints

- Day key = `yyyy-MM-dd` of UTC+9. Same 3 missions for everyone that day.
- Only the server writes `stats/{uid}`; `dev:` uids, offline host and the `lobby` mode never count.
- Reward: 60 XP per mission, +120 XP when all 3 are done; each paid once per day.
- Join-time `stats` read failed (not 404) → no counting and no `daily` write for that session.
- Progress and XP go in ONE commit (`daily` field + increments as transforms of the same write).
- Transfers wait for the player's pending round save, at most 3 s, then go anyway.
- Protocol stays 102; new data is optional JSON (`row["daily"]`).
- Test command (from `unity/`): `"$LOCALAPPDATA/Unity/bin/unity.exe" test "C:/Users/USER/projects/game/unity" --mode EditMode|PlayMode [--filter <regex>] --output <xml> --timeout 1200`; read totals from the xml. Never two Unity processes at once.
- No push or deploy inside this plan.

## Review Focus

1. Day rollover mid-session: stored `day` ≠ today → progress restarts at 0, no bonus for yesterday's cleared flags (test in Task 1).
2. A round that clears two missions at once and finishes all three → 60+60+120 in one update, and never again (test in Task 1).
3. Stored `daily` malformed (wrong lengths, missing fields, strings) → treated as empty, no exception (test in Task 1).
4. Save never completes (network hang) → transfer still happens after 3 s (test in Task 4).
5. Bot entries and players with failed reads in the same round → no rows get `daily`, no writes (test in Task 3).

---

### Task 1: Shared daily core

**Files:**
- Create: `unity/Assets/Scripts/Auth/DailyMissions.cs`
- Test: `unity/Assets/Tests/EditMode/DailyMissionsTests.cs`

**Interfaces (namespace `PartyWorld.Auth`):**
- `public struct RoundCounters { public string Mode; public bool Win, Top3, ShowFinal; public int Dives, Knocks; public float Flight; }`
- `public sealed class Mission { public string Id, Text; public int Target; public Func<RoundCounters, int> Count; }`
- `public sealed class DailyState { public string Day = ""; public int[] P = new int[3]; public bool[] C = new bool[3]; public Dictionary<string, object> ToMap(); public static DailyState FromMap(Dictionary<string, object> m); }` — map shape `{ "day": string, "p": [3 longs], "c": [3 bools] }`; anything malformed → empty state.
- `public sealed class DailyUpdate { public DailyState State; public List<int> JustCleared = new List<int>(); public int BonusXp; public Dictionary<string, object> ToRowMap(); }` — row map = state map + `"cleared": [indices]` + `"bonus_xp"`.
- `public static class DailyMissions`:
  - `public const int MissionXp = 60, AllDoneXp = 120;`
  - `public static readonly Mission[] Pool` — 12 entries, `Count` returns this round's contribution:
    `play3` 판 3번 (1/round, target 3) · `play5` 판 5번 (target 5) · `win1` 1번 우승 (Win) · `top3x2` 3위 안에 2번 (Top3, 2) · `dive10` 다이브 10번 (Dives, 10) · `knock5` 5번 넘어지기 (Knocks, 5) · `fly8` 한 번에 8m 날아가기 (Flight ≥ 8 → 1, target 1) · `race1` 장애물 레이스 완주 (Mode `obstacle_race` && Win) · `survive1` 최후의 생존자 버티기 (`survival` && Win) · `ball1` 팀 공놀이 이기기 (`team_ball` && Win) · `coins1` 보물 수집 1등 (`party` && Win) · `final1` 파티 쇼 결승 진출 (ShowFinal).
  - `public static string DayKey(DateTime utcNow)` — `utcNow.AddHours(9).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)`.
  - `public static int[] Today(string day)` — 3 distinct pool indices from a stable hash of `day` (FNV-1a over UTF-8, then pick without replacement); never `string.GetHashCode` (differs between runtimes).
  - `public static DailyUpdate Apply(DailyState stored, string today, RoundCounters round)` — copies the state (never mutates `stored`); if `stored.Day != today` start from zero with `Day = today`; for each of today's 3 missions not yet cleared add `Count(round)` capped at `Target`, set `C` and add to `JustCleared` when reached; `BonusXp = 60 × |JustCleared| + (all three now cleared and not before ? 120 : 0)`.

- [ ] **Step 1: Write failing tests** (names and assertions):
  - `DayKeyUsesKoreanMidnight`: `DayKey(new DateTime(2026,12,19,14,59,0,Utc)) == "2026-12-19"`, `…15,0,0 … == "2026-12-20"`.
  - `TodayIsThreeDistinctAndStable`: for 60 consecutive days: 3 indices, distinct, in range, same result twice; at least 8 distinct pool entries appear across the 60 days.
  - `ProgressAddsAndCaps`: today's missions forced via a day whose pick includes `play3` (find it in the test by scanning days); three `Apply` calls with a played round → `P == 3`, `C == true`, `JustCleared` contains it only on the third call.
  - `BonusPaidOnceIncludingAllDone`: a state with two missions already cleared, a round finishing the third → `BonusXp == 60 + 120`; applying again → `BonusXp == 0`.
  - `NewDayStartsFromZero`: stored `{day:"2026-12-18", p:[2,2,2], c:[true,true,true]}`, today `"2026-12-19"`, empty round → `Day == today`, all `P == 0`, `BonusXp == 0`.
  - `MalformedMapIsEmpty`: `FromMap(null)`, `{p:[1]}`, `{day:5, p:"x"}` → empty state, no exception; `ToMap` → `FromMap` round-trips a real state.
  - `ApplyDoesNotMutateStored`.
- [ ] **Step 2: Run** `--mode EditMode --filter DailyMissionsTests`. Expected: compile failure (types missing).
- [ ] **Step 3: Implement** `DailyMissions.cs` per Interfaces.
- [ ] **Step 4: Run** the filter. Expected: all pass.
- [ ] **Step 5: Commit** `feat(daily): shared mission pool, day key and progress math`.

### Task 2: One-commit round save

**Files:**
- Modify: `unity/Assets/Scripts/Auth/FirestoreClient.cs`
- Test: `unity/Assets/Tests/EditMode/AuthTests.cs` (add one test)

**Interfaces:**
- `public static string CommitBody(string docName, Dictionary<string, object> fields, Dictionary<string, long> increments, IEnumerable<string> serverTimeFields)` — the JSON for one `writes[0]` with `update.fields = EncodeFields(fields)`, `updateMask.fieldPaths = fields.Keys`, `updateTransforms` = increments + server times.
- `public Task<DocResult> UpdateAndIncrement(string path, Dictionary<string, object> fields, Dictionary<string, long> increments, IEnumerable<string> serverTimeFields = null)` — POSTs `CommitBody` to `documents:commit`. `Increment` becomes `UpdateAndIncrement(path, empty, …)` (same body as today).

- [ ] **Step 1: Failing test** `CommitCarriesFieldsAndIncrementsTogether`: body for fields `{daily: {day:"2026-12-19", p:[1,0,0], c:[false,false,false]}}` and increments `{xp:80, matches:1}` parses to one write whose `updateMask.fieldPaths == ["daily"]`, `update.fields.daily.mapValue` exists, and transforms contain `xp` increment `"80"` and `matches`.
- [ ] **Step 2: Run** `--mode EditMode --filter AuthTests`. Expected: compile failure.
- [ ] **Step 3: Implement**; keep `Increment`'s behaviour identical.
- [ ] **Step 4: Run** `AuthTests`. Expected: all pass (existing ones too).
- [ ] **Step 5: Commit** `feat(firestore): update fields and increments in one commit`.

### Task 3: Server counts and saves daily progress

**Files:**
- Create: `unity/Assets/Scripts/Game/StatsStore.cs`
- Modify: `unity/Assets/Scripts/Modes/RoundHighlights.cs`, `unity/Assets/Scripts/Modes/GameMode.cs`, `unity/Assets/Scripts/Game/GameServer.cs` (ServerPlayer, join read ~l.533, `OnRoundFinished` ~l.1101, `SetupData`)
- Test: `unity/Assets/Tests/PlayMode/DailyServerPlayTests.cs` (new)

**Interfaces:**
- `public interface IStatsStore { Task<DocResult> Read(string uid); Task<DocResult> SaveRound(string uid, Dictionary<string, object> fields, Dictionary<string, long> increments); }` and `FirestoreStatsStore : IStatsStore` (wraps `FirestoreClient`: `GetDoc("stats/"+uid)`, `UpdateAndIncrement("stats/"+uid, …, new[]{"lastMatch"})`).
- `GameServer`: `public IStatsStore Stats` (set by `SetupData`; tests assign a fake before start). The join read and round write go through it; profile reads stay on `_dataFs`. A server with only `Stats` set (no `_dataFs`) must still load and save stats.
- `ServerPlayer`: `public DailyState Daily; public bool DailyKnown; public Task PendingSave;`
- `RoundHighlights`: `public void Get(int peerId, out int knocks, out int dives, out float farthest)` (zeros when unseen).
- `GameMode`: `public RoundCounters CountersFor(int peerId, Dictionary<string, object> row)` — Mode = `ModeId`, Win/rank from the row, Top3 = rank ≤ 3, ShowFinal = `Show != null && Show.Final` (the player played the final), highlights from `_highlights`. `EndRound` must not reset `_highlights` before `RoundFinished` fires (check order; today `Reset` is at round start, l.569).
- `OnRoundFinished`: for each row whose player is counted (real uid, not `dev:`, not bot, `DailyKnown`, mode ≠ `lobby`): `DailyUpdate u = DailyMissions.Apply(sp.Daily, DayKey(UtcNow), CountersFor(...))`; `sp.Daily = u.State`; `row["daily"] = u.ToRowMap()`; xp increment += `u.BonusXp`. All of this happens before the first `await` and before `BroadcastModeState()` so clients see `daily`. Then one `Stats.SaveRound` per player with `fields = { "daily": u.State.ToMap() }` (empty fields when not counted) and the existing increments; store the task in `sp.PendingSave`.
- Join: `stats.Ok` → `Daily = DailyState.FromMap(MiniJson.Obj(stats.Data, "daily"))`, `DailyKnown = true`; 404 → empty, known; other failure → unknown.

- [ ] **Step 1: Failing PlayMode tests** with a `FakeStatsStore` (records `SaveRound` calls, `Read` returns a configured doc or failure, optional delay):
  - `RoundSavesDailyAndBonusInOneWrite`: start a server the way existing server PlayMode tests do (see `PartyHostPlayTests` / `ModePlayTests` helpers) with a fake store and a real-looking uid via the dev verifier path (or the test hook those tests use); force today's pick to include `play3` by setting the stored state so two of three are one round from done; finish one round → exactly one `SaveRound` for that uid, its `fields["daily"]` has today's day and updated `p`, its `xp` increment equals round xp + bonus, and the broadcast results row for that player has `daily.cleared` and `bonus_xp`.
  - `FailedReadMeansNoDaily`: fake `Read` returns status 500 → round finishes, `SaveRound` called with no `daily` field and xp without bonus; row has no `daily`.
  - `BotsAndDevUidsAreNotCounted`: bots in the round → no `daily` on their rows, no save for them.
- [ ] **Step 2: Run** `--mode PlayMode --filter DailyServerPlayTests`. Expected: compile failure (no `IStatsStore`).
- [ ] **Step 3: Implement** per Interfaces. If the dev auth path gives `dev:` uids only, add an internal test hook on `GameServer` to accept a fixed uid (document it; not reachable from the network).
- [ ] **Step 4: Run** the filter, then `--filter "ModePlayTests|PartyHostPlayTests|ShowPlayTests"`. Expected: all pass.
- [ ] **Step 5: Commit** `feat(daily): server counts missions and saves progress with XP in one write`.

### Task 4: Transfers wait for the save

**Files:**
- Modify: `unity/Assets/Scripts/Game/GameServer.cs` (`TransferPlayer`, `TransferGroup`)
- Test: `unity/Assets/Tests/PlayMode/DailyServerPlayTests.cs`

**Interfaces:**
- `const float SaveWaitSeconds = 3f;` Transfers of a player whose `PendingSave` is not completed are deferred until it completes or 3 s pass; `TransferGroup` waits for the slowest member (bounded by the same 3 s) and keeps its group-lead order. Count `transfer_waited` / `transfer_wait_timeout`.

- [ ] **Step 1: Failing tests:**
  - `TransferWaitsForPendingSave`: fake save completes after 1 s; call `TransferPlayer` right after the round → no transfer message before the save completes, one after.
  - `TransferGoesAfterTimeout`: fake save never completes → transfer message sent after ~3 s (assert between 2.8 and 4 s).
- [ ] **Step 2: Run** filter. Expected: FAIL (transfer sent immediately).
- [ ] **Step 3: Implement** (a coroutine or async wait on the main thread; the server already runs on Unity's main loop).
- [ ] **Step 4: Run** `DailyServerPlayTests` + `ShowPlayTests`. Expected: pass.
- [ ] **Step 5: Commit** `feat(daily): transfers wait for the round save (max 3 s)`.

### Task 5: Client — menu panel and results banner

**Files:**
- Modify: `unity/Assets/Scripts/Auth/PlayerData.cs`, `unity/Assets/Scripts/Game/Bootstrap.Menu.cs`, `unity/Assets/Scripts/UI/MenuLayout.cs` (where the menu rects live), `unity/Assets/Scripts/Game/GameHud.cs` (`OnResults`)
- Test: `unity/Assets/Tests/EditMode/DailyMissionsTests.cs` (client parts), `unity/Assets/Tests/EditMode/MenuLayoutTests.cs`

**Interfaces:**
- `PlayerData`: `public DailyState Daily => DailyState.FromMap(MiniJson.Obj(Stats, "daily"));` and `public void ApplyDailyLocally(Dictionary<string, object> rowDaily)` (stores the state part into `Stats["daily"]`).
- `public static List<(string text, int p, int target, bool done)> DailyMissions.View(DailyState s, string today)` — today's 3 with progress (0 when `s.Day != today`).
- `MenuLayout`: a `Daily` rect that does not overlap the existing menu rects at the sizes `MenuLayoutTests` already checks.
- Menu: "오늘의 미션" panel listing `View(...)` as `text  p/target` with a check when done; shown only when signed in (account or guest), hidden for "로그인 없이 혼자 놀기".
- `GameHud.OnResults`: when my row has `daily` with `cleared`, show one banner per cleared mission `미션 완료! <text> +60XP` (and `오늘의 미션 모두 완료! +120XP`), call `ApplyDailyLocally`, and add `bonus_xp` to the existing local XP update (the row's `xp` does not include it).

- [ ] **Step 1: Failing tests:** `ViewShowsTodayWithProgress` (state for today → its p; stale day → zeros), `ApplyDailyLocallyUpdatesStats`, and in `MenuLayoutTests` `DailyPanelDoesNotOverlap` for the sizes already listed there.
- [ ] **Step 2: Run** `--mode EditMode --filter "DailyMissionsTests|MenuLayoutTests"`. Expected: compile failure.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter. Expected: pass.
- [ ] **Step 5: Commit** `feat(daily): menu missions panel and results banner`.

### Task 6: Full verification

- [ ] **Step 1:** Full suites `--mode EditMode` and `--mode PlayMode`. Expected: 0 failed (baseline: EditMode 101, PlayMode 120 passed / 37 skipped, plus new tests).
- [ ] **Step 2:** Linux server build (`unity run unity -- -buildTarget Linux64 -standaloneBuildSubtarget Server -executeMethod PartyWorld.EditorTools.ProjectTools.BuildLinuxServer`) and local WebGL build; revert the two build-touched files.
- [ ] **Step 3:** Local web check: menu panel visible after guest-free path is not possible (offline hides it) → screenshot the panel via an existing signed-in session only if the user allows; otherwise verify by PlayMode/EditMode tests and a layout screenshot from a play test.
- [ ] **Step 4:** Report; ask before push, server release and live deploy (server change: needs the full server deploy chain).
