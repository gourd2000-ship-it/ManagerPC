using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
namespace ManagerPC.Service.Windows;

[SupportedOSPlatform("windows")]
internal static class SessionLauncher
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, Width, Height, CharsX, CharsY, Fill, Flags;
        public short Show, ReservedSize;
        public nint ReservedBuffer, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo { public nint Process, Thread; public int ProcessId, ThreadId; }
    [DllImport("userenv.dll", SetLastError = true)]
    static extern bool CreateEnvironmentBlock(out nint environment, SafeAccessTokenHandle token, bool inherit);
    [DllImport("userenv.dll")] static extern bool DestroyEnvironmentBlock(nint env);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessAsUserW(SafeAccessTokenHandle token, string path, System.Text.StringBuilder command,
        nint processAttributes, nint threadAttributes, bool inherit, uint flags, nint env, string cwd, ref Startup startup, out ProcessInfo process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);

    public static void Start(SecurityIdentifier child, int session, string path, string arg)
    {
        if (!File.Exists(path)) throw new FileNotFoundException();
        if (!WindowsSession.WTSQueryUserToken(session, out var token)) throw new Win32Exception();
        using (token) using (var id = new WindowsIdentity(token.DangerousGetHandle()))
        {
            if (id.User != child || WindowsSession.ActiveChild(child) != session) throw new UnauthorizedAccessException();
            if (!CreateEnvironmentBlock(out var environment, token, false)) throw new Win32Exception();
            try
            {
                var startup = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = @"winsta0\default" };
                if (!CreateProcessAsUserW(token, path, new($"\"{path}\" {arg}"), 0, 0, false, 0x400, environment,
                    Path.GetDirectoryName(path)!, ref startup, out var created)) throw new Win32Exception();
                CloseHandle(created.Thread); CloseHandle(created.Process);
            }
            finally { DestroyEnvironmentBlock(environment); }
        }
    }
}
