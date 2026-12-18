using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace Isla;

internal static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Isla";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    internal static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";

    private static string DefaultLocalProgramsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

    internal static string DefaultInstallDir => Path.Combine(DefaultLocalProgramsDir, "Isla");
    internal static string DefaultInstallExe => Path.Combine(DefaultInstallDir, "Isla.exe");
    internal static string StartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Isla.lnk");
    internal static string DesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Isla.lnk");

    internal static bool IsAlreadyInstalled() => File.Exists(DefaultInstallExe);

    internal static bool ShouldRunInstaller(string[] args, string? processPath)
    {
        if (args.Length > 0 && args[0] == "--install") return true;
        if (string.IsNullOrWhiteSpace(processPath)) return false;
        string name = Path.GetFileNameWithoutExtension(processPath);
        return name.Contains("Setup", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Instalador", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnderRoot(string fullDir, string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return false;
        string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrEmpty(normalizedRoot)) return false;
        string prefix = normalizedRoot + Path.DirectorySeparatorChar;
        return fullDir.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSafeInstallDir(string? dir, string? programFilesOverride = null, bool requireExe = true, string? localProgramsOverride = null)
    {
        if (string.IsNullOrWhiteSpace(dir)) return false;
        try
        {
            string fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Path.GetFileName(fullDir).Equals("Isla", StringComparison.OrdinalIgnoreCase)) return false;

            string pf = programFilesOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string localPrograms = localProgramsOverride ?? (programFilesOverride != null ? "" : DefaultLocalProgramsDir);

            bool allowedRoot = IsUnderRoot(fullDir, pf) || IsUnderRoot(fullDir, localPrograms);
            if (!allowedRoot) return false;
            if (requireExe && !File.Exists(Path.Combine(fullDir, "Isla.exe"))) return false;
            return true;
        }
        catch { return false; }
    }

    private static bool RequiresElevation(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return false;
        try
        {
            string fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return IsUnderRoot(fullDir, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        }
        catch { return false; }
    }

    public static void RegisterIfInstalled()
    {
        if (Environment.ProcessPath is { } exe) Register(exe);
    }

    internal static void Register(string exe)
    {
        try
        {
            string? dir = Path.GetDirectoryName(exe);
            if (!IsSafeInstallDir(dir)) return;

            using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
            key.SetValue("DisplayName", "Isla");
            key.SetValue("DisplayIcon", $"\"{exe}\",0");
            key.SetValue("DisplayVersion", Version);
            key.SetValue("Publisher", "Arkan");
            key.SetValue("Comments", "Isla by Arkan · Control de reproducción para Windows");
            key.SetValue("InstallLocation", dir!);
            key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            long kb = new DirectoryInfo(dir!).GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024;
            key.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
            if (key.GetValue("InstallDate") == null) key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        }
        catch (Exception error) { Log.Error("Registrar en Aplicaciones", error); }
    }

    internal static void SetAutoStartFor(string exe, bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key == null) return;
            if (enable) key.SetValue("Isla", $"\"{exe}\"");
            else key.DeleteValue("Isla", false);
        }
        catch (Exception error) { Log.Error("Instalador: inicio automático", error); }
    }

    internal static void StopRunningInstances()
    {
        int self = Environment.ProcessId;
        for (int pass = 0; pass < 2; pass++)
        {
            bool killedAny = false;
            foreach (var p in Process.GetProcessesByName("Isla"))
            {
                using (p)
                {
                    if (p.Id == self) continue;
                    try
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                        killedAny = true;
                    }
                    catch { }
                }
            }
            if (!killedAny) break;
            System.Threading.Thread.Sleep(150);
        }
    }

    internal static void CreateShortcut(string shortcutPath, string targetPath, string description)
    {
        string? dir = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(Path.GetDirectoryName(targetPath) ?? "");
            link.SetDescription(description);
            link.SetIconLocation(targetPath, 0);
            ((IPersistFile)link).Save(shortcutPath, false);
        }
        finally
        {
            if (Marshal.IsComObject(link)) Marshal.ReleaseComObject(link);
        }
    }

    internal static bool PerformUninstall(bool keepUserData)
    {
        StopRunningInstances();

        try { using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true); run?.DeleteValue("Isla", false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        TryDelete(StartMenuShortcut);
        TryDelete(DesktopShortcut);

        if (!keepUserData)
        {
            TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla"));
            TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isla"));
        }

        string? dir = Path.GetDirectoryName(Environment.ProcessPath ?? "");
        bool safeDir = IsSafeInstallDir(dir);
        bool needsAdmin = safeDir && RequiresElevation(dir);

        if (safeDir)
        {
            try
            {
                string command = $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{dir}\"";
                // La caché de extracción está en uso por este mismo proceso: se borra después, junto con la carpeta.
                if (BundleExtractRoot() is { } extractRoot) command += $" & rmdir /s /q \"{extractRoot}\"";
                var psi = new ProcessStartInfo("cmd.exe", command)
                {
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                if (needsAdmin) psi.Verb = "runas";
                Process.Start(psi)?.Dispose();
            }
            catch (Exception error)
            {
                Log.Error("Desinstalar: borrar carpeta", error);
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Carpeta donde .NET extrae el ejecutable autoextraíble (%TEMP%\.net\Isla), o null si Isla
    /// no se está ejecutando desde esa caché (compilación normal o ruta de extracción personalizada).
    /// </summary>
    private static string? BundleExtractRoot()
    {
        try
        {
            var current = new DirectoryInfo(Path.GetFullPath(AppContext.BaseDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var root = current.Parent;
            if (root?.Parent is null) return null;
            if (!root.Name.Equals("Isla", StringComparison.OrdinalIgnoreCase)) return null;
            if (!root.Parent.Name.Equals(".net", StringComparison.OrdinalIgnoreCase)) return null;
            return root.FullName;
        }
        catch { return null; }
    }

    /// <summary>Borra las extracciones de versiones anteriores y conserva solo la que está en uso.</summary>
    internal static void CleanStaleBundleExtractions()
    {
        string? root = BundleExtractRoot();
        if (root is null) return;
        string current = Path.GetFullPath(AppContext.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        try
        {
            foreach (string dir in Directory.GetDirectories(root))
            {
                if (string.Equals(Path.GetFullPath(dir), current, StringComparison.OrdinalIgnoreCase)) continue;
                TryDeleteDir(dir);
            }
        }
        catch (Exception error) { Log.Error("Limpiar extracciones antiguas", error); }
    }

    private static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
    private static void TryDeleteDir(string d) { try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { } }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
