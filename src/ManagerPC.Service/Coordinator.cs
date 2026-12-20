using ManagerPC.Core;

namespace ManagerPC.Service;

public interface IEnforcement
{
    IReadOnlyDictionary<string, object> Read();
    void CloseChrome();
    void Write(IReadOnlyDictionary<string, object?> edits);
    void LaunchChrome();
}

public sealed class Coordinator(IEnforcement platform)
{
    private OperatingMode? mode;
    private int? sessionId;

    public void Apply(ChromePolicy policy, int? session)
    {
        var changes = policy.Diff(platform.Read());
        if (mode == policy.Mode && sessionId == session && changes.Count == 0) return;
        mode = null;
        platform.CloseChrome();
        if (changes.Count > 0) platform.Write(changes);
        if (policy.Diff(platform.Read()).Count != 0) throw new IOException("Policy verification failed.");
        if (session.HasValue && policy.CanStart) platform.LaunchChrome();
        sessionId = session;
        mode = policy.Mode;
    }
}
