$ErrorActionPreference='Stop'
. "$PSScriptRoot\platform.ps1"
$script:Product=Join-Path $env:ProgramFiles 'ManagerPC'
$script:Recovery=Join-Path $Product 'Recovery'
$script:BackupFile=Join-Path $Recovery 'baseline.xml'
$script:ChromeKey='SOFTWARE\Policies\Google\Chrome'
$script:ChromeValues=@('IncognitoModeAvailability','BrowserGuestModeEnabled','BrowserAddPersonEnabled','BrowserSignin','DeveloperToolsAvailability','BackgroundModeEnabled','DnsOverHttpsMode','RestoreOnStartup','AudioCaptureAllowed','DownloadRestrictions')
$script:ChromeLists=@('ExtensionInstallBlocklist','URLBlocklist','URLAllowlist','RestoreOnStartupURLs','AudioCaptureAllowedUrls','PopupsAllowedForUrls')
$script:ChildValues=@{
    'Software\Microsoft\Windows\CurrentVersion\Policies\System'=@{DisableTaskMgr=1}
    'Software\Policies\Microsoft\Windows\Explorer'=@{DisableSearchBoxSuggestions=1}
    'Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'=@{TaskbarDa=0}
    'Software\Policies\Microsoft\Windows\WindowsCopilot'=@{TurnOffWindowsCopilot=1}
    'Software\Policies\Microsoft\WindowsStore'=@{RemoveWindowsStore=1}
}
function Get-Values {
    param([ValidateSet('LocalMachine','Users','CurrentUser')]$Hive,[string]$Path,[string[]]$Names,[switch]$List)
    $base=[Microsoft.Win32.Registry]::$Hive
    $key=$base.OpenSubKey($Path)
    $values=@()
    try{
        if($List){$Names=@(if($key){$key.GetValueNames() | Where-Object {$_ -match '^[0-9]+$'}})}
        foreach($name in $Names){
            if($key -and $key.GetValueNames() -contains $name){
                $values+=@{Name=$name;Kind=$key.GetValueKind($name).ToString();Value=$key.GetValue($name,$null,[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)}
            }
        }
        [pscustomobject]@{Hive=$Hive;Path=$Path;Present=($null -ne $key);List=[bool]$List;Names=$Names;Values=$values}
    }finally{if($key){$key.Dispose()}}
}
function Restore-Values {
    param($Record)
    $hive=$Record.Hive
    $base=[Microsoft.Win32.Registry]::$hive
    $key=$base.OpenSubKey($Record.Path,$true)
    if(!$key -and !$Record.Present){return}
    if(!$key){$key=$base.CreateSubKey($Record.Path)}
    try{
        $names=$Record.Names
        if($Record.List){$names=@($key.GetValueNames() | Where-Object {$_ -match '^[0-9]+$'})}
        foreach($name in $names){$key.DeleteValue($name,$false)}
        foreach($entry in $Record.Values){$key.SetValue($entry.Name,$entry.Value,[Microsoft.Win32.RegistryValueKind]$entry.Kind)}
        $empty=($key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0)
    }finally{$key.Dispose()}
    if(!$Record.Present -and $empty){$base.DeleteSubKey($Record.Path,$false)}
}
function New-ChildRules {
    param([ValidatePattern('^S-1-5-21-\d+-\d+-\d+-\d+$')]$Sid,[ValidateSet('AuditOnly','Enabled')]$Mode)
    $all='S-1-1-0'
    function New-PathRule($User,$Action,$Path,$Exceptions=''){
        $id=[guid]::NewGuid()
        "<FilePathRule Id='$id' Name='ManagerPC $Path' Description='' UserOrGroupSid='$User' Action='$Action'><Conditions><FilePathCondition Path='$Path'/></Conditions>$Exceptions</FilePathRule>"
    }
    function New-PackageRule($User,$Action,$Package){
        $id=[guid]::NewGuid()
        "<FilePublisherRule Id='$id' Name='ManagerPC $Package' Description='' UserOrGroupSid='$User' Action='$Action'><Conditions><FilePublisherCondition PublisherName='*' ProductName='$Package' BinaryName='*'><BinaryVersionRange LowSection='0.0.0.0' HighSection='*'/></FilePublisherCondition></Conditions></FilePublisherRule>"
    }
    $xml="<AppLockerPolicy Version='1'>"
    foreach($type in @('Exe','Script','Msi','Appx')){
        $xml+="<RuleCollection Type='$type' EnforcementMode='$Mode'>"
        if($type -eq 'Appx'){
            $xml+=New-PackageRule $all Allow '*'
            foreach($package in @('Microsoft.WindowsStore','Microsoft.Copilot','MicrosoftWindows.Client.WebExperience','Microsoft.MicrosoftEdge')){
                $xml+=New-PackageRule $Sid Deny $package
            }
        }else{
            $xml+=New-PathRule $all Allow '*'
            if($type -eq 'Exe'){
                $xml+=New-PathRule $Sid Deny '*' "<Exceptions><FilePathCondition Path='%WINDIR%\*'/><FilePathCondition Path='%PROGRAMFILES%\*'/></Exceptions>"
                foreach($path in @('%WINDIR%\Temp\*','%WINDIR%\Tasks\*','%WINDIR%\tracing\*','*\msedge.exe','*\taskmgr.exe','*\cmd.exe','*\powershell.exe','*\pwsh.exe','*\powershell_ise.exe','*\wscript.exe','*\cscript.exe','*\mshta.exe','*\regedit.exe','*\reg.exe','*\ManagerPC.Admin.exe','*\ManagerPC.Service.exe')){
                    $xml+=New-PathRule $Sid Deny $path
                }
            }else{$xml+=New-PathRule $Sid Deny '*'}
        }
        $xml+='</RuleCollection>'
    }
    $xml+'</AppLockerPolicy>'
}
function Get-InstallAccounts {
    param([switch]$AllowParentOnly)
    if(![Environment]::Is64BitProcess){throw 'Use 64-bit Windows PowerShell.'}
    $accounts=Import-Clixml -LiteralPath "$Product\accounts.xml"
    $sidPattern='^S-1-5-21-\d+-\d+-\d+-\d+$'
    if($accounts.Parent -notmatch $sidPattern){throw 'Invalid parent configuration.'}
    if(!$accounts.Child -and $accounts.ParentStore){
        if(!$AllowParentOnly){throw 'Connect a child account from ManagerPC first.'}
    }elseif($accounts.Child -notmatch $sidPattern -or $accounts.Child -eq $accounts.Parent){throw 'Invalid account configuration.'}
    $accounts
}
function Use-ChildHive {
    param([string]$Sid,[scriptblock]$Work)
    # After a failed sign-in HKU may still contain the old hive while ProfileList points to TEMP.
    $profileKey="HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$Sid"
    if(Test-Path -LiteralPath "$profileKey.bak"){
        throw 'Windows has backed up the child profile. Restart Windows and verify the original child sign-in before changing policies.'
    }
    $loaded=[Microsoft.Win32.Registry]::Users.GetSubKeyNames() -contains $Sid
    if(!$loaded){
        $profile=Get-ItemPropertyValue -LiteralPath $profileKey -Name ProfileImagePath
        & "$env:SystemRoot\System32\reg.exe" load "HKU\$Sid" "$profile\NTUSER.DAT" | Out-Null
        if($LASTEXITCODE){throw 'Child profile cannot be loaded.'}
    }
    try{& $Work}finally{
        if(!$loaded){
            & "$env:SystemRoot\System32\reg.exe" unload "HKU\$Sid" | Out-Null
            if($LASTEXITCODE){throw 'Could not unload child profile.'}
        }
    }
}
function Remove-StaleUpdateStages {
    param([string]$Root=$Product,[string]$CurrentStage)
    if(!(Test-Path -LiteralPath $Root -PathType Container)){return}
    $prefix=[IO.Path]::GetFullPath($Root).TrimEnd('\')+'\'
    foreach($dir in Get-ChildItem -LiteralPath $Root -Directory -Filter 'Update-*' -ErrorAction SilentlyContinue){
        if($dir.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){continue}
        $full=[IO.Path]::GetFullPath($dir.FullName)
        if(!$full.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){continue}
        $isCurrent=$CurrentStage -and $full.Equals([IO.Path]::GetFullPath($CurrentStage),[StringComparison]::OrdinalIgnoreCase)
        if(!$isCurrent -and (Test-Path -LiteralPath (Join-Path $full 'failure.log'))){continue}
        Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction SilentlyContinue
    }
}
