# ManagerPC

Windows 자녀 사용 시간 관리 프로그램의 개발 버전이다. 모의 상태 조회와 별도로 부모 암호 인증과 승인 저장을 구현했다. 아직 실제 사용 시간 제한이나 Windows 정책을 적용하지 않는다.

```powershell
dotnet restore .\ManagerPC.slnx
dotnet build .\ManagerPC.slnx -c Release --no-restore
dotnet test .\ManagerPC.slnx -c Release --no-build
dotnet run --project .\src\ManagerPC.Service\ManagerPC.Service.csproj -- --simulate
```

다른 터미널에서 `dotnet run --project .\src\ManagerPC.Agent\ManagerPC.Agent.csproj`를 실행하면 모의 서비스 상태를 확인한다. 서비스 중지는 Ctrl+C다. 모의 모드는 같은 사용자로 실행하고 승인 원장에 연결하지 않는다.

[부모 인증과 승인 시험](docs/approval.md)에는 별도 승인 서비스의 실행 조건, 명령과 실기 확인 항목을 정리했다. 설치 없이 자동 시험만 실행하려면 다음 명령을 사용한다.

```powershell
dotnet test .\ManagerPC.slnx -c Release --filter FullyQualifiedName~Approval
```

공통 기능의 구현과 남은 작업은 [공통 기능 진행 현황](docs/common-progress.md)을 참고한다.
