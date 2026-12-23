namespace ManagerPC.Core;

public sealed record FocusSample(int Pid, string? Host);
public sealed record ActivityRow(DateTimeOffset At, string App, string? Host, long Milliseconds, string Reason);
public sealed record ActivityTotal(string Name, long Milliseconds, long Count);
public sealed record ActivityReport(DateOnly From, DateOnly Through, long Allowed, long Blocked,
    ActivityTotal[] Days, ActivityTotal[] Apps, ActivityTotal[] Hosts, ActivityRow[] Recent, ActivityRow[] Blocks);

public static class SiteAddress
{
    public static bool Browser(string exe) => exe.ToLowerInvariant() is "chrome.exe" or "brave.exe" or "msedge.exe";

    // Keep only a canonical host. Never transmit paths, typed searches or URL parameters.
    public static string? Host(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 8192) return null;
        var address = value.Trim();
        if (!address.Contains("://", StringComparison.Ordinal)) address = "https://" + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length != 0 || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4))
            return null;
        try
        {
            var host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
            return host.Length <= 253 && host.Contains('.') && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.')
                ? host : null;
        }
        catch (UriFormatException) { return null; }
    }
}
