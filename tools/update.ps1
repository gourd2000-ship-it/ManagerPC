[CmdletBinding()]
param([string]$CallerSid)
$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
$source = Split-Path $PSScriptRoot
. "$PSScriptRoot\policy.ps1"
$accounts = Get-InstallAccounts -AllowParentOnly
if ($identity.User.Value -ne $accounts.Parent -or ($CallerSid -and $CallerSid -ne $accounts.Parent)) {
    throw '설치한 부모 계정으로 실행하세요.'
}
if ((Get-Item -LiteralPath $Product).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or $source -eq $Product) {
    throw '압축을 새 폴더에 풀고 update.cmd를 실행하세요.'
}
$parts = @('Service','Admin','Agent')
foreach ($part in $parts) {
    if (!(Test-Path -LiteralPath "$source\$part\ManagerPC.$part.exe" -PathType Leaf) -or
        (Get-Item -LiteralPath "$Product\$part").Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
        throw '업데이트 패키지 또는 설치 경로를 확인하세요.'
    }
}
if (Get-Process -Name ManagerPC.Admin,ManagerPC.Agent -ErrorAction SilentlyContinue) {
    throw '부모 관리와 미리보기 창을 닫고 자녀 창이 실행 중이면 자녀를 로그오프한 뒤 다시 실행하세요.'
}
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($CallerSid) { throw '관리자 권한이 필요합니다.' }
    $arguments = @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"' + $PSCommandPath + '"'),'-CallerSid',$identity.User.Value)
    $worker = Start-Process -FilePath "$PSHOME\powershell.exe" -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
    if ($worker.ExitCode) { throw '업데이트에 실패했습니다. 서비스 상태와 설치 경로를 확인하세요.' }
    exit 0
}
$service = Get-CimInstance Win32_Service -Filter "Name='ManagerPC'"
if (!$service.PathName.StartsWith('"'+$Product+'\Service\ManagerPC.Service.exe" ') -or $service.State -ne 'Running') {
    throw '기존 ManagerPC 서비스가 실행 중인지 확인하세요.'
}
$migration = "$Recovery\child-chrome.migrated"
$legacy = $null
if ($service.PathName.Contains(' --managed-service ') -and !(Test-Path -LiteralPath $migration)) {
    $legacy = Import-Clixml -LiteralPath $BackupFile
    if ($legacy.Child -ne $accounts.Child -or $legacy.Computer -ne $env:COMPUTERNAME) { throw 'Backup mismatch.' }
}
if (!(Test-Path -LiteralPath "$source\tools\reset-policy.ps1") -or
    (Get-Item -LiteralPath "$Product\tools").Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
    throw 'Check recovery tools.'
}
$parts += 'tools'
# Stage on the installation volume. Keep account settings, recovery data and the service command intact.
$stage = Join-Path $Product ('Update-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$stage\new","$stage\previous" | Out-Null
foreach ($part in $parts) {
    Copy-Item -LiteralPath "$source\$part" -Destination "$stage\new" -Recurse
}
function Stop-ManagerPCForUpdate {
    # SCM may report Stopped before the worker releases its executable and DLLs.
    $running = Get-CimInstance Win32_Service -Filter "Name='ManagerPC'"
    $workerProcess = if ($running.ProcessId) { Get-Process -Id $running.ProcessId -ErrorAction SilentlyContinue }
    Stop-Service ManagerPC
    if ($workerProcess) { $null = $workerProcess.WaitForExit(10000) }
}
function Move-ManagerPCPart([string]$From, [string]$To) {
    $root = [IO.Path]::GetFullPath($Product) + '\'
    foreach ($path in @($From,$To)) {
        if (![IO.Path]::GetFullPath($path).StartsWith($root,[StringComparison]::OrdinalIgnoreCase)) {
            throw 'Invalid update path.'
        }
    }
    for ($attempt = 0; ; $attempt++) {
        try { [IO.Directory]::Move($From,$To); return }
        catch [IO.IOException], [UnauthorizedAccessException] {
            if ($attempt -ge 12) { throw }
            Start-Sleep -Milliseconds 500
        }
    }
}
try {
    Stop-ManagerPCForUpdate
    foreach ($part in $parts) {
        Move-ManagerPCPart "$Product\$part" "$stage\previous\$part"
        Move-ManagerPCPart "$stage\new\$part" "$Product\$part"
    }
    if ($legacy.Chrome) {
        foreach ($entry in $legacy.Chrome) { Restore-Values $entry }
    }
    Start-Service ManagerPC
    Start-Sleep -Seconds 3
    $state = & "$Product\Service\ManagerPC.Service.exe" --approval parent-status | ConvertFrom-Json
    if ($LASTEXITCODE -or $null -eq $state.canChangeHomeworkLimit) { throw '서비스 응답을 확인할 수 없습니다.' }
    if ($legacy.Chrome) { New-Item -ItemType File -Path $migration | Out-Null }
} catch {
    $failure = $_
    Stop-ManagerPCForUpdate
    foreach ($part in $parts) {
        if (Test-Path -LiteralPath "$stage\previous\$part") {
            if (Test-Path -LiteralPath "$Product\$part") {
                Move-ManagerPCPart "$Product\$part" "$stage\new\$part"
            }
            Move-ManagerPCPart "$stage\previous\$part" "$Product\$part"
        }
    }
    Start-Service ManagerPC
    Set-Content -LiteralPath "$stage\failure.log" -Value @($failure.Exception.Message, $failure.ScriptStackTrace) -Encoding UTF8
    throw
}
Remove-StaleUpdateStages -Root $Product -CurrentStage $stage
