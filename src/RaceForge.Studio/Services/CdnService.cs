using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed class CdnService
{
    public static readonly string[] Products =
    [
        "wow",
        "wow_classic",
        "wow_classic_era",
        "wowt",
        "wow_classic_wotlk"
    ];

    private readonly LogService _log;
    private readonly DatabaseService _database;
    private readonly HttpClient _http;

    public CdnService(LogService log, DatabaseService database, HttpMessageHandler? handler = null)
    {
        _log = log;
        _database = database;
        _http = handler is null
            ? new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.None })
            : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromMinutes(2);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("RaceForgeStudio");
    }

    public async Task<(IReadOnlyList<CdnBuild> Builds, string Report)> LoadBuildsAsync()
    {
        var builds = new List<CdnBuild>();
        var lines = new List<string>();
        foreach (var product in Products)
        {
            var versionUrl = $"https://us.version.battle.net/{product}/versions";
            var cdnUrl = $"https://us.version.battle.net/{product}/cdns";
            try
            {
                var versions = await GetTextAsync(versionUrl);
                var cdns = await GetTextAsync(cdnUrl);
                var versionRows = ParseTable(versions, versionUrl);
                var cdnRows = ParseTable(cdns, cdnUrl);
                var hostsByRegion = new Dictionary<string, (string Path, string[] Hosts)>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in cdnRows)
                {
                    if (!row.TryGetValue("Name", out var name) || string.IsNullOrWhiteSpace(name))
                        continue;
                    row.TryGetValue("Path", out var path);
                    row.TryGetValue("Hosts", out var hosts);
                    if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(hosts))
                    {
                        lines.Add($"{product} region {name}: cdns row has no path or hosts.");
                        continue;
                    }
                    hostsByRegion[name] = (path, hosts.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                }
                var added = 0;
                foreach (var row in versionRows)
                {
                    row.TryGetValue("Region", out var region);
                    row.TryGetValue("BuildConfig", out var buildConfig);
                    row.TryGetValue("CDNConfig", out var cdnConfig);
                    row.TryGetValue("BuildId", out var buildId);
                    row.TryGetValue("VersionsName", out var versionName);
                    if (string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(buildConfig) || string.IsNullOrWhiteSpace(versionName))
                    {
                        lines.Add($"{product}: a versions row is missing Region, BuildConfig, or VersionsName.");
                        continue;
                    }
                    if (!hostsByRegion.TryGetValue(region, out var cdn))
                    {
                        lines.Add($"{product} {region}: versions row has no matching cdns hosts.");
                        continue;
                    }
                    builds.Add(new CdnBuild
                    {
                        Product = product,
                        Region = region,
                        BuildConfig = buildConfig.ToLowerInvariant(),
                        CdnConfig = (cdnConfig ?? "").ToLowerInvariant(),
                        BuildId = buildId ?? "",
                        VersionName = versionName,
                        CdnPath = cdn.Path,
                        Hosts = cdn.Hosts
                    });
                    added++;
                }
                lines.Add($"{product}: {added} build row(s) from {versionUrl}.");
            }
            catch (Exception ex)
            {
                lines.Add($"{product}: {ex.Message}");
            }
        }
        var report = string.Join(Environment.NewLine, lines);
        _log.Info("CDN builds: " + report.Replace(Environment.NewLine, " | "));
        return (builds, report);
    }

    public async Task<(bool Ok, string Message, CdnObjectRecord? Row)> LookupAsync(CdnBuild build, string keyText)
    {
        var key = keyText.Trim().ToLowerInvariant();
        if (key.Length != 32 || key.Any(ch => !Uri.IsHexDigit(ch)))
        {
            var message = $"Unsupported lookup '{keyText.Trim()}'. Enter a 32-character hex encoding key from a loaded build. This does not search FileDataIDs or NPC names.";
            _log.Warn(message);
            return (false, message, null);
        }

        Directory.CreateDirectory(AppPaths.CdnCache);
        var cacheFile = Path.Combine(AppPaths.CdnCache, key);
        if (File.Exists(cacheFile))
        {
            var existingHash = Md5File(cacheFile);
            if (existingHash == key)
            {
                var length = new FileInfo(cacheFile).Length;
                var cached = Record(build, key, cacheFile, length, null, "cache", "already in the local cache");
                _database.UpsertCdnObject(cached);
                var message = $"Already downloaded. MD5 matches the key. {length} bytes at {cacheFile}.";
                _log.Info(message);
                return (true, message, cached);
            }
            var mismatch = $"A file is already at {cacheFile}, but its MD5 {existingHash} does not equal {key}. It was not replaced.";
            _log.Error(mismatch);
            return (false, mismatch, null);
        }

        var preferConfig = key == build.BuildConfig || key == build.CdnConfig;
        var candidates = CandidateUris(build.CdnPath, build.Hosts, key, preferConfig);
        var partial = cacheFile + ".partial";
        var sidecar = partial + ".url";
        string? resumeUrl = File.Exists(partial) && File.Exists(sidecar) ? File.ReadAllText(sidecar).Trim() : null;
        if (File.Exists(partial) && string.IsNullOrWhiteSpace(resumeUrl))
        {
            var message = $"A partial file exists at {partial}, but its source URL was not recorded, so it was not resumed.";
            _log.Warn(message);
            return (false, message, null);
        }

        var errors = new List<string>();
        var ordered = candidates.ToList();
        if (!string.IsNullOrWhiteSpace(resumeUrl))
        {
            ordered.RemoveAll(uri => uri.ToString() == resumeUrl);
            ordered.Insert(0, new Uri(resumeUrl));
        }

        foreach (var uri in ordered)
        {
            try
            {
                var outcome = await DownloadAsync(uri, key, cacheFile, partial, sidecar, resumeUrl);
                if (!outcome.Ok)
                {
                    errors.Add(outcome.Message);
                    if (outcome.Stop)
                        break;
                    continue;
                }
                var row = Record(build, key, cacheFile, outcome.ByteSize, outcome.ContentLength, outcome.Bucket, uri.ToString());
                _database.UpsertCdnObject(row);
                var sizeNote = outcome.ContentLength is null
                    ? "The response did not include Content-Length. MD5 matches the key."
                    : $"Content-Length {outcome.ContentLength} matches the file. MD5 matches the key.";
                var message = $"Downloaded {outcome.ByteSize} bytes from {uri}. {sizeNote} Cached at {cacheFile}. The object was not decoded.";
                _log.Info(message);
                return (true, message, row);
            }
            catch (Exception ex)
            {
                errors.Add($"{uri}: {ex.Message}");
            }
        }

        var failure = errors.Count == 0
            ? "No CDN host was available for this build."
            : string.Join(Environment.NewLine, errors);
        _log.Error(failure);
        return (false, failure, null);
    }

    public static IReadOnlyList<Uri> CandidateUris(string cdnPath, IReadOnlyList<string> hosts, string key, bool configFirst)
    {
        var buckets = configFirst ? new[] { "config", "data" } : new[] { "data", "config" };
        var schemes = new[] { "https", "http" };
        var list = new List<Uri>();
        foreach (var host in hosts)
        {
            foreach (var scheme in schemes)
            {
                foreach (var bucket in buckets)
                {
                    list.Add(new Uri($"{scheme}://{host}/{cdnPath.Trim('/')}/{bucket}/{key[..2]}/{key[2..4]}/{key}"));
                }
            }
        }
        return list;
    }

    private async Task<string> GetTextAsync(string url)
    {
        using var response = await _http.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"{(int)response.StatusCode} {response.ReasonPhrase} from {url}. {Trim(body)}");
        return body;
    }

    private static List<Dictionary<string, string>> ParseTable(string text, string url)
    {
        var rows = new List<Dictionary<string, string>>();
        string[]? header = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim('\r', ' ', '\t');
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            var cells = line.Split('|');
            if (header is null)
            {
                if (!line.Contains('!', StringComparison.Ordinal))
                    throw new InvalidOperationException($"Unexpected NGDP header from {url}: {Trim(line)}");
                header = cells.Select(cell => cell.Split('!')[0]).ToArray();
                continue;
            }
            if (cells.Length != header.Length)
                throw new InvalidOperationException($"A row from {url} has {cells.Length} columns; the header has {header.Length}.");
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < header.Length; i++)
                row[header[i]] = cells[i];
            rows.Add(row);
        }
        if (header is null)
            throw new InvalidOperationException($"No NGDP table in {url}. {Trim(text)}");
        return rows;
    }

    private async Task<DownloadOutcome> DownloadAsync(Uri uri, string key, string cacheFile, string partial, string sidecar, string? resumeUrl)
    {
        var bucket = uri.AbsolutePath.Contains("/config/", StringComparison.OrdinalIgnoreCase) ? "config" : "data";
        var resume = resumeUrl == uri.ToString() && File.Exists(partial);
        var start = resume ? new FileInfo(partial).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (resume)
            request.Headers.Range = new RangeHeaderValue(start, null);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return DownloadOutcome.Fail($"{(int)response.StatusCode} {response.ReasonPhrase} from {uri}.", stop: false);
        if (!response.IsSuccessStatusCode)
            return DownloadOutcome.Fail($"{(int)response.StatusCode} {response.ReasonPhrase} from {uri}.", stop: false);

        if (resume && response.StatusCode == HttpStatusCode.OK)
        {
            start = 0;
            resume = false;
        }
        if (resume && response.StatusCode != HttpStatusCode.PartialContent)
            return DownloadOutcome.Fail($"Resume against {uri} returned {(int)response.StatusCode} instead of 206. The partial file was left in place.", stop: true);

        long? declaredTotal = null;
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.HasLength != true || range.Length is null)
                return DownloadOutcome.Fail($"206 from {uri} did not include a total size, so the partial file was not changed.", stop: true);
            declaredTotal = range.Length;
            if (range.From != start)
                return DownloadOutcome.Fail($"206 from {uri} starts at byte {range.From}, not {start}.", stop: true);
        }
        else if (response.Content.Headers.ContentLength is long contentLength)
        {
            declaredTotal = contentLength;
        }

        Directory.CreateDirectory(AppPaths.CdnCache);
        File.WriteAllText(sidecar, uri.ToString());
        await using (var input = await response.Content.ReadAsStreamAsync())
        await using (var output = new FileStream(partial, resume ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await input.CopyToAsync(output);
        }

        var size = new FileInfo(partial).Length;
        if (declaredTotal is long expected && size != expected)
        {
            return DownloadOutcome.Fail($"Size mismatch from {uri}. The response declared {expected} bytes and the file is {size}. The partial file was kept.", stop: true);
        }

        var hash = Md5File(partial);
        if (hash != key)
        {
            var rejected = cacheFile + ".rejected";
            if (File.Exists(rejected))
                File.Delete(rejected);
            File.Move(partial, rejected);
            if (File.Exists(sidecar))
                File.Delete(sidecar);
            return DownloadOutcome.Fail($"Downloaded {size} bytes from {uri}, but MD5 {hash} does not equal {key}. Encoding keys are the MD5 of the CDN object. The file was saved as {rejected} and was not indexed.", stop: true);
        }

        if (File.Exists(cacheFile))
            File.Delete(cacheFile);
        File.Move(partial, cacheFile);
        if (File.Exists(sidecar))
            File.Delete(sidecar);
        return DownloadOutcome.Success(size, declaredTotal, bucket);
    }

    private static CdnObjectRecord Record(CdnBuild build, string key, string path, long size, long? contentLength, string bucket, string url) => new()
    {
        EncodingKey = key,
        Product = build.Product,
        Region = build.Region,
        BuildId = build.BuildId,
        VersionName = build.VersionName,
        CachePath = path,
        ByteSize = size,
        ContentLength = contentLength,
        Bucket = bucket,
        SourceUrl = url,
        Status = File.Exists(path) ? AssetStatus.Downloaded : AssetStatus.Missing
    };

    private static string Md5File(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(MD5.HashData(stream)).ToLowerInvariant();
    }

    private static string Trim(string value)
    {
        var flat = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return flat.Length <= 180 ? flat : flat[..180];
    }

    private readonly record struct DownloadOutcome(bool Ok, bool Stop, string Message, long ByteSize, long? ContentLength, string Bucket)
    {
        public static DownloadOutcome Fail(string message, bool stop) => new(false, stop, message, 0, null, "");
        public static DownloadOutcome Success(long size, long? contentLength, string bucket) => new(true, true, "", size, contentLength, bucket);
    }
}
