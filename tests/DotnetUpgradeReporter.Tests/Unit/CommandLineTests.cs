namespace DotnetUpgradeReporter.Tests;

public class CommandLineTests
{
    [Fact]
    public void Stays_offline_and_inside_the_folder_by_default() => Assert.Equal(
        new CommandLine { Path = ".", Output = "upgrade-report.html", CheckVulnerabilities = false, CheckDeprecated = false, IncludeOutside = false },
        CommandLine.Parse([]));

    [Fact]
    public void Reads_every_option() => Assert.Equal(
        new CommandLine { Path = "app", Output = "r.html", CheckVulnerabilities = true, CheckDeprecated = true, IncludeOutside = true, FailOnBlockers = true },
        CommandLine.Parse(["--check-vulnerabilities", "app", "-o", "r.html", "--check-deprecated", "--include-outside", "--fail-on-blockers"]));

    [Theory]
    [InlineData("-h")]
    [InlineData("app", "--help")]
    public void Help_wins(params string[] args) => Assert.True(CommandLine.Parse(args).ShowHelp);

    [Theory]
    [InlineData("--unknown")]
    [InlineData("one", "two")]
    [InlineData("--output")]
    public void Rejects_bad_arguments(params string[] args) => Assert.Throws<ArgumentException>(() => CommandLine.Parse(args));
}
