using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Isla;

public sealed record LyricWord(TimeSpan Start, TimeSpan End, string Text);

public sealed record LyricLine(TimeSpan Time, string Text)
{
    public TimeSpan End { get; init; }
    public IReadOnlyList<LyricWord>? Words { get; init; }
    public bool Gap { get; init; }
}

public sealed class LyricsResult
{
    public List<LyricLine> Lines { get; init; } = new();
    public bool Synced { get; init; }
    public bool Instrumental { get; init; }
}

public static class LyricsService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, LyricsResult?> Cache = new();
    private static readonly ConcurrentDictionary<string, (string Title, string Artist, string Album)?> MetaCache = new();
    private static readonly object DiskGate = new();
    private static readonly Regex TimeTag = new(@"\[(\d+):(\d+(?:[.:]\d+)?)\]", RegexOptions.Compiled);
    private static readonly Regex ArtistSplit = new(@"(?:,\s*|\s+&\s+|\s+x\s+|\s+feat\.?\s+|\s+ft\.?\s+|\s+with\s+|\s+vs\.?\s+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CleanTitleBrackets = new(
        @"\s*[\(\[][^\)\]]*(official|oficial|video|audio|lyric|letra|visualizer|remaster|hd|4k|feat\.?|ft\.?|prod\.?|with\s|live|version|versión|explicit|clean)[^\)\]]*[\)\]]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CleanTitleRemaster = new(@"\s+-\s+.*remaster.*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CleanTitlePipe = new(@"\s*\|\s*.*$", RegexOptions.Compiled);
    private static readonly Regex CleanChannelSuffix = new(@"\s*(?:-\s*topic|vevo|official|oficial)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CamelSplit = new(@"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])",
        RegexOptions.Compiled);

    private static HttpClient CreateClient()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        string ver = v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.1.0";
        var c = new HttpClient { BaseAddress = new Uri("https://lrclib.net/"), Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"Isla/{ver}");
        return c;
    }

    public static async Task<LyricsResult?> GetAsync(string title, string artist, string album, double durationSec, CancellationToken ct = default)
    {
        string key = Key(title, artist, album);
        if (Cache.TryGetValue(key, out var cached)) return cached;

        if (DiskRead(key, allowOld: false, out var saved))
        {
            Cache[key] = saved;
            return saved;
        }
        if (!Settings.Current.OnlineLyrics)
            return DiskRead(key, allowOld: true, out var offline) ? offline : null;

        string mainArtist = MainArtist(artist);
        string cleanTitle = CleanTitle(title);
        JsonElement? best = null;
        bool failed = false;

        try
        {
            if (!string.IsNullOrWhiteSpace(album) && durationSec > 0)
            {
                try
                {
                    var exact = await GetJsonAsync($"api/get?track_name={E(cleanTitle)}&artist_name={E(mainArtist)}&album_name={E(album)}&duration={(int)Math.Round(durationSec)}", ct);
                    if (exact is { ValueKind: JsonValueKind.Object } ex && HasLyrics(ex)) best = ex;
                }
                catch (HttpRequestException error) when (error.StatusCode != null)
                {
                    failed = true;
                    Log.Error("Letra: coincidencia exacta", error);
                }
            }

            if ((best == null || !HasWords(best.Value)) && !string.IsNullOrWhiteSpace(mainArtist))
            {
                try
                {
                    var found = await GetJsonAsync($"api/search?track_name={E(cleanTitle)}&artist_name={E(mainArtist)}", ct);
                    best = PickWords(found, durationSec) ?? best ?? Pick(found, durationSec);
                }
                catch (Exception error) when (error is not OperationCanceledException && (best != null || error is HttpRequestException { StatusCode: not null }))
                {
                    failed = true;
                    Log.Error("Letra: búsqueda por título y artista", error);
                }
            }

            if (best == null)
                best = Pick(await GetJsonAsync($"api/search?q={E((cleanTitle + " " + mainArtist).Trim())}", ct), durationSec);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error)
        {
            Log.Error("Letra: consulta a LRCLIB", error);
            return DiskRead(key, allowOld: true, out var old) ? old : null;
        }

        if (best == null)
        {
            if (DiskRead(key, allowOld: true, out var previous) && previous != null) return previous;
            if (failed) return null;
        }

        LyricsResult? result = best is JsonElement b ? Parse(b) : null;
        if (Cache.Count >= 200) Cache.Clear();
        Cache[key] = result;
        DiskWrite(key, result);
        return result;
    }

    private static string Key(string title, string artist, string album) => $"{title}|{artist}|{album}".ToLowerInvariant();

    public static bool IsStored(string title, string artist, string album)
    {
        string key = Key(title, artist, album);
        return Cache.ContainsKey(key) || DiskRead(key, allowOld: false, out _);
    }

    public static List<LyricLine> WithGaps(List<LyricLine> lines)
    {
        static LyricLine GapAt(TimeSpan from, TimeSpan to) => new(from, "") { End = to, Gap = true };
        var result = new List<LyricLine>();
        if (lines.Count > 0 && lines[0].Time >= TimeSpan.FromSeconds(5)) result.Add(GapAt(TimeSpan.Zero, lines[0].Time));
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var next = i + 1 < lines.Count ? lines[i + 1] : null;
            if (string.IsNullOrWhiteSpace(line.Text))
            {
                result.Add(next != null && next.Time - line.Time >= TimeSpan.FromSeconds(4) ? GapAt(line.Time, next.Time) : line);
                continue;
            }
            result.Add(line);
            if (line.Words != null && next != null && !string.IsNullOrWhiteSpace(next.Text) &&
                next.Time - line.End >= TimeSpan.FromSeconds(6))
                result.Add(GapAt(line.End, next.Time));
        }
        return result;
    }

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isla", "Letras");

    private static string FileFor(string key) =>
        Path.Combine(Folder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key))) + ".json");

    private sealed class Saved
    {
        public bool Found { get; set; }
        public bool Synced { get; set; }
        public bool Instrumental { get; set; }
        public List<double> Times { get; set; } = new();
        public List<string> Texts { get; set; } = new();
        public int Format { get; set; }
        public List<LyricLine>? Lines { get; set; }
        public DateTime SavedAt { get; set; }
    }

    private static bool DiskRead(string key, bool allowOld, out LyricsResult? result)
    {
        result = null;
        try
        {
            string f = FileFor(key);
            Saved? s;
            lock (DiskGate)
            {
                if (!File.Exists(f)) return false;
                s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(f));
            }
            if (s == null) return false;
            if (!s.Found)
            {
                if (DateTime.UtcNow - s.SavedAt > TimeSpan.FromDays(1)) return false;
                return true;
            }
            if (!allowOld && s.Synced && s.Lines == null &&
                (s.Format < 2 || DateTime.UtcNow - s.SavedAt > TimeSpan.FromDays(7))) return false;
            var lines = s.Lines ?? new List<LyricLine>();
            if (s.Lines == null)
                for (int i = 0; i < s.Times.Count && i < s.Texts.Count; i++)
                    lines.Add(new LyricLine(TimeSpan.FromSeconds(s.Times[i]), s.Texts[i]));
            result = new LyricsResult { Lines = lines, Synced = s.Synced, Instrumental = s.Instrumental };
            return true;
        }
        catch (Exception error) { Log.Error("Letra: leer la guardada", error); return false; }
    }

    private static void DiskWrite(string key, LyricsResult? r)
    {
        try
        {
            var s = new Saved { Found = r != null, Format = 2, SavedAt = DateTime.UtcNow };
            if (r != null)
            {
                s.Synced = r.Synced;
                s.Instrumental = r.Instrumental;
                if (r.Lines.Any(l => l.Words != null))
                    s.Lines = r.Lines;
                else
                    foreach (var l in r.Lines) { s.Times.Add(l.Time.TotalSeconds); s.Texts.Add(l.Text); }
            }
            string json = JsonSerializer.Serialize(s);
            lock (DiskGate) AtomicFile.WriteAllText(FileFor(key), json);
        }
        catch (Exception error) { Log.Error("Letra: guardar", error); }
    }

    public static (int Count, long Bytes) SavedInfo()
    {
        lock (DiskGate)
        {
            try
            {
                if (!Directory.Exists(Folder)) return (0, 0);
                var files = new DirectoryInfo(Folder).GetFiles("*.json");
                return (files.Length, files.Sum(f => f.Length));
            }
            catch { return (0, 0); }
        }
    }

    public static void ClearSaved()
    {
        Cache.Clear();
        lock (DiskGate)
        {
            try { if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true); } catch { }
        }
    }

    public static void Forget(string title, string artist, string album)
    {
        string key = Key(title, artist, album);
        Cache.TryRemove(key, out _);
        lock (DiskGate)
        {
            try { string f = FileFor(key); if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }

    private static async Task<JsonElement?> GetJsonAsync(string url, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, ct);
        if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return null;
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.Clone();
    }

    private static JsonElement? Pick(JsonElement? arr, double durationSec)
    {
        if (arr is not { ValueKind: JsonValueKind.Array } a) return null;
        var items = a.EnumerateArray().Where(HasLyrics).ToList();
        if (items.Count == 0) return null;

        bool DurationOk(JsonElement x) =>
            durationSec <= 0 || !x.TryGetProperty("duration", out var d) || d.ValueKind != JsonValueKind.Number ||
            Math.Abs(d.GetDouble() - durationSec) <= 4;
        bool IsSynced(JsonElement x) => x.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String;

        return items.FirstOrDefault(x => IsSynced(x) && DurationOk(x)) is { ValueKind: JsonValueKind.Object } s1 ? s1
             : items.FirstOrDefault(DurationOk) is { ValueKind: JsonValueKind.Object } s2 ? s2
             : items.FirstOrDefault(IsSynced) is { ValueKind: JsonValueKind.Object } s3 ? s3
             : items[0];
    }

    private static bool HasWords(JsonElement x) =>
        x.TryGetProperty("lyricsfile", out var f) && f.ValueKind == JsonValueKind.String &&
        f.GetString()!.Contains("words:");

    private static JsonElement? PickWords(JsonElement? arr, double durationSec)
    {
        if (arr is not { ValueKind: JsonValueKind.Array } a || durationSec <= 0) return null;
        return a.EnumerateArray()
            .Where(x => HasWords(x) && x.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number &&
                        Math.Abs(d.GetDouble() - durationSec) <= 2)
            .OrderBy(x => Math.Abs(x.GetProperty("duration").GetDouble() - durationSec))
            .Select(x => (JsonElement?)x)
            .FirstOrDefault();
    }

    private static bool HasLyrics(JsonElement x) =>
        (x.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String) ||
        (x.TryGetProperty("plainLyrics", out var p) && p.ValueKind == JsonValueKind.String) ||
        (x.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True);

    private static LyricsResult Parse(JsonElement x)
    {
        if (HasWords(x) && LyricsFile.Parse(x.GetProperty("lyricsfile").GetString()!) is { } byWord)
            return new LyricsResult { Lines = byWord, Synced = true };

        if (x.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String)
        {
            var lines = new List<LyricLine>();
            foreach (var raw in s.GetString()!.Split('\n'))
            {
                var tags = TimeTag.Matches(raw);
                if (tags.Count == 0) continue;
                string text = TimeTag.Replace(raw, "").Trim();
                foreach (Match m in tags)
                {
                    int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    double sec = double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                    lines.Add(new LyricLine(TimeSpan.FromSeconds(min * 60 + sec), text));
                }
            }
            lines.Sort((a, b) => a.Time.CompareTo(b.Time));
            if (lines.Count > 0) return new LyricsResult { Lines = lines, Synced = true };
        }

        if (x.TryGetProperty("plainLyrics", out var p) && p.ValueKind == JsonValueKind.String)
        {
            var lines = p.GetString()!.Split('\n').Select(l => new LyricLine(TimeSpan.Zero, l.Trim())).ToList();
            return new LyricsResult { Lines = lines, Synced = false };
        }

        return new LyricsResult { Instrumental = true };
    }

    private static string E(string s) => Uri.EscapeDataString(s);

    internal static string MainArtist(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return "";
        return ArtistSplit.Split(artist, 2)[0].Trim();
    }

    internal static (string Title, string Artist) ParseYouTubeTrack(string rawTitle, string rawChannel)
    {
        string cleaned = CleanTitlePipe.Replace(rawTitle, "");
        cleaned = CleanTitle(cleaned);
        string channel = CleanChannelSuffix.Replace(rawChannel ?? "", "").Trim();
        if (!channel.Contains(' ') && channel.Length > 3)
            channel = CamelSplit.Replace(channel, " ").Trim();

        foreach (string sep in new[] { " - ", " – ", " — " })
        {
            int idx = cleaned.IndexOf(sep, StringComparison.Ordinal);
            if (idx > 0 && idx + sep.Length < cleaned.Length)
            {
                string left = cleaned[..idx].Trim();
                string right = cleaned[(idx + sep.Length)..].Trim();
                if (left.Length == 0 || right.Length == 0) continue;

                bool leftIsArtist = SideMatchesChannel(left, channel);
                bool rightIsArtist = SideMatchesChannel(right, channel);

                if (rightIsArtist && !leftIsArtist) return (left, right);
                if (leftIsArtist && !rightIsArtist) return (right, left);

                bool leftMulti = ArtistSplit.IsMatch(left);
                bool rightMulti = ArtistSplit.IsMatch(right);
                if (rightMulti && !leftMulti) return (left, right);

                return (right, left);
            }
        }

        return (string.IsNullOrWhiteSpace(cleaned) ? rawTitle.Trim() : cleaned, channel);
    }

    private static bool SideMatchesChannel(string side, string channel)
    {
        if (string.IsNullOrWhiteSpace(channel)) return false;
        string s = MainWindow.NormalizeAppId(side);
        string c = MainWindow.NormalizeAppId(channel);
        return s.Length >= 3 && c.Length >= 3 && (s.Contains(c, StringComparison.Ordinal) || c.Contains(s, StringComparison.Ordinal));
    }

    public static async Task<(string Title, string Artist, string Album)?> ResolveTrackMetadataAsync(
        string rawTitle, string rawChannel, double durationSec, CancellationToken ct = default)
    {
        string cacheKey = $"{rawTitle}|{rawChannel}|{(int)Math.Round(durationSec)}".ToLowerInvariant();
        if (MetaCache.TryGetValue(cacheKey, out var cached)) return cached;
        if (!Settings.Current.OnlineLyrics) return null;

        var (guessTitle, guessArtist) = ParseYouTubeTrack(rawTitle, rawChannel);
        if (string.IsNullOrWhiteSpace(guessTitle)) return null;

        try
        {
            string query = string.IsNullOrWhiteSpace(guessArtist)
                ? guessTitle
                : $"{guessTitle} {MainArtist(guessArtist)}";
            var arr = await GetJsonAsync($"api/search?q={E(query)}", ct);
            JsonElement? best = PickBestMetadata(arr, durationSec);
            if (best == null && !string.IsNullOrWhiteSpace(guessArtist) && durationSec > 0)
            {
                var byTitle = await GetJsonAsync($"api/search?track_name={E(guessTitle)}", ct);
                best = PickBestMetadata(byTitle, durationSec);
            }

            (string Title, string Artist, string Album)? result = null;
            if (best is JsonElement b)
            {
                string t = b.GetProperty("trackName").GetString()!.Trim();
                string a = b.GetProperty("artistName").GetString()!.Trim();
                string al = b.TryGetProperty("albumName", out var alb) && alb.ValueKind == JsonValueKind.String
                    ? (alb.GetString() ?? "").Trim()
                    : "";
                result = (t, a, al);
            }

            if (MetaCache.Count >= 200) MetaCache.Clear();
            MetaCache[cacheKey] = result;
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static JsonElement? PickBestMetadata(JsonElement? arr, double durationSec)
    {
        if (arr is not { ValueKind: JsonValueKind.Array } items) return null;
        JsonElement? best = null;
        double bestDiff = double.MaxValue;
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("trackName", out var tn) || tn.ValueKind != JsonValueKind.String) continue;
            if (!item.TryGetProperty("artistName", out var an) || an.ValueKind != JsonValueKind.String) continue;

            double diff = 0;
            if (durationSec > 0)
            {
                if (!item.TryGetProperty("duration", out var d) || d.ValueKind != JsonValueKind.Number) continue;
                diff = Math.Abs(d.GetDouble() - durationSec);
                if (diff > 5) continue;
            }

            string foundTitle = tn.GetString() ?? "";
            string foundArtist = an.GetString() ?? "";
            if (string.IsNullOrWhiteSpace(foundTitle) || string.IsNullOrWhiteSpace(foundArtist)) continue;

            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = item;
            }
        }
        return best;
    }

    internal static string CleanTitle(string title)
    {
        var t = CleanTitleBrackets.Replace(title, "");
        t = CleanTitleRemaster.Replace(t, "");
        return t.Trim();
    }
}
