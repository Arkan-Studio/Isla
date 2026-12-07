using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Media.Control;
using Windows.Storage.Streams;
using IAsyncOperationBool = Windows.Foundation.IAsyncOperation<bool>;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Isla;

using Session = GlobalSystemMediaTransportControlsSession;
using SessionManager = GlobalSystemMediaTransportControlsSessionManager;
using PlaybackStatus = GlobalSystemMediaTransportControlsSessionPlaybackStatus;

public partial class MainWindow
{
    // ───────────────────────── Ajustes ─────────────────────────

    /// <summary>Aplica las preferencias guardadas (al arrancar y cada vez que cambian en Ajustes).</summary>
    private void ApplySettings()
    {
        var s = S;

        // Tamaño y posición
        IslandZoom.ScaleX = IslandZoom.ScaleY = s.Scale;
        Height = 266 * s.Scale;
        if (!_shrinkTimer.IsEnabled) Width = (_lyricsOpen ? WindowLyricsW : WindowW) * s.Scale;
        Island.HorizontalAlignment = s.Position switch
        {
            "Left" => HorizontalAlignment.Left,
            "Right" => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        Island.Margin = new Thickness(s.Position == "Left" ? 12 : 0, 6, s.Position == "Right" ? 12 : 0, 0);
        BubbleZoom.ScaleX = BubbleZoom.ScaleY = s.Scale;
        // El asa y la franja quedan centradas sobre la isla cerrada
        double side = 12 + (CompactW * s.Scale - TuckHandle.Width) / 2;
        double zoneSide = 12 + (CompactW * s.Scale - RevealZone.Width) / 2;
        TuckHandle.HorizontalAlignment = RevealZone.HorizontalAlignment = Island.HorizontalAlignment;
        TuckHandle.Margin = new Thickness(s.Position == "Left" ? side : 0, 2, s.Position == "Right" ? side : 0, 0);
        RevealZone.Margin = new Thickness(s.Position == "Left" ? Math.Max(0, zoneSide) : 0, 0, s.Position == "Right" ? Math.Max(0, zoneSide) : 0, 0);
        UpdateBubble();
        if (s.TuckMode == "Never" && _tucked) SetTucked(false);
        PlaceWindow();

        // Fondo
        BackdropSlot.Visibility = s.ArtBackground ? Visibility.Visible : Visibility.Collapsed;
        ApplyDim(0);

        // Ondas
        SetAccent(WaveColor());

        // Tiempos
        _collapseTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.05, s.CollapseDelay));
        _peekTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.5, s.PeekSeconds));

        // Letra: si cambió el tamaño se vuelve a armar
        if (_appliedLyricsSize != s.LyricsSize)
        {
            bool first = _appliedLyricsSize == 0;
            _appliedLyricsSize = s.LyricsSize;
            if (!first)
            {
                _lyricsKey = "";
                if (_lyricsOpen) _ = LoadLyricsAsync();
            }
        }
        _activeLine = -2; // recalcula la línea activa con la nueva sincronización

        if (_fullscreen && !s.HideInFullscreen) { _fullscreen = false; UpdateVisibility(); }
    }

    private Color WaveColor() => S.WavesFromArt ? _artAccent : Color.FromRgb(240, 240, 240);

    /// <summary>Al tocar un ajuste, la isla se abre un momento para ver el resultado.
    /// (El medidor de Windows se actualiza solo en el siguiente latido.)</summary>
    private void PreviewChange()
    {
        if (!_shown || !_hasMedia || _mouseOver || _lyricsOpen) return;
        if (_tucked) SetTucked(false);
        SetExpanded(true);
        _peekTimer.Stop();
        _peekTimer.Start();
    }

    /// <summary>
    /// Botón "Mostrar la píldora": la recupera si quedó escondida al borde, tapada, fuera de sitio
    /// o sin enterarse de la música. Sin música, se muestra un momento para ver que está ahí.
    /// </summary>
    internal void ShowIsland()
    {
        _fullscreen = false;
        PlaceWindow();
        BringIslandToTop();
        SetTucked(false);
        WatchAllSessions();

        if (_hasMedia)
        {
            _shown = false; // se repite la animación de entrada
            UpdateVisibility();
            SetExpanded(true);
            _peekTimer.Stop();
            _peekTimer.Start();
        }
        else
        {
            ShowNotice("", -1, false, Colors.White, "Isla", "Sin música", 4);
        }
    }

    internal void OpenSettings()
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow();
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // Que no salga en Alt+Tab ni robe el foco al hacer clic
        _hwnd = new WindowInteropHelper(this).Handle;
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);

        // Windows avisa al instante del cargador y del porcentaje (el aviso general de energía llega tarde)
        HwndSource.FromHwnd(_hwnd)?.AddHook(PowerHook);
        foreach (var id in new[] { Native.GUID_ACDC_POWER_SOURCE, Native.GUID_BATTERY_PERCENTAGE_REMAINING })
        {
            var guid = id;
            Native.RegisterPowerSettingNotification(_hwnd, ref guid, 0);
        }
    }

    private IntPtr PowerHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_POWERBROADCAST && (int)wParam == Native.PBT_POWERSETTINGCHANGE)
            Dispatcher.BeginInvoke(() => CheckPower());
        return IntPtr.Zero;
    }
}
