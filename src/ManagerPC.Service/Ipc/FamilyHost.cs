using System.Runtime.Versioning;
using System.Security.Principal;
using ManagerPC.Service.Storage;

namespace ManagerPC.Service.Ipc;

[SupportedOSPlatform("windows")]
public static class FamilyHost
{
    public static async Task Listen(FamilySession session, SecurityIdentifier parent, SecurityIdentifier child,
        string suffix, Func<uint> active, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var admin = new ApprovalPipe(ApprovalPipe.ParentName + suffix, parent, true, session.Handler, active, session);
        var agent = new ApprovalPipe(ApprovalPipe.ChildName + suffix, child, false, session.Handler, active, session);
        var listeners = new[] { admin.RunAsync(stop.Token), agent.RunAsync(stop.Token) };
        await Task.WhenAny(listeners);
        stop.Cancel();
        await Task.WhenAll(listeners);
    }
    public static async Task Preview(CancellationToken token)
    {
        using var user = WindowsIdentity.GetCurrent();
        var sid = user.User!;
        var folder = Directory.CreateTempSubdirectory("ManagerPC-preview-");
        try
        {
            var db = new Database(Path.Combine(folder.FullName, "preview.db"));
            db.Initialize();
            var session = new FamilySession(db, folder.FullName, TimeProvider.System);
            session.Import(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sites.json")));
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            var listening = Listen(session, sid, sid, ".Preview." + sid.Value, () => (uint)process.SessionId, stop.Token);
            if (listening.IsCompleted) { await listening; return; }
            Console.WriteLine("ManagerPC preview • temporary data only • use test passwords");
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                while (!listening.IsCompleted && await timer.WaitForNextTickAsync(token)) session.Tick(true);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { stop.Cancel(); await listening; }
        }
        finally { folder.Delete(true); }
    }
}
