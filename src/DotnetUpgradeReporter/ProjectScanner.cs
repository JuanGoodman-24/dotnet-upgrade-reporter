namespace DotnetUpgradeReporter;

/// <summary>Runs a scan: finds the projects, reads each one, then analyzes it.</summary>
public sealed class ProjectScanner(UpgradeAnalyzer analyzer, DateOnly today)
{
    public ProjectScanner(DateOnly today) : this(new UpgradeAnalyzer(Rules.Default, today), today) { }

    /// <param name="path">A folder, a .sln or .slnx solution, or a project file.</param>
    public ScanReport Scan(string path)
    {
        var (name, root, projects) = ProjectFinder.Find(path);
        var reports = projects.Select(p => analyzer.Analyze(ProjectReader.Read(p, root))).ToList();
        return new(name, today, reports);
    }
}
