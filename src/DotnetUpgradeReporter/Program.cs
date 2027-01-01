using System.Xml;
using DotnetUpgradeReporter;

const int Success = 0;
const int BlockersFound = 1;
const int Failed = 2;

try
{
    var options = CommandLine.Parse(args);
    if (options.ShowHelp)
    {
        Console.WriteLine(CommandLine.Usage);
        return Success;
    }

    var report = new ProjectScanner(DateOnly.FromDateTime(DateTime.Today), options.IncludeOutside).Scan(options.Path);
    report = await AddNuGetChecksAsync(report, options);
    File.WriteAllText(options.Output, HtmlReport.Render(report));

    Console.WriteLine(report.Summary);
    foreach (var note in report.Notes) Console.WriteLine(note);
    Console.WriteLine($"Report: {Path.GetFullPath(options.Output)}");
    return options.FailOnBlockers && report.Blocked > 0 ? BlockersFound : Success;
}
catch (HttpRequestException e)
{
    // Stop instead of writing a report that looks as if the check had passed.
    Console.Error.WriteLine($"Error: The NuGet check failed, so no report was written. {e.Message}");
    return Failed;
}
catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or XmlException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    return Failed;
}

static async Task<ScanReport> AddNuGetChecksAsync(ScanReport report, CommandLine options)
{
    if (!options.CheckVulnerabilities && !options.CheckDeprecated) return report;

    using var nuget = new NuGetClient();
    if (options.CheckVulnerabilities)
    {
        report = PackageChecker.AddVulnerabilities(report, await nuget.GetAdvisoriesAsync());
    }
    if (options.CheckDeprecated)
    {
        report = PackageChecker.AddDeprecations(report, await nuget.GetDeprecationsAsync(PackageChecker.Packages(report)));
    }
    return report;
}
