[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\platform.ps1"
$platform = Get-ManagerPCPlatform
$membershipKnown = $true
try {
    $adminSids = @(Get-LocalGroupMember -SID 'S-1-5-32-544' -ErrorAction Stop |
        ForEach-Object { $_.SID.Value })
} catch {
    $membershipKnown = $false
}
$accounts = @(Get-LocalUser | ForEach-Object {
    [pscustomobject]@{
        Name = $_.Name
        Enabled = $_.Enabled
        Sid = $_.SID.Value
        DirectAdministrator = if ($membershipKnown) { $adminSids -contains $_.SID.Value } else { $null }
    }
})
$identityService = Get-Service -Name AppIDSvc -ErrorAction SilentlyContinue
$appLocker = 'Unknown'
try {
    [xml]$effective = Get-AppLockerPolicy -Effective -Xml -ErrorAction Stop
    if ($effective.AppLockerPolicy) {
        $appLocker = if ($effective.SelectNodes('//*[@Action]').Count) { 'RulesPresent' } else { 'NoRulesFound' }
    }
} catch { $appLocker = 'Unknown' }
$browserPaths = @(
    "$env:ProgramFiles\Google\Chrome\Application\chrome.exe",
    "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe",
    "$env:ProgramFiles\BraveSoftware\Brave-Browser\Application\brave.exe",
    "${env:ProgramFiles(x86)}\BraveSoftware\Brave-Browser\Application\brave.exe"
)
$browsers = @($browserPaths | Where-Object { Test-Path -LiteralPath $_ } |
    ForEach-Object {
        $file = Get-Item -LiteralPath $_
        [pscustomobject]@{ Path = $file.FullName; Version = $file.VersionInfo.ProductVersion }
    })

[pscustomobject]@{
    Windows = $platform.Windows
    Build = $platform.Build
    Edition = $platform.Edition
    Architecture = $platform.Architecture
    TargetPlatform = $platform.TargetPlatform
    DomainJoined = $platform.DomainJoined
    Mdm = $platform.Mdm
    AppLockerGroupPolicy = $appLocker
    MembershipKnown = $membershipKnown
    ChromeMachinePolicyPresent = $platform.ChromeMachinePolicyPresent
    ChromeEnrollmentRegistryHint = $platform.ChromeEnrollmentRegistryHint
    AppIdService = [string]$identityService.Status
    Is64BitProcess = [Environment]::Is64BitProcess
    ManualChecks = @('chrome://management','chrome://policy','Parent Brave or Edge','Child standard user')
    BrowserExecutables = $browsers
    LocalAccounts = $accounts
    Note = 'DirectAdministrator only checks direct local group membership. Browser usage and Chrome management enrollment are not determined.'
} | ConvertTo-Json -Depth 5
