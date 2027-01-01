namespace DotnetUpgradeReporter;

public enum Severity { Info, Warning, Blocker }

public sealed record PackageRef(string Name, string? Version);

/// <summary>A file that belongs to a project. Lines are loaded for code files only, without comments or string contents.</summary>
/// <param name="Path">Path relative to the scanned folder.</param>
public sealed record ProjectFile(string Path, IReadOnlyList<string> Lines, string? ReadError = null);

/// <summary>What a project contains, before any judgment about it.</summary>
public sealed record ProjectData(string Name, string Path)
{
    public IReadOnlyList<string> Frameworks { get; init; } = [];
    public IReadOnlyList<PackageRef> Packages { get; init; } = [];
    public IReadOnlyList<string> References { get; init; } = [];
    /// <summary>Paths of referenced projects, relative to the scanned folder.</summary>
    public IReadOnlyList<string> DependsOn { get; init; } = [];
    public IReadOnlyList<ProjectFile> Files { get; init; } = [];
    public bool IsSdkStyle { get; init; } = true;
    public string? PackagesConfigPath { get; init; }

    /// <summary>Set when the project could not be read, in which case the rest is empty.</summary>
    public string? ReadError { get; init; }
}

/// <summary>The part of a project a finding is about, used to order the upgrade steps.</summary>
public enum FindingKind { Framework, ProjectFormat, Package, Code }

/// <param name="Location">File, or file:line, relative to the scanned folder.</param>
public sealed record Finding(Severity Severity, string Title, string Advice, string Location)
{
    public FindingKind Kind { get; init; }

    /// <summary>How many files or packages have this problem.</summary>
    public int Places { get; init; } = 1;
}

public sealed record ProjectReport(
    string Name,
    string Path,
    IReadOnlyList<string> Frameworks,
    IReadOnlyList<PackageRef> Packages,
    IReadOnlyList<Finding> Findings)
{
    public const string NoKnownIssues = "No known issues";

    /// <summary>Paths of referenced projects, relative to the scanned folder.</summary>
    public IReadOnlyList<string> DependsOn { get; init; } = [];

    public int Blockers => Findings.Count(f => f.Severity == Severity.Blocker);
    public int Warnings => Findings.Count(f => f.Severity == Severity.Warning);

    /// <summary>True when the project has no modern .NET or .NET Standard target yet.</summary>
    public bool IsFrameworkOnly => Frameworks.Count > 0 && Frameworks.All(SupportCatalog.IsNetFramework);

    public string Status =>
        Blockers > 0 ? "Blocked" :
        Warnings > 0 ? "Needs work" :
        IsFrameworkOnly ? "Ready to upgrade" : NoKnownIssues;
}

public sealed record ScanReport(string Name, DateOnly Date, IReadOnlyList<ProjectReport> Projects)
{
    /// <summary>What the optional online checks covered, and what they couldn't.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public int Blocked => Count("Blocked");

    public string Summary =>
        $"{Projects.Count} project(s) scanned: {Blocked} blocked, {Count("Needs work")} needing work, " +
        $"{Count("Ready to upgrade")} ready to upgrade, {Count(ProjectReport.NoKnownIssues)} with no known issues.";

    private int Count(string status) => Projects.Count(p => p.Status == status);
}
