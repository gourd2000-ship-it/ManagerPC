#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Ids,[switch]$Export,[switch]$Apply,[switch]$Restore)
. "$PSScriptRoot\policy.ps1"
$accounts=Get-InstallAccounts
$backup=Import-Clixml -LiteralPath $BackupFile
if($backup.Child -ne $accounts.Child -or $backup.Computer -ne $env:COMPUTERNAME){throw 'Backup mismatch.'}
if(Test-Path -LiteralPath "$Recovery\Enabled.xml"){throw 'Stop managed operation and use reset-policy.ps1 first.'}
if($Apply -or $Restore){
    if(Get-Process -Name chrome -ErrorAction SilentlyContinue){throw 'Save all work and close Chrome in all accounts first.'}
}
if($Restore){
    if($PSCmdlet.ShouldProcess($ChromeKey,'Restore original Chrome settings')){
        foreach($entry in $backup.Chrome){Restore-Values $entry}
    }
    return
}
if($Apply){Assert-LocalPolicyControl}
$sites="$env:ProgramData\ManagerPC.Approval.$($accounts.Child)\sites.json"
if($accounts.ParentStore){$sites="$env:ProgramData\ManagerPC.Parent.$($accounts.Parent)\sites.json"}
$raw=& "$Product\Service\ManagerPC.Service.exe" --policy-json $sites $Ids $Export.ToString().ToLowerInvariant()
if($LASTEXITCODE){throw 'Policy validation failed.'}
$raw
if(!$Apply -or !$PSCmdlet.ShouldProcess($ChromeKey,'Write device-wide Chrome test policy')){return}
$policy=$raw|ConvertFrom-Json
$key=[Microsoft.Win32.Registry]::LocalMachine.CreateSubKey($ChromeKey)
try{
    foreach($name in $ChromeValues){
        $value=$policy.Values.$name
        if($value -isnot [string]){$value=[int]$value}
        $key.SetValue($name,$value)
    }
    foreach($name in $ChromeLists){
        $list=$key.CreateSubKey($name)
        try{
            foreach($index in $list.GetValueNames()){if($index -match '^[0-9]+$'){$list.DeleteValue($index)}}
            $n=1
            foreach($url in $policy.Lists.$name){$list.SetValue([string]$n,[string]$url);$n++}
        }finally{$list.Dispose()}
    }
}finally{$key.Dispose()}
'Verify chrome://policy, startup tabs, recording, saving, downloads and embedded media. Restore after the trial.'
