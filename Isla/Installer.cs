using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;

namespace Isla;

/// <summary>
/// Registra Isla en "Aplicaciones" de Windows (con su opción de desinstalar) y hace la desinstalación.
/// </summary>
internal static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Isla";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";

    /// <summary>Si Isla está instalada en Archivos de programa, se mantiene al día su ficha en Aplicaciones.</summary>
    public static void RegisterIfInstalled()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (exe == null) return;
            string dir = Path.GetDirectoryName(exe)!;
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!dir.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase)) return;

            using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
            key.SetValue("DisplayName", "Isla");
            key.SetValue("DisplayIcon", $"\"{exe}\",0");
            key.SetValue("DisplayVersion", Version);
            key.SetValue("Publisher", "Isla");
            key.SetValue("Comments", "Control de reproducción inspirado en la Dynamic Island");
            key.SetValue("InstallLocation", dir);
            key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            long kb = new DirectoryInfo(dir).GetFiles().Sum(f => f.Length) / 1024;
            key.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
            if (key.GetValue("InstallDate") == null) key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        }
        catch (Exception error) { Log.Error("Registrar en Aplicaciones", error); }
    }

    /// <summary>Desinstala: quita el inicio automático, el acceso directo, los datos y la carpeta.</summary>
    public static void Uninstall()
    {
        var answer = MessageBox.Show("¿Quieres desinstalar Isla?\n\nSe borrarán también tus ajustes y las letras guardadas.",
            "Desinstalar Isla", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        // Cerrar la isla si está abierta
        int self = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("Isla"))
        {
            using (p)
            {
                if (p.Id == self) continue;
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
        }

        try { using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true); run?.DeleteValue("Isla", false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Isla.lnk"));
        TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla"));
        TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isla"));

        // La carpeta del programa necesita permiso de administrador y no puede borrarse mientras
        // este proceso sigue abierto: se borra desde una consola aparte, un momento después de cerrar.
        string? dir = Path.GetDirectoryName(Environment.ProcessPath ?? "");
        bool inProgramFiles = !string.IsNullOrEmpty(dir) &&
            dir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase);

        MessageBox.Show(inProgramFiles
                ? "Isla se desinstaló.\n\nAl cerrar este mensaje se borra la carpeta del programa (Windows te pedirá permiso)."
                : "Isla se desinstaló.",
            "Desinstalar Isla", MessageBoxButton.OK, MessageBoxImage.Information);

        if (inProgramFiles)
        {
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{dir}\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
            }
            catch
            {
                MessageBox.Show($"No se pudo borrar la carpeta:\n{dir}\nPuedes borrarla a mano.", "Desinstalar Isla");
            }
        }
    }

    private static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
    private static void TryDeleteDir(string d) { try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { } }
}
