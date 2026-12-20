#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$ChildUser)
. "$PSScriptRoot\policy.ps1"
$source=Split-Path $PSScriptRoot
if(!$PSScriptRoot -or ![Environment]::Is64BitProcess -or !(Test-Path -LiteralPath "$source\Service\ManagerPC.Service.exe")){throw 'Use 64-bit Windows PowerShell in a packaged build.'}
$parent=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$child=Get-LocalUser -Name $ChildUser
if(!$child.Enabled -or $child.SID.Value -eq $parent -or $child.Name -ne $ChildUser){throw 'Select a different enabled child account.'}
$admins=@(Get-LocalGroupMember -SID 'S-1-5-32-544'|ForEach-Object {$_.SID.Value})
if($parent -notin $admins -or $child.SID.Value -in $admins){throw 'Parent must be a local administrator. Child must be standard.'}
if((Test-Path -LiteralPath $Product) -or (Get-Service ManagerPC -ErrorAction SilentlyContinue)){throw 'Existing installation detected.'}
if(!$PSCmdlet.ShouldProcess($Product,'Install family service in observation mode')){return}
New-Item -Path $Product -ItemType Directory -ErrorAction Stop | Out-Null
foreach($part in @('Admin','Agent','Service','tools')){
    Copy-Item -LiteralPath "$source\$part" -Destination $Product -Recurse
}
[pscustomobject]@{Parent=$parent;Child=$child.SID.Value} | Export-Clixml -LiteralPath "$Product\accounts.xml"
& "$Product\tools\register-service.ps1"
"Installed without enforcement. Open $Product\Admin\ManagerPC.Admin.exe"
