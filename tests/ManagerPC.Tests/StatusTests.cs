using ManagerPC.Core;
using ManagerPC.Service;
using System.IO.Pipes;

namespace ManagerPC.Tests;

public class StatusTests
{
    [Fact]
    public async Task SimulationReturnsWaitingStatus()
    {
        var pipe = $"ManagerPC-test-{Guid.NewGuid():N}";
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var server = new StatusEndpoint(pipe);
        var running = server.RunAsync(cancellation.Token);

        var result = await StatusClient.GetAsync(pipe, TimeSpan.FromSeconds(2));

        Assert.Equal(ConnectionState.Connected, result.Connection);
        Assert.Equal(SessionState.WaitingForApproval, result.Session);
        cancellation.Cancel();
        await running;
    }

    [Fact]
    public async Task MissingServiceIsReportedAsDisconnected()
    {
        var result = await StatusClient.GetAsync($"missing-{Guid.NewGuid():N}", TimeSpan.FromMilliseconds(100));

        Assert.Equal(ConnectionState.Disconnected, result.Connection);
        Assert.Null(result.Session);
    }

    [Fact]
    public async Task UnsupportedRequestDoesNotGrantAccessOrStopServer()
    {
        var pipe = $"ManagerPC-test-{Guid.NewGuid():N}";
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var running = new StatusEndpoint(pipe).RunAsync(cancellation.Token);
        await using (var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            await client.ConnectAsync(cancellation.Token);
            using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, leaveOpen: true);
            await writer.WriteLineAsync("APPROVE");
            Assert.Null(await reader.ReadLineAsync(cancellation.Token));
        }

        var result = await StatusClient.GetAsync(pipe, TimeSpan.FromSeconds(2));
        Assert.Equal(SessionState.WaitingForApproval, result.Session);
        cancellation.Cancel();
        await running;
    }
}
