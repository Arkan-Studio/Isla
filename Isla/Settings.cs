using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Isla;

/// <summary>Preferencias de Isla. Se guardan en %APPDATA%\Isla\ajustes.json.</summary>
public sealed class Settings
{
    // Apariencia
    public double Scale { get; set; } = 1.0;              // 0.9 / 1.0 / 1.15
    public string Position { get; set; } = "Center";      // Left / Center / Right
    public double TopOffset { get; set; } = 0;            // separación extra del borde superior (px)
    public bool ArtBackground { get; set; } = true;       // carátula difuminada de fondo
    public double BackdropDim { get; set; } = 60;         // 0..100: cuánto se oscurece el fondo
    public bool WavesFromArt { get; set; } = true;        // ondas del color de la carátula (si no, blancas)

    // Comportamiento
    public bool OpenOnHover { get; set; } = false;        // si no, se abre con clic
    public double CollapseDelay { get; set; } = 0.3;      // segundos antes de cerrarse al salir el ratón
    public bool PeekOnTrackChange { get; set; } = false;  // se abre un momento al cambiar de canción
    public double PeekSeconds { get; set; } = 3;
    public bool HideInFullscreen { get; set; } = true;
    public bool WheelVolume { get; set; } = true;         // la rueda del ratón cambia el volumen
    public double WheelStep { get; set; } = 2;            // % por paso de rueda
    public bool HideWindowsVolume { get; set; } = true;   // la isla reemplaza al medidor de Windows
    public string TuckMode { get; set; } = "Never";      // Never / Maximized / Always: esconder al ras del borde

    // Actividades
    public bool BatteryNotices { get; set; } = true;      // avisos al conectar el cargador y con batería baja

    // Letra
    public double LyricsSize { get; set; } = 14;
    public double LyricsOffset { get; set; } = 1.2;       // segundos que se adelanta la letra
    public double WordLyricsOffset { get; set; } = 1.2;   // lo mismo para la letra palabra por palabra

    // ───────── Guardado ─────────

    public static Settings Current { get; private set; } = Load();
    public static event Action? Changed;

    private static string FilePath =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla", "ajustes.json");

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

    /// <summary>Guarda y avisa a la isla para que aplique el cambio al momento.</summary>
    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception error) { Log.Error("Ajustes: guardar", error); }
        Changed?.Invoke();
    }

    public static void Reset()
    {
        Current = new Settings();
        Save();
    }
}

/// <summary>Ajuste de sincronización de cada canción. Se guarda en %APPDATA%\Isla\desfases.json.</summary>
public static class TrackOffsets
{
    private static string FilePath =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla", "desfases.json");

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

    public static double Get(string track) => Values.TryGetValue(track, out var v) ? v : 0;

    public static void Set(string track, double seconds)
    {
        if (seconds == 0) Values.Remove(track); else Values[track] = seconds;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Values));
        }
        catch (Exception error) { Log.Error("Desfases: guardar", error); }
    }
}
