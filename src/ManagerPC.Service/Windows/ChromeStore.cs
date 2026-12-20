using System.Runtime.Versioning;
using ManagerPC.Core;
using Microsoft.Win32;
namespace ManagerPC.Service.Windows;

[SupportedOSPlatform("windows")]
public sealed class ChromeStore(RegistryKey key)
{
    public const string Path = @"SOFTWARE\Policies\Google\Chrome";
    private readonly ChromePolicy owned = ChromePolicy.Build(OperatingMode.Waiting, [], null);
    public Dictionary<string, object> Read()
    {
        var result = new Dictionary<string, object>();
        foreach (var name in owned.Values.Keys)
            if (key.GetValue(name) is { } value) result[name] = value;
        foreach (var name in owned.Lists.Keys)
        {
            using var list = key.OpenSubKey(name);
            if (list == null) continue;
            foreach (var index in list.GetValueNames())
                if (uint.TryParse(index, out _) && list.GetValue(index) is { } item) result[name + "/" + index] = item;
        }
        return result;
    }
    public void Write(IReadOnlyDictionary<string, object?> changes)
    {
        foreach (var (name, value) in changes)
        {
            var parts = name.Split('/');
            if (parts.Length == 1 && owned.Values.ContainsKey(name) && value != null) key.SetValue(name, value);
            else if (parts.Length == 2 && owned.Lists.ContainsKey(parts[0]) && uint.TryParse(parts[1], out _))
            {
                using var list = key.CreateSubKey(parts[0]);
                if (value == null) list.DeleteValue(parts[1], false);
                else list.SetValue(parts[1], value);
            }
            else throw new InvalidOperationException("Unexpected policy.");
        }
    }
}
