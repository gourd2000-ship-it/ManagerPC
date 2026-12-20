namespace ManagerPC.Core;

public sealed record HomeworkPolicy(
    IReadOnlyList<string> AllowedUrls,
    IReadOnlyList<string> StartUrls,
    IReadOnlyList<string> MicrophoneOrigins,
    int DownloadRestrictions);

public static class PolicyBuilder
{
    public static HomeworkPolicy BuildHomework(IReadOnlyCollection<SiteRule> sites, bool allowExport)
    {
        if (sites.Count == 0 || sites.Any(site => !site.Enabled) || SiteRules.Validate(sites).Count != 0)
            throw new ArgumentException("Sites must be active and valid.", nameof(sites));
        if (allowExport && !sites.Any(site => site.AllowExport))
            throw new ArgumentException("No selected site allows exports.", nameof(allowExport));

        return new HomeworkPolicy(
            sites.SelectMany(site => site.AllowedUrls).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            sites.Select(site => site.StartUrl).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            sites.SelectMany(site => site.MicrophoneOrigins).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            allowExport ? 0 : 3);
    }
}
