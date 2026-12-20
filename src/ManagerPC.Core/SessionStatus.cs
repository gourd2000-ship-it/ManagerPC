namespace ManagerPC.Core;

public enum ConnectionState { Connected, Disconnected }
public enum SessionState { WaitingForApproval }
public sealed record SessionStatus(ConnectionState Connection, SessionState? Session);

public static class SimulationProtocol
{
    public const string PipeName = "ManagerPC-simulation";
    public const string StatusRequest = "STATUS";
    public const string WaitingResponse = "WAITING";
}
