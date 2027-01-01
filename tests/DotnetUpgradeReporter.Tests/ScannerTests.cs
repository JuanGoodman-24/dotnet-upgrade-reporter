namespace DotnetUpgradeReporter.Tests;

public sealed class ScannerTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 31);
    private readonly string _root = Directory.CreateTempSubdirectory("upgrade-reporter-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Add(string path, string content)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private static string Sdk(string body) => $"""<Project Sdk="Microsoft.NET.Sdk">{body}</Project>""";
    private static string Target(string tfm) => $"<PropertyGroup><TargetFramework>{tfm}</TargetFramework></PropertyGroup>";
    private ProjectReport ScanOne(string? path = null) =>
        Assert.Single(new ProjectScanner(Today).Scan(path ?? _root).Projects);

    [Theory]
    [InlineData("net8.0", "out of support")]
    [InlineData("net8.0-windows", "out of support")]
    [InlineData("net462", "loses support soon")]
    [InlineData("net48", "only as part of Windows")]
    [InlineData("net99.0", "unknown")]
    public void Flags_framework_support(string tfm, string expected) =>
        Assert.Contains(expected, SupportCatalog.Check(tfm, Today, "x")!.Title);

    [Theory]
    [InlineData("net10.0")]
    [InlineData("netstandard2.0")]
    public void Accepts_current_frameworks(string tfm) => Assert.Null(SupportCatalog.Check(tfm, Today, "x"));

    [Fact]
    public void Framework_is_still_supported_on_its_last_day() =>
        Assert.Contains("soon", SupportCatalog.Check("net462", new(2027, 1, 12), "x")!.Title);

    [Theory]
    [InlineData("net48", true)]
    [InlineData("net472", true)]
    [InlineData("net10.0", false)]
    [InlineData("netstandard2.0", false)]
    [InlineData("netcoreapp3.1", false)]
    public void Recognizes_net_framework(string tfm, bool expected) =>
        Assert.Equal(expected, SupportCatalog.IsNetFramework(tfm));

    [Fact]
    public void Reads_a_legacy_project()
    {
        Add("Old/Old.csproj", """
            <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup><TargetFrameworkVersion>v4.7.2</TargetFrameworkVersion></PropertyGroup>
              <ItemGroup><Reference Include="System.Web, Version=4.0.0.0" /></ItemGroup>
            </Project>
            """);
        Add("Old/packages.config", """<packages><package id="Microsoft.AspNet.Mvc" version="5.2.7" /></packages>""");

        var project = ScanOne();

        Assert.Equal(["net472"], project.Frameworks);
        Assert.Equal("Blocked", project.Status);
        var titles = project.Findings.Select(f => f.Title).ToList();
        Assert.Contains("Old project file format", titles);
        Assert.Contains("Uses packages.config", titles);
        Assert.Contains("References System.Web", titles);
        Assert.Contains("ASP.NET MVC 5 or earlier", titles);
    }

    [Fact]
    public void Clean_modern_project_has_no_findings()
    {
        Add("A.csproj", Sdk(Target("net10.0")));
        Add("A.cs", "// BinaryFormatter was removed\nusing System.Web;\nclass A;");
        Assert.Empty(ScanOne().Findings);
    }

    [Fact]
    public void Uses_shared_framework_and_central_package_versions()
    {
        Add("Directory.Build.props", $"<Project>{Target("net10.0")}</Project>");
        Add("Directory.Packages.props", """<Project><ItemGroup><PackageVersion Include="Newtonsoft.Json" Version="12.0.3" /></ItemGroup></Project>""");
        Add("src/A/A.csproj", Sdk("""<ItemGroup><PackageReference Include="Newtonsoft.Json" /></ItemGroup>"""));

        var project = ScanOne();

        Assert.Equal(["net10.0"], project.Frameworks);
        Assert.Contains("CVE-2024-21907", Assert.Single(project.Findings).Advice);
    }

    [Theory]
    [InlineData(@"..\Directory.Build.props")]
    [InlineData("$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))")]
    public void Follows_imported_settings(string import)
    {
        Add("Directory.Build.props", $"<Project>{Target("net10.0")}<PropertyGroup><JsonVersion>12.0.3</JsonVersion></PropertyGroup></Project>");
        Add("Plugins/Directory.Build.props", $"""<Project><Import Project="{import}" /></Project>""");
        Add("Plugins/A/A.csproj", Sdk("""<ItemGroup><PackageReference Include="Newtonsoft.Json" Version="$(JsonVersion)" /></ItemGroup>"""));

        var project = ScanOne();

        Assert.Equal(["net10.0"], project.Frameworks);
        Assert.Equal("12.0.3", Assert.Single(project.Packages).Version);
    }

    [Fact]
    public void Ignores_circular_imports_and_imports_from_elsewhere()
    {
        Add("other/Secret.props", $"<Project>{Target("net48")}</Project>");
        Add("in/Directory.Build.props", """<Project><Import Project="Loop.props" /><Import Project="../other/Secret.props" /></Project>""");
        Add("in/Loop.props", """<Project><Import Project="Directory.Build.props" /></Project>""");
        Add("in/A/A.csproj", Sdk(""));
        Assert.Empty(ScanOne(Path.Combine(_root, "in")).Frameworks);
    }

    [Fact]
    public void Skips_downloaded_packages_but_not_source_in_a_packages_folder()
    {
        Add("Packages/Tool/Tool.csproj", Sdk(Target("net10.0")));
        Assert.Equal("Tool", ScanOne().Name);

        Add("lib/packages/Some.1.0.0/Some.1.0.0.nupkg", "");
        Add("lib/packages/Some.1.0.0/Sample.csproj", Sdk(Target("net48")));
        Assert.Equal("Tool", ScanOne().Name);
    }

    [Fact]
    public void Reads_project_references()
    {
        Add("Core/Core.csproj", Sdk(Target("net10.0")));
        Add("Web/Web.csproj", Sdk(Target("net10.0") + """<ItemGroup><ProjectReference Include="..\Core\Core.csproj" /></ItemGroup>"""));
        var web = new ProjectScanner(Today).Scan(_root).Projects.Single(p => p.Name == "Web");
        Assert.Equal(["Core/Core.csproj"], web.DependsOn);
    }

    [Fact]
    public void Resolves_properties_and_multiple_targets()
    {
        Add("A.csproj", Sdk("<PropertyGroup><Modern>net10.0</Modern><TargetFrameworks>net48;$(Modern)</TargetFrameworks></PropertyGroup>"));
        Assert.Equal(["net48", "net10.0"], ScanOne().Frameworks);
    }

    [Theory]
    [InlineData("13.0.1")]
    [InlineData("13.0.3")]
    [InlineData("$(JsonVersion)")]
    public void Does_not_flag_fixed_or_unknown_package_versions(string version)
    {
        Add("A.csproj", Sdk(Target("net10.0") + $"""<ItemGroup><PackageReference Include="Newtonsoft.Json" Version="{version}" /></ItemGroup>"""));
        Assert.Empty(ScanOne().Findings);
    }

    [Fact]
    public void Groups_code_findings_and_skips_nested_projects_and_build_output()
    {
        const string code = "class X\n{\n    BinaryFormatter f;\n}";
        Add("A/A.csproj", Sdk(Target("net10.0")));
        Add("A/One.cs", code);
        Add("A/Two.cs", code);
        Add("A/obj/Generated.cs", code);
        Add("A/Nested/B.csproj", Sdk(Target("net10.0")));
        Add("A/Nested/Three.cs", code);

        var finding = Assert.Single(ScanOne(Path.Combine(_root, "A", "A.csproj")).Findings);

        Assert.Equal("One.cs:3 and 1 more file(s)", finding.Location);
    }

    [Theory]
    [InlineData("App.sln", "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"A\", \"src\\A\\A.csproj\", \"{1}\"\r\nEndProject")]
    [InlineData("App.slnx", "<Solution><Folder Name=\"/src/\"><Project Path=\"src/A/A.csproj\" /></Folder></Solution>")]
    public void Scans_only_projects_in_the_solution(string file, string content)
    {
        var solution = Add(file, content);
        Add("src/A/A.csproj", Sdk(Target("net10.0")));
        Add("src/Unlisted/B.csproj", Sdk(Target("net10.0")));
        Assert.Equal("A", ScanOne(solution).Name);
    }

    [Fact]
    public void Broken_or_missing_projects_are_reported_not_fatal()
    {
        Add("Broken.csproj", "<Project>");
        var solution = Add("App.slnx", """<Solution><Project Path="Broken.csproj" /><Project Path="Gone.csproj" /></Solution>""");
        var report = new ProjectScanner(Today).Scan(solution);
        Assert.All(report.Projects, p => Assert.Equal("Project could not be read", Assert.Single(p.Findings).Title));
        Assert.Equal(2, report.Projects.Count);
    }

    [Fact]
    public void Refuses_xml_entities()
    {
        Add("A.csproj", """<!DOCTYPE x [<!ENTITY e SYSTEM "file:///etc/passwd">]><Project>&e;</Project>""");
        Assert.Equal("Project could not be read", Assert.Single(ScanOne().Findings).Title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Skips_projects_outside_the_solution_folder_unless_allowed(bool includeOutside)
    {
        var solution = Add("in/App.slnx", """<Solution><Project Path="../out/A.csproj" /></Solution>""");
        Add("out/A.csproj", Sdk(Target("net10.0")));
        Add("out/A.cs", "BinaryFormatter f;");

        var project = Assert.Single(new ProjectScanner(Today, includeOutside).Scan(solution).Projects);

        Assert.Equal(includeOutside ? "Uses BinaryFormatter" : "Project could not be read", Assert.Single(project.Findings).Title);
    }

    [Fact]
    public void Does_not_follow_links_out_of_the_solution_folder()
    {
        if (OperatingSystem.IsWindows()) return; // Creating links there needs extra rights.
        var solution = Add("in/App.slnx", """<Solution><Project Path="link/A.csproj" /></Solution>""");
        var target = Add("out/A.csproj", Sdk(Target("net10.0")));
        Directory.CreateSymbolicLink(Path.Combine(_root, "in", "link"), Path.GetDirectoryName(target)!);

        Assert.Contains("outside", Assert.Single(ScanOne(solution).Findings).Advice);
    }

    [Fact]
    public void Skips_oversized_files()
    {
        Add("A.csproj", Sdk(Target("net10.0")));
        using (var file = File.Create(Path.Combine(_root, "Huge.cs"))) file.SetLength(11 * 1024 * 1024);

        var finding = Assert.Single(ScanOne().Findings);

        Assert.Equal("Some source files could not be read", finding.Title);
        Assert.Contains("10 MB", finding.Advice);
    }

    [Fact]
    public void Refuses_extremely_nested_xml()
    {
        var nested = string.Concat(Enumerable.Repeat("<a>", 300_000)) + string.Concat(Enumerable.Repeat("</a>", 300_000));
        Add("A.csproj", $"<Project>{nested}</Project>");
        Assert.Contains("nested too deeply", Assert.Single(ScanOne().Findings).Advice);
    }

    [Fact]
    public void Empty_folder_is_an_error() =>
        Assert.Throws<ArgumentException>(() => new ProjectScanner(Today).Scan(_root));

    [Fact]
    public void Html_shows_the_plan_and_checklist()
    {
        var core = new ProjectReport("Core", "Core", ["net48"], [], []);
        var web = new ProjectReport("Web", "Web", ["net48"], [], [new(Severity.Blocker, "Problem", "", "")]) { DependsOn = ["Core"] };
        var html = HtmlReport.Render(new("n", Today, [web, core]));

        Assert.Contains("""<h3>Stage 1</h3>""", html);
        Assert.Contains("""<tr><td><a href="#p1">Core</a></td><td>Small</td>""", html);
        Assert.Contains("""<tr><td><a href="#p0">Web</a></td><td>Medium</td><td>1 type of blocker in 1 place</td><td>Core</td></tr>""", html);
        Assert.Contains("<h3>Checklist</h3><ol><li>", html);
    }

    [Fact]
    public void Html_escapes_scanned_text()
    {
        var project = new ProjectReport("<script>alert(1)</script>", "a", ["net10.0"], [],
            [new(Severity.Info, "<b>t</b>", "a & b", "\"x\"")]);
        var html = HtmlReport.Render(new("n", Today, [project]));
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<b>", html);
        Assert.Contains("a &amp; b", html);
    }
}
