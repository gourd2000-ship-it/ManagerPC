using System.Runtime.Versioning;
using System.Security.Principal;
using ManagerPC.Service.Windows;
using ManagerPC.Core;
using Microsoft.Win32;
using ManagerPC.Service.Sites;
using ManagerPC.Service.Storage;

namespace ManagerPC.Service.Ipc;

[SupportedOSPlatform("windows")]
public sealed class ApprovalWorker(SecurityIdentifier parent, SecurityIdentifier? child, bool managed = false,
    bool parentStore = false) : BackgroundService
{
    public static void ValidateAccounts(SecurityIdentifier parent, SecurityIdentifier child)
    {
        if (parent == child || !parent.IsAccountSid() || !child.IsAccountSid())
            throw new ArgumentException("Specify separate parent and child account SIDs.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (child != null) ValidateAccounts(parent, child);
        else if (!parent.IsAccountSid() || !parentStore || managed)
            throw new ArgumentException("Invalid parent registration.");
        using var identity = WindowsIdentity.GetCurrent();
        if (!identity.IsSystem) throw new UnauthorizedAccessException("LocalSystem service required.");
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            parentStore ? "ManagerPC.Parent." + parent.Value : "ManagerPC.Approval." + child!.Value);
        var db = ApprovalStorage.Open(path, identity.User!);
        var sitesPath = Path.Combine(path, "sites.json");
        if (!File.Exists(sitesPath)) new SiteStore(sitesPath).Replace(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sites.json")));
        var family = new FamilySession(db, path, TimeProvider.System, child?.Translate(typeof(NTAccount)).Value ?? "")
        {
            Enforcing = managed, AwakeTicks = WindowsSession.AwakeTicks,
            AllowTimeLimit = child != null && !managed && WindowsSession.UnmanagedDevice()
        };
        if (child == null)
        {
            var registration = new ApprovalPipe(ApprovalPipe.ParentName, parent, true, family.Handler,
                WindowsSession.WTSGetActiveConsoleSessionId, family);
            await registration.RunAsync(stoppingToken);
            return;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        using var windows = new WindowsSession();
        if (managed && !File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "Recovery", "baseline.xml")))
            throw new InvalidOperationException("Policy backup missing.");
        using var key = managed ? Registry.LocalMachine.CreateSubKey(ChromeStore.Path) : null;
        var platform = new WindowsEnforcement(child, key == null ? null : new ChromeStore(key));
        var coordinator = new Coordinator(platform);
        var listen = FamilyHost.Listen(family, parent, child, "", WindowsSession.WTSGetActiveConsoleSessionId, stop.Token);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                if (listen.IsCompleted) break;
                try
                {
                    var (target, parentActive) = WindowsSession.ConsoleUser(child, parent);
                    platform.Session = target;
                    var state = family.Tick(windows.Active(target), parentConsole: parentActive);
                    platform.Monitor(state.Mode, true, managed, state.TimeLimitOnly);
                    if (managed) coordinator.Apply(ChromePolicy.Build(state.Mode, family.Sites, state.Homework), target);
                    family.Fault = null;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    if (family.Fault == null) db.WriteAudit(AuditKind.PolicyError, DateTimeOffset.UtcNow);
                    family.Fault = "세션 또는 정책 적용 오류 • 부모 계정에서 확인하세요.";
                    family.Tick(false, true);
                    if (managed)
                    {
                        try { platform.Monitor(OperatingMode.Waiting, false, true); platform.CloseChrome(); }
                        catch (Exception failure) { Console.Error.WriteLine(failure.GetType().Name); }
                    }
                }
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            stop.Cancel();
            await listen;
            family.Tick(false, true);
        }
    }
}
