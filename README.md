# ManagerPC v2.2

Windows 11 Pro와 Education x64에서 부모가 자녀의 일반 사용 시간과 숙제 범위를 관리하는 개발용 시험본이다. 부모용 WPF Admin, 자녀용 WPF Agent, Windows 서비스, 공통 계산 모듈과 테스트로 구성한다. 두 대의 실제 노트북에 대한 인수는 완료되지 않았다.

두 노트북에서 같은 ZIP을 사용한다. 각 기기에서 `check-pc.cmd`로 Windows 에디션과 학교·기관 관리 여부를 먼저 확인하고 부모를 별도로 등록한다. 기기 관리(MDM) 등록이 감지되거나 등록 여부를 확인할 수 없으면 관찰 모드까지만 진행한다. [사전 점검 결과 해석](docs/device-check.md)

기존 설치는 부모 계정에서 새 패키지의 **update.cmd**를 실행한다. 부모 관리에서 **시간 제한 켜기**를 선택하면 사용 가능한 시간이 없을 때 자녀 화면을 잠그고 일반 앱을 닫는다. 숙제 중 부모 계정으로 전환하면 남은 숙제 시간이 멈춘다. [업데이트와 시간 제한 안내](docs/installation.md)

**부모 관리 → 학습 사이트 → 숙제 전용 제한 켜기**를 선택하면 숙제 중 자녀 Chrome에서 승인한 사이트만 열고 다른 일반 앱을 닫는다. 부모는 Chrome을 포함해 모든 브라우저와 앱을 계속 쓸 수 있다. 리틀팍스 어학원을 활성화하면 `https://school.littlefox.co.kr`에 자녀 Chrome에서 마이크를 자동 허용한다.

숙제 전용 제한을 켜면 자녀가 부모 암호 없이 숙제를 시작하고, 시간을 연장·단축하거나 일찍 끝낼 수 있다. 숙제 중에는 일반 시간이 줄지 않는다. 시간이 다 되면 자동으로 종료되며 다시 시작할 수 있다. 숙제에는 하루 총량이나 횟수 제한이 없다. 일반 시간 추가와 진행 중인 숙제의 사이트·내보내기 변경에는 부모 암호가 필요하다.

일반 사용 중에는 자녀 화면의 **오늘 일반 시간 추가**에서 부모가 앱 전용 암호로 당일 한도를 늘릴 수 있다. **부모 관리 → 활동 대시보드 → 기록 켜기**를 선택하면 이후의 일반 사용 앱, 사용 시간, 확인 가능한 사이트 도메인과 앱 차단 내역을 이 PC에 30일간 기록한다. 기본값은 꺼짐이다. [활동 기록 범위와 설정](docs/installation.md#일반-시간-추가와-활동-대시보드)

자녀가 쉬고 싶을 때는 일반 사용과 숙제 중 **일시정지 · 잠금**을 누른다. Windows 화면이 잠기고 자녀가 잠금을 풀면 다시 시작한다. 두 모드 모두 절전과 화면 꺼짐 구간을 제외한다. [일시정지와 절전 안내](docs/installation.md#잠깐-쉬기와-노트북-절전)

## 가장 먼저 실행할 것은 미리보기

빌드한 ZIP을 풀고 `preview.cmd`를 연다. 두 화면 모두 시험 계정으로 실행하며 실제 앱이나 Windows 정책을 변경하지 않는다. 시험용 암호만 입력한다. 부모 화면에서 오늘 시간과 사이트를 정하고 자녀 화면에서 일반 연장 또는 숙제를 승인한다. 두 창을 닫으면 임시 서비스도 종료된다.

부모 관리자 계정에서 배포 폴더의 `install.cmd`를 실행한다. 현재 Windows 계정을 확인하고 앱 전용 암호를 두 번 입력해 관리자를 먼저 등록한다. 이후 부모 화면의 **자녀 계정 연결**에서 기존 표준 계정을 선택하거나 새로 만든다. 관찰 모드는 사용 시간을 기록하며 앱을 차단하지 않는다. 독립 복구는 `recover.cmd`, 제거는 `uninstall.cmd`로 실행한다.

[설치 및 복구 설명서](docs/installation.md) · [개발 현황](docs/common-progress.md) · [인수 기록지](docs/acceptance/pc1.md) · [전체 작업 목록](tasks/todo.md)

## Windows 개발 환경

.NET 10 SDK로 다음 명령을 저장소 루트에서 실행한다. 테스트는 현재 사용자의 임시 레지스트리 키와 임시 DB를 사용하고 기기 정책을 변경하지 않는다.

```powershell
dotnet restore .\ManagerPC.slnx
dotnet build .\ManagerPC.slnx -c Release --no-restore
dotnet test .\ManagerPC.slnx -c Release --no-build
.\tools\test-tools.ps1
.\tools\package.ps1
```

패키지 도구는 .NET 런타임을 포함한 Windows x64 빌드를 만들고 미리보기 통신과 종료를 시험한다. 결과는 `artifacts` 아래에 있으며 Git에 포함하지 않는다.

개발 환경에서는 각각 다른 터미널에서 서비스, Admin, Agent 순서로 실행할 수도 있다.

```powershell
dotnet run --project src/ManagerPC.Service -- --preview
dotnet run --project src/ManagerPC.Admin -- --preview
dotnet run --project src/ManagerPC.Agent -- --preview
```

기존 연결 시험은 서비스와 Agent에 각각 `--simulate`를 지정한다. 실제 계정의 승인 원장은 독립된 Windows 서비스에서 관리한다. [인증 시험](docs/approval.md)을 참고한다.
