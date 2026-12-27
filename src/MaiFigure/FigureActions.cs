using System.Text.Json;

namespace MaiFigure;

/// <summary>One entry of a character action: an animation and the line said with it (per language).</summary>
internal sealed class ActionEntry
{
    public string Anim { get; set; } = "";
    public Dictionary<string, string> Line { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The line in the menu language, else English, else nothing.</summary>
    public string? Text(string lang) =>
        Line.TryGetValue(lang, out var t) && !string.IsNullOrWhiteSpace(t) ? t
        : Line.TryGetValue("en", out var e) && !string.IsNullOrWhiteSpace(e) ? e : null;
}

/// <summary>
/// A character's actions (actions.json beside its skin.json; Jerry, 2026-12-26): each action
/// (app_start, click, big_throw, wake_up, ignored, idle...) lists entries that pair an animation
/// with a line. One entry is picked at random and both play together. An action with no entries is silent.
/// </summary>
internal sealed class FigureActions
{
    public Dictionary<string, List<ActionEntry>> Actions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>app_&lt;group&gt; → process names of the app in front (lower case, no .exe).</summary>
    public Dictionary<string, List<string>> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The app action for a foreground process name, or null.</summary>
    public string? AppAction(string process) =>
        Apps.FirstOrDefault(kv => kv.Value.Any(n => string.Equals(n, process, StringComparison.OrdinalIgnoreCase))).Key;

    private readonly Random _rng = new();
    private readonly Dictionary<string, int> _last = new(StringComparer.OrdinalIgnoreCase);

    public bool Has(string action) => Actions.TryGetValue(action, out var l) && l.Count > 0;

    /// <summary>A random entry of the action, not the same as last time when there is a choice.</summary>
    public ActionEntry? Pick(string action)
    {
        if (!Actions.TryGetValue(action, out var list) || list.Count == 0) return null;
        int i = _rng.Next(list.Count);
        if (list.Count > 1 && _last.TryGetValue(action, out int prev) && i == prev) i = (i + 1 + _rng.Next(list.Count - 1)) % list.Count;
        _last[action] = i;
        return list[i];
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    public static FigureActions? Load(Skin skin)
    {
        try
        {
            using var s = skin.Open("actions.json");
            if (s == null) return null;
            var a = JsonSerializer.Deserialize<FigureActions>(s, Options);
            if (a == null) return null;
            // Case-insensitive keys after deserialising.
            a.Actions = new Dictionary<string, List<ActionEntry>>(a.Actions, StringComparer.OrdinalIgnoreCase);
            foreach (var e in a.Actions.Values.SelectMany(x => x))
                e.Line = new Dictionary<string, string>(e.Line, StringComparer.OrdinalIgnoreCase);
            return a;
        }
        catch (Exception ex)
        {
            Log.Write($"Skin {skin.Id}: could not read actions.json: {ex.Message}");
            return null;
        }
    }
}
