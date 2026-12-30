using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using ManagerPC.Core;
using Microsoft.Win32.SafeHandles;

namespace ManagerPC.Service.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsEnforcement(SecurityIdentifier child)
{
    public int? Session { get; set; }
    private readonly SecurityHelpers securityHelpers = new();
    static readonly string WindowsRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static readonly string ProgramFilesRoot = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    static readonly string Agent = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Agent", "ManagerPC.Agent.exe"));
    static readonly string Chrome = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
        .Select(x => Path.Combine(Environment.GetFolderPath(x), @"Google\Chrome\Application\chrome.exe"))
        .FirstOrDefault(File.Exists) ?? "";
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(SafeProcessHandle process, int access, out SafeAccessTokenHandle token);
    const int QueryLimitedInformation = 0x1000;
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, [Out] char[] path, ref int size);
    [DllImport("kernel32.dll")]
    static extern bool GetProcessInformation(SafeProcessHandle process, int info, out uint level, int size);
    [DllImport("kernel32.dll")]
    static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

    internal static bool Exited(SafeProcessHandle process) =>
        !process.IsInvalid && GetExitCodeProcess(process, out var code) && code != 259; // STILL_ACTIVE

    static bool ProtectedProcess(SafeProcessHandle process)
    {
        const int ProcessProtectionLevelInfo = 7;
        const uint ProtectionLevelNone = 0xfffffffe;
        return GetProcessInformation(process, ProcessProtectionLevelInfo, out var level, sizeof(uint))
            && level != ProtectionLevelNone;
    }

    static string Image(SafeProcessHandle process)
    {
        var path = new char[512];
        var size = path.Length;
        if (!QueryFullProcessImageName(process, 0, path, ref size))
        {
            if (Marshal.GetLastWin32Error() != 122) throw new Win32Exception();
            path = new char[32768];
            size = path.Length;
            if (!QueryFullProcessImageName(process, 0, path, ref size)) throw new Win32Exception();
        }
        return new string(path, 0, size);
    }
    public void LaunchChrome(IEnumerable<string> startUrls)
    {
        if (Session is not int session) return;
        var urls = startUrls.Select(url => new Uri(url).AbsoluteUri).ToArray();
        if (urls.Any(url => !url.StartsWith("https://", StringComparison.Ordinal) || url.Contains('"')))
            throw new InvalidDataException("Invalid Chrome start URL.");
        SessionLauncher.Start(child, session, Chrome, "--new-window " + string.Join(" ", urls.Select(url => $"\"{url}\"")));
    }

    List<WindowsSession.Entry> Children() => WindowsSession.Processes().Where(p => p.Session > 0 && p.Owner == child).ToList();
    public void CloseChrome()
    {
        static bool ChromeProcess(WindowsSession.Entry p) => p.Name.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase);
        // WTS may still list exiting renderers, and Chrome can respawn helper processes while closing.
        VerifyChromeClosed(
            () => Children().Where(ChromeProcess).ToArray(),
            targets => { foreach (var p in targets) Close(p); },
            Thread.Sleep);
    }

    internal static void VerifyChromeClosed<T>(Func<IReadOnlyList<T>> running, Action<IReadOnlyList<T>> close, Action<int> delay)
    {
        for (var pass = 0; ; pass++)
        {
            var targets = running();
            if (targets.Count == 0) return;
            if (pass == 3) throw new IOException("Chrome still running.");
            close(targets);
            for (var wait = 0; wait < 5; wait++)
            {
                if (running().Count == 0) return;
                delay(100);
            }
        }
    }
    private static string? Image(int pid)
    {
        using var handle = OpenProcess(QueryLimitedInformation, false, pid);
        if (handle.IsInvalid) return null;
        try { return Image(handle); }
        catch (Win32Exception) { return null; }
    }
    public void Monitor(OperatingMode? restriction, bool requireAgent = true,
        Action<IReadOnlyDictionary<int, string>>? snapshot = null, Action<string>? onBlocked = null)
    {
        if (Session == null) return;
        var children = Children();
        snapshot?.Invoke(children.Where(p => p.Session == Session).ToDictionary(p => p.Id, p => p.Name));
        if (Session is int id && requireAgent && !children.Any(p => p.Session == id &&
            p.Name.Equals("ManagerPC.Agent.exe", StringComparison.OrdinalIgnoreCase) &&
            Agent.Equals(Image(p.Id), StringComparison.OrdinalIgnoreCase)))
            SessionLauncher.Start(child, id, Agent, restriction.HasValue ? "--managed" : "");
        if (restriction == null) return;
        Exception? failure = null;
        HashSet<string> closed = new(StringComparer.OrdinalIgnoreCase);
        foreach (var process in children)
        {
            if (process.Session != Session) continue;
            bool restricted = AppDecision.Restrict(process.Name, true, restriction.Value);
            if (restriction != OperatingMode.General && !restricted)
            {
                if (process.Name.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase))
                    restricted = Image(process.Id) is { } image && !Chrome.Equals(image, StringComparison.OrdinalIgnoreCase);
                else if (process.Name.Equals("ManagerPC.Agent.exe", StringComparison.OrdinalIgnoreCase))
                    restricted = !Agent.Equals(Image(process.Id), StringComparison.OrdinalIgnoreCase);
                else if (Image(process.Id) is { } path)
                    restricted = AppDecision.CanClose(path, WindowsRoot, ProgramFilesRoot);
            }
            if (!restricted) continue;
            try
            {
                if (Close(process) && onBlocked != null && closed.Add(process.Name)) onBlocked(process.Name);
            }
            catch (IOException ex) { failure ??= ex; }
        }
        if (failure != null) throw failure;
    }
    private bool Close(WindowsSession.Entry entry)
    {
        // Pin the handle and recheck both the token and the session before acting on a sampled PID.
        var operation = "open";
        using var handle = OpenProcess(QueryLimitedInformation, false, entry.Id);
        try
        {
            // MainModule reads process memory and Process.SafeHandle requests full access.
            // Neither is needed to identify a Windows component or a protected process.
            if (handle.IsInvalid) throw new Win32Exception();
            if (ProtectedProcess(handle) || Exited(handle)) return false;
            operation = "image";
            var image = Image(handle);
            if (!AppDecision.CanClose(image, WindowsRoot, ProgramFilesRoot) ||
                !Path.GetFileName(image).Equals(entry.Name, StringComparison.OrdinalIgnoreCase)) return false;
            operation = "signature";
            if (securityHelpers.IsVerified(image, entry.Id, handle)) return false;
            operation = "session";
            using var p = Process.GetProcessById(entry.Id);
            if (p.SessionId != entry.Session || p.HasExited) return false;
            operation = "token";
            if (!OpenProcessToken(handle, 8, out var token)) throw new Win32Exception();
            using (token) using (var owner = new WindowsIdentity(token.DangerousGetHandle()))
                if (owner.User != child) return false;
            operation = "close-window";
            if (p.CloseMainWindow() && p.WaitForExit(800)) return true;
            operation = "kill";
            if (p.HasExited) return false;
            p.Kill(false);
            operation = "wait";
            if (!p.WaitForExit(1000)) throw new IOException("Exit timeout.");
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ExternalException
            or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            // WTS can still list a just-exited process while its handles are being released.
            if (Exited(handle) || !Children().Any(p => p.Id == entry.Id && p.Session == entry.Session && p.Name == entry.Name))
                return false;
            var cause = ex.GetBaseException();
            cause.Data["app"] = entry.Name;
            cause.Data["processId"] = entry.Id;
            cause.Data["operation"] = operation;
            throw new IOException("Child app could not be closed.", ex);
        }
    }
}
