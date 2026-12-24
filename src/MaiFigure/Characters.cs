namespace MaiFigure;

/// <summary>Who can live on the desktop (Settings > Characters). Each skin names its character.</summary>
internal sealed record CharacterInfo(string Id, string Name, bool Available);

internal static class Characters
{
    /// <summary>The ghost, then Jerry's own characters: placeholders until their art exists.</summary>
    public static readonly CharacterInfo[] All =
    {
        new("ghost", "Ghost", true),
        new("shiumai", "Shiumai", false),
        new("yukino", "Yukino", SkinLibrary.Yukino != null),   // v2.0 trial: a second figure beside the ghost
    };
}
