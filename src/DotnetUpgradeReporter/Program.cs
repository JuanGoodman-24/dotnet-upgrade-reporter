using System.Text.Json;
using System.Xml;
using DotnetUpgradeReporter;

const string Usage = """
    Creates a plain-English upgrade report for a .NET codebase.

    Usage: dotnet-upgrade-reporter [path] [options]

      path                  Folder, .sln, .slnx or project file (default: current folder)
      -o, --output <file>   Report file, replaced if it exists (default: upgrade-report.html)
      --include-outside     Also read projects that a solution lists outside its folder
      --check-vulnerabilities
                            Download NuGet's public list and check package versions against it.
                            Sends nothing about your code.
      --check-deprecated    Look up each package on nuget.org. Sends your package names to NuGet.
      --fail-on-blockers    Exit with code 1 if any blockers are found
      -h, --help            Show this help
    """;

string? path = null;
var output = "upgrade-report.html";
var failOnBlockers = false;
var includeOutside = false;
var checkVulnerabilities = false;
var checkDeprecated = false;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "-h" or "--help":
            Console.WriteLine(Usage);
            return 0;
        case "-o" or "--output" when i + 1 < args.Length:
            output = args[++i];
            break;
        case "--include-outside":
            includeOutside = true;
            break;
        case "--check-vulnerabilities":
            checkVulnerabilities = true;
            break;
        case "--check-deprecated":
            checkDeprecated = true;
            break;
        case "--fail-on-blockers":
            failOnBlockers = true;
            break;
        case var arg when !arg.StartsWith('-') && path is null:
            path = arg;
            break;
        default:
            Console.Error.WriteLine($"Unexpected argument: {args[i]}\n\n{Usage}");
            return 2;
    }
}

try
{
    var report = new ProjectScanner(DateOnly.FromDateTime(DateTime.Today), includeOutside).Scan(path ?? ".");
    if (checkVulnerabilities || checkDeprecated)
    {
        using var nuget = new NuGetClient();
        if (checkVulnerabilities) report = PackageChecker.AddVulnerabilities(report, await nuget.GetAdvisoriesAsync());
        if (checkDeprecated) report = PackageChecker.AddDeprecations(report, await nuget.GetDeprecationsAsync(PackageChecker.Packages(report)));
    }
    File.WriteAllText(output, HtmlReport.Render(report));

    Console.WriteLine(report.Summary);
    foreach (var note in report.Notes) Console.WriteLine(note);
    Console.WriteLine($"Report: {Path.GetFullPath(output)}");
    return failOnBlockers && report.Blocked > 0 ? 1 : 0;
}
catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
{
    // Stop instead of writing a report that looks as if the check had passed.
    Console.Error.WriteLine($"Error: The NuGet check failed, so no report was written. {e.Message}");
    return 2;
}
catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or XmlException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    return 2;
}
