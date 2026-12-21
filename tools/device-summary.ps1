function Get-DeviceSummary {
    param($Data)
    [pscustomobject]@{
        OperatingSystem=$Data.Windows
        Build=$Data.Build
        Edition=$Data.Edition
        Architecture=$Data.Architecture
        TargetPlatform=$Data.TargetPlatform
        X64Shell=$Data.Is64BitProcess
        AdministratorCandidates=if ($Data.MembershipKnown -eq $false) { 'Unknown' } else { @($Data.LocalAccounts | Where-Object {$_.Enabled -and $_.DirectAdministrator}).Count }
        StandardCandidates=if ($Data.MembershipKnown -eq $false) { 'Unknown' } else { @($Data.LocalAccounts | Where-Object {$_.Enabled -and $_.DirectAdministrator -eq $false}).Count }
        Chrome=[bool]@($Data.BrowserExecutables|Where-Object {[IO.Path]::GetFileName($_.Path) -eq 'chrome.exe'}).Count
        Brave=[bool]@($Data.BrowserExecutables|Where-Object {[IO.Path]::GetFileName($_.Path) -eq 'brave.exe'}).Count
        ExistingChromePolicy=$Data.ChromeMachinePolicyPresent
        ChromeEnrollmentHint=$Data.ChromeEnrollmentRegistryHint
        DomainJoined=$Data.DomainJoined
        Mdm=$Data.Mdm
        AppLockerGroupPolicy=$Data.AppLockerGroupPolicy
        AppIdentity=$Data.AppIdService
    }
}
if($MyInvocation.InvocationName -ne '.'){
    $ErrorActionPreference='Stop'
    $info=& "$PSScriptRoot\preflight.ps1" | ConvertFrom-Json
    Get-DeviceSummary $info | Format-List
    if (!$info.TargetPlatform) { 'Target builds: Windows 11 Pro / Education (x64).' }
    if ($info.Mdm -ne 'NotEnrolled' -or $info.AppLockerGroupPolicy -ne 'NoRulesFound') {
        'Review device management and AppLocker before enabling restrictions.'
    }
    if ($info.DomainJoined -or $info.ChromeEnrollmentRegistryHint) {
        'Check organization policies with the device administrator.'
    }
    'Read-only check. Account counts are based on direct membership only.'
    'Confirm separate accounts, Chrome management, and a working recovery path.'
}
