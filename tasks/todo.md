# ManagerPC v2.2 최종 개발 작업 목록

[PRD](../PRD.md) · [제작 방향](plan.md) · [설계 원문](../managerpc_v2_2_brave_chrome.md)

**전체 구조 9개 → 공통 기능 14개 → 개별 기능 12개** 순서로 기존 35개를 진행한다. [구조 검증 현황](../docs/structure-status.md)과 [공통 기능 현황](../docs/common-progress.md)에 실기 검증과 자동 시험을 구분한다. [Windows 11 Education 설치 개선 6개](#education-install)는 별도 제안이다.

## 현재 진행 상황

- [구현과 자동 검증](../docs/common-progress.md) · [시험 패키지 실행 및 복구](../docs/installation.md) · [1번 PC 인수](../docs/acceptance/pc1.md) · [2번 PC 인수](../docs/acceptance/pc2.md)
- 체크 표시는 해당 자동 검증 범위를 통과한 항목이다. 대상 기기에서 하는 실험과 설치 검증은 직접 측정 전까지 열어 둔다. C01~C08 화면 코드가 들어 있어도 전체 현장 검증을 통과한 것은 아니다.
- B05·B07~B09 구현을 통합했다. B06과 B10~B14는 Windows 연결 및 격리 시험 후 대상 기기에서 확인할 내용이 남아 있다.

## 작업 방법

- R은 PRD 요구사항, AT는 인수 기준이다. 선행 ID는 직접 필요한 작업을 뜻한다. 경로는 생성 예정 위치다. Core, Service, Agent, Admin은 각각 `src/ManagerPC.<이름>/`, Tests는 `tests/ManagerPC.Tests/`로 줄여 쓴다.
- S는 소규모, M은 중간 규모다. 예상 파일은 주요 수정 위치를 나타낸다. 체크 조건은 명시한 결과와 검증을 모두 만족하고 해당 구간의 빌드·시험을 통과하는 것이다.
- 서비스는 OS에 접근하고 Core는 정책 값을 계산한다. C# 공개 타입과 메서드는 PascalCase, 지역 변수는 camelCase를 사용한다. 예를 들어 `var decision = SessionDecision.Evaluate(snapshot, nowUtc);`처럼 시각을 주입한다.
- 아래 명령은 솔루션과 테스트 프로젝트를 만든 후 저장소 루트에서 실행한다. A01~A08은 당시 생성된 프로젝트와 실험 결과만 확인한다. 개발 모드는 실제 자녀 계정이나 정책을 변경하지 않아야 한다.

```powershell
dotnet restore .\ManagerPC.slnx
dotnet build .\ManagerPC.slnx -c Release --no-restore
dotnet test .\ManagerPC.slnx -c Release --no-build
dotnet format .\ManagerPC.slnx --verify-no-changes
dotnet run --project .\src\ManagerPC.Service\ManagerPC.Service.csproj -- --simulate
```

회귀 시험은 전체 솔루션에서 실행한다. 각 점검에서는 관련 시나리오가 실제로 실행됐는지 확인하고 결과를 남긴다. 자격 증명이나 개인 파일은 증빙에 담지 않는다.

## 1. 전체 구조 (A01–A09)

- [x] **A01 · 저장소와 빌드 기준 고정** (M)
  - 선행 없음 · 근거 R07
  - 완료 기준 — .NET 10 LTS SDK, Windows 대상, nullable 검사와 빌드 기본값을 고정한다.
  - 검증 — 새 작업 폴더에서 솔루션을 열고 `dotnet build .\ManagerPC.slnx`의 결과를 확인한다.
  - 예상 파일 — `ManagerPC.slnx`, `global.json`, `Directory.Build.props`, `.editorconfig`

- [ ] **A02 · 시험 기기와 계정·브라우저 분리 확인** (S)
  - 선행 A01 · 근거 R05 R07
  - 완료 기준 — 읽기 전용으로 OS 빌드, Chrome·Brave 버전, 계정 SID, 기존 관리 정책과 Chrome 관리 상태를 기록한다.
  - 검증 — 부모와 자녀 SID가 다르고 자녀가 표준 사용자이며 부모는 Brave·Edge만 사용하는지 확인한다.
  - 예상 파일 — `docs/device-check.md`, `tools/preflight.ps1`

- [ ] **A03 · 정책 백업과 독립 복구 경로** (M)
  - 선행 A02 · 근거 R07 AT10
  - 완료 기준 — 최초 적용 전 HKLM Chrome 정책, AppLocker, 자녀 레지스트리 원본과 키 부재 여부를 백업한다. 재실행해도 최초 백업을 덮어쓰지 않는다.
  - 검증 — 시험용 변경분만 원복하고 복구를 두 번 실행한 뒤 원본과 비교한다.
  - 예상 파일 — `tools/backup-policy.ps1`, `tools/reset-policy.ps1`, `docs/recovery.md`

> **A03 이후 점검** — 정책 변경 전에 최초 원본 보존과 부모 복구를 확인한다.

- [ ] **A04 · HKLM Chrome 정책 및 탭 복원 차단 실험** (S)
  - 선행 A03 · 근거 R03 R05
  - 완료 기준 — `HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Google\Chrome`에 기본 제한, `RestoreOnStartup=4`, `RestoreOnStartupURLs`, URL·마이크·다운로드 정책을 적용하고 지원 여부를 표로 기록한다.
  - 검증 — 자녀의 `chrome://policy`에서 적용 범위·오류를 확인한다. 강제 종료 후 이전 탭 미복원, 부모 Brave·Edge 무영향과 원복 결과를 대조한다. 관리 환경 제한으로 무시된 정책은 실패로 표시한다.
  - 예상 파일 — `tools/probe-chrome.ps1`, `docs/evidence/policy.md`

- [ ] **A05 · 리틀팍스·캔바 사전 호환성 실험** (S)
  - 선행 A04 · 근거 R06 AT04 AT05
  - 완료 기준 — 로그인·영상·녹음·저장·내보내기에 필요한 최소 허용 호스트를 용도별로 확정한다.
  - 검증 — 리틀팍스 녹음·퀴즈, 캔바 자체 이메일 로그인·저장·PDF 내보내기, YouTube 직접·삽입 차단을 확인한다. 증빙에서 개인정보를 제거한다.
  - 예상 파일 — `docs/evidence/sites.md`, `config/sites.candidate.json`

- [ ] **A06 · 정적 제한(AppLocker·작업 관리자)과 1초 폴링 실험** (S)
  - 선행 A03 · 근거 R05 AT08
  - 완료 기준 — 자녀 계정에서 AppLocker, `DisableTaskMgr=1`, 1초 주기 `WTSEnumerateProcessesEx`의 효과를 확인한다. 실제 우회가 성립할 때만 이벤트 감시를 검토한다.
  - 검증 — 감사 후 강제 적용한다. Edge·포터블 앱·작업 관리자 차단, 숙제 중 Brave·게임 1초 내 종료와 실제 조작 가능 여부, 필수 입력기·부모 로그인 정상 여부를 기록하고 원복한다.
  - 예상 파일 — `tools/probe-apps.ps1`, `docs/evidence/apps.md`

> **A06 이후 점검** — HKLM 정책과 탭 복원 차단, 두 수업, 1초 감시의 효과와 원복 결과를 확인한다.

- [x] **A07 · 서비스와 공통 계약 프로젝트 구성** (M)
  - 선행 A01 · 근거 R01 R03
  - 완료 기준 — 서비스 호스트가 실제 OS 정책을 변경하지 않는 모의 모드로 기동·종료한다.
  - 검증 — 일반 개발 세션에서 모의 호스트를 실행해 기동·종료 로그와 정책 무변경을 확인한다.
  - 예상 파일 — `src/ManagerPC.Service/ManagerPC.Service.csproj`, `src/ManagerPC.Service/Program.cs`, `src/ManagerPC.Core/ManagerPC.Core.csproj`, `ManagerPC.slnx`

- [ ] **A08 · Agent·Admin 실행 경계 및 Session 0 Agent 기동 조기 검증** (M)
  - 선행 A07 · 근거 R02 R07
  - 완료 기준 — 두 WPF 앱을 분리한다. SYSTEM 서비스(Session 0)가 `WTSQueryUserToken`과 `CreateProcessAsUser`를 사용해 자녀 데스크톱에 Agent를 띄우는 최소 시제품을 검증한다.
  - 검증 — Agent가 자녀 세션에서 표준 권한으로 표시되고 서비스 미연결 상태가 승인으로 보이지 않는지 확인한다.
  - 예상 파일 — `src/ManagerPC.Agent/ManagerPC.Agent.csproj`, `src/ManagerPC.Admin/ManagerPC.Admin.csproj`, `src/ManagerPC.Service/Windows/SessionProcessLauncher.cs`

- [ ] **A09 · 첫 상태 조회와 시험 기반 연결** (M)
  - 선행 A08 · 근거 R03
  - 완료 기준 — 모의 서비스에서 승인 대기 상태를 조회하고 xUnit 시험 기반을 연결한다.
  - 검증 — xUnit 상태 조회·연결 끊김 시험을 실행하고 솔루션 테스트 검색 결과에 포함되는지 확인한다.
  - 예상 파일 — `Core/SessionStatus.cs`, `Service/StatusEndpoint.cs`, `Agent/StatusClient.cs`, `tests/ManagerPC.Tests/StatusTests.cs`

> **A09 이후 점검** — 전체 구조 통과 · 세 실행 파일의 빌드, Session 0에서 자녀 Agent 기동과 모의 상태 조회가 성공한다.

## 2. 공통 기능 (B01–B14)

> [부모 인증과 승인 저장](../docs/approval.md) 구현 후 B03·B04 자동 시험을 통과했다. B01·B02의 대상 기기 계정 분리 검증과 B03 이후 점검은 남아 있다.

- [ ] **B01 · 로컬 저장소와 감사 기록 초기화** (M)
  - 선행 A09 · 근거 R01 R07
  - 완료 기준 — 서비스만 쓰는 SQLite(WAL, `synchronous=NORMAL`)에 설정·날짜 원장·승인·감사 테이블을 생성한다. 감사 기록 쓰기와 부모 전용 조회를 구현한다.
  - 검증 — 빈 DB와 기존 DB 초기화, 자녀 파일 쓰기 거부, 감사 기록 내 암호·전체 URL 부재를 시험한다.
  - 예상 파일 — `Service/Storage/Database.cs`, `Service/Storage/001.sql`, `Service/Storage/Audit.cs`, `Tests/DatabaseTests.cs`

- [ ] **B02 · 통신별 권한 분리** (M)
  - 선행 A09 · 근거 R02 R07
  - 완료 기준 — 각 파이프의 접근 제어, 실제 SID·세션 검증, 원격 및 미정의 명령 거부를 적용한다.
  - 검증 — 자녀가 부모 SID를 메시지에 넣거나 관리자 명령을 보내도 거절되고 상태 조회만 성공하는지 시험한다.
  - 예상 파일 — `Core/Commands.cs`, `Service/Ipc/PipeServer.cs`, `Service/Ipc/Caller.cs`, `Tests/PipeTests.cs`

- [x] **B03 · 앱 전용 암호 관리와 실패 대기** (M)
  - 선행 B01 B02 · 근거 R02 AT02
  - 완료 기준 — Argon2id로 기기별 암호를 등록·검증하고 연속 5회 실패부터 지수 대기를 DB에 저장한다.
  - 검증 — 가상 시계로 실패 4회와 5회 경계, 재기동, 대기 종료 후 정상 인증과 감사 기록을 확인한다.
  - 예상 파일 — `Service/Auth/SecretStore.cs`, `Service/Auth/Throttle.cs`, `Tests/AuthTests.cs`

> **B03 이후 점검** — 자녀의 관리자 권한 접근이 차단되고 재기동 후에도 실패 대기가 유지된다.

- [x] **B04 · 단일 트랜잭션 일회 승인 처리** (M)
  - 선행 B03 · 근거 R02 AT02
  - 완료 기준 — Agent의 단일 Named Pipe 호출을 처리한다. OS 토큰의 SID·세션 확인 후 `requestId`(GUID) UNIQUE 검사, 암호·실패 대기·사이트·내보내기 검증, 승인 원장과 감사 반영을 하나의 SQLite 트랜잭션으로 처리한다.
  - 검증 — 동일 ID 동시 전송, 잘못된 암호, 유효하지 않은 옵션, DB 쓰기 실패 시 중복 지급이 없고 인증 실패 횟수가 정확한지 확인한다.
  - 예상 파일 — `Core/Grant.cs`, `Service/Auth/GrantHandler.cs`, `Tests/GrantTests.cs`

- [x] **B05 · 일정과 일일 잔여량 계산** (M)
  - 선행 B01 · 근거 R01 AT01 AT09
  - 완료 기준 — 한국 시간 기준 요일별 한도·시간대·당일 추가분, 자정 분할, 날짜 재지급 방지와 시계 역행 보류를 구현한다.
  - 검증 — 자정 전후, 한도 0, 시간대 밖, 날짜 왕복, 일반 연장 후 다음 날을 가상 시계로 시험한다.
  - 예상 파일 — `Core/DailyBudget.cs`, `Core/Schedule.cs`, `Tests/BudgetTests.cs`

- [ ] **B06 · 세션·절전 판정과 30초 누적 저장** (M)
  - 선행 B05 · 근거 R01 AT01 AT09
  - 완료 기준 — WTS 세션 상태와 모니터 전원·덮개 알림을 대조해 활성 초만 누적한다. 30초마다 저장하고 잠금·전환·로그오프·정상 종료 시 즉시 기록한다.
  - 검증 — 영상 재생, 덮개 닫기, 외부 화면, 절전 복귀, 29초·30초 경계, 재기동 후 중복 가산 여부를 확인한다.
  - 예상 파일 — `Service/Windows/SessionObserver.cs`, `Core/ActiveTime.cs`, `Service/Storage/UsageStore.cs`, `Tests/UsageTests.cs`

> **B06 이후 점검** — 승인 중복 방지, 일일 한도와 활성 시간 저장을 검증한다.

- [x] **B07 · 숙제 종료 시각과 상태 우선순위** (M)
  - 선행 B04 B06 · 근거 R01 R02 AT03
  - 완료 기준 — 수동 중지·오류 → 유효한 숙제 → 일반 사용 → 승인 대기 순으로 판정한다. 승인 시 UTC 종료 시각을 한 번 확정한다.
  - 검증 — 일반 0분에서 숙제 승인·절전·재로그인·연장·단축·취소·만료를 시험한다.
  - 예상 파일 — `Core/SessionDecision.cs`, `Core/HomeworkWindow.cs`, `Tests/DecisionTests.cs`

- [x] **B08 · 사이트 설정 검증과 교체** (M)
  - 선행 B01 B02 · 근거 R04 AT07
  - 완료 기준 — `sites.json` 스키마, 고유 ID, HTTPS 호스트, `allowExport`, 마이크 출처를 검증한다. 정상 설정만 교체하고 사용 중인 사이트 제거를 알린다.
  - 검증 — 중복·전체 허용·차단 대상 충돌·손상 JSON 테스트 후 마지막 정상본과 이전 승인 범위를 확인한다.
  - 예상 파일 — `Core/SiteRule.cs`, `Service/Sites/SiteStore.cs`, `config/sites.schema.json`, `Tests/SiteStoreTests.cs`

- [x] **B09 · 모드별 Chrome 정책 계산** (M)
  - 선행 B07 B08 · 근거 R03 R04 R05 AT06
  - 완료 기준 — 모드별 `URLBlocklist`, `URLAllowlist`, `RestoreOnStartup=4`, `RestoreOnStartupURLs`, 마이크와 체크박스 기반 `DownloadRestrictions`(0 또는 3)을 계산한다.
  - 검증 — 대기, 일반, 리틀팍스 단독, 캔바 단독과 동시 승인 각각의 체크·미체크를 시험한다. 마지막 내보내기 가능 사이트 제거 시 값 3으로 복원되는지 확인한다.
  - 예상 파일 — `Core/ChromePolicy.cs`, `Core/PolicyBuilder.cs`, `Tests/PolicyBuilderTests.cs`

> **B09 이후 점검** — 승인 시각, 사이트 규칙, 권한 조합별 Chrome 정책 계산이 일치한다.

- [ ] **B10 · HKLM Chrome 정책 멱등 반영** (S)
  - 선행 B09 A04 · 근거 R05 AT10
  - 완료 기준 — `HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Google\Chrome`에서 소유 값만 목표 정책으로 덮어쓰고 잔여 목록 인덱스를 정리한다.
  - 검증 — 가짜 레지스트리와 시험 PC에서 자녀 로그오프 중 기록, 반복 적용 결과, 잔여 인덱스 제거와 다른 값 보존을 확인한다.
  - 예상 파일 — `Service/Windows/ChromePolicyStore.cs`, `Tests/PolicyStoreTests.cs`

- [ ] **B11 · 정적 앱·작업 관리자·Windows 기능 제한** (M)
  - 선행 A06 B02 · 근거 R05 AT08
  - 완료 기준 — 자녀 SID 대상 AppLocker 고정 규칙, `DisableTaskMgr=1`, 검색·위젯·Copilot·Store 제한을 설치 시 적용한다.
  - 검증 — 감사 후 강제 적용해 Edge·스크립트·포터블 앱·작업 관리자·다운로드 폴더 실행 파일 차단과 Brave·Chrome·부모 복구 도구 정상 실행을 확인한다.
  - 예상 파일 — `config/applocker.template.xml`, `tools/apply-baseline.ps1`, `docs/windows-matrix.md`

- [ ] **B12 · 1초 주기 프로세스 감시** (M)
  - 선행 B07 B11 · 근거 R05 AT08
  - 완료 기준 — 1초마다 `WTSEnumerateProcessesEx`로 자녀 세션의 비허용 앱만 식별·종료한다. 부모·필수 OS 프로세스·입력기는 제외한다.
  - 검증 — 일반·숙제·대기 모드별 Brave·Edge·게임 허용 및 종료 결과, 부모 세션 무영향, 절전 복귀 후 감시 지속을 확인한다.
  - 예상 파일 — `Service/Windows/ProcessObserver.cs`, `Core/AppDecision.cs`, `Tests/AppDecisionTests.cs`

> **B12 이후 점검** — 자녀 로그오프 중 정책 갱신, 정적 제한, 1초 감시와 부모 계정 보호를 확인한다.

- [ ] **B13 · 멱등적 Reconcile 루프와 Chrome 전환** (M)
  - 선행 B10 B12 · 근거 R03 R05 AT03 AT06
  - 완료 기준 — 기동·상태 변경·만료 시 원장과 현재 시각으로 목표를 계산한다. 비허용 앱과 기존 Chrome 종료 확인 → HKLM 정책 덮어쓰기 → 허용 시 자녀 표준 권한 Chrome 시작을 직렬화한다.
  - 검증 — 전환 중 서비스 재기동, 미저장 창 강제 종료와 이전 탭 미복원을 확인한다. 같은 목표를 반복 적용해도 중복 실행과 시간 재지급이 없어야 한다.
  - 예상 파일 — `Service/SessionCoordinator.cs`, `Agent/ChromeLauncher.cs`, `Tests/ReconcileTests.cs`

- [ ] **B14 · 서비스·Agent 장애 복구와 공통 통합 시험** (M)
  - 선행 A08 B13 · 근거 R03 R07 AT01 AT02 AT03 AT06 AT08
  - 완료 기준 — `sc failure`로 서비스 5초 내 자동 재시작과 자녀 세션 Agent 1초 내 단일 재기동을 구현한다. UI 없이 대기 → 일반 → 숙제 → 대기 흐름을 통합 시험한다.
  - 검증 — 가상 시계 통합 시험을 수행하고 실기에서 Agent·서비스 강제 종료 후 재시작과 실제 제한 복구 시간을 각각 측정한다.
  - 예상 파일 — `Service/Windows/AgentMonitor.cs`, `tools/register-service.ps1`, `Tests/SessionFlowTests.cs`

> **B14 이후 점검** — 공통 기능 통과 · 멱등 전환과 장애 복구, 전체 상태 흐름 통합 시험이 성공한다.

## 3. 개별 기능 (C01–C12)

- [ ] **C01 · 부모 초기 설정** (M)
  - 선행 B14 · 근거 R02 R07
  - 완료 기준 — 부모가 대상 자녀 계정을 확인하고 앱 전용 암호를 등록·변경한다. 변경 시 기존 승인을 취소한다.
  - 검증 — 자녀 계정의 설정 거부와 부모 계정의 설정 후 구 암호 거부를 확인한다.
  - 예상 파일 — `Admin/Setup.xaml`, `Admin/SetupViewModel.cs`, `Tests/SetupTests.cs`

- [ ] **C02 · 요일별 일정과 수동 중지** (M)
  - 선행 C01 · 근거 R01 R02 AT01
  - 완료 기준 — 요일별 분량과 시간대를 표시·저장하고 즉시 중지와 해제를 제공한다.
  - 검증 — 평일과 주말을 다르게 설정하고 중지 후 재로그인과 부모 해제 결과를 확인한다.
  - 예상 파일 — `Admin/Schedule.xaml`, `Admin/ScheduleViewModel.cs`, `Tests/ScheduleViewTests.cs`

- [ ] **C03 · 남은 시간과 종료 알림** (M)
  - 선행 C02 · 근거 R03 AT01
  - 완료 기준 — 일반 잔여량 또는 숙제 종료 시각을 표시하고 5분·1분·10초 경고와 저장 안내를 제공한다.
  - 검증 — 짧은 승인, 연장, 절전 복귀에서 이미 지난 경고가 중복되지 않고 종료 예고가 보이는지 확인한다.
  - 예상 파일 — `Agent/Timer.xaml`, `Agent/TimerViewModel.cs`, `Tests/WarningTests.cs`

> **C03 이후 점검** — 부모 초기 설정과 일정이 자녀의 남은 시간·알림에 반영된다.

- [ ] **C04 · 승인 대기 화면** (M)
  - 선행 C03 · 근거 R03 AT08
  - 완료 기준 — 자녀의 모든 모니터에 닫기 버튼 없는 최상위 승인창을 표시한다. 서비스 연결 실패와 대기를 구분한다.
  - 검증 — 외부 화면 연결·해제, 창 종료, 자녀 재로그인 후 상태가 유지되고 부모 계정 전환이 가능한지 확인한다.
  - 예상 파일 — `Agent/LockView.xaml`, `Agent/DisplayManager.cs`, `Tests/LockViewTests.cs`

- [ ] **C05 · 현장 일반 연장** (M)
  - 선행 C04 · 근거 R02 AT02
  - 완료 기준 — 10·30·60분과 직접 입력을 제공하고 오늘의 일반 한도만 늘린다. 실패 대기와 승인 결과를 표시한다.
  - 검증 — 0분·잘못된 입력·중복 클릭·오입력 5회를 시험하고 재시작과 다음 날 잔여량을 확인한다.
  - 예상 파일 — `Agent/Approval.xaml`, `Agent/ApprovalViewModel.cs`, `Tests/ApprovalViewTests.cs`

- [ ] **C06 · 부모 감사 내역 조회** (M)
  - 선행 C05 · 근거 R07 AT02
  - 완료 기준 — 부모가 승인·취소·실패·정책 오류를 시각과 대상별로 확인한다.
  - 검증 — 승인 성공과 실패를 만든 후 목록을 대조하고 자녀의 직접 조회 거부와 민감 정보 부재를 확인한다.
  - 예상 파일 — `Admin/Audit.xaml`, `Admin/AuditViewModel.cs`, `Tests/AuditViewTests.cs`

> **C06 이후 점검** — 승인 대기, 일반 연장과 부모 감사 조회를 한 흐름으로 확인한다.

- [ ] **C07 · 학습 사이트 파일 관리** (S)
  - 선행 C01 B08 · 근거 R04 AT07
  - 완료 기준 — Admin에 `sites.json` 열기(메모장), 검증 후 다시 불러오기, 사이트별 활성/비활성 토글만 제공한다.
  - 검증 — 세 번째 사이트 추가·토글 비활성화·손상 JSON 다시 불러오기 거부 후 마지막 정상본 유지를 확인한다.
  - 예상 파일 — `Admin/Sites.xaml`, `Admin/SitesViewModel.cs`, `config/sites.json`, `Tests/SitesViewTests.cs`

- [ ] **C08 · 숙제 선택·변경과 내보내기 체크박스** (M)
  - 선행 C05 C07 · 근거 R02 R04 AT03 AT05 AT06
  - 완료 기준 — 활성 사이트 1개 이상과 분량을 선택한다. `allowExport=true` 사이트를 포함하면 동일 승인 창에 ‘파일 내보내기 허용’ 체크박스를 표시한다. 재인증 후 연장·단축·취소할 수 있다.
  - 검증 — 사이트 미선택 거부, 단독·복수 승인 시 체크 여부에 따른 정책 계산, 사이트·옵션만 변경할 때 종료 시각 유지를 확인한다.
  - 예상 파일 — `Agent/Homework.xaml`, `Agent/HomeworkViewModel.cs`, `Tests/HomeworkViewTests.cs`

- [ ] **C09 · 리틀팍스·캔바 단독 및 동시 수업 실기 검증** (M)
  - 선행 A05 C08 · 근거 R06 AT04 AT05 AT06 AT07
  - 완료 기준 — 리틀팍스 단독 녹음·퀴즈·다운로드 차단, 캔바 단독 이메일 로그인·편집·저장·내보내기, 동시 승인 녹음과 내보내기 체크박스, 사이트 비활성화 시 권한 회수를 실기 검증한다.
  - 검증 — YouTube 직접·삽입 차단, 캔바 Google 로그인 미허용, 만료 후 이전 탭 미복원과 다운로드 차단 복원을 확인한다.
  - 예상 파일 — `config/sites.json`, `Tests/SitesIntegrationTests.cs`, `docs/evidence/study.md`

> **C09 이후 점검** — 사이트 관리, 동시 승인, 녹음·저장·내보내기, 만료 시 권한 회수를 검증한다.

- [ ] **C10 · 설치와 부모 비상 복구** (M)
  - 선행 C06 C09 · 근거 R07 AT10
  - 완료 기준 — 원클릭 설치·제거와 서비스·DB 장애 시에도 동작하는 부모 전용 독립 복구 스크립트를 완성한다.
  - 검증 — 설치 → 서비스 장애 → 복구 → 제거 후 최초 백업과 대조한다. 부모 Brave·Edge 보존과 자녀 로그오프 중 정책 변경을 확인한다.
  - 예상 파일 — `tools/install.ps1`, `tools/uninstall.ps1`, `tools/reset-policy.ps1`, `docs/installation.md`

- [ ] **C11 · 1번 PC 전체 인수 시험** (S)
  - 선행 C10 · 근거 AT01–AT10
  - 완료 기준 — 1번 노트북 자녀 표준 계정에서 전체 인수 결과와 측정치·잔여 위험을 기록한다.
  - 검증 — 미해결 제한 실패 항목이 없음을 확인한 뒤에만 2번 PC 배포를 승인한다.
  - 예상 파일 — `docs/acceptance/pc1.md`

- [ ] **C12 · 2번 PC 독립 배포와 인수 시험** (S)
  - 선행 C11 · 근거 R07 AT01–AT10
  - 완료 기준 — 검증된 `sites.json`과 설치 도구만 옮겨 2번 노트북에 독립 설치하고 AT01–AT10을 동일하게 통과한다.
  - 검증 — 두 PC의 암호·잔여량·승인·로그가 독립적임을 확인하고 한쪽 변경이 다른 쪽에 영향을 주지 않는지 대조한다.
  - 예상 파일 — `docs/acceptance/pc2.md`, `docs/release.md`

> **C12 이후 점검** — 개별 기능 통과 · 두 기기 인수표와 복구 결과, 기기 간 독립성을 확인한다.

<a id="education-install"></a>

## 4. Windows 11 Education 설치 개선 (I01–I06)

2026-12-25 · [PRD R08 및 현재 코드 설치 순서](../PRD.md#r08) · A02, C10, C12 연계

**이 PC에서 먼저 할 일** — I01로 배포 ZIP을 준비하고 I02에서 부모 등록을 확인한다. I03–I06은 다음 배포를 위한 개선이다. 현재 빌드 26300과 Education SKU 121은 기존 판정을 통과하므로 최소 빌드 번호와 SKU 목록을 변경할 필요가 없다.

### P0 · 현재 버전 설치

- [ ] **I01 · 커밋을 확인할 수 있는 Windows x64 패키지 확보** (S) · R08.1, AT12
  - 선행 없음. 기준 커밋은 조사 당시 `main`의 `ae0b19a`다. 최신판을 만들 때는 원격 커밋을 다시 확인하고 빌드한 커밋을 기록한다.
  - 해당 빌드의 ZIP과 해시가 있으면 대조한다. 없으면 Windows 빌드 환경에 [global.json](../global.json)과 호환되는 SDK를 준비하고 저장소 루트에서 아래 명령을 실행한다. 10.0.4xx만 설치된 경우에도 SDK 선택에 실패할 수 있다.

    ```powershell
    dotnet --version
    powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tools\package.ps1
    ```

  - 완료 기준 — [패키지 도구](../tools/package.ps1)의 기본 미리보기 통신·종료 점검이 성공한다. ZIP을 새 폴더에 풀어 Admin·Agent·Service 실행 파일, 서비스의 `sites.json`, `tools`, 설치·점검·복구 명령을 확인한다. 빌드 폴더만 남거나 점검이 실패하면 배포하지 않는다.

- [ ] **I02 · Education에서 신규 부모 등록과 관찰 모드 확인** (S) · 선행 I01 · R08.4–5, AT13
  - 압축을 푼 폴더에서 `check-pc.cmd`로 플랫폼과 관리 상태를 다시 확인한다. 부모 관리자 계정에서 `install.cmd`를 열고 앱 전용 암호를 직접 입력한 뒤 같은 계정으로 권한을 승인한다.
  - 완료 기준 — `Get-Service ManagerPC | Select-Object Status,StartType` 결과가 `Running`, `Automatic`이다. 시작 메뉴에서 다시 열면 부모 등록이 유지되고 설정을 불러온다. 자녀 없이 이 단계까지 완료할 수 있다.
  - 자녀 연결은 별도 인수 항목이다. 연결 시 두 제한이 꺼져 있고 자녀 세션에서 Agent가 실행되는지 확인한다. MDM 미확인·등록 상태에서는 관찰 모드까지만 진행한다. [2번 PC 정식 인수](../docs/acceptance/pc2.md)는 기존 C11–C12 순서를 따른다. 설치 성공만으로 전체 인수를 완료 처리하지 않는다.

### P1 · 설치 실패 예방과 원인 안내

- [ ] **I03 · 소스 폴더와 배포 폴더 구분** (M) · R08.2, AT12
  - 대상 — `install.cmd`, `tools/install.ps1`, `tools/package.ps1`, `README.md`, `docs/installation.md`.
  - 현재 진입점은 Admin 실행 파일만 검사한다. 공통 패키지 검사 함수를 추가해 I01의 필수 파일을 패키징 시점, 실행 전, 관리자 설치 직전에 확인한다. 검사 도구 자체가 없을 때도 진입점에서 누락을 안내한다.
  - 완료 기준 — 솔루션과 소스만 있으면 배포 ZIP 위치와 빌드 절차를 표시한다. 불완전한 배포본은 누락된 상대 경로와 전체 재압축 해제 방법을 표시한다. 두 경우 모두 설치 폴더·서비스를 만들지 않는다. 정상 패키지 실행 시 SDK를 조회하거나 설치하지 않는다.

- [ ] **I04 · 플랫폼 판정 근거와 조회 실패 표시** (M) · R08.3–4, AT11
  - 대상 — `tools/platform.ps1`, `tools/preflight.ps1`, `tools/device-summary.ps1`, `src/ManagerPC.Admin/RegisterParent.xaml(.cs)`, `tools/test-tools.ps1`.
  - CIM 조회와 숫자 판정 함수를 분리한다. 기존 JSON 필드를 유지하고 판정 사유를 추가한다. `PlatformInfo`에서 기존 `Build`와 `Edition`도 받아 표시한다. `Windows11X64`는 설치 조건, `TargetPlatform`은 지원 에디션 안내에 계속 사용한다.
  - `ShowPlatformAsync`의 예외 처리에서 등록을 즉시 허용하는 대신 재조회와 `check-pc.cmd` 안내를 제공한다. 조회 실패와 MDM만 불명인 경우를 구별한다. MDM, 도메인, Chrome 정책 알림이 플랫폼 결과를 가리지 않도록 각각 표시한다.
  - 완료 기준 — 26300·121·x64 및 22000·48·x64 클라이언트는 통과한다. 표시명 변경은 결과에 영향이 없다. 19045, Server, ARM64는 사유가 다르다. 시간 초과·손상된 JSON 후 재조회가 가능하고 계정 식별자는 요약에 나타나지 않는다.

- [ ] **I05 · 실패 단계별 복구 안내와 중복 설치 방지** (M) · 선행 I03, I04 · R08.5, AT13–14
  - 대상 — `tools/install.ps1`, `tools/register-service.ps1`, `src/ManagerPC.Admin/App.xaml.cs`, `RegisterParent.xaml.cs`, `MainWindow.xaml.cs`.
  - 설치 도구의 실패 단계별 종료 코드와 화면 문구를 연결한다. 기존 UAC 취소 처리와 부모 SID 재확인을 유지한다. 관리자 앱 파일만 남은 경우, 서비스가 중지된 경우, 서비스는 실행되지만 `Configured=false`인 경우를 구분한다.
  - 완료 기준 — 취소 시 재시도, 다른 계정 승인 시 원래 계정으로 재실행, 부분 설치 시 서비스·복구 안내, 등록 중단 시 부모 암호 설정으로 연결한다. 정상 설치 재실행은 기존 관리 창으로 연결한다. 기존 원장·백업을 삭제하거나 덮어쓰지 않는다.

### P2 · 반복 배포

- [ ] **I06 · Windows 빌드에서 설치용 ZIP과 검증 자료 자동 생성** (M) · 선행 I03–I05 · R08.1, AT11–14
  - 대상 — 신규 `.github/workflows/package-windows.yml`, `tools/package.ps1`, `tools/smoke-package.ps1`, `docs/installation.md`, `docs/acceptance/pc2.md`.
  - 수동 실행 또는 버전 태그에서 Windows 빌드를 수행한다. SDK 버전은 `global.json`을 따른다. I04 회귀 점검과 기존 패키지 점검이 성공한 경우에만 ZIP, SHA-256, 커밋 ID를 같은 실행의 산출물로 제공한다. README에 다운로드 위치와 소스 ZIP 구분 방법을 적는다.
  - 완료 기준 — SDK와 .NET 10이 없는 깨끗한 Education x64 환경에서 내려받은 ZIP으로 AT11–AT14를 확인한다. 실패 시나리오는 격리된 환경에서 재현한다. 자동 점검과 실기 결과는 분리하고 빌드, 해시, 실패 단계와 조치만 기록한다.
