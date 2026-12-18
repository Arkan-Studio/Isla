using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;

namespace Isla;

/// <summary>
/// Actualización desde la propia Isla, sin pasar por el instalador. La abre la versión nueva en el mismo
/// sitio y con el mismo tamaño que los ajustes; reemplaza los archivos, abre Isla y se recoge en la píldora.
/// </summary>
public partial class UpdaterWindow : Window
{
    /// <summary>La ventana ya se ve: la Isla anterior puede cerrarse.</summary>
    internal const string ReadyEvent = "Isla.DynamicIsland.UpdaterReady";
    /// <summary>La Isla nueva ya está en pantalla.</summary>
    internal const string BackEvent = "Isla.DynamicIsland.Back";

    private static readonly DependencyProperty FoldProperty = DependencyProperty.Register(
        "Fold", typeof(double), typeof(UpdaterWindow), new PropertyMetadata(0.0, (d, _) => ((UpdaterWindow)d).ApplyFold()));

    private readonly Rect _panel;
    private bool _busy = true, _started;

    /// <param name="args">--update [x y ancho alto], en unidades de WPF.</param>
    internal UpdaterWindow(string[] args)
    {
        InitializeComponent();
        _panel = ParsePlace(args) ?? DefaultPlace();
        Left = _panel.X - SettingsWindow.Side;
        Top = _panel.Y - SettingsWindow.Above;
        Width = _panel.Width + 2 * SettingsWindow.Side;
        Height = _panel.Height + SettingsWindow.Above + SettingsWindow.Below;
        Scene.Margin = new Thickness(SettingsWindow.Side, SettingsWindow.Above, 0, 0);
        Scene.Width = _panel.Width;
        Scene.Height = _panel.Height;
        ApplyFold();

        Closing += (_, e) => e.Cancel = _busy;
        ContentRendered += async (_, _) =>
        {
            if (_started) return;
            _started = true;
            Activate();
            Signal(ReadyEvent);
            await RunAsync();
        };
    }

    internal static string Place(Rect panel) => string.Join(' ',
        new[] { panel.X, panel.Y, panel.Width, panel.Height }.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)));

    private static Rect? ParsePlace(string[] args)
    {
        int at = Array.IndexOf(args, Installer.UpdateArg);
        if (at < 0 || args.Length < at + 5) return null;
        var n = new double[4];
        for (int i = 0; i < 4; i++)
            if (!double.TryParse(args[at + 1 + i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]) || !double.IsFinite(n[i])) return null;
        return n[2] is >= 360 and <= 4000 && n[3] is >= 300 and <= 4000 ? new Rect(n[0], n[1], n[2], n[3]) : null;
    }

    /// <summary>La 1.4.0 no dice dónde estaban sus ajustes: se calcula igual que allí.</summary>
    private static Rect DefaultPlace()
    {
        var area = SystemParameters.WorkArea;
        double width = Math.Min(1040, area.Width - 24), top = area.Top + 6 + Settings.Current.TopOffset;
        double x = Settings.Current.Position switch
        {
            "Left" => area.Left + 12,
            "Right" => area.Right - 12 - width,
            _ => area.Left + (area.Width - width) / 2
        };
        return new Rect(x, top, width, Math.Max(360, Math.Min(760, area.Bottom - top - 18)));
    }

    /// <summary>Avisa a la otra copia, si está esperando.</summary>
    internal static void Signal(string name)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var handle)) return;
            using (handle) handle.Set();
        }
        catch (Exception error) { Log.Error("Actualización: avisar", error); }
    }

    private async Task RunAsync()
    {
        while (true)
        {
            string reason;
            try
            {
                await UpdateAsync();
                await OpenIslaAsync();
                return;
            }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223)
            {
                reason = Loc.T("Windows necesita tu permiso para reemplazar los archivos. Elige «Sí» cuando lo pregunte.",
                               "Windows needs your permission to replace the files. Choose Yes when it asks.");
            }
            catch (Exception error)
            {
                Log.Error("Actualización: instalar", error);
                reason = Loc.T("No se pudieron reemplazar los archivos. Tu versión sigue funcionando como siempre.",
                               "The files couldn't be replaced. Your version still works as usual.");
            }
            if (!await Scene.AskRetryAsync(reason))
            {
                await OpenIslaAsync();
                return;
            }
            Scene.Reset();
        }
    }

    private async Task UpdateAsync()
    {
        Scene.Report(0.06);
        await Task.Run(CloseIsla);
        bool autoStart = Installer.StartsWithWindows;
        Scene.Report(0.14, Loc.T("Windows te pedirá permiso para continuar.", "Windows will ask for permission to continue."));
        await Task.Delay(650); // Se alcanza a leer antes de que Windows pregunte

        using (var elevated = Installer.StartElevated(new WindowInteropHelper(this).Handle))
        {
            Scene.Report(0.22, Loc.T("Reemplazando los archivos…", "Replacing files…"));
            await FollowAsync(elevated);
            if (elevated.ExitCode != 0) throw new IOException($"La copia terminó con el código {elevated.ExitCode}.");
        }

        Scene.Report(0.84, Loc.T("Conservando tus ajustes…", "Keeping your settings…"));
        await Task.Run(() =>
        {
            Installer.RemoveLegacyInstall();
            string exe = Installer.DefaultInstallExe;
            if (autoStart) Installer.SetAutoStartFor(exe, true);
            Installer.CreateShortcut(Installer.StartMenuShortcut, exe, "Isla by Arkan");
            if (File.Exists(Installer.DesktopShortcut)) Installer.CreateShortcut(Installer.DesktopShortcut, exe, "Isla by Arkan");
        });
        await Task.Delay(450);
    }

    /// <summary>La Isla anterior se cierra sola al ver esta ventana; si no lo hace, se cierra aquí.</summary>
    private static void CloseIsla()
    {
        for (int i = 0; i < 20 && Installer.IsRunning; i++) Thread.Sleep(100);
        Installer.StopRunningInstances();
    }

    private async Task FollowAsync(Process elevated)
    {
        string staging = Path.Combine(Installer.DefaultInstallDir, Installer.StagingFileName);
        long total = new FileInfo(Environment.ProcessPath!).Length;
        var exited = elevated.WaitForExitAsync();
        while (await Task.WhenAny(exited, Task.Delay(120)) != exited)
        {
            try
            {
                var file = new FileInfo(staging);
                if (file.Exists && total > 0) Scene.Report(0.22 + 0.5 * Math.Min(1, (double)file.Length / total));
            }
            catch (IOException) { }
        }
    }

    private async Task OpenIslaAsync()
    {
        Scene.Report(0.92, Loc.T("Abriendo Isla…", "Opening Isla…"));
        using var back = new EventWaitHandle(false, EventResetMode.AutoReset, BackEvent);
        try
        {
            string exe = Installer.InstalledExe ?? throw new FileNotFoundException("Isla.exe");
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose();
            await Task.Run(() => back.WaitOne(TimeSpan.FromSeconds(20)));
        }
        catch (Exception error) { Log.Error("Actualización: abrir Isla", error); }
        Scene.Report(1);
        await Task.Delay(520);
        FoldIntoPill();
    }

    private void FoldIntoPill()
    {
        Scene.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(170)));
        var fold = new DoubleAnimation(1, TimeSpan.FromMilliseconds(460))
        {
            BeginTime = TimeSpan.FromMilliseconds(110),
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseInOut }
        };
        fold.Completed += (_, _) =>
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
            fade.Completed += (_, _) => { _busy = false; Close(); };
            BeginAnimation(OpacityProperty, fade);
        };
        BeginAnimation(FoldProperty, fold);
    }

    /// <summary>0: panel completo. 1: el sitio de la píldora.</summary>
    private void ApplyFold()
    {
        double t = (double)GetValue(FoldProperty), scale = Settings.Current.Scale;
        double pillW = 290 * scale, pillH = 46 * scale;
        double w = _panel.Width + (pillW - _panel.Width) * t, h = _panel.Height + (pillH - _panel.Height) * t;
        double x = Settings.Current.Position switch { "Left" => 0, "Right" => _panel.Width - w, _ => (_panel.Width - w) / 2 };
        double radius = Math.Min(SettingsWindow.PanelRadius + (pillH / 2 - SettingsWindow.PanelRadius) * t, h / 2);
        foreach (var shape in new[] { Shade, Shell })
        {
            shape.Margin = new Thickness(SettingsWindow.Side + x, SettingsWindow.Above, 0, 0);
            shape.Width = w;
            shape.Height = h;
            shape.CornerRadius = new CornerRadius(radius);
        }
    }
}
