using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Windows;
using ManagerPC.Core;

namespace ManagerPC.Admin;

public partial class RegisterParent : Window
{
    internal static readonly string Product = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ManagerPC");
    internal static readonly string InstalledAdmin = Path.Combine(Product, "Admin", "ManagerPC.Admin.exe");
    private bool saving;

    public RegisterParent()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        using var user = WindowsIdentity.GetCurrent();
        Account.Text = user.Name;
        Loaded += async (_, _) => { Secret.Focus(); await ShowPlatformAsync(); };
        Closing += (_, e) => e.Cancel = saving;
    }

    private sealed record PlatformInfo(string Windows, string Architecture, bool Windows11X64,
        bool TargetPlatform, bool DomainJoined, string Mdm, bool ChromeEnrollmentRegistryHint);

    private async Task ShowPlatformAsync()
    {
        var script = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "tools", "platform.ps1"));
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script }
        };
        try
        {
            using var process = Process.Start(start) ?? throw new IOException();
            var raw = await process.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(15));
            var info = JsonSerializer.Deserialize<PlatformInfo>(raw) ?? throw new InvalidDataException();
            Platform.Text = $"{info.Windows} · {info.Architecture}";
            Register.IsEnabled = info.Windows11X64;
            Compatibility.Text = info switch
            {
                { Windows11X64: false } => "이 설치 파일은 Windows 11 x64용입니다.",
                { Mdm: "Enrolled" } => "학교 또는 기관에서 관리하는 기기입니다. 관찰 모드까지만 사용할 수 있습니다.",
                { Mdm: not "NotEnrolled" } => "기기 관리 상태를 확인하지 못했습니다. 관찰 모드까지 사용할 수 있습니다.",
                { DomainJoined: true } or { ChromeEnrollmentRegistryHint: true } =>
                    "조직의 관리 설정이 감지되었습니다. 제한 적용 전에 기존 정책을 확인하세요.",
                { TargetPlatform: false } => "이 버전의 지원 대상은 Windows 11 Pro와 Education입니다.",
                _ => ""
            };
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or JsonException or TimeoutException or InvalidDataException)
        {
            Platform.Text = "Windows 환경 확인 필요";
            Compatibility.Text = "자동 점검이 끝나지 않았습니다. 설치 폴더의 check-pc.cmd에서 기기 상태를 확인하세요.";
            Register.IsEnabled = true; // The elevated installer checks the OS again.
        }
        Compatibility.Visibility = Compatibility.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal static async Task<int> Elevate(string script, params string[] args)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(script)!
        };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script }.Concat(args))
            start.ArgumentList.Add(arg);
        start.ArgumentList.Add(identity.User!.Value);
        using var process = Process.Start(start) ?? throw new IOException();
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (saving) return;
        var password = Secret.Password;
        if (string.IsNullOrWhiteSpace(password) || password != Repeat.Password)
        {
            Notice.Text = "두 칸에 같은 앱 암호를 입력하세요.";
            Repeat.Clear();
            Repeat.Focus();
            return;
        }
        Secret.Clear();
        Repeat.Clear();
        saving = true;
        IsEnabled = false;
        try
        {
            if (!File.Exists(InstalledAdmin))
            {
                Notice.Text = "Windows 관리자 요청을 승인하면 서비스를 설치합니다.";
                var installer = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "tools", "install.ps1"));
                if (await Elevate(installer, "-ExpectedParent") != 0)
                {
                    Notice.Text = "설치하지 못했습니다. 부모 관리자 계정과 기존 설치 폴더를 확인하세요.";
                    return;
                }
            }
            Notice.Text = "부모 계정을 확인하고 있습니다.";
            var client = FamilyClient.Local(true);
            if (!(await client.Status()).Configured)
                await client.Command(new { action = "register", password });
            if (!(await client.Status()).Configured)
                throw new IOException();
            Process.Start(new ProcessStartInfo(InstalledAdmin) { UseShellExecute = true });
            saving = false;
            Close();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Notice.Text = "Windows 관리자 권한 요청을 취소했습니다. 다시 등록할 수 있습니다.";
        }
        catch (Exception)
        {
            Notice.Text = "등록 결과를 확인할 수 없습니다. 부모 계정과 ManagerPC 서비스 상태를 확인한 뒤 다시 시도하세요.";
        }
        finally
        {
            saving = false;
            IsEnabled = true;
        }
    }
}
