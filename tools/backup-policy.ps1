#Requires -RunAsAdministrator
[CmdletBinding()]
param()
. "$PSScriptRoot\policy.ps1"
$accounts=Get-InstallAccounts
if(Test-Path -LiteralPath $BackupFile){throw 'Original backup exists. Never overwrite the recovery baseline.'}
[xml]$effective=Get-AppLockerPolicy -Effective -Xml
[xml]$original=Get-AppLockerPolicy -Local -Xml
if($effective.SelectNodes('//*[@Action]').Count -or $original.SelectNodes('//*[@Action]').Count){throw 'Existing AppLocker policy detected. Do not overwrite it.'}
$chrome=@(foreach($list in $ChromeLists){Get-Values -Hive LocalMachine -Path "$ChromeKey\$list" -List})
$chrome+=Get-Values -Hive LocalMachine -Path $ChromeKey -Names $ChromeValues
$child=Use-ChildHive $accounts.Child {
    foreach($suffix in $ChildValues.Keys){
        Get-Values -Hive Users -Path "$($accounts.Child)\$suffix" -Names @($ChildValues[$suffix].Keys)
    }
}
[void][IO.Directory]::CreateDirectory($Recovery)
$original.Save("$Recovery\original-applocker.xml")
$baseline=[pscustomobject]@{Child=$accounts.Child;Chrome=$chrome;User=@($child);Computer=$env:COMPUTERNAME;Original=$original.OuterXml}
$baseline | Export-Clixml -LiteralPath $BackupFile -Depth 12 -NoClobber
"Saved $BackupFile"
