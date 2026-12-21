using System.Runtime.Versioning;
using System.Security.Principal;
using ManagerPC.Service.Windows;
using ManagerPC.Core;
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
        var family = new FamilySession(db, path, TimeProvider.System, child?.Translate(typeof(NTAccount)).Value ?? "", managed)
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
        var platform = new WindowsEnforcement(child);
        var chrome = new ChildChrome(child, path, platform);
        var listen = FamilyHost.Listen(family, parent, child, "", WindowsSession.WTSGetActiveConsoleSessionId, stop.Token);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                if (listen.IsCompleted) break;
                OperatingMode? restriction = null;
                platform.Session = null;
                try
                {
                    var (target, parentActive) = WindowsSession.ConsoleUser(child, parent);
                    platform.Session = target;
                    var state = family.Tick(windows.Active(target), parentConsole: parentActive);
                    // Retry the real assignment after a policy error, even while the UI is held in Waiting.
                    bool study = state.HomeworkLimit && state.Homework != null && !state.Stopped && !state.ClockHold;
                    restriction = study ? OperatingMode.Homework :
                        state.Enforcing && state.Mode == OperatingMode.Waiting ? OperatingMode.Waiting :
                        managed ? OperatingMode.General : null;
                    platform.Monitor(restriction);
                    var sites = family.Sites;
                    // Switching to the parent suspends the assignment without restarting the child's browser.
                    if (target.HasValue || !study)
                    {
                        var policy = study ? ChromePolicy.Build(OperatingMode.Homework, sites, state.Homework) : null;
                        bool mic = state.CanChangeHomeworkLimit && sites.Any(s => s.Enabled && SiteRules.IsLittleFox(s));
                        chrome.Reconcile(policy, mic);
                    }
                    family.Fault = null;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException
                    or InvalidDataException or System.Security.SecurityException or System.Text.Json.JsonException or ArgumentException)
                {
                    if (family.Fault == null) db.WriteAudit(AuditKind.PolicyError, DateTimeOffset.UtcNow);
                    family.Fault = ex is InvalidDataException ? "기존 Chrome 정책과 충돌하거나 학습 사이트 설정이 올바르지 않습니다." :
                        "자녀 세션 또는 정책 적용 오류 • 자녀 계정과 Chrome 설치 상태를 확인하세요.";
                    family.Tick(false, true);
                    if (restriction.HasValue && platform.Session.HasValue)
                    {
                        try { platform.CloseChrome(); }
                        catch (Exception failure) { Console.Error.WriteLine(failure.GetType().Name); }
                        try { platform.Monitor(OperatingMode.Waiting, false); }
                        catch (Exception failure) { Console.Error.WriteLine(failure.GetType().Name); }
                    }
                }
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            stop.Cancel();
            try { await listen; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            family.Tick(false, true);
        }
    }
}
