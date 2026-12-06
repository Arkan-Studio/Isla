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
    // ───────────────────────── Letra ─────────────────────────

    private void Lyrics_Click(object sender, RoutedEventArgs e) => SetLyricsOpen(!_lyricsOpen);

    private void Collapse_Click(object sender, RoutedEventArgs e)
    {
        SetLyricsOpen(false);
        _mouseOver = false;
        SetExpanded(false);
    }

    private void SetLyricsOpen(bool open)
    {
        if (_lyricsOpen == open) return;
        _lyricsOpen = open;

        LyricsPane.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        LyricsBtn.Foreground = open ? ModeOn : LyricsBtnOffFg;
        LyricsDot.Visibility = open ? Visibility.Visible : Visibility.Hidden;

        _shrinkTimer.Stop();
        if (open) { Width = WindowLyricsW * S.Scale; PlaceWindow(); }
        else _shrinkTimer.Start(); // achica la ventana cuando termine la animación

        if (open)
        {
            _peekTimer.Stop();
            _collapseTimer.Stop();
            SetExpanded(true, force: true);
            UpdateRenderLoop();
            _ = LoadLyricsAsync();
        }
        else
        {
            SetExpanded(_expanded, force: true);
            UpdateRenderLoop();
            if (!_mouseOver) { _collapseTimer.Stop(); _collapseTimer.Start(); }
        }
    }

    private async Task LoadLyricsAsync()
    {
        string key = _trackKey;
        if (key == _lyricsKey && _lyrics != null) { _activeLine = -2; return; }
        _lyricsKey = key;
        _lyrics = null;
        _scrollHoldUntil = 0;
        OffsetBox.Visibility = Visibility.Collapsed;
        _lyricBlocks.Clear();
        LyricsStack.Children.Clear();
        LyricsShift.BeginAnimation(TranslateTransform.YProperty, null);
        LyricsShift.Y = 0;
        _activeLine = -2;
        LyricsStatus.Text = "Buscando letra…";
        LyricsStatus.Visibility = Visibility.Visible;

        // Justo al cambiar de canción la duración que se conoce aún puede ser la anterior, y de ella
        // depende elegir la versión de la letra: se espera un momento antes de buscarla
        if (!LyricsService.IsStored(_title, _artist, _album))
        {
            await Task.Delay(700);
            if (key != _trackKey || key != _lyricsKey) return;
            RefreshTimeline();
        }

        var result = await LyricsService.GetAsync(_title, _artist, _album, _duration.TotalSeconds);
        if (key != _trackKey) return;

        if (result == null)
        {
            LyricsStatus.Text = "No encontré la letra de esta canción";
            _lyricsKey = "";
            return;
        }
        if (result.Instrumental || result.Lines.Count == 0)
        {
            LyricsStatus.Text = "♪  Instrumental  ♪";
            return;
        }

        if (result.Synced)
            result = new LyricsResult { Lines = LyricsService.WithGaps(result.Lines), Synced = true };
        _lyrics = result;
        _lyricsByWord = result.Lines.Any(l => l.Words != null);
        _lyricBlocks.Clear();
        LyricsStack.Children.Clear();
        LyricsStatus.Visibility = Visibility.Collapsed;
        _trackOffset = TrackOffsets.Get(key);
        OffsetBox.Visibility = result.Synced ? Visibility.Visible : Visibility.Collapsed;
        ShowTrackOffset();

        foreach (var line in result.Lines)
        {
            bool empty = string.IsNullOrWhiteSpace(line.Text);
            var tb = new LyricText(
                empty ? (result.Synced ? "♪" : "") : line.Text,
                (FontFamily)FindResource(result.Synced ? "SFBold" : "SFSemibold"),
                result.Synced ? FontWeights.Bold : FontWeights.SemiBold,
                result.Synced ? S.LyricsSize : S.LyricsSize - 1.5,
                result.Synced ? LyricDim : Color.FromArgb(0xD9, 255, 255, 255),
                result.Synced ? line : null)
            {
                Margin = new Thickness(0, result.Synced ? 4 : 2, 0, result.Synced ? 4 : 2),
            };
            if (result.Synced)
            {
                var t = line.Time;
                tb.Cursor = Cursors.Hand;
                tb.MouseLeftButtonUp += async (_, _) => { _scrollHoldUntil = 0; await SeekAsync(t); };
            }
            _lyricBlocks.Add(tb);
            LyricsStack.Children.Add(tb);
        }

        LyricsShift.Y = SnapY(result.Synced ? LyricsArea.ActualHeight * 0.4 : 10);
    }

    private void UpdateLyrics()
    {
        if (!_lyricsOpen || _lyrics == null || !_lyrics.Synced || _lyricBlocks.Count == 0) return;

        var pos = LyricsPosition();
        int idx = -1;
        var lines = _lyrics.Lines;
        for (int i = 0; i < lines.Count && lines[i].Time <= pos; i++) idx = i;
        if (idx != _activeLine)
        {
            // La línea que suena en blanco (o llenándose palabra a palabra), el resto en gris
            for (int i = 0; i < _lyricBlocks.Count; i++)
            {
                var line = _lyricBlocks[i];
                if (i != idx) line.StopSinging(LyricDim, TimeSpan.FromMilliseconds(350));
                else if (line.Fills) { line.FadeTo(LyricDim, TimeSpan.FromMilliseconds(220)); line.Sing(pos); }
                else line.FadeTo(Colors.White, TimeSpan.FromMilliseconds(220));
            }
            _activeLine = idx;
            _needScroll = true;
        }

        // Si se está leyendo otra parte con la rueda, no se le mueve la letra
        if (!_needScroll || Environment.TickCount64 < _scrollHoldUntil) return;
        _needScroll = false;

        var target = _lyricBlocks[Math.Max(idx, 0)];

        LyricsStack.UpdateLayout();
        double top = target.TranslatePoint(new Point(0, 0), LyricsStack).Y;
        double y = SnapY(LyricsArea.ActualHeight * 0.4 - (top + target.ActualHeight / 2));
        ScrollLyricsTo(y);
    }

    /// <summary>
    /// La letra de LRCLIB suele ir atrasada respecto a lo que se oye: se adelanta lo que diga Ajustes,
    /// más la corrección propia de esta canción.
    /// </summary>
    private TimeSpan LyricsPosition() => CurrentPosition() + TimeSpan.FromSeconds(
        (_lyricsByWord ? S.WordLyricsOffset : S.LyricsOffset) + _trackOffset);

    private void SingActiveLine()
    {
        if (_lyrics is { Synced: true } && _activeLine >= 0 && _activeLine < _lyricBlocks.Count)
            _lyricBlocks[_activeLine].Sing(LyricsPosition());
    }

    private void OffsetUp_Click(object sender, RoutedEventArgs e) => SetTrackOffset(_trackOffset + 0.1);
    private void OffsetDown_Click(object sender, RoutedEventArgs e) => SetTrackOffset(_trackOffset - 0.1);
    private void OffsetReset_Click(object sender, RoutedEventArgs e) => SetTrackOffset(0);

    private void SetTrackOffset(double seconds)
    {
        _trackOffset = Math.Round(Math.Clamp(seconds, -15, 15), 1);
        TrackOffsets.Set(_lyricsKey, _trackOffset);
        _scrollHoldUntil = 0;
        _activeLine = -2;
        ShowTrackOffset();
    }

    private void ShowTrackOffset() =>
        OffsetText.Text = (_trackOffset > 0 ? "+" : "") + _trackOffset.ToString("0.0");

    /// <summary>
    /// Mientras la isla se abre, el área de la letra todavía está creciendo: si la línea activa se
    /// centró con la altura de ese momento, queda demasiado arriba. Al cambiar de tamaño se recoloca.
    /// </summary>
    private void LyricsArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.HeightChanged) return;
        LyricsMask.EndPoint = new Point(0, e.NewSize.Height);
        _activeLine = -2;
    }

    /// <summary>Redondea a píxeles reales de pantalla para que el texto no quede a medio píxel (borroso).</summary>
    private double SnapY(double y)
    {
        double s = VisualTreeHelper.GetDpi(this).DpiScaleY * S.Scale;
        return Math.Round(y * s) / s;
    }

    /// <summary>
    /// Desliza la letra y, al terminar, suelta la animación: WPF dibuja el texto en movimiento con
    /// menos calidad, y si la animación queda "sostenida" la letra nunca vuelve a verse nítida.
    /// </summary>
    private void ScrollLyricsTo(double y)
    {
        var anim = new DoubleAnimation(y, TimeSpan.FromMilliseconds(500))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        anim.Completed += (_, _) =>
        {
            if (LyricsShift.HasAnimatedProperties && Math.Abs(LyricsShift.Y - y) > 0.01) return; // la reemplazó otra
            LyricsShift.BeginAnimation(TranslateTransform.YProperty, null);
            LyricsShift.Y = y;
        };
        LyricsShift.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private void Lyrics_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_lyricBlocks.Count == 0) return;
        double current = LyricsShift.Y;
        LyricsShift.BeginAnimation(TranslateTransform.YProperty, null);
        double minY = Math.Min(0, LyricsArea.ActualHeight * 0.5 - LyricsStack.ActualHeight);
        LyricsShift.Y = SnapY(Math.Clamp(current + e.Delta * 0.6, minY, LyricsArea.ActualHeight * 0.4));
        _scrollHoldUntil = Environment.TickCount64 + 4000; // 4 s sin tocar y vuelve a seguir la canción
        _needScroll = true;
    }
}
