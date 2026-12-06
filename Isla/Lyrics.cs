using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Isla;

public sealed record LyricWord(TimeSpan Start, TimeSpan End, string Text);

public sealed record LyricLine(TimeSpan Time, string Text)
{
    public TimeSpan End { get; init; }                        // solo se conoce con letra por palabra o en pausas
    public IReadOnlyList<LyricWord>? Words { get; init; }
    public bool Gap { get; init; }                            // tramo sin voz: se muestran los puntos
}

public sealed class LyricsResult
{
    public List<LyricLine> Lines { get; init; } = new();
    public bool Synced { get; init; }
    public bool Instrumental { get; init; }
}

/// <summary>Busca letras en LRCLIB (lrclib.net), un servicio gratuito de letras sincronizadas.</summary>
public static class LyricsService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, LyricsResult?> Cache = new();
    private static readonly Regex TimeTag = new(@"\[(\d+):(\d+(?:[.:]\d+)?)\]", RegexOptions.Compiled);

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { BaseAddress = new Uri("https://lrclib.net/"), Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Isla/1.0");
        return c;
    }

    public static async Task<LyricsResult?> GetAsync(string title, string artist, string album, double durationSec)
    {
        string key = Key(title, artist, album);
        if (Cache.TryGetValue(key, out var cached)) return cached;

        // Guardada en el PC de una vez anterior: sale al instante y sin internet
        if (DiskRead(key, allowOld: false, out var saved))
        {
            Cache[key] = saved;
            return saved;
        }

        string mainArtist = MainArtist(artist);
        string cleanTitle = CleanTitle(title);
        JsonElement? best = null;
        bool failed = false; // alguna consulta falló: "sin resultados" no significa que no exista

        try
        {
            // 1) Coincidencia exacta (necesita álbum y duración)
            if (!string.IsNullOrWhiteSpace(album) && durationSec > 0)
            {
                try
                {
                    var exact = await GetJsonAsync($"api/get?track_name={E(cleanTitle)}&artist_name={E(mainArtist)}&album_name={E(album)}&duration={(int)Math.Round(durationSec)}");
                    if (exact is { ValueKind: JsonValueKind.Object } ex && HasLyrics(ex)) best = ex;
                }
                catch (HttpRequestException error) when (error.StatusCode != null) // el servidor respondió con error: se prueba la búsqueda
                {
                    failed = true;
                    Log.Error("Letra: coincidencia exacta", error);
                }
            }

            // 2) Búsqueda por título y artista. También si la exacta no trae los tiempos por palabra:
            //    puede haber otra versión de la misma duración que sí los tenga
            if ((best == null || !HasWords(best.Value)) && !string.IsNullOrWhiteSpace(mainArtist))
            {
                try
                {
                    var found = await GetJsonAsync($"api/search?track_name={E(cleanTitle)}&artist_name={E(mainArtist)}");
                    best = PickWords(found, durationSec) ?? best ?? Pick(found, durationSec);
                }
                catch (Exception error) when (best != null || error is HttpRequestException { StatusCode: not null })
                {
                    failed = true; // si ya hay letra se usa esa; si no, se prueba la búsqueda libre
                    Log.Error("Letra: búsqueda por título y artista", error);
                }
            }

            // 3) Búsqueda libre (útil para títulos de YouTube tipo "Artista - Canción")
            if (best == null)
                best = Pick(await GetJsonAsync($"api/search?q={E((cleanTitle + " " + mainArtist).Trim())}"), durationSec);
        }
        catch (Exception error)
        {
            // Sin conexión o servidor caído: sirve la guardada aunque sea antigua; no se guarda en caché para reintentar luego
            Log.Error("Letra: consulta a LRCLIB", error);
            return DiskRead(key, allowOld: true, out var old) ? old : null;
        }

        if (best == null)
        {
            // Una letra que ya se tenía nunca se cambia por "no encontrada"
            if (DiskRead(key, allowOld: true, out var previous) && previous != null) return previous;
            if (failed) return null; // no se guarda: se vuelve a intentar la próxima vez
        }

        LyricsResult? result = best is JsonElement b ? Parse(b) : null;
        if (Cache.Count >= 200) Cache.Clear(); // en memoria solo las últimas canciones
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

    /// <summary>
    /// Añade los tramos sin voz: la introducción, las líneas vacías largas y, con letra por palabra,
    /// los silencios largos entre dos líneas.
    /// </summary>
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

    // ───────── Letras guardadas en el PC ─────────

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isla", "Letras");

    private static string FileFor(string key) =>
        Path.Combine(Folder, Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(key))) + ".json");

    private sealed class Saved
    {
        public bool Found { get; set; }
        public bool Synced { get; set; }
        public bool Instrumental { get; set; }
        public List<double> Times { get; set; } = new();
        public List<string> Texts { get; set; } = new();
        public int Format { get; set; }                       // 2 = ya se buscó la letra por palabra
        public List<LyricLine>? Lines { get; set; }           // solo cuando hay tiempos por palabra
        public DateTime SavedAt { get; set; }
    }

    private static bool DiskRead(string key, bool allowOld, out LyricsResult? result)
    {
        result = null;
        try
        {
            string f = FileFor(key);
            if (!File.Exists(f)) return false;
            var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(f));
            if (s == null) return false;
            if (!s.Found)
            {
                // "No encontrada" se vuelve a buscar pasado un día: quizá alguien la subió
                if (DateTime.UtcNow - s.SavedAt > TimeSpan.FromDays(1)) return false;
                return true;
            }
            // Sin tiempos por palabra: las de antes se buscan de nuevo, y las demás cada semana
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
            Directory.CreateDirectory(Folder);
            var s = new Saved { Found = r != null, Format = 2, SavedAt = DateTime.UtcNow };
            if (r != null)
            {
                s.Synced = r.Synced;
                s.Instrumental = r.Instrumental;
                foreach (var l in r.Lines) { s.Times.Add(l.Time.TotalSeconds); s.Texts.Add(l.Text); }
                if (r.Lines.Any(l => l.Words != null)) s.Lines = r.Lines;
            }
            File.WriteAllText(FileFor(key), JsonSerializer.Serialize(s));
        }
        catch (Exception error) { Log.Error("Letra: guardar", error); }
    }

    /// <summary>Cuántas letras hay guardadas y cuánto ocupan.</summary>
    public static (int Count, long Bytes) SavedInfo()
    {
        try
        {
            if (!Directory.Exists(Folder)) return (0, 0);
            var files = new DirectoryInfo(Folder).GetFiles("*.json");
            return (files.Length, files.Sum(f => f.Length));
        }
        catch { return (0, 0); }
    }

    public static void ClearSaved()
    {
        Cache.Clear();
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true); } catch { }
    }

    private static async Task<JsonElement?> GetJsonAsync(string url)
    {
        using var resp = await Http.GetAsync(url);
        // 404 (no existe) y 400 (datos que no admite) son una respuesta: no hay letra.
        // Cualquier otro error (429, 500…) es un fallo del servicio y se lanza.
        if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return null;
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync();
        using var doc = await JsonDocument.ParseAsync(stream);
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

    /// <summary>Versión con tiempos por palabra, solo si dura lo mismo: otra edición iría desfasada.</summary>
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

    /// <summary>"Bad Bunny, Feid & X" → "Bad Bunny"</summary>
    private static string MainArtist(string artist)
    {
        var a = artist.Split(new[] { ", ", " & ", " x ", " feat", " ft." }, StringSplitOptions.None)[0];
        return a.Trim();
    }

    /// <summary>Quita "(Official Video)", "[Lyrics]", "- Remastered", etc.</summary>
    private static string CleanTitle(string title)
    {
        var t = Regex.Replace(title, @"\s*[\(\[][^\)\]]*(official|video|audio|lyric|letra|visualizer|remaster|hd|4k)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s+-\s+.*remaster.*$", "", RegexOptions.IgnoreCase);
        return t.Trim();
    }
}
