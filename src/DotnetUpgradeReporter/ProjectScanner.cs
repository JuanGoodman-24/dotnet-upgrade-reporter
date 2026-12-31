using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DotnetUpgradeReporter;

/// <summary>
/// Reads project files as plain text and XML. It never builds, restores or runs the scanned code.
/// </summary>
public sealed partial class ProjectScanner(DateOnly today)
{
    private static readonly string[] ProjectExtensions = [".csproj", ".vbproj", ".fsproj"];
    private static readonly string[] CodeExtensions = [".cs", ".vb", ".fs"];
    private static readonly HashSet<string> SkippedFolders =
        new(["bin", "obj", "node_modules", "packages", "TestResults"], StringComparer.OrdinalIgnoreCase);

    /// <param name="path">A folder, a .sln or .slnx solution, or a project file.</param>
    public ScanReport Scan(string path)
    {
        path = Path.GetFullPath(path);
        string root;
        List<string> projects;

        if (Directory.Exists(path))
        {
            root = Path.TrimEndingDirectorySeparator(path);
            projects = FilesUnder(root, skipNestedProjects: false).Where(IsProject).ToList();
        }
        else if (File.Exists(path))
        {
            root = Path.GetDirectoryName(path)!;
            projects = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".sln" => SolutionProjects(root, SlnProject().Matches(File.ReadAllText(path)).Select(m => m.Groups[1].Value)),
                ".slnx" => SolutionProjects(root, LoadXml(path).Descendants()
                    .Where(e => e.Name.LocalName == "Project").Select(e => (string?)e.Attribute("Path") ?? "")),
                _ when IsProject(path) => [path],
                _ => throw new ArgumentException("Expected a folder, a .sln or .slnx file, or a C#, VB or F# project file."),
            };
        }
        else
        {
            throw new FileNotFoundException($"Path not found: {path}");
        }

        if (projects.Count == 0) throw new ArgumentException("No C#, VB or F# projects were found.");

        var reports = projects.Order(StringComparer.OrdinalIgnoreCase).Select(p => ScanProject(p, root)).ToList();
        return new ScanReport(Path.GetFileName(path), today, reports);
    }

    private ProjectReport ScanProject(string path, string root)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var location = Relative(root, path);

        XDocument xml;
        List<PackageRef> packages;
        List<string> frameworks;
        try
        {
            xml = LoadXml(path);
            frameworks = ReadFrameworks(path, xml);
            packages = ReadPackages(path, xml);
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            return new(name, location, [], [],
                [new(Severity.Warning, "Project could not be read", e.Message, location)]);
        }

        var findings = new List<Finding>();
        findings.AddRange(frameworks.Select(f => SupportCatalog.Check(f, today, location)).OfType<Finding>());

        if (frameworks.Count == 0)
        {
            findings.Add(new(Severity.Warning, "Target framework could not be determined",
                "It may be set in an imported file. Check this project manually.", location));
        }

        var usesFramework = frameworks.Any(SupportCatalog.IsNetFramework);

        if (!IsSdkStyle(xml))
        {
            findings.Add(new(Severity.Warning, "Old project file format",
                "Convert it to the SDK-style format first. This can be done while still on .NET Framework.", location));
        }

        if (File.Exists(PackagesConfig(path)))
        {
            findings.Add(new(Severity.Warning, "Uses packages.config",
                "Move to PackageReference when converting the project file.", Relative(root, PackagesConfig(path))));
        }

        foreach (var package in packages)
        {
            var rule = Rules.Packages.FirstOrDefault(r => (usesFramework || !r.FrameworkOnly) && r.Matches(package));
            if (rule is not null)
            {
                findings.Add(new(rule.Severity, rule.Title, rule.Advice, $"{package.Name} {package.Version}".Trim()));
            }
        }

        if (usesFramework)
        {
            var references = Items(xml, "Reference").Select(r => r.Split(',')[0].Trim()).ToList();
            foreach (var rule in Rules.References)
            {
                var match = references.FirstOrDefault(r =>
                    r.Equals(rule.Prefix, StringComparison.OrdinalIgnoreCase) ||
                    r.StartsWith(rule.Prefix + ".", StringComparison.OrdinalIgnoreCase));
                if (match is not null) findings.Add(new(rule.Severity, rule.Title, rule.Advice, $"{location} ({match})"));
            }
        }

        ScanFiles(Path.GetDirectoryName(path)!, root, usesFramework, findings);

        var ordered = findings.OrderByDescending(f => f.Severity).ThenBy(f => f.Title, StringComparer.Ordinal).ToList();
        return new(name, location, frameworks, packages, ordered);
    }

    private static void ScanFiles(string folder, string root, bool usesFramework, List<Finding> findings)
    {
        // Report each rule once per project: the first place it was found, plus how many files are affected.
        var hits = new Dictionary<string, (Severity Severity, string Advice, string First, int Files)>();

        void Add(Severity severity, string title, string advice, string location) =>
            hits[title] = hits.TryGetValue(title, out var hit)
                ? hit with { Files = hit.Files + 1 }
                : (severity, advice, location, 1);

        foreach (var file in FilesUnder(folder, skipNestedProjects: true).Order(StringComparer.Ordinal))
        {
            var extension = Path.GetExtension(file);
            if (usesFramework && Rules.FileTypes.TryGetValue(extension, out var type))
            {
                Add(type.Severity, type.Title, type.Advice, Relative(root, file));
            }

            if (!CodeExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) continue;

            try
            {
                var pending = Rules.Source.Where(r => usesFramework || !r.FrameworkOnly).ToList();
                var number = 0;
                foreach (var line in File.ReadLines(file))
                {
                    number++;
                    if (pending.Count == 0) break;
                    if (line.AsSpan().TrimStart().StartsWith("//")) continue;
                    foreach (var rule in pending.Where(r => r.Pattern.IsMatch(line)).ToList())
                    {
                        Add(rule.Severity, rule.Title, rule.Advice, $"{Relative(root, file)}:{number}");
                        pending.Remove(rule);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Add(Severity.Warning, "Some source files could not be read", e.Message, Relative(root, file));
            }
        }

        findings.AddRange(hits.Select(h => new Finding(h.Value.Severity, h.Key, h.Value.Advice,
            h.Value.Files == 1 ? h.Value.First : $"{h.Value.First} and {h.Value.Files - 1} more file(s)")));
    }

    private static List<string> ReadFrameworks(string path, XDocument xml)
    {
        var props = NearestFile(path, "Directory.Build.props") is { } file ? LoadXml(file) : null;
        var values = FrameworkValues(xml);
        if (values.Count == 0 && props is not null) values = FrameworkValues(props);

        return values
            .Select(v => PropertyReference().Replace(v, m =>
                Property(xml, m.Groups[1].Value) ?? (props is null ? null : Property(props, m.Groups[1].Value)) ?? m.Value))
            .SelectMany(v => v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(v => !v.Contains("$("))
            // Old project files say v4.7.2 where new ones say net472.
            .Select(v => v.StartsWith('v') ? "net" + v[1..].Replace(".", "") : v)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> FrameworkValues(XDocument xml) => xml.Descendants()
        .Where(e => e.Name.LocalName is "TargetFramework" or "TargetFrameworks" or "TargetFrameworkVersion")
        .Select(e => e.Value.Trim()).Where(v => v.Length > 0).ToList();

    private static List<PackageRef> ReadPackages(string path, XDocument xml)
    {
        var central = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (NearestFile(path, "Directory.Packages.props") is { } file)
        {
            foreach (var e in LoadXml(file).Descendants().Where(e => e.Name.LocalName == "PackageVersion"))
            {
                if ((string?)e.Attribute("Include") is { } id) central[id] = Value(e, "Version");
            }
        }

        var packages = xml.Descendants()
            .Where(e => e.Name.LocalName == "PackageReference" && e.Attribute("Include") is not null)
            .Select(e =>
            {
                var id = (string)e.Attribute("Include")!;
                return new PackageRef(id, Value(e, "VersionOverride") ?? Value(e, "Version") ?? central.GetValueOrDefault(id));
            }).ToList();

        if (File.Exists(PackagesConfig(path)))
        {
            packages.AddRange(LoadXml(PackagesConfig(path)).Descendants()
                .Where(e => e.Name.LocalName == "package" && e.Attribute("id") is not null)
                .Select(e => new PackageRef((string)e.Attribute("id")!, (string?)e.Attribute("version"))));
        }

        return packages.Distinct().OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> SolutionProjects(string root, IEnumerable<string> paths) => paths
        .Where(IsProject)
        .Select(p => Path.GetFullPath(Path.Combine(root, p.Replace('\\', Path.DirectorySeparatorChar))))
        .Distinct().ToList();

    private static IEnumerable<string> FilesUnder(string folder, bool skipNestedProjects)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(folder, "*", options)) yield return file;

        foreach (var child in Directory.EnumerateDirectories(folder, "*", options))
        {
            var name = Path.GetFileName(child);
            if (name.StartsWith('.') || SkippedFolders.Contains(name)) continue;
            if (skipNestedProjects && Directory.EnumerateFiles(child, "*", options).Any(IsProject)) continue;
            foreach (var file in FilesUnder(child, skipNestedProjects)) yield return file;
        }
    }

    private static XDocument LoadXml(string path)
    {
        // Scanned files are untrusted, so DTDs and external entities stay off.
        using var reader = XmlReader.Create(path, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        });
        return XDocument.Load(reader);
    }

    private static string? NearestFile(string projectPath, string name)
    {
        for (var folder = Directory.GetParent(projectPath); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, name);
            if (File.Exists(candidate)) return candidate;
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

    private static bool IsProject(string path) =>
        ProjectExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private static string PackagesConfig(string projectPath) =>
        Path.Combine(Path.GetDirectoryName(projectPath)!, "packages.config");

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    [GeneratedRegex("""^Project\("[^"]*"\)\s*=\s*"[^"]*",\s*"([^"]+)"\s*,""", RegexOptions.Multiline)]
    private static partial Regex SlnProject();

    [GeneratedRegex(@"\$\((\w+)\)")]
    private static partial Regex PropertyReference();
}
