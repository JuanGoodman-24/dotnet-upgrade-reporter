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
        var project = Project("net10.0") with { Files = [new("A.cs", ["Other();", "OldThing();", "BinaryFormatter f;"])] };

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
            Files = [new("Page.aspx", []), new("A.cs", ["HttpContext.Current.Session.Clear();"])],
        };

        Assert.Equal(expected ? 3 : 0, Analyze(project).Count(f => f.Severity == Severity.Blocker));
    }

    [Fact]
    public void Unused_template_references_are_not_blockers()
    {
        var project = Project("net48") with
        {
            References = ["System.EnterpriseServices", "System.ServiceModel", "System.Windows.Forms", "System.Web.DynamicData"],
        };
        Assert.Equal("References System.Web", Assert.Single(Analyze(project), f => f.Severity > Severity.Info).Title);
    }

    [Theory]
    [InlineData("using System.EnterpriseServices;", "Uses COM+ (Enterprise Services)")]
    [InlineData("using System.Runtime.Remoting;", "Uses .NET Remoting")]
    [InlineData("using System.Runtime.Remoting.Messaging;", "Uses the Remoting.Messaging namespace")]
    [InlineData("menu = new System.Windows.Forms.MainMenu();", "Uses removed Windows Forms controls")]
    [InlineData("provider.CompileAssemblyFromSource(p, s);", "Compiles code at run time")]
    [InlineData("using System.ServiceModel;", "Uses WCF")]
    [InlineData("using System.Windows.Forms;", "Uses Windows Forms")]
    [InlineData("void Init(HttpContextBase context)", "Code uses System.Web")]
    public void Finds_framework_technologies_in_code(string line, string title) =>
        Assert.Contains(Analyze(Project("net48") with { Files = [new("A.cs", [line])] }), f => f.Title == title);

    [Fact]
    public void Finds_code_that_compiles_on_net_standard_but_fails_on_modern_net()
    {
        var project = Project("netstandard2.0") with { Files = [new("A.cs", ["AppDomain.CreateDomain(name);"])] };
        Assert.Equal("Creates application domains", Assert.Single(Analyze(project)).Title);
    }

    [Fact]
    public void Rss_feeds_are_not_wcf() =>
        Assert.DoesNotContain(Analyze(Project("net48") with { Files = [new("A.cs", ["using System.ServiceModel.Syndication;"])] }),
            f => f.Title == "Uses WCF");

    [Fact]
    public void Groups_packages_that_share_a_problem()
    {
        var project = Project("net48") with { Packages = [new("Microsoft.Owin", "4.2.2"), new("Microsoft.Owin.Security", "4.2.2")] };
        var finding = Assert.Single(Analyze(project), f => f.Severity == Severity.Blocker);
        Assert.Equal("Microsoft.Owin 4.2.2 and 1 more package(s)", finding.Location);
    }

    [Fact]
    public void Web_api_client_package_is_not_a_blocker()
    {
        var project = Project("net48") with { Packages = [new("Microsoft.AspNet.WebApi.Client", "5.2.9")] };
        Assert.DoesNotContain(Analyze(project), f => f.Severity == Severity.Blocker);
    }

    [Theory]
    [InlineData("Ready to upgrade", "net48")]
    [InlineData("No known issues", "net48", "netstandard2.0")]
    [InlineData("No known issues", "net10.0")]
    public void Status_shows_projects_still_on_net_framework(string status, params string[] frameworks) =>
        Assert.Equal(status, new UpgradeAnalyzer(Rules.Default, Today)
            .Analyze(new("App", "App.csproj") { Frameworks = frameworks }).Status);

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

        var report = new ScanReport("n", Today,
            [Report(Severity.Blocker, Severity.Warning), Report(Severity.Warning), Report(Severity.Info),
             Report(Severity.Info) with { Frameworks = ["net48"] }]);

        Assert.Equal("4 project(s) scanned: 1 blocked, 1 needing work, 1 ready to upgrade, 1 with no known issues.", report.Summary);
    }
}
