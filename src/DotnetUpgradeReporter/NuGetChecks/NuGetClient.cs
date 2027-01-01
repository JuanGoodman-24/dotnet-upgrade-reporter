using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using NuGet.Versioning;

namespace DotnetUpgradeReporter;

/// <param name="Level">0 low, 1 moderate, 2 high, 3 critical.</param>
public sealed record Advisory(string Url, int Level, VersionRange Affected);

/// <param name="Replacement">Package to use instead, if its owner named one.</param>
public sealed record Deprecation(string? Replacement);

/// <summary>The only part of the tool that goes online. It contacts nuget.org and nothing else.</summary>
public sealed partial class NuGetClient : IDisposable
{
    private const string VulnerabilityIndex = "https://api.nuget.org/v3/vulnerabilities/index.json";
    private const string PackageIndex = "https://api.nuget.org/v3/registration5-gz-semver2/";
    private const int ParallelRequests = 8;
    private readonly HttpClient _http;

    public NuGetClient(HttpMessageHandler? handler = null)
    {
        _http = new(handler ?? new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false,
        })
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = 50 * 1024 * 1024,
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("dotnet-upgrade-reporter");
    }

    public void Dispose() => _http.Dispose();

    /// <summary>Downloads NuGet's whole list, so nothing about the scanned code is sent.</summary>
    /// <exception cref="HttpRequestException">NuGet can't be reached or gave an unexpected answer.</exception>
    public Task<IReadOnlyDictionary<string, List<Advisory>>> GetAdvisoriesAsync() => GuardAsync(ReadAdvisoriesAsync);

    /// <summary>Looks up each package by name. Packages that aren't on nuget.org are left out of the result.</summary>
    /// <exception cref="HttpRequestException">NuGet can't be reached or gave an unexpected answer.</exception>
    public Task<IReadOnlyDictionary<(string Id, NuGetVersion Version), Deprecation?>> GetDeprecationsAsync(
        IEnumerable<(string Id, NuGetVersion Version)> packages) => GuardAsync(() => ReadDeprecationsAsync(packages));

    private async Task<IReadOnlyDictionary<string, List<Advisory>>> ReadAdvisoriesAsync()
    {
        var advisories = new Dictionary<string, List<Advisory>>(StringComparer.OrdinalIgnoreCase);
        using var index = await GetRequiredAsync(VulnerabilityIndex);
        foreach (var page in index.RootElement.EnumerateArray())
        {
            using var content = await GetRequiredAsync(Text(page, "@id"));
            foreach (var package in content.RootElement.EnumerateObject())
            {
                if (!advisories.TryGetValue(package.Name, out var list)) advisories[package.Name] = list = [];
                list.AddRange(package.Value.EnumerateArray().Select(ReadAdvisory));
            }
        }
        return advisories.Count > 0 ? advisories : throw new HttpRequestException("NuGet's vulnerability list is empty.");
    }

    private static Advisory ReadAdvisory(JsonElement advisory) => new(
        Text(advisory, "url"), advisory.GetProperty("severity").GetInt32(), VersionRange.Parse(Text(advisory, "versions")));

    private async Task<IReadOnlyDictionary<(string Id, NuGetVersion Version), Deprecation?>> ReadDeprecationsAsync(
        IEnumerable<(string Id, NuGetVersion Version)> packages)
    {
        var results = new ConcurrentDictionary<(string, NuGetVersion), Deprecation?>();
        var byId = packages.Where(p => PackageId().IsMatch(p.Id)).GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase);
        await Parallel.ForEachAsync(byId, new ParallelOptions { MaxDegreeOfParallelism = ParallelRequests }, async (group, _) =>
        {
            using var index = await GetAsync($"{PackageIndex}{group.Key.ToLowerInvariant()}/index.json");
            if (index is null) return;
            foreach (var package in group)
            {
                var (found, deprecation) = await FindVersionAsync(index.RootElement, package.Version);
                if (found) results[package] = deprecation;
            }
        });
        return results;
    }

    private async Task<(bool Found, Deprecation?)> FindVersionAsync(JsonElement index, NuGetVersion version)
    {
        var pages = index.GetProperty("items").EnumerateArray()
            .Where(p => version >= Version(p, "lower") && version <= Version(p, "upper"));
        foreach (var page in pages)
        {
            // Packages with many versions list them in separate files.
            using var separate = page.TryGetProperty("items", out _) ? null : await GetRequiredAsync(Text(page, "@id"));
            var entries = (separate?.RootElement ?? page).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("catalogEntry"));
            foreach (var entry in entries.Where(e => Version(e, "version") == version))
            {
                return (true, ReadDeprecation(entry));
            }
        }
        return (false, null);
    }

    private static Deprecation? ReadDeprecation(JsonElement entry)
    {
        if (!entry.TryGetProperty("deprecation", out var deprecation)) return null;
        return new(deprecation.TryGetProperty("alternatePackage", out var other) ? Text(other, "id") : null);
    }

    private static string Text(JsonElement element, string name) =>
        element.GetProperty(name).GetString() ?? throw new FormatException($"'{name}' is empty.");

    private static NuGetVersion Version(JsonElement element, string name) => NuGetVersion.Parse(Text(element, name));

    /// <summary>Turns every way an online check can go wrong into one kind of error.</summary>
    private static async Task<T> GuardAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (TaskCanceledException e)
        {
            throw new HttpRequestException("NuGet took too long to answer.", e);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        {
            throw new HttpRequestException("NuGet sent an answer in an unexpected format.", e);
        }
    }

    private async Task<JsonDocument> GetRequiredAsync(string url) =>
        await GetAsync(url) ?? throw new HttpRequestException("Part of NuGet's data is missing.");

    /// <returns>Null if the address doesn't exist.</returns>
    private async Task<JsonDocument?> GetAsync(string url)
    {
        // Later addresses come from earlier responses, so make sure they still point to NuGet.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "api.nuget.org")
        {
            throw new HttpRequestException("NuGet returned an unexpected address.");
        }

        using var response = await _http.GetAsync(uri);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
    }

    [GeneratedRegex(@"^\w+([.-]\w+)*$")]
    private static partial Regex PackageId();
}
