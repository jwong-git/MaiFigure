using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MaiFigure;

/// <summary>
/// Loads the embedded frames once and keeps them pre-scaled to the pet's on-screen size, in
/// premultiplied ARGB so they draw fast. Mirroring, rotation, squash and overlays (Zzz) are applied
/// at draw time, so each frame is stored exactly once.
/// </summary>
internal sealed class SpriteSet : IDisposable
{
    /// <summary>Row (out of 256) where the ghost's bottom edge sits in every frame.</summary>
    public const double BaselineRatio = 214.0 / 256.0;

    /// <summary>How many animation steps the Zzz overlay has.</summary>
    public const int ZzzPhases = 4;

    private readonly Dictionary<string, Bitmap> _frames = new();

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
            _frames[name] = Scale(src, size);
        }
        if (!_frames.ContainsKey("idle_01_up"))
            throw new InvalidOperationException("Sprite frames are missing from the build.");
    }

    /// <summary>Loads one frame at a size, for the settings window (null if it doesn't exist).</summary>
    public static Bitmap? LoadFrame(string name, int size)
    {
        using var stream = typeof(SpriteSet).Assembly.GetManifestResourceStream($"frames.{name}.png");
        if (stream == null) return null;
        using var src = new Bitmap(stream);
        return Scale(src, size);
    }

    public bool Has(string name) => _frames.ContainsKey(name);

    /// <summary>Returns a frame, falling back to the idle frame.</summary>
    public Bitmap Get(string name) => _frames.TryGetValue(name, out var b) ? b : _frames["idle_01_up"];

    private static Bitmap Scale(Bitmap src, int size)
    {
        var dst = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(dst);
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(src, new Rectangle(0, 0, size, size));
        return dst;
    }

    /// <summary>Three z's drifting up from the top-right of the head. The art leaves room above the head.</summary>
    public static void DrawZzz(Graphics g, float originX, float originY, int size, int phase)
    {
        float u = size / 256f;
        float drift = phase * 4f * u;
        using var outline = new Pen(Color.FromArgb(230, 61, 34, 20), 3.2f * u) { LineJoin = LineJoin.Round };
        var family = FontFamily.GenericSansSerif;
        for (int i = 0; i < 3; i++)
        {
            float em = (18 + i * 7) * u;
            float x = originX + (168 + i * 22) * u;
            float y = originY + (44 - i * 18) * u - drift;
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
        foreach (var b in _frames.Values) b.Dispose();
        _frames.Clear();
    }
}
