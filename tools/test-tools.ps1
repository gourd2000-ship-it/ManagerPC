[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
foreach($item in Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.ps1'){
    $errors=$null
    [void][System.Management.Automation.Language.Parser]::ParseFile($item.FullName,[ref]$null,[ref]$errors)
    if($errors){throw "$item $errors"}
}
. "$PSScriptRoot\device-summary.ps1"
$fake=[pscustomobject]@{Windows='Windows 11 Pro';Build='123';Is64BitProcess=$true;ChromeMachinePolicyPresent=$true;AppIdService='Stopped';LocalAccounts=@([pscustomobject]@{Name='private-user';Sid='S-1-5-123';Enabled=$true;DirectAdministrator=$false});BrowserExecutables=@([pscustomobject]@{Path='C:\private-user\chrome.exe';Version='1'})}
$summary=Get-DeviceSummary $fake
if(($summary | Out-String) -match 'private-user|S-1-5-123' -or $summary.StandardCandidates -ne 1 -or $summary.Brave -or !$summary.Chrome){throw 'Summary leaked identifiers or miscounted accounts'}
. "$PSScriptRoot\policy.ps1"
$sid='S-1-5-21-100-200-300-1001'
foreach($mode in @('AuditOnly','Enabled')){
    [xml]$rules=New-ChildRules -Sid $sid -Mode $mode
    if($rules.AppLockerPolicy.RuleCollection.Count -ne 4){throw 'Collections missing'}
    foreach($rule in $rules.SelectNodes('//*[@Action="Deny"]')){
        if($rule.UserOrGroupSid -ne $sid){throw 'Unscoped rule'}
        [void][guid]::Parse($rule.Id)
    }
    if(!$rules.OuterXml.Contains('msedge.exe') -or !$rules.OuterXml.Contains('WindowsStore')){throw 'Missing app rule'}
}
$path='Software\ManagerPC-BackupTest-'+[guid]::NewGuid().ToString('N')
try{
    $key=[Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($path)
    $key.SetValue('Keep',77)
    $key.SetValue('Owned','old')
    $key.Dispose()
    $backup=Get-Values -Hive CurrentUser -Path $path -Names @('Owned','New')
    $backup=[Management.Automation.PSSerializer]::Deserialize([Management.Automation.PSSerializer]::Serialize($backup,12))
    $absent=Get-Values -Hive CurrentUser -Path "$path\Missing" -Names @('1') -List
    $key=[Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($path)
    $key.SetValue('Owned','edited')
    $key.SetValue('Keep',99)
    $key.SetValue('New',12)
    $list=$key.CreateSubKey('Missing');$list.SetValue('2','test');$list.Dispose()
    $key.Dispose()
    1..2 | ForEach-Object {Restore-Values $backup;Restore-Values $absent}
    $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($path)
    if($key.GetValue('Keep') -ne 99 -or $key.GetValue('Owned') -ne 'old' -or $key.GetValue('New') -or $key.SubKeyCount){throw 'Restore mismatch'}
    $key.Dispose()
}finally{[Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($path,$false)}
$stageRoot=Join-Path ([IO.Path]::GetTempPath()) ('ManagerPC-StageTest-'+[guid]::NewGuid().ToString('N'))
try{
    New-Item -ItemType Directory -Path "$stageRoot\Update-current","$stageRoot\Update-old","$stageRoot\Update-failed","$stageRoot\Service" | Out-Null
    Set-Content -LiteralPath "$stageRoot\Update-failed\failure.log" -Value 'boom'
    Remove-StaleUpdateStages -Root $stageRoot -CurrentStage "$stageRoot\Update-current"
    if((Test-Path -LiteralPath "$stageRoot\Update-current") -or (Test-Path -LiteralPath "$stageRoot\Update-old")){throw 'Stale update stage not removed'}
    if(!(Test-Path -LiteralPath "$stageRoot\Update-failed") -or !(Test-Path -LiteralPath "$stageRoot\Service")){throw 'Protected stage or product folder removed'}
}finally{Remove-Item -LiteralPath $stageRoot -Recurse -Force -ErrorAction SilentlyContinue}
'Script checks passed'
