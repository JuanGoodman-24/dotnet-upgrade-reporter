using System.Net;
using NuGet.Versioning;

namespace DotnetUpgradeReporter.Tests;

public class PackageCheckerTests
{
    private const string Index = "https://api.nuget.org/v3/vulnerabilities/index.json";
    private const string Packages = "https://api.nuget.org/v3/registration5-gz-semver2/";

    /// <summary>Stands in for nuget.org, so tests never go online.</summary>
    private sealed class FakeNuGet(Dictionary<string, string> pages) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request.RequestUri!.ToString());
            return Task.FromResult(pages.TryGetValue(request.RequestUri!.ToString(), out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static ScanReport Report(params PackageRef[] packages) =>
        new("App", new(2027, 1, 1), [new("App", "App.csproj", ["net10.0"], packages, [])]);

    private static Dictionary<string, List<Advisory>> Advisories(params (int Level, string Range)[] items) =>
        new(StringComparer.OrdinalIgnoreCase) { ["lib"] = items.Select(i => new Advisory("https://example.test/a", i.Level, VersionRange.Parse(i.Range))).ToList() };

    private static IReadOnlyList<Finding> Findings(ScanReport report) => Assert.Single(report.Projects).Findings;

    [Theory]
    [InlineData("1.0.0", "Upgrade to 2.0.0 or later.")]
    [InlineData("[1.0.0]", "Upgrade to 2.0.0 or later.")]
    public void Flags_affected_versions(string version, string fix)
    {
        var report = PackageChecker.AddVulnerabilities(Report(new PackageRef("Lib", version)), Advisories((1, "(, 1.5.0)"), (3, "(, 2.0.0)")));
        var finding = Assert.Single(Findings(report));
        Assert.Equal("Lib has a known vulnerability", finding.Title);
        Assert.Contains("critical", finding.Advice);
        Assert.Contains(fix, finding.Advice);
        Assert.Equal("Needs work", report.Projects[0].Status);
    }

    [Fact]
    public void Suggested_fix_is_not_itself_vulnerable() => Assert.Contains("Upgrade to 3.2.0 or later.",
        Findings(PackageChecker.AddVulnerabilities(Report(new PackageRef("Lib", "1.0.0")), Advisories((2, "(, 2.0.0)"), (2, "[2.0.0, 3.2.0)"))))[0].Advice);

    [Theory]
    [InlineData("(, 1.5.0]", "newer than 1.5.0")]
    [InlineData("[1.0.0, )", "No fixed version")]
    public void Explains_open_ended_advisories(string range, string expected) => Assert.Contains(expected,
        Findings(PackageChecker.AddVulnerabilities(Report(new PackageRef("Lib", "1.0.0")), Advisories((2, range))))[0].Advice);

    [Fact]
    public void Says_what_it_could_not_check()
    {
        var report = PackageChecker.AddVulnerabilities(
            Report(new("Lib", "2.0.0"), new("Lib", "1.*"), new("Other", null), new("Set", "$(Version)")), Advisories((2, "(, 2.0.0)")));
        Assert.Empty(Findings(report));
        Assert.Equal("Checked 1 of 4 direct package versions for known vulnerabilities, using NuGet's public list. Not checked: Lib 1.*, Other, Set $(Version).",
            Assert.Single(report.Notes));
        Assert.Contains("Checked 1 of 4", HtmlReport.Render(report));
    }

    [Fact]
    public void Replaces_the_built_in_finding_for_the_same_problem()
    {
        var report = Report(new PackageRef("lib", "1.0.0"));
        report = report with { Projects = [report.Projects[0] with { Findings = [new(Severity.Warning, "Lib has a known vulnerability", "old", "")] }] };
        Assert.NotEqual("old", Assert.Single(Findings(PackageChecker.AddVulnerabilities(report, Advisories((2, "(, 2.0.0)"))))).Advice);
    }

    [Fact]
    public async Task Vulnerability_check_sends_no_package_names()
    {
        const string page = "https://api.nuget.org/v3-vulnerabilities/base.json";
        var fake = new FakeNuGet(new()
        {
            [Index] = $$"""[{"@id":"{{page}}"}]""",
            [page] = """{"lib":[{"url":"https://example.test/a","severity":2,"versions":"(, 2.0.0)"}]}""",
        });
        using var client = new NuGetClient(fake);

        Assert.Equal(2, Assert.Single((await client.GetAdvisoriesAsync())["Lib"]).Level);
        Assert.Equal([Index, page], fake.Requests);
    }

    [Theory]
    [InlineData("""[{"@id":"https://evil.test/x.json"}]""")]
    [InlineData("""[{"@id":"http://api.nuget.org/x.json"}]""")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""[{"id":1}]""")]
    [InlineData("""[{"@id":null}]""")]
    public async Task Rejects_bad_answers_instead_of_reporting_all_clear(string index)
    {
        using var client = new NuGetClient(new FakeNuGet(new() { [Index] = index }));
        await Assert.ThrowsAsync<HttpRequestException>(client.GetAdvisoriesAsync);
    }

    [Fact]
    public async Task Finds_deprecated_versions()
    {
        const string page = Packages + "big/page/1.json";
        const string entries = """
            "items":[{"catalogEntry":{"version":"1.0.0","deprecation":{"reasons":["Legacy"],"alternatePackage":{"id":"Better"}}}},{"catalogEntry":{"version":"2.0.0"}}]
            """;
        var fake = new FakeNuGet(new()
        {
            [Packages + "lib/index.json"] = $$"""{"items":[{"lower":"1.0.0","upper":"2.0.0",{{entries}}}]}""",
            [Packages + "big/index.json"] = $$"""{"items":[{"@id":"{{page}}","lower":"1.0.0","upper":"2.0.0"}]}""",
            [page] = $$"""{ {{entries}} }""",
        });
        var report = Report(new("Lib", "1.0.0"), new("Lib", "2.0.0"), new("Big", "1.0.0"), new("Private.One", "1.0.0"), new("../../x", "1.0.0"));
        using var client = new NuGetClient(fake);

        report = PackageChecker.AddDeprecations(report, await client.GetDeprecationsAsync(PackageChecker.Packages(report)));

        Assert.Equal(["Big is deprecated", "Lib is deprecated"], Findings(report).Select(f => f.Title));
        Assert.Contains("Better", Findings(report)[0].Advice);
        Assert.Contains("Checked 3 of 5", Assert.Single(report.Notes));
        Assert.Contains("Private.One 1.0.0", report.Notes[0]);
        Assert.DoesNotContain(fake.Requests, r => r.Contains("/x/"));
    }
}
