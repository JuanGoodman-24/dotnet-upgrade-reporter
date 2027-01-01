namespace DotnetUpgradeReporter;

public enum Effort { Unknown, Small, Medium, Large }

/// <param name="Stage">Projects in the same stage can be upgraded in parallel. Stages start at 1.</param>
/// <param name="WaitsFor">Names of projects to upgrade before this one.</param>
public sealed record PlanItem(
    ProjectReport Project,
    int Stage,
    Effort Effort,
    string Why,
    IReadOnlyList<string> WaitsFor,
    IReadOnlyList<string> Checklist);

/// <summary>Suggests an upgrade order, effort and checklist. Works on reports only and never touches files.</summary>
public static class UpgradePlanner
{
    private const int ManyPlaces = 10;
    private const int ManyWarnings = 4;
    private static readonly string[] TestPackages = ["Microsoft.NET.Test.Sdk", "xunit", "NUnit", "MSTest", "MSTest.TestFramework"];

    /// <returns>Projects that need an upgrade, ordered by stage and then name.</returns>
    public static IReadOnlyList<PlanItem> Plan(IReadOnlyList<ProjectReport> projects)
    {
        var byPath = new Dictionary<string, ProjectReport>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in projects) byPath.TryAdd(project.Path, project);

        var dependencies = byPath.Values.ToDictionary(p => p, p => p.DependsOn
            .Select(path => byPath.GetValueOrDefault(path)).OfType<ProjectReport>()
            .Where(d => d != p).Distinct().ToList());
        var dependents = byPath.Values.ToDictionary(p => p, _ => new List<ProjectReport>());
        foreach (var (project, needed) in dependencies)
        {
            foreach (var dependency in needed) dependents[dependency].Add(project);
        }

        // Visit each project after everything it depends on. What a project waits for passes through
        // dependencies that need no upgrade themselves.
        var stages = new Dictionary<ProjectReport, int>();
        var waits = new Dictionary<ProjectReport, HashSet<ProjectReport>>();
        var remaining = dependencies.ToDictionary(d => d.Key, d => d.Value.Count);
        var ready = new Queue<ProjectReport>(remaining.Where(r => r.Value == 0).Select(r => r.Key));
        while (ready.TryDequeue(out var project))
        {
            waits[project] = dependencies[project].SelectMany(d => NeedsUpgrade(d) ? [d] : waits[d]).ToHashSet();
            stages[project] = waits[project].Select(d => stages[d]).DefaultIfEmpty(0).Max() + 1;
            foreach (var dependent in dependents[project])
            {
                if (--remaining[dependent] == 0) ready.Enqueue(dependent);
            }
        }

        // Anything left is in, or behind, a circular reference, so it has no valid order of its own.
        var lastStage = stages.Where(s => NeedsUpgrade(s.Key)).Select(s => s.Value).DefaultIfEmpty(0).Max() + 1;

        return byPath.Values.Where(NeedsUpgrade).Select(project =>
        {
            var ordered = stages.TryGetValue(project, out var stage);
            var (effort, why) = Estimate(project);
            if (!ordered) why += "; held up by a circular project reference";
            IEnumerable<ProjectReport> waitsFor = ordered ? waits[project] : dependencies[project].Where(NeedsUpgrade);
            return new PlanItem(project, ordered ? stage : lastStage, effort, why,
                waitsFor.Select(d => d.Name).Order(StringComparer.OrdinalIgnoreCase).ToList(),
                Checklist(project, dependents[project], project.DependsOn.Where(d => !byPath.ContainsKey(d)).ToList()));
        }).OrderBy(i => i.Stage).ThenBy(i => i.Project.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool NeedsUpgrade(ProjectReport project) => project.Status != ProjectReport.NoKnownIssues;

    /// <summary>A rough size based on what the scan found, not a time estimate.</summary>
    private static (Effort, string) Estimate(ProjectReport project)
    {
        if (project.Frameworks.Count == 0) return (Effort.Unknown, "Needs a manual check");

        var places = project.Findings.Where(f => f.Severity == Severity.Blocker).Sum(f => f.Places);
        var why = project.Blockers > 0 ? $"{Count(project.Blockers, "type")} of blocker in {Count(places, "place")}"
            : project.Warnings > 0 ? Count(project.Warnings, "warning")
            : "Nothing found in the way";

        var effort = project.Blockers >= 3 || places > ManyPlaces ? Effort.Large
            : project.Blockers > 0 || project.Warnings >= ManyWarnings ? Effort.Medium
            : Effort.Small;
        return (effort, why);
    }

    private static List<string> Checklist(ProjectReport project, List<ProjectReport> dependents, List<string> notScanned)
    {
        if (project.Frameworks.Count == 0) return ["Check this project by hand, because the scan couldn't read its framework."];

        var steps = new List<string>();
        if (notScanned.Count > 0)
        {
            steps.Add($"Check projects this one uses that weren't in the scan: {string.Join(", ", notScanned.Select(Path.GetFileNameWithoutExtension))}.");
        }

        steps.AddRange(Titles(FindingKind.ProjectFormat).Select(t => $"Modernize the project file: {t}."));
        steps.AddRange(Titles(FindingKind.Package).Select(t => $"Update or replace packages: {t}."));
        steps.AddRange(Titles(FindingKind.Code).Select(t => $"Resolve in code: {t}."));

        var old = project.Frameworks.Where(f => SupportCatalog.IsNetFramework(f)).ToList();
        var stillNeededBy = dependents.Count(d => d.IsFrameworkOnly && !IsTest(d));
        if (project.IsFrameworkOnly && stillNeededBy > 0)
        {
            steps.Add($"Target both {string.Join(", ", old)} and {SupportCatalog.RecommendedTarget}, because {Count(stillNeededBy, "other project")} still on .NET Framework use this one. Drop the old target once they have moved.");
        }
        else if (project.IsFrameworkOnly || project.Findings.Any(f => f is { Kind: FindingKind.Framework, Severity: Severity.Warning }))
        {
            steps.Add($"Change the target framework to {SupportCatalog.RecommendedTarget}.");
        }

        steps.Add("Build, run the tests and compare behavior with the old version.");
        return steps;

        IEnumerable<string> Titles(FindingKind kind) => project.Findings
            .Where(f => f.Kind == kind && f.Severity > Severity.Info).Select(f => f.Title);
    }

    private static bool IsTest(ProjectReport project) =>
        project.Packages.Any(p => TestPackages.Contains(p.Name, StringComparer.OrdinalIgnoreCase));

    private static string Count(int number, string noun) => number == 1 ? $"1 {noun}" : $"{number} {noun}s";
}
