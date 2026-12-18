using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.Management.Deployment;
using Windows.Media.Control;
using SD = System.Drawing;

namespace Isla;

public partial class MainWindow
{
    internal static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");
    private bool _idleShown;
    private bool _keepAwake;

    private bool Idle => !_hasMedia && S.AlwaysPresent;

    private void ApplyIdle()
    {
        bool idle = Idle;
        RevealZone.Height = 14;
        if (idle == _idleShown) return;
        _idleShown = idle;
        if (!idle) _tuckedByUser = false;
        else if (_shown) _lastActivity = Environment.TickCount64;

        UpdateClock();
        CrossfadeCompact(idle);

        if (idle) SetLyricsOpen(false);
        if (!_expanded) return;
        Fade(BackdropLayer, idle ? 0 : 1, 380, 0);
        if (idle && _view == PlayerView) ShowView(HomeView);
        else if (!idle && _view == HomeView) ShowView(PlayerView);
        else if (_view == HomeView) UpdateHome();
    }

    private void CrossfadeCompact(bool toIdle)
    {
        var outgoing = toIdle ? MusicCompact : IdleCompact;
        var outY = toIdle ? MusicCompactY : IdleCompactY;
        var incoming = toIdle ? IdleCompact : MusicCompact;
        var inY = toIdle ? IdleCompactY : MusicCompactY;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        double shift = toIdle ? -6 : 6;

        outgoing.IsHitTestVisible = false;
        var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
        fadeOut.Completed += (_, _) =>
        {
            if (_idleShown == toIdle) outgoing.Visibility = Visibility.Collapsed;
        };
        outgoing.BeginAnimation(OpacityProperty, fadeOut);
        outY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, shift, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });

        incoming.Visibility = Visibility.Visible;
        incoming.IsHitTestVisible = true;
        incoming.Opacity = 0;
        inY.Y = -shift;
        incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280))
        {
            BeginTime = TimeSpan.FromMilliseconds(70),
            EasingFunction = ease
        });
        inY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-shift, 0, TimeSpan.FromMilliseconds(300))
        {
            BeginTime = TimeSpan.FromMilliseconds(70),
            EasingFunction = ease
        });
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        var c = Loc.Culture;
        string time = S.Clock24h
            ? now.ToString("H:mm", c)
            : $"{now.ToString("h:mm", c)} {(now.Hour < 12 ? "AM" : "PM")}";
        if (IdleTime.Text != time) IdleTime.Text = HomeTime.Text = time;
        string day = now.ToString("ddd d MMM", c);
        IdleDate.Text = day;
        HomeDate.Text = Loc.IsEn ? now.ToString("dddd, MMMM d", c) : now.ToString("dddd, d 'de' MMMM", c);
    }

    private void UpdateHome()
    {
        UpdateClock();
        UpdateLastCard();
        UpdateLiveIndicators();
    }

    private void UpdateLiveIndicators()
    {
        bool mic = _micMuted;
        bool shelf = _shelfFiles.Count > 0;
        bool awake = _keepAwake;

        IdleMicIcon.Visibility = mic ? Visibility.Visible : Visibility.Collapsed;
        IdleAwakeIcon.Visibility = awake ? Visibility.Visible : Visibility.Collapsed;
        IdleShelfIcon.Visibility = shelf ? Visibility.Visible : Visibility.Collapsed;

        int shown = 0;
        MusicMicIcon.Visibility = mic && ++shown <= 2 ? Visibility.Visible : Visibility.Collapsed;
        MusicShelfIcon.Visibility = shelf && ++shown <= 2 ? Visibility.Visible : Visibility.Collapsed;
        MusicAwakeIcon.Visibility = awake && ++shown <= 2 ? Visibility.Visible : Visibility.Collapsed;

        TabShelfText.Text = shelf ? $"{Loc.T("Estante", "Shelf")} · {_shelfFiles.Count}" : Loc.T("Estante", "Shelf");
        TabShelfDot.Visibility = shelf ? Visibility.Visible : Visibility.Collapsed;
        AwakeBtn.Foreground = awake ? ModeOn : Brushes.White;
    }

    private bool LastIsCurrent =>
        _hasMedia && Recents.Current.Last is { } last && _session?.SourceAppUserModelId == last.App;

    private static readonly HttpClient IconHttp = new() { Timeout = TimeSpan.FromSeconds(6) };
    private string _lastIconKey = "";
    private bool _fetchingLastIcon;

    private void RememberLastPlayer(string app, string? site = null, string? url = null)
    {
        if (Recents.Current.Remember(app, site, url) && Recents.Current.Last is { } entry)
        {
            _lastIconKey = "";
            _ = FetchAndCacheLastIconAsync(entry);
            if (_expanded && _view == HomeView) UpdateLastCard();
        }
    }

    private void UpdateLastCard()
    {
        var last = Recents.Current.Last;
        if (last == null || string.IsNullOrWhiteSpace(last.App))
        {
            LastTitle.Text = Loc.T("Sin actividad reciente", "No recent activity");
            LastArtist.Text = Loc.T("Tu último reproductor aparecerá aquí", "Your last music player will appear here");
            LastOpenBtn.Visibility = Visibility.Collapsed;
            ShowFallbackLastIcon();
            return;
        }
        bool hasSite = !string.IsNullOrWhiteSpace(last.Site);
        string appName = FriendlyAppName(last.App, null);
        LastTitle.Text = hasSite ? last.Site : appName;
        LastArtist.Text = hasSite ? Loc.T($"Último en {appName}", $"Last in {appName}") : Loc.T("Última app de música", "Last music app");
        LastOpenBtn.Visibility = Visibility.Visible;
        LastOpenBtn.ToolTip = Loc.T($"Abrir {LastTitle.Text}", $"Open {LastTitle.Text}");

        string key = $"{last.App}|{last.Site}|{last.Url}";
        if (TryLoadCachedLastIcon())
        {
            _lastIconKey = key;
            return;
        }
        ShowFallbackLastIcon();
        if (_lastIconKey != key && !_fetchingLastIcon)
            _ = FetchAndCacheLastIconAsync(last);
    }

    private void ShowFallbackLastIcon()
    {
        LastIconImage.Source = null;
        LastIconImageWrap.Visibility = Visibility.Collapsed;
        LastIconFallback.Visibility = Visibility.Visible;
    }

    private bool TryLoadCachedLastIcon()
    {
        try
        {
            string path = Recents.IconCachePath;
            if (!File.Exists(path)) return false;
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < 64) return false;
            var bmp = DecodeBitmap(bytes);
            if (bmp == null) return false;
            LastIconImage.Source = bmp;
            LastIconImageWrap.Visibility = Visibility.Visible;
            LastIconFallback.Visibility = Visibility.Collapsed;
            return true;
        }
        catch { return false; }
    }

    private static BitmapImage? DecodeBitmap(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private async Task FetchAndCacheLastIconAsync(Recents.AppEntry entry)
    {
        string key = $"{entry.App}|{entry.Site}|{entry.Url}";
        _fetchingLastIcon = true;
        try
        {
            byte[]? png = await Task.Run(() => AcquirePlayerLogoAsync(entry));
            if (png == null || png.Length < 64) return;
            var current = Recents.Current.Last;
            if (current == null || $"{current.App}|{current.Site}|{current.Url}" != key) return;

            AtomicFile.Write(Recents.IconCachePath, s => s.Write(png, 0, png.Length));
            _lastIconKey = key;
            await Dispatcher.InvokeAsync(() =>
            {
                var latest = Recents.Current.Last;
                if (latest != null && $"{latest.App}|{latest.Site}|{latest.Url}" == key)
                    TryLoadCachedLastIcon();
            });
        }
        catch (Exception error) { Log.Error("Inicio: icono de último reproductor", error); }
        finally { _fetchingLastIcon = false; }
    }

    private static async Task<byte[]?> AcquirePlayerLogoAsync(Recents.AppEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.Url))
            return S.SiteIcons ? await FetchWebLogoAsync(entry.Url) : null;

        byte[]? storeLogo = await TryGetStoreAppLogoAsync(entry.App);
        if (storeLogo != null) return storeLogo;

        return TryExtractExeLogo(entry.App);
    }

    private static bool IsValidImageBytes(byte[] data)
    {
        if (data.Length < 64) return false;
        if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return true;
        if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return true;
        if (data[0] == 0x00 && data[1] == 0x00 && data[2] == 0x01 && data[3] == 0x00) return true;
        return false;
    }

    private static async Task<byte[]?> FetchWebLogoAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        string[] candidates =
        [
            $"https://www.google.com/s2/favicons?sz=128&domain_url={Uri.EscapeDataString(url)}",
            $"https://{uri.Host}/apple-touch-icon.png",
            $"https://{uri.Host}/favicon.ico"
        ];
        foreach (string candidate in candidates)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, candidate);
                req.Headers.UserAgent.ParseAdd("Isla/1.1");
                using var res = await IconHttp.SendAsync(req);
                if (!res.IsSuccessStatusCode) continue;
                byte[] data = await res.Content.ReadAsByteArrayAsync();
                if (IsValidImageBytes(data))
                    return data;
            }
            catch { }
        }
        return null;
    }

    private static async Task<byte[]?> TryGetStoreAppLogoAsync(string aumid)
    {
        try
        {
            var pm = new PackageManager();
            foreach (var pkg in pm.FindPackagesForUser(""))
            {
                bool match = false;
                var entries = pkg.GetAppListEntries();
                if (aumid.Contains('!'))
                    match = entries.Any(e => string.Equals(e.AppUserModelId, aumid, StringComparison.OrdinalIgnoreCase));
                else
                    match = MatchesAppId(aumid, pkg.Id.Name);

                if (!match) continue;

                if (entries.Count > 0)
                {
                    try
                    {
                        var streamRef = entries[0].DisplayInfo.GetLogo(new Windows.Foundation.Size(128, 128));
                        if (streamRef != null)
                        {
                            using var winrtStream = await streamRef.OpenReadAsync();
                            using var netStream = winrtStream.AsStreamForRead();
                            using var ms = new MemoryStream();
                            await netStream.CopyToAsync(ms);
                            byte[] bytes = ms.ToArray();
                            if (bytes.Length >= 64) return bytes;
                        }
                    }
                    catch { }
                }

                if (pkg.Logo is { IsFile: true } logoUri && File.Exists(logoUri.LocalPath))
                    return await File.ReadAllBytesAsync(logoUri.LocalPath);
            }
        }
        catch { }
        return null;
    }

    private static byte[]? TryExtractExeLogo(string aumid)
    {
        try
        {
            string? exePath = File.Exists(aumid) ? aumid : ResolveAppPath(aumid);
            if (exePath == null)
            {
                string procName = Path.GetFileNameWithoutExtension(aumid);
                if (!string.IsNullOrWhiteSpace(procName))
                {
                    foreach (var p in Process.GetProcessesByName(procName))
                    {
                        using (p)
                        {
                            try { exePath = p.MainModule?.FileName; if (!string.IsNullOrEmpty(exePath)) break; }
                            catch { }
                        }
                    }
                }
            }
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return null;
            using var icon = SD.Icon.ExtractAssociatedIcon(exePath);
            if (icon == null) return null;
            using var bmp = icon.ToBitmap();
            using var ms = new MemoryStream();
            bmp.Save(ms, SD.Imaging.ImageFormat.Png);
            return ms.ToArray();
        }
        catch { return null; }
    }

    private void LastCard_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenLastApp();
    }

    private void LastOpen_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        OpenLastApp();
    }

    private void OpenLastApp()
    {
        if (Recents.Current.Last is not { } last || string.IsNullOrWhiteSpace(last.App)) return;
        if (LastIsCurrent) { ShowView(PlayerView); return; }
        if (!string.IsNullOrWhiteSpace(last.Url))
            Launch(last.Url);
        else
            _ = Task.Run(() => OpenAumid(last.App));
        SetExpanded(false);
    }

    private static void OpenAumid(string aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return;

        if (aumid.Contains('!'))
        {
            Launch("explorer.exe", $"shell:AppsFolder\\{aumid}");
            return;
        }

        if (File.Exists(aumid))
        {
            Launch(aumid);
            return;
        }

        string? storeAumid = ResolveStoreAumid(aumid);
        if (storeAumid != null)
        {
            Launch("explorer.exe", $"shell:AppsFolder\\{storeAumid}");
            return;
        }

        string? appPath = ResolveAppPath(aumid);
        if (appPath != null)
        {
            Launch(appPath);
            return;
        }

        if (aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            Launch(aumid);
    }

    internal static bool MatchesAppId(string targetId, string candidateId)
    {
        string a = NormalizeAppId(targetId);
        string b = NormalizeAppId(candidateId);
        return a.Length >= 3 && b.Length >= 3 && (a.Contains(b) || b.Contains(a));
    }

    private static string? ResolveStoreAumid(string aumid)
    {
        try
        {
            var pm = new PackageManager();
            foreach (var pkg in pm.FindPackagesForUser(""))
            {
                if (!MatchesAppId(aumid, pkg.Id.Name)) continue;
                var entries = pkg.GetAppListEntries();
                if (entries.Count > 0 && !string.IsNullOrWhiteSpace(entries[0].AppUserModelId))
                    return entries[0].AppUserModelId;
            }
        }
        catch (Exception error) { Log.Error("Inicio: buscar app instalada", error); }
        return null;
    }

    private static string? ResolveAppPath(string aumid)
    {
        string exeName = aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? aumid : aumid + ".exe";
        string subKey = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}";
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey(subKey);
                if (key?.GetValue("") is string path && File.Exists(path)) return path;
            }
            catch { }
        }
        return null;
    }

    private static void Launch(string file, string arguments = "")
    {
        try { Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true })?.Dispose(); }
        catch (Exception error) { Log.Error("Inicio: abrir", error); }
    }

    private readonly Dictionary<string, ImageSource?> _appIcons = new(StringComparer.OrdinalIgnoreCase);

    private ImageSource? AppIcon(string path)
    {
        if (_appIcons.TryGetValue(path, out var cached)) return cached;
        ImageSource? source = null;
        try
        {
            if (File.Exists(path))
            {
                using var icon = SD.Icon.ExtractAssociatedIcon(path);
                if (icon != null)
                {
                    source = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                }
            }
        }
        catch { }
        return _appIcons[path] = source;
    }

    private void Snip_Click(object sender, RoutedEventArgs e)
    {
        _mouseOver = false;
        SetExpanded(false);
        Launch("ms-screenclip:");
    }

    private void Awake_Click(object sender, RoutedEventArgs e)
    {
        _keepAwake = !_keepAwake;
        const uint continuous = 0x80000000, system = 0x1, display = 0x2;
        Native.SetThreadExecutionState(_keepAwake ? continuous | system | display : continuous);
        UpdateLiveIndicators();
        ShowNotice("SunGeo", -1, false, _keepAwake ? Green : Colors.White, Loc.T("No suspender", "Keep awake"),
            _keepAwake ? Loc.T("Activado", "On") : Loc.T("Desactivado", "Off"), 2.5);
    }

    private void ResetKeepAwake()
    {
        if (!_keepAwake) return;
        _keepAwake = false;
        Native.SetThreadExecutionState(0x80000000);
    }
}
