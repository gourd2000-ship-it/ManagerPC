using ManagerPC.Service.Sites;

namespace ManagerPC.Tests;

public sealed class SiteStoreTests
{
    private const string Valid = """
        {"schemaVersion":1,"sites":[{"id":"fox","name":"Fox","startUrl":"https://fox.example/",
        "enabled":true,"allowExport":false,"allowedUrls":["https://fox.example/"],"microphoneOrigins":[]}]}
        """;

    [Fact]
    public void InvalidReloadDoesNotReplaceLastGoodConfiguration()
    {
        string directory = Path.Combine(Path.GetTempPath(), "managerpc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new SiteStore(Path.Combine(directory, "sites.json"));
            store.Replace(Valid);
            Assert.Throws<InvalidDataException>(() => store.Replace("{broken"));
            Assert.Equal("fox", Assert.Single(store.Read().Sites).Id);
            Assert.Throws<InvalidDataException>(() => store.Replace("""{"schemaVersion":1,"sites":[null]}"""));
            Assert.Equal("fox", Assert.Single(store.Read().Sites).Id);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void RejectsUnknownSchemaAndDuplicateSites()
    {
        Assert.Throws<InvalidDataException>(() => SiteStore.Parse("""{"schemaVersion":2,"sites":[]}"""));
        Assert.Throws<InvalidDataException>(() => SiteStore.Parse("""
            {"schemaVersion":1,"sites":[
              {"id":"x","name":"x","startUrl":"https://x.example/","enabled":true,"allowExport":false,"allowedUrls":["https://x.example/"],"microphoneOrigins":[]},
              {"id":"x","name":"y","startUrl":"https://y.example/","enabled":true,"allowExport":false,"allowedUrls":["https://y.example/"],"microphoneOrigins":[]}]}
            """));
    }

    [Fact]
    public void RejectsDuplicateJsonProperties()
    {
        Assert.Throws<InvalidDataException>(() => SiteStore.Parse(
            """{"schemaVersion":1,"schemaVersion":1,"sites":[]}"""));
    }
}
