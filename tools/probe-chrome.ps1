#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Ids,[switch]$Export,[switch]$Restore)
. "$PSScriptRoot\policy.ps1"
$accounts=Get-InstallAccounts
if($Restore){
    $backup=Import-Clixml -LiteralPath $BackupFile
    if($backup.Child -ne $accounts.Child -or $backup.Computer -ne $env:COMPUTERNAME){throw 'Backup mismatch.'}
    if(!$backup.Chrome -or (Test-Path -LiteralPath "$Recovery\child-chrome.migrated")){throw 'No legacy Chrome settings to restore.'}
    if($PSCmdlet.ShouldProcess($ChromeKey,'Restore original Chrome settings')){
        foreach($entry in $backup.Chrome){Restore-Values $entry}
    }
    return
}
$sites="$env:ProgramData\ManagerPC.Approval.$($accounts.Child)\sites.json"
if($accounts.ParentStore){$sites="$env:ProgramData\ManagerPC.Parent.$($accounts.Parent)\sites.json"}
$raw=& "$Product\Service\ManagerPC.Service.exe" --policy-json $sites $Ids $Export.ToString().ToLowerInvariant()
if($LASTEXITCODE){throw 'Policy validation failed.'}
$raw
