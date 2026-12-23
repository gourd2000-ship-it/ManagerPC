using System.Text.Json;
using ManagerPC.Core;

namespace ManagerPC.Service.Sites;

public sealed record SiteConfiguration(int SchemaVersion, List<SiteRule> Sites);

public sealed class SiteStore(string path)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    public static SiteConfiguration Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            RejectDuplicateProperties(document.RootElement);
            if (!document.RootElement.TryGetProperty("schemaVersion", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var schema) || schema != 1 ||
                !document.RootElement.TryGetProperty("sites", out var sites) || sites.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Unsupported or incomplete site configuration.");

            foreach (var site in sites.EnumerateArray())
            {
                if (site.ValueKind != JsonValueKind.Object ||
                    !Has(site, "id", JsonValueKind.String) || !Has(site, "name", JsonValueKind.String) ||
                    !Has(site, "startUrl", JsonValueKind.String) || !HasBoolean(site, "enabled") ||
                    (site.TryGetProperty("allowExport", out _) && !HasBoolean(site, "allowExport")) || !Has(site, "allowedUrls", JsonValueKind.Array) ||
                    (site.TryGetProperty("microphoneOrigins", out _) && !Has(site, "microphoneOrigins", JsonValueKind.Array)))
                    throw new InvalidDataException("Incomplete site entry.");
            }

            var config = JsonSerializer.Deserialize<SiteConfiguration>(json, Options)
                ?? throw new InvalidDataException("Missing site configuration.");
            for (int index = 0; index < config.Sites.Count; index++)
            {
                var rule = UpgradeLittleFox(config.Sites[index]);
                var origins = rule.MicrophoneOrigins ?? [];
                if (SiteRules.IsLittleFox(rule) && !origins.Any(o =>
                    string.Equals(o?.TrimEnd('/'), SiteRules.LittleFoxOrigin, StringComparison.OrdinalIgnoreCase)))
                    origins = [.. origins, SiteRules.LittleFoxOrigin];
                config.Sites[index] = rule with { MicrophoneOrigins = origins };
            }
            if (config.Sites.Count > 100 || config.Sites.Sum(s => s.AllowedUrls.Count) > 1000 ||
                config.Sites.Sum(s => s.MicrophoneOrigins.Count) > 1000 ||
                config.Sites.Any(s => s is null || s.AllowedUrls is null || s.MicrophoneOrigins is null ||
                s.AllowedUrls.Any(u => u is null) || s.MicrophoneOrigins.Any(u => u is null)) ||
                SiteRules.Validate(config.Sites).Count != 0)
                throw new InvalidDataException("Invalid site rules.");
            return config;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            throw new InvalidDataException("Invalid site configuration.", ex);
        }
    }

    // Only migrate the original preset. Keep parent-defined rules and toggles intact.
    private static SiteRule UpgradeLittleFox(SiteRule rule)
    {
        const string oldOrigin = "https://www.littlefox.co.kr";
        if (rule is not { Id: "fox", Revision: 1, Name: "리틀팍스", StartUrl: oldOrigin + "/",
            AllowedUrls: [oldOrigin + "/"], MicrophoneOrigins: null or [] or [oldOrigin] })
            return rule;

        const string start = SiteRules.LittleFoxOrigin + "/";
        return rule with
        {
            Revision = 2, Name = "리틀팍스 어학원", StartUrl = start,
            AllowedUrls = [start], MicrophoneOrigins = [SiteRules.LittleFoxOrigin]
        };
    }

    public SiteConfiguration Read() => Parse(File.ReadAllText(path));

    public void Replace(string json)
    {
        _ = Parse(json);
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, json);
            File.Move(temp, fullPath, true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static bool Has(JsonElement item, string name, JsonValueKind kind) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == kind;

    private static bool HasBoolean(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) &&
        (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False);

    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate JSON property.");
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) RejectDuplicateProperties(item);
        }
    }
}
