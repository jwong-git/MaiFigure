using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace MaiFigure;

/// <summary>
/// `MaiFigure.exe --render-preview <folder>` saves the code-drawn graphics (bubbles, Zzz, v0.4 effects)
/// as PNGs plus one small contact sheet, and exits. CI runs it on Windows so drawing can be checked
/// without a person at the PC.
/// </summary>
internal static class SelfTest
{
    public static void RenderPreview(string folder)
    {
        Directory.CreateDirectory(folder);
        var tiles = new List<(string name, Bitmap image)>();

        const string say = "Hi! Need a break? I've been watching you work for a while now.";
        foreach (BubbleKind kind in Enum.GetValues<BubbleKind>())
        {
            string text = kind == BubbleKind.Reminder ? "Stand up and stretch for 2 minutes!" : say;
            var b = SpeechBubble.Draw(text, kind, 1f, true, false, out _);
            b.Save(Path.Combine(folder, $"bubble_{kind}.png"), ImageFormat.Png);
            tiles.Add(($"bubble {kind}", b));
        }

        using var sprites = new SpriteSet(140);
        var fx = new Effects();

        tiles.Add(("sleep + Zzz", Compose(sprites, "sleeping_01", g => SpriteSet.DrawZzz(g, M, M, 140, 1))));

        fx.WallHit(0, +1, 186);
        tiles.Add(("wall hit 0.1s", Compose(sprites, "wall_splat", g => fx.Draw(g, 0.10, M, M, 140, false))));
        tiles.Add(("wall hit 0.35s", Compose(sprites, "wall_splat", g => fx.Draw(g, 0.35, M, M, 140, false))));

        fx = new Effects();
        fx.GroundHit(0, big: true);
        tiles.Add(("ground hit 0.15s", Compose(sprites, "ground_splat", g => fx.Draw(g, 0.15, M, M, 140, false))));

        fx = new Effects { Angry = true };
        tiles.Add(("angry 0.6s", Compose(sprites, "angry_01", g => { for (double t = 0; t <= 0.6; t += 0.05) fx.Draw(g, t, M, M, 140, false); })));

        fx = new Effects { Gloom = true };
        tiles.Add(("sulk", Compose(sprites, "sulk_back_01", g => fx.Draw(g, 0.3, M, M, 140, false), sy: 0.96f)));
        tiles.Add(("typing squash", Compose(sprites, "idle_01_up", null, sx: 1.07f, sy: 0.92f)));
        tiles.Add(("thrown, rotated", Compose(sprites, "falling", null, rot: 20)));

        fx = new Effects();
        fx.Dizzy(0);
        tiles.Add(("dizzy mood 0.4s", Compose(sprites, "dizzy", g => fx.Draw(g, 0.4, M, M, 140, false))));

        // Skins: a costume's own strip, a frame it borrows from the ghost, and the cache cap.
        // The red scarf is test data only (tests/skins), not shipped: CI runs this from the repo root.
        var scarf = SkinLibrary.LoadTestFolder(Path.Combine("tests", "skins", "red-scarf"));
        if (scarf != null)
        {
            using var scarfSprites = new SpriteSet(140, scarf);
            tiles.Add(("scarf walk", Compose(scarfSprites, "walkR_02", null)));
            tiles.Add(("scarf idle = ghost", Compose(scarfSprites, "idle_01_up", null)));
        }
        var endfield = SkinLibrary.LoadAll().FirstOrDefault(k => k.Id == "endfield");
        if (endfield != null)
        {
            using var ef = new SpriteSet(140, endfield);
            tiles.Add(("endfield walk", Compose(ef, "walkR_02", null)));
            tiles.Add(("endfield wall hit", Compose(ef, "wall_splat", null)));
        }
        var uma = SkinLibrary.LoadAll().FirstOrDefault(k => k.Id == "uma");
        if (uma != null)
        {
            using var us = new SpriteSet(140, uma);
            tiles.Add(("uma idle", Compose(us, "idle_01_up", null)));
            tiles.Add(("uma walk", Compose(us, "walkR_02", null)));
            tiles.Add(("uma wall hit", Compose(us, "wall_splat", null)));
        }
        var momo = SkinLibrary.LoadAll().FirstOrDefault(k => k.Id == "momo");
        if (momo != null)
        {
            using var ms = new SpriteSet(140, momo);
            tiles.Add(("momo idle", Compose(ms, "idle_01_up", null)));
            tiles.Add(("momo walk", Compose(ms, "walkR_02", null)));
            tiles.Add(("momo wall hit", Compose(ms, "wall_splat", null)));
        }
        var british = SkinLibrary.LoadAll().FirstOrDefault(k => k.Id == "british");
        if (british != null)
        {
            using var bs = new SpriteSet(140, british);
            tiles.Add(("british idle", Compose(bs, "idle_01_up", null)));
            tiles.Add(("british wall hit", Compose(bs, "wall_splat", null)));
            tiles.Add(("british tea", Compose(bs, "tea_sip_06", null)));
            tiles.Add(("british umbrella", Compose(bs, "umbrella_twirl_05", null)));
        }
        using (var big = new SpriteSet(320))
        {
            string last = "";
            foreach (var anim in SkinLibrary.Ghost.Def.Anims.Values)
                foreach (var f in anim.Frames) { big.Get(f); last = f; }
            tiles.Add(($"cache {big.CachedBytes / 1048576.0:0.0} of {SpriteSet.CacheBytes >> 20} MB", Compose(sprites, last, null)));
        }

        foreach (var (name, image) in tiles.Skip(3))
            image.Save(Path.Combine(folder, $"fx_{name.Replace(' ', '_').Replace(",", "").Replace("+", "and")}.png"), ImageFormat.Png);

        SaveSheet(tiles, Path.Combine(folder, "sheet.png"));
        foreach (var (_, image) in tiles) image.Dispose();
        PropMemory(folder);
    }

    /// <summary>
    /// Plays every idle routine of the British skin at 150% scaling (pet 210 px) and writes the most
    /// frame-cache memory it needed, and the process's private bytes, to memory.txt for CI.
    /// </summary>
    private static void PropMemory(string folder)
    {
        var british = SkinLibrary.LoadAll().FirstOrDefault(k => k.Id == "british");
        if (british == null) return;
        var lines = new List<string>();
        foreach (int size in new[] { 140, 210 })
        {
            using var sprites = new SpriteSet(size, british);
            long max = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int frames = 0;
            foreach (var idle in british.Def.Idles)
                foreach (var name in idle.Play)
                {
                    var anim = british.Anim(name);
                    if (anim == null) continue;
                    foreach (int i in anim.Play ?? Enumerable.Range(0, anim.Frames.Count).ToList())
                    {
                        _ = sprites.Get(anim.Frames[i]);
                        frames++;
                        max = Math.Max(max, sprites.CachedBytes);
                    }
                }
            foreach (var f in new[] { "idle_01_up", "walkR_01", "talking_01", "wall_splat", "sleeping_01" })
            { _ = sprites.Get(f); max = Math.Max(max, sprites.CachedBytes); }
            GC.Collect();
            long priv = System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64;
            lines.Add($"pet {size}px: {frames} prop steps, frame cache max {max / 1024 / 1024.0:0.0} MB (cap {SpriteSet.CacheBytes >> 20} MB), " +
                      $"{watch.Elapsed.TotalMilliseconds / Math.Max(1, frames):0.0} ms per step, process private {priv / 1024 / 1024.0:0.0} MB");
        }
        File.WriteAllLines(Path.Combine(folder, "memory.txt"), lines);
    }

    /// <summary>
    /// `--render-settings &lt;folder&gt; light|dark`: opens the settings window off-screen with the default
    /// settings, saves each page (and the bubbles in that theme) as PNG, plus one JPEG sheet for CI.
    /// </summary>
    public static void RenderSettings(string folder, bool dark, string lang)
    {
        Directory.CreateDirectory(folder);
        Theme.Force(dark ? Theme.Dark : Theme.Light);
        L.Set(lang);
        var store = new ConfigStore();
        store.ReloadIfChanged();
        store.Settings.Theme = dark ? "dark" : "light"; // closing a page puts back the saved theme
        store.Settings.Language = lang;
        L.LocalizeReminders(store.Settings, lang);
        store.ReloadIfChanged(); // picks up lines.<lang>.json now that the language is set
        var host = new SettingsHost { Current = () => store.Settings, Clone = store.CloneSettings, Save = _ => { }, Skins = SkinLibrary.LoadAll };
        string tag = (dark ? "dark" : "light") + "-" + lang;
        var lines = store.Lines;
        var shots = new List<Bitmap>();
        for (int page = 0; page < 7; page++)
        {
            // Pages 0-5, then 6 = the Characters page showing the ghost's skins.
            using var form = new SettingsForm(host, Math.Min(page, 5)) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0), ShowInTaskbar = false };
            form.Show();
            if (page == 6) form.ShowGhostSkins();
            for (int i = 0; i < 5; i++) { Application.DoEvents(); Thread.Sleep(20); }
            string px = form.PreviewImage is Bitmap pb ? pb.GetPixel(pb.Width / 2, pb.Height / 3).Name : "none";
            File.AppendAllText(Path.Combine(folder, "theme.txt"), $"page {page}: dark={Theme.Current.Dark} preview fill={px}\n");
            var shot = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(shot, new Rectangle(0, 0, form.Width, form.Height));
            shot.Save(Path.Combine(folder, $"settings_{page}_{tag}.png"), ImageFormat.Png);
            shots.Add(shot);
            form.Close();
        }
        // Bubbles in this theme, outlined and soft, on a neutral desktop blue.
        var bubbles = new Bitmap(900, 170);
        using (var g = Graphics.FromImage(bubbles))
        {
            g.Clear(Color.FromArgb(58, 108, 165));
            int x = 8;
            foreach (var (kind, outline) in new[] { (BubbleKind.Say, true), (BubbleKind.Reminder, true), (BubbleKind.Thought, false) })
            {
                string text = kind switch
                {
                    BubbleKind.Reminder => store.Settings.Reminders[0].Lines[0],
                    BubbleKind.Thought => lines.Idle[0],
                    _ => lines.Click[0] + " " + lines.Greeting[0],
                };
                using var b = SpeechBubble.Draw(text, kind, 1f, outline, false, out _);
                g.DrawImage(b, x, 8);
                x += b.Width + 12;
            }
        }
        shots.Add(bubbles);

        // Sheet: 2 columns of full-size shots, then JPEG.
        const float k = 0.55f; // small enough to pass through CI annotations
        int cw = (int)(shots.Max(s => s.Width) * k), ch = (int)(shots.Max(s => s.Height) * k);
        using var sheet = new Bitmap(cw * 2, ch * ((shots.Count + 1) / 2), PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.Gray);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < shots.Count; i++) g.DrawImage(shots[i], i % 2 * cw, i / 2 * ch, shots[i].Width * k, shots[i].Height * k);
        }
        var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(Encoder.Quality, 55L);
        sheet.Save(Path.Combine(folder, $"settings_{tag}.jpg"), jpeg, p);
        foreach (var s in shots) s.Dispose();
    }

    private const int M = 51; // margin around the 140 px sprite, like the real canvas

    private static Bitmap Compose(SpriteSet sprites, string frame, Action<Graphics>? overlay, float sx = 1, float sy = 1, float rot = 0)
    {
        int size = sprites.Size, c = size + 2 * M;
        var b = new Bitmap(c, c, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.Bilinear;
        float px = M + size / 2f, py = rot != 0 ? M + size / 2f : M + (float)(size * SpriteSet.BaselineRatio);
        g.TranslateTransform(px, py);
        g.RotateTransform(rot);
        g.ScaleTransform(sx, sy);
        g.TranslateTransform(-px, -py);
        SpriteSet.Draw(g, sprites.Get(frame), M, M, size);
        g.ResetTransform();
        overlay?.Invoke(g);
        return b;
    }

    /// <summary>All tiles on one blue sheet with labels, small enough to pass through CI annotations.</summary>
    private static void SaveSheet(List<(string name, Bitmap image)> tiles, string path)
    {
        const int cols = 4, cell = 200, label = 16;
        int rows = (tiles.Count + cols - 1) / cols;
        using var sheet = new Bitmap(cols * cell, rows * (cell + label), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.FromArgb(58, 108, 165));
        using var font = new Font("Segoe UI", 11, GraphicsUnit.Pixel);
        for (int i = 0; i < tiles.Count; i++)
        {
            var (name, img) = tiles[i];
            int x = i % cols * cell, y = i / cols * (cell + label);
            float k = Math.Min(1f, Math.Min((cell - 8f) / img.Width, (cell - 8f) / img.Height));
            g.DrawImage(img, x + 4, y + 4, img.Width * k, img.Height * k);
            g.DrawString(name, font, Brushes.White, x + 4, y + cell);
        }
        // Quantise a little (indexed PNG isn't easy in GDI+); a JPEG is small enough for the annotations.
        var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(Encoder.Quality, 60L);
        using var flat = new Bitmap(sheet.Width, sheet.Height, PixelFormat.Format24bppRgb);
        using (var fg = Graphics.FromImage(flat)) fg.DrawImage(sheet, 0, 0);
        flat.Save(Path.ChangeExtension(path, ".jpg"), jpeg, p);
        sheet.Save(path, ImageFormat.Png);
    }
}
