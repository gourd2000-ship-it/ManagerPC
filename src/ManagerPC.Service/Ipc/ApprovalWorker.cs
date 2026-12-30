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

    internal static bool NeedsFallbackMonitor(string stage, OperatingMode? restriction) =>
        stage != "monitor" || restriction == OperatingMode.General;

    internal static string? DeniedApp(Exception error)
    {
        if (error.GetBaseException() is not System.ComponentModel.Win32Exception { NativeErrorCode: 5 } cause ||
            cause.Data["app"] is not string name) return null;
        return new string(Path.GetFileName(name).Where(c => !char.IsControl(c)).Take(64).ToArray());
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
        using var windows = child == null ? null : new WindowsSession();
        var family = new FamilySession(db, path, TimeProvider.System, child?.Translate(typeof(NTAccount)).Value ?? "", managed)
        {
            Enforcing = managed, AwakeTicks = windows == null ? null : windows.DisplayAwakeTicks,
            ConfirmTimeSync = WindowsTimeSync.Confirmed,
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
        if (managed && !File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "Recovery", "baseline.xml")))
            throw new InvalidOperationException("Policy backup missing.");
        var platform = new WindowsEnforcement(child);
        var chrome = new ChildChrome(child, path, platform);
        var listen = FamilyHost.Listen(family, parent, child, "", WindowsSession.WTSGetActiveConsoleSessionId, stop.Token);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        var trace = new TransitionTrace(4101);
        var diagnostics = new PolicyLog(db, TimeProvider.System);
        try
        {
            do
            {
                if (listen.IsCompleted) break;
                OperatingMode? restriction = null;
                platform.Session = null;
                var stage = "console";
                try
                {
                    var (target, parentActive) = WindowsSession.ConsoleUser(child, parent);
                    platform.Session = target;
                    stage = "tick";
                    var active = windows!.Active(target);
                    var state = family.Tick(active, parentConsole: parentActive);
                    // Retry the real assignment after a policy error, even while the UI is held in Waiting.
                    bool study = state.HomeworkLimit && state.TargetMode == OperatingMode.Homework;
                    restriction = study ? OperatingMode.Homework :
                        state.Enforcing && state.TargetMode == OperatingMode.Waiting ? OperatingMode.Waiting :
                        managed ? OperatingMode.General : null;
                    if (trace.Enabled)
                        trace.State(state, $"service session={target} parent={parentActive} active={active} restriction={restriction?.ToString() ?? "none"}",
                            heartbeat: target.HasValue);
                    // Defer restores and microphone updates too. A logged-off user's HKU keys can linger.
                    if (target == null) continue;
                    stage = "monitor";
                    var reason = state.Stopped ? "stop" : state.ClockHold ? "clock" :
                        restriction == OperatingMode.General ? "policy" : state.Remaining == 0 ? "limit" : "schedule";
                    platform.Monitor(restriction,
                        snapshot: state.SampleFocus ? family.ChildProcesses : null,
                        onBlocked: state.Reporting && state.Homework == null ? app => family.Blocked(app, reason) : null);
                    var sites = family.Sites;
                    stage = "build-policy";
                    var policy = study ? ChromePolicy.Build(OperatingMode.Homework, sites, state.Homework) : null;
                    bool mic = state.CanChangeHomeworkLimit && sites.Any(s => s.Enabled && SiteRules.IsLittleFox(s));
                    stage = study ? "apply-chrome" : "restore-chrome";
                    chrome.Reconcile(policy, mic);
                    family.Fault = null;
                    diagnostics.Recovered(state, target);
                    trace.Recovered();
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException
                    or InvalidDataException or System.Security.SecurityException or System.Text.Json.JsonException or ArgumentException)
                {
                    // Don't enter fallback enforcement if the user signed out or locked during this poll.
                    if (platform.Session is int id &&
                        (WindowsSession.WTSGetActiveConsoleSessionId() != id || !WindowsSession.Unlocked(id))) continue;
                    trace.Error(stage, ex);
                    var deniedApp = DeniedApp(ex);
                    if (family.Fault == null)
                        db.WriteAudit(deniedApp != null ? AuditKind.AppCloseDenied : AuditKind.PolicyError, DateTimeOffset.UtcNow);
                    family.Fault = deniedApp != null ? $"‘{deniedApp}’ 앱을 닫을 권한이 없어 다시 시도하고 있어요." :
                        ex is InvalidDataException ? "기존 Chrome 정책과 충돌하거나 학습 사이트 설정이 올바르지 않습니다." :
                        "자녀 세션 또는 정책 적용 오류 • 자녀 계정과 Chrome 설치 상태를 확인하세요.";
                    var waiting = family.Tick(false, true);
                    diagnostics.Error(stage, ex, waiting, platform.Session);
                    if (restriction.HasValue && platform.Session.HasValue)
                    {
                        try { chrome.CloseAfterFault(); }
                        catch (Exception failure) { diagnostics.Error("fallback-chrome", failure, waiting, platform.Session); }
                        if (NeedsFallbackMonitor(stage, restriction))
                        {
                            try { platform.Monitor(OperatingMode.Waiting, false); }
                            catch (Exception failure) { diagnostics.Error("fallback-monitor", failure, waiting, platform.Session); }
                        }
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
