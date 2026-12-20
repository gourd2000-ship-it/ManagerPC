# ManagerPC

Windows 자녀 사용 시간 관리 프로그램의 개발용 구조다. 현재 모의 상태 조회만 동작한다. 시간 제한이나 Windows 정책을 적용하지 않는다.

```powershell
dotnet restore .\ManagerPC.slnx
dotnet build .\ManagerPC.slnx -c Release --no-restore
dotnet test .\ManagerPC.slnx -c Release --no-build
dotnet run --project .\src\ManagerPC.Service\ManagerPC.Service.csproj -- --simulate
```

다른 터미널에서 `dotnet run --project .\src\ManagerPC.Agent\ManagerPC.Agent.csproj`를 실행하면 모의 서비스 상태를 확인한다. 서비스 중지는 Ctrl+C다. 같은 사용자로 실행하는 개발용 통신이며 실제 서비스의 계정 간 통신과 권한 검증은 아직 구현되지 않았다.

공통 기능의 구현과 남은 작업은 [공통 기능 진행 현황](docs/common-progress.md)을 참고한다.
