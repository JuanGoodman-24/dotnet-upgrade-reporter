namespace DotnetUpgradeReporter.Tests;

/// <summary>Finds files in this repository from wherever the tests run.</summary>
internal static class Repository
{
    public static string PathTo(string relative)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "DotnetUpgradeReporter.slnx"))) return Path.Combine(folder.FullName, relative);
        }
        throw new DirectoryNotFoundException("The repository folder was not found.");
    }
}
