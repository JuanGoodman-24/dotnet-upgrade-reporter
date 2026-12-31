using System.Xml;
using DotnetUpgradeReporter;

const string Usage = """
    Creates a plain-English upgrade report for a .NET codebase.

    Usage: dotnet-upgrade-reporter [path] [options]

      path                  Folder, .sln, .slnx or project file (default: current folder)
      -o, --output <file>   Report file, replaced if it exists (default: upgrade-report.html)
      --fail-on-blockers    Exit with code 1 if any blockers are found
      -h, --help            Show this help
    """;

string? path = null;
var output = "upgrade-report.html";
var failOnBlockers = false;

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
    var report = new ProjectScanner(DateOnly.FromDateTime(DateTime.Today)).Scan(path ?? ".");
    File.WriteAllText(output, HtmlReport.Render(report));

    var blocked = report.Projects.Count(p => p.Blockers > 0);
    var needsWork = report.Projects.Count(p => p.Blockers == 0 && p.Warnings > 0);
    Console.WriteLine(HtmlReport.Summary(report.Projects.Count, blocked, needsWork));
    Console.WriteLine($"Report: {Path.GetFullPath(output)}");
    return failOnBlockers && blocked > 0 ? 1 : 0;
}
catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or XmlException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    return 2;
}
