using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MaiFigure;

/// <summary>
/// A second character beside the ghost (v2.0 trial: Yukino). A simpler cousin of PetWindow:
/// it plays whole animations by name from its skin (each frame with its own time), walks along the
/// taskbar, can be clicked, dragged and dropped, and goes to bed when you are away.
/// It doesn't talk yet and has no effects, so nothing here assumes the ghost's 256-unit shapes:
/// the cell size, baseline and frame names all come from the character's skin.json.
///
/// Animations it uses, all optional except idle (missing ones are skipped):
/// idle, walk (facing left; mirrored to walk right), turn_left, turn_front, happy_clicked, drag,
/// thrown (flies right; mirrored when thrown left), falling, hit_wall (hits a wall on her right; mirrored
/// for the left wall), fall_to_floor,
/// yawn, hop_to_bed, sleep, wake, and the random actions wave, thinking, surprised, idle_phone, idle_eat1.
/// </summary>
internal sealed class FigureWindow : Form, IFigure
{
    private enum Mode { Idle, TurnOut, Walk, TurnBack, Action, Held, Falling, WallHit, Landing, Yawn, ToBed, Sleep, Wake, Talk }

    private const int BaseSize = 140;          // a 256 cell at 100% scaling, the same scale as the ghost
    private const double Gravity = 2600, WalkSpeed = 55, DragThreshold = 4;
    private const double ThrowSpeed = 1500, WallHitSpeed = 600;   // px/s, as for the ghost
    private const double WallRight = 256, WallLeft = 63;              // hit_wall contact, cell px (Yukino v15)
    // Silent random moves. Phone and eating are no longer their own type (Jerry, 2026-12-26):
    // they play only as "idle" action entries, together with their line.
    private static readonly string[] Actions = { "wave", "thinking", "surprised" };

    private readonly Skin _skin;
    private SpriteSet? _sprites;
    private Canvas? _canvas;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _rng = new();
    private readonly SpeechBubble _bubble = new();
    private double _talkUntil;
    private bool _manualNap;

    private Mode _mode = Mode.Falling;
    private double _x, _y, _vx, _vy, _lastTick;   // _x/_y = top-left of the cell on screen
    private bool _walkRight;                 // walking (and turning) to the right = mirrored art
    private bool _flyRight;                  // thrown to the right / hit the right wall = mirrored art
    private bool _thrown;                    // released fast: "thrown" plays before "falling"
    private readonly Queue<(double t, double x, double y)> _trail = new();
    private string _anim = "idle";
    private double _animStart, _modeUntil = 4, _nextAction = 20;
    private bool _animOnce;                  // play once, then OnAnimDone
    private (string? frame, bool mirror, int squash) _lastKey;
    private double _squashAt = double.MinValue;

    /// <summary>Called on each key-down (only counted, never which key): a little bounce, like Ghosty's.</summary>
    // Typing bounce (Jerry, v2.1.0): rate and height are set apart so either is easy to change.
    /// <summary>Rate: one bounce per this many key presses (Jerry: every key, it's meant to be funny).</summary>
    private const int KeysPerBounce = 1;
    /// <summary>Height: how much shorter she gets at the bottom of a bounce, in 1/1000ths (80 = 8%, as Ghosty).</summary>
    private const int BounceDepthMilli = 80;
    private int _keysSinceBounce;

    public void TypingPulse()
    {
        double now = Now;
        if (_mode is not (Mode.Idle or Mode.Walk) || now - _squashAt < 0.12) return;
        if (++_keysSinceBounce < KeysPerBounce) return;
        _keysSinceBounce = 0;
        _squashAt = now;
        if (_timer.Interval > 16) _timer.Interval = 16;
    }

    /// <summary>Squash for the typing bounce, in 1/1000ths of the height lost (0 = none).</summary>
    private int SquashMilli(double now)
    {
        double t = now - _squashAt;
        if (t < 0 || t > 0.15 || _mode is not (Mode.Idle or Mode.Walk)) return 0;
        double k = t < 0.09 ? 1 : 1 - (t - 0.09) / 0.06;   // hold 90 ms, then ease back
        k = k * k * (3 - 2 * k);
        return (int)Math.Round(BounceDepthMilli * k);       // shorter (and a little wider) at the bottom
    }
    private int _lastX = int.MinValue, _lastY = int.MinValue;

    private double _nextTop = 5;
    private Point _press;
    private double _grabDx, _grabDy;
    private bool _pressed, _dragging;

    /// <summary>Seconds of no input before bed (the ghost's sleep_after).</summary>
    public double SleepAfter { get; set; } = 120;
    public bool WalkingEnabled { get; set; } = true;
    public bool RandomActions { get; set; } = true;

    /// <summary>Where the ghost is (screen x of its centre), so Yukino keeps a little distance.</summary>
    public Func<double>? GhostCentre { get; set; }

    public double Now => _clock.Elapsed.TotalSeconds;
    public long FrameCacheBytes => _sprites?.CachedBytes ?? 0;

    /// <summary>Her actions (animation + line pairs) from actions.json, or null if the skin has none.</summary>
    public FigureActions? Moves { get; }

    public FigureWindow(Skin skin)
    {
        _skin = skin;
        Moves = FigureActions.Load(skin);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "MaiFigure " + skin.Name;
        _timer.Tick += (_, _) => Tick();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        _bubble.Dismissed += () => _bubble.Dismiss(Now);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_INPUTLANGCHANGE) { DefWndProc(ref m); return; } // see PetWindow
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        LoadSprites(DeviceDpi);
        ResetPosition();
        _lastTick = Now;
        _timer.Start();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) { Redraw(); EnsureOnScreen(); } else _bubble.HideNow();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) { LoadSprites(e.DeviceDpiNew); Redraw(); }

    private int _sizePercent = 100;
    public int SizePercent
    {
        get => _sizePercent;
        set
        {
            value = Math.Clamp(value, 60, 200);
            if (value == _sizePercent) return;
            _sizePercent = value;
            if (_sprites == null) return;
            double feet = _y + FeetY;
            LoadSprites(DeviceDpi);
            _y = feet - FeetY;
            Redraw();
        }
    }

    private int _loadedDpi;

    private void LoadSprites(int dpi)
    {
        _loadedDpi = dpi;
        _sprites?.Dispose();
        _canvas?.Dispose();
        _sprites = new SpriteSet(Math.Max(32, BaseSize * dpi / 96 * _sizePercent / 100), _skin);
        _canvas = new Canvas(CellW, CellH);
        _lastKey = default;
    }

    // Cell size on screen, and where the feet are inside it (42 cell-px above the bottom, as for every skin).
    private int CellW => (int)Math.Round(_sprites!.Size * _skin.CellWidth / 256.0);
    private int CellH => (int)Math.Round(_sprites!.Size * _skin.CellHeight / 256.0);
    private double FeetY => CellH - 42.0 * _sprites!.Size / 256.0;

    /// <summary>Stands it on the taskbar, a little left of the given x (the ghost), or near the right of the screen.</summary>
    public void ResetPosition(double? besideX = null)
    {
        if (_sprites == null) return;
        var wa = Screen.PrimaryScreen!.WorkingArea;
        double cx = besideX ?? GhostCentre?.Invoke() ?? wa.Right - _sprites.Size * 2.5;
        _x = Math.Clamp(cx - CellW * 1.1 - CellW / 2.0, wa.Left, wa.Right - CellW);
        _y = wa.Top + wa.Height * 0.3;
        _vx = _vy = 0;
        _thrown = false;
        Go(Mode.Falling, "falling", Now);
        Redraw();
        KeepOnTop();
    }

    public void KeepOnTop() { if (IsHandleCreated && Visible) Native.KeepOnTop(Handle); }

    // ---------- animation ----------

    private bool Has(string anim) => _skin.Anim(anim) is { Frames.Count: > 0 };

    private void Play(string anim, double now, bool once)
    {
        _anim = Has(anim) ? anim : "idle";
        _animStart = now;
        _animOnce = once;
    }

    private void Go(Mode mode, string anim, double now, bool once = false,
                    [System.Runtime.CompilerServices.CallerMemberName] string caller = "",
                    [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        // Diagnostics (Jerry's PC logged bedtime twice): note when bedtime is cut short, and by what.
        if (_mode is Mode.Yawn or Mode.ToBed && mode is not (Mode.ToBed or Mode.Sleep))
            Log.Write($"Yukino: bedtime interrupted ({_mode} -> {mode} '{anim}', by {caller}:{line}, no input for {Native.UserIdleSeconds():0} s)");
        _mode = mode;
        Play(anim, now, once);
    }

    /// <summary>Frame of the current animation at a time; done = a play-once animation reached its end.</summary>
    private string Frame(double now, out bool done)
    {
        done = false;
        var a = _skin.Anim(_anim) ?? _skin.Anim("idle")!;
        int steps = a.Play?.Count ?? a.Frames.Count;
        double total = 0;
        for (int j = 0; j < steps; j++) total += a.Seconds(j);
        double t = now - _animStart;
        if (_animOnce && t >= total) { done = true; t = total - 0.001; }
        else if (total > 0) t %= total;
        int step = steps - 1;
        for (int j = 0; j < steps; j++) { t -= a.Seconds(j); if (t < 0) { step = j; break; } }
        int i = a.Play != null ? a.Play[step] : step;
        return a.Frames[Math.Clamp(i, 0, a.Frames.Count - 1)];
    }

    // ---------- behaviour ----------

    private void Tick()
    {
        double now = Now, dt = Math.Min(0.05, now - _lastTick);
        _lastTick = now;
        if (_sprites == null) return;
        var wa = Screen.FromPoint(new Point((int)(_x + CellW / 2.0), (int)(_y + FeetY))).WorkingArea;
        double groundY = wa.Bottom - FeetY;
        string frame = Frame(now, out bool done);
        double idleFor = Native.UserIdleSeconds();

        // Bedtime: no keyboard or mouse input for SleepAfter seconds (settings sleep_after_seconds).
        // Jerry: a walk or action plays to its end first; bedtime starts on the return to idle,
        // before another walk or action is picked (this check runs ahead of the idle choices below).
        if (idleFor >= SleepAfter && now >= _talkUntil && _mode == Mode.Idle)
        {
            Log.Write($"Yukino: bedtime (no input for {idleFor:0} s, sleep after {SleepAfter:0} s)");
            Go(Mode.Yawn, Has("yawn") ? "yawn" : "idle", now, once: true);
            done = false;
            Yawned?.Invoke();   // "done" belonged to the animation before the yawn
        }

        switch (_mode)
        {
            case Mode.Falling:
                // Jerry's transitions: thrown -> falling, hit_wall -> falling, falling -> fall_to_floor -> idle.
                if (_thrown && (done || !Has("thrown"))) { _thrown = false; Play("falling", now, false); }
                _vy += Gravity * dt;
                _vx *= Math.Pow(0.4, dt);   // air drag, the same as the ghost's
                _x += _vx * dt;
                _y += _vy * dt;
                // The top of the screen is a ceiling: her art top (row 44 of the cell) stops there.
                double topY = wa.Top - HeadRow * _sprites.Size / 256.0;
                if (_y < topY) { _y = topY; _vy = Math.Abs(_vy) * 0.3; }
                // Her body's sides: hit_wall's flat contact is at cell x=256 (right), 63 when mirrored (Designer).
                double k = _sprites.Size / 256.0, bodyL = _x + WallLeft * k, bodyR = _x + WallRight * k;
                if (bodyL <= wa.Left || bodyR >= wa.Right)
                {
                    bool right = bodyR >= wa.Right;
                    _x = right ? wa.Right - WallRight * k : wa.Left - WallLeft * k;
                    if (Math.Abs(_vx) > WallHitSpeed && Has("hit_wall"))
                    {
                        _flyRight = right;   // the art hits a wall on its right; mirrored for the left wall
                        _vx = 0; _vy = 0; _thrown = false;
                        _bigFall = true;   // hitting the wall counts as a big throw
                        Go(Mode.WallHit, "hit_wall", now, once: true);
                        break;
                    }
                    _vx = -_vx * 0.5;        // bounce off the screen edge, the same as the ghost's
                }
                if (_y >= groundY)
                {
                    _y = groundY; _vx = _vy = 0; _thrown = false;
                    if (Has("fall_to_floor")) Go(Mode.Landing, "fall_to_floor", now, once: true);
                    else StartIdle(now);
                }
                break;
            case Mode.WallHit:
                _y += 40.0 * _sprites.Size / 256 * dt;   // slides down the wall a little
                if (done) { _vx = _flyRight ? -120 : 120; _vy = 0; Go(Mode.Falling, "falling", now); }
                break;
            case Mode.Landing:
                if (done)
                {
                    StartIdle(now);
                    bool big = _bigFall, byYou = _userFall;
                    _bigFall = _userFall = false;
                    if (byYou) Landed?.Invoke(big);   // the drop into place at start-up or a re-home says nothing
                }
                break;
            case Mode.Held:
                break;
            case Mode.Idle:
                if (RandomActions && now >= _nextAction)
                {
                    var choices = Actions.Where(Has).ToArray();
                    _nextAction = now + 15 + _rng.NextDouble() * 25;
                    if (choices.Length > 0) { Go(Mode.Action, choices[_rng.Next(choices.Length)], now, once: true); _modeUntil = now + 4; break; }
                }
                if (now >= _modeUntil && WalkingEnabled) StartWalk(now, wa);
                break;
            case Mode.TurnOut:
                if (done || !Has("turn_left")) { Go(Mode.Walk, "walk", now); _modeUntil = now + 2.5 + _rng.NextDouble() * 4; }
                break;
            case Mode.Walk:
                double speed = WalkSpeed * _sprites.Size / BaseSize;
                _x += (_walkRight ? 1 : -1) * speed * dt;
                bool edge = _x <= wa.Left || _x + CellW >= wa.Right;
                _x = Math.Clamp(_x, wa.Left, wa.Right - CellW);
                if (now >= _modeUntil || edge || !WalkingEnabled) Go(Mode.TurnBack, "turn_front", now, once: true);
                break;
            case Mode.TurnBack:
                if (done || !Has("turn_front")) StartIdle(now);
                break;
            case Mode.Action:
                // Play-once actions end by themselves; looping ones (thinking) end after a few seconds.
                if (done || (!_animOnce || _skin.Anim(_anim)?.Loop == true) && now >= _modeUntil) StartIdle(now);
                break;
            case Mode.Talk:
                if (now >= _talkUntil) StartIdle(now);
                break;
            case Mode.Yawn:
                if (idleFor < 1 && !_manualNap) { StartIdle(now); break; }
                if (done || !Has("yawn")) Go(Mode.ToBed, "hop_to_bed", now, once: true);
                break;
            case Mode.ToBed:
                if (idleFor < 1 && !_manualNap) { WakeUp(now); break; }
                if (done || !Has("hop_to_bed")) { Go(Mode.Sleep, "sleep", now); Log.Write("Yukino: asleep"); }
                break;
            case Mode.Sleep:
                if (idleFor < 1 && !_manualNap) { WakeUp(now); WokeUp?.Invoke(); }
                break;
            case Mode.Wake:
                if (done || !Has("wake")) StartIdle(now);
                break;
        }

        if (now >= _nextTop) { _nextTop = now + 5; KeepOnTop(); EnsureOnScreen(); }
        if (ShouldBeVisible != null && Visible != ShouldBeVisible()) { if (ShouldBeVisible()) { Show(); KeepOnTop(); } else Hide(); }
        if (Visible) Render(now);
        PlaceBubble(now);
        // Calm modes don't need 60 redraws a second: the frame times are 50 ms and up.
        _timer.Interval = _mode is Mode.Falling or Mode.Held or Mode.Walk or Mode.WallHit || _bubble.Animating(now) || now - _squashAt < 0.2 ? 16 : 33;
    }

    /// <summary>Set by the companion: false while the user or the fullscreen rule wants her hidden.</summary>
    public Func<bool>? ShouldBeVisible { get; set; }

    // ---------- IFigure: talking, napping, state ----------

    public bool IsBusy => _mode is Mode.Held or Mode.Falling or Mode.WallHit or Mode.Landing;
    public bool IsTalking => _bubble.IsShowing;
    public bool IsAsleep => _mode is Mode.Sleep or Mode.ToBed or Mode.Yawn;
    public bool BubbleOutline { get; set; } = true;

    public event Action? Clicked;
    public event Action? Grabbed;
    public event Action? Touched;
    public event Action? WokeUp;

    /// <summary>
    /// Shows a bubble. frame names a reaction (wave, thinking, surprised, sad...): she plays that animation
    /// if she has it, otherwise "talk" while a say or reminder bubble shows.
    /// </summary>
    public void Say(string text, BubbleKind kind = BubbleKind.Say, string? frame = null)
    {
        if (string.IsNullOrWhiteSpace(text) || !Visible || _sprites == null) return;
        double now = Now;
        // A bubble wakes her only from real sleep; while yawning or hopping into bed she talks and carries on
        // (the start-up greeting used to cancel her first bedtime).
        if (_mode == Mode.Sleep) WakeUp(now);
        double seconds = kind == BubbleKind.Reminder ? 30 : Math.Max(2.5, 0.06 * text.Length);
        // An action's line stays up for its whole clip (phone and eating are about 6 s).
        bool clip = frame != null && Has(frame) && !(_skin.Anim(frame)?.Loop ?? false);
        if (clip && kind != BubbleKind.Reminder) seconds = Math.Max(seconds, AnimSeconds(frame!) + 0.5);
        float scale = DeviceDpi / 96f;
        _bubble.Prepare(text, kind, scale, BubbleOutline, flipped: false, now, seconds);
        var wa = Screen.FromHandle(Handle).WorkingArea;
        if (HeadTop - 8 * scale - _bubble.ImageSize.Height < wa.Top)
            _bubble.Prepare(text, kind, scale, BubbleOutline, flipped: true, now, seconds);
        _talkUntil = now + seconds;
        if (_mode is Mode.Idle or Mode.Walk or Mode.TurnOut or Mode.TurnBack or Mode.Action or Mode.Talk or Mode.Wake)
        {
            if (frame != null && frame == _anim && _animOnce) { /* already playing it (wake): keep going */ }
            else if (frame != null && Has(frame) && kind != BubbleKind.Thought) { Go(Mode.Action, frame, now, once: !(_skin.Anim(frame)?.Loop ?? false)); _modeUntil = now + Math.Min(seconds, 3); }
            else if (kind != BubbleKind.Thought && Has("talk")) Go(Mode.Talk, "talk", now);
            else if (frame != null && Has(frame)) { Go(Mode.Action, frame, now, once: false); _modeUntil = now + Math.Min(seconds, 4); }
        }
        PlaceBubble(now);
    }

    // Top of her art on screen (the Designer's figures leave about 44 empty rows on top of a 384 cell).
    private const double HeadRow = 44;
    private double HeadTop => _y + HeadRow * _sprites!.Size / 256;

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        if (IsDisposed) return;
        Log.Write("Yukino: display settings changed");
        if (_sprites != null && DeviceDpi != _loadedDpi) LoadSprites(DeviceDpi);
        Redraw();
        EnsureOnScreen();
    }

    /// <summary>If she is outside every screen's working area (other laptop, resolution or scaling change,
    /// monitor unplugged), or her feet are below the taskbar line, put her back on the taskbar.</summary>
    public void EnsureOnScreen()
    {
        if (_sprites == null || _mode is Mode.Held) return;
        var art = new Rectangle((int)_x + CellW / 4, (int)HeadTop, CellW / 2, (int)(FeetY - HeadRow * _sprites.Size / 256));
        bool inside = false;
        foreach (var screen in Screen.AllScreens) if (screen.WorkingArea.IntersectsWith(art)) { inside = true; break; }
        var wa = Screen.FromPoint(new Point((int)(_x + CellW / 2.0), (int)(_y + FeetY))).WorkingArea;
        if (inside && _y + FeetY <= wa.Bottom + 2 && _x + CellW / 2.0 >= wa.Left && _x + CellW / 2.0 <= wa.Right) return;
        Log.Write($"Yukino was off-screen at {(int)_x},{(int)_y} (screen {wa}): moving her back");
        ResetPosition();
    }

    private void PlaceBubble(double now)
    {
        if (!_bubble.IsShowing || _sprites == null) return;
        float scale = DeviceDpi / 96f;
        int cx = (int)Math.Round(_x + CellW / 2.0);
        int tipY = _bubble.Flipped ? (int)Math.Round(_y + FeetY + 8 * scale) : (int)Math.Round(HeadTop - 8 * scale);
        var wa = Screen.FromHandle(Handle).WorkingArea;
        var img = _bubble.ImageSize;
        float ax = _bubble.TailTip.X;
        cx = (int)Math.Clamp(cx, wa.Left + ax, Math.Max(wa.Left + ax, wa.Right - (img.Width - ax)));
        _bubble.Place(cx, tipY, now);
    }

    public void Nap()
    {
        if (IsBusy || IsAsleep) return;
        _manualNap = true;
        Go(Mode.Yawn, "yawn", Now, once: true);
    }

    public void Suspend()
    {
        Hide();
        _bubble.HideNow();   // a fade would never finish: the timer stops (left the ghost's bubble on screen)
        _timer.Stop();
        _sprites?.ClearCache();
    }

    public void Resume()
    {
        if (!_timer.Enabled) { _lastTick = Now; _timer.Start(); }
    }

    void IFigure.ResetPosition() => ResetPosition();

    private void WakeUp(double now, [System.Runtime.CompilerServices.CallerLineNumber] int from = 0)
    {
        if (_mode is Mode.Yawn or Mode.ToBed) Log.Write($"Yukino: WakeUp called from line {from}");
        if (_mode == Mode.Sleep) Log.Write("Yukino: woke up");
        _manualNap = false;
        if (Has("wake")) Go(Mode.Wake, "wake", now, once: true);
        else StartIdle(now);
    }

    private string _lastDo = "";

    /// <summary>Tray "Do something": one of her actions right away, never the same twice in a row.
    /// Wakes her first if she is asleep.</summary>
    public void DoSomething()
    {
        double now = Now;
        if (IsBusy) return;
        if (_mode == Mode.Sleep) { WakeUp(now); return; }
        if (_mode is Mode.Yawn or Mode.ToBed) { _manualNap = false; StartIdle(now); }
        var choices = Actions.Where(Has).Where(a => a != _lastDo).ToArray();
        if (choices.Length == 0) return;
        string pick = choices[_rng.Next(choices.Length)];
        _lastDo = pick;
        Go(Mode.Action, pick, now, once: true);
        _modeUntil = now + 4;
        _nextAction = now + 15 + _rng.NextDouble() * 25;
    }

    private void StartIdle(double now, [System.Runtime.CompilerServices.CallerLineNumber] int from = 0)
    {
        Go(Mode.Idle, "idle", now, caller: "StartIdle<-line", line: from);
        _modeUntil = now + 4 + _rng.NextDouble() * 8;
    }

    private void StartWalk(double now, Rectangle wa)
    {
        // Mostly wander, but drift back toward the ghost if she got far away, and turn at screen edges.
        double cx = _x + CellW / 2.0;
        double ghost = GhostCentre?.Invoke() ?? cx;
        bool right = _rng.Next(2) == 0;
        if (Math.Abs(ghost - cx) > CellW * 4) right = ghost > cx;
        if (_x <= wa.Left + 4) right = true;
        if (_x + CellW >= wa.Right - 4) right = false;
        _walkRight = right;
        Go(Mode.TurnOut, "turn_left", now, once: true);
    }

    // walk/turns face left in the art; thrown flies right and hit_wall hits a wall on her right.
    private bool Mirrored =>
        (_walkRight && _mode is Mode.TurnOut or Mode.Walk or Mode.TurnBack)
        || (!_flyRight && (_mode == Mode.WallHit || _mode == Mode.Falling && _anim == "thrown"));

    // ---------- drawing ----------

    private void Redraw() { _lastKey = default; _lastX = _lastY = int.MinValue; if (Visible) Render(Now); }

    private void Render(double now)
    {
        if (_sprites == null || _canvas == null) return;
        string frame = Frame(now, out _);
        var key = (frame, Mirrored, SquashMilli(now));
        int x = (int)Math.Round(_x), y = (int)Math.Round(_y);
        if (key == _lastKey && x == _lastX && y == _lastY) return;
        if (key != _lastKey)
        {
            var g = Graphics.FromImage(_canvas.Bitmap);
            using (g)
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.Clear(Color.Transparent);
                g.CompositingMode = CompositingMode.SourceOver;
                var bmp = _sprites.Get(frame);
                if (key.Item2) { g.TranslateTransform(_canvas.Width, 0); g.ScaleTransform(-1, 1); }
                if (key.Item3 == 0) g.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height);
                else
                {
                    // Squash around her feet: shorter and a little wider, feet stay on the taskbar.
                    float sy = 1 - key.Item3 / 1000f, sx = 1 + key.Item3 * 0.875f / 1000f;
                    float w = bmp.Width * sx, h = bmp.Height * sy, feet = (float)FeetY;
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.DrawImage(bmp, (bmp.Width - w) / 2, feet - feet * sy, w, h);
                }
            }
            _lastKey = key;
        }
        if (_canvas.Present(Handle, x, y)) { _lastX = x; _lastY = y; }
        else _lastKey = default;
    }

    // ---------- mouse ----------

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _pressed = true;
        _dragging = false;
        _press = Cursor.Position;
        _grabDx = _press.X - _x;
        _grabDy = _press.Y - _y;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed) return;
        var p = Cursor.Position;
        if (!_dragging && Math.Abs(p.X - _press.X) + Math.Abs(p.Y - _press.Y) > DragThreshold)
        {
            _dragging = true;
            _trail.Clear();
            Grabbed?.Invoke();
            Go(Mode.Held, "drag", Now);
        }
        if (_dragging)
        {
            _x = p.X - _grabDx; _y = p.Y - _grabDy;
            _trail.Enqueue((Now, _x, _y));
            while (_trail.Count > 6) _trail.Dequeue();
            Render(Now);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { MenuRequested?.Invoke(Cursor.Position); return; }
        if (e.Button != MouseButtons.Left || !_pressed) return;
        _pressed = false;
        double now = Now;
        Touched?.Invoke();
        if (_dragging)
        {
            // Release: the speed of the last few mouse moves. Fast = a throw ("thrown", then "falling").
            _vx = _vy = 0;
            if (_trail.Count >= 2)
            {
                var a = _trail.Peek();
                var b = _trail.Last();
                double span = Math.Max(0.016, b.t - a.t);
                _vx = Math.Clamp((b.x - a.x) / span, -3000, 3000);
                _vy = Math.Clamp((b.y - a.y) / span, -3000, 3000);
            }
            _thrown = Math.Sqrt(_vx * _vx + _vy * _vy) > ThrowSpeed && Has("thrown");
            _userFall = true;
            _bigFall = _thrown;   // a fast throw is a "big throw"; a plain drop or soft toss is a "small throw"
            _bubble.HideNow();    // in the air she says nothing, and the pick-up bubble goes at once (Jerry)
            if (_thrown) Flung?.Invoke();
            _flyRight = _vx > 0;
            Go(Mode.Falling, _thrown ? "thrown" : "falling", now, once: _thrown);
        }
        else if (_bubble.IsShowing && _bubble.Kind == BubbleKind.Reminder) _bubble.Dismiss(now); // clicking also clears a reminder
        else if (IsAsleep) { WakeUp(now); WokeUp?.Invoke(); }
        else if (_mode is not (Mode.Falling or Mode.WallHit or Mode.Landing))
        {
            Go(Mode.Action, "happy_clicked", now, once: true);
            _modeUntil = now + 3;
            Clicked?.Invoke();
        }
        _dragging = false;
    }

    public event Action<Point>? MenuRequested;

    /// <summary>She landed after a throw or drop: true for a big throw (fast throw or a wall hit).</summary>
    public event Action<bool>? Landed;
    /// <summary>Released with a real throw (she flies).</summary>
    public event Action? Flung;

    /// <summary>She started to yawn before bed (not for Nap now).</summary>
    public event Action? Yawned;
    private bool _bigFall, _userFall;

    /// <summary>Plays an animation once, now, with no line (tray "Do something" falls back to this).</summary>
    public bool PlayAction(string anim)
    {
        if (IsBusy || !Has(anim)) return false;
        double now = Now;
        if (_mode == Mode.Sleep) WakeUp(now);
        Go(Mode.Action, anim, now, once: !(_skin.Anim(anim)?.Loop ?? false));
        _modeUntil = now + 4;
        return true;
    }

    /// <summary>Length of one play of an animation, in seconds.</summary>
    private double AnimSeconds(string anim)
    {
        var a = _skin.Anim(anim);
        if (a == null) return 0;
        int steps = a.Play?.Count ?? a.Frames.Count;
        double t = 0;
        for (int j = 0; j < steps; j++) t += a.Seconds(j);
        return t;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _timer.Dispose();
            _bubble.Dispose();
            _sprites?.Dispose();
            _canvas?.Dispose();
        }
        base.Dispose(disposing);
    }
}
