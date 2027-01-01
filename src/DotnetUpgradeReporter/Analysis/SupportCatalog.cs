using System.Globalization;
using System.Text.RegularExpressions;

namespace DotnetUpgradeReporter;

/// <summary>
/// Support end dates, checked 2026-12-31 against Microsoft's release metadata
/// (https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json) and
/// https://dotnet.microsoft.com/platform/support/policy/dotnet-framework.
/// </summary>
public static partial class SupportCatalog
{
    /// <summary>The current long-term support release.</summary>
    public const string RecommendedTarget = "net10.0";

    private const int SoonDays = 180;

    private static readonly Dictionary<string, DateOnly> EndDates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["netcoreapp1.0"] = new(2019, 6, 27),
        ["netcoreapp1.1"] = new(2019, 6, 27),
        ["netcoreapp2.0"] = new(2018, 10, 1),
        ["netcoreapp2.1"] = new(2021, 8, 21),
        ["netcoreapp2.2"] = new(2019, 12, 23),
        ["netcoreapp3.0"] = new(2020, 3, 3),
        ["netcoreapp3.1"] = new(2022, 12, 13),
        ["net5.0"] = new(2022, 5, 10),
        ["net6.0"] = new(2024, 11, 12),
        ["net7.0"] = new(2024, 5, 14),
        ["net8.0"] = new(2026, 11, 10),
        ["net9.0"] = new(2026, 11, 10),
        ["net10.0"] = new(2028, 11, 14),
        ["net11.0"] = new(2028, 11, 14),
        ["net35"] = new(2029, 1, 9),
        ["net40"] = new(2016, 1, 12),
        ["net45"] = new(2016, 1, 12),
        ["net451"] = new(2016, 1, 12),
        ["net452"] = new(2022, 4, 26),
        ["net46"] = new(2022, 4, 26),
        ["net461"] = new(2022, 4, 26),
        ["net462"] = new(2027, 1, 12),
    };

    // These follow the lifecycle of the Windows version they run on.
    private static readonly HashSet<string> FollowsWindows =
        new(["net47", "net471", "net472", "net48", "net481"], StringComparer.OrdinalIgnoreCase);

    /// <summary>True for .NET Framework names such as net48; false for net8.0 or netstandard2.0.</summary>
    public static bool IsNetFramework(string tfm) => FrameworkPattern().IsMatch(tfm);

    /// <summary>Drops a platform suffix: net8.0-windows10.0.19041 becomes net8.0.</summary>
    public static string BaseName(string tfm) => tfm.Split('-', 2)[0];

    public static Finding? Check(string tfm, DateOnly today, string location)
    {
        var name = BaseName(tfm);

        if (name.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase)) return null;

        if (FollowsWindows.Contains(name))
        {
            return new(Severity.Info, $"{tfm} is supported only as part of Windows",
                "It keeps getting fixes on supported Windows versions, but no new features. Plan a move to modern .NET.",
                location);
        }

        if (!EndDates.TryGetValue(name, out var end))
        {
            return new(Severity.Info, $"Support status of {tfm} is unknown",
                "This tool doesn't recognize the framework. Check its support status manually.", location);
        }

        var date = end.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        if (end < today)
        {
            return new(Severity.Warning, $"{tfm} is out of support",
                $"Support ended on {date}, so it no longer gets security fixes.", location);
        }

        return end.DayNumber - today.DayNumber <= SoonDays
            ? new(Severity.Warning, $"{tfm} loses support soon", $"Support ends on {date}.", location)
            : null;
    }

    [GeneratedRegex(@"^net[1-4]\d{0,2}$", RegexOptions.IgnoreCase)]
    private static partial Regex FrameworkPattern();
}
