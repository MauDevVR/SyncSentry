[English](README.md) | [Español](README.es.md) | [日本語](README.ja.md) | [Français](README.fr.md) | 한국어 | [简体中文](README.zh.md)

# SyncSentry

**SyncSentry** (`dev.maudevvr.syncsentry`)는 Roslyn 구문 분석을 사용해 UdonSharp 네트워킹 및 동기화 버그를 탐지하고 설명하며 안전하게 자동 수정하는 MIT 라이선스 오픈 소스 VRChat UPM/VPM 패키지입니다. 월드 내 실시간 진단 모니터와 바로 사용할 수 있는 동기화 템플릿도 함께 제공합니다.

**Unity 2022.3.22f1** (PC 및 Android/Quest) 환경의 **VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`)**용으로 제작되었습니다.

---

## 주요 기능

- **Roslyn AST 분석기 (DLL 충돌 없음):** `com.vrchat.worlds`에 포함된 Roslyn 컴파일러 어셈블리(`Editor` 전용)를 재사용하여 스크립트 상속, `[UdonSynced]`, `[UdonBehaviourSyncMode]`, `[FieldChangeCallback]`(`nameof(...)` 포함)을 해석합니다.
- **7가지 네트워크 및 씬 규칙 (`SS001`–`SS007`):** 소유권 확인/이전 누락, `RequestSerialization()` 호출 누락, `OnDeserialization()` 미처리, `Update`/`LateUpdate`/`FixedUpdate` 내 무제한 네트워크 전송, `Continuous` 모드의 미지원 타입(배열/문자열), 잘못된 `SendCustomNetworkEvent` 대상, 코드와 씬 `SyncMethod` 간 불일치를 탐지합니다.
- **롤백 지원 안전한 AST 자동 수정:**
  - 파일을 수정하기 전에 항상 통합 diff 미리보기(`DiffConfirmDialog`)를 표시합니다.
  - 수정 전 백업을 `Library/SyncSentry/Backups`에 저장하며 원클릭 복원을 제공합니다.
  - 매 수정 후 C# 컴파일과 `UdonSharpCompilerV1.CompileSync`를 모두 검증하고 **컴파일 실패 시 자동으로 롤백**합니다.
- **에디터 창 (`Tools > SyncSentry`):** 6개 언어(`EN`/`ES`/`JA`/`FR`/`KO`/`ZH`) 반응형 UI, 규칙(`SS001`–`SS006`)·심각도·검색어 필터링, 씬 Sync Budget(`Continuous` ~200 B 제한) 확인 및 `SS007` 원클릭 수정, 비차단 빌드 전 검사(`SyncSentryPreBuildCheck`), 안전 항목 일괄 자동 수정, JSON / Markdown 리포트 내보내기 지원.
- **월드 내 모니터 (`SyncSentryMonitor`):** 현재 소유자, 마지막 동기화 시각 및 시퀀스, 전송 바이트, 직렬화 실패 횟수, `Networking.IsClogged` 혼잡 상태, 수신 지연(`ms`), 최근 5개 이벤트 기록을 표시하는 월드 공간 패널.
- **4가지 동기화 템플릿 (`GameObject > SyncSentry`):** `SyncedButton`, `SyncedDoor`, `SyncedScoreboard`, `SyncedTurnSystem` — 모두 `Manual` 동기화 방식이며 SyncSentry 경고가 없고 프리팹이 기본 포함됩니다.

---

## 요구 사항

- Unity `2022.3.22f1` (VRChat 권장 버전)
- VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`, UdonSharp 포함)

---

## 설치 방법

### 방법 A — VRChat Creator Companion (VPM)
1. **VRChat Creator Companion > Settings > Packages > Add Repository**를 엽니다.
2. 아래 저장소 URL을 추가합니다:
   ```text
   https://maudevvr.github.io/SyncSentry/index.json
   ```
3. 월드 프로젝트에서 **Manage Project**를 열고 **SyncSentry**(`dev.maudevvr.syncsentry`)를 추가합니다.

### 방법 B — Unity Package Manager (Git URL)
1. Unity에서 **Window > Package Manager > `+` > Add package from git URL...**을 엽니다.
2. 다음을 입력합니다:
   ```text
   https://github.com/MauDevVR/SyncSentry.git
   ```

---

## 빠른 시작

1. Unity에서 **`Tools > SyncSentry`**를 엽니다.
2. **분석(Analyze)**을 클릭하여 `Assets/` 내 모든 UdonSharp 스크립트를 스캔합니다.
3. 규칙(`SS001`–`SS006`), 심각도(`Info`, `Warning`, `Error`) 또는 검색어로 필터링합니다.
4. 탐지된 각 항목에 대해:
   - 통합 diff 미리보기를 확인한 뒤 **수정(Fix)**을 눌러 개별 적용합니다.
   - 또는 **안전한 수정 모두 적용**으로 `Safe` 등급 항목만 일괄 수정합니다(모든 파일은 백업 및 컴파일 검증 수행).
5. **JSON 내보내기** / **Markdown 내보내기**로 리포트를 저장하거나 백업 탭에서 이전 상태를 복원합니다.

---

## 규칙 참조 (`SS001`–`SS007`)

| 규칙 | 심각도 | 자동 수정 안전성 | 탐지 내용 | AST 자동 수정 변환 |
| :--- | :--- | :--- | :--- | :--- |
| **`SS001`** | Warning | `RequiresApproval` *(프레임 루프/모호한 흐름은 `Manual`)* | `Networking.IsOwner` 확인이나 `Networking.SetOwner` 호출 없이 `[UdonSynced]` 변수를 변경함. 소유자가 아닌 클라이언트의 변경은 원격에서 조용히 덮어씌워집니다. | 쓰기 전에 `if (!Networking.IsOwner(gameObject)) { Networking.SetOwner(Networking.LocalPlayer, gameObject); }` 삽입 (Master 또는 Pickup 소지자만 소유해야 하는 경우 적용하지 마세요). |
| **`SS002`** | Warning *(Manual)* / Info *(Any)* | `Safe` *(Manual 모드)* / `RequiresApproval` *(Any)* / `Manual` *(루프/모호한 흐름)* | `BehaviourSyncMode.Manual`(또는 암묵적 `Any`)에서 `[UdonSynced]` 필드를 수정하고 `RequestSerialization()`을 호출하지 않음. | 동기화 쓰기 뒤와 변경 상태가 남은 조기 `return` 경로 앞에 `RequestSerialization();` 삽입. |
| **`SS003`** | Warning | `RequiresApproval` *(식 본문 `=>` `OnDeserialization`은 `Manual`)* | `[UdonSynced]` 필드를 선언했으나 `OnDeserialization()`(또는 `[FieldChangeCallback]`)에서 읽어 적용하지 않아 늦게 입장한 플레이어와 원격 화면이 갱신되지 않음. | 기존 시각 업데이트 헬퍼를 호출하거나 `ApplySyncedState()`를 생성하여 `OnDeserialization()`을 생성/업데이트. |
| **`SS004`** | Warning | `RequiresApproval` *(모호한 흐름은 `Manual`)* | 타이머/간격 또는 값 변경 가드 없이 `Update`, `LateUpdate`, `FixedUpdate` 내부에서 `RequestSerialization()`이나 `SendCustomNetworkEvent(...)`를 호출함. | 최소 `0.2s` 간격 스로틀링(`Time.time >= _syncSentryNextSendTime`) 적용. |
| **`SS005`** | Error *(배열)* / Warning *(문자열)* | `RequiresApproval` *(상속 시 `Manual`)* | `BehaviourSyncMode.Continuous`(약 200 B 제한, 배열 미지원)에서 `[UdonSynced]` 배열이나 무거운 `string`/`VRCUrl` 필드를 사용함. | `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]`를 `BehaviourSyncMode.Manual`로 변경. |
| **`SS006`** | Error | `Safe` *(자체 비공개 메서드)* / `Manual` *(없음 / `_` 시작)* | `SendCustomNetworkEvent(...)`가 `private`, 존재하지 않는 메서드 또는 `_`로 시작하는 메서드를 가리킴(VRChat에서 조용히 무시됨). | 자체 비공개 대상 메서드를 `public`으로 승격. |
| **`SS007`** | Warning | `씬` 탭 원클릭 수정 | C#의 `[UdonBehaviourSyncMode]`와 씬/프리팹 `UdonBehaviour`에 설정된 `SyncMethod` 간 충돌. | Undo를 지원하며 씬/프리팹의 `SyncMethod`를 C# 속성에 맞게 업데이트. |

또한 **씬(Scene)** 탭에서 오브젝트별 `[UdonSynced]` 바이트 예산(`Continuous` ~`200 B` 제한)을 추정하고, 에디터 UI는 **6개 언어**(`EN`, `ES`, `JA`, `FR`, `KO`, `ZH`)를 지원하며, `SyncSentryMonitor`는 최근 **5개** 소유권/송수신 이벤트를 기록하고, `SyncSentryPreBuildCheck`는 빌드 전 비차단 요약을 출력합니다.

> **팁:** `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]`가 지정된 스크립트는 VRChat이 연속 변수를 자동 직렬화하므로 `SS002`가 발생하지 않습니다.

---

## 특정 경고 억제하기

의도된 패턴인 경우(예: 소유권을 넘기지 않아야 하는 Master 전용 오브젝트) 표준 C# 한 줄 주석으로 규칙을 억제할 수 있습니다:

```csharp
// syncsentry-disable-next-line SS001 -- 인스턴스 Master만 이 필드를 수정할 수 있음
_masterScore++;

_counter++; // syncsentry-disable-line SS002 -- 일괄 호출자가 직렬화함

// syncsentry-disable SS003
// ... 여러 줄에 걸친 사용자 정의 처리 ...
// syncsentry-restore SS003
```

공백 또는 쉼표로 구분해 여러 규칙 ID(또는 `ALL`)를 지정할 수 있으며 `--` 뒤에 선택적으로 사유를 적을 수 있습니다.

---

## 월드 모니터 및 동기화 템플릿

**`GameObject > SyncSentry`** 메뉴를 통해 씬에 프리팹을 생성할 수 있습니다:

- **`SyncSentry Monitor`** (`Runtime/Monitor/SyncSentryMonitor.prefab`): 대상 오브젝트 소유자(`[Local]`, `[Master]`), 마지막 동기화 시각 및 시퀀스, 최근 및 누적 전송 바이트, 직렬화 실패 수, `Networking.IsClogged` 혼잡 이벤트, 수신 지연(`ms`), 최근 5개 이벤트 기록을 표시합니다. `monitoredTarget`으로 감시 대상을 지정할 수 있습니다.
- **`SyncedButton`** (`Runtime/Templates/SyncedButton.prefab`): 누른 횟수 카운터와 월드 텍스트를 포함한 동기화 ON/OFF 버튼.
- **`SyncedDoor`** (`Runtime/Templates/SyncedDoor.prefab`): 부드러운 회전, 콜라이더 토글 및 `OnDeserialization` / `Start`에서 Late Joiner 즉시 스냅을 지원하는 동기화 문.
- **`SyncedScoreboard`** (`Runtime/Templates/SyncedScoreboard.prefab`): 마지막 득점자를 표시하는 Team A / Team B 동기화 점수판.
- **`SyncedTurnSystem`** (`Runtime/Templates/SyncedTurnSystem.prefab`): 현재 턴 소유자가 나가더라도 `OnPlayerLeft`를 자동 처리해 멈추지 않는 턴 시스템.

모든 런타임 템플릿은 **PC**와 **Android / Meta Quest**에서 동일하게 동작합니다.

---

## Example World 샘플

**Window > Package Manager > SyncSentry > Samples**에서 **Example World** (`Samples~/ExampleWorld`)의 **Import**를 클릭하세요.
포함 내용:
- `ExampleWorld.unity`: `SyncSentryMonitor`와 4가지 동기화 템플릿이 서로 연결된 예제 씬.
- `BrokenDemoScripts/` (`DemoSS001`–`DemoSS004`): `Tools > SyncSentry`에서 탐지, diff 미리보기 및 자동 수정을 테스트할 수 있는 데모 스크립트.

---

## 정적 분석의 한계 및 실제 멀티플레이어 테스트

Roslyn 구문 분석은 구조적 동기화 버그를 조기에 잡아내지만, **정적 분석이 다중 클라이언트 런타임 테스트를 대체할 수는 없습니다**.

### SyncSentry 정적 분석이 검증하지 *않는* 항목
- **어셈블리 간 시맨틱 바인딩 (`MSBuildWorkspace`):** 전체 외부 Unity MSBuild 프로젝트를 컴파일하지 않고 `Assets/` 내 C# 구문 트리와 스크립트 상속을 기준으로 분석하므로 `SetProgramVariable("name", val)` 같은 동적 호출이나 비타입 `UdonBehaviour` 참조 간의 문자열 기반 `SendCustomEvent` 체인은 추적하지 않습니다.
- **Inspector 전용 동기화 재정의:** `[UdonBehaviourSyncMode(...)]`가 없는 클래스는 `Any` 모드로 간주됩니다. 프리팹/씬 Inspector에서만 `None`이나 `Continuous`로 변경된 경우 코드 속성 기준으로 보수적으로 처리합니다(씬 탭의 `SS007`에서 확인 가능).
- **게임 디자인 권한:** SyncSentry는 `SetOwner` 누락(`SS001`)을 탐지하지만, *아무* 플레이어나 소유권을 가져가도 되는지 아니면 Master / 소지자 / 심판만 가져야 하는지는 제작자만 판단할 수 있습니다.

### 실제 멀티플레이어 (`Build & Test`)에서 반드시 테스트해야 할 항목
- **Late Joiner 동기화:** Client 1이 버튼, 문, 점수판을 조작한 후 Client 2로 입장하여 상태가 일치하는지 확인합니다.
- **동시 소유권 경합:** 2명 이상의 클라이언트가 같은 오브젝트와 동시에 상호작용합니다.
- **네트워크 혼잡 및 패킷 손실:** `SyncSentryMonitor`에서 `Networking.IsClogged`, 직렬화 실패, 수신 지연(`ms`)을 관찰합니다.
- **소유자 연결 해제 / Master 위임:** 소유권이나 현재 턴을 가진 상태에서 Client 1이 인스턴스를 퇴장합니다.
- **Android / Quest 빌드:** PC 네트워킹 검증 후 반드시 Quest 빌드 및 기기 테스트를 진행하세요.

2~3명의 클라이언트로 진행하는 단계별 **Build & Test** 체크리스트는 [Docs/TestingGuide.md](Docs/TestingGuide.md)(영문)를 참고하세요(동일한 체크리스트가 에디터 UI 내에서 한국어로 제공됩니다).

---

## 지원 및 기여

문제가 발생하거나 질문 또는 기능 제안이 있다면 편하게 연락해 주세요:
- Discord 메시지: **`.mauwii.`**
- 또는 GitHub에서 직접 [Issue](https://github.com/MauDevVR/SyncSentry/issues) / [Pull Request](https://github.com/MauDevVR/SyncSentry/pulls)를 열어 주세요.

---

## 라이선스

MIT License — Copyright (c) 2026 [MauDevVR](https://github.com/MauDevVR). 자세한 내용은 [LICENSE](LICENSE)를 참조하세요.
