using System.IO.Pipes;
using ManagerPC.Core;

namespace ManagerPC.Service;

public sealed class StatusEndpoint(string pipeName)
{
    public async Task RunAsync(CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                await using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(cancellation);
                using var reader = new StreamReader(server, leaveOpen: true);
                using var writer = new StreamWriter(server, leaveOpen: true) { AutoFlush = true };
                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    var request = await reader.ReadLineAsync(requestTimeout.Token);
                    if (request == SimulationProtocol.StatusRequest)
                        await writer.WriteLineAsync(SimulationProtocol.WaitingResponse);
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
                catch (IOException) { }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }
}
