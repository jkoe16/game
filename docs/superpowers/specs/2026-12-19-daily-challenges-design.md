# Daily challenges (bonus XP)

## Why
Retention is the weakest area of the game: nothing gives a player a reason to come back tomorrow.
Three small missions a day, paid in bonus XP, give that reason with the smallest build, because XP
already drives levels and level-gated hat unlocks.

## Goals
- Every day (Korean time) every player sees the same 3 missions, picked from a pool of about 12.
- Progress counts only in online rounds, and only the server counts it (no client trust).
- Clearing a mission pays bonus XP once; clearing all 3 pays an extra bonus once.
- The player sees today's missions and progress on the menu, and a "mission cleared, +XP" moment on
  the results screen.

## Non-goals
- No new cosmetics, streaks or daily-only rewards (option B, deferred).
- Offline solo practice with bots does not count (it already pays no XP).
- No per-player random missions, rerolls or mission history.

## Anti-goals
- A client can raise its own progress or XP.
- A failed Firestore read wipes or resets a player's progress, or pays a bonus twice.
- The menu or results screen gets noisier for players who ignore missions.

## Constraints
- Unity 6 C# client and dedicated server share code (`unity/Assets/Scripts`). Firestore via the
  existing REST `FirestoreClient` (`GetDoc`, `SetFields` with updateMask, `Increment`).
- Only the server writes `stats/{uid}`; the client only reads it (existing security rules, unchanged).
- Guests (anonymous auth) have a uid and count like accounts. `dev:` uids and offline play never count.
- Protocol stays 102: new data rides as optional fields that old clients ignore.

## Approaches
- **A. `daily` map in `stats/{uid}` (chosen by the user).** `{ day, p: [3 ints], c: [3 bools] }`.
  Server reads it at join (it already reads `stats` there), keeps it in memory, saves it with
  `SetFields` after each round; bonus XP rides the existing `Increment`.
- B. Date-keyed counter fields (`d20261219_0`) with `Increment` only: atomic, no read, but fields
  pile up forever and double-bonus prevention is messier. Rejected.
- C. Client-tracked progress: forgeable and blocked by the rules. Rejected.

## Design (decided)
1. **Day key.** `"yyyy-MM-dd"` of UTC+9. One pure function shared by server and client.
2. **Mission pool and pick.** A static table of about 12 missions (id, Korean text, counter, target).
   Today's 3 are chosen deterministically from the day key (stable hash → 3 distinct indices), so
   server and client agree without sending the list.
3. **Counters per round**, from data the server already has: round played, win, top-3 rank, dives, times knocked down, longest flight, Party Show final
   reached, a specific mode won. Exact pool entries and targets are the builder's call within
   "finishable in about 15–30 minutes of play". (Builder call: no "distinct minigames today" mission —
   it needs state the fixed `{day, p, c}` shape cannot hold.)
4. **Server state.** `ServerPlayer` holds the loaded daily state plus a "known" flag. The flag is
   false when the join-time `stats` read failed (not 404); then nothing is counted or written for
   that player this session. If the stored `day` is not today, progress starts from zero.
5. **Round end.** For each counted player: add this round's counters to today's missions, mark newly
   reached targets, and save in **one Firestore write**: the `daily` map as an updated field plus the
   existing increments (matches, xp including the bonus, wins, plays) as transforms of the same commit,
   so progress and XP succeed or fail together. A day change during a session restarts from zero at
   the next round.
5b. **Transfers wait for the save (decided by the user).** Players move to another server process
   (Party Show stages, return to lobby) only after their round-end save has finished, waiting at most
   about 3 s; on timeout they move anyway (rare stale read accepted). This keeps the next server from
   reading old progress and paying a mission twice. Fully exact concurrency control (re-read +
   precondition, transactions) was considered and declined as too heavy for the reward size.
6. **Rewards.** 60 XP per mission, +120 XP when all 3 are done (builder may tune ±50%).
7. **Telling the client.** The player's own results row gets an optional `daily` field: the updated
   state plus which missions were just cleared and the bonus XP. The client updates its local copy
   of `stats` (as it already does with `AddXpLocally`) so the menu is right without a reload.
8. **Client UI.** Menu: a compact "오늘의 미션" panel with the 3 missions, progress (e.g. 2/3) and a
   check when done; hidden in offline-only play. Results screen: a short banner per cleared mission
   with its bonus XP.

## Left to the builder
Pool contents and targets, hash function, exact panel layout and banner timing, where the per-round
counters are gathered (reuse `RoundHighlights`-style tracking where it fits).

## Verification
- EditMode tests: day key around KST midnight, deterministic 3-distinct pick, progress add and
  target crossing, bonus paid once, failed read means no counting, day rollover resets.
- PlayMode: a server round with a counted player writes the expected `daily` and XP (with a fake or
  disabled Firestore where existing tests do so), and the results row carries `daily`.
- Existing suites stay green; web build screenshot of the menu panel and a results banner.
