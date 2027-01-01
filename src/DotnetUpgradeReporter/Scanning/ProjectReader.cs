using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DotnetUpgradeReporter;

/// <summary>
/// Turns a project and its files into plain data. Everything is read as text or XML:
/// the scanned code is never built, restored or run.
/// </summary>
public static partial class ProjectReader
{
    private const long MaxProjectBytes = 200 * 1024 * 1024;
    private const int MaxImports = 50;
    private static readonly string[] CodeExtensions = [".cs", ".vb", ".fs"];

    /// <param name="path">Full path of the project file.</param>
    /// <param name="root">Folder that reported paths are relative to.</param>
    public static ProjectData Read(string path, string root)
    {
        var project = new ProjectData(Path.GetFileNameWithoutExtension(path), FileTools.Relative(root, path));
        try
        {
            var xml = FileTools.LoadXml(path);
            var shared = WithImports(path, xml, path, root);
            if (NearestFile(path, "Directory.Build.props") is { } props) shared.AddRange(WithImports(props, FileTools.LoadXml(props), path, root));

            var packagesConfig = Path.Combine(Path.GetDirectoryName(path)!, "packages.config");
            if (!File.Exists(packagesConfig) || FileTools.IsLink(packagesConfig)) packagesConfig = null;

            return project with
            {
                Frameworks = ReadFrameworks(shared),
                Packages = ReadPackages(path, root, xml, shared, packagesConfig),
                References = Items(xml, "Reference").Select(r => r.Split(',')[0].Trim()).ToList(),
                DependsOn = ReadDependencies(path, root, xml),
                Files = ReadFiles(Path.GetDirectoryName(path)!, root),
                IsSdkStyle = IsSdkStyle(xml),
                PackagesConfigPath = packagesConfig is null ? null : FileTools.Relative(root, packagesConfig),
            };
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            return project with { ReadError = e.Message };
        }
    }

    private static List<string> ReadDependencies(string path, string root, XDocument xml) => Items(xml, "ProjectReference")
        .SelectMany(i => i.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Where(i => FileTools.IsProject(i) && !i.Contains("$("))
        .Select(i => Path.Combine(Path.GetDirectoryName(path)!, i.Replace('\\', Path.DirectorySeparatorChar)))
        .Select(i => FileTools.Relative(root, Path.GetFullPath(i)))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static List<ProjectFile> ReadFiles(string folder, string root)
    {
        var files = new List<ProjectFile>();
        long total = 0;
        foreach (var file in FileTools.FilesUnder(folder, skipNestedProjects: true).Order(StringComparer.Ordinal))
        {
            var relative = FileTools.Relative(root, file);
            if (!CodeExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                files.Add(new(relative, []));
                continue;
            }

            try
            {
                var size = FileTools.CheckSize(file);
                if (total + size > MaxProjectBytes) throw new IOException("The project has too much code to scan, so some files were skipped.");
                total += size;
                files.Add(new(relative, CodeText.Clean(File.ReadAllLines(file), Path.GetExtension(file).Equals(".vb", StringComparison.OrdinalIgnoreCase))));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                files.Add(new(relative, [], e.Message));
            }
        }
        return files;
    }

    /// <summary>The file itself, then the files it imports by a plain relative path. Settings found earlier win.</summary>
    private static List<XDocument> WithImports(string file, XDocument xml, string projectPath, string root)
    {
        var documents = new List<XDocument> { xml };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { file };
        var pending = new Queue<(string File, XDocument Xml)>([(file, xml)]);
        while (pending.TryDequeue(out var current) && seen.Count < MaxImports)
        {
            foreach (var import in current.Xml.Descendants().Where(e => e.Name.LocalName == "Import"))
            {
                if (ImportPath(current.File, (string?)import.Attribute("Project") ?? "") is not { } path) continue;
                // Shared settings may sit in a parent folder of the project, but not just anywhere.
                var allowed = FileTools.IsInside(root, path) || FileTools.IsInside(Path.GetDirectoryName(path)!, projectPath);
                if (!allowed || !File.Exists(path) || FileTools.IsLink(path) || !seen.Add(path)) continue;
                var imported = FileTools.LoadXml(path);
                documents.Add(imported);
                pending.Enqueue((path, imported));
            }
        }
        return documents;
    }

    private static string? ImportPath(string importingFile, string import)
    {
        // A common way to say "the next Directory.Build.props further up".
        if (import.Contains("GetPathOfFileAbove") && Path.GetDirectoryName(importingFile) is { } folder)
        {
            return NearestFile(folder, Path.GetFileName(importingFile));
        }

        import = import.Replace("$(MSBuildThisFileDirectory)", "").Replace('\\', '/');
        return import.Length == 0 || import.Contains("$(") || import.Contains('*')
            ? null
            : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(importingFile)!, import));
    }

    private static List<string> ReadFrameworks(List<XDocument> shared) =>
        (shared.Select(FrameworkValues).FirstOrDefault(v => v.Count > 0) ?? [])
        .Select(v => Resolve(v, shared))
        .SelectMany(v => v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Where(v => !v.Contains("$("))
        // Old project files say v4.7.2 where new ones say net472.
        .Select(v => v.StartsWith('v') ? "net" + v[1..].Replace(".", "") : v)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>Fills in $(Name) from the first file that sets it. Unknown names are left as they are.</summary>
    private static string Resolve(string value, List<XDocument> shared) => PropertyReference().Replace(value, m =>
        shared.Select(x => Property(x, m.Groups[1].Value)).FirstOrDefault(v => v is not null) ?? m.Value);

    private static List<string> FrameworkValues(XDocument xml) => xml.Descendants()
        .Where(e => e.Name.LocalName is "TargetFramework" or "TargetFrameworks" or "TargetFrameworkVersion")
        .Select(e => e.Value.Trim()).Where(v => v.Length > 0).ToList();

    private static List<PackageRef> ReadPackages(
        string path, string root, XDocument xml, List<XDocument> shared, string? packagesConfig)
    {
        var central = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (NearestFile(path, "Directory.Packages.props") is { } file)
        {
            var versionFiles = WithImports(file, FileTools.LoadXml(file), path, root);
            shared = [.. shared, .. versionFiles];
            foreach (var e in versionFiles.SelectMany(x => x.Descendants()).Where(e => e.Name.LocalName == "PackageVersion"))
            {
                if ((string?)e.Attribute("Include") is { } id) central.TryAdd(id, Value(e, "Version"));
            }
        }

        var packages = xml.Descendants()
            .Where(e => e.Name.LocalName == "PackageReference" && e.Attribute("Include") is not null)
            .Select(e =>
            {
                var id = (string)e.Attribute("Include")!;
                var version = Value(e, "VersionOverride") ?? Value(e, "Version") ?? central.GetValueOrDefault(id);
                return new PackageRef(id, version is null ? null : Resolve(version, shared));
            }).ToList();

        if (packagesConfig is not null)
        {
            packages.AddRange(FileTools.LoadXml(packagesConfig).Descendants()
                .Where(e => e.Name.LocalName == "package" && e.Attribute("id") is not null)
                .Select(e => new PackageRef((string)e.Attribute("id")!, (string?)e.Attribute("version"))));
        }

        return packages.Distinct().OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string? NearestFile(string projectPath, string name)
    {
        for (var folder = Directory.GetParent(projectPath); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, name);
            if (File.Exists(candidate) && !FileTools.IsLink(candidate)) return candidate;
        }
        return null;
    }

    private static bool IsSdkStyle(XDocument xml) =>
        xml.Root?.Attribute("Sdk") is not null ||
        xml.Descendants().Any(e => e.Name.LocalName == "Sdk" || (e.Name.LocalName == "Import" && e.Attribute("Sdk") is not null));

    private static IEnumerable<string> Items(XDocument xml, string kind) => xml.Descendants()
        .Where(e => e.Name.LocalName == kind).Select(e => (string?)e.Attribute("Include")).OfType<string>();

    private static string? Property(XDocument xml, string name) =>
        xml.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

    private static string? Value(XElement e, string name) =>
        (string?)e.Attribute(name) ?? e.Elements().FirstOrDefault(c => c.Name.LocalName == name)?.Value.Trim();

    [GeneratedRegex(@"\$\((\w+)\)")]
    private static partial Regex PropertyReference();
}
