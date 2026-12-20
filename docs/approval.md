# 부모 인증과 승인 저장 시험

승인 서비스는 추가 시간과 숙제 종료 시각, 허용 사이트, 내보내기 선택을 저장한다. 현재 WPF 화면은 별도 Windows 서비스 또는 임시 미리보기 원장에 연결된다. 운영 단계별 차이는 [설치 및 복구](installation.md)에서 확인한다.

## 설치 없이 확인하기

```powershell
dotnet test .\ManagerPC.slnx -c Release --filter FullyQualifiedName~Approval
```

Windows에서 임시 SQLite DB와 임의 이름의 로컬 Named Pipe를 사용한다. 현재 계정의 토큰으로 실제 통신을 시험하고 활성 세션 번호를 주입한다. 부모와 자녀의 권한을 따로 시험하며 Windows 계정 생성이나 시스템 정책 변경은 하지 않는다.

## 서비스 실행 조건

Windows 서비스 관리자에서 LocalSystem으로 실행하는 `ManagerPC` 서비스의 인자는 `--approval-service <부모 SID> <자녀 SID>` 순서다. 부모는 로컬 관리자, 자녀는 별도의 로컬 표준 사용자로 준비한다. 서비스는 두 SID가 계정 형식이며 서로 다른지 확인한다. 관리자 그룹 소속과 실제 계정 역할은 A02에서 확인해야 한다. 설치 도구에서 자녀 계정 이름을 지정하고, 부모 화면에서 대상 계정을 확인한다. 일반 터미널에서 해당 인자로 실행하면 거부한다.

- 자녀별 데이터 폴더는 `%ProgramData%\ManagerPC.Approval.<자녀 SID>`다. SYSTEM과 로컬 관리자만 접근하도록 생성한다. 기존 폴더 권한에 문제가 있으면 변경하지 않고 기동을 중단한다.
- 첫 실행에는 리틀팍스와 캔바 후보가 비활성으로 등록된다. 아래 예시는 승인 로직만 시험하는 가상 주소다. 실제 리틀팍스·캔바 호스트와 녹음 권한은 A05에서 검증한다.
- 서비스는 검증 후 저장한 사이트 규칙을 기준으로 승인한다. 사이트 ID는 한글을 포함한 문자, 숫자, 밑줄, 하이픈으로 최대 64자다. 승인 상태 조회 시 비활성·삭제·변경된 규칙을 기존 승인에서 제외하고 내보내기 자격도 다시 계산한다. 잘못된 편집본은 거부하고 원장에 저장한 마지막 정상본을 유지한다.

```json
{
  "schemaVersion": 1,
  "sites": [
    {
      "id": "fox", "name": "리틀팍스 시험", "enabled": true, "allowExport": false,
      "startUrl": "https://fox.example/", "allowedUrls": ["https://fox.example/"], "microphoneOrigins": []
    },
    {
      "id": "canva", "name": "캔바 시험", "enabled": true, "allowExport": true,
      "startUrl": "https://canva.example/", "allowedUrls": ["https://canva.example/"], "microphoneOrigins": []
    }
  ]
}
```

## 서비스 기동 후 개발용 명령

배포된 실행 파일 폴더에서 명령 앞에 `.\ManagerPC.Service.exe --approval`을 붙인다. 예를 들어 부모 계정에서 `.\ManagerPC.Service.exe --approval password`로 앱 암호를 등록한다. 암호를 옵션으로 넘기지 않는다. 자녀 화면에서 승인할 때 부모가 콘솔에 직접 입력한다. Windows 보안 데스크톱의 입력 보호는 제공하지 않는다.

| 로그인 계정 | 명령 | 확인할 결과 |
|---|---|---|
| 부모 | `password` | 암호를 두 번 입력한다. 변경하면 남은 숙제와 추가분이 취소된다. |
| 부모 | `audit` | 최근 100건을 최신순으로 확인한다. |
| 자녀 | `status` | 암호 등록 여부, 한국 날짜 기준 당일 추가 초, 숙제와 다음 인증 가능 시각을 확인한다. 추가 초는 일반 잔여 시간이 아니다. |
| 자녀 | `general 10` | 부모 암호로 오늘 한도에 600초를 더한다. |
| 자녀 | `homework 40 fox,canva --export` | 두 사이트를 40분 승인한다. 내보내기는 기본 꺼짐이며 허용 가능한 사이트가 필요하다. |
| 자녀 | `sites fox` | 기존 종료 시각을 유지하고 내보내기를 해제한다. |
| 자녀 | `extend 10`, `shorten 5`, `cancel` | 매번 재인증하고 숙제를 연장·단축·취소한다. |

승인마다 새 GUID를 만든다. 같은 요청 ID를 재전송하면 `Duplicate`가 반환되고 추가 지급이나 실패 횟수 증가는 없다. 콘솔을 새로 실행하면 새 ID를 발급하므로 응답이 유실되면 먼저 `status` 또는 `audit`을 확인한다.

[Argon2id](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) 설정은 메모리 19 MiB, 반복 2회, 병렬도 1이다. 암호를 저장할 때마다 16바이트 무작위 솔트를 만든다. 연속 5회 실패 시 5초부터 대기를 두 배씩 늘려 최대 300초로 제한한다. 대기 중에는 검증하지 않는다. 인증 성공 시 실패 횟수를 초기화한다.

## 대상 기기에서 남은 검증

1. 부모 계정에서 등록 후 자녀 계정으로 전환한다. 자녀의 암호 재설정과 감사 조회, DB·WAL·사이트 파일 쓰기가 거부되는지 확인한다.
2. 비활성 세션과 원격 연결이 거부되는지 확인한다. 자녀 계정에서는 현장 승인과 상태 조회를 확인한다.
3. 잘못된 암호를 5회 입력한 후 실제 서비스를 재시작해 대기 종료 시각을 대조한다. 숙제 중 계정 전환과 서비스 재시작 후 종료 시각도 대조한다.
4. 부모 계정에서 암호 변경 후 기존 승인 회수와 구 암호 거부를 확인한다. 실제 제한과 브라우저 정책은 별도 인수 시험에서 확인한다.
