namespace MaiFigure;

/// <summary>
/// Decides what the pet says and when: greetings, click replies, idle musings, reminders and
/// reactions to the app in front. Everything runs locally from lines.json and settings.json.
/// </summary>
internal sealed class Companion : IDisposable
{
    private readonly PetWindow _pet;
    private readonly ConfigStore _store = new();
    private readonly ForegroundWatcher _fg = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Random _rng = new();
    private readonly KeyboardHook _keys;

    /// <summary>The settings in force. Change them with UpdateSettings so they are saved.</summary>
    public SettingsConfig Settings => _store.Settings;

    /// <summary>Raised after settings change. True when settings.json was changed outside the app.</summary>
    public event Action<bool>? SettingsApplied;

    /// <summary>A copy of the settings to edit (settings window).</summary>
    public SettingsConfig CloneSettings() => _store.CloneSettings();

    /// <summary>Saves a whole edited copy (settings window's Save) and applies it.</summary>
    public void ReplaceSettings(SettingsConfig s)
    {
        _store.SaveSettings(s);
        ApplySettings(_pet.Now);
    }

    /// <summary>Says one of a reminder's lines right now (settings window's Test now).</summary>
    public void TestReminder(Reminder r)
    {
        var lines = ReminderLines(r).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        if (lines.Count == 0) return;
        _body.Say(lines[_rng.Next(lines.Count)], BubbleKind.Reminder, r.Frame ?? "thinking");
    }

    public string[] LanguageCodes() => _store.LanguageCodes();

    private List<Skin> _skins = new();
    private Skin? _costumeFor;          // costume worn because its app is in front
    private bool _inGame;               // a known game itself (not its lobby) is in front

    /// <summary>Every skin and costume that can be picked (built-in first). Reads the skins folder again.</summary>
    public IReadOnlyList<Skin> Skins()
    {
        _skins = SkinLibrary.LoadAll();
        _costumeFor = null;
        UpdateSkin();
        return _skins;
    }

    public string SkinsFolder => SkinLibrary.Folder;

    /// <summary>What the ghost says: the worn skin's own lines (British), else the language's lines.</summary>
    private LinesConfig Lines => _pet.Skin?.OwnLines() ?? _store.Lines;

    /// <summary>A reminder's lines, in the worn skin's own words when it has them and the reminder is built in.</summary>
    private List<string> ReminderLines(Reminder r)
    {
        if (_pet.Skin?.OwnLines()?.Reminders is { } own && L.BuiltInReminderId(r) is { } id
            && own.TryGetValue(id, out var lines) && lines.Count > 0) return lines;
        return r.Lines;
    }

    /// <summary>
    /// "Change skin automatically by app" on: the skin follows the app in front, and the plain ghost
    /// shows when no skin matches. Off: the skin picked in Settings > Characters, always.
    /// </summary>
    private void UpdateSkin()
    {
        var s = _store.Settings;
        Skin chosen = _skins.FirstOrDefault(k => k.Id.Equals(s.Skin, StringComparison.OrdinalIgnoreCase)) ?? SkinLibrary.Ghost;
        _pet.Skin = s.AutoCostumes ? _costumeFor ?? SkinLibrary.Ghost : chosen;
    }

    /// <summary>
    /// Wears a costume only while one of its apps is the app in front, and takes it off when you
    /// switch away. Uses the foreground app name the watcher already reads, so it costs nothing extra.
    /// </summary>
    private void CheckCostumes()
    {
        Skin? want = null;
        string app = _fg.App;
        if (_store.Settings.AutoCostumes && app.Length > 0 && app != "maifigure")
            want = _skins.FirstOrDefault(k => k.Def.Apps.Any(a => Games.AppMatches(a, app)));
        else if (app == "maifigure") want = _costumeFor; // our own settings window: keep what it wears
        if (ReferenceEquals(want, _costumeFor)) return;
        _costumeFor = want;
        Log.Write(want != null ? $"Wearing costume '{want.Id}': {app} is in front" : "Costume off");
        UpdateSkin();
    }

    /// <summary>Edits a copy of the settings, saves settings.json (comments kept) and applies it.</summary>
    public void UpdateSettings(Action<SettingsConfig> change)
    {
        var s = _store.CloneSettings();
        change(s);
        _store.SaveSettings(s);
        ApplySettings(_pet.Now);
    }

    private readonly Dictionary<string, double> _reminderDue = new();
    private readonly Dictionary<string, double> _appCooldown = new();
    private double _nextIdleChat, _nextReload, _greetAt, _ignoredSince;
    private bool _hiddenForFullscreen;
    private IntPtr _fullscreenOverride;   // a fullscreen window the user chose to show the ghost over
    private double _lastAutoTalk = double.MinValue, _visibleSince;
    private bool _wasVisible = true;
    private const double AutoTalkGap = 20; // seconds between bubbles the ghost starts on its own

    private bool RemindersEnabled => _store.Settings.RemindersEnabled;
    private bool QuietMode => _store.Settings.QuietMode;

    /// <summary>True when the user hid the pet from the menu (so fullscreen logic must not show it).</summary>
    public bool UserHidden { get; set; }

    public string LinesPath => LinesPath;
    public string SettingsPath => _store.SettingsPath;
    public string Folder => _store.Folder;

    private IFigure _body;

    /// <summary>
    /// The character on screen. Only one at a time (Jerry, 2026-12-24): the other one is suspended,
    /// so it holds no frames. Talking, reminders and hiding all go through the one on screen.
    /// </summary>
    public IFigure Body => _body;

    public void SetBody(IFigure figure)
    {
        if (ReferenceEquals(figure, _body)) return;
        var old = _body;
        _body = figure;
        if (figure is FigureWindow fw && !ReferenceEquals(fw, _attached))
        {
            _attached = fw;
            fw.ShouldBeVisible = () => ReferenceEquals(_body, fw) && !UserHidden && !_hiddenForFullscreen;
            fw.Clicked += () => { _bigThrows = 0; if (!Act("click")) Say(Lines.Click, BubbleKind.Say, null); };
            fw.Grabbed += () => { if (!Act("pick_up") && _rng.NextDouble() < 0.5) Say(Lines.Grabbed, BubbleKind.Say, "surprised"); };
            fw.Touched += () => _ignoredSince = _pet.Now;
            fw.WokeUp += () => { if (!Act("wake_up") && _rng.NextDouble() < 0.5) Say(Lines.Wake, BubbleKind.Say, null); };
            fw.Landed += big =>
            {
                // Three big throws in a row: angry "It hurts!" (Jerry). The count resets after a click,
                // a small drop, 30 s without a big throw, or the angry reaction itself.
                double t = _pet.Now;
                if (!big || t - _lastBigThrow > 30) _bigThrows = 0;
                if (big) { _bigThrows++; _lastBigThrow = t; }
                if (big && _bigThrows >= 3 && Act("big_throw_3")) { _bigThrows = 0; return; }
                Act(big ? "big_throw" : "small_throw");
            };
            fw.Yawned += () => Act("yawn");
        }
        figure.BubbleOutline = _store.Settings.BubbleOutline;
        old.Suspend();
        figure.Resume();
        if (!UserHidden && !_hiddenForFullscreen && !figure.Visible) figure.Show();
        _visibleSince = _pet.Now;
        Log.Write($"On screen now: {(figure is FigureWindow f2 ? f2.Text : "ghost")}");
    }

    private FigureWindow? _attached;
    private int _bigThrows;
    private double _lastBigThrow = -100;

    public Companion(PetWindow pet)
    {
        _pet = pet;
        _body = pet;
        _pet.ShouldBeVisible = () => ReferenceEquals(_body, _pet) && !UserHidden && !_hiddenForFullscreen;
        _store.Problem += msg => _body.Say(msg, BubbleKind.Say, "sad");
        _store.ReloadIfChanged();
        // Built-in reminders nobody edited follow this version's wording (e.g. Cantonese in v1.4).
        if (L.LocalizeReminders(_store.Settings, _store.Settings.Language)) _store.SaveSettings(_store.Settings);
        _pet.Clicked += () => Say(Lines.Click, BubbleKind.Say, null);
        // Jerry (2026-12-26): picking up always says "Where are we going?"; a throw says "Weeeeeee!" in the air.
        _pet.Grabbed += () => _pet.Say(GhostText("Where are we going?"), BubbleKind.Say, "surprised");
        _pet.Flung += () => _pet.Say(GhostText("Weeeeeee!"), BubbleKind.Say, null);
        _pet.ThrownHard += () => GhostOnly(() => Say(Lines.Thrown, BubbleKind.Say, Lines.ThrownFrame ?? "dizzy"));
        _pet.Shaken += () => GhostOnly(() => Say(Lines.Shaken.Count > 0 ? Lines.Shaken : Lines.Thrown, BubbleKind.Say, "dizzy"));
        _pet.Touched += () => _ignoredSince = _pet.Now;
        _pet.AngryOver += () =>
        {
            if (!ReferenceEquals(_body, _pet)) return;   // the ghost's angry lines and outburst never reach Yukino (Jerry: she doesn't curse)
            var l = Lines;
            // The third big throw in a row: "It hurts!" (Jerry), then the sulk. The rare Cantonese
            // outburst (angry_rare, 10%) now takes its place sometimes.
            Log.Write("Ghost: angry (3rd big throw in a row)");
            bool rare = l.AngryRare.Count > 0 && _rng.NextDouble() < Math.Clamp(l.AngryRareChance, 0, 1);
            if (rare) Say(l.AngryRare, BubbleKind.Say, null);
            else _pet.Say(GhostText("It hurts!"), BubbleKind.Say, null);
        };
        _pet.SulkPoked += () => GhostOnly(() => Say(Lines.SulkPoked.Count > 0 ? Lines.SulkPoked : new List<string> { "Hmph." }, BubbleKind.Say, null));
        _keys = new KeyboardHook(() => _body.TypingPulse());   // whoever is on screen bounces (Yukino too)
        _pet.WokeUp += () => { if (_rng.NextDouble() < 0.5) Say(Lines.Wake, BubbleKind.Say, null); };

        double now = _pet.Now;
        _greetAt = now + 1.5;
        _ignoredSince = now;
        ApplySettings(now);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    /// <summary>Runs a ghost-only reaction only while the ghost is the character on screen.</summary>
    private void GhostOnly(Action a) { if (ReferenceEquals(_body, _pet)) a(); }

    /// <summary>A fixed ghost line in the menu language; English for skins with their own (English) lines.</summary>
    private string GhostText(string english) => _pet.Skin?.OwnLines() != null ? english : L.T(english);

    /// <summary>Says a random idle line right now (tray menu).</summary>
    public void SaySomething() { if (!Act("idle")) Say(Lines.Idle, BubbleKind.Say, null); }

    /// <summary>Tray "Do something": a character with actions plays an idle entry (animation + line).</summary>
    public void DoSomething()
    {
        if (!_body.Visible) return;
        if (_body is FigureWindow { Moves: not null } && !_body.IsBusy && Act("idle")) return;
        // "Say something" was merged into this (Jerry, 2026-12-26): half the time the ghost says an idle
        // line with that line's own animation, otherwise it plays a random idle move.
        if (ReferenceEquals(_body, _pet) && !_pet.IsBusy && !_pet.IsAsleep && _rng.NextDouble() < 0.5) Say(Lines.Idle, BubbleKind.Say, null);
        else _body.DoSomething();
    }

    /// <summary>True when the character on screen has its own actions (Yukino): then the ghost's lines
    /// are never used for it, and an action with no entries stays silent.</summary>
    private bool HasOwnActions => _body is FigureWindow { Moves: not null };

    /// <summary>Plays one random entry of the action (its animation and its line together).
    /// Returns true when the character has its own actions, even if this one is silent.</summary>
    private bool Act(string action)
    {
        if (_body is not FigureWindow { Moves: { } moves } fw) return false;
        var e = moves.Pick(action);
        if (e == null) return true;
        if (e.Anim is "angry" or "sad" || action.Contains("throw") || action == "ignored")
            Log.Write($"Yukino: {action} -> {e.Anim}");
        var text = e.Text(L.Code);
        if (text != null) fw.Say(text, BubbleKind.Say, e.Anim);
        else fw.PlayAction(e.Anim);
        return true;
    }

    private void Say(List<string> lines, BubbleKind kind, string? frame)
    {
        if (lines.Count == 0) return;
        int i = _rng.Next(lines.Count);
        // Never the same line twice in a row from one list (same rule as Yukino's actions).
        if (lines.Count > 1 && _lastLine.TryGetValue(lines, out int prev) && i == prev) i = (i + 1 + _rng.Next(lines.Count - 1)) % lines.Count;
        _lastLine.AddOrUpdate(lines, i);
        if (ReferenceEquals(_body, _pet) && PairedFrame(lines, i) is { } paired) frame = paired.Length == 0 ? null : paired;
        _body.Say(lines[i], kind, frame);
    }

    private readonly LastLines _lastLine = new();

    private sealed class LastLines
    {
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<string>, StrongBox> _t = new();
        private sealed class StrongBox { public int V; }
        public bool TryGetValue(List<string> k, out int v) { if (_t.TryGetValue(k, out var b)) { v = b.V; return true; } v = -1; return false; }
        public void AddOrUpdate(List<string> k, int v) => _t.GetOrCreateValue(k).V = v;
    }

    /// <summary>
    /// The ghost's actions (Jerry, 2026-12-26): each built-in line has its own animation, by position in
    /// its list (the four language files have the same lists in the same order). "" = its talking animation.
    /// Used only with the ghost's own lines files and only when the list still has its built-in length
    /// (an edited list falls back to the list's "frame"). Skins with their own lines (Sir Earl Grey) keep theirs.
    /// </summary>
    private static readonly Dictionary<string, string[]> GhostPairs = new()
    {
        ["greeting"] = new[] { "wave", "surprised", "happy_clicked" },
        ["click"]    = new[] { "happy_clicked", "surprised", "happy_clicked", "wave", "thinking", "thinking" },
        ["grabbed"]  = new[] { "surprised", "surprised", "happy_clicked" },
        ["thrown"]   = new[] { "dizzy", "happy_clicked", "dizzy" },
        ["wake"]     = new[] { "surprised", "thinking", "wave" },
        ["ignored"]  = new[] { "sad", "sad", "thinking" },
        ["idle"]     = new[] { "", "wave", "happy_clicked", "thinking", "wave" },
    };

    private string? PairedFrame(List<string> lines, int i)
    {
        if (_pet.Skin?.OwnLines() != null) return null;
        var l = _store.Lines;
        string? key = ReferenceEquals(lines, l.Greeting) ? "greeting" : ReferenceEquals(lines, l.Click) ? "click"
            : ReferenceEquals(lines, l.Grabbed) ? "grabbed" : ReferenceEquals(lines, l.Thrown) ? "thrown"
            : ReferenceEquals(lines, l.Wake) ? "wake" : ReferenceEquals(lines, l.Ignored) ? "ignored"
            : ReferenceEquals(lines, l.Idle) ? "idle" : null;
        if (key == null || !GhostPairs.TryGetValue(key, out var p) || p.Length != lines.Count) return null;
        return p[i];
    }

    private readonly HashSet<string> _loggedApps = new(StringComparer.OrdinalIgnoreCase);

    private void ApplySettings(double now, bool fromDisk = false)
    {
        var s = _store.Settings;
        L.Set(s.Language);
        Theme.Set(s.Theme);
        _pet.SleepAfter = Math.Max(10, s.SleepAfterSeconds);
        Games.Extra = s.GameNames;
        _pet.BubbleOutline = s.BubbleOutline;
        _body.BubbleOutline = s.BubbleOutline;
        _pet.WalkingEnabled = s.WalkEnabled;
        _pet.RandomActions = s.RandomActions;
        _pet.SizePercent = (int)Math.Round(s.PetSizePercent);
        _keys.Enabled = s.TypingBounce && !_inGame;
        if (_skins.Count == 0) _skins = SkinLibrary.LoadAll();
        if (s.AutoCostumes) { var keep = _costumeFor; _costumeFor = null; CheckCostumes(); if (_fg.App == "maifigure") _costumeFor = keep; }
        UpdateSkin();
        if (Startup.IsEnabled() != s.StartWithWindows || s.StartWithWindows) Startup.Apply(s.StartWithWindows);
        ScheduleIdleChat(now);

        // Keep existing countdowns; start new reminders from now.
        var names = new HashSet<string>();
        foreach (var r in s.Reminders)
        {
            names.Add(r.Name);
            if (!_reminderDue.ContainsKey(r.Name)) _reminderDue[r.Name] = now + Minutes(r.EveryMinutes);
        }
        foreach (var gone in _reminderDue.Keys.Where(k => !names.Contains(k)).ToList()) _reminderDue.Remove(gone);
        SettingsApplied?.Invoke(fromDisk);
    }

    private void ScheduleIdleChat(double now)
    {
        var s = _store.Settings;
        double lo = Math.Max(0.5, s.IdleChatMinMinutes), hi = Math.Max(lo, s.IdleChatMaxMinutes);
        _nextIdleChat = now + Minutes(lo + _rng.NextDouble() * (hi - lo));
    }

    private static double Minutes(double m) => Math.Max(0.5, m) * 60;

    private void Tick()
    {
        double now = _pet.Now;

        if (now >= _nextReload)
        {
            _nextReload = now + 3;
            var before = (_store.Lines, _store.Settings);
            _store.ReloadIfChanged();
            if (!ReferenceEquals(before.Settings, _store.Settings)) ApplySettings(now, fromDisk: true);
        }

        bool appChanged = _fg.Poll(_body.IsHandleCreated ? _body.Handle : IntPtr.Zero);
        HandleFullscreen();
        if (appChanged)
        {
            // Each app name once per run, so a friend can find a game's real name in the log.
            if (_fg.App.Length > 0 && _loggedApps.Add(_fg.App)) Log.Write("App in front: " + _fg.App);
            CheckCostumes();
            // No keyboard hook at all while a game itself is in front, to stay out of anti-cheat's way.
            _inGame = Games.Match(_fg.App).inGame;
            _keys.Enabled = _store.Settings.TypingBounce && !_inGame;
        }

        // While hidden nothing piles up: missed reminders and chat are skipped, not saved for later.
        bool visible = _body.Visible && !_fg.Fullscreen;
        if (!visible)
        {
            foreach (var r in _store.Settings.Reminders)
                if (_reminderDue.TryGetValue(r.Name, out var due) && now >= due)
                    _reminderDue[r.Name] = now + Minutes(r.EveryMinutes);
            if (now >= _nextIdleChat) ScheduleIdleChat(now);
            _ignoredSince = now;
            _wasVisible = false;
            return;
        }
        if (!_wasVisible) { _wasVisible = true; _visibleSince = now; }
        bool settled = now - _visibleSince > 8 && now - _lastAutoTalk > AutoTalkGap && !_body.IsTalking;

        bool away = Native.UserIdleSeconds() > 300;
        bool canTalk = _body.Visible && !_fg.Fullscreen && !_body.IsBusy;

        if (_greetAt > 0 && now >= _greetAt && canTalk)
        {
            _greetAt = 0;
            if (!Act("app_start")) Say(Lines.Greeting, BubbleKind.Say, Lines.GreetingFrame ?? "wave");
            return;
        }

        // Reminders wait while you're away, then pop up (one at a time) when you're back.
        if (RemindersEnabled && canTalk && !away && settled)
        {
            foreach (var r in _store.Settings.Reminders)
            {
                if (!r.Enabled || r.Lines.Count == 0 || !_reminderDue.TryGetValue(r.Name, out var due) || now < due) continue;
                _reminderDue[r.Name] = now + Minutes(r.EveryMinutes);
                _lastAutoTalk = now;
                Say(ReminderLines(r), BubbleKind.Reminder, r.Frame ?? "thinking");
                return; // one bubble at a time
            }
        }

        // Time away from the PC, or while the character sleeps or is hidden, doesn't count as ignoring it
        // (laptop log: sad 4 s after waking from a 31-minute nap). Must run before the early return below.
        if (away || _body.IsAsleep || !canTalk) _ignoredSince = now;
        if (QuietMode || !canTalk || _body.IsAsleep || !settled) return;

        if (appChanged && _store.Settings.AppReactions && TryReactToApp(now)) return;

        // A little sad when you've been at the PC a long time without touching it.
        double ignored = _store.Settings.IgnoredMinutes;
        if (ignored > 0 && !away && now - _ignoredSince > Minutes(ignored))
        {
            _ignoredSince = now;
            _lastAutoTalk = now;
            Log.Write($"Ignored for {ignored:0} min");
            if (!Act("ignored")) Say(Lines.Ignored, BubbleKind.Thought, Lines.IgnoredFrame ?? "sad");
            return;
        }

        // A newer version (v2.1.0): said once per app start (and so at most once a day), in place of one idle line.
        if (_updatePending && !away && Updater.Available != null && DateTime.Now.Date != _updateSaidOn)
        {
            _updatePending = false;
            _updateSaidOn = DateTime.Now.Date;
            _lastAutoTalk = now;
            ScheduleIdleChat(now);
            const string line = "There's a new version! Open Settings and click Update!";
            if (ReferenceEquals(_body, _pet)) _pet.Say(GhostText(line), BubbleKind.Say, "talking");
            else _body.Say(L.T(line), BubbleKind.Say, "talk");
            Log.Write($"Told you about update {Updater.Available.Tag}");
            return;
        }

        if (now >= _nextIdleChat)
        {
            ScheduleIdleChat(now);
            if (!away) { _lastAutoTalk = now; if (!Act("idle")) Say(Lines.Idle, BubbleKind.Thought, null); }
        }
    }

    private bool _updatePending;
    private static DateTime _updateSaidOn = DateTime.MinValue;

    /// <summary>The updater found a newer release: say so at the next calm moment.</summary>
    public void UpdateAvailable() => _updatePending = true;

    private bool TryReactToApp(double now)
    {
        string app = _fg.App;
        if (_body is FigureWindow { Moves: { } moves })
        {
            // Yukino: one action per app group (app_coding, app_steam...); other apps stay quiet.
            var act = app.Length == 0 ? null : moves.AppAction(app);
            if (act == null || !moves.Has(act)) return false;
            if (_appCooldown.TryGetValue(act, out var au) && now < au) return false;
            _appCooldown[act] = now + Minutes(_store.Settings.AppReactionCooldownMinutes);
            _lastAutoTalk = now;
            return Act(act);
        }
        if (app.Length == 0) return false;
        var (game, _) = Games.Match(app);
        if (game != null)
        {
            var games = Lines.Games ?? _store.DefaultGames(_pet.Skin?.OwnLines() != null ? "en" : _store.Settings.Language);
            var g = games.FirstOrDefault(x => string.Equals(x.Game, game.Id, StringComparison.OrdinalIgnoreCase));
            if (g != null)
            {
                if (g.Lines.Count == 0) return false; // quiet for this game
                string key = "game:" + game.Id;     // lobby and game share one cooldown
                if (_appCooldown.TryGetValue(key, out var gu) && now < gu) return false;
                _appCooldown[key] = now + Minutes(_store.Settings.AppReactionCooldownMinutes);
                _lastAutoTalk = now;
                Say(g.Lines, BubbleKind.Thought, g.Frame ?? "surprised");
                return true;
            }
        }
        var hit = Lines.Apps.FirstOrDefault(a => a.Match.Any(m => string.Equals(m, app, StringComparison.OrdinalIgnoreCase)));
        if (hit == null || hit.Lines.Count == 0) return false;
        if (_appCooldown.TryGetValue(app, out var until) && now < until) return false;
        _appCooldown[app] = now + Minutes(_store.Settings.AppReactionCooldownMinutes);
        _lastAutoTalk = now;
        Say(hit.Lines, BubbleKind.Thought, hit.Frame ?? "surprised");
        return true;
    }

    private void HandleFullscreen()
    {
        if (!_fg.Fullscreen) _fullscreenOverride = IntPtr.Zero;
        bool hide = _store.Settings.HideWhenFullscreen && _fg.Fullscreen && _fg.FullscreenWindow != _fullscreenOverride;
        if (hide && _body.Visible && !UserHidden)
        {
            _body.Hide();
            _hiddenForFullscreen = true;
            Log.Write($"Hidden: fullscreen window {_fg.FullscreenInfo}");
        }
        else if (!hide && _hiddenForFullscreen)
        {
            _hiddenForFullscreen = false;
            if (!UserHidden) _body.Show();
            Log.Write("Shown again: fullscreen ended");
        }
    }

    /// <summary>"Bring back" from the menu wins over the fullscreen rule until that window goes away.</summary>
    public void ForceShow()
    {
        UserHidden = false;
        if (_fg.Fullscreen) _fullscreenOverride = _fg.FullscreenWindow;
        _hiddenForFullscreen = false;
        if (!_body.Visible) _body.Show();
    }

    public void Dispose()
    {
        _timer.Dispose();
        _keys.Dispose();
    }
}
