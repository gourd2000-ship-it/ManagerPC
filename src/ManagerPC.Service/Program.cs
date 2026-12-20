using ManagerPC.Core;
using ManagerPC.Service;

if (!args.Contains("--simulate", StringComparer.Ordinal))
{
    Console.Error.WriteLine("Production mode is not implemented. Use --simulate.");
    return;
}

Console.WriteLine("ManagerPC simulation started. No Windows policy is changed.");
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
await new StatusEndpoint(SimulationProtocol.PipeName).RunAsync(cancellation.Token);
Console.WriteLine("ManagerPC simulation stopped.");
