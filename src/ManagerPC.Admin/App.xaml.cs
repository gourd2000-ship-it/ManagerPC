using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace ManagerPC.Admin;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private async void StartAdmin(object sender, StartupEventArgs e)
    {
        if (e.Args is ["--register-parent"])
        {
            if (File.Exists(RegisterParent.InstalledAdmin))
            {
                Process.Start(new ProcessStartInfo(RegisterParent.InstalledAdmin) { UseShellExecute = true });
                Shutdown();
            }
            else new RegisterParent().Show();
            return;
        }
        if (!e.Args.Contains("--desktop") || !Core.FamilyClient.Preview)
        {
            new MainWindow().Show();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        using var instance = new Mutex(false, @"Local\ManagerPC.Preview.Desktop", out var first);
        if (!first)
        {
            MessageBox.Show("미리보기가 이미 실행 중입니다. 작업 표시줄에서 ManagerPC 창을 선택하세요.", "ManagerPC");
            Shutdown();
            return;
        }
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
        using var service = new Process
        {
            StartInfo = new(Path.Combine(root, "Service", "ManagerPC.Service.exe"), "--preview")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true
            }
        };
        bool started = false;
        try
        {
            started = service.Start();
            var ready = await service.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20));
            if (ready?.StartsWith("ManagerPC preview") != true || service.HasExited)
                throw new IOException();
            var parent = new MainWindow();
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            parent.Closed += (_, _) => closed.TrySetResult();
            using var agent = Process.Start(new ProcessStartInfo(
                Path.Combine(root, "Agent", "ManagerPC.Agent.exe"), "--preview") { UseShellExecute = false })
                ?? throw new IOException();
            parent.Show();
            var windows = Task.WhenAll(closed.Task, agent.WaitForExitAsync());
            if (await Task.WhenAny(windows, service.WaitForExitAsync()) != windows)
            {
                if (!agent.HasExited) agent.CloseMainWindow();
                throw new IOException();
            }
        }
        catch (Exception)
        {
            MessageBox.Show("미리보기를 실행할 수 없습니다. 기존 미리보기를 종료하고 압축을 푼 폴더에서 다시 실행하세요.", "ManagerPC");
        }
        finally
        {
            if (started && !service.HasExited)
            {
                try { service.StandardInput.WriteLine("stop"); service.StandardInput.Close(); }
                catch (IOException) { }
                await service.WaitForExitAsync();
            }
            Shutdown();
        }
    }
}

