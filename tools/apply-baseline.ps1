#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([ValidateSet('AuditOnly','Enabled')][string]$Mode='AuditOnly',[switch]$VerifiedAudit,[switch]$VerifiedChrome)
. "$PSScriptRoot\policy.ps1"
$accounts=Get-InstallAccounts
Assert-LocalPolicyControl
$backup=Import-Clixml -LiteralPath $BackupFile
if($accounts.Child -ne $backup.Child -or $backup.Computer -ne $env:COMPUTERNAME){throw 'Backup mismatch.'}
if($Mode -eq 'Enabled' -and (!$VerifiedAudit -or !$VerifiedChrome -or !(Test-Path -LiteralPath "$Recovery\AuditOnly.xml"))){throw 'Verify audit logs, browser compatibility and recovery before enabling.'}
if((Get-Service -Name AppIDSvc).Status -ne 'Running'){throw 'Application Identity service must be running.'}
$allowed=@()
foreach($stage in @('AuditOnly','Enabled')){
    if(Test-Path -LiteralPath "$Recovery\$stage.xml"){
        [xml]$previous=Get-Content -LiteralPath "$Recovery\$stage.xml" -Raw
        $allowed+=@($previous.SelectNodes('//*[@Action]')|ForEach-Object {$_.Id})
    }
}
[xml]$current=Get-AppLockerPolicy -Effective -Xml
[xml]$local=Get-AppLockerPolicy -Local -Xml
foreach($existing in @($current,$local)){
    if(!$existing.AppLockerPolicy){throw 'Cannot confirm AppLocker policy.'}
    if(@($existing.SelectNodes('//*[@Action]')|Where-Object {$_.Id -notin $allowed}).Count){throw 'Another AppLocker policy was detected.'}
}
if(!$PSCmdlet.ShouldProcess($accounts.Child,"Apply $Mode policy")){return}
if(Test-Path -LiteralPath "$Recovery\$Mode.xml"){throw 'This stage was already prepared. Check the existing installation first.'}
[xml]$policy=New-ChildRules -Sid $accounts.Child -Mode $Mode
$policy.Save("$Recovery\$Mode.xml")
try{
    Set-AppLockerPolicy -XmlPolicy "$Recovery\$Mode.xml"
    if($Mode -eq 'Enabled'){
        Use-ChildHive $accounts.Child {
            foreach($suffix in $ChildValues.Keys){
                $key=[Microsoft.Win32.Registry]::Users.CreateSubKey("$($accounts.Child)\$suffix")
                try{foreach($setting in $ChildValues[$suffix].GetEnumerator()){$key.SetValue($setting.Key,$setting.Value)}}finally{$key.Dispose()}
            }
        }
        & "$PSScriptRoot\register-service.ps1" -Managed
    }
}catch{
    & "$PSScriptRoot\reset-policy.ps1"
    throw
}
