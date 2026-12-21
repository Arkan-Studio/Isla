using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Isla;

using Session = GlobalSystemMediaTransportControlsSession;
using SessionManager = GlobalSystemMediaTransportControlsSessionManager;
using PlaybackStatus = GlobalSystemMediaTransportControlsSessionPlaybackStatus;

public partial class MainWindow
{
    private Session? _preferredSession;
    private CancellationTokenSource? _metaCts;

    private void CancelMetadataResolve()
    {
        if (_metaCts == null) return;
        try { _metaCts.Cancel(); } catch { }
        _metaCts.Dispose();
        _metaCts = null;
    }

    private async Task InitMediaAsync()
    {
        try
        {
            _manager = await SessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            _manager.SessionsChanged += OnSessionsChanged;
            WatchAllSessions();
        }
        catch (Exception error)
        {
            Log.Error("Medios: conectar con Windows", error);
            UpdateVisibility();
        }
    }

    private void CleanupMediaSessions()
    {
        if (_manager != null)
        {
            try
            {
                _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
                _manager.SessionsChanged -= OnSessionsChanged;
            }
            catch { }
            _manager = null;
        }
        foreach (var s in _watched)
        {
            try { s.PlaybackInfoChanged -= OnAnyPlaybackChanged; } catch { }
        }
        _watched.Clear();
        if (_session != null)
        {
            try
            {
                _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }
            catch { }
            _session = null;
        }
    }

    private void OnCurrentSessionChanged(SessionManager sender, CurrentSessionChangedEventArgs args) =>
        Dispatcher.InvokeAsync(PickSession);

    private void OnSessionsChanged(SessionManager sender, SessionsChangedEventArgs args) =>
        Dispatcher.InvokeAsync(WatchAllSessions);

    private void WatchAllSessions()
    {
        if (_manager == null) return;
        foreach (var s in _watched) s.PlaybackInfoChanged -= OnAnyPlaybackChanged;
        _watched.Clear();
        foreach (var s in _manager.GetSessions())
        {
            if (!IsSupported(s)) continue;
            s.PlaybackInfoChanged += OnAnyPlaybackChanged;
            _watched.Add(s);
        }
        PickSession();
    }

    private void OnAnyPlaybackChanged(Session s, PlaybackInfoChangedEventArgs e) => Dispatcher.InvokeAsync(PickSession);

    private static bool IsSupported(Session s)
    {
        try { return AudioSources.IsSupported(s.SourceAppUserModelId); }
        catch { return false; }
    }

    private static bool IsPlaying(Session s)
    {
        try { return s.GetPlaybackInfo()?.PlaybackStatus == PlaybackStatus.Playing; }
        catch { return false; }
    }

    private void PickSession()
    {
        if (_manager == null) return;
        Session? current = _session == null ? null : _watched.FirstOrDefault(x => ReferenceEquals(x, _session));
        Session? preferred = _preferredSession == null ? null : _watched.FirstOrDefault(x => ReferenceEquals(x, _preferredSession));
        if (preferred == null) _preferredSession = null;

        Session? pick =
            (current != null && IsPlaying(current) ? current : null)
            ?? _watched.FirstOrDefault(IsPlaying)
            ?? preferred
            ?? current
            ?? _watched.FirstOrDefault();

        AttachSession(pick);
        UpdateSessionSwitchUi();
    }

    private void UpdateSessionSwitchUi()
    {
        if (_watched.Count > 1 && _session != null)
        {
            int idx = _watched.FindIndex(x => ReferenceEquals(x, _session));
            SessionSwitchText.Text = $"{Math.Max(1, idx + 1)}/{_watched.Count} ›";
            SessionSwitchBtn.Visibility = Visibility.Visible;
        }
        else
        {
            SessionSwitchBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void SessionSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_watched.Count < 2) return;
        int cur = _session == null ? -1 : _watched.FindIndex(x => ReferenceEquals(x, _session));
        var next = _watched[(cur + 1) % _watched.Count];
        _preferredSession = next;
        AttachSession(next);
        UpdateSessionSwitchUi();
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
            _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }

        _duration = TimeSpan.Zero;
        _positionUpdated = default;
        PosText.Text = "0:00";
        EndText.Text = "-0:00";
        SetFillNow(0);
        _siteName = null;
        _siteKey = "";

        _ = RefreshMediaAsync();
        ShowSourceName(_session?.SourceAppUserModelId);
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
        int seq = ++_refreshSeq;

        try
        {
            var p = await s.TryGetMediaPropertiesAsync();
            if (!ReferenceEquals(s, _session) || seq != _refreshSeq) return;

            string rawTitle = p?.Title ?? "";
            var (rawArtist, album) = SplitArtist(p);

            string aumid = s.SourceAppUserModelId;
            if (BrowserSite.IsBrowser(aumid) && rawTitle != _siteKey)
            {
                string? quickSite = await Task.Run(() => BrowserSite.Detect(aumid, rawTitle));
                if (!ReferenceEquals(s, _session) || seq != _refreshSeq) return;
                if (quickSite != null)
                {
                    _siteKey = rawTitle;
                    _siteName = quickSite;
                    SetSourceText(quickSite);
                }
            }

            if (BrowserSite.ShouldIgnoreMedia(_siteName, rawTitle, rawArtist, _duration.TotalSeconds,
                    S.IgnoreVideoPlatforms, S.YouTubeMode))
            {
                _mediaGoneTimer.Stop();
                _title = rawTitle; _artist = rawArtist; _album = album;
                _hasMedia = false;
                _trackKey = "";
                UpdateVisibility();
                return;
            }

            var (art, artHash) = p?.Thumbnail != null ? await LoadThumbnailAsync(p.Thumbnail) : (null, "");
            if (!ReferenceEquals(s, _session) || seq != _refreshSeq) return;

            if (string.IsNullOrWhiteSpace(rawTitle) && art == null)
            {
                MediaMaybeGone();
                return;
            }
            _mediaGoneTimer.Stop();

            bool isYouTube = BrowserSite.CategoryOfSite(_siteName) == BrowserSite.SiteCategory.YouTube;
            var (title, artist) = isYouTube ? LyricsService.ParseYouTubeTrack(rawTitle, rawArtist) : (rawTitle, rawArtist);
            _title = title; _artist = artist; _album = album;

            string key = rawTitle + "|" + rawArtist;
            bool changed = key != _trackKey;
            bool firstTrack = _trackKey == "";
            if (changed && !firstTrack) NoteDirection(key);

            ApplyTrackText(title, artist);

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
            _ = DetectSiteAsync(s, rawTitle);
            if (isYouTube && changed) _ = EnrichYouTubeMetadataAsync(s, key, rawTitle, rawArtist);
            if (!BrowserSite.IsBrowser(s.SourceAppUserModelId))
                RememberLastPlayer(s.SourceAppUserModelId);
            else if (_siteName != null)
                RememberLastPlayer(s.SourceAppUserModelId, _siteName, BrowserSite.UrlForSite(_siteName));

            UpdateVisibility();
            if (changed && !firstTrack) AnimateSkip(restart: false);
            if (changed) RecheckSoon();
            if (changed && (_lyricsOpen || _lyricsSide)) _ = LoadLyricsAsync();
            if (changed && !_lyricsOpen && !firstTrack && _hasMedia && _shown) Peek();
        }
        catch (Exception error)
        {
            Log.Error("Medios: leer la canción", error);
        }
    }

    private void ApplyTrackText(string title, string artist)
    {
        string displayTitle = string.IsNullOrWhiteSpace(title) ? Loc.T("Reproduciendo", "Playing") : title;
        FadeSwapText(TitleText, displayTitle);
        FadeSwapText(ArtistText, artist);
        bool hasArtist = !string.IsNullOrWhiteSpace(artist);
        ArtistText.Visibility = hasArtist ? Visibility.Visible : Visibility.Collapsed;
        FadeSwapText(CompactTitle, displayTitle);
        FadeSwapText(CompactArtist, artist);
        CompactArtist.Visibility = ArtistText.Visibility;
        CompactSubRow.Visibility = hasArtist ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task EnrichYouTubeMetadataAsync(Session s, string key, string rawTitle, string rawArtist)
    {
        CancelMetadataResolve();
        var cts = _metaCts = new CancellationTokenSource();
        var ct = cts.Token;
        try
        {
            var resolved = await LyricsService.ResolveTrackMetadataAsync(rawTitle, rawArtist, _duration.TotalSeconds, ct);
            if (ct.IsCancellationRequested || !ReferenceEquals(s, _session) || _trackKey != key || resolved == null) return;
            var (cleanTitle, cleanArtist, cleanAlbum) = resolved.Value;
            bool updated = cleanTitle != _title || cleanArtist != _artist;
            _title = cleanTitle;
            _artist = cleanArtist;
            if (!string.IsNullOrWhiteSpace(cleanAlbum)) _album = cleanAlbum;
            if (updated) ApplyTrackText(_title, _artist);
        }
        catch { }
    }

    private static (string Artist, string Album) SplitArtist(GlobalSystemMediaTransportControlsSessionMediaProperties? p) =>
        SplitArtistFields(p?.Artist, p?.AlbumArtist, p?.AlbumTitle);

    internal static (string Artist, string Album) SplitArtistFields(string? rawArtist, string? albumArtist, string? rawAlbum)
    {
        string artist = string.IsNullOrWhiteSpace(rawArtist) ? (albumArtist ?? "") : rawArtist!;
        string album = rawAlbum ?? "";

        int dash = artist.IndexOf(" — ", StringComparison.Ordinal);
        if (dash > 0)
        {
            if (string.IsNullOrWhiteSpace(album)) album = artist[(dash + 3)..].Trim();
            artist = artist[..dash].Trim();
        }
        return (artist, album);
    }

    private void RecheckSoon()
    {
        _recheckTimer.Stop();
        _recheckTimer.Start();
    }

    private void MediaMaybeGone()
    {
        if (!_hasMedia) { UpdateVisibility(); return; }
        if (!_mediaGoneTimer.IsEnabled) _mediaGoneTimer.Start();
    }

    private void RefreshPlayback()
    {
        GlobalSystemMediaTransportControlsSessionPlaybackInfo? info = null;
        try { info = _session?.GetPlaybackInfo(); } catch { }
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
        GlobalSystemMediaTransportControlsSessionTimelineProperties? t = null;
        try { t = _session?.GetTimelineProperties(); } catch { }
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
        if (_progDragging) return;
        if (!_expanded) return;
        if (_duration <= TimeSpan.Zero) return;

        var pos = CurrentPosition();
        PosText.Text = Format(pos);
        EndText.Text = "-" + Format(_duration - pos);
        SyncFill(pos, animate);
    }

    private bool _fillRunning;
    private long _fillSlideUntil;

    private void SyncFill(TimeSpan pos, bool slideBigJumps)
    {
        double w = ProgressTrack.ActualWidth;
        if (w <= 0 || _duration <= TimeSpan.Zero) return;

        double min = ProgressFill.Height;
        double total = _duration.TotalSeconds;
        double At(double seconds) => Math.Clamp(w * seconds / total, min, w);

        double now = At(pos.TotalSeconds);
        double current = ProgressFill.Width;
        bool valid = !double.IsNaN(current);

        bool sameState = _fillRunning == _playing;
        if (valid && sameState && Math.Abs(now - current) < 3) return;
        if (sameState && Environment.TickCount64 < _fillSlideUntil) return;

        var anim = new DoubleAnimationUsingKeyFrames();
        double t0 = 0;
        if (slideBigJumps && valid)
        {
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
            using var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            string hash = Convert.ToHexString(SHA1.HashData(ms.GetBuffer().AsSpan(0, (int)ms.Length)));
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
