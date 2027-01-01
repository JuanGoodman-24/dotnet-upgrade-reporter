using System.Xml;
using System.Xml.Linq;

namespace DotnetUpgradeReporter;

/// <summary>File access shared by the finder and reader.</summary>
internal static class FileTools
{
    /// <summary>Larger files are skipped, so a huge or hostile file can't exhaust memory.</summary>
    public const long MaxFileBytes = 10 * 1024 * 1024;

    private static readonly string[] ProjectExtensions = [".csproj", ".vbproj", ".fsproj"];
    private static readonly HashSet<string> SkippedFolders =
        new(["bin", "obj", "node_modules", "TestResults"], StringComparer.OrdinalIgnoreCase);

    public static bool IsProject(string path) =>
        ProjectExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>Real project files are only a few levels deep. Extreme nesting would make parsing hang.</summary>
    private const int MaxXmlDepth = 100;

    /// <summary>True if the path is under root and doesn't get there through a symbolic link.</summary>
    public static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative)) return false;

        var current = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            if (part == "..") return false;
            current = Path.Combine(current, part);
            if (IsLink(current)) return false;
        }
        return true;
    }

    public static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;

    /// <exception cref="IOException">The file is missing or too large.</exception>
    public static long CheckSize(string path)
    {
        var size = new FileInfo(path).Length;
        return size <= MaxFileBytes
            ? size
            : throw new IOException($"The file is larger than {MaxFileBytes / (1024 * 1024)} MB, so it was skipped.");
    }

    public static IEnumerable<string> FilesUnder(string folder, bool skipNestedProjects)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(folder, "*", options)) yield return file;

        foreach (var child in Directory.EnumerateDirectories(folder, "*", options))
        {
            var name = Path.GetFileName(child);
            if (name.StartsWith('.') || SkippedFolders.Contains(name) || IsNuGetFolder(child)) continue;
            if (skipNestedProjects && Directory.EnumerateFiles(child, "*", options).Any(IsProject)) continue;
            foreach (var file in FilesUnder(child, skipNestedProjects)) yield return file;
        }
    }

    /// <summary>True for a folder of downloaded packages, but not for source code that happens to be in "packages".</summary>
    private static bool IsNuGetFolder(string folder) =>
        Path.GetFileName(folder).Equals("packages", StringComparison.OrdinalIgnoreCase) &&
        (File.Exists(Path.Combine(folder, "repositories.config")) ||
         Directory.EnumerateFiles(folder, "*.nupkg", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true }).Any());

    public static XDocument LoadXml(string path)
    {
        CheckSize(path);
        // Scanned files are untrusted, so DTDs and external entities stay off.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using (var check = XmlReader.Create(path, settings))
        {
            while (check.Read())
            {
                if (check.Depth > MaxXmlDepth) throw new XmlException("The file is nested too deeply to be a real project file.");
            }
        }

        using var reader = XmlReader.Create(path, settings);
        return XDocument.Load(reader);
    }
}
