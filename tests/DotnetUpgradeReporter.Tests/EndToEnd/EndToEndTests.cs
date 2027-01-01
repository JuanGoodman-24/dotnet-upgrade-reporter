using System.Diagnostics;

namespace DotnetUpgradeReporter.Tests;

/// <summary>Runs the built tool as a separate program, the way a user does.</summary>
public sealed class EndToEndTests : IDisposable
{
    private static readonly string Sample = Repository.PathTo("samples/LegacyShop/LegacyShop.slnx");
    private readonly string _folder = Directory.CreateTempSubdirectory("upgrade-reporter-").FullName;
    private string Report => Path.Combine(_folder, "report.html");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private async Task<(int ExitCode, string Output, string Errors)> RunAsync(params string[] args)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = _folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "DotnetUpgradeReporter.dll"));
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // Nothing listens here, so any attempt to go online fails at once.
        start.Environment["HTTPS_PROXY"] = "http://127.0.0.1:9";
        start.Environment.Remove("NO_PROXY");

        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await output, await errors);
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public async Task Creates_a_report_without_going_online()
    {
        var (exitCode, output, errors) = await RunAsync(Sample, "-o", Report);

        Assert.Equal((0, ""), (exitCode, errors));
        Assert.Contains("4 project(s) scanned: 1 blocked", output);
        Assert.Contains("Suggested upgrade plan", await File.ReadAllTextAsync(Report));
    }

    [Fact]
    public async Task Uses_the_current_folder_and_default_file_name()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, "A.csproj"), """<Project Sdk="Microsoft.NET.Sdk" />""");
        Assert.Equal(0, (await RunAsync()).ExitCode);
        Assert.True(File.Exists(Path.Combine(_folder, "upgrade-report.html")));
    }

    [Fact]
    public async Task Can_fail_a_build_on_blockers() =>
        Assert.Equal(1, (await RunAsync(Sample, "-o", Report, "--fail-on-blockers")).ExitCode);

    [Theory]
    [InlineData("--check-vulnerabilities")]
    [InlineData("--check-deprecated")]
    public async Task Failed_online_check_writes_no_report(string option)
    {
        var (exitCode, _, errors) = await RunAsync(Sample, "-o", Report, option);

        Assert.Equal(2, exitCode);
        Assert.Contains("NuGet check failed", errors);
        Assert.False(File.Exists(Report));
    }

    [Theory]
    [InlineData("does-not-exist.sln")]
    [InlineData("--unknown")]
    public async Task Bad_input_is_explained_without_a_stack_trace(string argument)
    {
        var (exitCode, _, errors) = await RunAsync(argument);

        Assert.Equal(2, exitCode);
        Assert.StartsWith("Error: ", errors);
        Assert.DoesNotContain("   at ", errors);
    }

    [Fact]
    public async Task Shows_help()
    {
        var (exitCode, output, _) = await RunAsync("--help");
        Assert.Equal(0, exitCode);
        Assert.Contains("Usage:", output);
    }
}
