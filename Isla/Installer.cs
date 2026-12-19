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

    /// <summary>Instalación para todo el equipo: C:\Program Files\Isla (requiere permisos de administrador).</summary>
    internal static string DefaultInstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Isla");
    internal static string DefaultInstallExe => Path.Combine(DefaultInstallDir, "Isla.exe");

    /// <summary>Ubicación por usuario que usaban las versiones 1.1.0 y 1.1.1; se migra al instalar.</summary>
    internal static string LegacyInstallDir => Path.Combine(DefaultLocalProgramsDir, "Isla");
    internal static string LegacyInstallExe => Path.Combine(LegacyInstallDir, "Isla.exe");

    internal static string StartMenuShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Isla.lnk");
    internal static string DesktopShortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Isla.lnk");

    /// <summary>Argumento del proceso elevado que copia los archivos y registra Isla en Windows.</summary>
    internal const string ElevatedInstallArg = "--install-files";
    /// <summary>Lo abre Isla al actualizarse: muestra UpdaterWindow en lugar del instalador.</summary>
    internal const string UpdateArg = "--update";
    internal const string StagingFileName = "Isla.exe.installing";

    /// <summary>Ejecutable instalado (nueva ubicación o la antigua por usuario), o null.</summary>
    internal static string? InstalledExe =>
        File.Exists(DefaultInstallExe) ? DefaultInstallExe : File.Exists(LegacyInstallExe) ? LegacyInstallExe : null;

    internal static bool IsAlreadyInstalled() => InstalledExe != null;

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
        // En Program Files el registro (HKLM) lo hace el instalador elevado; Isla corre sin permisos.
        if (Environment.ProcessPath is { } exe && !RequiresElevation(Path.GetDirectoryName(exe))) Register(exe);
    }

    internal static void Register(string exe)
    {
        try
        {
            string? dir = Path.GetDirectoryName(exe);
            if (!IsSafeInstallDir(dir)) return;

            RegistryKey hive = RequiresElevation(dir) ? Registry.LocalMachine : Registry.CurrentUser;
            using var key = hive.CreateSubKey(UninstallKey);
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

    internal static bool StartsWithWindows
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue("Isla") != null;
            }
            catch { return false; }
        }
    }

    internal static bool IsRunning
    {
        get
        {
            var running = Process.GetProcessesByName("Isla");
            foreach (var p in running) p.Dispose();
            return running.Length > 0;
        }
    }

    /// <summary>
    /// Abre este mismo ejecutable con permisos de administrador para escribir en Program Files.
    /// Si se cancela el aviso de Windows lanza Win32Exception 1223 y no se ha modificado nada.
    /// </summary>
    internal static Process StartElevated(IntPtr owner = default)
    {
        string source = Environment.ProcessPath ?? throw new InvalidOperationException("No se pudo localizar el ejecutable.");
        return Process.Start(new ProcessStartInfo(source, $"{ElevatedInstallArg} {Environment.ProcessId}")
        {
            UseShellExecute = true,
            Verb = "runas",
            ErrorDialogParentHandle = owner,
        }) ?? throw new InvalidOperationException("No se pudo iniciar la instalación.");
    }

    /// <param name="keepPid">Proceso que no debe cerrarse (la ventana del instalador), además del actual.</param>
    internal static void StopRunningInstances(int keepPid = -1)
    {
        int self = Environment.ProcessId;
        for (int pass = 0; pass < 2; pass++)
        {
            bool killedAny = false;
            foreach (var p in Process.GetProcessesByName("Isla"))
            {
                using (p)
                {
                    if (p.Id == self || p.Id == keepPid) continue;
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
        // Al terminarlas a la fuerza no llegan a devolver el panel de volumen de Windows.
        WindowsVolumeFlyout.Restore();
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

    /// <summary>
    /// Proceso elevado (Isla Setup.exe --install-files): copia el ejecutable a Program Files y registra
    /// Isla en "Aplicaciones instaladas". El resto (accesos directos, inicio automático, abrir Isla) lo
    /// hace el instalador sin permisos, para que todo quede a nombre del usuario.
    /// </summary>
    internal static int RunElevatedInstall(int installerPid)
    {
        try
        {
            string source = Environment.ProcessPath ?? throw new InvalidOperationException("No se pudo localizar el ejecutable.");
            string targetDir = DefaultInstallDir;
            string targetExe = DefaultInstallExe;
            StopRunningInstances(installerPid);
            Directory.CreateDirectory(targetDir);

            if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(targetExe), StringComparison.OrdinalIgnoreCase))
            {
                // Se copia a un archivo provisional (el instalador lee su tamaño para mostrar el progreso).
                string staging = Path.Combine(targetDir, StagingFileName);
                File.Copy(source, staging, overwrite: true);
                File.Move(staging, targetExe, overwrite: true);
                CopyCompanionFilesIfAny(source, targetDir);
            }

            Register(targetExe);
            return 0;
        }
        catch (Exception error)
        {
            Log.Error("Instalador elevado: copiar archivos", error);
            return 1;
        }
    }

    /// <summary>Solo en compilaciones de desarrollo (no single-file): copia las DLL que acompañan al ejecutable.</summary>
    private static void CopyCompanionFilesIfAny(string sourceExe, string targetDir)
    {
        string? sourceDir = Path.GetDirectoryName(sourceExe);
        if (string.IsNullOrEmpty(sourceDir)) return;
        if (!File.Exists(Path.Combine(sourceDir, "Isla.deps.json"))) return;
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            string name = Path.GetFileName(file);
            if (name.Equals(Path.GetFileName(sourceExe), StringComparison.OrdinalIgnoreCase)) continue;
            if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Copy(file, Path.Combine(targetDir, name), overwrite: true); } catch { }
        }
    }

    /// <summary>
    /// Quita la instalación por usuario de versiones anteriores (%LOCALAPPDATA%\Programs\Isla).
    /// Los datos del usuario (%APPDATA%\Isla) se conservan.
    /// </summary>
    internal static void RemoveLegacyInstall()
    {
        if (!Directory.Exists(LegacyInstallDir)) return;
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (run?.GetValue("Isla") is string value && value.Contains(LegacyInstallDir, StringComparison.OrdinalIgnoreCase))
                run.DeleteValue("Isla", false);
        }
        catch { }
        TryDeleteDir(LegacyInstallDir);
    }

    private static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";

    internal static bool PerformUninstall(bool keepUserData)
    {
        string? dir = Path.GetDirectoryName(Environment.ProcessPath ?? "");
        bool safeDir = IsSafeInstallDir(dir);
        bool needsAdmin = safeDir && RequiresElevation(dir);

        // Primero lo que necesita permisos: si el usuario cancela el aviso de Windows, no se toca nada.
        // El script espera a que este proceso termine (sus archivos están en uso) y luego borra.
        if (safeDir)
        {
            var script = new StringBuilder();
            script.Append($"Wait-Process -Id {Environment.ProcessId} -ErrorAction SilentlyContinue; ");
            script.Append($"Remove-Item -LiteralPath {PsQuote(dir!)} -Recurse -Force -ErrorAction SilentlyContinue; ");
            if (needsAdmin)
                script.Append($"Remove-Item -LiteralPath {PsQuote(@"HKLM:\" + UninstallKey)} -Recurse -Force -ErrorAction SilentlyContinue; ");
            // La caché de extracción (%TEMP%\.net\Isla) también está en uso por este proceso.
            if (BundleExtractRoot() is { } extractRoot)
                script.Append($"Remove-Item -LiteralPath {PsQuote(extractRoot)} -Recurse -Force -ErrorAction SilentlyContinue; ");

            try
            {
                var psi = new ProcessStartInfo("powershell.exe",
                    $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{script.ToString().Replace("\"", "\\\"")}\"")
                {
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                if (needsAdmin) psi.Verb = "runas";
                Process.Start(psi)?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode == 1223)
            {
                throw new InvalidOperationException(Loc.T(
                    "Se necesita permiso de administrador para quitar Isla de Archivos de programa.",
                    "Administrator permission is required to remove Isla from Program Files."));
            }
        }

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
