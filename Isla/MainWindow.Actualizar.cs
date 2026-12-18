using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Isla;

public partial class MainWindow
{
    // Se mira cada media hora si toca; la consulta a GitHub sigue siendo una al día.
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private CancellationTokenSource? _updateDownload;
    private bool _updateBusy;

    private void StartUpdateChecks()
    {
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromMinutes(30);
            await OfferUpdateIfDueAsync();
        };
        _updateTimer.Start();
        _ = Task.Run(UpdateCheck.CleanDownloads);

        string previous = S.LastRunVersion;
        if (previous == Installer.Version) return;
        S.LastRunVersion = Installer.Version;
        Settings.Write();
        if (Version.TryParse(previous, out var before) && Version.TryParse(Installer.Version, out var now) && now > before)
            ShowNotice("CheckGeo", -1, false, Green, "Isla", Loc.T($"Actualizada a {now}", $"Updated to {now}"), 5);
    }

    private async Task OfferUpdateIfDueAsync()
    {
        if (_updateBusy || _card != null) return;
        _updateBusy = true;
        try
        {
            var release = await UpdateCheck.DueAsync();
            // En pantalla completa o con otra tarjeta abierta se espera a la siguiente vuelta.
            if (release == null || _fullscreen || _card != null) return;
            S.LastUpdatePromptUtc = DateTime.UtcNow.ToString("o");
            Settings.Write();
            OfferUpdate(release);
        }
        catch (Exception error) { Log.Error("Actualizaciones: aviso", error); }
        finally { _updateBusy = false; }
    }

    /// <summary>Muestra la tarjeta de actualización (aviso diario o botón de Ajustes).</summary>
    internal void OfferUpdate(ReleaseInfo release)
    {
        if (_updateDownload != null) return;
        _guide = null;
        ShowCard(CloseCard);
        if (_card is not { } card) return;
        card.Describe("SparkleGeo",
            Loc.T($"Isla {release.Version} está disponible", $"Isla {release.Version} is available"),
            Loc.T($"Tienes la {Installer.Version}. Te recomendamos actualizar: tus ajustes y letras se conservan.",
                  $"You have {Installer.Version}. We recommend updating: your settings and lyrics are kept."));
        card.Notes(release.Notes);
        bool direct = UpdateCheck.CanInstall && release.Url.Length > 0;
        card.Buttons(
            (Loc.T("Omitir esta versión", "Skip this version"), () =>
            {
                S.SkippedVersion = release.Version.ToString();
                Settings.Write();
                CloseCard();
            }),
            (Loc.T("Más tarde", "Later"), CloseCard),
            (direct ? Loc.T("Actualizar", "Update") : Loc.T("Descargar", "Download"), () =>
            {
                if (direct) _ = InstallUpdateAsync(release);
                else { CloseCard(); AppLinks.Open(AppLinks.DownloadUrl); }
            }));
        card.Show();
        PlaceCard();
    }

    private async Task InstallUpdateAsync(ReleaseInfo release)
    {
        if (_updateDownload != null || _card is not { } card) return;
        using var cancel = new CancellationTokenSource();
        _updateDownload = cancel;
        card.Closed += (_, _) => { if (ReferenceEquals(_updateDownload, cancel)) cancel.Cancel(); };
        string title = Loc.T($"Descargando Isla {release.Version}", $"Downloading Isla {release.Version}");
        card.Notes(null);
        card.Progress(0);
        card.Describe("RefreshGeo", title, Loc.T("Puedes seguir usando Isla mientras tanto.", "You can keep using Isla in the meantime."));
        card.Buttons((Loc.T("Cancelar", "Cancel"), CloseCard), null, null);
        try
        {
            string setup = await UpdateCheck.DownloadAsync(release, new Progress<double>(v => card.Progress(v)), cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            // El instalador pide permiso, cierra esta copia, reemplaza los archivos y vuelve a abrir Isla.
            Process.Start(new ProcessStartInfo(setup, Installer.UpdateArg) { UseShellExecute = true })?.Dispose();
            _updateDownload = null;
            if (ReferenceEquals(_card, card)) CloseCard();
        }
        catch (Exception error)
        {
            _updateDownload = null;
            if (cancel.IsCancellationRequested) return;
            Log.Error("Actualizaciones: descargar", error);
            if (!ReferenceEquals(_card, card)) return;
            card.Progress(null);
            card.Describe("RefreshGeo",
                Loc.T("No se pudo actualizar", "The update didn't go through"),
                Loc.T("Isla sigue funcionando como siempre. Revisa tu conexión e inténtalo de nuevo, o descarga el instalador desde la web.",
                      "Isla keeps working as usual. Check your connection and try again, or download the installer from the website."));
            card.Buttons((Loc.T("Cerrar", "Close"), CloseCard),
                (Loc.T("Ir a la web", "Open website"), () => { CloseCard(); AppLinks.Open(AppLinks.DownloadUrl); }),
                (Loc.T("Reintentar", "Try again"), () => { _ = InstallUpdateAsync(release); }));
        }
    }
}
