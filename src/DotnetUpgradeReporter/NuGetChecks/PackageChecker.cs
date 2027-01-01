using NuGet.Versioning;

namespace DotnetUpgradeReporter;

/// <summary>Adds what NuGet knows about packages to a finished report. Works on data only and never goes online itself.</summary>
public static class PackageChecker
{
    private static readonly string[] Levels = ["low", "moderate", "high", "critical"];

    public static ScanReport AddVulnerabilities(ScanReport report, IReadOnlyDictionary<string, List<Advisory>> advisories) =>
        Add(report, "known vulnerabilities, using NuGet's public list", (package, version) =>
        {
            if (version is null) return (false, null);
            var all = advisories.GetValueOrDefault(package.Name) ?? [];
            var hits = all.Where(a => a.Affected.Satisfies(version)).OrderByDescending(a => a.Level).ToList();
            if (hits.Count == 0) return (true, null);

            var level = Levels[Math.Clamp(hits[0].Level, 0, Levels.Length - 1)];
            return (true, new(Severity.Warning, $"{package.Name} has a known vulnerability",
                $"Highest severity: {level}. {Fix(version, all)} Details: {string.Join(", ", hits.Take(3).Select(a => a.Url))}",
                $"{package.Name} {package.Version}"));
        });

    public static ScanReport AddDeprecations(
        ScanReport report, IReadOnlyDictionary<(string Id, NuGetVersion Version), Deprecation?> deprecations) =>
        Add(report, "deprecation on nuget.org", (package, version) =>
        {
            if (version is null || !deprecations.TryGetValue((package.Name, version), out var deprecation)) return (false, null);
            return (true, deprecation is null ? null : new(Severity.Warning, $"{package.Name} is deprecated",
                deprecation.Replacement is { } other
                    ? $"Its owner no longer recommends it. Suggested replacement: {other}."
                    : "Its owner no longer recommends it. Check its NuGet page for alternatives.",
                $"{package.Name} {package.Version}"));
        });

    /// <summary>Package versions in the report that can be looked up.</summary>
    public static IEnumerable<(string Id, NuGetVersion Version)> Packages(ScanReport report) => report.Projects
        .SelectMany(p => p.Packages)
        .Select(p => (p.Name, Version: ParseVersion(p.Version)))
        .Where(p => p.Version is not null)
        .Select(p => (p.Name, p.Version!)).Distinct();

    /// <summary>The version a project asks for. Null if it's missing, a wildcard or an unresolved setting.</summary>
    public static NuGetVersion? ParseVersion(string? text)
    {
        if (NuGetVersion.TryParse(text, out var version)) return version;
        return text is not null && VersionRange.TryParse(text, out var range) && range is { IsFloating: false, IsMinInclusive: true }
            ? range.MinVersion
            : null;
    }

    private static ScanReport Add(
        ScanReport report, string what, Func<PackageRef, NuGetVersion?, (bool Checked, Finding?)> check)
    {
        var missed = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = report.Projects.SelectMany(p => p.Packages).Distinct().Count();

        var projects = report.Projects.Select(project =>
        {
            var findings = project.Findings.ToList();
            foreach (var package in project.Packages)
            {
                var (wasChecked, finding) = check(package, ParseVersion(package.Version));
                if (!wasChecked) missed.Add($"{package.Name} {package.Version}".Trim());
                if (finding is null) continue;
                // NuGet's answer is more exact than a built-in rule for the same problem.
                findings.RemoveAll(f => f.Title.Equals(finding.Title, StringComparison.OrdinalIgnoreCase));
                findings.Add(finding with { Kind = FindingKind.Package });
            }
            return project with { Findings = UpgradeAnalyzer.Sort(findings) };
        }).ToList();

        var note = $"Checked {total - missed.Count} of {total} direct package versions for {what}.";
        if (missed.Count > 0)
        {
            note += $" Not checked: {string.Join(", ", missed.Take(10))}{(missed.Count > 10 ? $" and {missed.Count - 10} more" : "")}.";
        }
        return report with { Projects = projects, Notes = [.. report.Notes, note] };
    }

    /// <summary>Finds the first version that no advisory covers, moving up until nothing matches.</summary>
    private static string Fix(NuGetVersion version, List<Advisory> advisories)
    {
        var inclusive = false;
        while (advisories.FirstOrDefault(a => a.Affected.Satisfies(version) && !(inclusive && a.Affected.MaxVersion == version)) is { } hit)
        {
            if (hit.Affected.MaxVersion is not { } max) return "No fixed version is listed, so look for a replacement.";
            (version, inclusive) = (max, hit.Affected.IsMaxInclusive);
        }
        return inclusive ? $"Upgrade to a version newer than {version}." : $"Upgrade to {version} or later.";
    }
}
