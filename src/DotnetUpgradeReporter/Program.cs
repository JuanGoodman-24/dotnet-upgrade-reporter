using System.Xml;
using DotnetUpgradeReporter;

const string Usage = """
    Creates a plain-English upgrade report for a .NET codebase.

    Usage: dotnet-upgrade-reporter [path] [options]

      path                  Folder, .sln, .slnx or project file (default: current folder)
      -o, --output <file>   Report file, replaced if it exists (default: upgrade-report.html)
      --include-outside     Also read projects that a solution lists outside its folder
      --fail-on-blockers    Exit with code 1 if any blockers are found
      -h, --help            Show this help
    """;

string? path = null;
var output = "upgrade-report.html";
var failOnBlockers = false;
var includeOutside = false;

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
    File.WriteAllText(output, HtmlReport.Render(report));

    Console.WriteLine(report.Summary);
    Console.WriteLine($"Report: {Path.GetFullPath(output)}");
    return failOnBlockers && report.Blocked > 0 ? 1 : 0;
}
catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or XmlException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    return 2;
}
