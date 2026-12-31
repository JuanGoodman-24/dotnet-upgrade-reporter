using System.Xml;
using System.Xml.Linq;

namespace DotnetUpgradeReporter;

/// <summary>File access shared by the finder and reader.</summary>
internal static class FileTools
{
    private static readonly string[] ProjectExtensions = [".csproj", ".vbproj", ".fsproj"];
    private static readonly HashSet<string> SkippedFolders =
        new(["bin", "obj", "node_modules", "packages", "TestResults"], StringComparer.OrdinalIgnoreCase);

    public static bool IsProject(string path) =>
        ProjectExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    public static IEnumerable<string> FilesUnder(string folder, bool skipNestedProjects)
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

    public static XDocument LoadXml(string path)
    {
        // Scanned files are untrusted, so DTDs and external entities stay off.
        using var reader = XmlReader.Create(path, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        });
        return XDocument.Load(reader);
    }
}
