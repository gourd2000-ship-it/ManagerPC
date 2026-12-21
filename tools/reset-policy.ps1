#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param()
. "$PSScriptRoot\policy.ps1"
$accounts=Get-InstallAccounts -AllowParentOnly
if(!$PSCmdlet.ShouldProcess($Product,'Disable ManagerPC and restore owned settings')){return}
if(Get-Service -Name ManagerPC -ErrorAction SilentlyContinue){
    Set-Service -Name ManagerPC -StartupType Disabled
    Stop-Service -Name ManagerPC -Force
}
if($accounts.Child){
    $ledgerSid=$accounts.Child
    $ledgerPath="$env:ProgramData\ManagerPC.Approval.$ledgerSid"
    if($accounts.ParentStore){
        $ledgerSid=$accounts.Parent
        $ledgerPath="$env:ProgramData\ManagerPC.Parent.$ledgerSid"
    }
    $originals="$ledgerPath\chrome-$($accounts.Child).json"
    if(Test-Path -LiteralPath $originals){
        Use-ChildHive $accounts.Child {
            & "$Product\Service\ManagerPC.Service.exe" --restore-child-chrome $accounts.Child $ledgerSid
            if($LASTEXITCODE -or (Test-Path -LiteralPath $originals)){throw 'Child Chrome recovery failed.'}
        }
    }
}
if(!(Test-Path -LiteralPath $BackupFile)){return}
$backup=Import-Clixml -LiteralPath $BackupFile
if($backup.Child -ne $accounts.Child -or $backup.Computer -ne $env:COMPUTERNAME){throw 'Backup is for another device or account.'}
if(!(Test-Path -LiteralPath "$Recovery\child-chrome.migrated")){
    foreach($entry in $backup.Chrome){Restore-Values $entry}
}
Use-ChildHive $backup.Child {foreach($entry in $backup.User){Restore-Values $entry}}
[xml]$current=Get-AppLockerPolicy -Local -Xml
$ids=@()
foreach($mode in @('AuditOnly','Enabled')){
    $file="$Recovery\$mode.xml"
    if(Test-Path -LiteralPath $file){
        [xml]$xml=Get-Content -LiteralPath $file -Raw
        $ids+=@($xml.SelectNodes('//*[@Action]') | ForEach-Object {$_.Id})
    }
}
$other=@($current.SelectNodes('//*[@Action]') | Where-Object {$_.Id -notin $ids})
if(!$other.Count){
    ([xml]$backup.Original).Save("$Recovery\restore.xml")
}else{
    foreach($node in @($current.SelectNodes('//*[@Action]'))){
        if($node.Id -in $ids){[void]$node.ParentNode.RemoveChild($node)}
    }
    $current.Save("$Recovery\restore.xml")
}
if($ids.Count){Set-AppLockerPolicy -XmlPolicy "$Recovery\restore.xml"}
'ManagerPC stopped. Sign out of the child account and sign back in.'
