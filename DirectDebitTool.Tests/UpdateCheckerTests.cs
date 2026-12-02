using System.Net;
using DirectDebitTool.Core;

namespace DirectDebitTool.Tests;

public class UpdateCheckerTests
{
    private const string Repo = "example-owner/example-repo";
    private static readonly Version Current = new(1, 0, 0);

    private static string Release(string tag, bool prerelease = false, string url = "https://github.com/example-owner/example-repo/releases/tag/v1.2.0") => $$"""
        { "tag_name": "{{tag}}", "name": "Version {{tag}}", "body": "Fixes and improvements.",
          "html_url": "{{url}}", "draft": false, "prerelease": {{(prerelease ? "true" : "false")}} }
        """;

    [Theory]
    [InlineData("v1.2.0", 1, 2, 0)]
    [InlineData("1.2", 1, 2, 0)]
    [InlineData("V2.0.1", 2, 0, 1)]
    [InlineData("v1.3.0-beta.1", 1, 3, 0)]
    public void Parses_release_tags(string tag, int major, int minor, int build) =>
        Assert.Equal(new Version(major, minor, build), UpdateChecker.ParseVersion(tag));

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData(null)]
    public void Rejects_non_version_tags(string? tag) => Assert.Null(UpdateChecker.ParseVersion(tag));

    [Fact]
    public void Reports_a_newer_release()
    {
        var u = UpdateChecker.ParseLatestRelease(Release("v1.2.0"), Repo, Current);
        Assert.NotNull(u);
        Assert.Equal(new Version(1, 2, 0), u.Version);
        Assert.Equal("https://github.com/example-owner/example-repo/releases/tag/v1.2.0", u.PageUrl);
        Assert.Equal("Fixes and improvements.", u.Notes);
    }

    [Theory]
    [InlineData("v1.0.0")]
    [InlineData("v0.9.0")]
    [InlineData("1.0")]
    public void Ignores_same_or_older_releases(string tag) =>
        Assert.Null(UpdateChecker.ParseLatestRelease(Release(tag), Repo, Current));

    [Fact]
    public void Ignores_prereleases() =>
        Assert.Null(UpdateChecker.ParseLatestRelease(Release("v2.0.0", prerelease: true), Repo, Current));

    [Fact]
    public void Never_links_outside_the_repository()
    {
        var u = UpdateChecker.ParseLatestRelease(Release("v1.2.0", url: "https://evil.example.com/download"), Repo, Current);
        Assert.Equal("https://github.com/example-owner/example-repo/releases/latest", u!.PageUrl);
    }

    [Fact]
    public void Checks_at_most_about_once_a_day()
    {
        var now = new DateTime(2026, 12, 2, 9, 0, 0, DateTimeKind.Utc);
        Assert.True(UpdateChecker.IsDue(null, now));
        Assert.False(UpdateChecker.IsDue(now.AddHours(-2), now));
        Assert.True(UpdateChecker.IsDue(now.AddDays(-1), now));
        Assert.True(UpdateChecker.IsDue(now.AddDays(3), now)); // clock went backwards
    }

    [Theory]
    [InlineData("owner/repo", true)]
    [InlineData("my-name/xero-direct-debit-aba-tool", true)]
    [InlineData("", false)]
    [InlineData("owner", false)]
    [InlineData("owner/repo/../x", false)]
    [InlineData("https://github.com/owner/repo", false)]
    public void Validates_repository_names(string repo, bool ok) => Assert.Equal(ok, UpdateChecker.IsValidRepo(repo));

    [Fact]
    public async Task Asks_github_for_the_latest_release_with_a_generic_user_agent()
    {
        HttpRequestMessage? seen = null;
        using var http = new HttpClient(new FakeHandler(req =>
        {
            seen = req;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Release("v1.2.0")) };
        }));

        var u = await UpdateChecker.CheckAsync(http, Repo, Current, TestContext.Current.CancellationToken);

        Assert.Equal(new Version(1, 2, 0), u?.Version);
        Assert.Equal("https://api.github.com/repos/example-owner/example-repo/releases/latest", seen!.RequestUri!.ToString());
        Assert.Equal("XeroDirectDebitAbaTool/1.0.0", string.Join(" ", seen.Headers.UserAgent));
    }

    [Fact]
    public async Task No_releases_yet_means_up_to_date()
    {
        using var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.Null(await UpdateChecker.CheckAsync(http, Repo, Current, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Server_errors_are_reported()
    {
        using var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        await Assert.ThrowsAsync<HttpRequestException>(() => UpdateChecker.CheckAsync(http, Repo, Current, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("https://go.xero.com/Reports/report2.aspx?reportId=abc", true)]
    [InlineData("https://reporting.xero.com/!abc/v1/Run/123", true)]
    [InlineData("http://go.xero.com/", false)]
    [InlineData("https://xero.com.evil.example/", false)]
    [InlineData("file:///C:/Windows/notepad.exe", false)]
    [InlineData("notepad.exe", false)]
    public void Only_https_xero_links_are_accepted(string url, bool ok) => Assert.Equal(ok, AppSettings.IsValidXeroUrl(url));

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request));
    }
}
