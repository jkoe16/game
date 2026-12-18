# 넘어짐 연출 + 대소동 규칙 + 색깔 발판 시작 탈락 수정 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 맞고 넘어지는 장면을 웃기게 만들고, 판마다 고르는 이벤트에 4종(저중력·미끄러운 바닥·돌풍·대왕 머리)을 더하고, 타일 게임이 시작하자마자 밀려 떨어지는 문제를 고친다.

**Architecture:** 이벤트가 바꾸는 이동 값은 `GameMap`의 "이번 판 배율"에 담는다. 서버는 `GameMode`가 이벤트를 정할 때, 클라이언트는 `GameClient.ApplyModeState`가 `extra.event`를 받을 때 같은 함수(`ChaosRules.Apply`)로 켠다. `PlayerBody`는 `World`(맵)의 배율을 `MovementMath`에 넘겨 서버·예측이 같은 계산을 한다. 넘어짐 연출은 화면(`CharacterRig`·`PlayerVisual`)만 바꾼다.

**Tech Stack:** Unity 6000.7.1f1, C#, NUnit (EditMode/PlayMode), 소리는 `Synth` 코드 합성.

**Spec:** `docs/superpowers/specs/2026-12-18-chaos-moments-design.md`

## Global Constraints

- 서버 규칙이 바뀌므로 배포 순서: 서버 릴리스 → `unity/Dockerfile` ARG → main push → unity-port push → 웹. 프로토콜 번호(101)는 입력 형식이 안 바뀌면 그대로.
- 기존 이벤트 이름·문구는 바꾸지 않는다. 새 이벤트 이름: `저중력`, `미끄러운 바닥`, `돌풍`, `대왕 머리`.
- 제외: 색깔 발판·기억 타일·협동에는 `미끄러운 바닥`·`돌풍` 없음. 생존전(이미 자체 돌풍)에는 `돌풍` 없음. 광장은 이벤트 없음(지금과 같음).
- 파일·주석은 기존처럼 한국어. Unity 두 개 동시 실행 금지(8 GB RAM). 웹 빌드에 timeout 걸지 않는다.

## Review Focus

1. 판이 끝나거나 다음 판이 시작될 때 배율이 1로 돌아오는가 (저중력이 다음 판·광장으로 새지 않음) → Task 2 테스트 `ChaosResetsWhenTheRoundEnds`.
2. 늦게 들어온 사람·재접속한 사람도 같은 배율로 예측하는가 (상태 메시지로만 켜짐) → Task 2 테스트 `ClientTurnsChaosOnFromModeState`.
3. 돌풍이 서버와 화면에서 같은 틱·같은 방향인가 → Task 3 테스트 `GustIsTheSameOnServerAndClient`.
4. 넘어짐 연출이 관전·봇·원격 캐릭터에서도 깨지지 않는가 (`StunTime` 없는 원격은 `TargetStun`) → Task 5에서 원격 캐릭터 스크린샷 확인.
5. 대왕 머리에서 모자·이름표가 머리와 함께 커지거나 가려지지 않는가 → Task 4 스크린샷 확인.

---

### Task 1: 타일 게임 소개 시간에는 밀치기 금지 (색깔 발판 2초 탈락)

원인(확인됨): 판 시작 0.25–0.47초에 봇들이 서로 밀어 소개(Intro 2.5초) 중에 판 밖으로 날아감. 비-떨어짐 단계 탈락 7건 모두 1.3–1.6초 전 밀치기.

**Files:** Modify `Maps/GameMap.Dynamic.cs`, `Maps/TileFloorMap.cs`, `Modes/GameMode.cs` (`CanShove`), `Game/GameClient.cs` (`CanShove`). Test `Tests/PlayMode/NewMinigamePlayTests.cs`.

**Interfaces:** Produces `public virtual bool GameMap.ShoveOpen(int tick) => true;` — `TileFloorMap` 재정의: `CallAt(tick).Step != Step.Intro`.

- [ ] Step 1: 테스트 `TileGamesHaveNoShovingDuringTheIntro`: `Start("color_floor", 2, host)`, 두 사람 0.5m 거리 → `Assert.IsNull(m.Shove(1, yawToward2))`; `Step(m, 160)` 후 `Assert.IsNotNull(m.Shove(1, yawToward2))`.
- [ ] Step 2: 실행, 실패 확인 (첫 Assert).
- [ ] Step 3: `GameMode.CanShove`에 `&& Map.ShoveOpen(Tick)`, `GameClient.CanShove`에 `&& (_map == null || _map.ShoveOpen(Mathf.RoundToInt(_serverTickEst)))`.
- [ ] Step 4: NewMinigamePlayTests 통과. BalanceReport color_floor 6판: 소개 중 탈락 0.
- [ ] Step 5: Commit.

### Task 2: 저중력·미끄러운 바닥 (이동 배율)

**Files:** Create `Modes/ChaosRules.cs`. Modify `Player/MovementMath.cs`, `Player/PlayerBody.cs:97-99`, `Maps/GameMap.cs` (필드), `Modes/GameMode.cs` (`StartExtras`, 판 끝 `Event = ""` 자리, `EventText`, `EventPool`), 각 모드의 `EventPool` 재정의, `Game/GameClient.cs:452` (`ApplyModeState`). Test: `Tests/EditMode/MovementMathTests.cs`(있으면 거기, 없으면 새로), `Tests/PlayMode/NewMinigamePlayTests.cs`.

**Interfaces:**
- `public float GameMap.GravityScale = 1f, GameMap.GroundGrip = 1f; public bool GameMap.Gusts, GameMap.BigHeads;`
- `public static class ChaosRules { public const string LowGravity = "저중력", Slippery = "미끄러운 바닥", Gust = "돌풍", BigHead = "대왕 머리"; public static void Apply(GameMap map, string ev); }` — `ev` 가 ""나 다른 이벤트면 모두 기본값.
- `MovementMath.StepHorizontal(..., float delta, float grip = 1f)`: 땅 위 `AccelGround`·`DecelGround`·`DecelStop`에 grip 곱. `StepVertical(..., float delta, float gravityScale = 1f)`: `Gravity`·`MaxFallSpeed`에 곱.
- 값: 저중력 `GravityScale = 0.45f`, 미끄러운 바닥 `GroundGrip = 0.12f`.

- [ ] Step 1: 테스트 `LowGravityJumpsHigher` (같은 점프를 60틱, 최고 높이 비 > 1.8), `SlipperyFloorKeepsSliding` (키를 뗀 뒤 0.5초 이동 거리 > 1m, 기본은 < 0.1m), `ChaosResetsWhenTheRoundEnds` (저중력 판 → 결과 → 다음 대기에서 `Map.GravityScale == 1`), `ClientTurnsChaosOnFromModeState` (`extra.event = "저중력"` 상태를 `GameClient.ApplyModeState`에 넣으면 맵 배율 0.45, 빈 이벤트면 1).
- [ ] Step 2: 실행, 실패 확인.
- [ ] Step 3: 구현. `GameMode`는 이벤트를 정한 직후와 `Event = ""` 자리에서 `ChaosRules.Apply(Map, Event)`. `EventText`에 문구: 저중력 "중력이 약해져요! 붕붕 높이 뛰어요", 미끄러운 바닥 "바닥이 빙판처럼 미끄러워요!", 돌풍 "예고 뒤 센 바람이 불어요!", 대왕 머리 "모두 머리가 두 배!". 풀: 기본 풀에 4종 추가; 제외 규칙(Global Constraints)대로 각 재정의 수정, 생존전은 `돌풍` 뺀 재정의 추가.
- [ ] Step 4: EditMode·PlayMode 통과.
- [ ] Step 5: Commit.

### Task 3: 돌풍

**Files:** Modify `Maps/GameMap.Dynamic.cs` (`PreMove`), `Maps/GameMap.cs`(또는 새 `Maps/GameMap.Gust.cs`), 화면 예고는 `Game/GameHud.cs`. Test `NewMinigamePlayTests.cs`.

**Interfaces:** `public Vector3 GameMap.EventGustAt(int tick)` (Unity 좌표, m/s; 꺼져 있으면 zero). 시각표: `RoundStartTick` 기준 첫 돌풍 6초, 이후 7초마다; 앞 1.2초 예고, 1.5초 동안 7 m/s; 방향은 `new System.Random(RoundStartTick * 31 + k)` 로 각도. `public int GameMap.NextEventGustTick(int tick)` (예고용, 없으면 -1).

- [ ] Step 1: 테스트 `GustIsTheSameOnServerAndClient` (같은 `RoundStartTick`의 맵 둘이 0~1200틱 내내 같은 값), `GustPushesPlayers` (빈 바닥 몸이 돌풍 1.5초에 2m 넘게 밀림), `NoGustWhenOff`.
- [ ] Step 2: 실패 확인.
- [ ] Step 3: `PreMove`에서 `Gusts && !body.Frozen` 이면 `EventGustAt(tick) / 60f` 만큼 `Displace`. HUD: 예고 동안 화면 위에 바람 방향 화살표와 "돌풍!" 문구, `Sfx.Boost`(또는 새 `Sfx.Wind`) 한 번. 봇은 그대로 (BalanceReport로 확인).
- [ ] Step 4: 통과.
- [ ] Step 5: Commit.

### Task 4: 대왕 머리 (화면만)

**Files:** Modify `Player/CharacterRig.cs` (머리 크기), `Player/PlayerVisual.cs` (맵 배율 읽기). 

**Interfaces:** `public void CharacterRig.SetHeadScale(float s)` — `_parts[Head]` 를 s배, 모자도 머리 자식이면 함께. 이름표는 머리 크기만큼 위로.

- [ ] Step 1: EditMode 테스트 `HeadScaleScalesHatToo`: `CharacterRig.Build` 후 `SetHeadScale(2f)` → 머리·모자 월드 크기 2배.
- [ ] Step 2–4: 실패 → 구현 (`PlayerVisual.LateUpdate`에서 `GameMap` 현재 맵의 `BigHeads`면 2, 아니면 1로 부드럽게) → 통과.
- [ ] Step 5: Commit.

### Task 5: 넘어짐 연출

**Files:** Modify `Player/CharacterRig.cs` (`ApplyTumble` 근처), `Player/PlayerVisual.cs:130-150`, `Sound/Synth.cs` (`Sfx`에 `Yelp`, `Splat` 추가), `Game/Fx.cs` (기존 `Dust` 사용), `Game/Options.cs` + 설정 패널 (`화면 흔들림` 켬/끔), `Camera/ThirdPersonCamera.cs:82-87`.

**Interfaces:** `CharacterRig.OnKnocked()` (넘어짐 시작: 찌그러짐 펄스 + 별), `CharacterRig.OnLanded()` (넘어진 채 착지: 한 번 더 출렁, `Sfx.Splat`). `Options.CameraShake` (bool, 기본 true).

- [ ] Step 1: EditMode 테스트 `NewSfxAreAudible` (Synth.Make(Yelp/Splat) 길이 > 0, 최대 진폭 0.2–1), `ShakeOptionPersists`.
- [ ] Step 2–4: 실패 → 구현 → 통과. 연출 값: 찌그러짐 (1.25, 0.7, 1.25)→(0.85, 1.2, 0.85)→1, 0.35초; 별 3개 반지름 0.35, 초당 1.5바퀴, 넘어진 동안만; 날아가는 동안 0.08초마다 `Fx.Dust(pos, 2)`; 넘어짐 시작 `Sfx.Hit` + 0.05초 뒤 `Sfx.Yelp`; `ThirdPersonCamera.Shake`는 `Options.CameraShake`일 때만.
- [ ] Step 5: 웹 빌드 후 헤드리스 Chrome 스크린샷: 넘어진 원격 봇에 별이 보이는지, 대왕 머리 판 (Review Focus 4·5).
- [ ] Step 6: Commit.

### Task 6: 검증·릴리스

- [ ] EditMode·PlayMode 전체 통과, BalanceReport 9모드 × 6판 (판 길이 정상, 소개 중 탈락 0).
- [ ] Linux 서버 빌드 → 사용자 승인 → 릴리스 `unity-server-<hash>` → Dockerfile ARG → main push → 자산 200 확인 → unity-port push → Render healthz.
- [ ] WebGL 빌드 → 미리보기 채널 확인 → 사용자 승인 → 라이브 복제. `web-<hash>` 릴리스에 web.zip도 올려 새 워크플로가 쓸 수 있게.
