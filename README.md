# 3D PARTY WORLD

PC·모바일 크로스플레이 3D 온라인 파티 게임 (**Unity 6** `6000.7.1f1`, 전용 서버 방식).

> 2026-12 부터 Unity 로 개발한다. Unity 프로젝트는 [`unity/`](unity) 폴더.
> 루트의 Godot 프로젝트(`project.godot`, `scripts/`, `scenes/` 등)는 이전 버전으로, 더 이상 고치지 않는다.

**웹에서 바로 해보기: https://game-28f1b.web.app**

**친구들과 플레이하기: [server/cloud/README.md](server/cloud/README.md)** (클라우드 서버 또는 내 PC가 서버)

## 새 컴퓨터에서 시작
```powershell
git clone https://github.com/jkoe16/game.git; cd game
powershell -ExecutionPolicy Bypass -File tools\setup_windows.ps1   # Unity Hub·에디터·WebGL/Linux 서버 모듈 자동 설치
```
그다음 Unity Hub 에서 로그인(Personal 라이선스) → **Projects → Add → `game\unity` 폴더**.

## 빠른 시작
1. Unity Hub 에서 `unity` 프로젝트 열기 (처음엔 임포트에 몇 분 걸림)
2. `Assets/Scenes/Main.unity` 열고 ▶ Play → 메뉴에서 연습 모드 / 미니게임 / 로컬 서버 열고 접속
3. Firebase 설정은 `config/firebase.cfg` 에서 자동으로 `Assets/Resources/firebase.json` 으로 동기화됨 (메뉴 **PartyWorld → Sync Firebase Config**)

## 빌드 (Unity 메뉴 **PartyWorld**)
| 메뉴 | 결과 |
|---|---|
| Build WebGL | `unity/Builds/WebGL` — 휴대폰에서 보기: `node unity/Tools/serve-webgl.mjs` |
| Build Windows (server + client) | `unity/Builds/Windows/PartyWorld.exe` |
| Build Linux Server | `unity/Builds/LinuxServer/PartyWorldServer.x86_64` — 온라인 서버 배포용 ([unity/Dockerfile](unity/Dockerfile) 참고) |

`unity/Builds` 는 저장소에 올리지 않는다. 서버 빌드는 GitHub Release 로 올리고 Docker 이미지가 내려받는다.

## 캐릭터 모델 (Blender)
몸·배·머리·손·발 메시는 스크립트로 만든다 (리그·애니메이션은 `CharacterRig.cs` 코드 그대로):
```powershell
& "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe" --background --factory-startup --python tools\blender\make_character.py
```
→ `unity/Assets/Resources/Characters/Malangi.fbx` (+ 손으로 다듬을 `tools/blender/out/Malangi.blend`). 확인: PlayMode `CharacterModelPlayTests`.

## 테스트
Unity 에디터 → **Window → General → Test Runner** (EditMode 46개 · PlayMode 50개).

명령줄 (에디터를 닫은 상태에서):
```powershell
$U = "C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe"
& $U -batchmode -projectPath unity -runTests -testPlatform EditMode -testResults editmode.xml -logFile -
& $U -batchmode -projectPath unity -runTests -testPlatform PlayMode -testResults playmode.xml -logFile -
```
부하 테스트 (평소에는 건너뜀, 약 5분): `-testPlatform PlayMode -testFilter PartyWorld.Tests.LoadPlayTests` → 로그의 `[LOAD]` 줄 (틱 시간·CPU·보내는 양)

게이트웨이 API 테스트 (Unity 불필요, Node.js): `node tests/integration/gateway_api_test.js`

## 프로젝트 구조 (`unity/Assets`)
| 폴더 | 내용 |
|---|---|
| `Scripts/Player` | 이동·점프·캐릭터 리그 (`MovementMath` 는 서버·클라이언트 공용) |
| `Scripts/Net` | WebSocket 서버/클라이언트, 메시지 코덱, 게이트웨이 API, 서버 깨우기 |
| `Scripts/Game` | 부트스트랩·메뉴, 게임 서버/클라이언트, 오프라인 연습, 봇, HUD, 설정 |
| `Scripts/Modes` · `Scripts/Maps` | 로비 광장 + 미니게임 5종 규칙과 맵 |
| `Scripts/Auth` | Firebase 로그인·Firestore·서버 토큰 검증 |
| `Scripts/UI` · `Scripts/Sound` | 메뉴·터치 조작·UI 스타일, 합성 효과음 |
| `Editor/ProjectTools.cs` | PartyWorld 메뉴 (씬 생성·빌드·Firebase 설정 동기화) |
| `Tests/EditMode` · `Tests/PlayMode` | 단위·플레이 테스트 |

## 문서
| 문서 | 내용 |
|---|---|
| [GDD](docs/GDD.md) | 게임 디자인 |
| [TECHNICAL_DESIGN](docs/TECHNICAL_DESIGN.md) | 기술 구조, 게임 모드 인터페이스 |
| [NETWORK_ARCHITECTURE](docs/NETWORK_ARCHITECTURE.md) | 전용 서버, 예측/보정, 보안 |
| [DATABASE_SCHEMA](docs/DATABASE_SCHEMA.md) | 데이터 설계 |
| [BUILD_GUIDE](docs/BUILD_GUIDE.md) · [TEST_PLAN](docs/TEST_PLAN.md) | 이전 Godot 버전 기준 (Unity 기준으로 갱신 필요) |

## 개발 로드맵 & 현재 상태
| Phase | 내용 | 상태 |
|---|---|---|
| 1 | 기획·설계 (GDD, 기술/네트워크/DB 설계) | ✅ 완료 |
| 2 | 캐릭터·이동·점프·애니메이션·3인칭 카메라 | 🟡 Blender 부위 메시로 교체 ✅ (`tools/blender/make_character.py`, 4.6k tris) / 모자·표정 메시 ⬜ |
| 3 | PC·모바일 입력 (가상 조이스틱, 터치 카메라, 반응형 UI) | 🟡 PC·웹 터치 완료 / 모바일 앱 빌드·실기기 ⬜ |
| 4 | 전용 서버 (서버 권한 이동·예측/보정·보간·재접속) | ✅ Unity 전용 서버 · 많은 인원 최적화 · 부하 테스트 |
| 5 | 3D 로비 (파티 쇼 광장, 방 코드, 파티 호스트) | 🟡 쇼 무대 광장 · 포털 10개 |
| 6 | 미니게임 9종 (장애물 레이스·생존·레이싱·협동·보물 수집·색깔 발판·기억 타일·리본 뺏기·팀 공놀이) + 파티 쇼 (4라운드, 라운드마다 무작위, [GDD §7-1](docs/GDD.md)) | 🟡 규칙·맵·봇·쇼 / 아트·밸런스 ⬜ |
| 7 | 계정·성장 (Firebase Auth ✅ / Firestore 프로필 ✅, 경험치·아이템 ⬜) | 🟡 |
| 8 | 최적화·QA | 🟡 스냅샷 16비트 양자화 ✅ (프로토콜 103, 송신량 −26~31%) · 관심 영역 ✅ (추가로 −26~32%) / 델타 압축 ⬜ |
| 9 | 출시 (배포·빌드·모니터링) | 🟡 웹 · Unity 서버(Docker) 배포 / 모바일 ⬜ |
