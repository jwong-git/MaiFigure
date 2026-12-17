using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MaiFigure;

/// <summary>
/// Loads the embedded frames once, scales them to the pet's on-screen size and keeps
/// them as GDI bitmaps ready for UpdateLayeredWindow. Mirrored copies are made for walking left.
/// </summary>
internal sealed class SpriteSet : IDisposable
{
    /// <summary>Row (out of 256) where the ghost's bottom edge sits in every frame.</summary>
    public const double BaselineRatio = 214.0 / 256.0;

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
            _frames[name] = Scale(src, size, mirror: false);
            _frames[name + "@L"] = Scale(src, size, mirror: true);
        }
        if (!_frames.ContainsKey("idle_01_up"))
            throw new InvalidOperationException("Sprite frames are missing from the build.");
    }

    /// <summary>Returns the GDI bitmap for a frame, falling back to the idle frame.</summary>
    public IntPtr Get(string name, bool facingLeft = false)
    {
        if (facingLeft && _frames.TryGetValue(name + "@L", out var l)) return l;
        return _frames.TryGetValue(name, out var h) ? h : _frames["idle_01_up"];
    }

    private static IntPtr Scale(Bitmap src, int size, bool mirror)
    {
        using var dst = new Bitmap(size, size, PixelFormat.Format32bppArgb);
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
        }
        // GetHbitmap with a transparent background yields a 32-bit premultiplied DIB,
        // which is what UpdateLayeredWindow with ULW_ALPHA expects.
        return dst.GetHbitmap(Color.FromArgb(0));
    }

    public void Dispose()
    {
        foreach (var h in _frames.Values) Native.DeleteObject(h);
        _frames.Clear();
    }
}
