using System.Text;

namespace DotnetUpgradeReporter;

/// <summary>Removes comments and the contents of strings, so that only real code is searched.</summary>
public static class CodeText
{
    /// <returns>The same number of lines, so line numbers stay correct.</returns>
    public static IReadOnlyList<string> Clean(IReadOnlyList<string> lines, bool isVisualBasic) =>
        isVisualBasic ? lines.Select(CleanVisualBasic).ToList() : CleanCSharp(lines);

    private static string CleanVisualBasic(string line)
    {
        var code = new StringBuilder();
        var inString = false;
        foreach (var c in line)
        {
            if (c == '"') inString = !inString;
            else if (c == '\'' && !inString) break;
            if (c == '"' || !inString) code.Append(c);
        }
        return code.ToString();
    }

    private static List<string> CleanCSharp(IReadOnlyList<string> lines)
    {
        var cleaned = new List<string>(lines.Count);
        var inComment = false;
        var inVerbatim = false;
        var rawQuotes = 0; // Number of quotes that closes the current raw string, or 0 outside one.

        foreach (var line in lines)
        {
            var code = new StringBuilder();
            var i = 0;
            while (i < line.Length)
            {
                if (inComment)
                {
                    var end = line.IndexOf("*/", i, StringComparison.Ordinal);
                    if (end < 0) break;
                    inComment = false;
                    i = end + 2;
                }
                else if (inVerbatim || rawQuotes > 0)
                {
                    i = line.IndexOf('"', i);
                    if (i < 0) break;
                    var quotes = QuotesAt(line, i);
                    // In a verbatim string, a doubled quote is an escaped one, so only an odd run closes it.
                    if (inVerbatim ? quotes % 2 == 1 : quotes >= rawQuotes)
                    {
                        inVerbatim = false;
                        rawQuotes = 0;
                    }
                    i += quotes;
                }
                else if (At(line, i, "//"))
                {
                    break;
                }
                else if (At(line, i, "/*"))
                {
                    inComment = true;
                    i += 2;
                }
                else if (line[i] == '"')
                {
                    code.Append("\"\"");
                    var quotes = QuotesAt(line, i);
                    if (i > 0 && (line[i - 1] == '@' || (line[i - 1] == '$' && i > 1 && line[i - 2] == '@')))
                    {
                        inVerbatim = quotes % 2 == 1;
                        i += quotes;
                    }
                    else if (quotes >= 3)
                    {
                        rawQuotes = quotes;
                        i += quotes;
                    }
                    else
                    {
                        i = quotes == 2 ? i + 2 : EndOfString(line, i + 1);
                    }
                }
                else if (line[i] == '\'' && At(line, i + 1, "\\"))
                {
                    var end = line.IndexOf('\'', Math.Min(i + 3, line.Length));
                    i = end < 0 ? line.Length : end + 1;
                }
                else if (line[i] == '\'' && At(line, i + 2, "'"))
                {
                    i += 3;
                }
                else
                {
                    code.Append(line[i++]);
                }
            }
            cleaned.Add(code.ToString());
        }
        return cleaned;
    }

    private static bool At(string line, int index, string text) =>
        index < line.Length && string.CompareOrdinal(line, index, text, 0, text.Length) == 0;

    private static int QuotesAt(string line, int index)
    {
        var end = index;
        while (end < line.Length && line[end] == '"') end++;
        return end - index;
    }

    private static int EndOfString(string line, int index)
    {
        while (index < line.Length && line[index] != '"') index += line[index] == '\\' ? 2 : 1;
        return Math.Min(index + 1, line.Length);
    }
}
