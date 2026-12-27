using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MaiFigure;

/// <summary>
/// Gives the pet its frames, pre-scaled to its on-screen size in premultiplied ARGB so they draw
/// fast. Frames come from the current skin and are made lazily: the first time a frame is needed,
/// its strip is decoded, every cell is scaled, and the full-size strip is thrown away. Scaled frames
/// are kept in an LRU cache capped at CacheBytes, so many skins never add up in memory.
/// Mirroring, rotation, squash and overlays (Zzz) are applied at draw time.
/// </summary>
internal sealed class SpriteSet : IDisposable
{
    /// <summary>Row (out of 256) where the character's bottom edge sits in every frame.</summary>
    public const double BaselineRatio = 214.0 / 256.0;

    /// <summary>How many animation steps the Zzz overlay has.</summary>
    public const int ZzzPhases = 4;

    /// <summary>Most memory the scaled frames may use (all 33 ghost frames are about 2.6 MB at 100%).</summary>
    public const long CacheBytes = 6L << 20;


    // key = owner skin id + "/" + frame name. LinkedList keeps use order: first = most recent.
    private readonly Dictionary<string, LinkedListNode<(string key, Bitmap bmp)>> _cache = new();
    private readonly LinkedList<(string key, Bitmap bmp)> _order = new();
    private readonly HashSet<string> _badStrips = new();
    private long _bytes;

    public int Size { get; }
    public Skin Skin { get; private set; }

    /// <summary>Bytes the scaled frames use now (for the health log and the RAM check).</summary>
    public long CachedBytes => _bytes;

    public SpriteSet(int size, Skin? skin = null)
    {
        Size = size;
        Skin = skin ?? SkinLibrary.Ghost;
        Get(Skin.FallbackFrame); // fail early if even the idle frame can't be drawn
    }

    /// <summary>Switches skin. Frames the two skins share (a costume's base) stay cached.</summary>
    public void SetSkin(Skin skin) => Skin = skin;

    /// <summary>Loads one frame of the built-in ghost at a size, for the settings window (null if missing).</summary>
    public static Bitmap? LoadFrame(string name, int size) => LoadFrame(SkinLibrary.Ghost, name, size);

    /// <summary>Loads one frame of a skin at a size, without caching it.</summary>
    public static Bitmap? LoadFrame(Skin skin, string name, int size)
    {
        if (!skin.TryFind(name, out var owner, out var anim, out int index)) return null;
        using var strip = DecodeStrip(owner, anim, index);
        if (strip == null) return null;
        var bmp = CutAndScale(strip, anim.Files != null ? 0 : index, size, owner.CellWidth, owner.CellHeight);
        if (bmp.Height == size && bmp.Width == size) return bmp;
        // A tall or wide cell (hat, ears, props): fit it into a square thumbnail, centred.
        var sq = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(sq))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float k = Math.Min(size / (float)bmp.Width, size / (float)bmp.Height);
            float w = bmp.Width * k, h = bmp.Height * k;
            g.DrawImage(bmp, (size - w) / 2, size - h, w, h);
        }
        bmp.Dispose();
        return sq;
    }

    /// <summary>
    /// A square thumbnail where the ghost's body has the same size and baseline in every skin
    /// (skin cards): a normal 256 cell is drawn at 86% of the square, baseline 5% above the bottom,
    /// so hats, ears and props reach out from the body instead of shrinking it.
    /// </summary>
    public static Bitmap? LoadThumb(Skin skin, string name, int size)
    {
        if (!skin.TryFind(name, out var owner, out var anim, out int index)) return null;
        using var strip = DecodeStrip(owner, anim, index);
        if (strip == null) return null;
        int body = (int)Math.Round(size * 0.86);
        using var bmp = CutAndScale(strip, anim.Files != null ? 0 : index, body, owner.CellWidth, owner.CellHeight);
        var sq = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(sq);
        g.Clear(Color.Transparent);
        float baseline = size * 0.95f, below = (float)(body * (1 - BaselineRatio)); // art below the baseline row
        g.DrawImage(bmp, (size - bmp.Width) / 2f, baseline + below - bmp.Height, bmp.Width, bmp.Height);
        return sq;
    }

    /// <summary>Top of the art in the current skin, as a fraction of Size (can be negative for tall hats).</summary>
    public double HeadTopRatio => Skin.HeadTop / 256.0;

    /// <summary>
    /// Draws a frame from Get with its baseline where a normal Size×Size frame's baseline would be:
    /// a tall cell (hat, ears) just reaches higher, a wide one (props) sticks out on both sides.
    /// </summary>
    public static void Draw(Graphics g, Bitmap frame, float x, float y, int size) =>
        g.DrawImage(frame, x - (frame.Width - size) / 2f, y - (frame.Height - size), frame.Width, frame.Height);

    /// <summary>True when the current skin (or its base) has this frame. Decodes nothing.</summary>
    public bool Has(string name) => Skin.TryFind(name, out _, out _, out _);

    /// <summary>Frames per second of an animation in the current skin, or the given default.</summary>
    public double Fps(string anim, double fallback)
    {
        var a = Skin.Anim(anim);
        return a != null && a.Fps > 0 ? a.Fps : fallback;
    }

    /// <summary>
    /// Returns a frame, falling back to the skin's idle frame. The bitmap belongs to the cache:
    /// draw it straight away and don't keep it, because a later Get may free it.
    /// </summary>
    /// <summary>Drops every cached frame (the character went off screen).</summary>
    public void ClearCache()
    {
        foreach (var n in _order) n.bmp.Dispose();
        _order.Clear();
        _cache.Clear();
        _bytes = 0;
    }

    public Bitmap Get(string name)
    {
        if (TryGet(name, out var b)) return b;
        if (TryGet(Skin.FallbackFrame, out b)) return b;
        if (SkinLibrary.Ghost.TryFind("idle_01_up", out _, out _, out _) && TryGetFrom(SkinLibrary.Ghost, "idle_01_up", out b)) return b;
        throw new InvalidOperationException("Sprite frames are missing from the build.");
    }

    private bool TryGet(string name, out Bitmap bmp) => TryGetFrom(Skin, name, out bmp);

    private bool TryGetFrom(Skin skin, string name, out Bitmap bmp)
    {
        bmp = null!;
        if (!skin.TryFind(name, out var owner, out var anim, out _)) return false;
        string key = owner.Id + "/" + name;
        if (_cache.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            bmp = node.Value.bmp;
            return true;
        }
        if (anim.Files != null) LoadFile(owner, anim, name);
        else LoadStrip(owner, anim);
        if (!_cache.TryGetValue(key, out node)) return false;
        bmp = node.Value.bmp;
        return true;
    }

    /// <summary>Decodes a strip once and caches all its cells, then trims the cache to its cap.</summary>
    private void LoadStrip(Skin owner, AnimDef anim)
    {
        string stripKey = owner.Id + "/" + anim.Strip;
        if (_badStrips.Contains(stripKey)) return;
        using var strip = DecodeStrip(owner, anim, 0);
        if (strip == null) { _badStrips.Add(stripKey); return; }
        int cellW = owner.CellWidth, cellH = owner.CellHeight;
        int cells = Math.Min(anim.Frames.Count, strip.Width / cellW);
        for (int i = 0; i < cells; i++)
        {
            string key = owner.Id + "/" + anim.Frames[i];
            if (_cache.ContainsKey(key)) continue;
            Add(key, CutAndScale(strip, i, Size, cellW, cellH));
        }
        Trim(new HashSet<string>(anim.Frames.Take(cells).Select(f => owner.Id + "/" + f)));
    }

    /// <summary>One frame of a per-frame-file animation: only this PNG is decoded.</summary>
    private void LoadFile(Skin owner, AnimDef anim, string name)
    {
        int index = anim.Frames.IndexOf(name);
        if (index < 0 || index >= anim.Files!.Count) return;
        string fileKey = owner.Id + "/" + anim.Files[index];
        if (_badStrips.Contains(fileKey)) return;
        using var cell = DecodeStrip(owner, anim, index);
        if (cell == null) { _badStrips.Add(fileKey); return; }
        string key = owner.Id + "/" + name;
        Add(key, CutAndScale(cell, 0, Size, owner.CellWidth, owner.CellHeight));
        Trim(new HashSet<string> { key });
    }

    private void Add(string key, Bitmap bmp)
    {
        _cache[key] = _order.AddFirst((key, bmp));
        _bytes += (long)bmp.Width * bmp.Height * 4;
    }

    /// <summary>Evicts least recently used frames down to the cap, but never the frames just loaded.</summary>
    private void Trim(HashSet<string> fresh)
    {
        while (_bytes > CacheBytes && _order.Last is { } last && !fresh.Contains(last.Value.key))
        {
            _order.RemoveLast();
            _cache.Remove(last.Value.key);
            _bytes -= (long)last.Value.bmp.Width * last.Value.bmp.Height * 4;
            last.Value.bmp.Dispose();
        }
    }

    /// <summary>The strip of an animation, or for a per-frame-file animation the file of frame `index`.</summary>
    private static Bitmap? DecodeStrip(Skin owner, AnimDef anim, int index)
    {
        string file = anim.Files is { } files ? (index < files.Count ? files[index] : "") : anim.Strip;
        try
        {
            using var stream = owner.Open(file);
            if (stream == null) { Log.Write($"Skin {owner.Id}: {file} not found"); return null; }
            var bmp = new Bitmap(stream);
            if (bmp.Height != owner.CellHeight || bmp.Width < owner.CellWidth)
            {
                Log.Write($"Skin {owner.Id}: {file} is {bmp.Width}x{bmp.Height}, cells must be {owner.CellWidth}x{owner.CellHeight}");
                bmp.Dispose();
                return null;
            }
            return bmp;
        }
        catch (Exception ex)
        {
            Log.Write($"Skin {owner.Id}: could not read {file}: {ex.Message}");
            return null;
        }
    }

    private static Bitmap CutAndScale(Bitmap strip, int index, int size, int cellW, int cellH)
    {
        // Copy the cell out first, so scaling never samples pixels of the next cell.
        using var cell = strip.Clone(new Rectangle(index * cellW, 0, cellW, cellH), PixelFormat.Format32bppArgb);
        int w = (int)Math.Round(size * cellW / 256.0), h = (int)Math.Round(size * cellH / 256.0);
        var dst = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(dst);
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(cell, new Rectangle(0, 0, w, h));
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
        foreach (var (_, b) in _order) b.Dispose();
        _order.Clear();
        _cache.Clear();
        _bytes = 0;
    }
}
