namespace DotnetUpgradeReporter.Tests;

public class SupportCatalogTests
{
    private static readonly DateOnly Today = new(2026, 12, 31);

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
}
