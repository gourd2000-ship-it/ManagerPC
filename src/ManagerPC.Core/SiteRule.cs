namespace ManagerPC.Core;

public sealed record SiteRule(
    string Id,
    string Name,
    string StartUrl,
    bool Enabled,
    bool AllowExport,
    IReadOnlyList<string> AllowedUrls,
    IReadOnlyList<string> MicrophoneOrigins,
    int Revision = 1);

public static class SiteRules
{
    public const string LittleFoxOrigin = "https://school.littlefox.co.kr";
    public static bool IsLittleFox(SiteRule site) =>
        Uri.TryCreate(site.StartUrl, UriKind.Absolute, out var uri) &&
        uri.GetLeftPart(UriPartial.Authority).Equals(LittleFoxOrigin, StringComparison.OrdinalIgnoreCase);

    private static readonly string[] BlockedHosts =
        ["youtube.com", "youtu.be", "youtube-nocookie.com", "googlevideo.com", "ytimg.com", "google.com"];

    public static IReadOnlyList<string> Validate(IEnumerable<SiteRule> sites)
    {
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var site in sites)
        {
            if (string.IsNullOrWhiteSpace(site.Id) || site.Id.Length > 64 ||
                site.Id.Any(c => !char.IsLetterOrDigit(c) && c is not '-' and not '_') || !ids.Add(site.Id))
                errors.Add("Invalid or duplicate site ID.");
            if (site.Revision < 1 || string.IsNullOrWhiteSpace(site.Name) || site.Name.Length > 100)
                errors.Add("Missing site name.");
            if (!TryHttps(site.StartUrl, out var start))
                errors.Add("Invalid start URL.");
            var allowed = new List<Uri>();
            foreach (var value in site.AllowedUrls)
            {
                if (!TryHttps(value, out var uri))
                    errors.Add("Invalid allowed URL.");
                else
                    allowed.Add(uri!);
            }
            if (start is not null && !allowed.Any(uri =>
                uri.Scheme == start.Scheme && uri.IdnHost == start.IdnHost && uri.Port == start.Port &&
                (uri.AbsolutePath == "/" || uri.AbsolutePath == start.AbsolutePath)))
                errors.Add("Start URL is not explicitly allowed.");
            foreach (var value in site.MicrophoneOrigins)
            {
                if (!TryHttps(value, out var uri) || uri!.AbsolutePath != "/" ||
                    !allowed.Any(a => a.IdnHost == uri.IdnHost && a.Port == uri.Port))
                    errors.Add("Invalid microphone origin.");
            }
        }
        return errors;
    }

    private static bool TryHttps(string value, out Uri? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(value) || value.Contains('*') ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
            uri.HostNameType != UriHostNameType.Dns || !uri.IdnHost.Contains('.') ||
            uri.IdnHost.EndsWith('.') || uri.IdnHost.Contains('_') || value.Contains('\\') ||
            value.Any(char.IsControl) || uri.Port < 1)
            return false;
        var host = uri.IdnHost.TrimEnd('.');
        if (BlockedHosts.Any(blocked => host.Equals(blocked, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + blocked, StringComparison.OrdinalIgnoreCase)))
            return false;
        result = uri;
        return true;
    }
}
