# ManagerPC | 자녀 노트북 사용 시간과 영어 숙제 모드

2026년 12월 20일 · Windows 11 가정용 노트북 한 대를 가정한 설계 조사

## 1. 권고안

부모가 시간을 늘릴 때 **무엇을 허용할지와 몇 분 동안 허용할지**를 함께 고르게 한다. 예를 들어 오늘 일반 사용 60분을 다 쓴 뒤 부모가 ‘영어 숙제 30분’을 승인하면, 일반 시간은 0분 그대로다. 숙제 사이트와 제출에 필요한 기능만 열리고, 30분이 지나면 다시 사용이 제한된다.

| 부모가 선택하는 항목 | 허용 범위 | 종료 조건 |
|---|---|---|
| 기본 일정 | 요일별로 지정한 앱과 웹 | 하루 한도 소진 또는 허용 시간대 종료 |
| 오늘만 일반 연장 | 평소와 같은 앱과 웹 | 추가한 사용 시간 소진 또는 허용 시간대 종료 |
| 영어 숙제 | 미리 등록한 수업·로그인·제출 기능만 | 승인한 종료 시각 도달 또는 부모의 승인 취소 |

하루 한도, 시간대, 숙제 시간은 예시다. 다음 날 정규 일정이 열리면 다시 사용할 수 있게 제안한다. 부모 승인 전까지 다음 날에도 잠가야 한다면 ‘수동 해제까지 사용 중지’를 별도 설정으로 둔다.

첫 검증 대상은 **실제 영어 숙제 사이트**다. 로그인부터 듣기, 녹음, 제출까지 되는지 확인한 다음 브라우저 기술을 결정한다. 노트북의 Windows 에디션과 숙제 사이트가 아직 확인되지 않았으므로 아래 설계는 실기 검증 전 후보안이다.

## 2. 기존 제품과 공개 소스에서 참고할 점

| 레퍼런스 | 공식 자료에서 확인한 동작 | ManagerPC에 적용할 부분 |
|---|---|---|
| [Time Boss FAQ](https://nicekit.com/tbfaq.htm) | Windows 자녀 세션에서 부모 암호로 당일 시간을 추가한다. 만료 시 1분의 입력 기회를 주며 웹사이트 허용 목록도 지원한다. | 부모가 현장에서 연장하는 흐름과 종료 전 알림. 자녀가 직접 입력하는 보너스 코드는 제외한다. |
| [Qustodio 루틴](https://help.qustodio.com/hc/en-us/articles/15526860523154-What-are-routines-and-how-do-I-use-them) · [추가 시간](https://help.qustodio.com/hc/en-us/articles/360016761958-What-is-extra-time-and-how-can-I-use-it) | 학습 루틴과 사용자 지정 규칙이 있다. 루틴 사용량을 일일 한도에서 제외할 수 있고, 부모가 오늘의 추가 시간을 수정할 수 있다. | 일반 시간과 숙제 승인을 따로 저장한다. ‘교육’ 분류 전체를 열면 숙제 외 사이트도 열릴 수 있어 수업별로 지정한다. |
| [Microsoft Family Safety 일정](https://support.microsoft.com/en-gb/family-safety/set-screen-time-limits-across-devices) · [웹 필터](https://support.microsoft.com/en-us/family-safety/filter-websites-and-searches-using-microsoft-family-safety) | Windows의 요일별 한도와 시간대를 설정할 수 있다. 웹 필터는 Microsoft 계정으로 로그인한 Edge에서 허용 사이트만 열 수 있다. | 별도 개발 전에 가족이 사용성을 시험할 기준이다. 현장 암호 한 번으로 숙제 범위와 시간을 함께 승인하는 동작은 해당 문서에서 확인하지 못했다. |
| [Apple 스크린 타임](https://support.apple.com/en-nz/guide/mac-help/mchl5bbf9b01/mac) | 자녀 기기에서 보호자가 스크린 타임 암호를 입력해 예외를 승인할 수 있다. | 요청, 인증, 승인 범위 선택을 분리하는 화면 흐름을 참고한다. |
| [Safe Exam Browser Windows 소스](https://github.com/SafeExamBrowser/seb-win-refactoring) · [2.4.1 필터 설명](https://safeexambrowser.org/windows/win_usermanual_v2.4.1_en.html) | 공개 저장소는 Chromium과 .NET Framework 4.8을 사용하며 Browser, Client, Runtime, Service가 분리돼 있다. 구버전 설명서는 차단 우선, 허용 일치, 나머지 거부 순서와 삽입 콘텐츠 필터를 설명한다. | 서비스와 화면 분리, 웹 요청 판정 순서를 참고한다. 시험용 잠금 기능 전체를 가정용에 적용할 필요는 없다. |

상용 제품의 내부 구현은 공개 도움말만으로 확인할 수 없다. 아래 기술 선택과 시간 계산 방식은 ManagerPC를 위한 제안이다.

## 3. 자녀와 부모가 실제로 쓰는 순서

1. **초기 설정** — 부모가 자녀별 요일 한도와 사용 가능 시간대, 숙제 사이트를 등록한다. 자녀에게는 표준 사용자 권한만 부여한다. 형제자매마다 별도 사용량을 기록한다.
2. **평상시** — 자녀 화면에 남은 시간을 표시하고 종료 5분 전과 1분 전에 저장을 안내한다. 알림 창을 닫아도 시간은 계속 계산한다.
3. **요청과 승인** — 자녀가 ‘시간 요청’을 선택한다. 부모는 노트북에서 부모 계정으로 전환해 관리 화면을 열고, ‘일반 연장’ 또는 ‘영어 숙제’를 선택한다. 10분, 30분, 60분 또는 직접 입력 후 자녀 이름·허용 범위·종료 조건을 확인하고 부모 암호로 승인한다. 이미 만료된 뒤에도 부모 계정에서 승인할 수 있다.
4. **전환** — 자녀의 일반 세션을 종료한 뒤 숙제 계정만 열어 준다. 숙제 중에는 일반 계정으로 돌아갈 수 없다. 부모는 종료 시각을 앞당기거나 늦추고 즉시 취소할 수도 있다.
5. **만료** — 저장 경고 뒤 숙제 세션을 종료한다. 일반 시간과 허용 시간대가 모두 남아 있을 때만 일반 사용을 재개한다. 그 외에는 다음 정규 일정이나 부모 승인을 기다린다.

가령 19시 10분에 숙제 30분을 승인하면 종료 시각은 19시 40분이다. 19시 25분에 부모가 10분을 보태면 19시 50분에 끝난다. 숙제 중 덮개를 닫아도 종료 시각은 밀리지 않는다. 제출이 늦어질 때는 **숙제만 연장**할 수 있다.

## 4. Windows 구현 후보

**권장 기준은 Windows 11 Pro와 자녀별 로컬 표준 계정 두 개**다. 일반용과 숙제용에 서로 다른 앱 정책을 미리 적용한다. [Assigned Access 지원 에디션](https://learn.microsoft.com/en-us/windows/configuration/assigned-access/overview)에는 Pro, Enterprise, Education, IoT Enterprise가 포함된다. Home은 이 구성을 지원하지 않는다. Home이라면 먼저 Family Safety나 Time Boss로 실제 요구를 시험하고 동일한 수준의 격리를 가정하지 않는다.

두 계정을 제안하는 이유는 [제한된 환경의 설정 변경](https://learn.microsoft.com/en-us/windows/configuration/assigned-access/configure-multi-app-kiosk)이 다음 로그인 때 적용되기 때문이다. 일반 브라우저 탭과 실행 중인 앱도 숙제 환경으로 넘어가지 않는다. 대신 계정 전환이 필요하고 파일과 로그인 상태가 분리된다. 과제 파일이 필요하면 제출용 폴더만 공유하고 실행 파일은 허용하지 않는다. [프로필별 앱 구성](https://learn.microsoft.com/en-us/windows/configuration/assigned-access/configuration-file?pivots=windows-11)에는 필요한 종속 앱도 포함해야 한다.

| 구성 | 제안 기술과 역할 |
|---|---|
| 시간·승인 관리 | C#과 [.NET 10 LTS](https://dotnet.microsoft.com/en-us/platform/support/policy) 기반 [Windows 서비스](https://learn.microsoft.com/en-us/dotnet/core/extensions/windows-service)가 최종 판단을 맡는다. 로그인, 잠금, 사용자 전환 이벤트를 [세션 변경 알림](https://learn.microsoft.com/en-us/dotnet/api/system.serviceprocess.servicebase.onsessionchange)으로 받고 실제 세션과 대조한다. |
| 부모 관리 화면과 자녀 알림 | WPF 앱을 각 사용자 세션에서 실행한다. [서비스와 UI를 분리](https://learn.microsoft.com/en-us/windows/win32/services/interactive-services)하고 [Named Pipe 접근 권한](https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights)으로 자녀에게 조회와 요청만 허용한다. 승인 시 서비스가 부모 계정의 실제 Windows 보안 식별자와 암호를 검증한다. |
| 로컬 저장 | [Microsoft.Data.Sqlite](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/)로 자녀, 날짜별 사용량, 승인 내역, 종료 시각, 적용 상태를 저장한다. 서비스만 파일을 수정하게 하고 전체 방문 기록, 화면, 입력 내용은 수집하지 않는다. |
| 계정과 세션 제어 | 지정된 자녀 로컬 계정에만 [NetUserSetInfo](https://learn.microsoft.com/en-us/windows/win32/api/lmaccess/nf-lmaccess-netusersetinfo)의 [계정 비활성화 플래그](https://learn.microsoft.com/en-us/windows/win32/api/lmaccess/ns-lmaccess-user_info_1008)를 적용해 새 로그인을 막고, 기존 세션은 [WTSLogoffSession](https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/nf-wtsapi32-wtslogoffsession)으로 종료하는 방안을 검증한다. |
| 숙제 브라우저 | 먼저 [Edge 키오스크](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-configure-kiosk-mode)와 사이트 허용 정책을 시험한다. 삽입 영상이나 요청별 통제가 필요하고 사이트가 호환될 때 WPF와 WebView2를 검토한다. |

계정 변경에는 높은 권한이 필요하다. 브라우저와 UI에는 이 권한을 주지 않는다. 부모 계정은 제어 대상에서 명시적으로 제외한다. 강제 로그오프에는 미저장 과제 손실 위험이 있으므로 경고와 실제 저장·제출 시험을 통과해야 한다.

## 5. 핵심 알고리즘

### 사용 시간과 연장

- 일반 잔여 초 = 최대값(0, 오늘 기본 초 + 오늘 추가 초 − 오늘 일반 사용 초). 허용 시간대 밖이면 잔여량과 관계없이 일반 사용을 중단한다. 일반 연장은 그날 한도만 바꾸고, 숙제 승인은 명시한 종료 시각까지 별도로 허용한다.
- 잠금 해제된 일반 세션이 전면에 있는 동안만 차감한다. 입력이 없는 동영상 시청도 포함한다. 잠금·로그아웃·다른 사용자로 전환 시 차감을 멈춘다. [QueryUnbiasedInterruptTime](https://learn.microsoft.com/en-us/windows/win32/api/realtimeapiset/nf-realtimeapiset-queryunbiasedinterrupttime)의 차이를 사용해 절전과 최대 절전 시간을 제외한다.
- 재부팅으로 사용량이 줄어들지 않도록 짧은 구간을 먼저 차감해 저장한다. 예컨대 10초 단위로 예약하고 정상 잠금 시 미사용분을 되돌린다. 전원 차단 시 한 구간만큼 과다 차감될 수 있다. 부팅 전후의 타이머 값을 직접 빼지 않는다.
- 숙제 종료 시각은 UTC로 저장하고 재시작·복귀 시 즉시 재평가한다. 일일 한도는 부모가 지정한 시간대에서 날짜별 한 번만 부여한다. 시계 역행이나 비정상적인 날짜 변경이 감지되면 새 한도 지급을 보류하고 부모 확인을 받는다. 오프라인의 시스템 시각만으로 모든 조작을 구분할 수는 없다.
- 승인 요청에 고유 번호를 붙여 중복 클릭이나 재전송으로 시간이 두 번 늘지 않게 한다. 한도 축소·취소·만료도 즉시 다시 계산한다.

### 상태 결정과 적용

1. 부모가 수동 중지했거나 정책·저장 상태를 신뢰할 수 없으면 자녀 사용을 제한한다.
2. 유효한 숙제 승인이 있으면 숙제 계정만 허용한다.
3. 그 외에는 일반 잔여 시간이 있고 현재 허용 시간대일 때만 일반 계정을 허용한다.
4. 나머지는 두 자녀 계정의 사용을 제한한다. 기존 세션 종료와 재로그인 차단을 각각 확인한 뒤에만 새 계정을 연다.

정책 변경을 먼저 기록하고 Windows에 적용한 뒤 결과를 재확인한다. 서비스 재시작 시 기록과 실제 계정·세션 상태를 대조해 중단된 전환을 마친다. 서비스 자체가 멈춘 동안 이미 열린 계정이 계속 사용될 위험은 남는다. 자동 재시작과 부팅 직후 로그인 경합을 별도로 시험해야 한다.

### 숙제 사이트 판정

| 검사 대상 | 허용 기준 |
|---|---|
| 첫 화면, 새 창, 리디렉션 | 승인된 HTTPS 호스트와 포트, 필요한 경로만 허용한다. 주소 문자열에 사이트 이름이 포함되는지만 확인하는 방식은 피한다. |
| 로그인, 듣기, 녹음, 제출 | 인증 제공자와 음원 서버 등 필수 출처를 기능별로 등록한다. 파일 선택과 마이크는 필요한 수업에만 허용한다. |
| 삽입 영상과 링크 | YouTube 직접 접속, 단축 링크, 삽입 플레이어, 추천 영상 이동을 각각 시험한다. 수업 자체가 YouTube를 사용한다면 필요한 영상과 자유 탐색이 분리되는지 확인하기 전까지 해당 수업은 미지원으로 표시한다. |
| 그 밖의 경로 | 다른 브라우저, 외부 앱 실행, 임의 다운로드를 기본 거부한다. 승인되지 않은 요청은 부모에게 도메인과 차단 사유만 보여 준다. |

**Edge의 한계** — [URLBlocklist](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies/urlblocklist)에 전체 차단을 설정하고 [URLAllowlist](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-browser-policies/urlallowlist)에 필요한 예외를 둔다. 두 정책은 개인 Microsoft 계정으로 로그인한 프로필에 적용되지 않으며, 페이지를 새로 읽지 않는 JavaScript 이동은 차단에서 빠질 수 있다. 키오스크는 InPrivate로 실행되며 파일 열기·저장 창도 별도 검증이 필요하다. Family Safety의 계정 조건과 혼동하지 않는다.

**WebView2의 한계** — [상위 페이지와 프레임 탐색](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security), 새 창, [웹 리소스 요청](https://learn.microsoft.com/en-us/microsoft-edge/webview2/how-to/webresourcerequested)을 구분해 판정한다. 직접 만든 브라우저에서는 명시적 차단, 용도별 허용, 나머지 거부 순으로 적용한다. [Google OAuth 정책](https://developers.google.com/identity/protocols/oauth2/policies)은 개발자가 제어하는 내장 브라우저로 인증 요청을 보내는 것을 금지한다. Google 로그인이 필수라면 지원되는 일반 브라우저에서 먼저 검증한다.

## 6. 부모 암호와 우회 방지의 범위

검증 목표는 **관리자 권한이 없는 자녀가 정상적인 Windows 환경에서 부모 승인 없이 시간이나 허용 범위를 늘릴 수 없도록 하는 것**이다. 관리자 권한, 복구 키, 외부 부팅, 운영체제 재설치까지 포함한 절대적인 보장은 불가능하다.

- 부모만 관리자 계정을 관리하고 다른 무제한 계정을 자녀가 사용하지 못하게 한다. [Microsoft도 표준 자녀 계정을 권장한다.](https://support.microsoft.com/en-us/family-safety/how-to-connect-a-device-to-a-microsoft-account)
- 관리 앱 전용 부모 암호를 사용한다. Windows 관리자 암호를 자체 화면에서 받지 않는다. [OWASP 저장 지침](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html)에 맞춰 검증된 Argon2id 구현과 개별 솔트를 사용하고 [실패 시 대기 시간](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html)을 늘린다. 승인 후 인증 상태를 남기지 않는다.
- [Windows 화면 잠금](https://learn.microsoft.com/en-us/windows/desktop/api/Winuser/nf-winuser-lockworkstation)은 계정 소유자가 다시 로그인할 수 있다. 전체 화면 창, 단축키 차단, 작업 관리자 숨김만으로도 부모 전용 해제가 보장되지 않는다.
- [BitLocker와 부팅 보호](https://learn.microsoft.com/en-us/windows/security/operating-system-security/data-protection/bitlocker/bitlocker-countermeasures)는 오프라인 변조 위험을 줄인다. 부모가 복구 키를 따로 보관하고, 설정 오류 시 부모 계정에서 복구할 수 있는지 확인한다.

## 7. 개발 전 통과해야 할 시험

| 순서 | 시험 | 통과 기준 |
|---|---|---|
| 1 | 실제 영어 수업 한 회 | 로그인, 듣기, 녹음, 답안 저장, 제출 확인이 모두 성공하고 YouTube 자유 탐색은 막힌다. |
| 2 | 별도 테스트 PC 또는 가상 머신의 일반·숙제 계정 | 숙제 승인 후 일반 앱과 기존 탭에 접근할 수 없다. 만료 후 자녀 암호로 다시 로그인할 수 없고 부모 계정은 정상이다. |
| 3 | 시간 계산 | 일반 60분 중 45분 사용 후 20분 절전하면 15분이 남는다. 일반 0분에서 숙제 30분을 써도 일반 시간은 0분이다. |
| 4 | 권한과 실패 처리 | 알림 앱 종료, 다른 브라우저, 재부팅, 인터넷 단절, 시계 변경, 중복 승인, 서비스 장애를 시험한다. 자녀 권한으로 정책을 바꿀 수 없으며 실패한 통제 항목은 출시 전에 해결한다. |
| 5 | 가정 내 운영 | 자녀별 한도와 계정이 섞이지 않는다. 종료 전 저장 경고가 보이고 부모가 추가·단축·취소·복구를 직접 완료할 수 있다. |

첫 단계에서 확인할 정보는 **자녀 노트북의 Windows 에디션, 영어 숙제 사이트 주소와 로그인 방식, 녹음·업로드·YouTube 영상 필요 여부**다. 이 결과가 브라우저 선택과 계정 분리 방식의 적합성을 결정한다.
