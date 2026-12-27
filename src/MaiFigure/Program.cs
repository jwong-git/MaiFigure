using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MaiFigure;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--render-preview")
        {
            SelfTest.RenderPreview(args[1]);
            return;
        }
        if (args.Length >= 3 && args[0] == "--render-settings")
        {
            ApplicationConfiguration.Initialize();
            SelfTest.RenderSettings(args[1], args[2] == "dark", args.Length > 3 ? args[3] : "en");
            return;
        }

        // Started by a one-click update: wait for the old version to quit first (it holds the mutex).
        if (args.Length == 2 && args[0] == "--after-update" && int.TryParse(args[1], out int oldPid))
        {
            try { using var old = System.Diagnostics.Process.GetProcessById(oldPid); old.WaitForExit(20000); }
            catch (ArgumentException) { }   // already gone
        }

        // Only one ghost at a time.
        using var mutex = new Mutex(true, @"Local\MaiFigure.SingleInstance", out bool first);
        if (!first) return;

        ApplicationConfiguration.Initialize();

        // An error in one tick must never take the ghost (and its tray icon) away: log it and carry on.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write("Error: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Fatal: " + e.ExceptionObject);

        Log.Write($"Started v{Application.ProductVersion}");
        Updater.CleanUp();
        Application.Run(new PetContext());
    }
}

/// <summary>Owns the pet window, its companion brain and the tray icon; the app lives as long as this does.</summary>
internal sealed class PetContext : ApplicationContext
{
    private readonly PetWindow _pet = new();
    private readonly Companion _brain;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _showHide;

    public PetContext()
    {
        _pet.Show();
        _brain = new Companion(_pet);

        // Kept short on purpose: everything else lives in the settings window.
        _showHide = new ToolStripMenuItem("", null, (_, _) => ToggleVisible());
        var nap = new ToolStripMenuItem("", null, (_, _) => _brain.Body.Nap());
        var act = new ToolStripMenuItem("", null, (_, _) => _brain.DoSomething());
        var settings = new ToolStripMenuItem("", null, (_, _) => OpenSettings(0, "tray menu Settings"));
        var bring = new ToolStripMenuItem("", null, (_, _) => { ShowPet(); _brain.Body.ResetPosition(); });
        var quit = new ToolStripMenuItem("", null, (_, _) => ExitThread());
        void Texts()
        {
            _showHide.Text = L.T(_brain.Body.Visible || !_brain.UserHidden ? "Hide" : "Show");
            nap.Text = L.T("Nap now");
            act.Text = L.T("Do something");
            settings.Text = L.T("Settings...");
            bring.Text = L.T("Bring back to screen");
            quit.Text = L.T("Quit");
            _menu.Font = L.SharedFont(9f);
        }
        Texts();
        L.Changed += Texts;
        Theme.Changed += () => Theme.Style(_menu);

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _showHide, nap, act, new ToolStripSeparator(), settings, bring, new ToolStripSeparator(), quit,
        });

        _tray = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "MaiFigure",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => { ShowPet(); _brain.Body.ResetPosition(); };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowPet(); };
        _pet.MenuRequested += p => _menu.Show(p);
        Theme.Style(_menu);
        _brain.SettingsApplied += fromDisk => UpdateYukino(fromDisk ? "settings.json changed on disk" : "saved in Settings");
        UpdateYukino("start");
        if (Environment.GetCommandLineArgs().Contains("--soak")) StartSoak();

        // Update check (v2.1.0): first a minute after start, then hourly ticks; Updater itself
        // only goes online about once a day. Off when check_updates is false.
        _updateTimer.Interval = 60_000;
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = 3_600_000;
            if (_brain.Settings.CheckUpdates) _ = Updater.CheckAsync();
        };
        _updateTimer.Start();
        Updater.Changed += () => { if (Updater.Available != null) _brain.UpdateAvailable(); };
        // A failed update must show even if Settings was closed during the download.
        Updater.Failed += msg => { if (_settings is not { IsDisposed: false, Visible: true }) _tray.ShowBalloonTip(8000, L.T("MaiFigure update"), msg, ToolTipIcon.Warning); };
    }

    private readonly System.Windows.Forms.Timer _updateTimer = new();

    private FigureWindow? _yukino;

    /// <summary>
    /// Puts the chosen character on screen (settings "character"; only one at a time). Yukino's window is
    /// made on first use and closed when the ghost comes back, so she costs nothing while not picked.
    /// </summary>
    private void UpdateYukino(string why)
    {
        var s = _brain.Settings;
        bool want = s.Character.Equals("yukino", StringComparison.OrdinalIgnoreCase) && SkinLibrary.Yukino != null;
        if (want != (_yukino != null)) Log.Write($"Character -> {(want ? "yukino" : "ghost")} ({why})");
        if (!want)
        {
            if (_yukino != null)
            {
                _brain.SetBody(_pet);
                _yukino.Close(); _yukino.Dispose(); _yukino = null;
            }
            return;
        }
        if (_yukino == null)
        {
            // She stands where the ghost was, and wanders freely (the ghost is off screen).
            _yukino = new FigureWindow(SkinLibrary.Yukino!);
            double ghostX = _pet.CentreX;
            _yukino.MenuRequested += p => _menu.Show(p);
            _yukino.Show();
            _yukino.ResetPosition(ghostX + _pet.Width);
            _brain.SetBody(_yukino);
        }
        _yukino.SleepAfter = Math.Max(10, s.SleepAfterSeconds);
        _yukino.WalkingEnabled = s.WalkEnabled;
        _yukino.RandomActions = s.RandomActions;
        _yukino.SizePercent = (int)Math.Round(s.PetSizePercent);
    }

    /// <summary>
    /// CI memory check (tools/soak.ps1): opens and closes the settings window and swaps skins every
    /// 15 seconds, so a leak in either shows up as a rising line.
    /// </summary>
    private void StartSoak()
    {
        int n = 0;
        var t = new System.Windows.Forms.Timer { Interval = 15000 };
        t.Tick += (_, _) =>
        {
            n++;
            if (_settings is { IsDisposed: false }) _settings.Close();
            else OpenSettings(n % 6, "soak");
            // v2.0: switch between Ghosty and Yukino every minute (4 round trips in 8 minutes), and make
            // whoever is on screen act and talk, so her window, frames and bubble are created and freed again.
            string who = n % 8 < 4 ? "ghost" : "yukino";
            _brain.UpdateSettings(s => { s.AutoCostumes = false; s.Skin = n % 4 < 2 ? "red-scarf" : "british"; s.Character = who; });
            _brain.DoSomething();
            if (n % 4 == 0)
            {
                long heap = GC.GetTotalMemory(forceFullCollection: true) >> 10;
                var (gdi, user) = Native.GuiObjects();
                Log.Write($"Soak {n / 4}: on screen {(_yukino != null ? "Yukino" : "Ghosty")}, heap after full GC {heap} KB, GDI {gdi}, USER {user}, frames {_pet.FrameCacheBytes >> 10} KB" +
                          (_yukino != null ? $", Yukino frames {_yukino.FrameCacheBytes >> 10} KB" : ""));
            }
        };
        t.Start();
    }

    private SettingsForm? _settings;

    /// <summary>Opens the settings window, or brings the open one to the front. Disposed on close.</summary>
    private void OpenSettings(int page, string by)
    {
        Log.Write($"Settings opened (page {page}, by {by})");
        if (_settings is { IsDisposed: false }) { _settings.Activate(); return; }
        _settings = new SettingsForm(new SettingsHost
        {
            Current = () => _brain.Settings,
            Clone = _brain.CloneSettings,
            Save = _brain.ReplaceSettings,
            Reopen = p => OpenSettings(p, "language change"),
            InstallUpdate = progress => Updater.InstallAsync(progress, ExitThread),
            CheckUpdate = () => Updater.CheckAsync(force: true),
            TestReminder = _brain.TestReminder,
            Languages = _brain.LanguageCodes,
            Skins = _brain.Skins,
            OpenSkinsFolder = () =>
            {
                try
                {
                    Directory.CreateDirectory(_brain.SkinsFolder);
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_brain.SkinsFolder}\""));
                }
                catch { }
            },
            OpenLines = () => OpenInNotepad(_brain.LinesPath),
            BringBack = () => { ShowPet(); _pet.ResetPosition(); },
            OpenFolder = () => { try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_brain.Folder}\"")); } catch { } },
            OpenLog = () => OpenInNotepad(Log.FilePath),
            OpenSettingsFile = () => OpenInNotepad(_brain.SettingsPath),
            Subscribe = h => _brain.SettingsApplied += h,
            Unsubscribe = h => _brain.SettingsApplied -= h,
        }, page);
        _settings.FormClosed += (_, _) => { _settings?.Dispose(); _settings = null; };
        _settings.Show();
        _settings.Activate();
    }

    private static Icon LoadIcon()
    {
        using var s = typeof(PetContext).Assembly.GetManifestResourceStream("ghost.ico");
        return s != null ? new Icon(s) : SystemIcons.Application;
    }

    private static void OpenInNotepad(string path)
    {
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = false }); }
        catch (Exception) { /* nothing to do */ }
    }

    private void ShowPet()
    {
        // (the companion shows whichever character is on screen)
        _brain.ForceShow();
        _showHide.Text = L.T("Hide");
    }

    private void ToggleVisible()
    {
        if (_brain.Body.Visible) { _brain.UserHidden = true; _brain.Body.Hide(); _showHide.Text = L.T("Show"); }
        else ShowPet();
    }

    protected override void ExitThreadCore()
    {
        _updateTimer.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _settings?.Dispose();
        _brain.Dispose();
        Theme.Shutdown();
        _yukino?.Close();
        _yukino?.Dispose();
        _pet.Close();
        _pet.Dispose();
        base.ExitThreadCore();
    }
}
