using System.Drawing;
using System.Drawing.Imaging;

namespace MaiFigure;

/// <summary>
/// `MaiFigure.exe --render-preview <folder>` saves the code-drawn graphics (bubbles, Zzz) as PNGs
/// and exits. CI runs it on Windows so the drawing can be checked without a person at the PC.
/// </summary>
internal static class SelfTest
{
    public static void RenderPreview(string folder)
    {
        Directory.CreateDirectory(folder);
        const string say = "Hi! Need a break? I've been watching you work for a while now.";
        foreach (float scale in new[] { 1f, 1.5f })
            foreach (bool outline in new[] { true, false })
                foreach (BubbleKind kind in Enum.GetValues<BubbleKind>())
                    foreach (bool flipped in new[] { false, true })
                    {
                        string text = kind == BubbleKind.Reminder ? "Stand up and stretch for 2 minutes!" : say;
                        using var b = SpeechBubble.Draw(text, kind, scale, outline, flipped, out var tip);
                        // Mark the tail tip so placement can be checked.
                        using (var g = Graphics.FromImage(b))
                        using (var red = new SolidBrush(Color.Red))
                            g.FillRectangle(red, tip.X - 1, tip.Y - 1, 2, 2);
                        b.Save(Path.Combine(folder, $"bubble_{kind}_{(outline ? "outline" : "soft")}_{(flipped ? "below" : "above")}_x{scale}.png"), ImageFormat.Png);
                    }
        for (int p = 0; p < SpriteSet.ZzzPhases; p++)
        {
            using var z = SpriteSet.RenderSleepPreview(256, p);
            z.Save(Path.Combine(folder, $"zzz_{p}.png"), ImageFormat.Png);
        }
    }
}
