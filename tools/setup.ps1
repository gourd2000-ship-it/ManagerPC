[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Connect','Recover','Uninstall')][string]$Action,
    [string]$CallerSid
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
. "$PSScriptRoot\policy.ps1"

function Show-SetupNotice([string]$Message) {
    [void][Windows.MessageBox]::Show($Message, 'ManagerPC')
}
function Select-ChildAccount {
    [xml]$layout = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
 Title="ManagerPC 설치" WindowStartupLocation="CenterScreen" Width="480"
 SizeToContent="Height" ResizeMode="NoResize" FontFamily="Malgun Gothic"
 Background="#F1F6F5" Foreground="#143A39" FontSize="14">
 <StackPanel Margin="26">
  <TextBlock FontSize="22" FontWeight="Bold" Text="자녀 계정 선택"/>
  <TextBlock Name="Parent" Margin="0,10,0,4"/>
  <TextBlock TextWrapping="Wrap" Text="관찰 모드에서는 Windows 서비스가 자동으로 시작되고 자녀 사용 시간과 승인 내역을 기록합니다. 앱이나 웹사이트는 차단하지 않습니다."/>
  <ComboBox Name="Accounts" Padding="8" Margin="0,20,0,12"/>
  <StackPanel Name="NewUser">
   <TextBlock Text="새 표준 계정 이름"/>
   <TextBox Name="UserName" Margin="0,5,0,12" Padding="7" MaxLength="20" Text="Child"/>
   <TextBlock Text="자녀의 Windows 로그인 암호"/>
   <PasswordBox Name="Password" Margin="0,5,0,8" Padding="7"/>
   <TextBlock Text="로그인 암호 다시 입력"/>
   <PasswordBox Name="Repeat" Margin="0,5,0,8" Padding="7"/>
   <TextBlock TextWrapping="Wrap" Text="부모 승인용 앱 암호와 다른 암호를 사용하세요."/>
  </StackPanel>
  <TextBlock Name="Notice" Foreground="#953D2C" TextWrapping="Wrap" Margin="0,10"/>
  <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
   <Button IsCancel="True" Padding="16,8" Content="취소" Margin="0,0,8,0"/>
   <Button Name="Install" Padding="16,8" Background="#186B60" Foreground="White" Content="관찰 모드로 연결"/>
  </StackPanel>
 </StackPanel>
</Window>
'@
    $dialog = [Windows.Markup.XamlReader]::Load([Xml.XmlNodeReader]::new($layout))
    $dialog.FindName('Parent').Text = "부모 계정  ·  $env:USERNAME"
    $accounts = $dialog.FindName('Accounts')
    $newUser = $dialog.FindName('NewUser')
    $notice = $dialog.FindName('Notice')
    $admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { $_.SID.Value })
    if ($identity.User.Value -notin $admins) { throw '부모 로컬 관리자 계정으로 실행하세요.' }
    foreach ($user in Get-LocalUser) {
        if ($user.Enabled -and $user.SID.Value -notin $admins -and $user.SID.Value -notmatch '-(50[0-4])$') {
            [void]$accounts.Items.Add($user.Name)
        }
    }
    $createIndex = $accounts.Items.Add('새 자녀 표준 계정 만들기')
    $accounts.Add_SelectionChanged({
        $newUser.Visibility = if ($accounts.SelectedIndex -eq $createIndex) { 'Visible' } else { 'Collapsed' }
    })
    $accounts.SelectedIndex = 0
    $dialog.FindName('Install').Add_Click({
        try {
            if ($accounts.SelectedIndex -ne $createIndex) {
                $dialog.Tag = [string]$accounts.SelectedItem
            } else {
                $name = $dialog.FindName('UserName').Text.Trim()
                $password = $dialog.FindName('Password')
                $repeat = $dialog.FindName('Repeat')
                if (!$name -or $name -match '[\\/":*?<>|@,;=+\[\]]' -or $name.EndsWith('.')) { throw '계정 이름을 확인하세요.' }
                if (!$password.SecurePassword.Length -or $password.Password -cne $repeat.Password) {
                    throw '두 칸에 같은 로그인 암호를 입력하세요.'
                }
                if (Get-LocalUser -Name $name -ErrorAction SilentlyContinue) { throw '이미 존재하는 계정 이름입니다.' }
                $created = New-LocalUser -Name $name -Password $password.SecurePassword -ErrorAction Stop
                $users = Get-LocalGroup -SID 'S-1-5-32-545'
                if ($created.SID.Value -notin @(Get-LocalGroupMember -Group $users | ForEach-Object { $_.SID.Value })) {
                    Add-LocalGroupMember -Group $users -Member $created
                }
                $dialog.Tag = $created.Name
            }
            $dialog.DialogResult = $true
        } catch {
            $notice.Text = $_.Exception.Message
        } finally {
            $dialog.FindName('Password').Clear()
            $dialog.FindName('Repeat').Clear()
        }
    })
    if ($dialog.ShowDialog()) { return $dialog.Tag }
}

try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        if ($CallerSid) { throw '관리자 권한이 필요합니다.' }
        $arguments = @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"' + $PSCommandPath + '"'),
            '-Action',$Action,'-CallerSid',$identity.User.Value)
        $worker = Start-Process -FilePath "$PSHOME\powershell.exe" -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
        exit $worker.ExitCode
    }
    if ($CallerSid -and $CallerSid -ne $identity.User.Value) { throw '부모 관리자 계정에 직접 로그인해 실행하세요.' }
    $accounts = Get-InstallAccounts -AllowParentOnly
    if ($accounts.Parent -ne $identity.User.Value) { throw '설치한 부모 계정으로 실행하세요.' }
    if ($Action -eq 'Connect') {
        if ($accounts.Child) { throw '이미 자녀 계정이 연결되어 있습니다.' }
        $state = & "$Product\Service\ManagerPC.Service.exe" --approval parent-status | ConvertFrom-Json
        if ($LASTEXITCODE -or !$state.configured -or $state.child) { throw '먼저 부모 관리에서 앱 암호를 등록하세요.' }
        $childName = Select-ChildAccount
        if (!$childName) { exit 2 }
        $child = Get-LocalUser -Name $childName
        $admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { $_.SID.Value })
        if (!$child.Enabled -or $child.Name -ne $childName -or $child.SID.Value -in $admins) { throw '활성 표준 계정을 선택하세요.' }
        $path = "$Product\accounts.xml"
        $guard = [IO.File]::Open("$Product\connect.lock",'OpenOrCreate','ReadWrite','None')
        try {
            $current = Get-InstallAccounts -AllowParentOnly
            if ($current.Child -or $current.Parent -ne $accounts.Parent) { throw '계정 상태가 바뀌었습니다.' }
            $current.Child = $child.SID.Value
            $current | Export-Clixml -LiteralPath "$path.new"
            [IO.File]::Replace("$path.new",$path,"$path.previous")
            try { & "$Product\tools\register-service.ps1" }
            catch {
                [IO.File]::Replace("$path.previous",$path,"$path.failed")
                & "$Product\tools\register-service.ps1"
                throw
            }
        } finally { $guard.Dispose() }
    } else {
        $message = if ($Action -eq 'Recover') { '서비스를 중지하고 백업한 정책을 복원합니다.' }
            else { '서비스와 프로그램을 제거하고 정책을 복원합니다. 계정과 기록, 복구 자료는 남습니다.' }
        if ([Windows.MessageBox]::Show("$message 먼저 자녀를 로그오프하고 관리 창을 닫으세요. 계속할까요?", 'ManagerPC', 'YesNo', 'Warning', 'No') -ne 'Yes') { exit 2 }
        if ($Action -eq 'Recover') { & "$PSScriptRoot\reset-policy.ps1" }
        else { & "$PSScriptRoot\uninstall.ps1" }
        Show-SetupNotice '작업을 마쳤습니다. 자녀 계정에 다시 로그인하세요.'
    }
    exit 0
} catch {
    Show-SetupNotice $_.Exception.Message
    exit 1
}
