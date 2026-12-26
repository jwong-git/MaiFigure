using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace MaiFigure;

internal enum BubbleKind { Say, Reminder, Thought }

/// <summary>
/// The speech bubble, drawn in code in its own layered window, following the Designer's spec
/// (art/ui/speech_bubble_spec.md): say, reminder and thought variants, pop-in and fade-out.
/// Say and thought bubbles ignore the mouse; a reminder bubble can be clicked to dismiss it.
/// </summary>
internal sealed class SpeechBubble : Form
{
    // Colours come from the current theme (light or dark), per the spec.

    private const double PopIn = 0.12, FadeOut = 0.15;

    private Bitmap? _full;          // the finished bubble at 100% size
    private IntPtr _fullH;          // GDI copy of _full, made once per bubble
    private IntPtr _scaled;         // temporary GDI bitmap during the pop-in
    private (int x, int y, byte a, double s) _last;
    private PointF _anchor;         // tail tip inside the image: scale pivot and placement point
    private double _shownAt, _hideAt, _fadeFrom = double.MaxValue;
    private bool _clickable;
    private int _x, _y;

    public bool Flipped { get; private set; }
    public BubbleKind Kind { get; private set; }
    public bool IsShowing => _full != null;

    /// <summary>Raised when a reminder bubble is clicked.</summary>
    public event Action? Dismissed;

    public SpeechBubble()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
    }

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message m)
    {
        // The ghost takes no typing, so keyboard-language changes are none of its business.
        // WinForms' own handler for this message threw and broke the window in v0.3.1.
        if (m.Msg == Native.WM_INPUTLANGCHANGE) { DefWndProc(ref m); return; }
        base.WndProc(ref m);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST
                        | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT;
            return cp;
        }
    }

    /// <summary>Size of the bubble image, so the caller can work out where it fits.</summary>
    public Size ImageSize => _full?.Size ?? Size.Empty;

    /// <summary>Tail tip position inside the image.</summary>
    public PointF TailTip => _anchor;

    /// <summary>Builds a new bubble (replacing any current one). Call Place() to put it on screen.</summary>
    public void Prepare(string text, BubbleKind kind, float scale, bool outline, bool flipped, double now, double seconds)
    {
        FreeImages();
        Kind = kind;
        Flipped = flipped;
        _full = Draw(text, kind, scale, outline, flipped, out _anchor);
        _fullH = _full.GetHbitmap(Color.FromArgb(0));
        _last = default;
        _shownAt = now;
        _hideAt = now + seconds;
        _fadeFrom = double.MaxValue;
        SetClickable(kind == BubbleKind.Reminder);
        if (!Visible) Show();
    }

    /// <summary>Starts the fade-out now.</summary>
    public void Dismiss(double now)
    {
        if (_full != null && _fadeFrom == double.MaxValue) _fadeFrom = now;
    }

    /// <summary>Moves the bubble so its tail tip sits at (tipX, tipY), and advances the animation.</summary>
    public void Place(int tipX, int tipY, double now)
    {
        if (_full == null || !IsHandleCreated) return;
        if (now >= _hideAt) Dismiss(now);

        double scale = 1, alpha = 1;
        double inT = (now - _shownAt) / PopIn;
        if (inT < 1)
        {
            double e = 1 - Math.Pow(1 - Math.Max(0, inT), 3); // ease-out
            scale = 0.85 + 0.15 * e;
            alpha = e;
        }
        if (now >= _fadeFrom)
        {
            double outT = (now - _fadeFrom) / FadeOut;
            if (outT >= 1) { Clear(); return; }
            alpha *= 1 - outT;
        }

        _x = tipX - (int)Math.Round(_anchor.X);
        _y = tipY - (int)Math.Round(_anchor.Y);
        Blit(scale, (byte)Math.Clamp(alpha * 255, 0, 255));
    }

    /// <summary>True while the pop-in or fade is running, so the caller can tick faster.</summary>
    public bool Animating(double now) =>
        _full != null && (now - _shownAt < PopIn || now >= _fadeFrom || now >= _hideAt);

    /// <summary>Removes the bubble at once, without the fade (the fade needs its owner's timer to run).</summary>
    public void HideNow() => Clear();

    private void Clear()
    {
        FreeImages();
        Hide();
    }

    private void FreeImages()
    {
        _full?.Dispose();
        _full = null;
        if (_fullH != IntPtr.Zero) { Native.DeleteObject(_fullH); _fullH = IntPtr.Zero; }
        if (_scaled != IntPtr.Zero) { Native.DeleteObject(_scaled); _scaled = IntPtr.Zero; }
    }

    private void Blit(double scale, byte alpha)
    {
        if (scale >= 0.999) scale = 1;
        var key = (_x, _y, alpha, Math.Round(scale, 3));
        if (key == _last) return; // nothing changed: skip the redraw
        _last = key;

        if (_scaled != IntPtr.Zero) { Native.DeleteObject(_scaled); _scaled = IntPtr.Zero; }
        var full = _full!;
        IntPtr frame = _fullH;
        if (scale < 1)
        {
            using var b = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.TranslateTransform(_anchor.X, _anchor.Y);
                g.ScaleTransform((float)scale, (float)scale);
                g.TranslateTransform(-_anchor.X, -_anchor.Y);
                g.DrawImage(full, 0, 0, full.Width, full.Height);
            }
            _scaled = frame = b.GetHbitmap(Color.FromArgb(0));
        }

        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr old = Native.SelectObject(memDc, frame);
        try
        {
            var size = new Native.SIZE(full.Width, full.Height);
            var src = new Native.POINT(0, 0);
            var dst = new Native.POINT(_x, _y);
            var blend = new Native.BLENDFUNCTION { BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = alpha, AlphaFormat = Native.AC_SRC_ALPHA };
            Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
        }
        finally
        {
            Native.SelectObject(memDc, old);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    // ---------- drawing ----------

    internal static Bitmap Draw(string text, BubbleKind kind, float s, bool outline, bool flipped, out PointF anchor)
    {
        var theme = Theme.Current;
        Color Ink = theme.BubbleOutline, Paper = theme.BubbleFill, Accent = theme.BubbleAccent, TextColor = theme.BubbleText;
        float line = outline ? 3 * s : 0, pad = 14 * s, radius = 16 * s;
        float tailW = 20 * s, tailH = 16 * s, tipShift = -4 * s;
        float maxText = 250 * s, lineH = 23 * s;
        bool reminder = kind == BubbleKind.Reminder;
        float stripSpace = reminder ? 10 * s : 0;           // strip sits in the left padding, text moves right

        using var font = L.Font(16 * s, unit: GraphicsUnit.Pixel);       // v1.1: was 13 px
        using var titleFont = L.Font(15 * s, bold: true, unit: GraphicsUnit.Pixel);
        using var fmt = new StringFormat(StringFormatFlags.LineLimit) { Trimming = StringTrimming.EllipsisWord };
        string title = reminder ? $"{L.T("Reminder")} \u00b7 {DateTime.Now:HH:mm}" : "";

        SizeF textSize, titleSize = SizeF.Empty;
        using (var probe = new Bitmap(1, 1))
        using (var pg = Graphics.FromImage(probe))
        {
            pg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            textSize = pg.MeasureString(text, font, new SizeF(maxText, lineH * 3 + 1), fmt);
            if (reminder) titleSize = pg.MeasureString(title, titleFont, (int)maxText);
        }
        float contentW = Math.Max(textSize.Width, titleSize.Width);
        float contentH = textSize.Height + (reminder ? titleSize.Height + 2 * s : 0);

        float bodyW = contentW + pad * 2 + stripSpace + line;
        float bodyH = contentH + pad * 2 + line;
        float extra = (kind == BubbleKind.Thought ? 30 * s : tailH) + line; // room for the tail or thought dots
        int w = (int)Math.Ceiling(bodyW + line);
        int h = (int)Math.Ceiling(bodyH + line + extra);

        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType would break the alpha

        float top = flipped ? extra : 0;
        var body = new RectangleF(line / 2 + 0.5f, top + line / 2 + 0.5f, bodyW, bodyH);
        float tipX = body.X + body.Width / 2 + tipShift;

        using var paper = new SolidBrush(Paper);
        using var ink = new Pen(Ink, line) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using (var path = Rounded(body, radius))
        {
            g.FillPath(paper, path);
            if (outline) g.DrawPath(ink, path);
            else { using var soft = new Pen(theme.BubbleSoftLine, Math.Max(1, s)); g.DrawPath(soft, path); }
        }

        if (kind == BubbleKind.Thought)
        {
            // Three shrinking circles heading down-left toward the head (no tail).
            float edge = flipped ? body.Top : body.Bottom, dir = flipped ? -1 : 1;
            (float dx, float dy, float r)[] dots = { (-2, 10, 6), (-10, 19, 4), (-16, 25, 2.5f) };
            using var dotPen = new Pen(Ink, outline ? 2 * s : 0);
            foreach (var (dx, dy, r) in dots)
            {
                float cx = tipX + dx * s, cy = edge + dir * (dy * s + line * 0.5f), rr = r * s;
                g.FillEllipse(paper, cx - rr, cy - rr, rr * 2, rr * 2);
                if (outline) g.DrawEllipse(dotPen, cx - rr, cy - rr, rr * 2, rr * 2);
            }
            var last = dots[^1];
            anchor = new PointF(tipX + last.dx * s, edge + dir * (last.dy * s + last.r * s + line));
        }
        else
        {
            // Tail: its fill covers the bubble outline where they join; outline on the slanted edges only.
            float edge = flipped ? body.Top : body.Bottom, dir = flipped ? -1 : 1;
            var a = new PointF(tipX - tailW / 2, edge - dir * line);
            var b = new PointF(tipX + tailW / 2, edge - dir * line);
            var tip = new PointF(tipX, edge + dir * tailH);
            g.FillPolygon(paper, new[] { a, b, tip });
            if (outline)
            {
                var a2 = new PointF(a.X, edge); var b2 = new PointF(b.X, edge);
                g.DrawLine(ink, a2, tip);
                g.DrawLine(ink, b2, tip);
            }
            anchor = new PointF(tip.X, tip.Y + dir * line / 2);
        }

        float tx = body.X + pad + stripSpace, ty = body.Y + pad;
        using var inkBrush = new SolidBrush(TextColor);
        if (reminder)
        {
            using var accent = new SolidBrush(Accent);
            using (var strip = Rounded(new RectangleF(body.X + 10 * s, body.Y + 10 * s, 5 * s, body.Height - 20 * s), 2.5f * s))
                g.FillPath(accent, strip);
            g.DrawString(title, titleFont, accent, tx, ty);
            ty += titleSize.Height + 2 * s;
        }
        g.DrawString(text, font, inkBrush, new RectangleF(tx, ty, textSize.Width + 1, textSize.Height + 1), fmt);
        return bmp;
    }

    private static GraphicsPath Rounded(RectangleF r, float rad)
    {
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ---------- clicks (reminders only) ----------

    private void SetClickable(bool clickable)
    {
        if (!IsHandleCreated || clickable == _clickable) { _clickable = clickable; return; }
        _clickable = clickable;
        int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
        ex = clickable ? ex & ~Native.WS_EX_TRANSPARENT : ex | Native.WS_EX_TRANSPARENT;
        Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        bool want = _clickable;
        _clickable = false; // style starts transparent
        SetClickable(want);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_clickable) Dismissed?.Invoke();
    }

    protected override void Dispose(bool disposing)
    {
        FreeImages();
        base.Dispose(disposing);
    }
}
