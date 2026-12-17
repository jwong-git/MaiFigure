using System.Drawing;
using System.Drawing.Drawing2D;

namespace MaiFigure;

/// <summary>
/// Code-drawn effects from the Designer's v0.4 spec (art/ui/effects_spec.md): impact stars, bonk lines,
/// dust puffs, steam and the anger vein. Coordinates are in "sprite units": 0..256 across the frame,
/// so everything scales with the ghost. Each effect lives for a fixed time and then disappears.
/// </summary>
internal sealed class Effects
{
    private static readonly Color Ink = ColorTranslator.FromHtml("#3D2214");
    private static readonly Color Cream = ColorTranslator.FromHtml("#FAECE4");
    private static readonly Color Star = ColorTranslator.FromHtml("#FFD666");
    private static readonly Color Anger = ColorTranslator.FromHtml("#E24C3A");
    private static readonly Color Paper = ColorTranslator.FromHtml("#FFFAF6");

    private enum Kind { Star, Bonk, Dust, Steam }

    private sealed record Particle(Kind Kind, double Born, double Life, float X, float Y, float Dx, float Dy, float R, float Angle);

    private readonly List<Particle> _list = new();
    private readonly Random _rng = new();

    /// <summary>While set, the vein pulses on the head and steam puffs keep coming.</summary>
    public bool Angry { get; set; }
    private double _nextSteam;
    private int _steamIndex;

    /// <summary>While set, a little gloom scribble floats over the head (sulking).</summary>
    public bool Gloom { get; set; }

    public bool Active(double now) => Angry || Gloom || _list.Count > 0;

    // ---------- spawning ----------

    /// <summary>Stars and bonk lines on the side of the head that hit the wall (side = -1 left, +1 right).</summary>
    public void WallHit(double now, int side, float edgeX)
    {
        float[] radii = { 13, 9, 7 };
        (float x, float y)[] spots = { (edgeX - side * 10, 34), (edgeX - side * 34, 16), (edgeX + side * 4, 70) };
        for (int i = 0; i < 3; i++)
            _list.Add(new Particle(Kind.Star, now, 0.5, spots[i].x, spots[i].y, side * 10, -4, radii[i], 0));
        for (int i = 0; i < 3; i++)
        {
            float fan = (i - 1) * 0.35f;                       // slightly fanned
            _list.Add(new Particle(Kind.Bonk, now, 0.3, edgeX - side * 24, 70 + i * 22, side, 0, 18, fan));
        }
    }

    /// <summary>Dust puffs at hem height on both sides. big = hard landing.</summary>
    public void GroundHit(double now, bool big)
    {
        float k = big ? 1f : 0.6f;
        float[] radii = { 9, 6, 5 };
        for (int side = -1; side <= 1; side += 2)
            for (int i = 0; i < 3; i++)
            {
                float x = 128 + side * (70 + i * 12);
                float travel = (20 + _rng.Next(16)) * k;
                _list.Add(new Particle(Kind.Dust, now + i * 0.03, 0.4, x, 206 - i * 3, side * travel, 0, radii[i] * k, 0));
            }
    }

    // ---------- drawing ----------

    /// <summary>Draws everything alive at time now. (ox, oy) is the sprite's top-left; size its pixel size.</summary>
    public void Draw(Graphics g, double now, float ox, float oy, int size, bool facingLeft)
    {
        float u = size / 256f;
        PointF P(float x, float y) => new(ox + x * u, oy + y * u);

        if (Angry && now >= _nextSteam)
        {
            // Steam rises from the side of the head opposite the vein.
            float[] r = { 7, 9, 11 };
            float sx = facingLeft ? 190 : 66;
            _list.Add(new Particle(Kind.Steam, now, 0.7, sx, 56, 0, -30, r[_steamIndex++ % 3], 0));
            _nextSteam = now + 0.25;
        }

        _list.RemoveAll(p => now > p.Born + p.Life);
        using var inkPen = new Pen(Ink, 2 * u) { LineJoin = LineJoin.Round };

        foreach (var p in _list)
        {
            double t = (now - p.Born) / p.Life;
            if (t < 0) continue;
            switch (p.Kind)
            {
                case Kind.Star:
                {
                    // Spin 90° and drift 10px outward; full alpha for 300 ms, then fade.
                    double age = now - p.Born;
                    int a = age < 0.3 ? 255 : (int)(255 * Math.Clamp(1 - (age - 0.3) / 0.2, 0, 1));
                    var c = P(p.X + p.Dx * (float)t, p.Y + p.Dy * (float)t);
                    using var path = StarPath(c, p.R * u, 0.38f * p.R * u, (float)(t * Math.PI / 2));
                    using var fill = new SolidBrush(Color.FromArgb(a, Star));
                    using var pen = new Pen(Color.FromArgb(a, Ink), 2 * u) { LineJoin = LineJoin.Round };
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                    break;
                }
                case Kind.Bonk:
                {
                    double age = now - p.Born;
                    int a = age < 0.2 ? 255 : (int)(255 * Math.Clamp(1 - (age - 0.2) / 0.1, 0, 1));
                    var a0 = P(p.X, p.Y);
                    float len = p.R, dir = p.Dx;
                    var a1 = P(p.X + dir * len * (float)Math.Cos(p.Angle), p.Y + len * (float)Math.Sin(p.Angle));
                    using var outline = new Pen(Color.FromArgb(a, Ink), 5 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    using var pen = new Pen(Color.FromArgb(a, Paper), 3 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawLine(outline, a0, a1);
                    g.DrawLine(pen, a0, a1);
                    break;
                }
                case Kind.Dust:
                case Kind.Steam:
                {
                    double e = 1 - Math.Pow(1 - t, 3); // ease-out
                    float grow = p.Kind == Kind.Dust ? 1 + 0.3f * (float)e : 1 + 0.2f * (float)e;
                    int a = (int)(255 * (1 - t));
                    var c = P(p.X + p.Dx * (float)e, p.Y + p.Dy * (float)e);
                    float rr = p.R * u * grow;
                    using var fill = new SolidBrush(Color.FromArgb(a, Cream));
                    using var pen = new Pen(Color.FromArgb(a, Ink), 2 * u);
                    g.FillEllipse(fill, c.X - rr, c.Y - rr, rr * 2, rr * 2);
                    g.DrawEllipse(pen, c.X - rr, c.Y - rr, rr * 2, rr * 2);
                    break;
                }
            }
        }

        if (Angry) DrawVein(g, now, facingLeft ? P(58, 52) : P(198, 52), 17 * u);
        if (Gloom) DrawGloom(g, now, P(128 + 4 * (float)Math.Sin(now * 2.5), 24), u);
    }

    /// <summary>A small ink zigzag about 24 px wide, drifting left and right above the head.</summary>
    private static void DrawGloom(Graphics g, double now, PointF c, float u)
    {
        var pts = new PointF[9];
        for (int i = 0; i < pts.Length; i++)
        {
            float t = i / (float)(pts.Length - 1);
            pts[i] = new PointF(c.X + (t - 0.5f) * 24 * u, c.Y + (i % 2 == 0 ? -4 : 4) * u + (float)Math.Sin(now * 6 + i) * u);
        }
        using var pen = new Pen(Ink, 2 * u) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawCurve(pen, pts, 0.4f);
    }

    /// <summary>The 💢 mark: four arcs facing the centre, pulsing every 500 ms.</summary>
    private static void DrawVein(Graphics g, double now, PointF c, float s)
    {
        float pulse = 1 + 0.2f * (float)Math.Sin((now % 0.5) / 0.5 * Math.PI);
        s *= pulse;
        float off = 0.95f * s, r = 0.72f * s;
        using var pen = new Pen(Anger, 4 * s / 17f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        (float sx, float sy)[] quads = { (1, 1), (-1, 1), (-1, -1), (1, -1) };
        foreach (var (sx, sy) in quads)
        {
            float ax = c.X + sx * off, ay = c.Y + sy * off;
            // Angle (in GDI+ degrees, clockwise from +x) pointing from the arc centre back to the mark centre.
            float toCentre = (float)(Math.Atan2(-sy, -sx) * 180 / Math.PI);
            g.DrawArc(pen, ax - r, ay - r, r * 2, r * 2, toCentre - 37, 74);
        }
    }

    private static GraphicsPath StarPath(PointF c, float outer, float inner, float rot)
    {
        var pts = new PointF[8];
        for (int i = 0; i < 8; i++)
        {
            float r = i % 2 == 0 ? outer : inner;
            double a = rot + i * Math.PI / 4 - Math.PI / 2;
            pts[i] = new PointF(c.X + r * (float)Math.Cos(a), c.Y + r * (float)Math.Sin(a));
        }
        var p = new GraphicsPath();
        p.AddPolygon(pts);
        return p;
    }
}
