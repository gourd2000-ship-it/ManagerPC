using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using ManagerPC.Core;
using Microsoft.Win32.SafeHandles;

namespace ManagerPC.Service.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsEnforcement(SecurityIdentifier child, ChromeStore? store) : IEnforcement
{
    public int? Session { get; set; }
    static readonly string WindowsRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static readonly string Agent = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Agent", "ManagerPC.Agent.exe"));
    static readonly string Chrome = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
        .Select(x => Path.Combine(Environment.GetFolderPath(x), @"Google\Chrome\Application\chrome.exe"))
        .FirstOrDefault(File.Exists) ?? "";
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(SafeProcessHandle process, int access, out SafeAccessTokenHandle token);
    public IReadOnlyDictionary<string, object> Read() => store!.Read();
    public void Write(IReadOnlyDictionary<string, object?> edits) => store!.Write(edits);
    public void LaunchChrome()
    {
        if (Session is int session) SessionLauncher.Start(child, session, Chrome, "");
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
        try { using var p = Process.GetProcessById(pid); return p.MainModule?.FileName; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException) { return null; }
    }
    public void Monitor(OperatingMode mode, bool requireAgent, bool managed, bool timeLimitOnly = false)
    {
        if (!managed && Session == null) return;
        var children = Children();
        if (Session is int id && requireAgent && !children.Any(p => p.Session == id &&
            p.Name.Equals("ManagerPC.Agent.exe", StringComparison.OrdinalIgnoreCase) &&
            Agent.Equals(Image(p.Id), StringComparison.OrdinalIgnoreCase)))
            SessionLauncher.Start(child, id, Agent, managed || timeLimitOnly ? "--managed" : "");
        if (!managed && (!timeLimitOnly || mode != OperatingMode.Waiting)) return;
        foreach (var process in children)
        {
            if (!managed && process.Session != Session) continue;
            var allowedMode = Session == null || process.Session == Session ? mode : OperatingMode.Waiting;
            if (AppDecision.Restrict(process.Name, true, allowedMode)) Close(process);
        }
    }
    private void Close(WindowsSession.Entry entry)
    {
        // Pin the handle and recheck both the token and the session before acting on a sampled PID.
        try
        {
            if (Image(entry.Id) is { } initial && !AppDecision.CanClose(initial, WindowsRoot)) return;
            using var p = Process.GetProcessById(entry.Id);
            if (p.SessionId != entry.Session || p.HasExited) return;
            if (!OpenProcessToken(p.SafeHandle, 8, out var token)) throw new Win32Exception();
            using (token) using (var owner = new WindowsIdentity(token.DangerousGetHandle()))
                if (owner.User != child) return;
            var image = p.MainModule?.FileName;
            if (image == null || !AppDecision.CanClose(image, WindowsRoot) ||
               !Path.GetFileName(image).Equals(entry.Name, StringComparison.OrdinalIgnoreCase)) return;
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
