namespace MaiFigure;

/// <summary>A game MaiFigure knows by its process names.</summary>
internal sealed record Game(string Id, string Name, string[] InGame, string[] Lobby)
{
    /// <summary>Short name for small labels (skin cards), English; translate with L.T.</summary>
    public string ShortName => Id switch { "umamusume" => "Umamusume", "endfield" => "Endfield", "infinitynikki" => "Infinity Nikki", "league" => "League", _ => Name };

    public static Game? ById(string id) => Games.All.FirstOrDefault(g => g.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Spots a few games from the name of the app in front (or running). MaiFigure only ever reads the
/// process name and the window's size: it never reads game memory, injects anything or draws
/// inside a game, so anti-cheat (Vanguard, CrackProof) has nothing to object to.
/// While a game itself is in front, the typing-bounce keyboard hook is switched off as well.
/// </summary>
internal static class Games
{
    public static readonly Game[] All =
    {
        new("umamusume", "Umamusume: Pretty Derby",
            new[] { "umamusume", "umamusumeprettyderby", "umamusumeprettyderby_jpn", "komoeumamusume" }, Array.Empty<string>()),
        new("endfield", "Arknights: Endfield",
            new[] { "endfield" }, Array.Empty<string>()),   // Endfield.exe (seen in crash reports); its launcher is a generic Launcher.exe: not matched
        new("infinitynikki", "Infinity Nikki",
            new[] { "x6game-win64-shipping", "x6game", "infinitynikki" }, Array.Empty<string>()),   // Unreal game "X6Game" (crash dialog "UE-X6Game"); NOT confirmed on a PC yet. Its launcher is a generic launcher.exe: not matched
        new("league", "League of Legends",
            new[] { "league of legends" }, new[] { "leagueclient", "leagueclientux", "riotclientservices", "riotclientux" }),
    };

    /// <summary>Extra process names per game id, from settings.json "game_names" (for a PC where a game's name differs).</summary>
    public static Dictionary<string, string[]>? Extra { get; set; }

    /// <summary>The game an app belongs to, and whether it's the game itself (not its lobby or launcher).</summary>
    public static (Game? game, bool inGame) Match(string app)
    {
        if (string.IsNullOrEmpty(app)) return (null, false);
        foreach (var g in All)
        {
            if (Extra != null && Extra.TryGetValue(g.Id, out var more) && more != null
                && more.Any(n => n.Equals(app, StringComparison.OrdinalIgnoreCase)
                              || n.Equals(app + ".exe", StringComparison.OrdinalIgnoreCase)))
                return (g, true);
            if (g.InGame.Contains(app, StringComparer.OrdinalIgnoreCase)) return (g, true);
            if (g.Lobby.Contains(app, StringComparer.OrdinalIgnoreCase)) return (g, false);
        }
        return (null, false);
    }

    /// <summary>True when an entry of a skin's "apps" list matches a running process name.</summary>
    public static bool AppMatches(string entry, string process)
    {
        if (entry.StartsWith("game:", StringComparison.OrdinalIgnoreCase))
        {
            var (g, _) = Match(process);
            return g != null && g.Id.Equals(entry[5..], StringComparison.OrdinalIgnoreCase);
        }
        return entry.Equals(process, StringComparison.OrdinalIgnoreCase)
            || entry.Equals(process + ".exe", StringComparison.OrdinalIgnoreCase);
    }
}
