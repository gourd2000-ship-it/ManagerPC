#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param()
. "$PSScriptRoot\policy.ps1"
$null=Get-InstallAccounts -AllowParentOnly
$base=[IO.Path]::GetFullPath((Join-Path $env:ProgramFiles 'ManagerPC'))
if((Resolve-Path -LiteralPath $Product).Path -ne $base -or (Get-Item -LiteralPath $base).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){throw 'Unexpected installation path.'}
if(!$PSCmdlet.ShouldProcess($Product,'Restore policy and remove installed binaries')){return}
& "$PSScriptRoot\reset-policy.ps1"
if(Get-Service -Name ManagerPC -ErrorAction SilentlyContinue){
    & "$env:SystemRoot\System32\sc.exe" delete ManagerPC
    if($LASTEXITCODE){throw 'Service removal failed.'}
}
foreach($part in @('Service','Admin','Agent')){
    $target=Join-Path $base $part
    if(!(Test-Path -LiteralPath $target)){continue}
    if((Resolve-Path -LiteralPath $target).Path -ne $target -or (Get-Item -LiteralPath $target).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){throw 'Unexpected binary path.'}
    Remove-Item -LiteralPath $target -Recurse -Force
}
$linkPath=Join-Path ([Environment]::GetFolderPath('Programs')) 'ManagerPC.lnk'
if(Test-Path -LiteralPath $linkPath){
    $shortcut=(New-Object -ComObject WScript.Shell).CreateShortcut($linkPath)
    if($shortcut.TargetPath -eq "$Product\Admin\ManagerPC.Admin.exe"){Remove-Item -LiteralPath $linkPath}
}
'Uninstalled. Recovery tools, account configuration and history were retained.'
