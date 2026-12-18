using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Isla;

internal enum UpdateStage { None, Checking, Current, CheckFailed, Available, Downloading, Ready, Launching, Failed }

/// <summary>
/// Estado de la actualización en curso. La cabecera de Ajustes, la fila de Sistema y la tarjeta de la isla
/// muestran lo mismo porque leen de aquí; la descarga sigue aunque el panel se recoja.
/// </summary>
internal static class UpdateFlow
{
    private static CancellationTokenSource? _download;
    private static string? _setup;

    public static UpdateStage Stage { get; private set; }
    public static double Progress { get; private set; }
    public static string Version => UpdateCheck.Latest?.Version.ToString() ?? Settings.Current.LatestVersion;

    /// <summary>Hay algo que enseñar en la cabecera de los ajustes.</summary>
    public static bool Visible => Stage != UpdateStage.None;
    public static bool Busy => Stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Launching;

    public static event Action? Changed;

    private static void Set(UpdateStage stage)
    {
        Stage = stage;
        Changed?.Invoke();
    }

    /// <summary>Refleja lo que ya se sabe, sin consultar la red.</summary>
    public static void Sync()
    {
        if (Busy || Stage is UpdateStage.Ready or UpdateStage.Failed) return;
        var s = Settings.Current;
        Set(UpdateCheck.UpdateAvailable && s.SkippedVersion != s.LatestVersion ? UpdateStage.Available : UpdateStage.None);
    }

    public static async Task CheckAsync()
    {
        if (Busy) return;
        var before = Stage;
        Set(UpdateStage.Checking);
        bool ok = await UpdateCheck.QueryAsync();
        if (before == UpdateStage.Ready && UpdateCheck.UpdateAvailable) { Set(UpdateStage.Ready); return; }
        var result = !ok ? UpdateStage.CheckFailed : UpdateCheck.UpdateAvailable ? UpdateStage.Available : UpdateStage.Current;
        Set(result);
        if (result == UpdateStage.Available) return;
        await Task.Delay(TimeSpan.FromSeconds(6));
        if (Stage == result) Set(UpdateStage.None);
    }

    /// <summary>Descarga y comprueba el instalador. Las copias portátiles van a la web.</summary>
    public static async Task DownloadAsync()
    {
        if (Busy) return;
        Progress = 0;
        Set(UpdateStage.Downloading);
        using var cancel = new CancellationTokenSource();
        _download = cancel;
        try
        {
            // Tras reiniciar Isla se conoce la versión, pero no dónde está su instalador.
            if (UpdateCheck.Latest == null && !await UpdateCheck.QueryAsync()) throw new InvalidOperationException("Sin conexión con GitHub.");
            cancel.Token.ThrowIfCancellationRequested();
            var release = UpdateCheck.Latest!;
            if (!UpdateCheck.CanInstall || release.Url.Length == 0)
            {
                AppLinks.Open(AppLinks.DownloadUrl);
                Set(UpdateStage.Available);
                return;
            }
            int shown = -1;
            _setup = await UpdateCheck.DownloadAsync(release, new Progress<double>(v =>
            {
                int percent = (int)(v * 100);
                if (percent == shown || Stage != UpdateStage.Downloading) return;
                shown = percent;
                Progress = v;
                Changed?.Invoke();
            }), cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            Progress = 1;
            Set(UpdateStage.Ready);
        }
        catch (Exception error)
        {
            if (!cancel.IsCancellationRequested) Log.Error("Actualizaciones: descargar", error);
            Set(cancel.IsCancellationRequested ? UpdateStage.Available : UpdateStage.Failed);
        }
        finally { _download = null; }
    }

    public static void Cancel() => _download?.Cancel();

    /// <summary>
    /// Los ajustes se funden a negro y la versión nueva abre encima una ventana idéntica. Cuando ya se ve,
    /// Isla se cierra; si no llega a abrirse, todo vuelve a como estaba.
    /// </summary>
    public static async Task InstallAsync()
    {
        if (Stage != UpdateStage.Ready || _setup == null) return;
        Set(UpdateStage.Launching);
        var island = Application.Current?.MainWindow as MainWindow;
        bool relieved = false;
        try
        {
            string place = island != null ? await island.CoverForUpdateAsync() : "";
            using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, UpdaterWindow.ReadyEvent);
            Native.AllowSetForegroundWindow(Native.ASFW_ANY);
            using var updater = Process.Start(new ProcessStartInfo(_setup, $"{Installer.UpdateArg} {place}") { UseShellExecute = true });
            relieved = await Task.Run(() =>
            {
                // La primera vez se descomprime en disco: puede tardar unos segundos.
                for (int i = 0; i < 120; i++)
                {
                    if (ready.WaitOne(500)) return true;
                    if (updater is { HasExited: true }) return false;
                }
                try { updater?.Kill(); } catch (Exception) { }
                return false;
            });
        }
        catch (Exception error) { Log.Error("Actualizaciones: abrir la versión nueva", error); }

        if (relieved)
        {
            if (island != null) island.Close();
            else Application.Current?.Shutdown();
            return;
        }
        island?.UncoverAfterUpdate();
        Set(UpdateStage.Ready);
    }
}
