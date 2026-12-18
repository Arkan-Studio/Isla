using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Isla;

/// <summary>Aviso opcional de nueva versión: máximo una consulta al día, desactivable en Ajustes.</summary>
internal static class UpdateCheck
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public static bool UpdateAvailable =>
        Version.TryParse(Settings.Current.LatestVersion, out var latest)
        && Version.TryParse(Installer.Version, out var current) && latest > current;

    /// <summary>Devuelve true si hay una versión nueva (consultando solo si toca).</summary>
    public static async Task<bool> RunIfDueAsync()
    {
        var s = Settings.Current;
        if (!s.CheckUpdates) return false;
        if (DateTime.TryParse(s.LastUpdateCheckUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
            && DateTime.UtcNow - last < TimeSpan.FromHours(24))
            return false;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, AppLinks.LatestReleaseApi);
            req.Headers.UserAgent.ParseAdd("Isla/" + Installer.Version);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var res = await Http.SendAsync(req).ConfigureAwait(false);
            s.LastUpdateCheckUtc = DateTime.UtcNow.ToString("o");
            if (!res.IsSuccessStatusCode) { Settings.Write(); return false; }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            string tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            s.LatestVersion = tag.TrimStart('v', 'V');
            Settings.Write();
            return UpdateAvailable;
        }
        catch (Exception error)
        {
            Log.Error("Actualizaciones: consulta", error);
            return false;
        }
    }
}
