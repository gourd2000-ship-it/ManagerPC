namespace ManagerPC.Core;

public sealed record ChromePolicy(OperatingMode Mode, Dictionary<string, object> Values, Dictionary<string, string[]> Lists)
{
    public bool CanStart => Mode != OperatingMode.Waiting && Lists["RestoreOnStartupURLs"].Length > 0;
    public static ChromePolicy Probe(SiteRule[] sites, string selected, bool export)
    {
        var ids = selected.Split(',');
        if (ids.Any(id => !sites.Any(site => site.Enabled && site.Id == id)) || ids.Distinct().Count() != ids.Length)
            throw new ArgumentException("Use active, distinct site IDs.");
        return Build(OperatingMode.Homework, sites, new(DateTimeOffset.MaxValue, ids, export));
    }
    public static ChromePolicy Build(OperatingMode mode, SiteRule[] sites, HomeworkGrant? grant)
    {
        var chosen = sites.Where(s => s.Enabled && (mode == OperatingMode.General ||
            mode == OperatingMode.Homework && grant != null && grant.SiteIds.Contains(s.Id))).ToArray();
        if (mode == OperatingMode.Homework && (chosen.Length == 0 || chosen.Length != grant!.SiteIds.Length))
            throw new InvalidDataException("Invalid active grant.");
        var rules = chosen.Length > 0 ? PolicyBuilder.BuildHomework(chosen, mode == OperatingMode.Homework && grant!.Export)
            : new HomeworkPolicy([], [], [], 3);
        static string Filter(string url)
        {
            var uri = new Uri(url);
            return $"https://.{uri.IdnHost}:{uri.Port}{uri.AbsolutePath}";
        }
        return new(mode, new()
        {
            ["IncognitoModeAvailability"] = 1,
            ["BrowserGuestModeEnabled"] = 0,
            ["BrowserAddPersonEnabled"] = 0,
            ["BrowserSignin"] = 0,
            ["DeveloperToolsAvailability"] = 2,
            ["BackgroundModeEnabled"] = 0,
            ["DnsOverHttpsMode"] = "off",
            ["RestoreOnStartup"] = 4,
            ["AudioCaptureAllowed"] = 0,
            ["DownloadRestrictions"] = rules.DownloadRestrictions
        }, new()
        {
            ["ExtensionInstallBlocklist"] = ["*"],
            ["URLBlocklist"] = ["*"],
            ["URLAllowlist"] = rules.AllowedUrls.Select(Filter).ToArray(),
            // Homework opens named windows, sometimes before submitting the lesson form.
            ["PopupsAllowedForUrls"] = mode == OperatingMode.Homework && chosen.Any(SiteRules.IsLittleFox)
                ? [SiteRules.LittleFoxOrigin + ":443"] : [],
            ["RestoreOnStartupURLs"] = rules.StartUrls.ToArray(),
            ["AudioCaptureAllowedUrls"] = rules.MicrophoneOrigins.Select(u => new Uri(u).GetLeftPart(UriPartial.Authority)).ToArray()
        });
    }
    public Dictionary<string, object?> Diff(IReadOnlyDictionary<string, object> current)
    {
        var desired = new Dictionary<string, object>(Values);
        foreach (var (name, urls) in Lists)
            for (int i = 0; i < urls.Length; i++) desired.Add($"{name}/{i + 1}", urls[i]);
        var edits = new Dictionary<string, object?>();
        foreach (var (k, v) in desired)
            if (!current.TryGetValue(k, out var old) || !Equals(v, old)) edits[k] = v;
        foreach (var key in current.Keys)
        {
            var parts = key.Split('/');
            if (parts.Length == 2 && Lists.ContainsKey(parts[0]) && uint.TryParse(parts[1], out _) && !desired.ContainsKey(key))
                edits[key] = null;
        }
        return edits;
    }
}

public static class AppDecision
{
    private static readonly HashSet<string> Essential = new(StringComparer.OrdinalIgnoreCase)
    {
        "ManagerPC.Agent.exe","explorer.exe","sihost.exe","taskhostw.exe","ctfmon.exe","TextInputHost.exe",
        "RuntimeBroker.exe","ShellExperienceHost.exe","StartMenuExperienceHost.exe","ApplicationFrameHost.exe",
        "fontdrvhost.exe","dwm.exe","csrss.exe","winlogon.exe","userinit.exe","LogonUI.exe","conhost.exe",
        "TabTip.exe","dllhost.exe","SystemSettingsBroker.exe","SecurityHealthSystray.exe"
    };
    public static bool CanClose(string path, string windowsRoot, string? programFiles = null)
    {
        if (!Path.IsPathFullyQualified(path)) return false;
        if (path.StartsWith(windowsRoot.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(programFiles) &&
            path.Equals(Path.Combine(programFiles, @"Common Files\microsoft shared\ink\TabTip.exe"), StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }
    public static bool Restrict(string exe, bool target, OperatingMode mode)
    {
        if (!target || Essential.Contains(exe)) return false;
        if (exe.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase)) return true;
        if (exe.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase)) return mode == OperatingMode.Waiting;
        return mode != OperatingMode.General;
    }
}
