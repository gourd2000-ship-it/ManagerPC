[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$systemInfo = Get-CimInstance -ClassName Win32_OperatingSystem
$computerInfo = Get-CimInstance -ClassName Win32_ComputerSystem
$adminSids = @(Get-LocalGroupMember -SID 'S-1-5-32-544' -ErrorAction Stop |
    ForEach-Object { $_.SID.Value })
$accounts = @(Get-LocalUser | ForEach-Object {
    [pscustomobject]@{
        Name = $_.Name
        Enabled = $_.Enabled
        Sid = $_.SID.Value
        DirectAdministrator = $adminSids -contains $_.SID.Value
    }
})
$chromePolicyPath = 'HKLM:\SOFTWARE\Policies\Google\Chrome'
$chromePolicyPresent = Test-Path -LiteralPath $chromePolicyPath
$chromeManagedHint = (Test-Path -LiteralPath 'HKLM:\SOFTWARE\Google\Chrome\Enrollment') -or
    ($chromePolicyPresent -and $null -ne (Get-ItemProperty -LiteralPath $chromePolicyPath).CloudManagementEnrollmentToken)
$identityService = Get-Service -Name AppIDSvc -ErrorAction SilentlyContinue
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
    Windows = $systemInfo.Caption
    Build = $systemInfo.BuildNumber
    DomainJoined = $computerInfo.PartOfDomain
    ChromeMachinePolicyPresent = $chromePolicyPresent
    ChromeEnrollmentRegistryHint = $chromeManagedHint
    AppIdService = [string]$identityService.Status
    Is64BitProcess = [Environment]::Is64BitProcess
    ManualChecks = @('chrome://management','chrome://policy','Parent Brave or Edge','Child standard user')
    BrowserExecutables = $browsers
    LocalAccounts = $accounts
    Note = 'DirectAdministrator only checks direct local group membership. Browser usage and Chrome management enrollment are not determined.'
} | ConvertTo-Json -Depth 5
