using System.Net;

namespace DotnetUpgradeReporter.Tests;

public class NuGetClientTests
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

    private static IReadOnlyList<Finding> Findings(ScanReport report) => Assert.Single(report.Projects).Findings;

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
