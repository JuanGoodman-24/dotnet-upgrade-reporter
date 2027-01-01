using System.Text.RegularExpressions;

namespace DotnetUpgradeReporter;

/// <summary>Finds the project files in a folder or solution.</summary>
public static partial class ProjectFinder
{
    /// <param name="Root">Folder that reported paths are relative to.</param>
    /// <param name="Projects">Full paths of the project files.</param>
    public sealed record Result(string Name, string Root, IReadOnlyList<string> Projects);

    public static Result Find(string path)
    {
        path = Path.GetFullPath(path);
        string root;
        IEnumerable<string> projects;

        if (Directory.Exists(path))
        {
            root = Path.TrimEndingDirectorySeparator(path);
            projects = FileTools.FilesUnder(root, skipNestedProjects: false).Where(FileTools.IsProject);
        }
        else if (File.Exists(path))
        {
            FileTools.CheckSize(path);
            root = Path.GetDirectoryName(path)!;
            projects = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".sln" => SolutionProjects(root, SlnProject().Matches(File.ReadAllText(path)).Select(m => m.Groups[1].Value)),
                ".slnx" => SolutionProjects(root, FileTools.LoadXml(path).Descendants()
                    .Where(e => e.Name.LocalName == "Project").Select(e => (string?)e.Attribute("Path") ?? "")),
                _ when FileTools.IsProject(path) => [path],
                _ => throw new ArgumentException("Expected a folder, a .sln or .slnx file, or a C#, VB or F# project file."),
            };
        }
        else
        {
            throw new FileNotFoundException($"Path not found: {path}");
        }

        var found = projects.Order(StringComparer.OrdinalIgnoreCase).ToList();
        return found.Count > 0
            ? new(Path.GetFileName(path), root, found)
            : throw new ArgumentException("No C#, VB or F# projects were found.");
    }

    private static IEnumerable<string> SolutionProjects(string root, IEnumerable<string> paths) => paths
        .Where(FileTools.IsProject)
        .Select(p => Path.GetFullPath(Path.Combine(root, p.Replace('\\', Path.DirectorySeparatorChar))))
        .Distinct();

    [GeneratedRegex("""^Project\("[^"]*"\)\s*=\s*"[^"]*",\s*"([^"]+)"\s*,""", RegexOptions.Multiline)]
    private static partial Regex SlnProject();
}
