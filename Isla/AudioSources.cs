using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;

namespace Isla;

/// <summary>
/// Lista cerrada de las apps cuya música muestra Isla: streaming de escritorio y navegadores.
/// Windows publica una sesión multimedia por cada app que suena (juegos, launchers, chats…);
/// lo que no esté aquí se ignora. Los patrones van anclados para no aceptar parecidos.
/// </summary>
internal static class AudioSources
{
    /// <param name="Process">Proceso del navegador; null si es una app de música.</param>
    internal sealed record Source(string Name, string? Process = null)
    {
        public bool IsBrowser => Process != null;
    }

    private static (Regex Pattern, Source Source) Rule(string pattern, string name, string? process = null) =>
        (new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Compiled), new Source(name, process));

    private static readonly (Regex Pattern, Source Source)[] Rules =
    {
        // Streaming de música
        Rule(@"^spotify", "Spotify"),
        Rule(@"^(appleinc\.)?apple ?music", "Apple Music"),
        Rule(@"^(appleinc\.|apple\.)?itunes", "iTunes"),
        Rule(@"^(com\.github\.th-ch\.)?youtube[ ._-]?music|^ytmdesktop", "YouTube Music"),
        Rule(@"^(amazonmobilellc\.)?amazon ?music", "Amazon Music"),
        Rule(@"^(com\.squirrel\.|com\.)?tidal($|[^a-z])|^wimpmusic\.", "TIDAL"),
        Rule(@"^(com\.)?deezer", "Deezer"),
        Rule(@"^(com\.)?soundcloud", "SoundCloud"),
        Rule(@"^(com\.squirrel\.)?qobuz", "Qobuz"),
        Rule(@"^pandoramediainc\.|^pandora$", "Pandora"),

        // Navegadores ("msedgewebview2" queda fuera: lo incrustan otras apps)
        Rule(@"^(google ?)?chrome($|[^a-z]|beta|dev|canary|sxs)", "Google Chrome", "chrome"),
        Rule(@"^msedge(beta|dev|canary|sxs)?($|[^a-z0-9])|^microsoft\.microsoftedge", "Microsoft Edge", "msedge"),
        // Sitios instalados como app desde Edge: "music.youtube.com-54E21B02_pd8mbgmqs65xy!App"
        Rule(@"^[a-z0-9-]+(\.[a-z0-9-]+)+-[0-9a-f]{8}_[a-z0-9]{13}!", "Microsoft Edge", "msedge"),
        Rule(@"^opera ?gx|^operasoftware\.operagx", "Opera GX", "opera"),
        Rule(@"^opera($|[^a-z]|stable)|^operasoftware\.", "Opera", "opera"),
        Rule(@"^brave($|[^a-z]|software|browser|beta|nightly)", "Brave", "brave"),
        Rule(@"^vivaldi", "Vivaldi", "vivaldi"),
        Rule(@"^thebrowsercompany\.arc|^arc$", "Arc", "Arc"),
        Rule(@"^duckduckgo", "DuckDuckGo", "DuckDuckGo"),
        Rule(@"^mozilla\.firefox|^firefox($|[^a-z])", "Firefox", "firefox"),
        Rule(@"^zen([ ._-]browser)?$", "Zen", "zen"),
        Rule(@"^librewolf", "LibreWolf", "librewolf"),
        Rule(@"^waterfox", "Waterfox", "waterfox"),
        Rule(@"^floorp", "Floorp", "floorp"),
    };

    // Firefox y sus derivados se identifican con un hash de la carpeta de instalación.
    private static readonly Regex MozillaHash =
        new(@"^[0-9a-f]{16}($|;)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly string[] MozillaProcesses = { "firefox", "zen", "librewolf", "waterfox", "floorp" };

    public static bool IsSupported(string? aumid)
    {
        string id = Clean(aumid);
        return id.Length > 0 && (MozillaHash.IsMatch(id) || Rules.Any(r => r.Pattern.IsMatch(id)));
    }

    public static Source? Find(string? aumid)
    {
        string id = Clean(aumid);
        if (id.Length == 0) return null;
        if (MozillaHash.IsMatch(id)) return RunningMozilla();
        foreach (var (pattern, source) in Rules)
            if (pattern.IsMatch(id)) return source;
        return null;
    }

    private static Source RunningMozilla()
    {
        foreach (string name in MozillaProcesses)
        {
            var running = Process.GetProcessesByName(name);
            foreach (var p in running) p.Dispose();
            if (running.Length > 0) return Rules.First(r => r.Source.Process == name).Source;
        }
        return Rules.First(r => r.Source.Process == "firefox").Source;
    }

    private static string Clean(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "";
        string id = aumid.Trim().ToLowerInvariant();
        id = id[(id.LastIndexOf('\\') + 1)..];
        return id.EndsWith(".exe", StringComparison.Ordinal) ? id[..^4] : id;
    }
}
