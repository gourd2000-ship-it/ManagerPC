using System.IO.Pipes;

namespace ManagerPC.Core;

public static class StatusClient
{
    public static async Task<SessionStatus> GetAsync(string pipeName, TimeSpan timeout)
    {
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await client.ConnectAsync(cancellation.Token);
            using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, leaveOpen: true);
            await writer.WriteLineAsync(SimulationProtocol.StatusRequest);
            var response = await reader.ReadLineAsync(cancellation.Token);
            return response == SimulationProtocol.WaitingResponse
                ? new(ConnectionState.Connected, SessionState.WaitingForApproval)
                : new(ConnectionState.Disconnected, null);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return new(ConnectionState.Disconnected, null);
        }
    }
}
