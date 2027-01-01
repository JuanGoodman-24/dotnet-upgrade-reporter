namespace DotnetUpgradeReporter;

/// <summary>Decides what counts as an upgrade problem. Works on data only and never touches files.</summary>
public sealed class UpgradeAnalyzer(RuleSet rules, DateOnly today)
{
    public ProjectReport Analyze(ProjectData project)
    {
        List<Finding> findings = project.ReadError is { } error
            ? [new(Severity.Warning, "Project could not be read", error, project.Path)]
            : [
                .. CheckProject(project),
                .. Group(CheckPackages(project), "package", FindingKind.Package),
                .. Group(CheckReferences(project), "reference", FindingKind.Code),
                .. Group(CheckFiles(project), "file", FindingKind.Code),
            ];

        return new(project.Name, project.Path, project.Frameworks, project.Packages,
            Sort(findings))
        {
            DependsOn = project.DependsOn,
        };
    }

    /// <summary>Most severe first, then by title.</summary>
    public static IReadOnlyList<Finding> Sort(IEnumerable<Finding> findings) =>
        findings.OrderByDescending(f => f.Severity).ThenBy(f => f.Title, StringComparer.Ordinal).ToList();

    private IEnumerable<Finding> CheckProject(ProjectData project)
    {
        foreach (var framework in project.Frameworks)
        {
            if (SupportCatalog.Check(framework, today, project.Path) is { } finding) yield return finding;
        }

        if (project.Frameworks.Count == 0)
        {
            yield return new(Severity.Warning, "Target framework could not be determined",
                "It may be set in an imported file. Check this project manually.", project.Path);
        }

        if (!project.IsSdkStyle)
        {
            yield return new(Severity.Warning, "Old project file format",
                "Convert it to the SDK-style format first. This can be done while still on .NET Framework.", project.Path)
            { Kind = FindingKind.ProjectFormat };
        }

        if (project.PackagesConfigPath is { } packagesConfig)
        {
            yield return new(Severity.Warning, "Uses packages.config",
                "Move to PackageReference when converting the project file.", packagesConfig)
            { Kind = FindingKind.ProjectFormat };
        }
    }

    private IEnumerable<Finding> CheckPackages(ProjectData project)
    {
        var usesFramework = UsesNetFramework(project);
        foreach (var package in project.Packages)
        {
            var rule = rules.Packages.FirstOrDefault(r => (usesFramework || !r.FrameworkOnly) && r.Matches(package));
            if (rule is not null) yield return new(rule.Severity, rule.Title, rule.Advice, $"{package.Name} {package.Version}".Trim());
        }
    }

    private IEnumerable<Finding> CheckReferences(ProjectData project)
    {
        if (!UsesNetFramework(project)) yield break;

        foreach (var rule in rules.References)
        {
            var match = project.References.FirstOrDefault(r =>
                r.Equals(rule.Prefix, StringComparison.OrdinalIgnoreCase) ||
                r.StartsWith(rule.Prefix + ".", StringComparison.OrdinalIgnoreCase));
            if (match is not null) yield return new(rule.Severity, rule.Title, rule.Advice, $"{project.Path} ({match})");
        }
    }

    private IEnumerable<Finding> CheckFiles(ProjectData project)
    {
        var usesFramework = UsesNetFramework(project);
        return project.Files.SelectMany(file => CheckFile(file, usesFramework));
    }

    /// <summary>Reports each problem once per project: where it first appears, and how many more places have it.</summary>
    private static IEnumerable<Finding> Group(IEnumerable<Finding> findings, string unit, FindingKind kind) => findings
        .GroupBy(f => f.Title)
        .Select(g => g.First() with
        {
            Kind = kind,
            Places = g.Count(),
            Location = g.Count() == 1 ? g.First().Location : $"{g.First().Location} and {g.Count() - 1} more {unit}(s)",
        });

    private IEnumerable<Finding> CheckFile(ProjectFile file, bool usesFramework)
    {
        if (file.ReadError is { } error)
        {
            yield return new(Severity.Warning, "Some source files could not be read", error, file.Path);
        }

        if (usesFramework)
        {
            var extension = Path.GetExtension(file.Path);
            var type = rules.Files.FirstOrDefault(r => r.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
            if (type is not null) yield return new(type.Severity, type.Title, type.Advice, file.Path);
        }

        foreach (var rule in rules.Source.Where(r => usesFramework || !r.FrameworkOnly))
        {
            for (var i = 0; i < file.Lines.Count; i++)
            {
                if (!rule.Pattern.IsMatch(file.Lines[i])) continue;
                yield return new(rule.Severity, rule.Title, rule.Advice, $"{file.Path}:{i + 1}");
                break;
            }
        }
    }

    private static bool UsesNetFramework(ProjectData project) => project.Frameworks.Any(SupportCatalog.IsNetFramework);
}
