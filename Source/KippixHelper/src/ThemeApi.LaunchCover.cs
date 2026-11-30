using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace KippixHelper
{
    /// <summary>
    /// (1.1.0, issues #79 and #80) No desktop between Kippix and the game. Playnite holds the launch screen in front only until
    /// the game's program has started, then minimizes; with an emulator (its own window first, then the game) or a launcher
    /// (Steam's "Starting game" box) the desktop, the taskbar and those windows showed before the game was up. Now a cover
    /// over the whole screen (above the taskbar, never taking the keyboard or controller from the game) holds the launch
    /// screen exactly as it was (a picture of it) until the game's own window fills the screen, then fades. A game that stays
    /// in a window: when its window has been in front for 10 seconds. At the latest after Settings › Game page › Splash screen ›
    /// Wait for the game (10 seconds to start with). Cancelled from Playnite's launch screen: straight away.
    /// (1.1.2) Lighter and quicker: the picture is taken once, at the screen's own size in Kippix's units (1080 high, not 4K:
    /// that took most of a second), the cover is a plain window (no see-through layer), and it goes as soon as another
    /// program's window has been in front for 2.5 seconds (a game's own launcher you have to click, a game in a window), not
    /// just when the game fills the screen; store clients' "starting" boxes (Steam, Epic, EA, GOG, Ubisoft, Battle.net) don't
    /// count. The cover when coming back from a game was taken out (it took a picture as every game started).
    /// </summary>
    public partial class ThemeApi
    {
        private Window launchCoverWin;
        private DispatcherTimer launchCoverTimer;
        private DateTime launchCoverSince, launchCoverFgSince;
        private IntPtr launchCoverFg;
        private bool launchCoverLeaving;
        private DateTime launchCoverFullSince = DateTime.MinValue;
        private IntPtr launchCoverStoreHwnd;
        private bool launchCoverStoreWas;
        private static readonly string[] StoreClients = { "steam", "steamwebhelper", "epicgameslauncher", "epicwebhelper", "eadesktop", "eabackgroundservice", "galaxyclient", "galaxyclient helper", "upc", "ubisoftconnect", "battle.net", "agent", "origin", "playnite.fullscreenapp", "playnite.desktopapp" };

        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr hMon, ref LcMonitorInfo info);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out LcRect rect);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] private static extern int LcGetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] private static extern int LcSetWindowLong(IntPtr hWnd, int index, int value);

        [StructLayout(LayoutKind.Sequential)] private struct LcRect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct LcMonitorInfo { public int Size; public LcRect Monitor, Work; public uint Flags; }

        private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        private const uint SWP_SHOWWINDOW = 0x0040;

        private int LaunchCoverWaitSeconds { get { int s = settings.LaunchCoverWait; return s == 20 || s == 30 || s == 60 ? s : 10; } }

        // ---------------- starting ----------------

        /// <summary>A game is starting (from Kippix's GameStarting): a picture of the page you're on, for coming back.</summary>
        private void LaunchCoverStarting()
        {
            if (!settings.LaunchCover || !IsFullscreen) return;
            // the launch screen is drawn and its picture faded in: the cover goes up over it, looking just the same
            var t = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(800) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                try
                {
                    if (!settings.LaunchCover || gameRunningNow && launchCoverWin != null) return;
                    var w = Application.Current != null ? Application.Current.MainWindow : null;
                    if (w == null || w.WindowState == WindowState.Minimized || !w.IsVisible) return;
                    var status = UiTools.FindByName(w, "PART_ElemGameStatus") as FrameworkElement;
                    if (status == null || !status.IsVisible) return;   // (cancelled already, or the game's up)
                    ShowLaunchCover(SnapMainWindow());
                }
                catch (Exception ex) { logger.Warn("Kippix: launch cover: " + ex.Message); }
            };
            t.Start();
        }

        /// <summary>A game closed (from GameRunningChanged): a cover still up goes.</summary>
        private void LaunchCoverStopped()
        {
            try { if (launchCoverWin != null) HideLaunchCover("the game closed"); } catch (Exception) { }
        }

        // ---------------- the cover ----------------

        private void ShowLaunchCover(BitmapSource shot)
        {
            var main = Application.Current != null ? Application.Current.MainWindow : null;
            if (main == null) return;
            IntPtr mh = new WindowInteropHelper(main).Handle;
            var mi = new LcMonitorInfo { Size = Marshal.SizeOf(typeof(LcMonitorInfo)) };
            if (mh == IntPtr.Zero || !GetMonitorInfo(MonitorFromWindow(mh, 2), ref mi)) return;
            CloseLaunchCoverNow();

            var win = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = false, Background = Brushes.Black,
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, Focusable = false, Cursor = Cursors.None,
                Left = -32000, Top = -32000, Width = 10, Height = 10, Title = "Kippix"
            };
            if (shot != null) win.Content = new Image { Source = shot, Stretch = Stretch.Fill };
            win.SourceInitialized += (s, e) =>
            {
                IntPtr h = new WindowInteropHelper(win).Handle;
                LcSetWindowLong(h, GWL_EXSTYLE, LcGetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
                SetWindowPos(h, HWND_TOPMOST, mi.Monitor.Left, mi.Monitor.Top, mi.Monitor.Right - mi.Monitor.Left, mi.Monitor.Bottom - mi.Monitor.Top, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            };
            launchCoverWin = win;
            launchCoverLeaving = false;
            launchCoverSince = DateTime.Now;
            launchCoverFg = IntPtr.Zero;
            launchCoverFullSince = DateTime.MinValue;
            win.Show();
            if (launchCoverTimer == null)
            {
                launchCoverTimer = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = TimeSpan.FromMilliseconds(200) };
                launchCoverTimer.Tick += (s, e) => LaunchCoverTick();
            }
            launchCoverTimer.Start();
            logger.Info("Kippix: launch cover up: the launch screen stays until the game is up");
        }

        private void LaunchCoverTick()
        {
            var win = launchCoverWin;
            if (win == null) { launchCoverTimer.Stop(); return; }
            if (launchCoverLeaving) return;
            try
            {
                IntPtr ch = new WindowInteropHelper(win).Handle;
                if (ch != IntPtr.Zero) SetWindowPos(ch, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);   // (over the taskbar, whatever comes up)
                double secs = (DateTime.Now - launchCoverSince).TotalSeconds;
                var main = Application.Current != null ? Application.Current.MainWindow : null;
                IntPtr mh = main != null ? new WindowInteropHelper(main).Handle : IntPtr.Zero;

                if (secs > LaunchCoverWaitSeconds) { HideLaunchCover(LaunchCoverWaitSeconds + " seconds"); return; }
                // cancelled from the launch screen (nothing running, the screen gone, Playnite still there)
                if (!gameRunningNow && secs > 1 && main != null && main.WindowState != WindowState.Minimized)
                {
                    var status = UiTools.FindByName(main, "PART_ElemGameStatus") as FrameworkElement;
                    if (status == null || !status.IsVisible) { HideLaunchCover("the launch was cancelled"); return; }
                }

                IntPtr fg = GetForegroundWindow();
                uint pid = 0;
                if (fg == IntPtr.Zero || fg == mh || fg == ch || GetWindowThreadProcessId(fg, out pid) == 0 || pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id || IsShellWindow(fg))
                {
                    launchCoverFg = IntPtr.Zero;
                    launchCoverFullSince = DateTime.MinValue;
                    return;
                }
                if (fg != launchCoverFg) { launchCoverFg = fg; launchCoverFgSince = DateTime.Now; launchCoverFullSince = DateTime.MinValue; launchCoverStoreWas = IsStoreClient(fg, pid); }

                // the game's window fills the screen: a moment for its first frames, then away
                if (FillsMonitor(fg, mh))
                {
                    if (launchCoverFullSince == DateTime.MinValue) launchCoverFullSince = DateTime.Now;
                    if ((DateTime.Now - launchCoverFullSince).TotalMilliseconds >= 400) HideLaunchCover("the game fills the screen");
                    return;
                }
                launchCoverFullSince = DateTime.MinValue;
                // (1.1.2) another program's window in front for 2.5 seconds (a launcher to click, a game in a window); not a store's box
                if (!launchCoverStoreWas && (DateTime.Now - launchCoverFgSince).TotalSeconds >= 2.5) HideLaunchCover("a window in front for 2.5 seconds");
            }
            catch (Exception ex) { logger.Warn("Kippix: launch cover: " + ex.Message); HideLaunchCover("a problem"); }
        }

        private void HideLaunchCover(string why)
        {
            var win = launchCoverWin;
            if (win == null || launchCoverLeaving) return;
            launchCoverLeaving = true;
            logger.Info("Kippix: launch cover away (" + why + ")");
            CloseLaunchCoverNow();
        }

        private void CloseLaunchCoverNow()
        {
            var win = launchCoverWin;
            launchCoverWin = null;
            launchCoverLeaving = false;
            if (launchCoverTimer != null) launchCoverTimer.Stop();
            if (win != null) try { win.Close(); } catch (Exception) { }
        }

        // ---------------- helpers ----------------

        /// <summary>A picture of Playnite's window as it is now, at the screen's own resolution.</summary>
        private BitmapSource SnapMainWindow()
        {
            var w = Application.Current != null ? Application.Current.MainWindow : null;
            if (w == null || !w.IsVisible || w.WindowState == WindowState.Minimized || w.ActualWidth <= 0) return null;
            var root = w.Content as FrameworkElement ?? (FrameworkElement)w;
            // (1.1.2) at the window's own units (1920 × 1080 on 16:9), not the screen's pixels: a 4K picture took most of a second
            int pw = (int)Math.Round(root.ActualWidth), ph = (int)Math.Round(root.ActualHeight);
            if (pw <= 0 || ph <= 0 || pw > 4000 || ph > 4000) return null;
            var bmp = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(root);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>A store client's own window (Steam's "Starting game" box and the like): the cover stays over those.</summary>
        private bool IsStoreClient(IntPtr h, uint pid)
        {
            try
            {
                if (h == launchCoverStoreHwnd) return true;
                string name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
                bool store = Array.IndexOf(StoreClients, name) >= 0;
                if (store) launchCoverStoreHwnd = h;
                return store;
            }
            catch (Exception) { return false; }
        }

        private static bool IsShellWindow(IntPtr h)
        {
            var sb = new StringBuilder(64);
            GetClassName(h, sb, 64);
            string c = sb.ToString();
            return c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "Progman" || c == "WorkerW" || c == "Windows.UI.Core.CoreWindow" || c == "NotifyIconOverflowWindow";
        }

        private static bool FillsMonitor(IntPtr h, IntPtr onMonitorOf)
        {
            LcRect r;
            var mi = new LcMonitorInfo { Size = Marshal.SizeOf(typeof(LcMonitorInfo)) };
            if (!IsWindowVisible(h) || IsIconic(h) || !GetWindowRect(h, out r)) return false;
            if (!GetMonitorInfo(MonitorFromWindow(onMonitorOf != IntPtr.Zero ? onMonitorOf : h, 2), ref mi)) return false;
            return r.Left <= mi.Monitor.Left + 2 && r.Top <= mi.Monitor.Top + 2 && r.Right >= mi.Monitor.Right - 2 && r.Bottom >= mi.Monitor.Bottom - 2;
        }
    }
}
