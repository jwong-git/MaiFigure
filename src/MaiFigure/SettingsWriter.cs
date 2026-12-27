using System.Text;
using System.Text.Json;

namespace MaiFigure;

/// <summary>
/// Writes settings.json in the same friendly, commented layout as the default file, so saving from
/// the app (tray toggles now, the settings window later) never strips the explanations.
/// </summary>
internal static class SettingsWriter
{
    // (json key, comment shown above it; null = no comment, keeps it grouped with the line above)
    private static readonly (string key, string? comment)[] Layout =
    {
        ("version", "File format version. Leave this as it is."),
        ("start_with_windows", "Start MaiFigure when you sign in to Windows."),
        ("pet_size_percent", "Size of the ghost, in percent (60 to 200)."),
        ("walk_enabled", "Let the ghost wander along the taskbar."),
        ("random_actions", "Now and then the ghost jumps or makes a face (wave, surprised, thinking)."),
        ("reminders_enabled", "Show the reminders listed at the bottom."),
        ("quiet_mode", "Quiet mode: no chatting on its own. It still answers clicks and reminders."),
        ("theme", "Colours of the bubbles, tray menu and settings window: \"light\", \"dark\" or \"system\" (follow Windows)."),
        ("language", "Language of the settings window, menu and the ghost's lines: \"en\", \"ja\", \"zh-Hant\" or \"zh-Hans\".\n" +
                      "Lines come from lines.json (English) or lines.<code>.json. Your own code (e.g. \"ko\") works if lines.ko.json exists."),
        ("ignored_minutes", "Minutes of you being at the PC without touching the ghost before it gets a bit sad (0 = never)."),
        ("sleep_after_seconds", "Seconds without keyboard or mouse input before the ghost falls asleep."),
        ("idle_chat_min_minutes", "The ghost says a random \"idle\" line every this many minutes (a random time in between)."),
        ("idle_chat_max_minutes", null),
        ("app_reactions", "React when you switch to an app listed in lines.json. The same app gets at most one line per cooldown."),
        ("app_reaction_cooldown_minutes", null),
        ("check_updates", "Look for a new MaiFigure version on GitHub about once a day. Nothing downloads until you press Update\n" +
                          "(Settings > About). false = never go online."),
        ("hide_when_fullscreen", "When a game or video is fullscreen, hide the ghost (true) or just keep it quiet (false)."),
        ("bubble_outline", "Speech bubble style: true = dark outline (default), false = softer look without the outline."),
        ("typing_bounce", "The ghost bounces a little while you type. It only counts key presses, never which keys."),
        ("skin", "Which skin the pet wears: \"ghost\" (built in), or the name of a .maiskin file (or folder) in %APPDATA%\\MaiFigure\\skins."),
        ("auto_costumes", "Wear a costume automatically while an app or game listed in its skin.json is the app in front."),
        ("character", "Who lives on your desktop: \"ghost\" (default) or \"yukino\" (trial). Only one at a time; skins are for the ghost."),
        ("game_names", "Extra app names for a game, if MaiFigure doesn't spot it on your PC. Game ids: umamusume, endfield,\n" +
                       "infinitynikki, league. Example: { \"infinitynikki\": [\"x6game-win64-shipping\"] }. The log (Settings > About >\n" +
                       "Open log) shows the name of each app you switch to: \"App in front: <name>\"."),
        ("reminders", "Repeating reminders. Set \"enabled\": false to turn one off, or add your own.\n" +
                      "A reminder waits if you're away from the PC, and pops up when you're back."),
    };

    public static string Write(SettingsConfig s, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(s, options));
        var values = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        var sb = new StringBuilder();
        sb.Append("{\n  // MaiFigure settings. Save the file and the ghost picks up changes within a few seconds.\n");

        var keys = Layout.Select(l => l.key).Where(values.ContainsKey).ToList();
        // Anything not in the layout (added in a later version) still gets written, at the end.
        keys.AddRange(values.Keys.Where(k => Layout.All(l => l.key != k)));

        for (int i = 0; i < keys.Count; i++)
        {
            string key = keys[i];
            string? comment = Layout.FirstOrDefault(l => l.key == key).comment;
            if (comment != null)
            {
                sb.Append('\n');
                foreach (var line in comment.Split('\n')) sb.Append("  // ").Append(line).Append('\n');
            }
            string value = key == "reminders" ? Reminders(values[key]) : values[key].GetRawText();
            sb.Append("  \"").Append(key).Append("\": ").Append(value);
            sb.Append(i < keys.Count - 1 ? ",\n" : "\n");
        }
        sb.Append("}\n");
        return sb.ToString();
    }

    /// <summary>One reminder per block, like the default file.</summary>
    private static string Reminders(JsonElement list)
    {
        var items = list.EnumerateArray().ToList();
        if (items.Count == 0) return "[]";
        var sb = new StringBuilder("[\n");
        for (int i = 0; i < items.Count; i++)
        {
            sb.Append("    ").Append(items[i].GetRawText()); // compact, one line each
            sb.Append(i < items.Count - 1 ? ",\n" : "\n");
        }
        return sb.Append("  ]").ToString();
    }
}
