using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ManagerPC.Service.Windows;

[SupportedOSPlatform("windows")]
internal static class WindowsTimeSync
{
    // Use the Windows boot counter reported by W32Time, including time spent asleep.
    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();

    // W32Time event 261 writes integer milliseconds without leading zeroes.
    // For example, "37.88Z" represents 37 seconds and 88 milliseconds.
    private static bool ParseTime(string value, out DateTimeOffset time)
    {
        time = default;
        if (value.Length is < 22 or > 24 || value[19] != '.' || value[^1] != 'Z' ||
            !DateTimeOffset.TryParseExact(value.AsSpan(0, 19), "yyyy-MM-dd'T'HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time) ||
            !int.TryParse(value.AsSpan(20, value.Length - 21), NumberStyles.None, CultureInfo.InvariantCulture, out var ms))
            return false;
        time = time.AddMilliseconds(ms);
        return true;
    }

    internal static bool Matches(DateTimeOffset now, TimeSpan elapsed, TimeSpan skew, ulong uptime,
        string newTime, string oldTime, ulong tick)
    {
        if (tick > uptime || uptime - tick > elapsed.TotalMilliseconds + 100 ||
            !ParseTime(newTime, out var after) || !ParseTime(oldTime, out var before)) return false;
        var age = now - after;
        return before > after && age >= TimeSpan.Zero && age <= elapsed + TimeSpan.FromMilliseconds(100)
            && Math.Abs((before - after - skew).TotalMilliseconds) <= 50;
    }

    internal static bool Confirmed(DateTimeOffset now, TimeSpan elapsed, TimeSpan skew)
    {
        var uptime = GetTickCount64();
        try
        {
            var query = new EventLogQuery("Microsoft-Windows-Time-Service/Operational", PathType.LogName,
                "*[System[Provider[@Name='Microsoft-Windows-Time-Service'] and EventID=261]]")
                { ReverseDirection = true };
            // The first poll can race the event writer. Retry once, only on a rollback.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (attempt != 0) Thread.Sleep(100);
                using var reader = new EventLogReader(query);
                for (var i = 0; i < 4; i++)
                {
                    using var entry = reader.ReadEvent();
                    if (entry == null) break;
                    if (entry.Properties is [{ Value: string after }, { Value: string before }, { Value: ulong tick }]
                        && Matches(now, elapsed, skew, uptime, after, before, tick)) return true;
                }
            }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Unavailable evidence leaves the parent confirmation requirement intact.
        }
        return false;
    }
}
