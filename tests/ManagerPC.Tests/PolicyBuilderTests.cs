using ManagerPC.Core;

namespace ManagerPC.Tests;

public class PolicyBuilderTests
{
    private static readonly SiteRule Fox = new("fox", "Fox", "https://fox.example/",
        true, false, ["https://fox.example/"], ["https://fox.example/"]);
    private static readonly SiteRule Canva = new("canva", "Canva", "https://canva.example/",
        true, true, ["https://canva.example/"], []);

    [Fact]
    public void JointApprovalWithExportPermitsDownloadsAndRetainsFoxMicrophone()
    {
        var policy = PolicyBuilder.BuildHomework([Fox, Canva], true);
        Assert.Equal(0, policy.DownloadRestrictions);
        Assert.Contains("https://fox.example/", policy.MicrophoneOrigins);
        Assert.Equal(2, policy.StartUrls.Count);
    }

    [Fact]
    public void ExportWithoutAnEligibleSiteFails()
    {
        Assert.Throws<ArgumentException>(() => PolicyBuilder.BuildHomework([Fox], true));
    }

    [Fact]
    public void DisabledAndEmptySitesFailClosed()
    {
        Assert.Throws<ArgumentException>(() => PolicyBuilder.BuildHomework([], false));
        Assert.Throws<ArgumentException>(() => PolicyBuilder.BuildHomework([Canva with { Enabled = false }], false));
    }

    [Fact]
    public void DownloadIsBlockedWithoutExportPermission()
    {
        Assert.Equal(3, PolicyBuilder.BuildHomework([Fox, Canva], false).DownloadRestrictions);
    }
}
