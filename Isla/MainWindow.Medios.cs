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
    // ───────────────────────── Medios (Windows) ─────────────────────────

    private async Task InitMediaAsync()
    {
        try
        {
            _manager = await SessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => Dispatcher.InvokeAsync(PickSession);
            _manager.SessionsChanged += (_, _) => Dispatcher.InvokeAsync(WatchAllSessions);
            WatchAllSessions();
        }
        catch (Exception error)
        {
            Log.Error("Medios: conectar con Windows", error);
            UpdateVisibility();
        }
    }

    /// <summary>Escucha a todas las apps con audio para cambiar a la que empiece a sonar (Apple Music, navegador, Spotify…).</summary>
    private void WatchAllSessions()
    {
        if (_manager == null) return;
        foreach (var s in _watched) s.PlaybackInfoChanged -= OnAnyPlaybackChanged;
        _watched.Clear();
        foreach (var s in _manager.GetSessions())
        {
            s.PlaybackInfoChanged += OnAnyPlaybackChanged;
            _watched.Add(s);
        }
        PickSession();
    }

    private void OnAnyPlaybackChanged(Session s, PlaybackInfoChangedEventArgs e) => Dispatcher.InvokeAsync(PickSession);

    private static bool IsPlaying(Session s)
    {
        try { return s.GetPlaybackInfo()?.PlaybackStatus == PlaybackStatus.Playing; }
        catch { return false; }
    }

    private void PickSession()
    {
        if (_manager == null) return;
        var all = _manager.GetSessions().ToList();

        Session? current = _session == null ? null : all.FirstOrDefault(x => ReferenceEquals(x, _session));
        Session? pick =
            (current != null && IsPlaying(current) ? current : null)   // la que ya suena se queda
            ?? all.FirstOrDefault(IsPlaying)                          // si no, cualquiera que esté sonando
            ?? current                                                 // si nada suena, la última usada
            ?? _manager.GetCurrentSession()
            ?? all.FirstOrDefault();

        AttachSession(pick);
    }

    private void AttachSession(Session? s)
    {
        if (ReferenceEquals(_session, s)) { RefreshPlayback(); return; }

        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _session.TimelinePropertiesChanged -= OnTimelineChanged;
        }

        _session = s;

        if (_session != null)
        {
            // El cambio de play/pausa ya llega por WatchAllSessions (vigila todas las sesiones)
            _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }

        // Otra app distinta: la barra empieza de cero (dentro de la misma app se mantiene entre canciones)
        _duration = TimeSpan.Zero;
        _positionUpdated = default;
        PosText.Text = "0:00";
        EndText.Text = "-0:00";
        SetFillNow(0);
        _siteName = null;
        _siteKey = "";

        _ = RefreshMediaAsync();
        _ = LoadSourceNameAsync(_session?.SourceAppUserModelId);
        RefreshModes();
        RefreshPlayback();
        RefreshTimeline();
    }

    private void OnMediaPropertiesChanged(Session s, MediaPropertiesChangedEventArgs e) =>
        Dispatcher.InvokeAsync(async () => await RefreshMediaAsync());

    private void OnTimelineChanged(Session s, TimelinePropertiesChangedEventArgs e) =>
        Dispatcher.InvokeAsync(RefreshTimeline);

    private async Task RefreshMediaAsync()
    {
        var s = _session;
        if (s == null)
        {
            MediaMaybeGone();
            return;
        }
        int seq = ++_refreshSeq; // si llega un aviso más nuevo, este se descarta

        try
        {
            var p = await s.TryGetMediaPropertiesAsync();
            if (!ReferenceEquals(s, _session) || seq != _refreshSeq) return;

            string title = p?.Title ?? "";
            string artist = string.IsNullOrWhiteSpace(p?.Artist) ? (p?.AlbumArtist ?? "") : p!.Artist;
            string album = p?.AlbumTitle ?? "";

            // Apple Music manda "Artista — Álbum" en el campo del artista
            int dash = artist.IndexOf(" — ", StringComparison.Ordinal);
            if (dash > 0)
            {
                if (string.IsNullOrWhiteSpace(album)) album = artist[(dash + 3)..].Trim();
                artist = artist[..dash].Trim();
            }

            var (art, artHash) = p?.Thumbnail != null ? await LoadThumbnailAsync(p.Thumbnail) : (null, "");
            if (!ReferenceEquals(s, _session) || seq != _refreshSeq) return;

            // Datos vacíos = la app está cambiando de canción: se mantiene la anterior en pantalla
            if (string.IsNullOrWhiteSpace(title) && art == null)
            {
                MediaMaybeGone();
                return;
            }
            _mediaGoneTimer.Stop();

            _title = title; _artist = artist; _album = album;

            string key = title + "|" + artist;
            bool changed = key != _trackKey;
            bool firstTrack = _trackKey == "";
            // Con las teclas o desde la app no se sabe qué se pulsó: volver a la de antes es "anterior"
            if (changed && !firstTrack) NoteDirection(key);

            FadeSwapText(TitleText, string.IsNullOrWhiteSpace(title) ? "Reproduciendo" : title);
            FadeSwapText(ArtistText, artist);
            ArtistText.Visibility = string.IsNullOrWhiteSpace(artist) ? Visibility.Collapsed : Visibility.Visible;
            FadeSwapText(CompactTitle, string.IsNullOrWhiteSpace(title) ? "Reproduciendo" : title);
            FadeSwapText(CompactArtist, artist);
            CompactArtist.Visibility = ArtistText.Visibility;

            // Solo se funde si la imagen es distinta de la que se ve (la app avisa varias veces por canción)
            string artKey = art != null ? artHash : "none";
            if (artKey != _artKey)
            {
                _artKey = artKey;
                ArtSmallPlaceholder.Visibility = ArtBigPlaceholder.Visibility =
                    art == null ? Visibility.Visible : Visibility.Collapsed;
                Brush? small = art != null ? new ImageBrush(art) { Stretch = Stretch.UniformToFill } : null;
                CrossFade(ArtSmallSlot, small, 450);
                CrossFade(ArtBigSlot, small, 450);
                var blurred = art != null ? BlurredBackdrop(art) : null;
                CrossFade(BackdropSlot, blurred != null
                    ? new ImageBrush(blurred) { Stretch = Stretch.UniformToFill }
                    : null, 900);
                _artLight = blurred != null ? Lightness(blurred) : 0;
                ApplyDim(900);
                _artAccent = art != null ? AccentFrom(art) : Colors.White;
                SetAccent(WaveColor());
            }

            _hasMedia = true;

            _trackKey = key;
            _ = DetectSiteAsync(s, title);

            UpdateVisibility();
            if (changed && !firstTrack) AnimateSkip(restart: false);
            if (changed) RecheckSoon();
            if (changed && _lyricsOpen) _ = LoadLyricsAsync();
            else if (changed && !firstTrack && _hasMedia && _shown) Peek();
        }
        catch (Exception error)
        {
            // La app de origen puede cerrarse en medio de la lectura; solo se apunta
            Log.Error("Medios: leer la canción", error);
        }
    }

    /// <summary>Apple Music a veces manda la carátula correcta un poco después del título: se vuelve a mirar.</summary>
    private void RecheckSoon()
    {
        _recheckTimer.Stop();
        _recheckTimer.Start();
    }

    /// <summary>Solo se oculta la isla si sigue sin haber música pasados 2 segundos.</summary>
    private void MediaMaybeGone()
    {
        if (!_hasMedia) { UpdateVisibility(); return; }
        if (!_mediaGoneTimer.IsEnabled) _mediaGoneTimer.Start();
    }

    private void RefreshPlayback()
    {
        var info = _session?.GetPlaybackInfo();
        _playing = info?.PlaybackStatus == PlaybackStatus.Playing;

        _playGeo ??= (Geometry)FindResource("PlayGeo");
        _pauseGeo ??= (Geometry)FindResource("PauseGeo");
        if (_playing != _shownPlaying)
        {
            _shownPlaying = _playing;
            SwapPlayIcon();
            AnimateArtForPlayback(_playing);
            QueueCompactPlayback();
        }
        PrevBtn.IsEnabled = info?.Controls.IsPreviousEnabled ?? false;
        NextBtn.IsEnabled = info?.Controls.IsNextEnabled ?? false;
        PlayBtn.IsEnabled = info != null && (info.Controls.IsPlayPauseToggleEnabled || info.Controls.IsPlayEnabled || info.Controls.IsPauseEnabled);

        UpdateProgress();
        UpdateRenderLoop();
    }

    private void RefreshTimeline()
    {
        var t = _session?.GetTimelineProperties();
        if (t == null)
        {
            _duration = TimeSpan.Zero;
        }
        else
        {
            if (t.LastUpdatedTime > _positionUpdated && t.Position < TimeSpan.FromSeconds(2.5)
                && _duration > TimeSpan.Zero && CurrentPosition() > TimeSpan.FromSeconds(4))
                ConfirmRestart();
            _position = t.Position;
            _duration = t.EndTime - t.StartTime;
            _positionUpdated = t.LastUpdatedTime;
        }
        UpdateProgress();
    }

    private TimeSpan CurrentPosition()
    {
        var pos = _position;
        if (_playing)
        {
            var elapsed = DateTimeOffset.Now - _positionUpdated;
            if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromHours(12)) pos += elapsed;
        }
        if (_duration > TimeSpan.Zero && pos > _duration) pos = _duration;
        return pos < TimeSpan.Zero ? TimeSpan.Zero : pos;
    }

    private void UpdateProgress(bool animate = true)
    {
        if (_progDragging) return; // no pisar la vista previa mientras se arrastra
        if (!_expanded) return;    // cerrada no se ve: se actualiza al abrirse

        // Entre canciones la duración llega a 0 por un instante: la barra se queda
        // donde está y solo se recalcula cuando llega la duración nueva.
        if (_duration <= TimeSpan.Zero) return;

        var pos = CurrentPosition();
        PosText.Text = Format(pos);
        EndText.Text = "-" + Format(_duration - pos);
        SyncFill(pos, animate);
    }

    private bool _fillRunning;   // el relleno avanza solo (canción sonando)
    private long _fillSlideUntil; // mientras se desliza tras un salto, no se interrumpe

    /// <summary>
    /// El relleno avanza de forma continua hasta el final de la canción con una animación lineal,
    /// en lugar de dar saltos cada medio segundo. Solo se recalcula si se desvía de lo que
    /// informa la app (pausa, adelantar, cambio de canción). Los saltos grandes se deslizan.
    /// </summary>
    private void SyncFill(TimeSpan pos, bool slideBigJumps)
    {
        double w = ProgressTrack.ActualWidth;
        if (w <= 0 || _duration <= TimeSpan.Zero) return;

        double min = ProgressFill.Height;
        double total = _duration.TotalSeconds;
        double At(double seconds) => Math.Clamp(w * seconds / total, min, w);

        double now = At(pos.TotalSeconds);
        double current = ProgressFill.Width; // valor animado actual
        bool valid = !double.IsNaN(current);

        // Ya va bien encaminado (o está terminando de deslizarse): no se toca, así no hay tirones
        bool sameState = _fillRunning == _playing;
        if (valid && sameState && Math.Abs(now - current) < 3) return;
        if (sameState && Environment.TickCount64 < _fillSlideUntil) return;

        var anim = new DoubleAnimationUsingKeyFrames();
        double t0 = 0;
        if (slideBigJumps && valid)
        {
            // Corrección o salto: se desliza (0,3 s si es pequeño, 0,45 s si es grande)
            // hasta donde estará la canción en ese momento; nunca salta de golpe
            t0 = Math.Abs(now - current) >= 20 ? 0.45 : 0.3;
            _fillSlideUntil = Environment.TickCount64 + (long)(t0 * 1000);
            double landing = _playing ? At(pos.TotalSeconds + t0) : now;
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(landing, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t0)),
                new CubicEase { EasingMode = EasingMode.EaseInOut }));
        }
        else
        {
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(now, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        }

        double remaining = total - pos.TotalSeconds - t0;
        if (_playing && remaining > 0)
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(w, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t0 + remaining))));

        ProgressFill.BeginAnimation(WidthProperty, anim);
        _fillRunning = _playing;
    }

    /// <summary>Pone el relleno en un ancho fijo, sin animación.</summary>
    private void SetFillNow(double width)
    {
        ProgressFill.BeginAnimation(WidthProperty, null);
        ProgressFill.Width = width;
        _fillRunning = false;
        _fillSlideUntil = 0;
    }

    private static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private static async Task<(BitmapSource? Image, string Hash)> LoadThumbnailAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var ras = await reference.OpenReadAsync();
            using var src = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(ms.GetBuffer().AsSpan(0, (int)ms.Length)));
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 160;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return (bmp, hash);
        }
        catch
        {
            return (null, "");
        }
    }
}
