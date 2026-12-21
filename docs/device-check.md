# 기기 사전 확인

1번 Windows 11 Pro와 2번 Windows 11 Education에서 각각 `check-pc.cmd`를 실행한다. 공유할 때는 계정 이름과 SID가 빠진 이 요약을 사용한다. `TargetPlatform`은 Windows 11 클라이언트 빌드, 제품 SKU, x64 프로세서를 기준으로 계산한다. [결과별 조치](installation.md#두-노트북에서-각각-확인할-사항)

[Microsoft의 AppLocker 요구 사항](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/applocker/requirements-to-use-applocker)에 따르면 Windows 11은 에디션에 관계없이 AppLocker를 지원한다. [Get-AppLockerPolicy](https://learn.microsoft.com/en-us/powershell/module/applocker/get-applockerpolicy?view=windowsserver2025-ps)는 그룹 정책만 조회하므로 [기기 관리 등록 API](https://learn.microsoft.com/en-us/windows/win32/api/mdmregistration/nf-mdmregistration-isdeviceregisteredwithmanagement)를 별도로 호출한다. 등록 사용자의 이름은 요청하지 않는다. `NotEnrolled`와 `NoRulesFound`만으로 조직 정책이 전혀 없다고 단정할 수 없다.

`powershell -NoProfile -File .\tools\preflight.ps1`은 OS, 로컬 계정, 직접 관리자 그룹 가입, 설치된 브라우저 및 HKLM Chrome 정책 키 존재 여부를 읽는다. 정책 값, 비밀번호 및 학습 기록은 출력하지 않는다.

확인 결과만으로 부모·자녀 계정, 간접 관리자 권한, 부모의 실제 브라우저 사용 습관이나 Chrome 관리 등록 여부를 확정할 수 없다. 두 노트북에서 확인해 A02에 기록한다. 결과에는 계정 이름과 SID가 포함되므로 외부 공유 전에 제거한다.
