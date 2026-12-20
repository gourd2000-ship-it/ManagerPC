# ManagerPC v2.2 | 최종 구현 설계안

**작성 기준일:** 2026년 12월 21일

**대상 환경:** Windows 11 Pro 노트북 2대 (기기별 독립 로컬 설정, PC당 자녀 표준 계정 1개 + 부모 관리자 계정 1개)

**브라우저 역할 분리:** 일반용 **Brave** / 숙제 전용 **Chrome** (기본 내장 Edge는 차단)

**학습 사이트:** 리틀팍스(Little Fox), 캔바(Canva 웹 · 이메일/비밀번호 자체 계정) 및 추후 `sites.json`으로 확장

**승인 방식:** 원격/모바일 승인 제외, 노트북 앞 현장 직접 인증(앱 전용 Argon2id 암호)

---

## 1. v2.1 대비 핵심 변경 및 경량화 요약

투입 비용 대비 효용이 낮은 과잉 설계를 제거하고, 실제 가정 환경에서 자주 발생하는 우회 경로를 OS·브라우저 기본 정책으로 차단하도록 구조를 최적화했습니다.

| 구분 | 기존안 (v2.1) | 확정안 (v2.2) | 개선 효과 |
|---|---|---|---|
| **숙제 브라우저** | WPF + WebView2 자체 브라우저(Study) 개발 | **Chrome 네이티브 정책 + Brave 일반 분리** | 개발·유지보수 공수 50% 이상 절감, 캔바·리틀팍스 100% 호환 |
| **앱 실행 통제** | 모드 전환마다 AppLocker XML 동적 교체·병합 | **정적 AppLocker(1회 설정) + WMI/ETW 이벤트 감시** | 정책 반영 지연 및 계정 먹통 장애 제거 |
| **시간 기록** | 10초 선차감·환급 + `synchronous=FULL` | **30초 단순 누적 + 잠금/종료 즉시 저장(WAL, NORMAL)** | 상태 머신 버그 및 SSD·절전 부하 제거 |
| **관리 UI** | 미리보기·버전 비교·JSON Diff UI | **`sites.json` 기반 관리 + 승인 감사 로그 추가** | 저효용 UI 제거, 암호 엿보기 몰래 연장 적발 |
| **종료/잠금 UX** | 미저장 창 잔존 시 전환 실패, 대기 화면 미확정 | **카운트다운 후 강제 종료 + Topmost 잠금 화면** | 저장 팝업 악용 역우회 차단, 재로그인 우회 차단 |

---

## 2. 브라우저 및 모드별 통제 구조

자녀가 평소 사용하던 습관(유튜브·일반 사용은 Brave, 숙제는 Chrome)을 그대로 유지하면서 실행 파일 자체를 물리적으로 분리합니다.

| 운영 상태 | Brave (일반용) | Chrome (숙제 전용) | Edge (기본 내장) | 기타 일반 앱·게임 | 시간 차감 |
|---|---|---|---|---|---|
| **승인 대기 (잠금)** | 실행 차단·종료 | 실행 차단·종료 | 실행 차단·종료 | 실행 차단·종료 (Agent 잠금창만 표시) | 없음 |
| **일반 모드** | 자유 허용 | 등록된 전체 학습 사이트 허용 | 차단 (우회 방지) | 허용 | 활성 세션만 차감 (30초 누적) |
| **숙제 모드** | 실행 차단·종료 | **이번 승인 사이트만 허용** | 실행 차단·종료 | 실행 차단·종료 | 승인 종료 시각(UTC)까지 |

* **세션 단절 원칙:** 모드 전환이나 승인 사이트 변경 시 실행 중인 Chrome 프로세스를 먼저 종료한 뒤 새 정책을 주입하고 재시작하므로, 일반 모드에서 열어 둔 탭이나 캐시가 숙제 모드로 넘어가지 않습니다.

---

## 3. Chrome 정책 기반 우회 차단 및 동적 사이트 제어

WebView2 자체 브라우저를 만들지 않고, Windows 서비스가 자녀 계정의 Chrome 정책 레지스트리를 제어합니다.

### 3-1. 레지스트리 경로 및 권한 잠금
* **기본 경로:** `HKEY_USERS\[자녀_SID]\SOFTWARE\Policies\Google\Chrome`
* **권한(ACL) 고정:** 초기 설치 시 상속을 끊고 `SYSTEM`과 `Administrators`만 쓰기 권한을 가지며, 자녀 계정은 읽기 전용으로 잠급니다.
* **비도메인 예외 대응:** Phase 0 검증(`chrome://policy`)에서 특정 정책이 사용자 경로에서 무시될 경우, 해당 정책만 `HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Google\Chrome`으로 승격하고 부모 계정에서는 Brave 또는 Edge를 사용하도록 분리합니다.

### 3-2. 상시 적용할 Chrome 우회 차단 기본 정책
* `IncognitoModeAvailability = 1` (시크릿 창 비활성화)
* `BrowserGuestModeEnabled = 0` (게스트 모드 비활성화)
* `BrowserAddPersonEnabled = 0` (새 프로필 추가 차단)
* `BrowserSignin = 0` (Chrome 브라우저 계정 로그인·동기화 차단)
* `ExtensionInstallBlocklist = ["*"]` (VPN·게임 등 모든 확장 프로그램 차단)
* `DeveloperToolsAvailability = 2` (개발자 도구 차단)
* `BackgroundModeEnabled = 0` (창 닫기 후 백그라운드 프로세스 잔존 방지)
* `DnsOverHttpsMode = "off"` (자체 암호화 DNS 우회 차단)
* **상시 `URLBlocklist` 포함 항목:** `chrome://extensions`, `chrome://settings`, `chrome://flags`, `chrome-extension://*`, `file://*`

### 3-3. 리틀팍스·캔바별 동적 정책 규칙 (`sites.json`)
숙제 모드 진입 시 서비스가 승인된 사이트 규칙을 읽어 아래 레지스트리를 갱신하고 Chrome을 재시작합니다. (캔바는 이메일·비밀번호 자체 계정을 사용하므로 Google OAuth 도메인을 열지 않습니다.)

* **공통 차단 (`URLBlocklist`):** `["*", "youtube.com", "youtu.be", "googlevideo.com", "youtube-nocookie.com", "ytimg.com", "google.com"]`
* **리틀팍스 승인 시:**
  * `URLAllowlist`: `littlefox.co.kr` 및 Phase 0에서 확인된 필수 음원·영상 CDN 도메인
  * `AudioCaptureAllowedUrls`: `["https://www.littlefox.co.kr"]` (마이크 권한 자동 허용)
  * `DownloadRestrictions = 3` (단독 승인 시 파일 다운로드 전면 차단)
* **캔바 승인 시:**
  * `URLAllowlist`: `canva.com`, `canvastatic.com` 및 Phase 0에서 확인된 저장·캡차용 필수 도메인
  * `AudioCaptureAllowed = 0` (단독 승인 시 마이크 차단)
  * `DownloadRestrictions = 0` (과제 제출용 PDF·PNG 내보내기 허용)

---

## 4. Windows 11 Pro 우회 방어선 (초기 1회 설정 + 동적 감시)

코드 복잡도를 높이지 않고 OS 기본 보안 기능을 조합해 적극적인 우회 시도를 막습니다.

1. **정적 AppLocker (초기 1회 고정):**
   * 자녀 표준 계정이 쓸 수 있는 폴더(다운로드, 바탕화면, AppData 등)에서의 임의 실행 파일·포터블 브라우저·설치 파일 실행 영구 차단.
   * `cmd.exe`, `powershell.exe`, 스크립트 호스트 실행 차단 (파일 선택 대화상자에서의 외부 앱 탈출 포함).
2. **WMI/ETW 프로세스 생성 감시 (동적 제어):**
   * 숙제·잠금 모드에서 허용 목록 외의 앱(Brave, Edge, 게임 등)이 실행되면 서비스가 생성 이벤트를 받아 밀리초 단위로 즉시 종료.
3. **Windows 11 내장 탈출구 차단 (레지스트리/로컬 GPO):**
   * 시작 메뉴 Bing 웹 검색(`DisableSearchBoxSuggestions`), 뉴스·위젯 보드(`AllowNewsAndInterests = 0`), Copilot 사이드바(`TurnOffWindowsCopilot = 1`), Microsoft Store 실행 차단.
4. **서비스 자동 복구 및 물리 보호:**
   * 서비스 설치 시 크래시 발생 5초 내 자동 재시작(`sc failure`) 등록.
   * 두 노트북 모두 **BIOS/UEFI 관리자 암호 설정 + Secure Boot 활성화 + BitLocker(복구 키 부모 별도 보관)** 적용.

---

## 5. 시스템 아키텍처 (3계층 단순화)

C#, .NET 10 LTS, WPF, SQLite 기반으로 구성하며, Study 앱을 제거해 3개 프로세스로 단순화합니다.

| 구성 요소 | 실행 권한 | 핵심 책임 |
|---|---|---|
| **ManagerPC.Service** | `SYSTEM` (Windows 서비스) | 시간 계산(Modern Standby 대응), SQLite WAL 단독 기록, Argon2id 암호 검증, Chrome 정책 스위칭, WMI/ETW 프로세스 차단, Agent 생존 감시(종료 시 1초 내 재실행) |
| **ManagerPC.Agent** | 자녀 표준 권한 (WPF) | 남은 시간 표시, 종료 5분·1분 알림, 현장 승인 요청 창, 만료/재로그인 시 닫기 버튼 없는 **Topmost 전체 화면 잠금 창** 표시 |
| **ManagerPC.Admin** | 부모 관리자 계정 (WPF) | 요일별 일정·시간대 설정, `sites.json` 편집·불러오기, 비상 복구, **최근 승인 및 암호 실패 감사 로그** 조회 |

### 시간 계산 및 승인·종료 규칙
* **Modern Standby(S0ix) 대응:** `OnSessionChange` 이벤트와 `RegisterPowerSettingNotification`(모니터 전원·덮개 상태)을 함께 구독하고, 주기적으로 `WTSSessionInfoEx`의 실제 잠금 상태를 대조합니다.
* **단순 누적 저장:** SQLite WAL 모드(`synchronous = NORMAL`)로 활성 사용 중 30초마다 누적 사용량을 저장하며, 잠금·사용자 전환·로그오프·시스템 종료 시 즉시 기록(Flush)합니다.
* **현장 승인 보안:** 자녀 화면에서 승인 요청 시 서비스가 요청 번호·대상 사이트·분량을 묶어 1회용으로 검증합니다. 앱 전용 암호(Argon2id) 5회 연속 실패 시 지수 백오프 대기를 적용하며, 모든 승인·실패 이력은 감사 로그에 남겨 엿보기(Shoulder Surfing) 몰래 연장을 적발합니다.
* **강제 종료:** 종료 5분·1분 알림 및 전환 직전 10초 카운트다운 후 비허용 앱에 정상 종료를 요청하고, 미저장 팝업 등으로 닫히지 않으면 일괄 강제 종료합니다.

---

## 6. 단계별 구현 및 배포 로드맵

| 단계 | 목표 기간 | 핵심 작업 내용 | 완료 기준 |
|---|---|---|---|
| **Phase 0: 실기 호환성 검증** | 반나절 | 1번 PC 자녀 계정에 Chrome 정책 테스트 스크립트 적용 후 `chrome://policy` 확인. 리틀팍스(동화·퀴즈·녹음)와 캔바(이메일 로그인·편집·저장·PDF 내보내기·YouTube 차단) 1회 수행 및 필수 CDN 도메인 확정 | 리틀팍스·캔바 정상 학습 및 외부 사이트·YouTube 완벽 차단 확인 |
| **Phase 1: 시간 제어 MVP** | 1주 | Service + SQLite WAL + Argon2id 현장 승인 및 감사 로그 + Agent 알림/Topmost 잠금창 + 정적 AppLocker + Win11 내장 탈출구 차단 + BIOS 암호 | 1번 PC 실사용 투입. 덮개 닫기·재부팅·재로그인 시 시간 및 잠금 정상 유지 |
| **Phase 2: 숙제 모드 및 2번 PC 배포** | 1주 | `sites.json` 기반 Chrome 정책 동적 스위칭 + WMI/ETW 프로세스 감시(Brave·Edge·게임 차단) + 비상 복구 스크립트 완성 후 2번 PC 독립 배포 | 일반 0분에서 리틀팍스/캔바 개별·동시 승인 전환 통과, 2대 독립 운영 안정화 |