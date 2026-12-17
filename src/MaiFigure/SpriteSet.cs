using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MaiFigure;

/// <summary>
/// Loads the embedded frames once, scales them to the pet's on-screen size and keeps
/// them as GDI bitmaps ready for UpdateLayeredWindow.
/// Every frame also gets a mirrored copy, so right-facing art can be used for walking left.
/// Sleeping frames get extra copies with an animated "Zzz" drawn on top.
/// </summary>
internal sealed class SpriteSet : IDisposable
{
    /// <summary>Row (out of 256) where the ghost's bottom edge sits in every frame.</summary>
    public const double BaselineRatio = 214.0 / 256.0;

    /// <summary>How many animation steps the Zzz overlay has.</summary>
    public const int ZzzPhases = 4;

    private readonly Dictionary<string, IntPtr> _frames = new();

    public int Size { get; }

    public SpriteSet(int size)
    {
        Size = size;
        var asm = typeof(SpriteSet).Assembly;
        foreach (var res in asm.GetManifestResourceNames())
        {
            if (!res.StartsWith("frames.") || !res.EndsWith(".png")) continue;
            string name = res["frames.".Length..^".png".Length];
            using var stream = asm.GetManifestResourceStream(res)!;
            using var src = new Bitmap(stream);
            _frames[name] = Render(src, size, mirror: false, null);
            // Only frames used while moving left need a mirrored copy (saves memory).
            if (NeedsMirror(name)) _frames[name + "@L"] = Render(src, size, mirror: true, null);

            if (name.StartsWith("sleeping_"))
                for (int p = 0; p < ZzzPhases; p++)
                {
                    int phase = p;
                    _frames[$"{name}+z{p}"] = Render(src, size, false, g => DrawZzz(g, size, phase));
                }
        }
        if (!_frames.ContainsKey("idle_01_up"))
            throw new InvalidOperationException("Sprite frames are missing from the build.");
    }

    public bool Has(string name) => _frames.ContainsKey(name);

    private static bool NeedsMirror(string name) =>
        name.StartsWith("walk") || name is "falling" or "happy_clicked" or "held_dragged";

    /// <summary>Returns the GDI bitmap for a frame, falling back to the idle frame.</summary>
    public IntPtr Get(string name, bool mirrored = false)
    {
        if (mirrored && _frames.TryGetValue(name + "@L", out var l)) return l;
        return _frames.TryGetValue(name, out var h) ? h : _frames["idle_01_up"];
    }

    private static IntPtr Render(Bitmap src, int size, bool mirror, Action<Graphics>? overlay)
    {
        using var dst = RenderBitmap(src, size, mirror, overlay);
        // GetHbitmap with a transparent background yields a 32-bit premultiplied DIB,
        // which is what UpdateLayeredWindow with ULW_ALPHA expects.
        return dst.GetHbitmap(Color.FromArgb(0));
    }

    /// <summary>Used by the --render-preview self-test to save a sleeping frame with its Zzz.</summary>
    internal static Bitmap RenderSleepPreview(int size, int phase)
    {
        var asm = typeof(SpriteSet).Assembly;
        using var stream = asm.GetManifestResourceStream("frames.sleeping_01.png")!;
        using var src = new Bitmap(stream);
        return RenderBitmap(src, size, false, g => DrawZzz(g, size, phase));
    }

    private static Bitmap RenderBitmap(Bitmap src, int size, bool mirror, Action<Graphics>? overlay)
    {
        var dst = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingMode = CompositingMode.SourceCopy;
            if (mirror)
            {
                g.TranslateTransform(size, 0);
                g.ScaleTransform(-1, 1);
            }
            g.DrawImage(src, new Rectangle(0, 0, size, size));
            g.ResetTransform();

            if (overlay != null)
            {
                g.CompositingMode = CompositingMode.SourceOver;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                overlay(g);
            }
        }
        return dst;
    }

    /// <summary>Three z's drifting up from the top-right of the head. The art leaves room above the head.</summary>
    private static void DrawZzz(Graphics g, int size, int phase)
    {
        float u = size / 256f;
        float drift = phase * 4f * u;
        using var outline = new Pen(Color.FromArgb(230, 61, 34, 20), 3.2f * u) { LineJoin = LineJoin.Round };
        var family = FontFamily.GenericSansSerif;
        for (int i = 0; i < 3; i++)
        {
            float em = (18 + i * 7) * u;
            float x = (168 + i * 22) * u;
            float y = (44 - i * 18) * u - drift;
            int alpha = Math.Clamp(255 - phase * 25 + i * 10, 170, 255);
            using var path = new GraphicsPath();
            path.AddString(i == 2 ? "Z" : "z", family, (int)FontStyle.Bold, em, new PointF(x, y), StringFormat.GenericDefault);
            using var fill = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255));
            g.DrawPath(outline, path);
            g.FillPath(fill, path);
        }
    }

    public void Dispose()
    {
        foreach (var h in _frames.Values) Native.DeleteObject(h);
        _frames.Clear();
    }
}
