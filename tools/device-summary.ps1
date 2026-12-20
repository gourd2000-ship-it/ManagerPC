function Get-DeviceSummary {
    param($Data)
    [pscustomobject]@{
        OperatingSystem=$Data.Windows
        Build=$Data.Build
        X64Shell=$Data.Is64BitProcess
        AdministratorCandidates=@($Data.LocalAccounts | Where-Object {$_.Enabled -and $_.DirectAdministrator}).Count
        StandardCandidates=@($Data.LocalAccounts | Where-Object {$_.Enabled -and !$_.DirectAdministrator}).Count
        Chrome=[bool]@($Data.BrowserExecutables|Where-Object {[IO.Path]::GetFileName($_.Path) -eq 'chrome.exe'}).Count
        Brave=[bool]@($Data.BrowserExecutables|Where-Object {[IO.Path]::GetFileName($_.Path) -eq 'brave.exe'}).Count
        ExistingChromePolicy=$Data.ChromeMachinePolicyPresent
        AppIdentity=$Data.AppIdService
    }
}
if($MyInvocation.InvocationName -ne '.'){
    $ErrorActionPreference='Stop'
    $info=& "$PSScriptRoot\preflight.ps1" | ConvertFrom-Json
    Get-DeviceSummary $info | Format-List
    'Read-only check. Account counts are based on direct membership only.'
    'Confirm separate accounts, Chrome management, and a working recovery path.'
}
