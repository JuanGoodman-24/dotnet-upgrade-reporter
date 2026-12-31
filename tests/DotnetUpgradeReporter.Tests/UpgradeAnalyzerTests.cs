using System.Text.RegularExpressions;

namespace DotnetUpgradeReporter.Tests;

public class UpgradeAnalyzerTests
{
    private static readonly DateOnly Today = new(2026, 12, 31);

    private static ProjectData Project(string framework) => new("App", "App.csproj") { Frameworks = [framework] };

    private static IReadOnlyList<Finding> Analyze(ProjectData project, RuleSet? rules = null) =>
        new UpgradeAnalyzer(rules ?? Rules.Default, Today).Analyze(project).Findings;

    [Fact]
    public void Uses_the_rules_it_is_given()
    {
        var rules = new RuleSet
        {
            Source = [new(new Regex("OldThing"), Severity.Blocker, "Uses OldThing", "Replace it.", FrameworkOnly: false)],
        };
        var project = Project("net10.0") with { Files = [new("A.cs", ["// OldThing", "OldThing();", "BinaryFormatter f;"])] };

        var finding = Assert.Single(Analyze(project, rules));

        Assert.Equal(("Uses OldThing", "A.cs:2"), (finding.Title, finding.Location));
    }

    [Theory]
    [InlineData("net48", true)]
    [InlineData("net10.0", false)]
    public void Framework_only_rules_need_a_framework_target(string framework, bool expected)
    {
        var project = Project(framework) with
        {
            Packages = [new("Microsoft.AspNet.Mvc", "5.2.7")],
            References = ["System.Web"],
            Files = [new("Page.aspx", []), new("A.cs", ["AppDomain.CreateDomain(x);"])],
        };

        Assert.Equal(expected ? 4 : 0, Analyze(project).Count(f => f.Severity == Severity.Blocker));
    }

    [Fact]
    public void Lists_blockers_first()
    {
        var project = Project("net8.0") with { Files = [new("A.cs", ["BinaryFormatter f;"])] };
        Assert.Equal([Severity.Blocker, Severity.Warning], Analyze(project).Select(f => f.Severity));
    }

    [Fact]
    public void Reports_unreadable_source_files()
    {
        var project = Project("net10.0") with { Files = [new("A.cs", [], "Access denied")] };
        Assert.Equal("Access denied", Assert.Single(Analyze(project)).Advice);
    }

    [Fact]
    public void Summary_counts_each_project_once()
    {
        static ProjectReport Report(params Severity[] severities) =>
            new("p", "p", [], [], severities.Select(s => new Finding(s, "t", "a", "l")).ToList());

        var report = new ScanReport("n", Today, [Report(Severity.Blocker, Severity.Warning), Report(Severity.Warning), Report(Severity.Info)]);

        Assert.Equal("3 project(s) scanned: 1 blocked, 1 needing work, 1 with no known issues.", report.Summary);
    }
}
