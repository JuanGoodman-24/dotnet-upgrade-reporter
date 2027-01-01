namespace DotnetUpgradeReporter.Tests;

public class SampleReportTests
{
    /// <summary>Catches unintended changes anywhere between reading files and writing the report.</summary>
    [Fact]
    public void Published_sample_report_is_up_to_date()
    {
        var report = new ProjectScanner(new DateOnly(2027, 1, 1)).Scan(Repository.PathTo("samples/LegacyShop/LegacyShop.slnx"));
        var expected = File.ReadAllText(Repository.PathTo("docs/sample-report.html"));
        Assert.Equal(expected, HtmlReport.Render(report), ignoreLineEndingDifferences: true);
    }
}
