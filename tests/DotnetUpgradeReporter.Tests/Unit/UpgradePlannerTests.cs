namespace DotnetUpgradeReporter.Tests;

public class UpgradePlannerTests
{
    private static ProjectReport Project(string name, string framework, params string[] dependsOn) =>
        new(name, name, [framework], [], []) { DependsOn = dependsOn };

    private static ProjectReport With(ProjectReport project, Severity severity, int kinds, int places = 1) => project with
    {
        Findings = Enumerable.Range(0, kinds)
            .Select(i => new Finding(severity, $"Problem {i}", "", "") { Kind = FindingKind.Code, Places = places }).ToList(),
    };

    private static PlanItem Item(IReadOnlyList<PlanItem> plan, string name) => Assert.Single(plan, i => i.Project.Name == name);

    [Fact]
    public void Puts_dependencies_in_earlier_stages()
    {
        var plan = UpgradePlanner.Plan([
            Project("Web", "net48", "Services", "Core"), Project("Services", "net48", "Core"),
            Project("Core", "net48"), Project("Tools", "net48")]);

        Assert.Equal(["Core:1", "Tools:1", "Services:2", "Web:3"], plan.Select(i => $"{i.Project.Name}:{i.Stage}"));
        Assert.Equal(["Core", "Services"], Item(plan, "Web").WaitsFor);
    }

    [Fact]
    public void Looks_through_projects_that_need_no_upgrade()
    {
        var plan = UpgradePlanner.Plan([
            Project("Web", "net48", "Shared"), Project("Shared", "netstandard2.0", "Core"), Project("Core", "net48")]);

        Assert.Equal(2, plan.Count);
        Assert.Equal((2, "Core"), (Item(plan, "Web").Stage, Assert.Single(Item(plan, "Web").WaitsFor)));
    }

    [Fact]
    public void Circular_references_are_flagged_and_placed_last()
    {
        var plan = UpgradePlanner.Plan([Project("A", "net48", "B"), Project("B", "net48", "A"), Project("C", "net48")]);

        Assert.Equal(["C:1", "A:2", "B:2"], plan.Select(i => $"{i.Project.Name}:{i.Stage}"));
        Assert.Contains("circular", Item(plan, "A").Why);
    }

    [Theory]
    [InlineData(Severity.Info, 1, 1, Effort.Small)]
    [InlineData(Severity.Warning, 3, 1, Effort.Small)]
    [InlineData(Severity.Warning, 4, 1, Effort.Medium)]
    [InlineData(Severity.Blocker, 1, 10, Effort.Medium)]
    [InlineData(Severity.Blocker, 1, 11, Effort.Large)]
    [InlineData(Severity.Blocker, 3, 1, Effort.Large)]
    public void Estimates_effort(Severity severity, int kinds, int places, Effort expected) =>
        Assert.Equal(expected, Assert.Single(UpgradePlanner.Plan([With(Project("A", "net48"), severity, kinds, places)])).Effort);

    [Fact]
    public void Shared_library_keeps_its_old_target_while_others_need_it()
    {
        var tests = Project("Tests", "net48", "Web") with { Packages = [new("xunit", "2.9.3")] };
        var plan = UpgradePlanner.Plan([Project("Web", "net48", "Core"), Project("Core", "net48"), tests]);

        Assert.Contains(Item(plan, "Core").Checklist, s => s.StartsWith("Target both net48 and net10.0"));
        Assert.Contains("Change the target framework to net10.0.", Item(plan, "Web").Checklist);
    }

    [Fact]
    public void Unreadable_project_needs_a_manual_check()
    {
        var unreadable = new ProjectReport("A", "A", [], [], [new(Severity.Warning, "Project could not be read", "", "")]);
        var item = Assert.Single(UpgradePlanner.Plan([unreadable]));
        Assert.Equal(Effort.Unknown, item.Effort);
        Assert.Contains("by hand", Assert.Single(item.Checklist));
    }

    [Fact]
    public void Mentions_projects_missing_from_the_scan() =>
        Assert.Contains("Missing", Assert.Single(UpgradePlanner.Plan([Project("A", "net48", "../Missing.csproj")])).Checklist[0]);

    [Fact]
    public void Nothing_to_plan_when_everything_is_current() =>
        Assert.Empty(UpgradePlanner.Plan([Project("A", "net10.0")]));
}
