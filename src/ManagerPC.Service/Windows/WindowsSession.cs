using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ManagerPC.Service.Windows;

// Modern Standby can run background work. Count the union of screen-off and lid-closed
// intervals, including transitions that happen entirely between two service polls.
internal sealed class DisplayClock(Func<long> readAwake)
{
    private readonly object gate = new();
    private bool displayOn = true, lidClosed;
    private long? offAt;
    private long excluded;
    public (bool DisplayOn, bool LidClosed) State { get { lock (gate) return (displayOn, lidClosed); } }
    public bool On { get { lock (gate) return !offAt.HasValue; } }
    public void Set(bool? on = null, bool? closed = null)
    {
        lock (gate)
        {
            displayOn = on ?? displayOn;
            lidClosed = closed ?? lidClosed;
            if (!displayOn || lidClosed) offAt ??= readAwake();
            else if (offAt is long start)
            {
                excluded += Math.Max(0, readAwake() - start);
                offAt = null;
            }
        }
    }
    public long Ticks() { lock (gate) return (offAt ?? readAwake()) - excluded; }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsSession : IDisposable
{
    public sealed record Entry(int Id, int Session, string Name, SecurityIdentifier? Owner);
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo
    {
        public int Session, Id;
        public nint Name, Sid;
        public uint Threads, Handles, Page, PeakPage, Working, PeakWorking;
        public long UserTime, KernelTime;
    }
    [DllImport("wtsapi32.dll", SetLastError = true)]
    static extern bool WTSEnumerateProcessesExW(nint server, ref int level, int session, out nint buffer, out int count);
    [DllImport("wtsapi32.dll")] static extern bool WTSFreeMemoryExW(int type, nint buffer, int count);
    [DllImport("wtsapi32.dll")] static extern bool WTSQuerySessionInformationW(nint server, int id, int info, out nint data, out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(nint data);
    [DllImport("wtsapi32.dll", SetLastError = true)] internal static extern bool WTSQueryUserToken(int id, out SafeAccessTokenHandle token);
    [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll")] static extern bool QueryUnbiasedInterruptTime(out long time);
    [DllImport("MDMRegistration.dll", ExactSpelling = true)]
    static extern int IsDeviceRegisteredWithManagement(out bool registered, uint length, nint name);

    public static bool UnmanagedDevice()
    {
        try { return IsDeviceRegisteredWithManagement(out var registered, 0, 0) == 0 && !registered; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    public static long AwakeTicks() => QueryUnbiasedInterruptTime(out var t) ? t : throw new Win32Exception();
    public static List<Entry> Processes()
    {
        int level = 1;
        if (!WTSEnumerateProcessesExW(0, ref level, -2, out var buffer, out int count)) throw new Win32Exception();
        try
        {
            var records = new List<Entry>();
            int size = Marshal.SizeOf<ProcessInfo>();
            for (int i = 0; i < count; i++)
            {
                var p = Marshal.PtrToStructure<ProcessInfo>(buffer + size * i);
                if (p.Id <= 0 || p.Name == 0) continue;
                records.Add(new(p.Id, p.Session, Marshal.PtrToStringUni(p.Name)!, p.Sid == 0 ? null : new SecurityIdentifier(p.Sid)));
            }
            return records;
        }
        finally { WTSFreeMemoryExW(1, buffer, count); }
    }
    public static bool Unlocked(int id)
    {
        if (!WTSQuerySessionInformationW(0, id, 25, out var data, out var size)) return false;
        try
        {
            // WTSINFOEXW Level 1 union is aligned to 8 bytes on the supported x64 target.
            return size >= 20 && Marshal.ReadInt32(data) == 1 && Marshal.ReadInt32(data, 8) == id &&
                Marshal.ReadInt32(data, 12) == 0 && Marshal.ReadInt32(data, 16) == 1;
        }
        finally { WTSFreeMemory(data); }
    }
    internal static bool ProfileLoaded(string sid, string[] hives) =>
        hives.Contains(sid, StringComparer.OrdinalIgnoreCase) &&
        hives.Contains(sid + "_Classes", StringComparer.OrdinalIgnoreCase);

    public static int? ActiveChild(SecurityIdentifier sid) => ConsoleUser(sid, null).Child;
    public static (int? Child, bool? Parent) ConsoleUser(SecurityIdentifier sid, SecurityIdentifier? parent)
    {
        int id = unchecked((int)WTSGetActiveConsoleSessionId());
        if (id <= 0 || !WTSQueryUserToken(id, out var token)) return (null, null);
        using (token) using (var user = new WindowsIdentity(token.DangerousGetHandle()))
        {
            if (user.User != sid) return (null, parent != null && user.User == parent);
            if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                throw new UnauthorizedAccessException("Child account must be standard.");
            // A token can be available while ProfSvc is still loading or unloading the profile.
            // Enumerate HKU without opening either child hive. Keep the timer paused during transitions.
            if (!Unlocked(id) || !ProfileLoaded(sid.Value, Registry.Users.GetSubKeyNames()))
                return (null, false);
            return (id, false);
        }
    }
    static readonly Guid Display = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    static readonly Guid Lid = new("BA3E0F4D-B817-4094-A2D1-D56379E6A0F3");
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate uint Notify(nint context, uint type, nint setting);
    [StructLayout(LayoutKind.Sequential)] struct Subscription { public nint Callback, Context; }
    [DllImport("Powrprof.dll")] static extern uint PowerSettingRegisterNotification(in Guid setting, uint flags, ref Subscription subscription, out nint registration);
    [DllImport("Powrprof.dll")] static extern uint PowerSettingUnregisterNotification(nint registration);
    readonly Notify callback;
    readonly nint display, lid;
    readonly DisplayClock displayClock = new(AwakeTicks);
    public long DisplayAwakeTicks() => displayClock.Ticks();
    public static bool Charge(bool child, bool unlocked, bool displayOn, bool lidClosed) =>
        child && unlocked && displayOn && !lidClosed;
    public bool Active(int? child)
    {
        var (on, closed) = displayClock.State;
        return Charge(child.HasValue, child is int id && Unlocked(id), on, closed);
    }
    public WindowsSession()
    {
        callback = (_, kind, pointer) =>
        {
            if (kind == 0x8013 && pointer != 0 && Marshal.ReadInt32(pointer, 16) >= 4)
            {
                var setting = Marshal.PtrToStructure<Guid>(pointer);
                int value = Marshal.ReadInt32(pointer, 20);
                try
                {
                    if (setting == Display) displayClock.Set(on: value != 0);
                    if (setting == Lid) displayClock.Set(closed: value == 0);
                }
                catch (Win32Exception) { return 1; }
            }
            return 0;
        };
        var subscription = new Subscription { Callback = Marshal.GetFunctionPointerForDelegate(callback) };
        var result = PowerSettingRegisterNotification(Display, 2, ref subscription, out display);
        if (result != 0) throw new Win32Exception((int)result);
        PowerSettingRegisterNotification(Lid, 2, ref subscription, out lid);
    }
    public void Dispose()
    {
        if (display != 0) PowerSettingUnregisterNotification(display);
        if (lid != 0) PowerSettingUnregisterNotification(lid);
        GC.KeepAlive(callback);
    }
}
