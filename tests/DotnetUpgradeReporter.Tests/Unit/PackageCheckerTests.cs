using NuGet.Versioning;

namespace DotnetUpgradeReporter.Tests;

public class PackageCheckerTests
{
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
}
