using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MaiFigure;

/// <summary>Small owner-drawn controls for the settings window, coloured from <see cref="Theme.Current"/>.</summary>
internal static class Ui
{
    public static GraphicsPath Round(RectangleF r, float rad)
    {
        float d = Math.Max(1, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }

    public static Color BackOf(Control c) => c.Parent?.BackColor ?? Theme.Current.Bg;

    public static void Centered(Graphics g, string text, Font font, Color color, Rectangle r) =>
        TextRenderer.DrawText(g, text, font, r, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

    /// <summary>The settings window is drawn this much larger than its 620×500 design (v1.1: easier to read).</summary>
    public const float Zoom = 1.25f;

    public static float Scale(Control c) => c.DeviceDpi / 96f * Zoom;

    private static readonly Bitmap Dpi96 = new(1, 1);   // Bitmaps are 96 dpi, whatever the screen's scaling

    /// <summary>
    /// Width of text in layout (design) units. Layout is zoomed by Zoom × screen scaling, fonts are not zoomed,
    /// so measure at 96 dpi and divide by Zoom. (TextRenderer.MeasureText without a Graphics measures at the
    /// screen's scaling, which made controls far too wide at 150%: Jerry's laptop, 2026-12-27.)
    /// </summary>
    public static int DesignWidth(string text, Font font)
    {
        using var g = Graphics.FromImage(Dpi96);
        return (int)Math.Ceiling(TextRenderer.MeasureText(g, text, font).Width / Zoom);
    }
}

/// <summary>On/off pill (34×18).</summary>
internal sealed class Toggle : CheckBox
{
    public Toggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Size = new Size(34, 18);
        Cursor = Cursors.Hand;
        Text = "";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Ui.BackOf(this));
        Ui.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color track = Checked ? p.Accent : p.Line;
        if (!Enabled) track = Color.FromArgb(110, track);
        using (var b = new SolidBrush(track)) using (var path = Ui.Round(r, r.Height / 2)) g.FillPath(b, path);
        float k = r.Height - 4;
        float x = Checked ? r.Right - 2 - k : r.X + 2;
        using (var kb = new SolidBrush(Checked ? p.KnobOn : p.KnobOff)) g.FillEllipse(kb, x, r.Y + 2, k, k);
        if (Focused && ShowFocusCues)
            using (var f = new Pen(p.AccentStrong) { DashStyle = DashStyle.Dot }) g.DrawRectangle(f, 0, 0, Width - 1, Height - 1);
    }
}

/// <summary>Two or three options side by side; one is selected.</summary>
internal sealed class Segmented : Control
{
    private readonly string[] _options;
    private readonly float[] _weights; // each option's share of the width, from its text
    private int _selected;
    public event Action? Changed;

    public Segmented(params string[] options)
    {
        _options = options;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Height = 24;
        using var bold = L.Font(10f, bold: true);
        var cells = options.Select(o => Math.Max(44, Ui.DesignWidth(o, bold) + 18)).ToArray();
        Width = 4 + cells.Sum();
        _weights = cells.Select(c => c / (float)cells.Sum()).ToArray();
    }

    public int Selected
    {
        get => _selected;
        set { value = Math.Clamp(value, 0, _options.Length - 1); if (value == _selected) return; _selected = value; Invalidate(); Changed?.Invoke(); }
    }

    private RectangleF Cell(int i)
    {
        float total = Width - 4f, x = 2;
        for (int j = 0; j < i; j++) x += _weights[j] * total;
        return new RectangleF(x, 2, _weights[i] * total, Height - 4);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Ui.BackOf(this));
        Ui.Smooth(g);
        var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Ui.Round(outer, 6))
        using (var fill = new SolidBrush(p.Field))
        using (var line = new Pen(p.Line))
        {
            g.FillPath(fill, path);
            g.DrawPath(line, path);
        }
        using var bold = new Font(Font, FontStyle.Bold);
        for (int i = 0; i < _options.Length; i++)
        {
            var c = Cell(i);
            if (i == _selected)
                using (var path = Ui.Round(c, 4)) using (var b = new SolidBrush(p.AccentStrong)) g.FillPath(b, path);
            Ui.Centered(g, _options[i], i == _selected ? bold : Font, i == _selected ? p.OnAccent : p.Text, Rectangle.Round(c));
        }
        if (Focused && ShowFocusCues)
            using (var f = new Pen(p.AccentStrong) { DashStyle = DashStyle.Dot }) g.DrawRectangle(f, 1, 1, Width - 3, Height - 3);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        for (int i = 0; i < _options.Length; i++) if (Cell(i).Contains(e.Location)) Selected = i;
    }

    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left) Selected--;
        if (e.KeyCode == Keys.Right) Selected++;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>Rounded button: outlined, or filled with accent-strong when Primary.</summary>
internal sealed class RoundButton : Button
{
    public bool Primary { get; init; }
    public bool AccentText { get; init; }

    public RoundButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        Size = new Size(80, 28);
        Cursor = Cursors.Hand;
    }

    private bool _hover;
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Ui.BackOf(this));
        Ui.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Ui.Round(r, 7);
        Color text;
        if (Primary)
        {
            Color fill = Enabled ? p.AccentStrong : p.Line;
            if (_hover && Enabled) fill = ControlPaint.Light(fill, p.Dark ? 0.15f : -0.1f);
            using var b = new SolidBrush(fill);
            g.FillPath(b, path);
            text = Enabled ? p.OnAccent : p.Muted;
        }
        else
        {
            using var b = new SolidBrush(_hover && Enabled ? p.Sidebar : p.Field);
            g.FillPath(b, path);
            Color edge = AccentText ? p.AccentStrong : p.Text;
            if (!Enabled) edge = p.Line;
            using var pen = new Pen(edge, Math.Max(1f, Ui.Scale(this)));
            g.DrawPath(pen, path);
            text = !Enabled ? p.Muted : AccentText ? p.AccentStrong : p.Text;
        }
        using var font = Primary ? new Font(Font, FontStyle.Bold) : (Font)Font.Clone();
        Ui.Centered(g, Text, font, text, ClientRectangle);
        if (Focused && ShowFocusCues)
            using (var f = new Pen(p.Muted) { DashStyle = DashStyle.Dot }) g.DrawRectangle(f, 3, 3, Width - 7, Height - 7);
    }
}

/// <summary>A sidebar navigation item: a rounded pill with an accent bar when selected.</summary>
internal sealed class NavItem : Control
{
    private bool _selected;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    public NavItem(string text)
    {
        Text = text;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Size = new Size(130, 30);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Ui.BackOf(this));
        Ui.Smooth(g);
        float s = Ui.Scale(this);
        if (_selected)
        {
            using (var path = Ui.Round(new RectangleF(0, 0, Width - 1, Height - 1), 8 * s))
            using (var b = new SolidBrush(p.Bg)) g.FillPath(b, path);
            using (var bar = Ui.Round(new RectangleF(0, 7 * s, 4 * s, Height - 14 * s), 2 * s))
            using (var ab = new SolidBrush(p.Accent)) g.FillPath(ab, bar);
        }
        using var font = _selected ? new Font(Font, FontStyle.Bold) : (Font)Font.Clone();
        TextRenderer.DrawText(g, Text, font, new Rectangle((int)(16 * s), 0, Width, Height), p.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues)
            using (var f = new Pen(p.Muted) { DashStyle = DashStyle.Dot }) g.DrawRectangle(f, 2, 2, Width - 5, Height - 5);
    }

    protected override void OnClick(EventArgs e) { Focus(); base.OnClick(e); }
    protected override bool IsInputKey(Keys k) => k is Keys.Enter or Keys.Space || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>A 1px themed border around an input (TextBox, NumericUpDown, ListView), which can't colour its own.</summary>
internal sealed class FieldBox : Panel
{
    public Control Inner { get; }

    public FieldBox(Control inner, int width, int height)
    {
        Inner = inner;
        Size = new Size(width, height);
        Padding = new Padding(1);
        if (inner is TextBox or NumericUpDown) Padding = new Padding(6, 3, 2, 1);
        inner.Dock = DockStyle.Fill;
        Controls.Add(inner);
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        e.Graphics.Clear(Ui.BackOf(this));
        Ui.Smooth(e.Graphics);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Ui.Round(r, 5);
        using var b = new SolidBrush(p.Field);
        using var pen = new Pen(Enabled ? p.Line : Color.FromArgb(120, p.Line));
        e.Graphics.FillPath(b, path);
        e.Graphics.DrawPath(pen, path);
    }
}

/// <summary>
/// A card with a picture and a name (Settings > Characters): a character, or one of its skins.
/// Selected = accent border. Disabled = greyed out (placeholders, or skins while auto change is on).
/// </summary>
internal sealed class PickCard : Control
{
    private bool _selected;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }
    public Image? Picture { get; set; }

    /// <summary>Makes the picture at a given pixel size. When set, the card asks for it at exactly the size
    /// it draws (display scaling included), so it is never stretched and stays sharp.</summary>
    public Func<int, Image?>? PictureSource { get; set; }
    public string Sub { get; set; } = "";
    /// <summary>Small chip in the top-right corner (e.g. "Auto").</summary>
    public string Badge { get; set; } = "";

    public PickCard()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        TabStop = true;
        Cursor = Cursors.Hand;
    }

    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        g.Clear(Ui.BackOf(this));
        Ui.Smooth(g);
        float s = Ui.Scale(this);
        var box = new RectangleF(1, 1, Width - 3, Height - 3);
        using (var path = Ui.Round(box, 10 * s))
        {
            using (var fill = new SolidBrush(_selected ? p.Field : p.Sidebar)) g.FillPath(fill, path);
            using var pen = new Pen(_selected ? p.Accent : p.Line, (_selected ? 2.2f : 1f) * s);
            g.DrawPath(pen, path);
        }
        // Name 18 px + game 13 px, tight together, so the picture gets the rest of the card.
        int textH = (int)(Sub.Length > 0 ? 33 * s : 22 * s);
        if (Picture != null || PictureSource != null)
        {
            // Same picture size on every card, with or without a second line, so ghosts line up.
            int side = Math.Min(Width - (int)(8 * s), Height - (int)(33 * s) - (int)(8 * s));
            var r = new Rectangle((Width - side) / 2, (int)(5 * s), side, side);
            if (PictureSource != null && (Picture == null || Picture.Width != side)) Picture = PictureSource(side) ?? Picture;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (Picture == null) { }
            else if (Enabled) g.DrawImage(Picture, r);
            else
            {
                using var ia = new System.Drawing.Imaging.ImageAttributes();
                var m = new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.35f };
                ia.SetColorMatrix(m);
                g.DrawImage(Picture, r, 0, 0, Picture.Width, Picture.Height, GraphicsUnit.Pixel, ia);
            }
        }
        var color = Enabled ? p.Text : p.Muted;
        var nameRect = new Rectangle(4, Height - textH - (int)(4 * s), Width - 8, (int)(18 * s));
        // A long name (Endministrator) gets a smaller font rather than "…", down to 75%.
        var bold = new Font(Font, FontStyle.Bold);
        for (float k = 0.95f; k >= 0.75f && TextRenderer.MeasureText(Text, bold).Width > nameRect.Width - 2; k -= 0.05f)
        {
            bold.Dispose();
            bold = new Font(Font.FontFamily, Font.Size * k, FontStyle.Bold);
        }
        using var _ = bold;
        TextRenderer.DrawText(g, Text, bold, nameRect, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        if (Sub.Length > 0)
        {
            var subRect = new Rectangle(4, nameRect.Bottom - (int)(2 * s), Width - 8, (int)(15 * s));
            using var small = new Font(Font.FontFamily, Font.Size * 0.85f);
            TextRenderer.DrawText(g, Sub, small, subRect, p.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
        if (Badge.Length > 0)
        {
            using var small = new Font(Font.FontFamily, Font.Size * 0.75f, FontStyle.Bold);
            var sz = TextRenderer.MeasureText(Badge, small);
            var br = new RectangleF(Width - sz.Width - 14 * s, 7 * s, sz.Width + 6 * s, sz.Height + 1);
            using (var bp = Ui.Round(br, br.Height / 2))
            using (var bb = new SolidBrush(Enabled ? p.Accent : p.Line)) g.FillPath(bb, bp);
            TextRenderer.DrawText(g, Badge, small, Rectangle.Round(br), p.OnAccent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
        if (Focused && ShowFocusCues)
            using (var f = new Pen(p.Muted) { DashStyle = DashStyle.Dot }) g.DrawRectangle(f, 4, 4, Width - 9, Height - 9);
    }

    protected override void OnClick(EventArgs e) { if (!Enabled) return; Focus(); base.OnClick(e); }
    protected override bool IsInputKey(Keys k) => k is Keys.Enter or Keys.Space || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>
/// A label drawn with no text padding, so its text really ends on its box's edge (a plain Label keeps a few
/// px inside it: units stopped 7-8 px short of the switches at 150%, Jerry's laptop 2026-12-27).
/// </summary>
internal sealed class FlatLabel : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        flags |= TextAlign switch
        {
            ContentAlignment.MiddleRight or ContentAlignment.TopRight or ContentAlignment.BottomRight => TextFormatFlags.Right,
            ContentAlignment.MiddleCenter or ContentAlignment.TopCenter or ContentAlignment.BottomCenter => TextFormatFlags.HorizontalCenter,
            _ => TextFormatFlags.Left,
        };
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, flags);
    }
}
