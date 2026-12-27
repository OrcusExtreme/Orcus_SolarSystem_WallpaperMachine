using System.Text.Json.Nodes;
using Json.Schema;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

public sealed class LinkTests
{
    private static readonly string Shipped = Repo.PathOf("catalog", "link_allowlist.json");
    private static readonly LinkAllowlist Links = LinkAllowlist.Load(Shipped);

    [Fact]
    public void The_shipped_list_matches_the_contract()
    {
        JsonSchema schema = JsonSchema.FromText(File.ReadAllText(Repo.PathOf("contracts", "link_allowlist.schema.json")));

        Assert.True(schema.Evaluate(JsonNode.Parse(File.ReadAllText(Shipped))).IsValid);
        Assert.Contains("source.horizons", Links.Links.Keys);
    }

    [Theory]
    [InlineData("https://science.nasa.gov/mission/voyager/", "https://science.nasa.gov/mission/voyager/")]
    [InlineData("http://ssd.jpl.nasa.gov/", "https://ssd.jpl.nasa.gov/")] // 암호화된 주소로 올린다
    [InlineData("https://nasa.gov", "https://nasa.gov/")]
    [InlineData("HTTPS://WWW.NASA.GOV/A?b=1#c", "https://www.nasa.gov/A?b=1#c")]
    [InlineData("https://en.wikipedia.org/wiki/90482_Orcus", "https://en.wikipedia.org/wiki/90482_Orcus")]
    public void Trusted_addresses_open_over_https(string url, string expected) => Assert.Equal(expected, Links.Check(url).Value.AbsoluteUri);

    [Theory]
    [InlineData(null, "link_length")]
    [InlineData("", "link_length")]
    [InlineData("file:///C:/Windows/System32/calc.exe", "link_scheme")]
    [InlineData("javascript:alert(1)", "link_scheme")]
    [InlineData("ms-settings:display", "link_scheme")]
    [InlineData("ftp://nasa.gov/", "link_scheme")]
    [InlineData("//nasa.gov/", "link_scheme")]
    [InlineData("C:/Windows/notepad.exe", "link_scheme")]
    [InlineData("https://nasa.gov.evil.example/", "link_host")]
    [InlineData("https://evilnasa.gov/", "link_host")]
    [InlineData("https://evil.example/?u=nasa.gov", "link_host")]
    [InlineData("https://127.0.0.1/", "link_host")]
    [InlineData("https://[::1]/", "link_host")]
    [InlineData("https://nаsa.gov/", "link_host")] // 키릴 문자 а
    [InlineData("https://nasa.gov@evil.example/", "link_userinfo")]
    [InlineData("https://user:pw@nasa.gov/", "link_userinfo")]
    [InlineData("https://@nasa.gov/", "link_userinfo")]
    [InlineData("https://nasa.gov:8443/", "link_port")]
    [InlineData("https://nasa.gov/a b", "link_characters")]
    [InlineData("https://nasa.gov/\"&calc", "link_characters")]
    [InlineData("https://evil.example\\@nasa.gov/", "link_characters")]
    [InlineData("https://nasa.gov/\n", "link_characters")]
    public void Anything_else_is_refused(string? url, string code) => Assert.Equal(code, Links.Check(url).Error?.Code);

    [Fact]
    public void Very_long_addresses_are_refused() =>
        Assert.Equal("link_length", Links.Check("https://nasa.gov/" + new string('a', LinkAllowlist.MaxLength)).Error?.Code);

    [Fact]
    public void A_listed_link_outside_the_hosts_is_a_packaging_error() =>
        Assert.Throws<InvalidDataException>(() => new LinkAllowlist(["nasa.gov"], new Dictionary<string, string> { ["x"] = "https://example.com/" }));

    [Fact]
    public void Every_mission_has_a_link_that_may_be_opened()
    {
        using var temp = new TempData();
        using SystemDatabase db = temp.Open();
        new CatalogImporter(db).Import(TempData.CoreCatalog);
        new MissionImporter(db).Import(Repo.PathOf("catalog", "missions.json"));
        var missions = new MissionRepository(db);

        MissionVisit voyager = missions.ForBody("jupiter")[0];
        Assert.Equal("mission.voyager_1", voyager.LinkId);
        Assert.Equal("https://science.nasa.gov/mission/voyager/voyager-1/", missions.LinkOf(voyager.LinkId!));
        Assert.Null(missions.LinkOf("mission.unknown"));
        foreach (string body in new[] { "mercury", "mars", "jupiter", "saturn", "uranus", "neptune", "ceres", "pluto" })
            Assert.All(missions.ForBody(body), v => Assert.True(Links.Check(missions.LinkOf(v.LinkId!)).IsOk));
    }
}
