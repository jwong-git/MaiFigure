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

        // Only one ghost at a time.
        using var mutex = new Mutex(true, @"Local\MaiFigure.SingleInstance", out bool first);
        if (!first) return;

        ApplicationConfiguration.Initialize();

        // An error in one tick must never take the ghost (and its tray icon) away: log it and carry on.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write("Error: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Fatal: " + e.ExceptionObject);

        Log.Write($"Started v{Application.ProductVersion}");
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

        _showHide = new ToolStripMenuItem("Hide", null, (_, _) => ToggleVisible());
        var walk = new ToolStripMenuItem("Walk around") { Checked = true, CheckOnClick = true };
        walk.CheckedChanged += (_, _) => _pet.WalkingEnabled = walk.Checked;
        var reminders = new ToolStripMenuItem("Reminders") { Checked = true, CheckOnClick = true };
        reminders.CheckedChanged += (_, _) => _brain.RemindersEnabled = reminders.Checked;
        var quiet = new ToolStripMenuItem("Quiet mode") { CheckOnClick = true, ToolTipText = "No chatting on its own. It still answers clicks and reminders." };
        quiet.CheckedChanged += (_, _) => _brain.QuietMode = quiet.Checked;
        var typing = new ToolStripMenuItem("Typing bounce") { CheckOnClick = true, Checked = _brain.TypingBounce,
            ToolTipText = "Bounces while you type. Only counts key presses, never which keys." };
        typing.CheckedChanged += (_, _) => _brain.TypingBounce = typing.Checked;
        _brain.TypingBounceChanged += () => typing.Checked = _brain.TypingBounce;

        _menu.Items.Add(_showHide);
        _menu.Items.Add("Say something", null, (_, _) => _brain.SaySomething());
        _menu.Items.Add("Nap now", null, (_, _) => _pet.Nap());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(walk);
        _menu.Items.Add(reminders);
        _menu.Items.Add(quiet);
        _menu.Items.Add(typing);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Edit lines...", null, (_, _) => OpenInNotepad(_brain.LinesPath));
        _menu.Items.Add("Edit settings and reminders...", null, (_, _) => OpenInNotepad(_brain.SettingsPath));
        _menu.Items.Add("Bring back to screen", null, (_, _) => { ShowPet(); _pet.ResetPosition(); });
        _menu.Items.Add("Open log", null, (_, _) => OpenInNotepad(Log.FilePath));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Quit", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "MaiFigure",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => { ShowPet(); _pet.ResetPosition(); };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowPet(); };
        _pet.MenuRequested += p => _menu.Show(p);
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
        _brain.ForceShow();
        _showHide.Text = "Hide";
    }

    private void ToggleVisible()
    {
        if (_pet.Visible) { _brain.UserHidden = true; _pet.Hide(); _showHide.Text = "Show"; }
        else ShowPet();
    }

    protected override void ExitThreadCore()
    {
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _brain.Dispose();
        _pet.Close();
        _pet.Dispose();
        base.ExitThreadCore();
    }
}
