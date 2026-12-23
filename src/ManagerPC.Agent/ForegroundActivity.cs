using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using ManagerPC.Core;

namespace ManagerPC.Agent;

internal static class ForegroundActivity
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);

    public static FocusSample Capture()
    {
        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out int pid);
        if (pid <= 0) return new(0, null);
        string? host = null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (SiteAddress.Browser(process.ProcessName + ".exe"))
                host = BrowserHost(window, pid);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or COMException or
            System.ComponentModel.Win32Exception or ElementNotAvailableException or UnauthorizedAccessException)
        {
            // A navigation or a closing window may invalidate the accessibility tree.
        }
        return window == GetForegroundWindow() ? new(pid, host) : new(0, null);
    }

    internal static string? BrowserHost(nint window, int pid)
    {
        var root = AutomationElement.FromHandle(window);
        if (root.Current.ClassName != "Chrome_WidgetWin_1") return null;
        // Walk browser chrome only. Never descend into documents, page inputs or dialogs.
        var walker = TreeWalker.ControlViewWalker;
        var remaining = 180;
        string? Find(AutomationElement parent, int depth, bool toolbar)
        {
            if (depth > 14) return null;
            for (var child = walker.GetFirstChild(parent); child != null && --remaining > 0;
                 child = walker.GetNextSibling(child))
            {
                var type = child.Current.ControlType;
                if (type == ControlType.Document || type == ControlType.Window || type == ControlType.Tab ||
                    child.Current.ProcessId != pid) continue;
                if (type == ControlType.Edit)
                {
                    if (!child.Current.HasKeyboardFocus && !child.Current.IsPassword &&
                        (child.Current.ClassName == "OmniboxViewViews" || child.Current.AutomationId == "view_1022" ||
                         toolbar && child.Current.Name is "주소창 및 검색창" or "주소 및 검색 창" or
                            "주소 및 검색창" or "Address and search bar" or "Address and search box") &&
                        child.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern))
                        return SiteAddress.Host(((ValuePattern)pattern).Current.Value);
                    continue;
                }
                if (type != ControlType.ToolBar && type != ControlType.Pane && type != ControlType.Group &&
                    type != ControlType.Custom && type != ControlType.ComboBox) continue;
                var result = Find(child, depth + 1, toolbar || type == ControlType.ToolBar);
                if (result != null) return result;
            }
            return null;
        }
        return Find(root, 0, false);
    }
}
