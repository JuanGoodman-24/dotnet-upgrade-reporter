namespace DotnetUpgradeReporter;

public enum Severity { Info, Warning, Blocker }

/// <param name="Location">File, or file:line, relative to the scanned folder.</param>
public sealed record Finding(Severity Severity, string Title, string Advice, string Location);

public sealed record PackageRef(string Name, string? Version);

public sealed record ProjectReport(
    string Name,
    string Path,
    IReadOnlyList<string> Frameworks,
    IReadOnlyList<PackageRef> Packages,
    IReadOnlyList<Finding> Findings)
{
    public int Blockers => Findings.Count(f => f.Severity == Severity.Blocker);
    public int Warnings => Findings.Count(f => f.Severity == Severity.Warning);

    public string Status => Blockers > 0 ? "Blocked" : Warnings > 0 ? "Needs work" : "No known issues";
}

public sealed record ScanReport(string Name, DateOnly Date, IReadOnlyList<ProjectReport> Projects);
