namespace DotnetUpgradeReporter.Tests;

public sealed class CommandLineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("upgrade-reporter-").FullName;
    private string Report => Path.Combine(_root, "report.html");

    public CommandLineTests()
    {
        File.WriteAllText(Path.Combine(_root, "A.csproj"),
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net48</TargetFramework></PropertyGroup></Project>""");
        File.WriteAllText(Path.Combine(_root, "Page.aspx"), "");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static int Run(params string[] args) => (int)typeof(ScanReport).Assembly.EntryPoint!.Invoke(null, [args])!;

    [Fact]
    public void Writes_a_report()
    {
        Assert.Equal(0, Run(_root, "--output", Report));
        Assert.Contains("ASP.NET Web Forms page", File.ReadAllText(Report));
    }

    [Fact]
    public void Can_fail_on_blockers() => Assert.Equal(1, Run(_root, "-o", Report, "--fail-on-blockers"));

    [Fact]
    public void Help_succeeds() => Assert.Equal(0, Run("--help"));

    [Theory]
    [InlineData("--unknown")]
    [InlineData("one", "two")]
    [InlineData("--output")]
    [InlineData("does-not-exist.sln")]
    public void Bad_input_gives_exit_code_2(params string[] args) => Assert.Equal(2, Run(args));

    [Fact]
    public void Unsupported_file_type_gives_exit_code_2() => Assert.Equal(2, Run(Path.Combine(_root, "Page.aspx"), "-o", Report));
}
