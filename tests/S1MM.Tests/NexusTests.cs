using System.Net;
using System.Net.Http.Headers;
using System.Text;
using S1MM.Core;

namespace S1MM.Tests;

public class NxmLinkTests
{
    [Fact]
    public void Parses_valid_link()
    {
        Assert.True(NxmLink.TryParse("nxm://schedule1/mods/123/files/456?key=abc&expires=1700000000&user_id=9", out var l));
        Assert.NotNull(l);
        Assert.Equal("schedule1", l!.Game);
        Assert.Equal(123, l.ModId);
        Assert.Equal(456, l.FileId);
        Assert.Equal("abc", l.Key);
        Assert.Equal(1700000000L, l.Expires);
        Assert.Equal("9", l.UserId);
    }

    [Fact]
    public void Parses_link_without_query()
    {
        Assert.True(NxmLink.TryParse("  NXM://Schedule1/mods/1/files/2  ", out var l));
        Assert.Equal(1, l!.ModId);
        Assert.Equal(2, l.FileId);
        Assert.Null(l.Key);
        Assert.Null(l.Expires);
        Assert.Null(l.UserId);
        Assert.False(l.IsExpired(DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a uri")]
    [InlineData("https://schedule1/mods/123/files/456")]
    [InlineData("nxm://schedule1/mods/abc/files/456")]
    [InlineData("nxm://schedule1/mods/123/files/xyz")]
    [InlineData("nxm://schedule1/mods/123")]
    [InlineData("nxm://schedule1/mods/123/files")]
    [InlineData("nxm://schedule1/collections/123/files/456")]
    [InlineData("nxm://schedule1/mods/123/revisions/456")]
    [InlineData("nxm://schedule1/mods/99999999999/files/1")]
    public void Rejects_invalid_links(string? uri)
    {
        Assert.False(NxmLink.TryParse(uri, out var l));
        Assert.Null(l);
    }

    [Fact]
    public void IsExpired()
    {
        NxmLink.TryParse("nxm://schedule1/mods/1/files/2?key=k&expires=1700000000", out var l);
        Assert.True(l!.IsExpired(DateTimeOffset.FromUnixTimeSeconds(1700000001)));
        Assert.False(l.IsExpired(DateTimeOffset.FromUnixTimeSeconds(1699999999)));
        Assert.True(l.IsExpired(DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("https://www.nexusmods.com/schedule1/mods/42", 42)]
    [InlineData("https://www.nexusmods.com/games/schedule1/mods/42?tab=files", 42)]
    [InlineData("http://nexusmods.com/schedule1/mods/7/", 7)]
    [InlineData("https://www.nexusmods.com/schedule1", null)]
    [InlineData("https://example.com/mods/42", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TryParseModId(string? url, int? expected) => Assert.Equal(expected, NexusLinks.TryParseModId(url));

    [Fact]
    public void ModPage_round_trips()
    {
        Assert.Equal("https://www.nexusmods.com/schedule1/mods/42", NexusLinks.ModPage(42));
        Assert.Equal(42, NexusLinks.TryParseModId(NexusLinks.FilesPage(42)));
    }
}

internal sealed class FakeHandler : HttpMessageHandler
{
    public sealed record Seen(HttpMethod Method, Uri Uri, string? ApiKey, string? Accept, string? UserAgent, string? AppName);
    public List<Seen> Requests { get; } = new();
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        string? H(string n) => request.Headers.TryGetValues(n, out var v) ? string.Join(",", v) : null;
        Requests.Add(new Seen(request.Method, request.RequestUri!, H("apikey"), H("Accept"), H("User-Agent"), H("Application-Name")));
        var resp = _respond(request);
        resp.RequestMessage = request;
        return Task.FromResult(resp);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

internal sealed class SyncProgress : IProgress<double>
{
    public List<double> Values { get; } = new();
    public void Report(double value) => Values.Add(value);
}

public class NexusClientTests : IDisposable
{
    private readonly TempDir _tmp = new();
    public void Dispose() => _tmp.Dispose();

    private static (NexusClient client, FakeHandler handler) Make(Func<HttpRequestMessage, HttpResponseMessage> respond, string? key = "SECRET")
    {
        var h = new FakeHandler(respond);
        return (new NexusClient(key, new HttpClient(h), "1.2.3"), h);
    }

    [Fact]
    public async Task Validate_sends_headers_and_parses_user()
    {
        var (c, h) = Make(_ =>
        {
            var r = FakeHandler.Json("{\"user_id\":9,\"key\":\"x\",\"name\":\"Bob\",\"is_premium\":true,\"is_supporter\":false}");
            r.Headers.Add("X-RL-Hourly-Remaining", "99");
            r.Headers.Add("X-RL-Daily-Remaining", "2499");
            return r;
        });
        var u = await c.ValidateAsync();

        Assert.Equal(9, u.UserId);
        Assert.Equal("Bob", u.Name);
        Assert.True(u.IsPremium);
        Assert.False(u.IsSupporter);
        Assert.Equal(99, c.HourlyRemaining);
        Assert.Equal(2499, c.DailyRemaining);

        var req = Assert.Single(h.Requests);
        Assert.Equal("https://api.nexusmods.com/v1/users/validate.json", req.Uri.ToString());
        Assert.Equal("SECRET", req.ApiKey);
        Assert.Contains("application/json", req.Accept);
        Assert.Contains("S1ModManager", req.UserAgent);
        Assert.Equal("S1ModManager", req.AppName);
    }

    [Fact]
    public async Task GetMod_parses_json()
    {
        var (c, h) = Make(_ => FakeHandler.Json("""
            {"mod_id":42,"name":"Cool &amp; Mod","summary":"line1<br />line2","version":"1.2.0","author":"me",
             "picture_url":"https://x/p.png","endorsement_count":5,"mod_downloads":1000,"updated_timestamp":1700000000,
             "available":true,"contains_adult_content":false,"extra_field":{"ignored":true}}
            """));
        var m = await c.GetModAsync(42);
        Assert.Equal(42, m.ModId);
        Assert.Equal("Cool & Mod", m.DisplayName);
        Assert.Equal("line1 line2", m.DisplaySummary);
        Assert.Equal("1.2.0", m.Version);
        Assert.Equal(1000, m.Downloads);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000).LocalDateTime, m.Updated);
        Assert.Equal("https://api.nexusmods.com/v1/games/schedule1/mods/42.json", h.Requests.Single().Uri.ToString());
    }

    [Fact]
    public async Task GetFiles_parses_json()
    {
        var (c, h) = Make(_ => FakeHandler.Json("""
            {"files":[{"file_id":1,"name":"Main","version":"1.0","category_name":"MAIN","file_name":"x-1-1-0.zip","size_kb":10,"is_primary":true,"uploaded_timestamp":1}],
             "file_updates":[]}
            """));
        var files = await c.GetFilesAsync(42);
        var f = Assert.Single(files);
        Assert.Equal(1, f.FileId);
        Assert.Equal("MAIN", f.Category);
        Assert.Equal("x-1-1-0.zip", f.FileName);
        Assert.True(f.IsPrimary);
        Assert.Equal("https://api.nexusmods.com/v1/games/schedule1/mods/42/files.json", h.Requests.Single().Uri.ToString());
    }

    [Fact]
    public async Task GetDownloadLinks_includes_key_and_expires()
    {
        var (c, h) = Make(_ => FakeHandler.Json("[{\"name\":\"Nexus Global Content Delivery Network\",\"short_name\":\"Nexus CDN\",\"URI\":\"https://cdn.example/x.zip?token=1\"}]"));
        var links = await c.GetDownloadLinksAsync(42, 7, "a b&c", 1700000000);
        var l = Assert.Single(links);
        Assert.Equal("Nexus CDN", l.ShortName);
        Assert.Equal("https://cdn.example/x.zip?token=1", l.Uri);
        var uri = h.Requests.Single().Uri;
        Assert.Equal("/v1/games/schedule1/mods/42/files/7/download_link.json", uri.AbsolutePath);
        Assert.Contains("key=a%20b%26c", uri.Query);
        Assert.Contains("expires=1700000000", uri.Query);
    }

    [Fact]
    public async Task GetDownloadLinks_premium_has_no_query()
    {
        var (c, h) = Make(_ => FakeHandler.Json("[]"));
        Assert.Empty(await c.GetDownloadLinksAsync(42, 7));
        Assert.Equal("", h.Requests.Single().Uri.Query);
    }

    [Fact]
    public async Task Error_401_throws_with_message()
    {
        var (c, _) = Make(_ =>
        {
            var r = FakeHandler.Json("{\"message\":\"Please provide a valid API Key\"}", HttpStatusCode.Unauthorized);
            r.Headers.Add("X-RL-Hourly-Remaining", "5");
            return r;
        });
        var ex = await Assert.ThrowsAsync<NexusApiException>(() => c.ValidateAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, ex.Status);
        Assert.Contains("Please provide a valid API Key", ex.Message);
        Assert.Contains("401", ex.Message);
        Assert.Equal(5, c.HourlyRemaining);
    }

    [Fact]
    public async Task Error_with_non_json_body()
    {
        var (c, _) = Make(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("<html>down</html>") });
        var ex = await Assert.ThrowsAsync<NexusApiException>(() => c.GetModAsync(1));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.Status);
        Assert.Contains("down", ex.Message);
    }

    [Fact]
    public async Task Error_with_error_property()
    {
        var (c, _) = Make(_ => FakeHandler.Json("{\"error\":\"Mod not found\"}", HttpStatusCode.NotFound));
        var ex = await Assert.ThrowsAsync<NexusApiException>(() => c.GetModAsync(1));
        Assert.Contains("Mod not found", ex.Message);
    }

    [Fact]
    public async Task No_key_throws_without_request()
    {
        var (c, h) = Make(_ => FakeHandler.Json("{}"), key: null);
        Assert.False(c.HasKey);
        var ex = await Assert.ThrowsAsync<NexusApiException>(() => c.ValidateAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, ex.Status);
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task DownloadAsync_writes_file_and_reports_progress()
    {
        var data = FakeGame.RandomBytes(300_000, seed: 7);
        var (c, h) = Make(_ =>
        {
            var content = new ByteArrayContent(data);
            content.Headers.ContentLength = data.Length;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        var progress = new SyncProgress();
        var dir = _tmp.Combine("dl");

        var path = await c.DownloadAsync("https://cdn.example/files/My%20Mod-1-0.zip?x=1", dir, null, progress);

        Assert.Equal(Path.Combine(dir, "My Mod-1-0.zip"), path);
        Assert.Equal(data, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".part"));
        Assert.NotEmpty(progress.Values);
        Assert.Equal(1.0, progress.Values[^1]);
        for (int i = 1; i < progress.Values.Count; i++) Assert.True(progress.Values[i] >= progress.Values[i - 1]);
        Assert.All(progress.Values, v => Assert.InRange(v, 0.0, 1.0));
        Assert.Null(h.Requests.Single().ApiKey); // the CDN must not receive the api key
    }

    [Fact]
    public async Task DownloadAsync_uses_content_disposition_and_hint()
    {
        var (c, _) = Make(_ =>
        {
            var content = new ByteArrayContent(new byte[] { 1, 2, 3 });
            content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = "\"From Header.zip\"" };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        var dir = _tmp.Combine("dl");
        var p1 = await c.DownloadAsync("https://cdn.example/x", dir, null, null);
        Assert.Equal("From Header.zip", Path.GetFileName(p1));

        var p2 = await c.DownloadAsync("https://cdn.example/x", dir, @"..\..\evil:name?.zip", null);
        Assert.Equal(Path.GetFullPath(dir), Path.GetDirectoryName(Path.GetFullPath(p2)));
        Assert.True(File.Exists(p2));
    }

    [Fact]
    public async Task DownloadAsync_http_error_throws_and_leaves_nothing()
    {
        var (c, _) = Make(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var dir = _tmp.Combine("dl");
        await Assert.ThrowsAsync<HttpRequestException>(() => c.DownloadAsync("https://cdn.example/x.zip", dir, null, null));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Theory]
    [InlineData("a/b:c?.zip", "a_b_c_.zip")]
    [InlineData("normal.zip", "normal.zip")]
    [InlineData("name.", "name")]
    [InlineData("...", "download.zip")]
    [InlineData("   ", "download.zip")]
    [InlineData("", "download.zip")]
    [InlineData("a<b>c|d\"e*.7z", "a_b_c_d_e_.7z")]
    public void SafeFileName(string input, string expected) => Assert.Equal(expected, NexusClient.SafeFileName(input));
}
