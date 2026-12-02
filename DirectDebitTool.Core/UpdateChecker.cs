using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DirectDebitTool.Core;

/// <summary>A newer release found on GitHub.</summary>
public sealed record UpdateInfo(Version Version, string Tag, string Name, string Notes, string PageUrl);

/// <summary>
/// Notify-only update check: asks GitHub for the latest published release of the app's repository and
/// reports it if it's newer. Nothing is downloaded or installed, and nothing about the user is sent.
/// </summary>
public static partial class UpdateChecker
{
    /// <summary>Minimum gap between automatic checks.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(20);

    [GeneratedRegex(@"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$")]
    private static partial Regex RepoPattern();

    public static bool IsValidRepo(string? repo) => !string.IsNullOrWhiteSpace(repo) && RepoPattern().IsMatch(repo);

    public static string ReleasesPage(string repo) => $"https://github.com/{repo}/releases/latest";

    public static bool IsDue(DateTime? lastCheckUtc, DateTime nowUtc) =>
        lastCheckUtc == null || nowUtc - lastCheckUtc.Value >= CheckInterval || lastCheckUtc.Value > nowUtc;

    /// <summary>"v1.2" / "1.2.3" / "v1.2.3-beta" → 1.2.0 / 1.2.3 / 1.2.3. Null if it isn't a version.</summary>
    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var t = tag.Trim().TrimStart('v', 'V');
        var cut = t.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) t = t[..cut];
        return Version.TryParse(t, out var v) ? Normalize(v) : null;
    }

    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>Reads GitHub's "latest release" JSON. Returns the release only if it's newer than <paramref name="current"/>.</summary>
    public static UpdateInfo? ParseLatestRelease(string json, string repo, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;

        var tag = Str(root, "tag_name");
        var version = ParseVersion(tag);
        if (version == null || version <= Normalize(current)) return null;

        // Only ever open a page on this repository's releases, whatever the response says.
        var page = Str(root, "html_url");
        if (!page.StartsWith($"https://github.com/{repo}/releases/", StringComparison.OrdinalIgnoreCase)) page = ReleasesPage(repo);

        var notes = Str(root, "body").Trim();
        if (notes.Length > 1500) notes = notes[..1500] + "…";
        var name = Str(root, "name");
        return new UpdateInfo(version, tag, string.IsNullOrWhiteSpace(name) ? tag : name.Trim(), notes, page);
    }

    /// <summary>
    /// Asks GitHub for the latest release. Returns null when already up to date (or nothing has been released yet).
    /// Throws on network errors, so a manual check can report them; automatic checks should ignore failures.
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync(HttpClient http, string repo, Version current, CancellationToken ct = default)
    {
        if (!IsValidRepo(repo)) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
        request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        // A generic product name only — no user, machine or business details.
        request.Headers.TryAddWithoutValidation("User-Agent", $"XeroDirectDebitAbaTool/{Normalize(current)}");

        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null; // no releases published yet
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseLatestRelease(json, repo, current);
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
}
