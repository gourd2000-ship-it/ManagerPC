#Requires -RunAsAdministrator
[CmdletBinding()]
param([int]$Minutes=30)
. "$PSScriptRoot\policy.ps1"
$accounts=Get-InstallAccounts
$start=(Get-Date).AddMinutes(-$Minutes)
foreach($log in @('EXE and DLL','MSI and Script','Packaged app-Execution')){
    $events=@(Get-WinEvent -FilterHashtable @{LogName="Microsoft-Windows-AppLocker/$log";StartTime=$start} -ErrorAction SilentlyContinue)
    $events | Where-Object {($_.UserId.Value -eq $accounts.Child -or $_.ToXml().Contains($accounts.Child))} |
        Group-Object Id | Select-Object @{Name='Log';Expression={$log}},Name,Count
}
Get-Service -Name AppIDSvc,ManagerPC | Select-Object Name,Status
