using ManagerPC.Core;
using ManagerPC.Service;
using ManagerPC.Service.Ipc;
using ManagerPC.Service.Windows;
using Microsoft.Extensions.Hosting.WindowsServices;
using System.Security.Principal;

if (OperatingSystem.IsWindows() && args is ["--restore-child-chrome", var childId, var accountId])
{
    using var identity = WindowsIdentity.GetCurrent();
    if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return;
    var child = new SecurityIdentifier(childId);
    var owner = new SecurityIdentifier(accountId);
    var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        child == owner ? "ManagerPC.Approval." + child.Value : "ManagerPC.Parent." + owner.Value);
    new ChildChrome(child, folder, new WindowsEnforcement(child)).Reconcile(null, false, recovery: true);
    return;
}

if (args is ["--policy-json", var file, var ids, "true" or "false"])
{
    try
    {
        var sites = new ManagerPC.Service.Sites.SiteStore(file).Read();
        var policy = ChromePolicy.Probe(sites.Sites.ToArray(), ids, args[3] == "true");
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(policy));
    }
    catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine("Check site file, active site IDs and export permission.");
        Environment.ExitCode = 2;
    }
    return;
}

if (OperatingSystem.IsWindows() && args is ["--preview"])
{
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
    if (Console.IsInputRedirected)
        _ = Task.Run(async () =>
        {
            if (await Console.In.ReadLineAsync() is "stop" or null) await stop.CancelAsync();
        });
    await FamilyHost.Preview(stop.Token);
    return;
}

if (OperatingSystem.IsWindows() && args is ["--approval", .. var command])
{
    Environment.ExitCode = await ApprovalConsole.RunAsync(command);
    return;
}

if (OperatingSystem.IsWindows() &&
    (args is ["--parent-service", _] or ["--approval-service" or "--managed-service", _, _]
        or ["--approval-service" or "--managed-service", _, _, "--parent-store"]) &&
    WindowsServiceHelpers.IsWindowsService())
{
    var parent = new SecurityIdentifier(args[1]);
    var child = args.Length == 2 ? null : new SecurityIdentifier(args[2]);
    if (child != null) ApprovalWorker.ValidateAccounts(parent, child);
    var builder = Host.CreateApplicationBuilder();
    builder.Services.AddWindowsService(options => options.ServiceName = "ManagerPC");
    builder.Services.AddSingleton<IHostedService>(new ApprovalWorker(parent, child, args[0] == "--managed-service",
        parentStore: args.Length != 3));
    await builder.Build().RunAsync();
    return;
}

if (args is not ["--simulate"])
{
    Console.Error.WriteLine("Use --simulate for development. --approval-service requires Windows Service Control Manager.");
    Environment.ExitCode = 2;
    return;
}

Console.WriteLine("ManagerPC simulation started. No Windows policy is changed.");
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
await new StatusEndpoint(SimulationProtocol.PipeName).RunAsync(cancellation.Token);
Console.WriteLine("ManagerPC simulation stopped.");
