#Requires -RunAsAdministrator
[CmdletBinding()]
param([switch]$Managed)
. "$PSScriptRoot\policy.ps1"
$accounts=Get-InstallAccounts -AllowParentOnly:(!$Managed)
$mode='--approval-service'
if($Managed){
    Assert-LocalPolicyControl
    if(!(Test-Path -LiteralPath "$Recovery\Enabled.xml") -or !(Test-Path -LiteralPath $BackupFile)){throw 'Missing baseline.'}
    $mode='--managed-service'
}
$bin='"'+$Product+'\Service\ManagerPC.Service.exe" '+$mode+' '+$accounts.Parent+' '+$accounts.Child
if(!$accounts.Child){
    $bin='"'+$Product+'\Service\ManagerPC.Service.exe" --parent-service '+$accounts.Parent
}elseif($accounts.ParentStore){$bin+=' --parent-store'}
$sc="$env:SystemRoot\System32\sc.exe"
if(Get-Service ManagerPC -ErrorAction SilentlyContinue){
    $existing=Get-CimInstance Win32_Service -Filter "Name='ManagerPC'"
    if(!$existing.PathName.StartsWith('"'+$Product+'\Service\ManagerPC.Service.exe" ')){throw 'Unexpected service path.'}
    Stop-Service ManagerPC
    $out=Invoke-CimMethod -InputObject $existing -MethodName Change -Arguments @{PathName=$bin;StartMode='Automatic'}
    if($out.ReturnValue){throw 'Service configuration failed.'}
}else{
    New-Service -Name ManagerPC -BinaryPathName $bin -DisplayName 'ManagerPC Family Service' -StartupType Automatic | Out-Null
}
& $sc failure ManagerPC reset= 86400 actions= restart/5000/restart/5000/restart/5000
if($LASTEXITCODE){throw 'Recovery configuration failed.'}
Start-Service ManagerPC
Start-Sleep -Seconds 3
if((Get-Service ManagerPC).Status -ne 'Running'){throw 'Service failed during startup.'}
