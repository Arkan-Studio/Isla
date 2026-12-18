using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Isla;

internal sealed record ReleaseInfo(Version Version, string Notes, string Url, string Sha256, long Size);

/// <summary>
/// Versiones nuevas: consulta GitHub como máximo una vez al día (desactivable en Ajustes), descarga el
/// instalador de la Release oficial y comprueba su SHA-256 antes de abrirlo.
/// </summary>
internal static class UpdateCheck
{
    private const string AssetName = "IslaSetup.exe";
    private const string DownloadPrefix = AppLinks.RepoUrl + "/releases/download/";
    private static readonly HttpClient Api = NewClient(TimeSpan.FromSeconds(10));
    private static readonly HttpClient Files = NewClient(Timeout.InfiniteTimeSpan);

    /// <summary>Última Release consultada en esta sesión.</summary>
    public static ReleaseInfo? Latest { get; private set; }

    private static Version Current => Version.TryParse(Installer.Version, out var v) ? v : new Version(1, 0, 0);

    public static bool UpdateAvailable =>
        Version.TryParse(Settings.Current.LatestVersion, out var latest) && latest > Current;

    /// <summary>Solo la copia instalada puede actualizarse sola; las portátiles van a la página de descarga.</summary>
    public static bool CanInstall => Environment.ProcessPath is { } exe && Installer.InstalledExe is { } installed
        && string.Equals(Path.GetFullPath(exe), Path.GetFullPath(installed), StringComparison.OrdinalIgnoreCase);

    private static string UpdatesDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isla", "Actualizaciones");

    private static HttpClient NewClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Isla/" + Installer.Version);
        return client;
    }

    private static bool Elapsed(string utc, TimeSpan time) =>
        !DateTime.TryParse(utc, null, DateTimeStyles.RoundtripKind, out var at) || DateTime.UtcNow - at >= time || at > DateTime.UtcNow.AddMinutes(5);

    /// <summary>Devuelve la versión que hay que ofrecer ahora, o null si no toca avisar.</summary>
    public static async Task<ReleaseInfo?> DueAsync()
    {
        var s = Settings.Current;
        if (!s.CheckUpdates) return null;
        bool promptDue = Elapsed(s.LastUpdatePromptUtc, TimeSpan.FromHours(24));
        bool wanted = UpdateAvailable && s.SkippedVersion != s.LatestVersion && promptDue;
        if (Elapsed(s.LastUpdateCheckUtc, TimeSpan.FromHours(24)) || (wanted && Latest == null))
        {
            if (!await QueryAsync()) return null;
        }
        return UpdateAvailable && promptDue && s.SkippedVersion != s.LatestVersion ? Latest : null;
    }

    /// <summary>Consulta GitHub ahora. Devuelve false si no se pudo.</summary>
    public static async Task<bool> QueryAsync()
    {
        var s = Settings.Current;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AppLinks.LatestReleaseApi);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await Api.SendAsync(request);
            s.LastUpdateCheckUtc = DateTime.UtcNow.ToString("o");
            if (!response.IsSuccessStatusCode) { Settings.Write(); return false; }
            var release = Parse(await response.Content.ReadAsStringAsync());
            if (release == null) { Settings.Write(); return false; }
            Latest = release;
            s.LatestVersion = release.Version.ToString();
            Settings.Write();
            return true;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return false; // Sin conexión: se reintenta más tarde.
        }
        catch (Exception error)
        {
            Log.Error("Actualizaciones: consulta", error);
            return false;
        }
    }

    internal static ReleaseInfo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!Version.TryParse((root.GetProperty("tag_name").GetString() ?? "").TrimStart('v', 'V'), out var version)) return null;
        string notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != AssetName) continue;
            string url = asset.GetProperty("browser_download_url").GetString() ?? "";
            string digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            if (!url.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase) || !digest.StartsWith("sha256:")) break;
            return new ReleaseInfo(version, notes, url, digest[7..], asset.GetProperty("size").GetInt64());
        }
        return new ReleaseInfo(version, notes, "", "", 0);
    }

    /// <summary>Descarga el instalador y devuelve su ruta. Lanza una excepción si no coincide con el publicado.</summary>
    public static async Task<string> DownloadAsync(ReleaseInfo release, IProgress<double> progress, CancellationToken cancel)
    {
        if (release.Url.Length == 0) throw new InvalidOperationException("La Release no incluye un instalador verificable.");
        string dir = Path.Combine(UpdatesDir, release.Version.ToString());
        string setup = Path.Combine(dir, "Isla Setup.exe"), partial = setup + ".part";
        Directory.CreateDirectory(dir);
        if (File.Exists(setup) && await MatchesAsync(setup, release, cancel)) { progress.Report(1); return setup; }

        using (var response = await Files.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, cancel))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(cancel);
            await using var target = File.Create(partial);
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var buffer = new byte[128 * 1024];
            long done = 0;
            while (true)
            {
                stall.CancelAfter(TimeSpan.FromSeconds(30));
                int read = await source.ReadAsync(buffer, stall.Token);
                if (read == 0) break;
                done += read;
                if (done > release.Size) throw new InvalidDataException("La descarga es más grande de lo publicado.");
                await target.WriteAsync(buffer.AsMemory(0, read), cancel);
                progress.Report((double)done / release.Size);
            }
        }
        if (!await MatchesAsync(partial, release, cancel))
        {
            File.Delete(partial);
            throw new InvalidDataException("El instalador descargado no coincide con el publicado.");
        }
        File.Move(partial, setup, overwrite: true);
        return setup;
    }

    private static async Task<bool> MatchesAsync(string path, ReleaseInfo release, CancellationToken cancel)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        if (file.Length != release.Size) return false;
        return string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(file, cancel)), release.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Borra los instaladores de versiones que ya están puestas.</summary>
    public static void CleanDownloads()
    {
        try
        {
            if (!Directory.Exists(UpdatesDir)) return;
            foreach (string dir in Directory.GetDirectories(UpdatesDir))
                if (Version.TryParse(Path.GetFileName(dir), out var version) && version <= Current)
                    Directory.Delete(dir, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // El instalador aún puede estar cerrándose; se limpia en el próximo inicio.
        }
    }
}
