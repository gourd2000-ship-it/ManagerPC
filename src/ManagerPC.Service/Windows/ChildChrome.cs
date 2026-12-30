using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using ManagerPC.Core;
using Microsoft.Win32;

namespace ManagerPC.Service.Windows;

// Only open an already loaded child profile. Never create a SID hive or fall back to HKLM/HKCU.
[SupportedOSPlatform("windows")]
internal sealed class ChildChrome(SecurityIdentifier child, string folder, WindowsEnforcement platform) : IEnforcement
{
    private const string Audio = "AudioCaptureAllowedUrls/";
    private readonly string file = Path.Combine(folder, "chrome-" + child.Value + ".json");
    private Coordinator? coordinator;
    private string[] startUrls = [];
    private Dictionary<string, object?>? originals;

    private Dictionary<string, object?> Load()
    {
        if (!File.Exists(file)) return new();
        var saved = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(file))
            ?? throw new InvalidDataException();
        return saved.ToDictionary(pair => pair.Key, pair => pair.Value.ValueKind switch
        {
            JsonValueKind.String => (object?)pair.Value.GetString(),
            JsonValueKind.Number => pair.Value.GetInt32(),
            JsonValueKind.Null => null,
            _ => throw new InvalidDataException()
        });
    }

    private void Save(Dictionary<string, object?> values)
    {
        if (values.Count == 0) File.Delete(file);
        else
        {
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(values));
            File.Move(temp, file, true);
        }
        originals = values;
    }

    // Recheck after slow browser or backup operations. Only explicit offline recovery has no session.
    private RegistryKey OpenProfile(bool writable)
    {
        if (platform.Session is int session && WindowsSession.ActiveChild(child) != session)
            throw new IOException("Child session changed.");
        return Registry.Users.OpenSubKey(child.Value, writable)
            ?? throw new IOException("Child profile unavailable.");
    }

    private Dictionary<string, object> Read()
    {
        using var profile = OpenProfile(false);
        using var key = profile.OpenSubKey(ChromeStore.Path);
        return key == null ? new() : new ChromeStore(key).Read();
    }

    IReadOnlyDictionary<string, object> IEnforcement.Read() => Read();
    void IEnforcement.CloseChrome() => platform.CloseChrome();
    public void CloseAfterFault()
    {
        // A verified policy in the registry no longer means its browser is running.
        coordinator = null;
        platform.CloseChrome();
    }
    void IEnforcement.LaunchChrome() => platform.LaunchChrome(startUrls);
    void IEnforcement.Write(IReadOnlyDictionary<string, object?> edits) => ApplyEdits(edits, Read());

    private void ApplyEdits(IReadOnlyDictionary<string, object?> edits, Dictionary<string, object> current)
    {
        // Persist the first value of every affected entry before writing, including missing entries.
        var saved = new Dictionary<string, object?>(originals!);
        foreach (var key in edits.Keys) saved.TryAdd(key, current.GetValueOrDefault(key));
        if (saved.Count != originals!.Count) Save(saved);
        using var profile = OpenProfile(true);
        using var chrome = profile.CreateSubKey(ChromeStore.Path);
        new ChromeStore(chrome).Write(edits);
    }

    public void Reconcile(ChromePolicy? policy, bool littleFox, bool recovery = false)
    {
        if (!recovery && !platform.Session.HasValue) return;
        originals ??= Load();
        if (policy == null && !littleFox && originals.Count == 0 && coordinator == null) return;
        if (policy != null)
        {
            using var machine = Registry.LocalMachine.OpenSubKey(ChromeStore.Path);
            if (machine != null && new ChromeStore(machine).Read().Count != 0)
                throw new InvalidDataException("Conflicting device Chrome policy.");
            coordinator ??= new Coordinator(this);
            startUrls = policy.Lists["RestoreOnStartupURLs"];
            coordinator.Apply(policy, platform.Session);
            return;
        }

        // Restore only the entries we changed. Leave the Little Fox exception in the child profile
        // between assignments, even when the homework switch is off.
        var current = Read();
        var desired = new Dictionary<string, object?>(originals);
        var keep = new Dictionary<string, object?>();
        if (littleFox)
        {
            var audio = current.Where(p => p.Key.StartsWith(Audio, StringComparison.Ordinal))
                .ToDictionary(p => p.Key, p => p.Value);
            foreach (var (name, value) in originals.Where(p => p.Key.StartsWith(Audio, StringComparison.Ordinal)))
            {
                if (value == null) audio.Remove(name);
                else audio[name] = value;
            }
            if (!audio.Values.Contains(SiteRules.LittleFoxOrigin))
            {
                int index = 1;
                while (audio.ContainsKey(Audio + index)) index++;
                var name = Audio + index;
                desired[name] = SiteRules.LittleFoxOrigin;
                keep[name] = null;
            }
        }
        var edits = desired.Where(p => !Equals(current.GetValueOrDefault(p.Key), p.Value))
            .ToDictionary(p => p.Key, p => p.Value);
        if (!recovery && (coordinator != null || originals.Keys.Any(k => !k.StartsWith(Audio, StringComparison.Ordinal))))
            platform.CloseChrome();
        if (edits.Count > 0)
        {
            ApplyEdits(edits, current);
            var actual = Read();
            if (edits.Any(p => !Equals(actual.GetValueOrDefault(p.Key), p.Value)))
                throw new IOException("Child Chrome restore failed.");
        }
        if (originals.Count != keep.Count || keep.Any(p => !originals.ContainsKey(p.Key))) Save(keep);
        coordinator = null;
    }
}
