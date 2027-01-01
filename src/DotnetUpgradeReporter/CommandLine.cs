namespace DotnetUpgradeReporter;

/// <summary>The options a user can pass to the tool.</summary>
public sealed record CommandLine
{
    public const string Usage = """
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

    public string Path { get; init; } = ".";
    public string Output { get; init; } = "upgrade-report.html";
    public bool IncludeOutside { get; init; }
    public bool CheckVulnerabilities { get; init; }
    public bool CheckDeprecated { get; init; }
    public bool FailOnBlockers { get; init; }
    public bool ShowHelp { get; init; }

    /// <exception cref="ArgumentException">An argument is unknown, repeated or incomplete.</exception>
    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        var options = new CommandLine();
        var hasPath = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "-h" or "--help":
                    return new() { ShowHelp = true };
                case "-o" or "--output" when i + 1 < args.Count:
                    options = options with { Output = args[++i] };
                    break;
                case "--include-outside":
                    options = options with { IncludeOutside = true };
                    break;
                case "--check-vulnerabilities":
                    options = options with { CheckVulnerabilities = true };
                    break;
                case "--check-deprecated":
                    options = options with { CheckDeprecated = true };
                    break;
                case "--fail-on-blockers":
                    options = options with { FailOnBlockers = true };
                    break;
                case var path when !path.StartsWith('-') && !hasPath:
                    options = options with { Path = path };
                    hasPath = true;
                    break;
                default:
                    throw new ArgumentException($"Unexpected argument: {args[i]}. Use --help to see the options.");
            }
        }
        return options;
    }
}
