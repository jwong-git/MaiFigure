namespace MaiFigure;

/// <summary>Who can live on the desktop (Settings > Characters). Each skin names its character.</summary>
internal sealed record CharacterInfo(string Id, string Name, bool Available);

internal static class Characters
{
    /// <summary>The ghost, then Jerry's own characters: placeholders until their art exists.</summary>
    public static readonly CharacterInfo[] All =
    {
        new("ghost", "Ghosty", true),                            // Jerry 2026-12-26: "Ghosty" (Chinese name unchanged)
        new("yukino", "Yukino", SkinLibrary.Yukino != null),
        new("shiumai", "Shiumai", false),
    };
}
