using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Web;

namespace S1MM.Core;

/// <summary>A parsed nxm:// link, as produced by Nexus "Mod Manager Download" buttons.</summary>
public sealed record NxmLink(string Game, int ModId, int FileId, string? Key, long? Expires, string? UserId)
{
    public static bool TryParse(string? uri, out NxmLink? link)
    {
        link = null;
        if (string.IsNullOrWhiteSpace(uri)) return false;
        if (!Uri.TryCreate(uri.Trim(), UriKind.Absolute, out var u)) return false;
        if (!u.Scheme.Equals("nxm", StringComparison.OrdinalIgnoreCase)) return false;
        var segs = u.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        // host = game, path = mods/{id}/files/{fid}
        if (segs.Length < 4 || !segs[0].Equals("mods", StringComparison.OrdinalIgnoreCase) ||
            !segs[2].Equals("files", StringComparison.OrdinalIgnoreCase)) return false;
        if (!int.TryParse(segs[1], out var modId) || !int.TryParse(segs[3], out var fileId)) return false;
        var q = HttpUtility.ParseQueryString(u.Query);
        long? exp = long.TryParse(q["expires"], out var e) ? e : null;
        link = new NxmLink(u.Host, modId, fileId, q["key"], exp, q["user_id"]);
        return true;
    }

    public bool IsExpired(DateTimeOffset now) => Expires is long e && DateTimeOffset.FromUnixTimeSeconds(e) < now;
}

public static class NexusLinks
{
    private static readonly Regex ModUrl = new(@"nexusmods\.com/(?:games/)?(?<game>[a-z0-9_]+)/mods/(?<id>\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static int? TryParseModId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var m = ModUrl.Match(url);
        return m.Success && int.TryParse(m.Groups["id"].Value, out var id) ? id : null;
    }

    public static string ModPage(int modId) => $"https://www.nexusmods.com/{GameConstants.NexusDomain}/mods/{modId}";
    public static string FilesPage(int modId) => ModPage(modId) + "?tab=files";
}

public sealed class NexusUser
{
    [JsonPropertyName("user_id")] public long UserId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("is_premium")] public bool IsPremium { get; set; }
    [JsonPropertyName("is_supporter")] public bool IsSupporter { get; set; }
}

public sealed class NexusMod
{
    [JsonPropertyName("mod_id")] public int ModId { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("summary")] public string? Summary { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("author")] public string? Author { get; set; }
    [JsonPropertyName("picture_url")] public string? PictureUrl { get; set; }
    [JsonPropertyName("endorsement_count")] public int EndorsementCount { get; set; }
    [JsonPropertyName("mod_downloads")] public long Downloads { get; set; }
    [JsonPropertyName("updated_timestamp")] public long UpdatedTimestamp { get; set; }
    [JsonPropertyName("available")] public bool Available { get; set; } = true;
    [JsonPropertyName("contains_adult_content")] public bool Adult { get; set; }
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"Mod {ModId}" : WebUtility.HtmlDecode(Name);
    public string DisplaySummary => WebUtility.HtmlDecode(Summary ?? "").Replace("<br />", " ");
    public DateTime Updated => DateTimeOffset.FromUnixTimeSeconds(UpdatedTimestamp).LocalDateTime;
}

public sealed class NexusFile
{
    [JsonPropertyName("file_id")] public int FileId { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("category_name")] public string? Category { get; set; }
    [JsonPropertyName("file_name")] public string? FileName { get; set; }
    [JsonPropertyName("size_kb")] public long SizeKb { get; set; }
    [JsonPropertyName("is_primary")] public bool IsPrimary { get; set; }
    [JsonPropertyName("uploaded_timestamp")] public long UploadedTimestamp { get; set; }
}

internal sealed class NexusFilesResponse
{
    [JsonPropertyName("files")] public List<NexusFile> Files { get; set; } = new();
}

public sealed class NexusDownloadLink
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("short_name")] public string? ShortName { get; set; }
    [JsonPropertyName("URI")] public string? Uri { get; set; }
}

public sealed class NexusApiException : Exception
{
    public HttpStatusCode Status { get; }
    public NexusApiException(HttpStatusCode status, string message) : base(message) => Status = status;
}

/// <summary>Thin client for the public Nexus Mods v1 REST API.</summary>
public sealed class NexusClient : IDisposable
{
    public const string BaseUrl = "https://api.nexusmods.com/v1/";
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    public string? ApiKey { get; set; }
    public int? HourlyRemaining { get; private set; }
    public int? DailyRemaining { get; private set; }

    public NexusClient(string? apiKey, HttpClient? http = null, string appVersion = "1.0.0")
    {
        ApiKey = apiKey;
        _ownsHttp = http == null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        if (_http.BaseAddress == null) _http.BaseAddress = new Uri(BaseUrl);
        _http.DefaultRequestHeaders.UserAgent.Clear();
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("S1ModManager", appVersion));
        _http.DefaultRequestHeaders.Remove("Application-Name");
        _http.DefaultRequestHeaders.Remove("Application-Version");
        _http.DefaultRequestHeaders.Add("Application-Name", "S1ModManager");
        _http.DefaultRequestHeaders.Add("Application-Version", appVersion);
    }

    public bool HasKey => !string.IsNullOrWhiteSpace(ApiKey);

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        if (!HasKey) throw new NexusApiException(HttpStatusCode.Unauthorized, "No Nexus API key set. Add one in Settings.");
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Add("apikey", ApiKey);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.Headers.TryGetValues("X-RL-Hourly-Remaining", out var h) && int.TryParse(h.FirstOrDefault(), out var hv)) HourlyRemaining = hv;
        if (resp.Headers.TryGetValues("X-RL-Daily-Remaining", out var d) && int.TryParse(d.FirstOrDefault(), out var dv)) DailyRemaining = dv;
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            string msg = body;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    (doc.RootElement.TryGetProperty("message", out var m) || doc.RootElement.TryGetProperty("error", out m)))
                    msg = m.GetString() ?? body;
            }
            catch (JsonException) { }
            throw new NexusApiException(resp.StatusCode, $"Nexus API {(int)resp.StatusCode}: {msg}");
        }
        return JsonSerializer.Deserialize<T>(body) ?? throw new NexusApiException(resp.StatusCode, "Empty response from Nexus");
    }

    public Task<NexusUser> ValidateAsync(CancellationToken ct = default) => GetAsync<NexusUser>("users/validate.json", ct);

    public Task<NexusMod> GetModAsync(int modId, CancellationToken ct = default) =>
        GetAsync<NexusMod>($"games/{GameConstants.NexusDomain}/mods/{modId}.json", ct);

    public async Task<List<NexusFile>> GetFilesAsync(int modId, CancellationToken ct = default) =>
        (await GetAsync<NexusFilesResponse>($"games/{GameConstants.NexusDomain}/mods/{modId}/files.json", ct).ConfigureAwait(false)).Files;

    public Task<List<NexusMod>> GetListAsync(string kind, CancellationToken ct = default) =>
        GetAsync<List<NexusMod>>($"games/{GameConstants.NexusDomain}/mods/{kind}.json", ct); // latest_added | latest_updated | trending

    /// <summary>Gets CDN links. Free accounts need the key/expires from an nxm link; premium accounts don't.</summary>
    public Task<List<NexusDownloadLink>> GetDownloadLinksAsync(int modId, int fileId, string? key = null, long? expires = null, CancellationToken ct = default)
    {
        var path = $"games/{GameConstants.NexusDomain}/mods/{modId}/files/{fileId}/download_link.json";
        if (!string.IsNullOrEmpty(key) && expires != null)
            path += $"?key={Uri.EscapeDataString(key)}&expires={expires}";
        return GetAsync<List<NexusDownloadLink>>(path, ct);
    }

    /// <summary>Streams a file to disk, reporting progress 0..1. Returns the saved path.</summary>
    public async Task<string> DownloadAsync(string url, string destDir, string? fileNameHint, IProgress<double>? progress, CancellationToken ct = default)
    {
        Directory.CreateDirectory(destDir);
        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var name = fileNameHint ?? resp.Content.Headers.ContentDisposition?.FileNameStar?.Trim('"')
                   ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                   ?? Path.GetFileName(new Uri(url).LocalPath);
        name = SafeFileName(Uri.UnescapeDataString(name));
        var dest = Path.Combine(destDir, name);
        var total = resp.Content.Headers.ContentLength;
        var tmp = dest + ".part";
        try
        {
            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = File.Create(tmp);
            var buf = new byte[81920];
            long read = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                read += n;
                if (total > 0) progress?.Report((double)read / total.Value);
            }
        }
        catch
        {
            // don't leave half-written .part files behind on cancel / network failure
            try { File.Delete(tmp); } catch { }
            throw;
        }
        File.Move(tmp, dest, overwrite: true);
        progress?.Report(1);
        return dest;
    }

    public static string SafeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(name) ? "download.zip" : name;
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
