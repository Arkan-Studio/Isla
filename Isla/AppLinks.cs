using System;
using System.Diagnostics;

namespace Isla;

/// <summary>Enlaces y endpoints de Isla en un único lugar.</summary>
internal static class AppLinks
{
    public const string RepoUrl = "https://github.com/Arkan-Studio/Isla";
    public const string IssuesUrl = RepoUrl + "/issues";
    public const string NewBugUrl = RepoUrl + "/issues/new?template=bug_report.yml";
    public const string DiscussionsUrl = RepoUrl + "/discussions";
    public const string ReleasesUrl = RepoUrl + "/releases";
    public const string DownloadUrl = RepoUrl + "/releases/latest/download/Isla-Setup.exe";
    public const string LatestReleaseApi = "https://api.github.com/repos/Arkan-Studio/Isla/releases/latest";

    /// <summary>Base única del backend de feedback (Cloudflare Pages).</summary>
    public const string FeedbackBaseUrl = "https://arkan-web.pages.dev";
    public const string FeedbackEndpoint = FeedbackBaseUrl + "/api/feedback";

    // TODO(david): reemplazar por la URL real de donaciones (Ko-fi, GitHub Sponsors, etc.).
    // Usar la misma URL en la web (pie global, cierre de /isla/ y FAQ).
    public const string SUPPORT_URL = "https://example.com/TODO-support-url";

    public static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception error) { Log.Error("Abrir enlace", error); }
    }
}
