using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace Isla;

/// <summary>
/// Cuando el audio viene de un navegador, Windows solo dice "Chrome". Aquí se averigua la página
/// (YouTube, Netflix…) leyendo los nombres de las pestañas y la barra de direcciones mediante la
/// accesibilidad de Windows. Todo se queda en este equipo.
/// </summary>
internal static class BrowserSite
{
    // Dominio → nombre. Los más concretos van primero (music.youtube.com antes que youtube.com)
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

    // Así marca el navegador la pestaña que está sonando
    private static readonly string[] AudioMarks =
        { "reproducción de audio", "reproduciendo audio", "audio playing", "playing audio" };

    private sealed record Tab(string Name, string? Host);

    /// <summary>Nombre del proceso si la app de origen es un navegador; si no, null.</summary>
    private static string? BrowserProcess(string aumid)
    {
        string id = aumid.ToLowerInvariant();
        if (id.Contains("msedge")) return "msedge";
        if (id.Contains("chrome")) return "chrome";
        if (id.Contains("brave")) return "brave";
        if (id.Contains("opera")) return "opera";
        // Firefox se identifica con un código en vez de su nombre
        if (id.Contains("firefox") || id == "308046b0af4a39cb") return "firefox";
        return null;
    }

    public static bool IsBrowser(string aumid) => BrowserProcess(aumid) != null;

    /// <summary>La página que reproduce <paramref name="title"/>, o null si no se puede saber.</summary>
    public static string? Detect(string aumid, string title)
    {
        string? browser = BrowserProcess(aumid);
        if (browser == null) return null;
        try
        {
            var tabs = ReadTabs(browser);

            // 1) La pestaña que lleva el título de lo que suena (mejor si además está marcada con audio)
            var match = title.Length >= 3
                ? tabs.Where(t => t.Name.Contains(title, StringComparison.OrdinalIgnoreCase))
                      .OrderByDescending(HasAudio).ThenByDescending(t => t.Host != null)
                      .FirstOrDefault()
                : null;

            // 2) Si ninguna lo lleva, la única que está sonando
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

    private static string? FromHost(string host)
    {
        foreach (var (h, name) in Sites)
            if (host == h || host.EndsWith("." + h)) return name;
        return host.StartsWith("www.") ? host[4..] : host; // página desconocida: su dirección
    }

    /// <summary>Pestañas en segundo plano: solo hay el nombre ("Vídeo - YouTube: reproducción de audio").</summary>
    private static string? FromTabName(string tabName, string title)
    {
        // Se quita el título para no confundirse con un vídeo que hable de otra página
        string rest = title.Length >= 3 ? tabName.Replace(title, " ", StringComparison.OrdinalIgnoreCase) : tabName;
        foreach (var name in Sites.Select(s => s.Name).Distinct().OrderByDescending(n => n.Length))
        {
            if (name is "X" or "Max") continue; // demasiado cortos para fiarse del nombre
            if (Regex.IsMatch(rest, @"(^|[-|–—•·]\s+)" + Regex.Escape(name) + @"(?=$|\s*:|\s+[-|–—])",
                    RegexOptions.IgnoreCase))
                return name;
        }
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

                // El título de la ventana es el de la pestaña activa: a ella pertenece la dirección.
                // (A pantalla completa no hay pestañas y solo queda este título.)
                string window = w.Current.Name ?? "";
                var active = names.Where(n => window.StartsWith(StripState(n), StringComparison.Ordinal))
                                  .OrderByDescending(n => StripState(n).Length)
                                  .FirstOrDefault();
                foreach (var n in names)
                    tabs.Add(new Tab(n, n == active ? host : null));
                if (active == null && window.Length > 0)
                    tabs.Add(new Tab(window, host));
            }
            catch { } // la ventana se cerró mientras se leía
        }
        return tabs;
    }

    /// <summary>Quita lo que el navegador añade al nombre de la pestaña (audio, memoria…).</summary>
    private static string StripState(string tabName)
    {
        foreach (var mark in AudioMarks.Concat(new[] { "uso de memoria", "memory usage" }))
        {
            int i = tabName.IndexOf(mark, StringComparison.OrdinalIgnoreCase);
            if (i > 0) tabName = tabName[..i].TrimEnd(' ', ':', '-', '–');
        }
        return tabName;
    }

    /// <summary>Recorre los controles de la ventana sin entrar en el contenido de las páginas.</summary>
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

    /// <summary>La barra muestra la dirección sin "https://"; si es una búsqueda a medio escribir, null.</summary>
    private static string? HostOf(string address)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Contains(' ')) return null;
        if (!address.Contains("://")) address = "https://" + address;
        return Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http") && u.Host.Contains('.')
            ? u.Host.ToLowerInvariant()
            : null;
    }
}
