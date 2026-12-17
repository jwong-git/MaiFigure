using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MaiFigure;

/// <summary>Colour tokens from art/ui/settings_window_spec.md ("Themes"). The ghost sprite never changes.</summary>
internal sealed record Palette(
    bool Dark, Color Text, Color Muted, Color Bg, Color Sidebar, Color Field, Color Line,
    Color Accent, Color AccentStrong, Color OnAccent, Color KnobOn, Color KnobOff,
    Color BubbleFill, Color BubbleText, Color BubbleOutline, Color BubbleSoftLine, Color BubbleAccent);

/// <summary>
/// Light, dark or "system" (follows Windows' app theme). A change applies live to the settings
/// window, the speech bubbles and the tray menu through <see cref="Changed"/>.
/// </summary>
internal static class Theme
{
    private static Color C(string hex) => ColorTranslator.FromHtml(hex);

    public static readonly Palette Light = new(false,
        C("#3D2214"), C("#7A5F52"), C("#FFFAF6"), C("#FAECE4"), C("#FFFFFF"), C("#E6D6CC"),
        C("#CC7455"), C("#B4593A"), C("#FFFFFF"), C("#FFFFFF"), C("#FFFFFF"),
        C("#FFFAF6"), C("#3D2214"), C("#3D2214"), C("#E6D6CC"), C("#B4593A"));

    public static readonly Palette Dark = new(true,
        C("#F3E4DA"), C("#B09888"), C("#211915"), C("#2A201B"), C("#332821"), C("#4A3B32"),
        C("#E68F6E"), C("#E68F6E"), C("#211915"), C("#211915"), C("#B09888"),
        C("#2A201B"), C("#F3E4DA"), C("#FAECE4"), C("#4A3B32"), C("#E68F6E"));

    private static string _setting = "system";
    private static bool _hooked;

    public static Palette Current { get; private set; } = Light;

    /// <summary>Raised on the UI thread when the resolved palette changes.</summary>
    public static event Action? Changed;

    /// <summary>"light", "dark" or "system" (anything else counts as system).</summary>
    public static void Set(string? setting)
    {
        _setting = (setting ?? "system").Trim().ToLowerInvariant();
        if (_setting == "system" && !_hooked)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _hooked = true;
        }
        else if (_setting != "system" && _hooked)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _hooked = false;
        }
        Refresh();
    }

    /// <summary>Forces a palette without touching Windows (self-test only).</summary>
    public static void Force(Palette p) { Current = p; Changed?.Invoke(); }

    public static void Shutdown()
    {
        if (_hooked) SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _hooked = false;
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle) Refresh();
    }

    private static void Refresh()
    {
        var p = _setting switch { "light" => Light, "dark" => Dark, _ => SystemIsDark() ? Dark : Light };
        if (ReferenceEquals(p, Current)) return;
        Current = p;
        Changed?.Invoke();
    }

    public static bool SystemIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Dark or light title bar (Windows 10 20H1+ / 11). Ignored where unsupported.</summary>
    public static void TitleBar(IntPtr hwnd, bool dark)
    {
        try { int v = dark ? 1 : 0; DwmSetWindowAttribute(hwnd, 20, ref v, sizeof(int)); }
        catch { }
    }

    /// <summary>Colours the tray menu with the current palette.</summary>
    public static void Style(ToolStrip menu)
    {
        menu.Renderer = new MenuRenderer(Current);
        menu.BackColor = Current.Bg;
        menu.ForeColor = Current.Text;
        foreach (ToolStripItem i in menu.Items) i.ForeColor = Current.Text;
    }

    private sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly Palette _p;
        public MenuRenderer(Palette p) : base(new MenuColors(p)) { _p = p; RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? _p.Text : _p.Muted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new Pen(_p.Accent, Math.Max(2f, r.Height / 8f))
                { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            g.DrawLines(pen, new[]
            {
                new PointF(r.Left + r.Width * 0.2f, r.Top + r.Height * 0.55f),
                new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.75f),
                new PointF(r.Left + r.Width * 0.8f, r.Top + r.Height * 0.28f),
            });
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(_p.Line);
            e.Graphics.DrawLine(pen, 28, y, e.Item.Width - 4, y);
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        private readonly Palette _p;
        public MenuColors(Palette p) { _p = p; UseSystemColors = false; }
        public override Color ToolStripDropDownBackground => _p.Bg;
        public override Color ImageMarginGradientBegin => _p.Bg;
        public override Color ImageMarginGradientMiddle => _p.Bg;
        public override Color ImageMarginGradientEnd => _p.Bg;
        public override Color MenuBorder => _p.Line;
        public override Color MenuItemBorder => _p.Sidebar;
        public override Color MenuItemSelected => _p.Sidebar;
        public override Color MenuItemSelectedGradientBegin => _p.Sidebar;
        public override Color MenuItemSelectedGradientEnd => _p.Sidebar;
        public override Color CheckBackground => Color.Transparent;
        public override Color CheckSelectedBackground => Color.Transparent;
        public override Color CheckPressedBackground => Color.Transparent;
        public override Color SeparatorDark => _p.Line;
        public override Color SeparatorLight => _p.Line;
    }
}
