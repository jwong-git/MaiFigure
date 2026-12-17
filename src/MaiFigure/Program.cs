using System.Drawing;
using System.Windows.Forms;

namespace MaiFigure;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Only one ghost at a time.
        using var mutex = new Mutex(true, @"Local\MaiFigure.SingleInstance", out bool first);
        if (!first) return;

        ApplicationConfiguration.Initialize();
        Application.Run(new PetContext());
    }
}

/// <summary>Owns the pet window and the tray icon; the app lives as long as this does.</summary>
internal sealed class PetContext : ApplicationContext
{
    private readonly PetWindow _pet = new();
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _showHide;

    public PetContext()
    {
        _showHide = new ToolStripMenuItem("Hide", null, (_, _) => ToggleVisible());
        _menu.Items.Add(_showHide);
        var walk = new ToolStripMenuItem("Walk around") { Checked = true, CheckOnClick = true };
        walk.CheckedChanged += (_, _) => _pet.WalkingEnabled = walk.Checked;
        _menu.Items.Add(walk);
        _menu.Items.Add("Nap now", null, (_, _) => _pet.Nap());
        _menu.Items.Add("Bring back to screen", null, (_, _) => { ShowPet(); _pet.ResetPosition(); });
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

        _pet.MenuRequested += p => _menu.Show(p);
        _pet.Show();
    }

    private static Icon LoadIcon()
    {
        using var s = typeof(PetContext).Assembly.GetManifestResourceStream("ghost.ico");
        return s != null ? new Icon(s) : SystemIcons.Application;
    }

    private void ShowPet()
    {
        if (!_pet.Visible) _pet.Show();
        _showHide.Text = "Hide";
    }

    private void ToggleVisible()
    {
        if (_pet.Visible) { _pet.Hide(); _showHide.Text = "Show"; }
        else ShowPet();
    }

    protected override void ExitThreadCore()
    {
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _pet.Close();
        _pet.Dispose();
        base.ExitThreadCore();
    }
}
