using System;
using Microsoft.Win32;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Isla;

public partial class MainWindow
{
    private TrayMenuWindow? _trayMenu;

    private void SetupTray()
    {
        _tray = new WF.NotifyIcon
        {
            Text = "Isla",
            Icon = MakeTrayIcon(),
            Visible = true
        };
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button == WF.MouseButtons.Left)
                Dispatcher.BeginInvoke(OpenSettings);
            else if (e.Button == WF.MouseButtons.Right)
                Dispatcher.BeginInvoke(OpenTrayMenu);
        };
    }

    private void OpenTrayMenu()
    {
        if (_trayMenu != null)
        {
            try { _trayMenu.Close(); } catch { }
            _trayMenu = null;
        }

        _trayMenu = new TrayMenuWindow(
            timerRunning: TimerRunning,
            onShowPill: ShowIsland,
            onOpenSettings: OpenSettings,
            onStartTimer: t => StartTimer(t),
            onCancelTimer: CancelTimer,
            onQuit: Close);
        _trayMenu.Closed += (_, _) => _trayMenu = null;
        _trayMenu.Show();
    }

    private void DisposeTray()
    {
        if (_trayMenu != null)
        {
            try { _trayMenu.Close(); } catch { }
            _trayMenu = null;
        }
        if (_tray != null)
        {
            _tray.Visible = false;
            var icon = _tray.Icon;
            _tray.Icon = null;
            _tray.Dispose();
            _tray = null;
            icon?.Dispose();
        }
    }

    private static SD.Icon MakeTrayIcon()
    {
        using var bmp = new SD.Bitmap(32, 32, SD.Imaging.PixelFormat.Format32bppArgb);
        using (var g = SD.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
            g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
            g.Clear(SD.Color.Transparent);

            float x = 1f, y = 7f, w = 30f, h = 18f;
            using var pill = new SD.Drawing2D.GraphicsPath();
            pill.AddArc(x, y, h, h, 90, 180);
            pill.AddArc(x + w - h, y, h, h, 270, 180);
            pill.CloseFigure();

            using var fill = new SD.SolidBrush(SD.Color.FromArgb(255, 6, 6, 8));
            g.FillPath(fill, pill);

            using var rimBr = new SD.Drawing2D.LinearGradientBrush(
                new SD.PointF(x, y), new SD.PointF(x, y + h),
                SD.Color.FromArgb(215, 255, 255, 255),
                SD.Color.FromArgb(85, 255, 255, 255));
            using var rim = new SD.Pen(rimBr, 1.8f);
            g.DrawPath(rim, pill);

            float artD = 9.5f, artX = x + (h - artD) / 2f, artY = y + (h - artD) / 2f;
            using var artBr = new SD.Drawing2D.LinearGradientBrush(
                new SD.PointF(artX, artY), new SD.PointF(artX + artD, artY + artD),
                SD.Color.FromArgb(255, 248, 248, 250),
                SD.Color.FromArgb(255, 140, 142, 152));
            g.FillEllipse(artBr, artX, artY, artD, artD);

            float[] heights = [5.5f, 10.5f, 7.2f];
            int[] alphas = [205, 255, 215];
            float barW = 2.2f, gap = 1.6f, startX = 16.8f, cy = y + h / 2f;
            for (int i = 0; i < heights.Length; i++)
            {
                float bh = heights[i], bx = startX + i * (barW + gap), by = cy - bh / 2f;
                using var bp = new SD.Drawing2D.GraphicsPath();
                bp.AddArc(bx, by, barW, barW, 180, 180);
                bp.AddArc(bx, by + bh - barW, barW, barW, 0, 180);
                bp.CloseFigure();
                using var br = new SD.SolidBrush(SD.Color.FromArgb(alphas[i], 255, 255, 255));
                g.FillPath(br, bp);
            }
        }
        IntPtr hIcon = bmp.GetHicon();
        try { using var tmp = SD.Icon.FromHandle(hIcon); return (SD.Icon)tmp.Clone(); }
        finally { Native.DestroyIcon(hIcon); }
    }

    internal static bool IsAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AutoStartKey);
        return key?.GetValue(AutoStartName) != null;
    }

    internal static void SetAutoStart(bool enable)
    {
        using var key = Registry.CurrentUser.OpenSubKey(AutoStartKey, writable: true);
        if (key == null) return;
        if (enable && Environment.ProcessPath != null)
            key.SetValue(AutoStartName, $"\"{Environment.ProcessPath}\"");
        else
            key.DeleteValue(AutoStartName, throwOnMissingValue: false);
    }
}
