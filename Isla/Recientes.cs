using System;
using System.IO;
using System.Text.Json;

namespace Isla;

public sealed class Recents
{
    public sealed class AppEntry
    {
        public string App { get; set; } = "";
        public string Site { get; set; } = "";
        public string Url { get; set; } = "";
    }

    public AppEntry? Last { get; set; }

    private readonly object _gate = new();

    public static Recents Current { get; } = Load();

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla");

    private static string LocalFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isla");

    private static string FilePath => Path.Combine(Folder, "recientes.json");

    public static string IconCachePath => Path.Combine(LocalFolder, "last-icon.png");

    private static Recents Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var recents = JsonSerializer.Deserialize<Recents>(File.ReadAllText(FilePath)) ?? new Recents();
                // Versiones anteriores a la 1.4.4 podían guardar aquí un juego o un launcher.
                if (recents.Last != null && !AudioSources.IsSupported(recents.Last.App))
                {
                    recents.Last = null;
                    ClearCachedIcon();
                }
                return recents;
            }
        }
        catch (Exception error) { Log.Error("Recientes: leer", error); }
        return new Recents();
    }

    private void SaveLocked()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception error) { Log.Error("Recientes: guardar", error); }
    }

    public static void ClearCachedIcon()
    {
        try
        {
            if (File.Exists(IconCachePath)) File.Delete(IconCachePath);
        }
        catch { }
    }

    public bool Remember(string app, string? site = null, string? url = null)
    {
        if (string.IsNullOrWhiteSpace(app)) return false;
        string cleanSite = site ?? "";
        string cleanUrl = url ?? "";
        lock (_gate)
        {
            if (Last != null && Last.App == app && Last.Site == cleanSite && Last.Url == cleanUrl)
                return false;

            Last = new AppEntry { App = app, Site = cleanSite, Url = cleanUrl };
            ClearCachedIcon();
            SaveLocked();
            return true;
        }
    }
}
