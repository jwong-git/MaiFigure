using System.Drawing;
using System.Windows.Forms;

namespace MaiFigure;

/// <summary>What the settings window needs from the app. The self-test passes a stand-in.</summary>
internal sealed class SettingsHost
{
    public required Func<SettingsConfig> Current { get; init; }
    public required Func<SettingsConfig> Clone { get; init; }
    public required Action<SettingsConfig> Save { get; init; }
    /// <summary>Opens a fresh settings window on this page (after a language change, so every label is redrawn).</summary>
    public Action<int> Reopen { get; init; } = _ => { };
    public Action<Reminder> TestReminder { get; init; } = _ => { };
    public Func<string[]> Languages { get; init; } = () => new[] { "en" };
    public Func<IReadOnlyList<Skin>> Skins { get; init; } = () => new[] { SkinLibrary.Ghost };
    public Action OpenSkinsFolder { get; init; } = () => { };
    public Action OpenLines { get; init; } = () => { };
    public Action BringBack { get; init; } = () => { };
    public Action OpenFolder { get; init; } = () => { };
    public Action OpenLog { get; init; } = () => { };
    public Action OpenSettingsFile { get; init; } = () => { };
    /// <summary>Downloads and installs Updater.Available; null = restarting, else a message to show.</summary>
    public Func<IProgress<int>, Task<string?>> InstallUpdate { get; init; } = _ => Task.FromResult<string?>(null);
    public Func<Task> CheckUpdate { get; init; } = () => Task.CompletedTask;
    /// <summary>Raised after settings change; true when settings.json changed outside the app.</summary>
    public Action<Action<bool>> Subscribe { get; init; } = _ => { };
    public Action<Action<bool>> Unsubscribe { get; init; } = _ => { };
}

/// <summary>
/// The settings window (art/ui/settings_window_spec.md). It edits a copy of the settings; Save writes
/// settings.json and applies it, Cancel (or Esc, or ✕) throws the copy away. Built when opened and
/// disposed when closed, so it costs no memory the rest of the time.
/// </summary>
internal sealed class SettingsForm : Form
{
    private static readonly string[] Poses = { "talking", "wave", "thinking", "surprised", "sad", "happy_clicked" };
    private static readonly string[] PageNames = { "General", "Characters", "Behaviour", "Chat", "Reminders", "About" };
    private const int W = 620, H = 500, Side = 150, Foot = 52, Pad = 22;
    private const int ContentW = W - Side;           // 470
    private const int RightEdge = ContentW - Pad;        // right edge of controls inside a page

    private readonly SettingsHost _host;
    private SettingsConfig _work;
    private string _savedTheme;
    private bool _loading, _saved, _saving;
    private int _page;
    private readonly ToolTip _tips = new();
    private readonly System.Windows.Forms.Timer _savedNote = new() { Interval = 2500 };

    private readonly Panel _sidebar = new() { Tag = "sidebar" };
    private readonly Panel _content = new() { Tag = "bg" };
    private readonly Panel _footer = new() { Tag = "bg" };
    private readonly Panel _strip = new() { Tag = "sidebar", Visible = false };
    private readonly Panel[] _pages = new Panel[6];
    private readonly NavItem[] _nav = new NavItem[6];
    private readonly Label _footNote = new() { Tag = "muted", AutoSize = true };
    private readonly RoundButton _save = new() { Text = L.T("Save"), Primary = true };
    private readonly RoundButton _cancel = new() { Text = L.T("Cancel") };
    private readonly PictureBox _ghost = new() { SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(80, 80) };
    private readonly PictureBox _bubblePreview = new() { SizeMode = PictureBoxSizeMode.AutoSize };
    private readonly List<Bitmap> _owned = new();
    private readonly Dictionary<string, Bitmap> _thumbs = new();

    // General
    private readonly Toggle _startWin = new();
    private readonly ComboBox _language = Combo(150);
    private readonly Segmented _fullscreen = new(L.T("Hide character"), L.T("Stay quiet"));
    private readonly Segmented _theme = new(L.T("Light"), L.T("Dark"), L.T("Windows"));
    private readonly Segmented _bubble = new(L.T("Outline"), L.T("Soft"));
    // Behaviour
    private readonly Toggle _walk = new(), _typing = new(), _random = new(), _updates = new();
    // Characters
    private readonly Toggle _costumes = new();
    private readonly Panel _charsView = new() { Tag = "bg" }, _skinsView = new() { Tag = "bg" }, _figureView = new() { Tag = "bg" };

    private readonly Label _skinsTitle = new() { Tag = "text", Font = Fnt(15f, bold: true), AutoSize = true };
    private Label _autoHint = null!; // the hint under the auto switch, changes with it
    private readonly FlowLayoutPanel _skinGrid = new() { Tag = "bg", AutoScroll = true, WrapContents = true };
    private readonly List<(PickCard card, string id)> _skinCards = new();
    private string _character = "ghost";
    private readonly NumericUpDown _sleep = Num(30, 3600), _ignored = Num(0, 600);
    // Chat
    private readonly Toggle _quiet = new(), _apps = new();
    private readonly NumericUpDown _chatMin = Num(1, 120), _chatMax = Num(1, 120), _cooldown = Num(1, 240);
    // Reminders
    private readonly Toggle _remOn = new();
    private readonly ListView _list = new()
    {
        View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, MultiSelect = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, BorderStyle = BorderStyle.None, OwnerDraw = true, LabelEdit = true,
    };
    private readonly Label _editHeading = Heading("");
    private readonly NumericUpDown _every = Num(1, 1440);
    private readonly ComboBox _pose = Combo(200);
    private readonly TextBox _lines = new() { Multiline = true, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
    private readonly RoundButton _add = new() { Text = L.T("+ Add"), Size = new Size(70, 26) };
    private readonly RoundButton _remove = new() { Text = L.T("Remove"), Size = new Size(70, 26) };
    private readonly RoundButton _test = new() { Text = L.T("\u25B6 Test now"), Size = new Size(90, 26), AccentText = true };
    private readonly List<Control> _editArea = new();

    public SettingsForm(SettingsHost host, int page = 0)
    {
        _host = host;
        _work = host.Clone();
        _savedTheme = host.Current().Theme;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F / Ui.Zoom, 96F / Ui.Zoom); // laid out at 620×500, shown 25% larger
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = Fnt(10f);
        Text = L.T("MaiFigure settings");
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(W, H);
        KeyPreview = true;
        CancelButton = _cancel;
        if (WindowIcon != null) Icon = WindowIcon;

        BuildFrame();
        _pages[0] = General();
        _pages[1] = CharactersPage();
        _pages[2] = Behaviour();
        _pages[3] = Chat();
        _pages[4] = Reminders();
        _pages[5] = About();
        foreach (var p in _pages) { p.Tag = "bg"; p.Bounds = new Rectangle(0, 0, ContentW, H - Foot); p.Visible = false; _content.Controls.Add(p); }

        LoadValues();
        ShowPage(page);
        ApplyTheme();
        ResumeLayout(false);

        Theme.Changed += OnThemeChanged;
        _host.Subscribe(OnSettingsApplied);
        Updater.Changed += OnUpdaterChanged;
    }

    // ---------- frame ----------

    private void BuildFrame()
    {
        _sidebar.Bounds = new Rectangle(0, 0, Side, H);
        _content.Bounds = new Rectangle(Side, 0, ContentW, H - Foot);
        _footer.Bounds = new Rectangle(Side, H - Foot, ContentW, Foot);
        _footer.Paint += (_, e) => { using var pen = new Pen(Theme.Current.Line); e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0); };
        Controls.AddRange(new Control[] { _sidebar, _content, _footer });

        var ghost = SpriteSet.LoadFrame("wave", 160);
        if (ghost != null) { _owned.Add(ghost); _ghost.Image = ghost; }
        _ghost.Location = new Point((Side - 80) / 2, 20);
        var name = new Label { Text = "MaiFigure", Font = Fnt(12f, bold: true), AutoSize = false,
                               TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(0, 104, Side, 24) };
        var ver = new Label { Text = "v" + Version(), Tag = "muted", Font = Fnt(8.5f), AutoSize = false,
                              TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(0, 128, Side, 18) };
        // "New version" note under the version, only when there is one; opens About (v2.1.0).
        _newVer.Font = Fnt(8f, bold: true);
        _newVer.Bounds = new Rectangle(0, 146, Side, 16);
        _newVer.Click += (_, _) => ShowPage(5);
        _sidebar.Controls.AddRange(new Control[] { _ghost, name, ver, _newVer });
        for (int i = 0; i < _nav.Length; i++)
        {
            int n = i;
            _nav[i] = new NavItem(L.T(PageNames[i])) { Location = new Point(10, 166 + i * 36) };
            _nav[i].Click += (_, _) => ShowPage(n);
            _sidebar.Controls.Add(_nav[i]);
        }

        _footNote.Text = L.T("Changes apply when you press Save.");
        _footNote.Font = Fnt(8.5f);
        _footNote.Location = new Point(16, 18);
        _cancel.Location = new Point(ContentW - 16 - 80 - 10 - 80, 12);
        _save.Location = new Point(ContentW - 16 - 80, 12);
        _cancel.Click += (_, _) => Close();
        _save.Click += (_, _) => SaveNow();
        _savedNote.Tick += (_, _) => { _savedNote.Stop(); Validate2(); };
        _footer.Controls.AddRange(new Control[] { _footNote, _cancel, _save });

        // "Changed outside" strip, laid over the top of the page.
        _strip.Bounds = new Rectangle(0, 0, ContentW, 30);
        var msg = new Label { Text = L.T("settings.json changed outside. Reload?"), AutoSize = true, Location = new Point(Pad, 6) };
        var reload = new RoundButton { Text = L.T("Reload"), Size = new Size(70, 22), Location = new Point(RightEdge - 70, 4) };
        reload.Click += (_, _) => Reload();
        _strip.Controls.AddRange(new Control[] { msg, reload });
        _content.Controls.Add(_strip);
    }

    /// <summary>
    /// Fonts stay at their design size (Jerry, v1.1: 25% bigger text was too big). Only the window
    /// and its layout are zoomed.
    /// </summary>
    private static Font Fnt(float size, bool bold = false) => L.SharedFont(size, bold);

    private static string? Informational() => typeof(SettingsForm).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;

    /// <summary>Short commit the exe was built from (for bug reports), or "" for local builds.</summary>
    private static string Commit()
    {
        string? info = Informational();
        int plus = info?.IndexOf('+') ?? -1;
        if (plus < 0) return "";
        string rev = info![(plus + 1)..];
        // tools/dev.ps1 marks builds with edits not yet committed as "<commit>-dirty".
        return rev[..Math.Min(7, rev.Length)] + (rev.EndsWith("-dirty") ? " +edits" : "");
    }

    private static string Version()
    {
        // e.g. "1.1.0" or "1.1.0-beta" (the build adds "+<commit>", shown separately on About).
        var info = Informational();
        if (!string.IsNullOrEmpty(info)) return info.Split('+')[0];
        var v = typeof(SettingsForm).Assembly.GetName().Version;
        return v == null ? "?" : $"{v.Major}.{v.Minor}.{v.Build}";
    }

    private readonly Label _newVer = new() { Tag = "heading", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
                                             Cursor = Cursors.Hand, Visible = false };
    private Label? _updState;
    private RoundButton? _updButton;
    private LinkLabel? _updManual;

    /// <summary>Shows what the updater knows: side note, About row and its button.</summary>
    private void ShowUpdateState(string? message = null)
    {
        if (IsDisposed) return;
        var rel = Updater.Available;
        _newVer.Text = rel == null ? "" : L.F("{0} available", rel.Tag);
        _newVer.Visible = rel != null;
        if (_updState == null || _updButton == null) return;
        _updState.Text = message ?? Updater.LastError ?? (rel != null ? L.F("{0} is ready to install", rel.Tag) : L.T("You have the newest version"));
        if (_updManual != null) _updManual.Visible = message == null && Updater.LastError != null;
        _updButton.Text = rel != null ? L.T("Update") : L.T("Check now");
        _updButton.Enabled = !Updater.Busy;
    }

    private void OnUpdaterChanged() { if (!IsDisposed) ShowUpdateState(); }

    private async void UpdateClicked()
    {
        if (_updButton == null) return;
        _updButton.Enabled = false;
        if (Updater.Available == null)
        {
            ShowUpdateState(L.T("Checking…"));
            await _host.CheckUpdate();
            ShowUpdateState();
            return;
        }
        var progress = new Progress<int>(pct => { if (!IsDisposed) ShowUpdateState(L.F("Downloading… {0}%", pct)); });
        string? problem = await _host.InstallUpdate(progress);
        if (problem != null) ShowUpdateState(problem);   // null = the app is restarting
    }

    private void ShowPage(int n)
    {
        _page = n;
        for (int i = 0; i < _pages.Length; i++) { _pages[i].Visible = i == n; _nav[i].Selected = i == n; }
        _strip.BringToFront();
    }

    // ---------- page building ----------

    private sealed class Page
    {
        public readonly Panel Panel = new() { AutoScroll = false };
        public int Y;
        public Page(string title)
        {
            Panel.Controls.Add(new Label { Text = title, Tag = "text", Font = Fnt(15f, bold: true), AutoSize = true, Location = new Point(Pad, 16) });
            Y = 58;
        }
    }

    private static Label Heading(string text) =>
        new() { Text = text.ToUpperInvariant(), Tag = "heading", Font = Fnt(8.5f, bold: true), AutoSize = true };

    private static void AddHeading(Page p, string text)
    {
        if (p.Y > 58) p.Y += 8;
        var h = Heading(text);
        h.Location = new Point(Pad, p.Y);
        p.Panel.Controls.Add(h);
        p.Y += 22;
    }

    /// <summary>A label (and optional hint) on the left; the controls right-aligned, laid out right to left.</summary>
    private static void AddRow(Page p, string label, string? hint, params Control[] rightToLeft)
    {
        int h = hint == null ? 32 : 42;
        // No overlap in any language: if the controls would run into the label or hint, they go on a line below.
        int textW = Math.Max(Ui.DesignWidth(label, MeasureFont), hint == null ? 0 : Ui.DesignWidth(hint, L.SharedFont(8.5f)));
        int ctrlW = rightToLeft.Sum(c => c.Width + 8);
        if (Pad + textW + 12 > RightEdge - ctrlW)
        {
            p.Panel.Controls.Add(new Label { Text = label, Tag = "text", AutoSize = true, Location = new Point(Pad, p.Y + 2) });
            if (hint != null)
                p.Panel.Controls.Add(new Label { Text = hint, Tag = "muted", Font = Fnt(8.5f), AutoSize = true, Location = new Point(Pad, p.Y + 22) });
            p.Y += hint == null ? 24 : 42;
            int x2 = RightEdge;
            int rowH = rightToLeft.Max(c => c.Height);
            foreach (var c in rightToLeft) { x2 -= c.Width; c.Location = new Point(x2, p.Y + (rowH - c.Height) / 2); p.Panel.Controls.Add(c); x2 -= 8; }
            p.Y += rowH + 10;
            return;
        }
        var l = new Label { Text = label, Tag = "text", AutoSize = true, Location = new Point(Pad, p.Y + (hint == null ? 6 : 2)) };
        p.Panel.Controls.Add(l);
        if (hint != null)
            p.Panel.Controls.Add(new Label { Text = hint, Tag = "muted", Font = Fnt(8.5f), AutoSize = true, Location = new Point(Pad, p.Y + 22) });
        int x = RightEdge;
        foreach (var c in rightToLeft)
        {
            x -= c.Width;
            c.Location = new Point(x, p.Y + (h - c.Height) / 2 - (hint == null ? 0 : 2));
            p.Panel.Controls.Add(c);
            x -= 8;
        }
        p.Y += h;
    }

    private static Font MeasureFont => L.SharedFont(10f); // design size; the window scales it up

    /// <summary>A unit after a number box. align: Right = ends on the switches' right edge (Jerry), Left = right
    /// after its box (reminders), Center = between two boxes ("to").</summary>
    private static Label Unit(string text, ContentAlignment align = ContentAlignment.MiddleRight) =>
        new FlatLabel { Text = text, Tag = "muted", AutoSize = false, TextAlign = align,
                        // One fixed width for every unit (sec, min, 秒, 分鐘...), so number boxes line up row to row.
                        Size = new Size(Math.Max(Ui.DesignWidth(text, MeasureFont) + 2, UnitW), 22) };

    private const int UnitW = 44;

    private static NumericUpDown Num(int min, int max)
    {
        var n = new NumericUpDown { Minimum = min, Maximum = max, BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Left };
        // WinForms only takes a typed number when the box loses focus, so "type 0, press Save" kept the old
        // value (Jerry's ignored timer stayed on). Reading Value commits the typed text: do it on every key.
        n.KeyUp += (_, _) => { _ = n.Value; };
        return n;
    }

    /// <summary>Takes any number still being typed in a box (before Save).</summary>
    private void CommitTypedNumbers(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is NumericUpDown n) _ = n.Value;
            CommitTypedNumbers(c);
        }
    }

    private static FieldBox Box(NumericUpDown n, int width = 62) => new(n, width, 26);

    private static ComboBox Combo(int width) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = width,
        DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = (int)(22 * Ui.Zoom),
    };

    private Panel General()
    {
        var p = new Page(L.T("General"));
        AddHeading(p, L.T("Startup"));
        AddRow(p, L.T("Start with Windows"), L.T("Adds MaiFigure to your sign-in apps"), _startWin);
        AddRow(p, L.T("Language"), L.T("The character's lines and this window"), _language);
        AddHeading(p, L.T("Fullscreen apps"));
        AddRow(p, L.T("When a game or video is fullscreen"), null, _fullscreen);
        AddHeading(p, L.T("Look"));
        AddRow(p, L.T("Theme"), L.T("Windows = follow your Windows setting"), _theme);
        AddRow(p, L.T("Speech bubble style"), null, _bubble);
        _bubblePreview.Location = new Point(RightEdge - 200, p.Y + 4);
        p.Panel.Controls.Add(_bubblePreview);
        p.Panel.Resize += (_, _) => UpdateBubblePreview();

        _language.DrawItem += DrawComboItem;
        _startWin.CheckedChanged += (_, _) => Edit(s => s.StartWithWindows = _startWin.Checked);
        _language.SelectedIndexChanged += (_, _) => Edit(s => s.Language = (_language.SelectedItem as string) ?? "en");
        _fullscreen.Changed += () => Edit(s => s.HideWhenFullscreen = _fullscreen.Selected == 0);
        _theme.Changed += () =>
        {
            Edit(s => s.Theme = _theme.Selected switch { 0 => "light", 1 => "dark", _ => "system" });
            if (!_loading) Theme.Set(_work.Theme); // live preview; Cancel puts it back
        };
        _bubble.Changed += () => { Edit(s => s.BubbleOutline = _bubble.Selected == 0); UpdateBubblePreview(); };
        return p.Panel;
    }

    private Panel Behaviour()
    {
        var p = new Page(L.T("Behaviour"));
        AddHeading(p, L.T("Moving"));
        AddRow(p, L.T("Walk along the taskbar"), null, _walk);
        AddRow(p, L.T("Enable Idle Animation"), L.T("Random jumps and moods now and then"), _random);
        AddRow(p, L.T("Bounce while I type"), L.T("Only counts key presses, never which keys"), _typing);
        AddHeading(p, L.T("Moods"));
        AddRow(p, L.T("Fall asleep after no input for"), null, Unit(L.T("sec")), Box(_sleep));
        AddRow(p, L.T("Get sad if I ignore it for"), L.T("0 = never"), Unit(L.T("min")), Box(_ignored));

        _walk.CheckedChanged += (_, _) => Edit(s => s.WalkEnabled = _walk.Checked);
        _typing.CheckedChanged += (_, _) => Edit(s => s.TypingBounce = _typing.Checked);
        _random.CheckedChanged += (_, _) => Edit(s => s.RandomActions = _random.Checked);
        _sleep.ValueChanged += (_, _) => Edit(s => s.SleepAfterSeconds = (double)_sleep.Value);
        _ignored.ValueChanged += (_, _) => Edit(s => s.IgnoredMinutes = (double)_ignored.Value);
        return p.Panel;
    }

    private Panel Chat()
    {
        var p = new Page(L.T("Chat"));
        AddHeading(p, L.T("Talking"));
        AddRow(p, L.T("Quiet mode"), L.T("No chatting on its own. Still answers clicks and reminders"), _quiet);
        var to = Unit(L.T("to"), ContentAlignment.MiddleCenter);
        AddRow(p, L.T("Random chat every"), null, Unit(L.T("min")), Box(_chatMax, 56), to, Box(_chatMin, 56));
        AddHeading(p, L.T("App reactions"));
        AddRow(p, L.T("React when I switch apps"), L.T("Apps and lines are listed in lines.json"), _apps);
        AddRow(p, L.T("Same app at most once every"), null, Unit(L.T("min")), Box(_cooldown));
        // "Edit lines..." is hidden for now (Jerry, 2026-12-26: it crashed; not fixing it yet).

        _quiet.CheckedChanged += (_, _) => Edit(s => s.QuietMode = _quiet.Checked);
        _apps.CheckedChanged += (_, _) => { Edit(s => s.AppReactions = _apps.Checked); _cooldown.Parent!.Enabled = _apps.Checked; };
        _cooldown.ValueChanged += (_, _) => Edit(s => s.AppReactionCooldownMinutes = (double)_cooldown.Value);
        _chatMin.ValueChanged += (_, _) =>
        {
            if (_chatMax.Value < _chatMin.Value) _chatMax.Value = _chatMin.Value; // keep min <= max
            Edit(s => s.IdleChatMinMinutes = (double)_chatMin.Value);
        };
        _chatMax.ValueChanged += (_, _) =>
        {
            if (_chatMin.Value > _chatMax.Value) _chatMin.Value = _chatMax.Value;
            Edit(s => s.IdleChatMaxMinutes = (double)_chatMax.Value);
        };
        return p.Panel;
    }

    private Panel Reminders()
    {
        var p = new Page(L.T("Reminders"));
        p.Y = 52;
        AddRow(p, L.T("Reminders on"), L.T("Wait while you are away or in fullscreen"), _remOn);
        _remOn.CheckedChanged += (_, _) => Edit(s => s.RemindersEnabled = _remOn.Checked);

        _list.Columns.Add(L.T("Name"), 200);
        _list.Columns.Add(L.T("Every"), 90);
        _list.Columns.Add(L.T("Pose"), RightEdge - Pad - 2 - 290 - 4);
        var listBox = new FieldBox(_list, RightEdge - Pad, 112) { Location = new Point(Pad, p.Y + 4) };
        p.Panel.Controls.Add(listBox);
        p.Y += 124;
        _add.Location = new Point(Pad, p.Y);
        _remove.Location = new Point(Pad + 80, p.Y);
        _test.Location = new Point(RightEdge - _test.Width, p.Y);
        p.Panel.Controls.AddRange(new Control[] { _add, _remove, _test });
        p.Y += 36;

        _editHeading.Location = new Point(Pad, p.Y);
        p.Panel.Controls.Add(_editHeading);
        p.Y += 22;
        var everyL = new Label { Text = L.T("Every"), Tag = "text", AutoSize = true, Location = new Point(Pad, p.Y + 4) };
        var everyBox = Box(_every) ; everyBox.Location = new Point(Pad + 56, p.Y);
        var minL = Unit(L.T("min"), ContentAlignment.MiddleLeft); minL.Location = new Point(Pad + 124, p.Y + 3);
        var poseL = new Label { Text = L.T("Pose"), Tag = "text", AutoSize = true, Location = new Point(Pad + 176, p.Y + 4) };
        _pose.Width = RightEdge - (Pad + 220);
        _pose.Location = new Point(Pad + 220, p.Y + 1);
        p.Y += 34;
        var linesL = new Label { Text = L.T("Lines (one per line, picked at random)"), Tag = "muted", Font = Fnt(8.5f), AutoSize = true, Location = new Point(Pad, p.Y) };
        p.Y += 20;
        var linesBox = new FieldBox(_lines, RightEdge - Pad, 64) { Location = new Point(Pad, p.Y) };
        _editArea.AddRange(new Control[] { _editHeading, everyL, everyBox, minL, poseL, _pose, linesL, linesBox });
        p.Panel.Controls.AddRange(_editArea.Skip(1).ToArray());

        foreach (var pose in Poses)
        {
            _pose.Items.Add(pose);
            var t = SpriteSet.LoadFrame(pose, 36);
            if (t != null) _thumbs[pose] = t;
        }
        _pose.DrawItem += DrawComboItem;

        _list.DrawColumnHeader += DrawHeader;
        _list.DrawSubItem += DrawRow;
        _list.DrawItem += (_, e) => { };
        _list.SelectedIndexChanged += (_, _) => ShowReminder();
        _list.ItemChecked += (_, e) =>
        {
            if (_loading || e.Item.Index >= _work.Reminders.Count) return;
            _work.Reminders[e.Item.Index].Enabled = e.Item.Checked;
            _list.Invalidate();
        };
        _list.AfterLabelEdit += (_, e) =>
        {
            if (e.Label == null) return;
            string name = e.Label.Trim();
            if (name.Length == 0) { e.CancelEdit = true; return; }
            _work.Reminders[e.Item].Name = name;
            _editHeading.Text = L.F("Edit \"{0}\"", name).ToUpper();
        };
        _list.DoubleClick += (_, _) => _list.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.BeginEdit();
        _every.ValueChanged += (_, _) => EditReminder(r => r.EveryMinutes = (double)_every.Value);
        _pose.SelectedIndexChanged += (_, _) => EditReminder(r => r.Frame = _pose.SelectedItem as string);
        _lines.TextChanged += (_, _) =>
        {
            EditReminder(r => r.Lines = _lines.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList());
            Validate2();
        };
        _add.Click += (_, _) =>
        {
            _work.Reminders.Add(new Reminder { Name = L.T("New reminder"), EveryMinutes = 30, Enabled = true, Frame = "wave", Lines = new() { L.T("Time for a little break!") } });
            FillList(_work.Reminders.Count - 1);
        };
        _remove.Click += (_, _) =>
        {
            int i = SelectedReminder;
            if (i < 0) return;
            _work.Reminders.RemoveAt(i);
            FillList(Math.Min(i, _work.Reminders.Count - 1));
            Validate2();
        };
        _test.Click += (_, _) => { int i = SelectedReminder; if (i >= 0) _host.TestReminder(_work.Reminders[i]); };
        return p.Panel;
    }

    private Panel About()
    {
        var p = new Page(L.T("About"));
        string commit = Commit();
        AddRow(p, L.T("Version"), commit.Length > 0 ? L.F("Build {0}", commit) : null, new FlatLabel { Text = "v" + Version(), Tag = "text", AutoSize = false, TextAlign = ContentAlignment.MiddleRight,
                                                                                                     Size = new Size(Ui.DesignWidth("v" + Version(), MeasureFont) + 2, 22) });
        // One-click update, right under the version (Jerry, v2.1.0).
        _updButton = new RoundButton { Primary = true, Size = new Size(100, 26) };
        _updButton.Click += (_, _) => UpdateClicked();
        _updState = new Label { Tag = "muted", Font = Fnt(8.5f), AutoSize = false, Size = new Size(RightEdge - Pad - 110, 18),
                                Location = new Point(Pad, p.Y + 22) };
        p.Panel.Controls.Add(_updState);   // stands in for the row's hint
        // After a failure: the release page, to download by hand.
        _updManual = new LinkLabel { Text = L.T("Download manually"), AutoSize = true, Visible = false, Font = Fnt(8.5f),
                                     LinkColor = Theme.Current.AccentStrong, ActiveLinkColor = Theme.Current.AccentStrong };
        _updManual.LinkClicked += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Updater.Available?.Page is { Length: > 0 } pg ? pg : Updater.ReleasesPage) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write("Open release page: " + ex.Message); }
        };
        _updManual.Location = new Point(Pad + Ui.DesignWidth(L.T("Update"), MeasureFont) + 12, p.Y + 4);
        p.Panel.Controls.Add(_updManual);   // beside the row's title, so the message below keeps its width
        AddRow(p, L.T("Update"), "", _updButton);
        AddRow(p, L.T("Check for updates once a day"), L.T("From GitHub. Nothing downloads until you press Update"), _updates);
        _updates.CheckedChanged += (_, _) => Edit(s => s.CheckUpdates = _updates.Checked);
        // A line under the update rows, apart from the rest of About (Jerry).
        p.Y += 6;
        p.Panel.Controls.Add(new Panel { Tag = "line", BackColor = Theme.Current.Line, Bounds = new Rectangle(Pad, p.Y, RightEdge - Pad, 1) });
        p.Y += 13;
        ShowUpdateState();
        var bring = new RoundButton { Text = L.T("Bring back"), Size = new Size(100, 26) };
        bring.Click += (_, _) => _host.BringBack();
        AddRow(p, L.T("Character wandered off-screen?"), null, bring);
        var folder = new RoundButton { Text = L.T("Open folder"), Size = new Size(100, 26) };
        folder.Click += (_, _) => _host.OpenFolder();
        AddRow(p, L.T("Settings and lines files"), L.T("%APPDATA%\\MaiFigure"), folder);
        var log = new RoundButton { Text = L.T("Open log"), Size = new Size(100, 26) };
        log.Click += (_, _) => _host.OpenLog();
        var file = new RoundButton { Text = L.T("Edit file…"), Size = new Size(100, 26) };
        file.Click += (_, _) => _host.OpenSettingsFile();
        AddRow(p, L.T("Settings file"), L.T("Every option, in Notepad"), file);
        AddRow(p, L.T("Log"), L.T("Useful when something goes wrong"), log);
        p.Y += 12;
        p.Panel.Controls.Add(new Label
        {
            Text = L.T("No account. Only the update check goes online (you can turn it off).\nTyping bounce counts key presses only, never which keys."),
            Tag = "muted", Font = Fnt(8.5f), AutoSize = true, Location = new Point(Pad, p.Y),
        });
        return p.Panel;
    }

    // ---------- values ----------

    private void Edit(Action<SettingsConfig> change)
    {
        if (_loading) return;
        change(_work);
        _cancel.Text = L.T("Cancel"); // unsaved changes again
    }

    private int SelectedReminder => _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1;

    private void EditReminder(Action<Reminder> change)
    {
        if (_loading) return;
        int i = SelectedReminder;
        if (i < 0) return;
        change(_work.Reminders[i]);
        var item = _list.Items[i];
        _loading = true;
        item.SubItems[1].Text = Every(_work.Reminders[i]);
        item.SubItems[2].Text = PoseName(_work.Reminders[i].Frame);
        _loading = false;
    }

    private static string PoseName(string? frame) => frame == null ? $"({L.T("thinking")})" : L.T(frame);

    private static string Every(Reminder r) => L.F("{0} min", r.EveryMinutes.ToString("0.#"));

    private void LoadValues()
    {
        _loading = true;
        var s = _work;
        _startWin.Checked = s.StartWithWindows;
        _language.Items.Clear();
        foreach (var (code, _) in L.Languages) _language.Items.Add(code);
        foreach (var code in _host.Languages())
            if (!_language.Items.Cast<string>().Any(c => c.Equals(code, StringComparison.OrdinalIgnoreCase))) _language.Items.Add(code);
        int li = _language.Items.Cast<string>().ToList().FindIndex(c => c.Equals(s.Language, StringComparison.OrdinalIgnoreCase));
        _language.SelectedIndex = li < 0 ? 0 : li;
        _fullscreen.Selected = s.HideWhenFullscreen ? 0 : 1;
        _theme.Selected = s.Theme?.ToLowerInvariant() switch { "light" => 0, "dark" => 1, _ => 2 };
        _bubble.Selected = s.BubbleOutline ? 0 : 1;
        _walk.Checked = s.WalkEnabled;
        _typing.Checked = s.TypingBounce;
        _random.Checked = s.RandomActions;
        _updates.Checked = s.CheckUpdates;
        _costumes.Checked = s.AutoCostumes;

        FillCharacters();
        FillSkins();
        _sleep.Value = Clamp(_sleep, s.SleepAfterSeconds);
        _ignored.Value = Clamp(_ignored, s.IgnoredMinutes);
        _quiet.Checked = s.QuietMode;
        _chatMin.Value = Clamp(_chatMin, s.IdleChatMinMinutes);
        _chatMax.Value = Math.Max(_chatMin.Value, Clamp(_chatMax, s.IdleChatMaxMinutes));
        _apps.Checked = s.AppReactions;
        _cooldown.Value = Clamp(_cooldown, s.AppReactionCooldownMinutes);
        _remOn.Checked = s.RemindersEnabled;
        _loading = false;
        if (_cooldown.Parent != null) _cooldown.Parent.Enabled = _apps.Checked;
        FillList(_work.Reminders.Count > 0 ? 0 : -1);
        UpdateBubblePreview();
        Validate2();
    }

    // ---------- characters and skins ----------

    private const int CardW = 134, CardH = 150, SkinW = 100, SkinH = 118;

    /// <summary>
    /// Characters first; picking one hides the list and shows its skins, with "← Characters" to go back.
    /// The auto switch greys the skins out: the app in front picks the skin then.
    /// </summary>
    private Panel CharactersPage()
    {
        var page = new Panel { Tag = "bg" };
        foreach (var v in new[] { _charsView, _skinsView, _figureView }) { v.Bounds = new Rectangle(0, 0, ContentW, H - Foot); page.Controls.Add(v); }

        _charsView.Controls.Add(new Label { Text = L.T("Characters"), Tag = "text", Font = Fnt(15f, bold: true), AutoSize = true, Location = new Point(Pad, 16) });
        _charsView.Controls.Add(new Label { Text = L.T("Pick who lives on your desktop."), Tag = "muted", AutoSize = true, Location = new Point(Pad, 50) });

        var back = new RoundButton { Text = L.T("\u2190 Characters"), Size = new Size(110, 26), Location = new Point(Pad, 18) };
        back.Click += (_, _) => ShowCharacters();
        _skinsTitle.Location = new Point(Pad + 122, 16);
        _skinsView.Controls.AddRange(new Control[] { back, _skinsTitle });
        var p = new Page("") { Y = 58 };
        p.Panel.Controls.Clear();
        AddRow(p, L.T("Change skin automatically by app"), L.T("Follows the app in front; otherwise the default skin"), _costumes);
        _autoHint = p.Panel.Controls.OfType<Label>().Last(l => "muted".Equals(l.Tag));
        // The skins folder button sits on the "Skins" heading line, so the cards get that row's height.
        AddHeading(p, L.T("Skins"));
        var folder = new RoundButton { Text = L.T("Folder"), Size = new Size(64, 24), Location = new Point(RightEdge - 64, p.Y - 26) };
        folder.Click += (_, _) => _host.OpenSkinsFolder();
        _tips.SetToolTip(folder, L.T("Add .maiskin files to the skins folder"));
        p.Panel.Controls.Add(folder);
        foreach (Control c in p.Panel.Controls.Cast<Control>().ToList()) _skinsView.Controls.Add(c);
        _skinGrid.Bounds = new Rectangle(Pad - 4, p.Y, ContentW - 2 * Pad + 8, H - Foot - p.Y - 6);
        _skinsView.Controls.Add(_skinGrid);
        _skinGrid.SizeChanged += (_, _) => LayoutSkinCards();
        _costumes.CheckedChanged += (_, _) => { Edit(s => s.AutoCostumes = _costumes.Checked); UpdateSkinCards(); };

        // A second figure (Yukino, v2.0 trial) has no skins yet: just "show her on the desktop".
        var back2 = new RoundButton { Text = L.T("\u2190 Characters"), Size = new Size(110, 26), Location = new Point(Pad, 18) };
        back2.Click += (_, _) => ShowCharacters();
        _figureView.Controls.AddRange(new Control[] { back2,
            new Label { Text = L.T("Yukino"), Tag = "text", Font = Fnt(15f, bold: true), AutoSize = true, Location = new Point(Pad + 122, 16) } });
        _figureView.Controls.Add(new Label
        {
            Text = L.T("Yukino replaces Ghosty on your desktop. She has no skins yet.") + "\n\n" +
                   L.T("Trial: she walks, idles, talks, reminds you, can be dragged and thrown, and goes to bed when you are away."),
            Tag = "muted", AutoSize = false, Location = new Point(Pad, 62), Size = new Size(ContentW - 2 * Pad, 80),
        });
        ShowCharacters();
        return page;
    }

    private void ShowCharacters() { _charsView.Visible = true; _skinsView.Visible = false; _figureView.Visible = false; }

    private void ShowSkins(string character)
    {
        // Picking a character puts it on the desktop (one at a time) when you press Save.
        Edit(s => s.Character = character);
        foreach (var c in _charsView.Controls.OfType<PickCard>()) c.Selected = character.Equals(c.Tag as string, StringComparison.OrdinalIgnoreCase);
        if (character == "yukino") { _charsView.Visible = false; _figureView.Visible = true; return; }
        _character = character;
        var info = Characters.All.FirstOrDefault(c => c.Id == character) ?? Characters.All[0];
        _skinsTitle.Text = L.F("{0} \u00b7 skins", L.T(info.Name));
        FillSkins();
        _charsView.Visible = false;
        _skinsView.Visible = true;
    }

    /// <summary>For the CI picture of the skins list.</summary>
    internal void ShowGhostSkins() { ShowPage(1); ShowSkins("ghost"); ApplyTheme(); }

    private Bitmap? Thumb(Skin skin, string frame, int size)
    {
        string key = $"thumb:{skin.Id}:{frame}:{size}";
        if (_thumbs.TryGetValue(key, out var t)) return t;
        try { if (SpriteSet.LoadThumb(skin, frame, size) is { } b) return _thumbs[key] = b; }
        catch (Exception) { }
        return null;
    }

    /// <summary>A copy of a square picture moved up or down so its lowest visible pixel sits at 95% of its
    /// height: every character card's figure stands on the same line, whatever empty space its art has.</summary>
    private Bitmap? FeetOnLine(Bitmap? src, string key)
    {
        if (src == null) return null;
        key = "feet:" + key;
        if (_thumbs.TryGetValue(key, out var t)) return t;
        int bottom = -1;
        var data = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly,
                                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[data.Stride];
            for (int y = src.Height - 1; y >= 0 && bottom < 0; y--)
            {
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                for (int x = 0; x < src.Width; x++) if (row[x * 4 + 3] > 24) { bottom = y; break; }
            }
        }
        finally { src.UnlockBits(data); }
        if (bottom < 0) return src;
        int dy = (int)Math.Round(src.Height * 0.95) - bottom;
        var b = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b)) g.DrawImageUnscaled(src, 0, dy);
        return _thumbs[key] = b;
    }

    /// <summary>A whole cell fitted into a square (a taller figure on the Characters page).</summary>
    private Bitmap? Fit(Skin skin, string frame, int size)
    {
        string key = $"fit:{skin.Id}:{frame}:{size}";
        if (_thumbs.TryGetValue(key, out var t)) return t;
        try { if (SpriteSet.LoadFrame(skin, frame, size) is { } b) return _thumbs[key] = b; }
        catch (Exception) { }
        return null;
    }

    private void FillCharacters()
    {
        foreach (var c in _charsView.Controls.OfType<PickCard>().ToList()) { _charsView.Controls.Remove(c); c.Dispose(); }
        var skins = _host.Skins();
        for (int i = 0; i < Characters.All.Length; i++)
        {
            var info = Characters.All[i];
            int count = skins.Count(k => k.Def.Character.Equals(info.Id, StringComparison.OrdinalIgnoreCase));
            var card = new PickCard
            {
                Text = L.T(info.Name), Size = new Size(CardW, CardH), Location = new Point(Pad + i * (CardW + 10), 84),
                Sub = !info.Available ? L.T("Coming soon") : "",
                // Jerry: the characters stand on one line (lowest visible pixel of each picture).
                PictureSource = !info.Available ? null : info.Id == "yukino" && SkinLibrary.Yukino is { } y
                    ? n => FeetOnLine(Fit(y, "idle_01", n), $"yukino:{n}") : n => FeetOnLine(Thumb(SkinLibrary.Ghost, "wave", n), $"ghost:{n}"),
                Enabled = info.Available, Font = Fnt(10f),
            };
            string id = info.Id;
            card.Tag = id;
            card.Selected = id.Equals(_work.Character, StringComparison.OrdinalIgnoreCase);
            card.Click += (_, _) => ShowSkins(id);
            _charsView.Controls.Add(card);
        }
    }

    private void FillSkins()
    {
        _skinGrid.SuspendLayout();
        foreach (var (c, _) in _skinCards) { _skinGrid.Controls.Remove(c); c.Dispose(); }
        _skinCards.Clear();
        foreach (var k in _host.Skins().Where(k => k.Def.Character.Equals(_character, StringComparison.OrdinalIgnoreCase)))
        {
            // A costume's walk frame shows it best; the plain ghost waves.
            string frame = k == SkinLibrary.Ghost ? "wave" : k.Def.Anims.Values.Where(a => a.Files == null).SelectMany(a => a.Frames).FirstOrDefault() ?? k.FallbackFrame;
            if (k.Def.Anims.ContainsKey("walk")) frame = k.Def.Anims["walk"].Frames.ElementAtOrDefault(1) ?? frame;
            var card = new PickCard
            {
                Text = k == SkinLibrary.Ghost ? L.T("Default") : L.T(k.Name), Size = new Size(SkinW, SkinH),
                PictureSource = n => Thumb(k, frame, n), Badge = k.Def.Apps.Count > 0 ? L.T("Auto") : "",
                Sub = GameLabel(k),
                Margin = new Padding(4), Font = Fnt(9.5f),
            };
            string id = k.Id;
            if (GameOf(k) is { } game) _tips.SetToolTip(card, L.T(game.Name));
            card.Click += (_, _) => { Edit(s => s.Skin = id); UpdateSkinCards(); };
            _skinCards.Add((card, id));
            _skinGrid.Controls.Add(card);
        }
        LayoutSkinCards();
        _skinGrid.ResumeLayout();
        UpdateSkinCards();
    }

    /// <summary>The game a costume belongs to, when the skin's own name doesn't already say it (Momo → Infinity Nikki).</summary>
    private static Game? GameOf(Skin k)
    {
        var app = k.Def.Apps.FirstOrDefault(a => a.StartsWith("game:", StringComparison.OrdinalIgnoreCase));
        return app == null ? null : Game.ById(app[5..]);
    }

    private static string GameLabel(Skin k)
    {
        if (GameOf(k) is not { } g) return "";
        string label = L.T(g.ShortName);
        return label == L.T(k.Name) ? "" : label;
    }

    /// <summary>Four cards a row (Jerry, 2026-12-24), sized from the grid's real width so DPI scaling can't change the count.</summary>
    private void LayoutSkinCards()
    {
        if (_skinCards.Count == 0) return;
        var c0 = _skinCards[0].card;
        int gap = c0.Margin.Horizontal;
        int w = (_skinGrid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth) / 4 - gap;
        int h = Math.Min((int)(w * 1.35), (_skinGrid.ClientSize.Height - 2 * c0.Margin.Vertical) / 2);
        if (w < 40 || h < 40) return;
        foreach (var (card, _) in _skinCards) card.Size = new Size(w, h);
    }

    private void UpdateSkinCards()
    {
        bool auto = _work.AutoCostumes;
        _autoHint.Text = auto ? L.T("Follows the app in front; otherwise the default skin") : L.T("The skin you pick below stays on");
        foreach (var (card, id) in _skinCards)
        {
            card.Enabled = !auto;
            card.Selected = !auto && id.Equals(_work.Skin, StringComparison.OrdinalIgnoreCase);
        }
        if (!auto && !_skinCards.Any(c => c.card.Selected) && _skinCards.Count > 0) _skinCards[0].card.Selected = true;
    }

    private static decimal Clamp(NumericUpDown n, double v) => Math.Clamp((decimal)Math.Round(v), n.Minimum, n.Maximum);

    private void FillList(int select)
    {
        _loading = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var r in _work.Reminders)
            _list.Items.Add(new ListViewItem(new[] { r.Name, Every(r), PoseName(r.Frame) }) { Checked = r.Enabled });
        _list.EndUpdate();
        if (_list.IsHandleCreated) _list.Columns[2].Width = -2; // last column fills the rest (no blank header end)
        _loading = false;
        if (select >= 0 && select < _list.Items.Count) { _list.Items[select].Selected = true; _list.Items[select].Focused = true; }
        ShowReminder();
    }

    private void ShowReminder()
    {
        int i = SelectedReminder;
        bool has = i >= 0;
        foreach (var c in _editArea) c.Visible = has;
        _remove.Enabled = _test.Enabled = has;
        if (!has) return;
        var r = _work.Reminders[i];
        _loading = true;
        _editHeading.Text = L.F("Edit \"{0}\"", r.Name).ToUpper();
        _every.Value = Clamp(_every, r.EveryMinutes);
        int pi = Array.IndexOf(Poses, r.Frame ?? "thinking");
        _pose.SelectedIndex = pi < 0 ? 2 : pi;
        _lines.Text = string.Join("\r\n", r.Lines);
        _loading = false;
    }

    /// <summary>Every reminder needs at least one line; otherwise Save is off and the footer says why.</summary>
    private void Validate2()
    {
        bool ok = _work.Reminders.All(r => r.Lines.Any(l => !string.IsNullOrWhiteSpace(l)));
        _save.Enabled = ok;
        _footNote.Text = ok ? L.T("Changes apply when you press Save.") : L.T("Add at least one line to every reminder.");
        _footNote.Tag = ok ? "muted" : "heading";
        _footNote.ForeColor = ok ? Theme.Current.Muted : Theme.Current.AccentStrong;
    }

    internal Image? PreviewImage => _bubblePreview.Image;

    private void UpdateBubblePreview()
    {
        // The bitmap is in screen pixels, so at 150% it could reach the footer line: if it would, it's drawn
        // smaller, never moved up (that covered the style buttons). Run again once the page has its final size.
        float scale = DeviceDpi / 96f;
        var img = SpeechBubble.Draw(L.T("Hi! This is how I talk."), BubbleKind.Say, scale, _work.BubbleOutline, false, out _);
        if (_bubblePreview.Parent is { } page && page.ClientSize.Height > 0)
        {
            int room = page.ClientSize.Height - 6 - _bubblePreview.Top;
            if (img.Height > room && room > 20)
            {
                int fullHeight = img.Height;
                img.Dispose();
                img = SpeechBubble.Draw(L.T("Hi! This is how I talk."), BubbleKind.Say, scale * room / (float)fullHeight, _work.BubbleOutline, false, out _);
            }
        }
        var old = _bubblePreview.Image;
        _bubblePreview.Image = img;
        old?.Dispose();
        _bubblePreview.Left = _content.Width - (int)(Pad * Ui.Scale(this)) - _bubblePreview.Width - 2;
    }

    /// <summary>
    /// Save keeps the window open (Jerry, 2026-12-22) and says "Saved" in the footer for a moment.
    /// A new language needs every label redrawn, so then a fresh window opens on the same page.
    /// </summary>
    private void SaveNow()
    {
        CommitTypedNumbers(this);
        if (!_save.Enabled) return;
        bool newLanguage = !string.Equals(_work.Language, _host.Current().Language, StringComparison.OrdinalIgnoreCase);
        if (newLanguage) L.LocalizeReminders(_work, _work.Language); // untouched built-in reminders follow the new language
        _saving = true;
        try { _host.Save(_work); }
        finally { _saving = false; }
        _savedTheme = _work.Theme;
        _work = _host.Clone(); // the saved object is now the live settings: keep editing a copy
        if (newLanguage)
        {
            _saved = true;
            int page = _page;
            BeginInvoke(() => { Close(); _host.Reopen(page); });
            return;
        }
        _cancel.Text = L.T("Close");
        _footNote.Text = "\u2713 " + L.T("Saved");
        _footNote.ForeColor = Theme.Current.AccentStrong;
        _savedNote.Stop(); _savedNote.Start();
    }

    private void Reload()
    {
        _work = _host.Clone();
        _strip.Visible = false;
        LoadValues();
        Theme.Set(_work.Theme);
    }

    private void OnSettingsApplied(bool fromDisk)
    {
        if (_saved || _saving || IsDisposed) return;
        if (fromDisk) { _strip.Visible = true; _strip.BringToFront(); return; }
        // A tray toggle changed: keep the window in step with it.
        var s = _host.Current();
        _work.WalkEnabled = s.WalkEnabled;
        _work.RemindersEnabled = s.RemindersEnabled;
        _work.QuietMode = s.QuietMode;
        _work.TypingBounce = s.TypingBounce;
        _work.StartWithWindows = s.StartWithWindows;
        _loading = true;
        _walk.Checked = s.WalkEnabled; _remOn.Checked = s.RemindersEnabled; _quiet.Checked = s.QuietMode;
        _typing.Checked = s.TypingBounce; _startWin.Checked = s.StartWithWindows;
        _loading = false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.S)) { SaveNow(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (!_saved) Theme.Set(_savedTheme); // Cancel undoes the live theme preview (back to the last saved one)
        _savedNote.Dispose();
        _tips.Dispose();
        base.OnFormClosed(e);
    }

    // ---------- theme ----------

    private void OnThemeChanged()
    {
        if (IsDisposed) return;
        ApplyTheme();
        UpdateBubblePreview();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.TitleBar(Handle, Theme.Current.Dark);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _list.Columns[2].Width = -2;
        UpdateBubblePreview();
        Log.Write($"Settings window opened ({(Theme.Current.Dark ? "dark" : "light")})");
    }

    private void ApplyTheme()
    {
        var p = Theme.Current;
        BackColor = p.Bg;
        if (IsHandleCreated) Theme.TitleBar(Handle, p.Dark);
        PaintTree(this, p);
        _footNote.ForeColor = (string?)_footNote.Tag == "heading" ? p.AccentStrong : p.Muted;
        Invalidate(true);
    }

    private static void PaintTree(Control parent, Palette p)
    {
        foreach (Control c in parent.Controls)
        {
            switch (c)
            {
                case Panel panel when panel.Tag as string == "sidebar": panel.BackColor = p.Sidebar; break;
                case FieldBox: c.BackColor = p.Field; break;
                case Panel line when line.Tag as string == "line": line.BackColor = p.Line; break;
                case Panel: c.BackColor = p.Bg; break;
                case Label l:
                    l.BackColor = Color.Transparent;
                    l.ForeColor = (l.Tag as string) switch { "muted" => p.Muted, "heading" => p.AccentStrong, _ => p.Text };
                    break;
                case TextBox or NumericUpDown or ComboBox or ListView:
                    c.BackColor = p.Field; c.ForeColor = p.Text; break;
                case PictureBox: c.BackColor = Color.Transparent; break;
            }
            if (c.Parent is Panel pp && c is Label or PictureBox) c.BackColor = pp.BackColor;
            PaintTree(c, p);
        }
    }

    private void DrawComboItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox cb || e.Index < 0) return;
        var p = Theme.Current;
        bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
        using (var b = new SolidBrush(sel ? p.Sidebar : p.Field)) e.Graphics.FillRectangle(b, e.Bounds);
        string code = (string)cb.Items[e.Index]!;
        string text = cb == _language ? (L.Languages.FirstOrDefault(l => l.code == code).name ?? code)
            : L.T(code);
        int x = e.Bounds.X + 4;
        if (_thumbs.TryGetValue(code, out var thumb))
        {
            int t = e.Bounds.Height - 2;
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(thumb, x, e.Bounds.Y + 1, t, t);
            x += t + 6;
        }
        TextRenderer.DrawText(e.Graphics, text, cb.Font, new Rectangle(x, e.Bounds.Y, e.Bounds.Right - x, e.Bounds.Height), p.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    private void DrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        var p = Theme.Current;
        using (var b = new SolidBrush(p.Field)) e.Graphics.FillRectangle(b, e.Bounds);
        var bold = Fnt(8.5f, bold: true); // shared font: never dispose it
        int indent = e.ColumnIndex == 0 ? (int)(30 * Ui.Scale(this)) : 6;
        TextRenderer.DrawText(e.Graphics, e.Header!.Text, bold, new Rectangle(e.Bounds.X + indent, e.Bounds.Y, e.Bounds.Width - indent, e.Bounds.Height),
            p.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    private void DrawRow(object? sender, DrawListViewSubItemEventArgs e)
    {
        var p = Theme.Current;
        var g = e.Graphics;
        var item = e.Item!;
        using (var b = new SolidBrush(item.Selected ? p.Sidebar : p.Field)) g.FillRectangle(b, e.Bounds);
        Color text = item.Checked ? p.Text : p.Muted;
        int x = e.Bounds.X + 6;
        if (e.ColumnIndex == 0)
        {
            float s = Ui.Scale(this);
            int box = (int)(15 * s);
            var r = new Rectangle(e.Bounds.X + (int)(8 * s), e.Bounds.Y + (e.Bounds.Height - box) / 2, box, box);
            Ui.Smooth(g);
            using (var path = Ui.Round(r, 3 * s))
            {
                if (item.Checked) { using var fb = new SolidBrush(p.Accent); g.FillPath(fb, path); }
                else { using var eb = new SolidBrush(p.Field); using var ep = new Pen(p.Muted); g.FillPath(eb, path); g.DrawPath(ep, path); }
            }
            if (item.Checked)
            {
                using var tick = new Pen(p.OnAccent, 2 * s)
                    { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                g.DrawLines(tick, new[] { new PointF(r.X + r.Width * .22f, r.Y + r.Height * .52f), new PointF(r.X + r.Width * .43f, r.Y + r.Height * .72f), new PointF(r.X + r.Width * .78f, r.Y + r.Height * .3f) });
            }
            x = e.Bounds.X + (int)(30 * s);
        }
        TextRenderer.DrawText(g, e.SubItem!.Text, _list.Font, new Rectangle(x, e.Bounds.Y, e.Bounds.Right - x, e.Bounds.Height), text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    // One icon for every settings window: a Form doesn't free an Icon it was given, so a new one
    // each time leaked a few GDI/USER objects per open.
    private static readonly Icon? WindowIcon = LoadWindowIcon();

    private static Icon? LoadWindowIcon()
    {
        try
        {
            using var s = typeof(SettingsForm).Assembly.GetManifestResourceStream("ghost.ico");
            return s != null ? new Icon(s) : null;
        }
        catch { return null; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Theme.Changed -= OnThemeChanged;
            _host.Unsubscribe(OnSettingsApplied);
            Updater.Changed -= OnUpdaterChanged;
            _bubblePreview.Image?.Dispose();
            foreach (var b in _owned) b.Dispose();
            foreach (var b in _thumbs.Values) b.Dispose();
        }
        base.Dispose(disposing);
    }
}
