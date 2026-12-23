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
    static readonly string WindowsRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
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
        var targets = Children().Where(p => p.Name.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var p in targets) Close(p);
        if (Children().Any(p => p.Name.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Chrome still running.");
    }
    private static string? Image(int pid)
    {
        using var handle = OpenProcess(QueryLimitedInformation, false, pid);
        if (handle.IsInvalid) return null;
        try { return Image(handle); }
        catch (Win32Exception) { return null; }
    }
    public void Monitor(OperatingMode? restriction, bool requireAgent = true)
    {
        if (Session == null) return;
        var children = Children();
        if (Session is int id && requireAgent && !children.Any(p => p.Session == id &&
            p.Name.Equals("ManagerPC.Agent.exe", StringComparison.OrdinalIgnoreCase) &&
            Agent.Equals(Image(p.Id), StringComparison.OrdinalIgnoreCase)))
            SessionLauncher.Start(child, id, Agent, restriction.HasValue ? "--managed" : "");
        if (restriction == null) return;
        Exception? failure = null;
        foreach (var process in children)
        {
            if (process.Session != Session) continue;
            bool restricted = AppDecision.Restrict(process.Name, true, restriction.Value);
            if (restriction == OperatingMode.Homework && !restricted)
            {
                if (process.Name.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase))
                    restricted = Image(process.Id) is { } image && !Chrome.Equals(image, StringComparison.OrdinalIgnoreCase);
                else if (process.Name.Equals("ManagerPC.Agent.exe", StringComparison.OrdinalIgnoreCase))
                    restricted = !Agent.Equals(Image(process.Id), StringComparison.OrdinalIgnoreCase);
                else if (Image(process.Id) is { } path)
                    restricted = AppDecision.CanClose(path, WindowsRoot);
            }
            if (!restricted) continue;
            try { Close(process); }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
            {
                ex.Data["app"] = process.Name;
                failure ??= ex;
            }
        }
        if (failure != null) throw new IOException("Child app could not be closed.", failure);
    }
    private void Close(WindowsSession.Entry entry)
    {
        // Pin the handle and recheck both the token and the session before acting on a sampled PID.
        try
        {
            // MainModule reads process memory and Process.SafeHandle requests full access.
            // Neither is needed to identify a Windows component or a protected process.
            using var handle = OpenProcess(QueryLimitedInformation, false, entry.Id);
            if (handle.IsInvalid) throw new Win32Exception();
            if (ProtectedProcess(handle)) return;
            var image = Image(handle);
            if (!AppDecision.CanClose(image, WindowsRoot) ||
                !Path.GetFileName(image).Equals(entry.Name, StringComparison.OrdinalIgnoreCase)) return;
            using var p = Process.GetProcessById(entry.Id);
            if (p.SessionId != entry.Session || p.HasExited) return;
            if (!OpenProcessToken(handle, 8, out var token)) throw new Win32Exception();
            using (token) using (var owner = new WindowsIdentity(token.DangerousGetHandle()))
                if (owner.User != child) return;
            if (p.CloseMainWindow() && p.WaitForExit(800)) return;
            if (!p.HasExited) p.Kill(false);
            if (!p.WaitForExit(1000)) throw new IOException("Exit timeout.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            if (Children().Any(p => p.Id == entry.Id && p.Session == entry.Session && p.Name == entry.Name)) throw;
        }
    }
}
