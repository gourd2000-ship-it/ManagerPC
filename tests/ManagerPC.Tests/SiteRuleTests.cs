using ManagerPC.Core;

namespace ManagerPC.Tests;

public class SiteRuleTests
{
    private static SiteRule Valid(string id) =>
        new(id, "학습", "https://learn.example.com/start", true, false,
            ["https://learn.example.com"], []);

    [Fact]
    public void ValidHttpsSitesAreAccepted()
    {
        Assert.Empty(SiteRules.Validate([Valid("one"), Valid("two")]));
    }

    [Fact]
    public void DuplicateIdsAndInsecureStartUrlsAreRejected()
    {
        var invalid = Valid("one") with { StartUrl = "http://learn.example.com/" };
        Assert.NotEmpty(SiteRules.Validate([Valid("one"), invalid]));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("https://*.example.com")]
    [InlineData("https://www.youtube.com")]
    [InlineData("https://youtube.com.evil.com@evil.com")]
    public void DangerousRulesAreRejected(string rule)
    {
        Assert.NotEmpty(SiteRules.Validate([Valid("one") with { AllowedUrls = [rule] }]));
    }

    [Fact]
    public void StartMustBeCoveredByAllowedOrigin()
    {
        Assert.NotEmpty(SiteRules.Validate([Valid("one") with { AllowedUrls = ["https://other.example.com"] }]));
    }
}
