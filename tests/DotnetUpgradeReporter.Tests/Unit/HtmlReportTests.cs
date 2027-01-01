namespace DotnetUpgradeReporter.Tests;

public class HtmlReportTests
{
    private static readonly DateOnly Today = new(2026, 12, 31);

    [Fact]
    public void Html_shows_the_plan_and_checklist()
    {
        var core = new ProjectReport("Core", "Core", ["net48"], [], []);
        var web = new ProjectReport("Web", "Web", ["net48"], [], [new(Severity.Blocker, "Problem", "", "")]) { DependsOn = ["Core"] };
        var html = HtmlReport.Render(new("n", Today, [web, core]));

        Assert.Contains("""<h3>Stage 1</h3>""", html);
        Assert.Contains("""<tr><td><a href="#p1">Core</a></td><td>Small</td>""", html);
        Assert.Contains("""<tr><td><a href="#p0">Web</a></td><td>Medium</td><td>1 type of blocker in 1 place</td><td>Core</td></tr>""", html);
        Assert.Contains("<h3>Checklist</h3><ol><li>", html);
    }

    [Fact]
    public void Html_escapes_scanned_text()
    {
        var project = new ProjectReport("<script>alert(1)</script>", "a", ["net10.0"], [],
            [new(Severity.Info, "<b>t</b>", "a & b", "\"x\"")]);
        var html = HtmlReport.Render(new("n", Today, [project]));
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<b>", html);
        Assert.Contains("a &amp; b", html);
    }
}
