using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using ManagerPC.Service.Auth;
using ManagerPC.Service.Sites;
using ManagerPC.Service.Storage;

namespace ManagerPC.Service.Ipc;

[SupportedOSPlatform("windows")]
public sealed class ApprovalWorker(SecurityIdentifier parent, SecurityIdentifier child) : BackgroundService
{
    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    public static void ValidateAccounts(SecurityIdentifier parent, SecurityIdentifier child)
    {
        if (parent == child || !parent.IsAccountSid() || !child.IsAccountSid())
            throw new ArgumentException("Specify separate parent and child account SIDs.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ValidateAccounts(parent, child);
        using var identity = WindowsIdentity.GetCurrent();
        if (!identity.IsSystem) throw new UnauthorizedAccessException("LocalSystem service required.");
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ManagerPC.Approval." + child.Value);
        var db = ApprovalStorage.Open(path, identity.User!);
        var sitesPath = Path.Combine(path, "sites.json");
        var sites = new SiteStore(sitesPath);
        if (!File.Exists(sitesPath)) sites.Replace("""{"schemaVersion":1,"sites":[]}""");
        var handler = new GrantHandler(db, () => sites.Read().Sites, TimeProvider.System);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var admin = new ApprovalPipe(ApprovalPipe.ParentName, parent, true, handler, WTSGetActiveConsoleSessionId);
        var agent = new ApprovalPipe(ApprovalPipe.ChildName, child, false, handler, WTSGetActiveConsoleSessionId);
        var listeners = new[] { admin.RunAsync(stop.Token), agent.RunAsync(stop.Token) };
        await Task.WhenAny(listeners);
        stop.Cancel();
        await Task.WhenAll(listeners);
    }
}
