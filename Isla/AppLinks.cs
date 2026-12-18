using System;
using System.Diagnostics;

namespace Isla;

/// <summary>Enlaces y endpoints de Isla en un único lugar.</summary>
internal static class AppLinks
{
    public const string RepoUrl = "https://github.com/Arkan-Studio/Isla";
    public const string IssuesUrl = RepoUrl + "/issues";
    public const string NewBugUrl = RepoUrl + "/issues/new?template=bug_report.yml";
    public const string ReleasesUrl = RepoUrl + "/releases";
    public const string WebUrl = "https://arkan-web.pages.dev/";
    public const string PrivacyUrl = WebUrl + "privacidad/";
    /// <summary>Entrega la última Release con el nombre «Isla Setup.exe».</summary>
    public const string DownloadUrl = "https://arkan-web.pages.dev/descargar/isla";
    public const string LatestReleaseApi = "https://api.github.com/repos/Arkan-Studio/Isla/releases/latest";

    /// <summary>Base única del backend de feedback (Cloudflare Pages).</summary>
    public const string FeedbackBaseUrl = "https://arkan-web.pages.dev";
    public const string FeedbackPath = "/api/feedback";

    /// <summary>En compilaciones Debug se puede apuntar a un servidor local con ISLA_FEEDBACK_URL (p. ej. npm run dev).</summary>
    public static string FeedbackEndpoint
    {
        get
        {
#if DEBUG
            string? local = Environment.GetEnvironmentVariable("ISLA_FEEDBACK_URL");
            if (!string.IsNullOrWhiteSpace(local)) return local;
#endif
            return FeedbackBaseUrl + FeedbackPath;
        }
    }

    // Página oficial de donaciones de ARKAN.
    // Usar la misma URL en la web (pie global, cierre de /isla/ y FAQ).
    public const string SUPPORT_URL = "https://ko-fi.com/arkanstudio";

    public static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception error) { Log.Error("Abrir enlace", error); }
    }
}
