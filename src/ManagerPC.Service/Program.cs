using ManagerPC.Core;
using ManagerPC.Service;
using ManagerPC.Service.Ipc;
using Microsoft.Extensions.Hosting.WindowsServices;
using System.Security.Principal;

if (OperatingSystem.IsWindows() && args is ["--approval", .. var command])
{
    Environment.ExitCode = await ApprovalConsole.RunAsync(command);
    return;
}

if (OperatingSystem.IsWindows() && args is ["--approval-service", var parentSid, var childSid] &&
    WindowsServiceHelpers.IsWindowsService())
{
    var parent = new SecurityIdentifier(parentSid);
    var child = new SecurityIdentifier(childSid);
    ApprovalWorker.ValidateAccounts(parent, child);
    var builder = Host.CreateApplicationBuilder();
    builder.Services.AddWindowsService(options => options.ServiceName = "ManagerPC");
    builder.Services.AddSingleton<IHostedService>(new ApprovalWorker(parent, child));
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
