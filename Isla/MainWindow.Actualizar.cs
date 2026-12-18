using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Isla;

public partial class MainWindow
{
    // Se mira cada media hora si toca; la consulta a GitHub sigue siendo una al día.
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private bool _updateBusy;

    private void StartUpdateChecks()
    {
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromMinutes(30);
            await OfferUpdateIfDueAsync();
        };
        _updateTimer.Start();
        UpdateFlow.Changed += OnUpdateChanged;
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
            UpdateFlow.Sync();
            if (!SettingsOpen) OfferUpdate(release); // Con los ajustes abiertos, se ve en su cabecera.
        }
        catch (Exception error) { Log.Error("Actualizaciones: aviso", error); }
        finally { _updateBusy = false; }
    }

    private UpdateStage _updateShown;

    private void OnUpdateChanged()
    {
        bool changed = _updateShown != UpdateFlow.Stage, finished = _updateShown == UpdateStage.Downloading;
        _updateShown = UpdateFlow.Stage;
        if (!changed) return;
        if (SettingsOpen) { UpdateBubble(); PlaceCard(); }
        // La descarga terminó con los ajustes recogidos: se avisa bajo la píldora.
        else if (finished && UpdateFlow.Stage is UpdateStage.Ready or UpdateStage.Failed && !_fullscreen && _guide == null) OfferDownloaded();
    }

    /// <summary>Con los ajustes abiertos, la isla deja libre el lado de la cabecera donde va la actualización.</summary>
    private bool HeaderBusy => SettingsOpen && UpdateFlow.Visible;

    /// <summary>Aviso de versión nueva bajo la píldora. La descarga sigue en la cabecera de los ajustes.</summary>
    internal void OfferUpdate(ReleaseInfo release)
    {
        if (UpdateFlow.Busy || UpdateFlow.Stage == UpdateStage.Ready) return;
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
                UpdateFlow.Sync();
                CloseCard();
            }),
            (Loc.T("Más tarde", "Later"), CloseCard),
            (direct ? Loc.T("Actualizar", "Update") : Loc.T("Descargar", "Download"), () =>
            {
                CloseCard();
                if (direct) OpenSettings();
                _ = UpdateFlow.DownloadAsync();
            }));
        card.Show();
        PlaceCard();
    }

    private void OfferDownloaded()
    {
        bool ready = UpdateFlow.Stage == UpdateStage.Ready;
        ShowCard(CloseCard);
        if (_card is not { } card) return;
        if (ready)
            card.Describe("CheckGeo",
                Loc.T($"Isla {UpdateFlow.Version} está lista para instalar", $"Isla {UpdateFlow.Version} is ready to install"),
                Loc.T("Windows te pedirá permiso. Isla se cerrará un momento y volverá a abrirse sola.",
                      "Windows will ask for permission. Isla closes for a moment and reopens by itself."));
        else
            card.Describe("RefreshGeo",
                Loc.T("No se pudo descargar la actualización", "The update couldn't be downloaded"),
                Loc.T("Isla sigue funcionando como siempre. Revisa tu conexión e inténtalo de nuevo.",
                      "Isla keeps working as usual. Check your connection and try again."));
        card.Buttons(null, (Loc.T("Más tarde", "Later"), CloseCard),
            (ready ? Loc.T("Instalar", "Install") : Loc.T("Reintentar", "Try again"), () =>
            {
                CloseCard();
                _ = ready ? UpdateFlow.InstallAsync() : UpdateFlow.DownloadAsync();
            }));
        card.Show();
        PlaceCard();
    }
}
