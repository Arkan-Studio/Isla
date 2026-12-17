using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace Isla;

internal static class BrowserSite
{
    private static readonly (string Host, string Name)[] Sites =
    {
        ("music.youtube.com", "YouTube Music"), ("youtube.com", "YouTube"), ("youtu.be", "YouTube"),
        ("open.spotify.com", "Spotify"), ("music.apple.com", "Apple Music"), ("soundcloud.com", "SoundCloud"),
        ("music.amazon.com", "Amazon Music"), ("primevideo.com", "Prime Video"), ("netflix.com", "Netflix"),
        ("disneyplus.com", "Disney+"), ("max.com", "Max"), ("crunchyroll.com", "Crunchyroll"),
        ("twitch.tv", "Twitch"), ("kick.com", "Kick"), ("tiktok.com", "TikTok"),
        ("instagram.com", "Instagram"), ("facebook.com", "Facebook"), ("x.com", "X"), ("twitter.com", "X"),
        ("web.whatsapp.com", "WhatsApp"), ("deezer.com", "Deezer"), ("tidal.com", "TIDAL"),
        ("bandcamp.com", "Bandcamp"), ("vimeo.com", "Vimeo"), ("dailymotion.com", "Dailymotion"),
    };

    private static readonly (string Name, Regex Pattern)[] SiteTabPatterns = Sites
        .Select(s => s.Name)
        .Distinct()
        .Where(n => n is not ("X" or "Max"))
        .OrderByDescending(n => n.Length)
        .Select(n => (n, new Regex(@"(^|[-|–—•·]\s+)" + Regex.Escape(n) + @"(?=$|\s*:|\s+[-|–—])",
            RegexOptions.IgnoreCase | RegexOptions.Compiled)))
        .ToArray();

    private static readonly string[] AudioMarks =
        { "reproducción de audio", "reproduciendo audio", "audio playing", "playing audio" };

    private static readonly string[] StateMarks =
        { "reproducción de audio", "reproduciendo audio", "audio playing", "playing audio", "uso de memoria", "memory usage" };

    private sealed record Tab(string Name, string? Host);

    private static string? BrowserProcess(string aumid)
    {
        string id = aumid.ToLowerInvariant();
        if (id.Contains("msedge")) return "msedge";
        if (id.Contains("chrome")) return "chrome";
        if (id.Contains("brave")) return "brave";
        if (id.Contains("opera")) return "opera";
        if (id.Contains("vivaldi")) return "vivaldi";
        if (id.Contains("arc")) return "Arc";
        if (id.Contains("zen")) return "zen";
        if (id.Contains("firefox") || id == "308046b0af4a39cb") return "firefox";
        return null;
    }

    internal enum SiteCategory { Unknown, Music, YouTube, Video }

    private static readonly HashSet<string> MusicSites = new(StringComparer.OrdinalIgnoreCase)
    {
        "YouTube Music", "Spotify", "Apple Music", "SoundCloud", "Amazon Music", "Deezer", "TIDAL", "Bandcamp"
    };

    private static readonly HashSet<string> VideoSites = new(StringComparer.OrdinalIgnoreCase)
    {
        "Prime Video", "Netflix", "Disney+", "Max", "Crunchyroll", "Twitch", "Kick",
        "TikTok", "Instagram", "Facebook", "X", "WhatsApp", "Vimeo", "Dailymotion"
    };

    private static readonly string[] VideoAppIds =
    {
        "netflix", "primevideo", "disney", "hbomax", "crunchyroll", "tiktok", "twitch"
    };

    private static readonly Regex MusicKeywordPattern = new(
        @"\b(official\s*(music\s*)?(video|audio|lyric|visualizer)|lyric\s*video|lyrics|letra|video\s*oficial|audio\s*oficial|music\s*video|visualizer|feat\.?|ft\.?|remix|acoustic|acústico|unplugged|cover|live\s*session|bzrp|tiny\s*desk|colors\s*show|remaster(ed)?|sped\s*up|slowed|prod\.?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NonMusicKeywordPattern = new(
        @"\b(podcast|tutorial|review|reseña|unboxing|gameplay|walkthrough|vlog|reacci[oó]n|react(s|ing)?|noticias|news|tr[aá]iler|resumen|explicado|episodio|episode|cap[ií]tulo|directo|stream|parte\s*\d+|part\s*\d+|ep\.?\s*\d+|#\d+)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static SiteCategory CategoryOfSite(string? siteName)
    {
        if (string.IsNullOrWhiteSpace(siteName)) return SiteCategory.Unknown;
        if (string.Equals(siteName, "YouTube", StringComparison.OrdinalIgnoreCase)) return SiteCategory.YouTube;
        if (MusicSites.Contains(siteName)) return SiteCategory.Music;
        if (VideoSites.Contains(siteName)) return SiteCategory.Video;
        return SiteCategory.Unknown;
    }

    internal static bool IsVideoApp(string aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return false;
        string id = MainWindow.NormalizeAppId(aumid);
        return VideoAppIds.Any(v => id.Contains(v, StringComparison.Ordinal));
    }

    internal static bool LooksLikeYouTubeMusic(string title, string artist, double durationSeconds)
    {
        if (durationSeconds > 12 * 60) return false;
        if (string.IsNullOrWhiteSpace(title)) return false;

        string ch = artist.Trim();
        if (ch.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase) ||
            ch.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase))
            return true;

        if (NonMusicKeywordPattern.IsMatch(title)) return false;
        if (MusicKeywordPattern.IsMatch(title)) return true;

        bool hasDash = title.Contains(" - ", StringComparison.Ordinal) ||
                       title.Contains(" – ", StringComparison.Ordinal) ||
                       title.Contains(" — ", StringComparison.Ordinal);
        return hasDash && (durationSeconds <= 0 || durationSeconds <= 8 * 60);
    }

    internal static bool ShouldIgnoreMedia(string aumid, string? siteName, string title, string artist,
        double durationSeconds, bool ignoreVideoPlatforms, string youtubeMode)
    {
        if (ignoreVideoPlatforms)
        {
            if (IsVideoApp(aumid)) return true;
            if (CategoryOfSite(siteName) == SiteCategory.Video) return true;
        }

        if (CategoryOfSite(siteName) == SiteCategory.YouTube)
        {
            return youtubeMode switch
            {
                "Ignore" => true,
                "MusicOnly" => !LooksLikeYouTubeMusic(title, artist, durationSeconds),
                _ => false,
            };
        }

        return false;
    }

    public static bool IsBrowser(string aumid) => BrowserProcess(aumid) != null;

    internal static string? UrlForSite(string? siteName)
    {
        if (string.IsNullOrWhiteSpace(siteName)) return null;
        foreach (var (host, name) in Sites)
            if (string.Equals(name, siteName, StringComparison.OrdinalIgnoreCase))
                return "https://" + host;
        return null;
    }

    public static string? Detect(string aumid, string title)
    {
        string? browser = BrowserProcess(aumid);
        if (browser == null) return null;
        try
        {
            var tabs = ReadTabs(browser);

            var match = title.Length >= 3
                ? tabs.Where(t => t.Name.Contains(title, StringComparison.OrdinalIgnoreCase))
                      .OrderByDescending(HasAudio).ThenByDescending(t => t.Host != null)
                      .FirstOrDefault()
                : null;

            if (match == null)
            {
                var sounding = tabs.Where(HasAudio).ToList();
                if (sounding.Count == 1) match = sounding[0];
            }
            if (match == null) return null;

            return match.Host != null ? FromHost(match.Host) : FromTabName(match.Name, title);
        }
        catch { return null; }
    }

    private static bool HasAudio(Tab t) =>
        AudioMarks.Any(m => t.Name.Contains(m, StringComparison.OrdinalIgnoreCase));

    internal static string? FromHost(string host)
    {
        foreach (var (h, name) in Sites)
            if (host == h || host.EndsWith("." + h)) return name;
        return host.StartsWith("www.") ? host[4..] : host;
    }

    internal static string? FromTabName(string tabName, string title)
    {
        string rest = title.Length >= 3 ? tabName.Replace(title, " ", StringComparison.OrdinalIgnoreCase) : tabName;
        foreach (var (name, pattern) in SiteTabPatterns)
            if (pattern.IsMatch(rest)) return name;
        return null;
    }

    private static List<Tab> ReadTabs(string browser)
    {
        var tabs = new List<Tab>();
        var pids = new HashSet<int>();
        foreach (var p in Process.GetProcessesByName(browser))
        {
            pids.Add(p.Id);
            p.Dispose();
        }

        var walker = TreeWalker.ControlViewWalker;
        for (var w = walker.GetFirstChild(AutomationElement.RootElement); w != null; w = walker.GetNextSibling(w))
        {
            try
            {
                if (!pids.Contains(w.Current.ProcessId)) continue;

                var names = new List<string>();
                string? host = null;
                Walk(w, 0, names, ref host);

                string window = w.Current.Name ?? "";
                var active = names.Where(n => window.StartsWith(StripState(n), StringComparison.Ordinal))
                                  .OrderByDescending(n => StripState(n).Length)
                                  .FirstOrDefault();
                foreach (var n in names)
                    tabs.Add(new Tab(n, n == active ? host : null));
                if (active == null && window.Length > 0)
                    tabs.Add(new Tab(window, host));
            }
            catch { }
        }
        return tabs;
    }

    internal static string StripState(string tabName)
    {
        foreach (var mark in StateMarks)
        {
            int i = tabName.IndexOf(mark, StringComparison.OrdinalIgnoreCase);
            if (i > 0) tabName = tabName[..i].TrimEnd(' ', ':', '-', '–');
        }
        return tabName;
    }

    private static void Walk(AutomationElement el, int depth, List<string> tabs, ref string? host)
    {
        if (depth > 14) return;
        var walker = TreeWalker.ControlViewWalker;
        for (var c = walker.GetFirstChild(el); c != null; c = walker.GetNextSibling(c))
        {
            var type = c.Current.ControlType;
            if (type == ControlType.TabItem)
            {
                if (!string.IsNullOrWhiteSpace(c.Current.Name)) tabs.Add(c.Current.Name);
            }
            else if (type == ControlType.Edit)
            {
                if (host == null && c.TryGetCurrentPattern(ValuePattern.Pattern, out var v))
                    host = HostOf(((ValuePattern)v).Current.Value);
            }
            else if (type != ControlType.Document)
            {
                Walk(c, depth + 1, tabs, ref host);
            }
        }
    }

    internal static string? HostOf(string address)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Contains(' ')) return null;
        if (!address.Contains("://")) address = "https://" + address;
        return Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http") && u.Host.Contains('.')
            ? u.Host.ToLowerInvariant()
            : null;
    }
}
