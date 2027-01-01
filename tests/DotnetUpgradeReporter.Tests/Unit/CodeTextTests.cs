namespace DotnetUpgradeReporter.Tests;

public class CodeTextTests
{
    [Theory]
    [InlineData("a(); // Hidden", "a(); ")]
    [InlineData("a(/* Hidden */ b);", "a( b);")]
    [InlineData("""x = "Hidden"; Seen();""", "x = \"\"; Seen();")]
    [InlineData("""x = "a\"Hidden"; Seen();""", "x = \"\"; Seen();")]
    [InlineData("""x = "http://Hidden"; Seen();""", "x = \"\"; Seen();")]
    [InlineData("""x = @"\"; Seen();""", "x = @\"\"; Seen();")]
    [InlineData("""x = @"a""Hidden"; Seen();""", "x = @\"\"; Seen();")]
    [InlineData("""x = ""; Seen();""", "x = \"\"; Seen();")]
    [InlineData("""x = '"'; Seen();""", "x = ; Seen();")]
    [InlineData("""x = '\''; Seen();""", "x = ; Seen();")]
    [InlineData("""x = "never closed\""", "x = \"\"")]
    [InlineData("x = '\\", "x = ")]
    public void Cleans_csharp(string line, string expected) => Assert.Equal([expected], CodeText.Clean([line], false));

    [Fact]
    public void Keeps_line_numbers_across_multi_line_text()
    {
        string[] lines = ["a /* Hidden", "Hidden", "*/ b", "c = @\"Hidden", "Hidden\"; d", "e = \"\"\"", "Hidden \"x\"", "\"\"\"; f"];
        Assert.Equal(["a ", "", " b", "c = @\"\"", "; d", "e = \"\"", "", "; f"], CodeText.Clean(lines, false));
    }

    [Theory]
    [InlineData("a() ' Hidden", "a() ")]
    [InlineData("x = \"it's Hidden\" & Seen()", "x = \"\" & Seen()")]
    public void Cleans_visual_basic(string line, string expected) => Assert.Equal([expected], CodeText.Clean([line], true));
}
