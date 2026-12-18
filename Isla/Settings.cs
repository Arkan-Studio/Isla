using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Isla;

public sealed class Settings
{
    public double Scale { get; set; } = 1.0;
    public string Position { get; set; } = "Center";
    public string Monitor { get; set; } = "Primary";
    public double TopOffset { get; set; } = 0;
    public bool ArtBackground { get; set; } = true;
    public double BackdropDim { get; set; } = 60;
    public bool WavesFromArt { get; set; } = true;
    public bool Clock24h { get; set; } = true;

    public bool OpenOnHover { get; set; } = false;
    public double CollapseDelay { get; set; } = 0.3;
    public bool PeekOnTrackChange { get; set; } = false;
    public double PeekSeconds { get; set; } = 3;
    public bool HideInFullscreen { get; set; } = true;
    public bool WheelVolume { get; set; } = true;
    public double WheelStep { get; set; } = 2;
    public bool VolumeNotice { get; set; } = true;
    public bool HideWindowsVolume { get; set; } = true;
    public bool ShelfDragOpen { get; set; } = true;
    public string TuckMode { get; set; } = "Never";
    public bool AlwaysPresent { get; set; } = true;
    public bool GlobalHotkeys { get; set; } = false;
    public bool IgnoreVideoPlatforms { get; set; } = true;
    public string YouTubeMode { get; set; } = "MusicOnly";

    public bool BatteryNotices { get; set; } = true;
    public bool AudioDeviceNotices { get; set; } = true;
    public bool TimerSound { get; set; } = true;

    public double LyricsSize { get; set; } = 14;
    public double LyricsOffset { get; set; } = 1.2;
    public double WordLyricsOffset { get; set; } = 1.2;

    public bool LyricsSide { get; set; }
    public bool Welcomed { get; set; }
    public string Language { get; set; } = "es";

    // Consultas externas: se eligen en el instalador y en Ajustes
    public bool OnlineLyrics { get; set; } = true;
    public bool SiteIcons { get; set; } = true;
    public bool CheckUpdates { get; set; } = true;
    public string LastUpdateCheckUtc { get; set; } = "";
    public string LatestVersion { get; set; } = "";
    public string LastUpdatePromptUtc { get; set; } = "";
    public string SkippedVersion { get; set; } = "";
    public string LastRunVersion { get; set; } = "";

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public static Settings Current { get; private set; } = Load();
    public static event Action<bool>? Changed;

    private static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla", "ajustes.json");

    private static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception error) { Log.Error("Ajustes: leer", error); }
        return new Settings();
    }

    public static void Save(bool previewVisual = false)
    {
        Write();
        Changed?.Invoke(previewVisual);
    }

    public static void NotifyChanged(bool previewVisual = false) => Changed?.Invoke(previewVisual);

    public static void Write()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(Current, IndentedJson));
        }
        catch (Exception error) { Log.Error("Ajustes: guardar", error); }
    }

    public static void Reset()
    {
        bool welcomed = Current.Welcomed;
        string language = Current.Language;
        Current = new Settings
        {
            Welcomed = welcomed, Language = language,
            OnlineLyrics = Current.OnlineLyrics, SiteIcons = Current.SiteIcons, CheckUpdates = Current.CheckUpdates,
            LastUpdateCheckUtc = Current.LastUpdateCheckUtc, LatestVersion = Current.LatestVersion,
            LastUpdatePromptUtc = Current.LastUpdatePromptUtc, SkippedVersion = Current.SkippedVersion,
            LastRunVersion = Current.LastRunVersion
        };
        Save(previewVisual: true);
    }
}

internal static class AtomicFile
{
    public static void WriteAllText(string path, string content)
    {
        string dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        string tmp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, content);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    public static void Write(string path, Action<Stream> write)
    {
        string dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        string tmp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var file = File.Create(tmp)) write(file);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}

public static class TrackOffsets
{
    private static readonly object Gate = new();

    private static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla", "desfases.json");

    private static readonly Dictionary<string, double> Values = Load();

    private static Dictionary<string, double> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception error) { Log.Error("Desfases: leer", error); }
        return new();
    }

    public static double Get(string track) { lock (Gate) return Values.TryGetValue(track, out var v) ? v : 0; }

    public static void Set(string track, double seconds)
    {
        lock (Gate)
        {
            if (seconds == 0) Values.Remove(track); else Values[track] = seconds;
            try { AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(Values)); }
            catch (Exception error) { Log.Error("Desfases: guardar", error); }
        }
    }
}
