using System.Text.Json;

namespace MaiFigure;

internal sealed class AppReaction
{
    /// <summary>For "games": the game's id (umamusume, endfield, league). Its process names are built in.</summary>
    public string? Game { get; set; }
    public List<string> Match { get; set; } = new();
    public List<string> Lines { get; set; } = new();
    public string? Frame { get; set; }
}

internal sealed class LinesConfig
{
    public List<string> Greeting { get; set; } = new();
    public string? GreetingFrame { get; set; }
    public List<string> Click { get; set; } = new();
    public List<string> Grabbed { get; set; } = new();
    public List<string> Thrown { get; set; } = new();
    public string? ThrownFrame { get; set; }
    public List<string> Wake { get; set; } = new();
    public List<string> Idle { get; set; } = new();
    public List<string> Ignored { get; set; } = new();
    public string? IgnoredFrame { get; set; }
    public List<string> Shaken { get; set; } = new();
    public List<string> Angry { get; set; } = new();
    /// <summary>Easter egg: a rare line used instead of "angry" (only the Cantonese file has one).</summary>
    public List<string> AngryRare { get; set; } = new();
    /// <summary>Chance (0 to 1) that an angry outburst uses an "angry_rare" line.</summary>
    public double AngryRareChance { get; set; } = 0.1;
    public List<string> SulkPoked { get; set; } = new();
    public List<AppReaction> Apps { get; set; } = new();
    /// <summary>Null when the file has no "games" section (older files): the built-in lines are used.</summary>
    public List<AppReaction>? Games { get; set; }
    /// <summary>
    /// Optional, for a skin's own lines: what the built-in reminders say while it is worn, by id
    /// ("water", "stretch", "eyes"). Reminders the user wrote or edited keep their own lines.
    /// </summary>
    public Dictionary<string, List<string>>? Reminders { get; set; }
}

internal sealed class Reminder
{
    public string Name { get; set; } = "";
    public double EveryMinutes { get; set; } = 60;
    public bool Enabled { get; set; } = true;
    public string? Frame { get; set; }
    public List<string> Lines { get; set; } = new();
}

internal sealed class SettingsConfig
{
    /// <summary>File format version, for future upgrades.</summary>
    /// <summary>Keys this version doesn't know (hand edits, newer versions): kept when the app saves.</summary>
    [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    public int Version { get; set; } = 1;
    public bool StartWithWindows { get; set; }
    public double PetSizePercent { get; set; } = 100;
    public bool WalkEnabled { get; set; } = true;
    public bool RandomActions { get; set; } = true;
    public bool RemindersEnabled { get; set; } = true;
    public bool QuietMode { get; set; }
    public string Theme { get; set; } = "system";
    public string Language { get; set; } = "en";
    public double IgnoredMinutes { get; set; } = 45;
    public double SleepAfterSeconds { get; set; } = 120;
    public double IdleChatMinMinutes { get; set; } = 3;
    public double IdleChatMaxMinutes { get; set; } = 8;
    public bool AppReactions { get; set; } = true;
    public bool CheckUpdates { get; set; } = true;
    public double AppReactionCooldownMinutes { get; set; } = 20;
    public bool HideWhenFullscreen { get; set; } = true;
    public bool BubbleOutline { get; set; } = true;
    public bool TypingBounce { get; set; } = true;
    public string Skin { get; set; } = "ghost";
    public bool AutoCostumes { get; set; } = true;
    /// <summary>Who is on the desktop: "ghost" (default) or "yukino" (v2.0 trial). Only one at a time.</summary>
    public string Character { get; set; } = "ghost";
    /// <summary>Extra process names per game id, e.g. { "infinitynikki": ["mygame"] }.</summary>
    public Dictionary<string, string[]> GameNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<Reminder> Reminders { get; set; } = new();
}

/// <summary>
/// Keeps lines.json and settings.json in %APPDATA%\MaiFigure. Writes the defaults on first run,
/// and reloads a file when it changes on disk. A broken file keeps the last good version.
/// </summary>
internal sealed class ConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        // Keep non-English lines readable when the app writes the file.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MaiFigure");

    /// <summary>lines.json for English, or lines.&lt;language&gt;.json when that file exists.</summary>
    public string LinesPath
    {
        get
        {
            string lang = (Settings?.Language ?? "en").Trim();
            if (lang.Length > 0 && !lang.Equals("en", StringComparison.OrdinalIgnoreCase)
                && lang.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
            {
                // Exact file first (lines.zh-HK.json), then the built-in one it maps to (lines.zh-Hant.json).
                foreach (string code in new[] { lang, L.Languages[L.IndexOf(lang)].code })
                {
                    string p = Path.Combine(Folder, $"lines.{code}.json");
                    if (code != "en" && File.Exists(p)) return p;
                }
            }
            return Path.Combine(Folder, "lines.json");
        }
    }

    private string _loadedLinesPath = "";

    /// <summary>"en" plus every code that has a lines.&lt;code&gt;.json in the folder.</summary>
    public string[] LanguageCodes()
    {
        var codes = new List<string> { "en" };
        try
        {
            foreach (var f in Directory.GetFiles(Folder, "lines.*.json"))
            {
                string code = Path.GetFileName(f)["lines.".Length..^".json".Length];
                if (code.Length > 0 && !codes.Contains(code, StringComparer.OrdinalIgnoreCase)) codes.Add(code);
            }
        }
        catch { }
        return codes.ToArray();
    }
    public string SettingsPath => Path.Combine(Folder, "settings.json");

    public LinesConfig Lines { get; private set; }
    public SettingsConfig Settings { get; private set; }

    /// <summary>Raised with a short message when a file could not be read.</summary>
    public event Action<string>? Problem;

    private bool _settingsBroken;

    /// <summary>A deep copy of the current settings, to change and pass to SaveSettings.</summary>
    public SettingsConfig CloneSettings() => Parse<SettingsConfig>(JsonSerializer.Serialize(Settings, Options))!;

    /// <summary>
    /// Saves settings.json (with its explanatory comments) and makes it the current settings.
    /// Written to a temp file first, so a crash can't leave half a file. A file that didn't parse
    /// is kept as settings.broken.json instead of being lost.
    /// </summary>
    public void SaveSettings(SettingsConfig s)
    {
        Settings = s;
        try
        {
            Directory.CreateDirectory(Folder);
            if (_settingsBroken && File.Exists(SettingsPath))
                File.Copy(SettingsPath, Path.Combine(Folder, "settings.broken.json"), overwrite: true);
            string tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, SettingsWriter.Write(s, Options));
            File.Move(tmp, SettingsPath, overwrite: true);
            _settingsStamp = File.GetLastWriteTimeUtc(SettingsPath); // don't reload our own write
            _settingsBroken = false;
        }
        catch (Exception ex)
        {
            Log.Write("Could not save settings: " + ex.Message);
        }
    }

    private DateTime _linesStamp, _settingsStamp;

    public ConfigStore()
    {
        // Built-in defaults first, so the pet always has something to say.
        Lines = Parse<LinesConfig>(ReadDefault("lines.json"))!;
        Settings = Parse<SettingsConfig>(ReadDefault("settings.json"))!;
        try
        {
            Directory.CreateDirectory(Folder);
            string en = Path.Combine(Folder, "lines.json");
            if (!File.Exists(en)) File.WriteAllText(en, ReadDefault("lines.json"));
            foreach (var (code, _) in L.Languages.Skip(1))
            {
                string f = Path.Combine(Folder, $"lines.{code}.json");
                if (!File.Exists(f)) File.WriteAllText(f, ReadDefault($"lines.{code}.json"));
            }
            UpgradeUntouchedLines();
            if (!File.Exists(SettingsPath)) File.WriteAllText(SettingsPath, ReadDefault("settings.json"));
        }
        catch (Exception) { /* read-only profile: run on defaults */ }
        // The owner calls ReloadIfChanged() once it has subscribed to Problem.
    }

    /// <summary>Cheap check (two file timestamps). Call every few seconds.</summary>
    public void ReloadIfChanged()
    {
        var before = Settings;
        Settings = Load(SettingsPath, ref _settingsStamp, Settings, out bool broken);
        if (broken) _settingsBroken = true;
        else if (!ReferenceEquals(before, Settings)) _settingsBroken = false;
        string lp = LinesPath;
        if (lp != _loadedLinesPath) { _loadedLinesPath = lp; _linesStamp = default; } // language switched
        Lines = Load(lp, ref _linesStamp, Lines, out _);
    }

    private T Load<T>(string path, ref DateTime stamp, T current, out bool broken) where T : class
    {
        broken = false;
        try
        {
            if (!File.Exists(path)) return current;
            var t = File.GetLastWriteTimeUtc(path);
            if (t == stamp) return current;
            string text = File.ReadAllText(path); // may throw IOException mid-save: retried next time
            stamp = t;                            // past this point a broken file is reported once
            return Parse<T>(text) ?? current;
        }
        catch (JsonException ex)
        {
            broken = true;
            Problem?.Invoke(L.F("I couldn't read {0} (line {1}). Still using the old one!", Path.GetFileName(path), (ex.LineNumber ?? 0) + 1));
            return current;
        }
        catch (IOException)
        {
            return current; // probably mid-save; try again next time
        }
    }

    private static T? Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

    /// <summary>Parses a lines file (same format as lines.json), e.g. a skin's own lines.</summary>
    public static LinesConfig? ParseLines(string json) => Parse<LinesConfig>(json);

    /// <summary>The built-in game lines for a language, for lines files written before games existed.</summary>
    public List<AppReaction> DefaultGames(string language)
    {
        string code = L.Languages[L.IndexOf(language)].code;
        string name = code == "en" ? "lines.json" : $"lines.{code}.json";
        if (_defaultGames.TryGetValue(name, out var g)) return g;
        try { g = Parse<LinesConfig>(ReadDefault(name))?.Games ?? new(); }
        catch (Exception) { g = new(); }
        return _defaultGames[name] = g;
    }

    private readonly Dictionary<string, List<AppReaction>> _defaultGames = new();

    // SHA-256 (first 16 hex) of every lines file an older version wrote, after CRLF -> LF and BOM strip.
    // A file that still matches one of these was never edited, so it gets the new built-in lines
    // (e.g. v1.4 rewrote the Traditional Chinese lines in Cantonese). Edited files are left alone.
    private static readonly HashSet<string> OldDefaultLines = new()
    {
        "0938375ef17db0ed", "5b29ad8fdf0cf4a1", "8f127cf04d7fa4aa", "96d78f9d1bcabaf8", "c1fe9e31fc2316bc",
        "6e206e1a6aa32065", "9f9c15525caf0f8d", "d641fb548aa71160",
        "2d44c753c4302625", "79deb1c9b99ea8dd", "adff79f8d6ce3c38",
        "21d4aafcef373abb", "64e7d212b5750097", "b5d8188cd7f89181",
        "153bf173aa1f5ca6", // v1.4.0-beta.1 Cantonese, before the easter egg
        "2b897c426c19fc12", // v1.4.0-beta.2, one easter-egg line
    };

    private void UpgradeUntouchedLines()
    {
        foreach (var name in new[] { "lines.json" }.Concat(L.Languages.Skip(1).Select(l => $"lines.{l.code}.json")))
        {
            try
            {
                string path = Path.Combine(Folder, name);
                if (!File.Exists(path)) continue;
                string now = ReadDefault(name);
                string have = File.ReadAllText(path);
                if (Normal(have) == Normal(now) || !OldDefaultLines.Contains(Hash(have))) continue;
                File.WriteAllText(path, now);
                Log.Write($"Updated {name} to this version's built-in lines (it was never edited)");
            }
            catch (Exception) { /* keep the old file */ }
        }
        static string Normal(string s) => s.Replace("\r\n", "\n").TrimStart('\uFEFF');
        static string Hash(string s) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Normal(s))))[..16].ToLowerInvariant();
    }

    private static string ReadDefault(string name)
    {
        using var s = typeof(ConfigStore).Assembly.GetManifestResourceStream("defaults." + name)!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
