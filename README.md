# ManagerPC v2.2

Windows 11 Pro 노트북에서 부모가 자녀의 일반 사용 시간과 숙제 범위를 관리하는 개발용 시험본이다. 부모용 WPF Admin, 자녀용 WPF Agent, Windows 서비스, 공통 계산 모듈과 테스트로 구성한다. 두 대의 실제 노트북에 대한 인수는 완료되지 않았다.

## 가장 먼저 실행할 것은 미리보기

빌드한 ZIP을 풀고 `preview.cmd`를 연다. 두 화면 모두 시험 계정으로 실행하며 실제 앱이나 Windows 정책을 변경하지 않는다. 시험용 암호만 입력한다. 부모 화면에서 오늘 시간과 사이트를 정하고 자녀 화면에서 일반 연장 또는 숙제를 승인한다.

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
