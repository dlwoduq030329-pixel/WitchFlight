# CLAUDE.md — WitchFlight

이 문서는 프로젝트 파일을 직접 확인해 작성했다. 코드·설정에서 확인되지 않은 내용은 **[미확인]** 으로 표시했다. 미확인 항목은 사실로 가정하지 말고, 필요하면 사용자에게 묻는다.

## 1. 프로젝트 개요

- 제품명: **Witch's Flight**, 회사명: **Team Meow** (`ProjectSettings/ProjectSettings.asset`)
- 빗자루를 탄 마녀들이 하늘에서 마법으로 싸우는 3D 온라인 대전 게임이다.
- 기본 대전 규칙(코드 기준):
  - 중앙 깃발을 누적해서 오래 보유한 팀이 라운드를 이긴다.
  - 동률이면 연장전을 하고, 2승하면 경기가 끝난다 (`BattleManager`, `BattleFlag`).
  - 사망하면 일정 시간 뒤 같은 진영에서 부활한다. 기본값은 사망 후 2초에 외형 제거, 7초에 부활이다.
- 지원 모드 (`Assets/Script/BattleMatchRules.cs`의 `BattleMatchMode`):
  - 팀전: 1vs1~5vs5와 각각의 BOT 모드
  - 레이드: 거대 먀오녀 토벌(`GiantMeowRaid`)
  - 데스매치: 20명
  - 그 밖에 랜덤 2vs2(4명), 훈련장(1명)
  - `Race = 20`은 직렬화 호환용으로만 남아 있다. `Normalize()`가 2vs2로 바꾸므로 실행되지 않는다.
- 빌드 씬 (`ProjectSettings/EditorBuildSettings.asset` 순서):
  1. `Scenes/Main.unity`: 로그인, 로비, 방
  2. `Scenes/Battle.unity`
  3. `BattleLog.unity`
  4. `Scenes/MagicPick.unity`
  5. `Scenes/GiantMeowRaid.unity`
  6. `Scenes/MagicBalanceLab.unity`
  7. `Scenes/BOTPARRYPOSSABLITY.unity`
  8. `Scenes/battlenight/Battle_Night.unity`
- 전투 맵은 `NetworkGameManager`에서 Battle과 Battle_Night 중 방장 쪽이 무작위로 고른다.

## 2. Unity 버전 및 사용 기술

| 항목 | 내용 | 근거 |
|---|---|---|
| Unity | **6000.0.77f1** | `ProjectSettings/ProjectVersion.txt` |
| 렌더 파이프라인 | URP 17.0.4 (`PC_Renderer`, `Mobile_Renderer`). 커스텀 Renderer Feature가 있다 | `Packages/manifest.json`, `Assets/Script/Camera/*Feature.cs` |
| 네트워크 | **Photon Fusion**: `NetworkRunner`, `NetworkBehaviour`, `[Networked]`, RPC, `TickTimer` | `Assets/Photon/Fusion` |
| 음성 | Photon Voice (Fusion 연동) | `TeamVoiceChat.cs`, `Assets/Photon/PhotonVoice` |
| 백엔드 | **뒤끝(BACKND)** `BackEnd` SDK. 테이블 `LoginPlayerData` | `Assets/Script/login/DatabaseManager.cs`, `Assets/TheBackend` |
| 입력 | Input System 1.19 + 구 Input Manager (`activeInputHandler: 2`, 둘 다 사용) | `ProjectSettings.asset` |
| 캐릭터 렌더·물리 | lilToon, Poiyomi, EZSoftBone(머리·치마·모자), Unity Toon Shader | `Assets/` |
| 기타 | DOTween(Pro), TextMeshPro, Newtonsoft Json, LitJson(뒤끝), AI Navigation, Timeline, Recorder, FBX Exporter | `manifest.json`, `Assets/Plugins` |
| 외부 연동 | Google Sheets API, Google Apps Script 웹앱 | `Assets/Script/login/GoogleSpreadSheet.cs`, `LinkSpreadSheet.cs` |

- 게임 코드에는 asmdef가 없다. 그래서 `Assets/Script`는 기본 `Assembly-CSharp`로 컴파일된다.
- 게임 코드에서는 `namespace`를 쓰지 않는다.
- **[미확인]** 타깃 플랫폼과 배포 빌드 설정. `Mobile_Renderer`가 있지만 모바일 출시 여부는 코드로 확인할 수 없다.
- **[미확인]** Fusion의 Topology와 Tick Rate. `NetworkProjectConfig.fusion`의 실제 값은 이번에 검토하지 않았다. 코드상으로는 `runner.IsServer` 호스트 판정을 사용한다.

## 3. 주요 시스템과 스크립트 구조

직접 작성한 게임 코드는 대부분 `Assets/Script`(하위: `Camera/`, `login/`, `vibe/`, `CharactorCamera/`)와 `Assets/UI/Scripts`에 있다. 에디터 도구는 `Assets/Editor`에 있다. `Assets/Photon`, `Assets/Plugins`, `Assets/EZSoftBone-master`, `Assets/SUIMONO - WATER SYSTEM 2`, `Assets/TextMesh Pro`, 각종 VFX·사운드 팩 폴더는 **서드파티**다.

### 3.1 partial 클래스 구조
큰 클래스는 `클래스명.기능.cs` partial 파일로 나뉘어 있다. 새 기능도 이 패턴을 따른다.
- `Player.cs`(약 3100줄) + `Player.*.cs` 약 30개: 비행, 대시, 패링, 기본 공격, 각 마법, 퍽, 아이템, 봇 AI(`BotNavigation`, `BotEvasion`, `BotParry`, `BotTactics`, `MatchBot`)
- `PlayerData.cs` + `PlayerData.*.cs`: 퍽, 칭호, 미션, 데스매치, 로비 채팅, 음성, 봇
- `NetworkGameManager.cs` + `.DeathMatch`, `.DeathMatchMigration`, `.MatchBots`, `.Robby`
- `BattleManager`(`vibe/`), `BattleFlag`, `BattleHud`, `BattlePerkUI`, `BattleRoundUI`, `BattleIntroPresentation`, `MagicProjectile`, `GiantMeowBoss`, `DatabaseManager`, `LoginManager`, `linkuserinfo`, `CameraFollow` 등

### 3.2 핵심 흐름
- **데이터 흐름**: 뒤끝 DB(`DatabaseManager.PlayerSetting`) → `DataConfig`(로컬) → `PlayerData`(네트워크, 씬 전환과 부활 사이에도 유지) → `Player` / `PlayerEquipment`
- **매칭과 세션**: `NetworkGameManager`(싱글턴, `INetworkRunnerCallbacks`)가 맡는다.
  - 코드 방, 랜덤, 훈련장, 데스매치 생성과 참가
  - 입력 수집(`OnInput`)
  - 씬 전환과 Player 스폰
- **입력**: `NetworkInputData`(`NetworkButtons` + 조준·록온 정보)를 호스트가 판정한다. 버튼 정의는 `PlayerInputButton` enum에 있다.
- **전투 진행**:
  - `BattleManager`(MonoBehaviour)가 스폰과 부활을 처리한다.
  - `BattleFlag`(NetworkBehaviour)가 `BattleStartPhase`(대기 → 인트로 → 카운트다운 → 전투 → 라운드 결과 등), 깃발, 라운드, 연장전 상태를 네트워크로 동기화한다.
- **마법**:
  - `MagicType` enum(`PlayerData.cs`)에 18종이 있다. 값은 명시적 ID이며 저장 데이터와 호환되도록 고정돼 있다.
  - 투사체·소환·필드 등은 `MagicProjectile` partial 파일들이 처리한다. 수치는 `MagicStatTable`에 있다.
- **밸런스 데이터**: `Assets/Resources/*.asset`의 ScriptableObject들이다. `MagicStatTable`, `EquipmentStatTable`, `PerkStatTable`, `BasicAttackSettings`, `MapBoundaryTable`, `BattleAudioTable` 등이 있고, 다수가 `Default` 정적 접근자로 Resources에서 로드된다.
- **메타 시스템**:
  - 칭호(`TitleCatalog`, `TitleProgression`), 미션(`MissionCatalog`, `MissionProgression`), 출석(`Attendance*`)
  - 상점: 이모트, 보이스, 색상 팔레트(`DatabaseManager.*` partial)
  - 고양이 동료(`Cat*`), 아이템(`ItemCatalog`, `ItemInventory`)
- **연출과 카메라**: `Script/Camera/*`
  - 마우스 조준 비행(`CameraFollow`), 후방 위협 카메라
  - 속도감 연출(`SpeedCameraEffects`, `PeripheralSpeedBlurFeature`)
  - 밝기 보정(`DisplayCalibration*`)
- **텔레메트리**: `BattleMovement*`, `MagicPick*`, `BotParryTelemetry`. Inspector 체크(`collectMovementLogs`, `collectMagicPickLogs`)를 켜야 수집한다.

### 3.3 참고 문서 (루트)
`BATTLE_IMPLEMENTATION.md`, `BATTLE_START_FLOW.md`, `UI_CONNECTIONS.md`, `CURRENCY_ITEMS_SETUP.md`, `TITLE_SYSTEM_SETUP.md`, `MAP_BOUNDARY_SETUP.md`, `MAGIC_PICK_LOG_SETUP.md`, `BATTLE_MOVEMENT_LOG_SETUP.md`, `TEAM_MODES_MERGE_CHECKPOINT.txt`

일부 문서는 현재 코드보다 오래됐다. 예를 들어 `BATTLE_IMPLEMENTATION.md`는 "랜덤 1대1"이라고 쓰지만 현재 코드는 랜덤 2vs2다. **문서와 코드가 다르면 코드가 기준**이다.

## 4. 코드 수정 시 지켜야 할 규칙

1. **기존 변수명, 클래스명, 구조를 존중한다.** 오타나 비표준 이름도 다른 코드와 씬·프리팹 직렬화가 참조하므로 임의로 바꾸지 않는다. 예:
   - `Robby`(=Lobby), `CharactorCamera`
   - `enemyLockOn`, `hpfollow`, `linkuserinfo`, `LonginLink`
   - `startGame()`, `playerprofile`, `BOTPARRYPOSSABLITY`
2. **요청하지 않은 시스템은 수정하지 않는다.** 리팩터링, 이름 정리, 포맷 변경, "겸사겸사" 개선도 하지 않는다. 필요해 보이면 제안만 하고 사용자 승인을 받는다.
3. **직렬화 호환을 지킨다.**
   - `[SerializeField]` 필드 이름을 바꿔야 하면 `[FormerlySerializedAs]`를 붙인다(기존 코드도 이렇게 한다).
   - enum의 기존 숫자 값(`MagicType`, `BattleMatchMode`, `BroomType` 등)은 바꾸거나 재사용하지 않는다. 새 값은 사용하지 않은 번호로 추가한다.
4. **네트워크 규칙을 따른다.**
   - 게임 상태 변경은 State Authority(호스트)에서만 한다.
   - 클라이언트 요청은 기존 패턴인 `[Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]`를 쓴다.
   - 동기화가 필요한 값은 `[Networked]` 속성으로 두고, 타이머는 `TickTimer`를 쓴다.
   - 클라이언트마다 독립 코루틴으로 게임 진행을 결정하지 않는다(`BATTLE_START_FLOW.md` 원칙).
   - `[Networked]` 필드를 추가하면 Fusion weaving과 네트워크 대역폭에 영향이 있으므로 보고에 명시한다.
5. **새 기능은 partial 파일로 분리한다.** 거대 파일(`Player.cs`, `BattleHud.cs`, `NetworkGameManager.cs`)에 계속 덧붙이지 않는다.
6. **수치는 ScriptableObject나 Inspector 필드로 둔다.** 밸런스 값을 코드에 하드코딩하지 않는다. Inspector 툴팁은 기존처럼 한글로 쓴다.
7. **서드파티 폴더는 수정하지 않는다.** Photon, Plugins, EZSoftBone, SUIMONO, TextMesh Pro, 에셋 팩 등이다. Unity 패키지 원본도 수정하지 않는다(`BATTLE_IMPLEMENTATION.md`에 같은 원칙이 있다).
8. **씬(`.unity`), 프리팹, 폰트 SDF 에셋은 직접 편집하지 않는다.** 꼭 필요하면 범위를 사용자에게 먼저 알린다. YAML 병합 충돌이 잦은 파일이다.
9. **새 `.cs` 파일을 만들면 `.meta`가 필요하다.** Unity가 생성하게 두거나, 32자리 hex GUID로 만든다. `Tests/UnityScriptMetaRegression.ps1`이 이를 검사한다.
10. **비밀정보를 새로 하드코딩하지 않는다.** API 키, 토큰, 계정 정보가 해당한다. 기존 `LinkSpreadSheet.cs`에 Google API 키가 커밋돼 있으니 이 패턴을 따라 하지 않는다.
11. **커밋, 푸시, 브랜치 전환, 머지는 사용자가 요청할 때만 한다.** 작업 브랜치는 팀원별(`Leejaeyeop`, `Yunseo`, `eunseo`)이고 `main`이 기본 브랜치다.

## 5. 작업 전 확인해야 할 사항

- `git status`로 커밋되지 않은 변경을 확인한다. 사용자의 기존 변경(특히 씬, 폰트 SDF 에셋)을 덮어쓰거나 되돌리지 않는다.
- 현재 브랜치를 확인한다(`git branch --show-current`).
- 수정할 클래스의 **모든 partial 파일**을 찾는다(예: `Player.*.cs`). 대상 멤버가 다른 partial이나 다른 클래스에서 쓰이는지 Grep으로 확인한다.
- 대상 기능에 루트 문서(3.3절)가 있으면 읽는다. 다만 코드와 다르면 코드가 기준이다.
- `Tests/`에서 관련 회귀 테스트를 찾는다(`*Regression.ps1`, 파일명이 기능명과 대응). 수정 전에 한 번 실행해 기존 상태를 기록한다.
- 이미 실패하는 테스트가 있다: `TeamMatchRegression.ps1`, `BattleAwardsRegression.ps1`. 2026-11-10 체크포인트 문서 기준이며, **[미확인]** 현재도 실패하는지는 다시 실행해야 안다.
- 씬·프리팹·Inspector 연결이 필요한 작업인지 판단한다. 필요하면 코드만으로 끝나지 않는다는 점을 사용자에게 알린다.

## 6. 작업 후 검증 및 보고 방식

### 검증
- **회귀 테스트**: 관련 `Tests/*.ps1`을 프로젝트 루트에서 Windows PowerShell로 실행한다. 스크립트가 스스로 루트로 이동한다.

  ```powershell
  powershell -ExecutionPolicy Bypass -File Tests/<Name>Regression.ps1
  ```

  - 대부분의 테스트는 `Assets/Script`의 소스를 읽는다. 그다음 Unity/Fusion 스텁과 함께 `Add-Type`으로 컴파일해 동작을 검증한다.
  - 일부는 소스 문자열 패턴만 검사한다. 그래서 코드 구조나 이름을 바꾸면 테스트가 깨질 수 있다. 이것도 이름을 함부로 바꾸지 말아야 하는 이유다.
  - `.py` 테스트와 `HomingManeuverDiagnostics.ps1`(Unity `-batchmode` 실행)도 있다.
- 새 `.cs`를 추가했다면 `Tests/UnityScriptMetaRegression.ps1`을 실행한다.
- `git diff --check`로 공백 오류를 확인한다.
- **[미확인]** Unity 에디터 전체 컴파일과 Fusion weaving의 CLI 검증 절차. 문서화된 표준 명령이 없다. Unity 에디터 실행 경로도 확인되지 않았다.
- 실제 멀티플레이 접속과 화면 배치는 에디터나 빌드에서 직접 플레이해야 확인할 수 있다. 이런 항목은 자동으로 검증할 수 없다.

### 보고 형식
작업이 끝나면 다음을 한국어로 보고한다.
1. **변경 파일 목록**과 파일별 변경 요약
2. **실행한 검증**: 명령, 통과/실패 수, 실패 출력의 핵심
3. **검증하지 못한 것**: Unity 컴파일, weaving, 실제 네트워크 플레이, 씬 UI 연결 등
4. **사용자가 Unity에서 해야 할 작업**: Inspector 연결, 씬 저장, 에셋 재생성 등
5. **의도적으로 건드리지 않은 것**과 기존부터 있던 문제(새로 만든 문제와 구분)
6. 커밋하지 않았다면 그 사실

테스트가 실패하면 실패했다고 그대로 쓴다. 검증하지 않은 것을 "완료"로 표현하지 않는다.

## 7. 확인되지 않은 사항 모음

- 타깃 플랫폼과 출시 빌드 설정
- Fusion `NetworkProjectConfig`의 세부 값(Tick Rate 등)
- 뒤끝 콘솔의 테이블 스키마와 서버 쪽 설정(클라이언트 코드만 확인함)
- 저장소의 공개 여부. 커밋된 Google API 키가 노출됐는지 판단하는 데 필요하다
- 현재 회귀 테스트 전체의 통과 상태(이번 분석에서는 실행하지 않음)
- Unity 에디터 기반 표준 빌드·검증 파이프라인(CI 설정 파일 없음)
- `Backups/`, `Captures/`, `output/`, `outputs/`, `tmp/` 폴더가 git에 추적되는 이유
