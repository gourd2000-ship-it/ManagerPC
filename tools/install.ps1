#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([string]$ChildUser,[string]$ExpectedParent)
. "$PSScriptRoot\policy.ps1"
$source=Split-Path $PSScriptRoot
if(!$PSScriptRoot -or ![Environment]::Is64BitProcess -or !(Test-Path -LiteralPath "$source\Service\ManagerPC.Service.exe")){throw 'Use 64-bit Windows PowerShell in a packaged build.'}
$platform=Get-ManagerPCPlatform
if(!$platform.Windows11X64){throw 'This build requires Windows 11 x64.'}
$parent=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
if($ExpectedParent -and $ExpectedParent -ne $parent){throw 'Sign in as the parent administrator.'}
$admins=@(Get-LocalGroupMember -SID 'S-1-5-32-544'|ForEach-Object {$_.SID.Value})
if($parent -notin $admins){throw 'Parent must be a local administrator.'}
$childSid=$null
if($ChildUser){
    $child=Get-LocalUser -Name $ChildUser
    if(!$child.Enabled -or $child.Name -ne $ChildUser -or $child.SID.Value -in $admins){throw 'Select an enabled standard child account.'}
    $childSid=$child.SID.Value
}
if((Test-Path -LiteralPath $Product) -or (Get-Service ManagerPC -ErrorAction SilentlyContinue)){throw 'Existing installation detected.'}
if(!$PSCmdlet.ShouldProcess($Product,'Install ManagerPC without enforcement')){return}
New-Item -Path $Product -ItemType Directory -ErrorAction Stop | Out-Null
[pscustomobject]@{Parent=$parent;Child=$childSid;ParentStore=(!$childSid)} | Export-Clixml -LiteralPath "$Product\accounts.xml"
foreach($part in @('tools','recover.cmd','uninstall.cmd','Admin','Agent','Service')){
    Copy-Item -LiteralPath "$source\$part" -Destination $Product -Recurse
}
& "$Product\tools\register-service.ps1"
$linkPath=Join-Path ([Environment]::GetFolderPath('Programs')) 'ManagerPC.lnk'
$shortcut=(New-Object -ComObject WScript.Shell).CreateShortcut($linkPath)
$shortcut.TargetPath="$Product\Admin\ManagerPC.Admin.exe"
$shortcut.WorkingDirectory="$Product\Admin"
$shortcut.Save()
"Installed without enforcement. Open $Product\Admin\ManagerPC.Admin.exe"
