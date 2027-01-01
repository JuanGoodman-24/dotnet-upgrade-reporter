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
    public async Task<IReadOnlyDictionary<string, List<Advisory>>> GetAdvisoriesAsync()
    {
        var advisories = new Dictionary<string, List<Advisory>>(StringComparer.OrdinalIgnoreCase);
        using var index = await GetAsync(VulnerabilityIndex) ?? throw new HttpRequestException("NuGet's vulnerability list is missing.");
        foreach (var page in index.RootElement.EnumerateArray())
        {
            using var content = await GetAsync(page.GetProperty("@id").GetString()!)
                ?? throw new HttpRequestException("Part of NuGet's vulnerability list is missing.");
            foreach (var package in content.RootElement.EnumerateObject())
            {
                if (!advisories.TryGetValue(package.Name, out var list)) advisories[package.Name] = list = [];
                list.AddRange(package.Value.EnumerateArray().Select(a => new Advisory(
                    a.GetProperty("url").GetString()!,
                    a.GetProperty("severity").GetInt32(),
                    VersionRange.Parse(a.GetProperty("versions").GetString()!))));
            }
        }
        return advisories.Count > 0 ? advisories : throw new HttpRequestException("NuGet's vulnerability list is empty.");
    }

    /// <summary>Looks up each package by name. Packages that aren't on nuget.org are left out of the result.</summary>
    public async Task<IReadOnlyDictionary<(string Id, NuGetVersion Version), Deprecation?>> GetDeprecationsAsync(
        IEnumerable<(string Id, NuGetVersion Version)> packages)
    {
        var results = new Dictionary<(string, NuGetVersion), Deprecation?>();
        var byId = packages.Where(p => PackageId().IsMatch(p.Id)).GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase);
        await Parallel.ForEachAsync(byId, new ParallelOptions { MaxDegreeOfParallelism = ParallelRequests }, async (group, _) =>
        {
            using var index = await GetAsync($"{PackageIndex}{group.Key.ToLowerInvariant()}/index.json");
            if (index is null) return;
            foreach (var package in group.Distinct())
            {
                var (found, deprecation) = await FindAsync(index.RootElement, package.Version);
                if (!found) continue;
                lock (results) results[package] = deprecation;
            }
        });
        return results;
    }

    private async Task<(bool Found, Deprecation?)> FindAsync(JsonElement index, NuGetVersion version)
    {
        foreach (var page in index.GetProperty("items").EnumerateArray())
        {
            if (version < NuGetVersion.Parse(page.GetProperty("lower").GetString()!) ||
                version > NuGetVersion.Parse(page.GetProperty("upper").GetString()!)) continue;

            // Packages with many versions list them in separate files.
            var separate = page.TryGetProperty("items", out var items) ? null : await GetAsync(page.GetProperty("@id").GetString()!);
            using (separate)
            {
                if (separate is not null) items = separate.RootElement.GetProperty("items");
                if (items.ValueKind != JsonValueKind.Array) continue;
                foreach (var entry in items.EnumerateArray().Select(i => i.GetProperty("catalogEntry")))
                {
                    if (NuGetVersion.Parse(entry.GetProperty("version").GetString()!) != version) continue;
                    if (!entry.TryGetProperty("deprecation", out var deprecation)) return (true, null);
                    var replacement = deprecation.TryGetProperty("alternatePackage", out var other) ? other.GetProperty("id").GetString() : null;
                    return (true, new(replacement));
                }
            }
        }
        return (false, null);
    }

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
