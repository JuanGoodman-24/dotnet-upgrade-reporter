namespace DotnetUpgradeReporter;

/// <summary>Runs a scan: finds the projects, reads each one, then analyzes it.</summary>
public sealed class ProjectScanner(UpgradeAnalyzer analyzer, DateOnly today, bool includeOutside = false)
{
    /// <param name="includeOutside">Also read projects that a solution lists outside its own folder.</param>
    public ProjectScanner(DateOnly today, bool includeOutside = false)
        : this(new UpgradeAnalyzer(Rules.Default, today), today, includeOutside) { }

    /// <param name="path">A folder, a .sln or .slnx solution, or a project file.</param>
    public ScanReport Scan(string path)
    {
        var (name, root, projects) = ProjectFinder.Find(path);
        var reports = projects.Select(p => analyzer.Analyze(Read(p, root))).ToList();
        return new(name, today, reports);
    }

    private ProjectData Read(string path, string root) => includeOutside || FileTools.IsInside(root, path)
        ? ProjectReader.Read(path, root)
        : new(Path.GetFileNameWithoutExtension(path), FileTools.Relative(root, path))
        {
            ReadError = "It's outside the scanned folder, so it was skipped. If you trust this code, scan again with --include-outside.",
        };
}
