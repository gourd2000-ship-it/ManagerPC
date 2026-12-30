using ManagerPC.Core;
using ManagerPC.Service;
using ManagerPC.Service.Sites;

namespace ManagerPC.Tests;

public class EnforcementTests
{
    readonly SiteRule art = new("art", "Art", "https://art.example/", true, true, ["https://art.example/"], []);
    readonly SiteRule fox = new("fox", "Fox", "https://fox.example/", true, false, ["https://fox.example/"], ["https://fox.example/"]);
    [Theory]
    [InlineData(OperatingMode.Waiting, "", false, 0, 0, 3)]
    [InlineData(OperatingMode.General, "", false, 2, 1, 3)]
    [InlineData(OperatingMode.Homework, "fox", false, 1, 1, 3)]
    [InlineData(OperatingMode.Homework, "art", false, 1, 0, 3)]
    [InlineData(OperatingMode.Homework, "art", true, 1, 0, 0)]
    [InlineData(OperatingMode.Homework, "fox,art", true, 2, 1, 0)]
    [InlineData(OperatingMode.Homework, "fox,art", false, 2, 1, 3)]
    public void Matrix(OperatingMode mode, string sites, bool export, int count, int audio, int downloads)
    {
        var p = ChromePolicy.Build(mode, [art, fox], sites == "" ? null : new(DateTimeOffset.MaxValue, sites.Split(','), export));
        Assert.Equal(4, p.Values["RestoreOnStartup"]);
        Assert.Equal(downloads, p.Values["DownloadRestrictions"]);
        Assert.Equal(count, p.Lists["RestoreOnStartupURLs"].Length);
        Assert.Equal(audio, p.Lists["AudioCaptureAllowedUrls"].Length);
        Assert.Empty(p.Lists["PopupsAllowedForUrls"]);
        Assert.Equal(["*"], p.Lists["URLBlocklist"]);
        Assert.All(p.Lists["URLAllowlist"], u => Assert.StartsWith("https://.", u));
    }
    [Fact]
    public void LittleFoxHomeworkAllowsSchoolPopupsAndMicrophoneOnlyWhenSelected()
    {
        var config = new SiteStore(Path.Combine(AppContext.BaseDirectory, "sites.json")).Read();
        var sites = config.Sites.Select(s => s with { Enabled = true }).ToArray();
        var policy = ChromePolicy.Probe(sites, "fox", false);
        Assert.Equal(["*"], policy.Lists["URLBlocklist"]);
        Assert.Equal(["https://.school.littlefox.co.kr:443/"], policy.Lists["URLAllowlist"]);
        Assert.Equal(["https://school.littlefox.co.kr/"], policy.Lists["RestoreOnStartupURLs"]);
        Assert.Equal(["https://school.littlefox.co.kr"], policy.Lists["AudioCaptureAllowedUrls"]);
        Assert.Equal(["https://school.littlefox.co.kr:443"], policy.Lists["PopupsAllowedForUrls"]);
        var both = ChromePolicy.Probe(sites, "fox,canva", false);
        Assert.Equal(policy.Lists["PopupsAllowedForUrls"], both.Lists["PopupsAllowedForUrls"]);
        Assert.Empty(ChromePolicy.Build(OperatingMode.General, sites, null).Lists["PopupsAllowedForUrls"]);
        var canva = ChromePolicy.Probe(sites, "canva", false);
        Assert.Equal(["https://.www.canva.com:443/"], canva.Lists["URLAllowlist"]);
        Assert.Empty(canva.Lists["AudioCaptureAllowedUrls"]);
        Assert.Empty(canva.Lists["PopupsAllowedForUrls"]);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void OriginalLittleFoxPresetMovesToSchoolAndKeepsParentChoices(bool enabled, bool export)
    {
        const string old = "https://www.littlefox.co.kr";
        var original = new SiteRule("fox", "리틀팍스", old + "/", enabled, export, [old + "/"], enabled ? [old] : []);
        static SiteRule Read(SiteRule rule) => SiteStore.Parse(System.Text.Json.JsonSerializer.Serialize(
            new SiteConfiguration(1, [rule]), System.Text.Json.JsonSerializerOptions.Web)).Sites.Single();

        var site = Read(original);
        Assert.Equal("리틀팍스 어학원", site.Name);
        Assert.Equal(2, site.Revision);
        Assert.Equal(enabled, site.Enabled);
        Assert.Equal(export, site.AllowExport);
        Assert.Equal("https://school.littlefox.co.kr/", site.StartUrl);
        Assert.Equal([site.StartUrl], site.AllowedUrls);
        Assert.Equal(["https://school.littlefox.co.kr"], site.MicrophoneOrigins);
        var custom = Read(original with { AllowedUrls = [old + "/", "https://custom.example/"] });
        Assert.Equal(original.StartUrl, custom.StartUrl);
        Assert.Contains("https://custom.example/", custom.AllowedUrls);
    }

    [Fact]
    public void ReconcilePreservesOtherSettingsAndRemovesObsoleteIndices()
    {
        var p = ChromePolicy.Build(OperatingMode.General, [art, fox], null);
        var fake = new Fake();
        var loop = new Coordinator(fake);
        loop.Apply(p, 2); loop.Apply(p, 2);
        Assert.Equal(["close", "write", "launch"], fake.Actions);
        fake.Data["URLAllowlist/5"] = "stale";
        fake.Data["Other"] = 42;
        loop.Apply(p, 2);
        Assert.False(fake.Data.ContainsKey("URLAllowlist/5"));
        loop.Apply(ChromePolicy.Build(OperatingMode.Waiting, [art], null), 2);
        Assert.False(fake.Data.ContainsKey("URLAllowlist/1"));
        Assert.Equal(42, fake.Data["Other"]);
        Assert.Equal("write", fake.Actions.Last());
    }
    [Fact]
    public void EnrollmentAndRevisionAreValidated()
    {
        Assert.Throws<InvalidDataException>(() => SiteStore.Parse(SessionFlowTests.Sites.Replace("\"id\"", "\"revision\":0,\"id\"")));
        Assert.Throws<InvalidDataException>(() => SiteStore.Parse(SessionFlowTests.Sites.Replace("art.example", "com")));
        Assert.Throws<InvalidDataException>(() => SiteStore.Parse(SessionFlowTests.Sites.Replace("art.example", "youtube.com")));
    }
    [Fact]
    public void SessionDecisionsProtectParentsAndInput()
    {
        Assert.False(AppDecision.Restrict("game.exe", false, OperatingMode.Waiting));
        Assert.False(AppDecision.Restrict("ctfmon.exe", true, OperatingMode.Waiting));
        Assert.False(AppDecision.Restrict("brave.exe", true, OperatingMode.General));
        Assert.True(AppDecision.Restrict("brave.exe", true, OperatingMode.Homework));
        Assert.True(AppDecision.Restrict("msedge.exe", true, OperatingMode.General));
        Assert.True(AppDecision.Restrict("game.exe", true, OperatingMode.Waiting));
    }
    [Fact]
    public void FailedWriteNeverLaunchesAndRetryConverges()
    {
        var fake = new Fake { Fail = true };
        var loop = new Coordinator(fake);
        var p = ChromePolicy.Build(OperatingMode.General, [art], null);
        Assert.Throws<IOException>(() => loop.Apply(p, 5));
        Assert.DoesNotContain("launch", fake.Actions);
        fake.Fail = false; loop.Apply(p, 5); loop.Apply(p, 5);
        Assert.Single(fake.Actions, a => a == "launch");
    }
    [Fact]
    public void RestrictedAppsExcludeWindowsAndParentComponents()
    {
        Assert.False(AppDecision.CanClose(@"C:\Windows\System32\vendor.exe", @"C:\Windows"));
        Assert.False(AppDecision.CanClose(@"C:\Windows\SystemApps\Shell\Shell.exe", @"C:\Windows"));
        Assert.False(AppDecision.CanClose(@"C:\Program Files\Common Files\microsoft shared\ink\TabTip.exe",
            @"C:\Windows", @"C:\Program Files"));
        Assert.True(AppDecision.CanClose(@"C:\Users\Example\TabTip.exe", @"C:\Windows", @"C:\Program Files"));
        Assert.True(AppDecision.CanClose(@"C:\Users\Example\game.exe", @"C:\Windows"));
    }
    [Fact]
    public void BrowserProbeBuildsPolicyFromExplicitActiveSitesOnly()
    {
        Assert.Throws<ArgumentException>(() => ChromePolicy.Probe([art, fox], "missing", false));
        Assert.Throws<ArgumentException>(() => ChromePolicy.Probe([art with { Enabled = false }], "art", true));
        Assert.Equal(0, ChromePolicy.Probe([art, fox], "art,fox", true).Values["DownloadRestrictions"]);
        Assert.Equal(3, ChromePolicy.Probe([art, fox], "fox", false).Values["DownloadRestrictions"]);
    }
    class Fake : IEnforcement
    {
        public Dictionary<string, object> Data = new();
        public bool Fail;
        public List<string> Actions = new();
        public IReadOnlyDictionary<string, object> Read() => Data;
        public void CloseChrome() { Actions.Add("close"); }
        public void Write(IReadOnlyDictionary<string, object?> edits)
        {
            Actions.Add("write"); if (Fail) throw new IOException();
            foreach (var (key, v) in edits) if (v == null) Data.Remove(key); else Data[key] = v;
        }
        public void LaunchChrome() { Actions.Add("launch"); }
    }
}
