using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MaiFigure;

/// <summary>
/// The pet itself: a borderless, always-on-top layered window drawn with per-pixel alpha.
/// Fully transparent pixels let clicks fall through to whatever is behind the pet.
/// It moves on its own (idle, walk, sleep), can be dragged and thrown (with impacts and a temper),
/// and talks through a SpeechBubble.
///
/// Drawing: every frame is composed into one reusable canvas (sprite + transforms + effects) that is
/// a little larger than the sprite, so effects can spill outside it. _x/_y are the sprite's top-left.
/// </summary>
internal sealed class PetWindow : Form, IFigure
{
    private enum Mode { Idle, Walk, Sleep, Held, Falling, Splat, Angry, Sulk }

    private const int BaseSize = 140;          // pet size in pixels at 100% scaling
    private const double Gravity = 2600;       // px/s²
    private const double DragThreshold = 4;    // px before a press counts as a drag
    private const double WalkSpeed = 70;       // px/s at 100% scaling
    private const double HardLanding = 1500;   // px/s: landing faster than this is a hard hit
    private const double ThrowSpeed = 1500;    // px/s at release: faster than this is a throw (makes it angry)
    private const double WallHitSpeed = 600;   // px/s sideways: hitting a screen edge faster than this splats
    private const double MarginRatio = 0.36;   // room around the sprite for effects
    private const double DrowsyTime = 1.6, YawnTime = 1.0, WakeTime = 0.7;
    private const double SplatTime = 0.25, GroundSplatTime = 0.3, SulkTime = 4, TurnBackTime = 0.2;

    private SpriteSet? _sprites;
    private Canvas? _canvas;
    private int _margin;
    private readonly Effects _effects = new();
    private readonly SpeechBubble _bubble = new();
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _rng = new();

    private Mode _mode = Mode.Falling;
    private double _x, _y, _vx, _vy;
    private double _lastTick;
    private bool _facingLeft;

    // Timed overlays and behaviour timers (seconds on _clock)
    private double _happyUntil, _landUntil, _blinkUntil, _nextBlink = 3;
    private double _modeUntil = 5;   // when the current idle/walk spell ends
    private bool _manualNap;         // napping from the menu: only a click wakes it
    private double _sleepStart, _wakeUntil;

    // Talking
    private double _talkUntil, _reactUntil;
    private string? _reactFrame;
    private bool _talkMouth;         // say/reminder: mouth moves; thought: it doesn't

    // Throw, impact, temper, sulk
    private bool _thrown;            // released fast: angry once it lands
    private int _splatSide;          // -1 left wall, +1 right wall
    private double _splatUntil, _groundSplatUntil, _angryFrom, _angryUntil, _sulkUntil, _turnBackUntil;
    private bool _sulkAfterAngry, _sulkPoked;
    // Big throws in a row (Jerry, 2026-12-26, same rule as Yukino): the third one makes it angry.
    // Resets after a click, a small drop, 30 s without a big throw, or the angry reaction.
    private int _bigThrows;
    private double _lastBigThrow = -100;

    // Typing squash
    private double _squashAt = double.MinValue;

    // Drag tracking
    private Point _pressScreen;
    private double _grabDx, _grabDy;
    private bool _pressed, _dragging;
    private readonly Queue<(double t, double x, double y)> _dragTrail = new();
    private readonly Queue<double> _shakeFlips = new();   // times the drag reversed direction
    private int _shakeDir;
    private double _shakeAnchorX;
    private bool _wasShaken, _shakenPending;

    // What was last drawn and where, so we only redraw or move when something changed
    // What the last frame showed. A value tuple, so comparing it every tick allocates nothing.
    private (string? frame, bool mirrored, int rot, int sx, int sy, int zzz) _lastKey;
    private int _lastX = int.MinValue, _lastY = int.MinValue;

    private double _nextDrawErrorLog, _nextHealthLog = 60, _nextWatchdog = 5, _nextKeepOnTop;

    /// <summary>When off, the pet stays put instead of wandering.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool WalkingEnabled { get; set; } = true;

    /// <summary>Random jumps and moods now and then (settings: random_actions).</summary>
    public bool RandomActions { get; set; } = true;

    private static readonly string[] Moods = { "wave", "surprised", "thinking" }; // Jerry: no sad or dizzy at random

    // An idle routine from the skin (tea, newspaper...): frames with the time each one ends.
    private List<(string frame, double end)>? _prop;
    private string? _moodFrame;
    private double _moodUntil, _nextAction = 8;
    private double _rot, _rotAt, _spinLeft;
    private int _spinDir = 1;
    private const double SpinSpeed = 480; // degrees per second

    /// <summary>Seconds without keyboard/mouse input before napping.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double SleepAfter { get; set; } = 120;

    /// <summary>Draw the bubble outline (the Designer's default) or a softer outline-free bubble.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool BubbleOutline { get; set; } = true;

    /// <summary>Set by the companion: false while the user or the fullscreen rule wants the ghost hidden.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<bool>? ShouldBeVisible { get; set; }

    public event Action<Point>? MenuRequested;
    public event Action? Clicked;
    public event Action? Grabbed;
    public event Action? ThrownHard;
    public event Action? Shaken;
    /// <summary>Raised when an angry spell ends (the companion says a cross line).</summary>
    public event Action? AngryOver;
    /// <summary>Released with a real throw (it flies).</summary>
    public event Action? Flung;
    /// <summary>The temper that just ended was the third throw within a minute (it sulks next).</summary>
    public bool WasFedUp => _sulkAfterAngry;
    /// <summary>Raised once if the user clicks the ghost while it sulks.</summary>
    public event Action? SulkPoked;
    /// <summary>Any click or drag on the pet.</summary>
    public event Action? Touched;
    public event Action? WokeUp;

    public bool IsAsleep => _mode == Mode.Sleep;
    public bool IsBusy => _mode is Mode.Held or Mode.Falling or Mode.Splat or Mode.Angry or Mode.Sulk;
    public bool IsTalking => _bubble.IsShowing;
    public double Now => _clock.Elapsed.TotalSeconds;

    /// <summary>Screen x of the ghost's middle (Yukino stays near it).</summary>
    public double CentreX => _x + (_sprites?.Size ?? BaseSize) / 2.0;
    private float U => _sprites!.Size / 256f;   // one sprite unit in pixels

    public PetWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "MaiFigure";
        _timer.Tick += (_, _) => Tick();
        _bubble.Dismissed += () => _bubble.Dismiss(Now);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message m)
    {
        // The ghost takes no typing, so keyboard-language changes are none of its business.
        // WinForms' own handler for this message threw and broke the window in v0.3.1.
        if (m.Msg == Native.WM_INPUTLANGCHANGE) { DefWndProc(ref m); return; }
        base.WndProc(ref m);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        LoadSprites(DeviceDpi);
        ResetPosition();
        _lastTick = Now;
        _timer.Interval = 16;
        _timer.Start();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        // We draw ourselves, so skip WinForms' own rescaling and just rebuild the frames.
        LoadSprites(e.DeviceDpiNew);
        Redraw();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) Redraw();
        else _bubble.HideNow();
    }

    private int _sizePercent = 100;

    /// <summary>Pet size in percent (settings.json pet_size_percent, 60 to 200). Keeps the feet in place.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int SizePercent
    {
        get => _sizePercent;
        set
        {
            value = Math.Clamp(value, 60, 200);
            if (value == _sizePercent) return;
            _sizePercent = value;
            if (_sprites == null) return;
            int old = _sprites.Size;
            LoadSprites(DeviceDpi);
            int d = old - _sprites.Size;
            _x += d / 2.0;
            _y += d * SpriteSet.BaselineRatio;
            EnsureOnScreen();
            Redraw();
        }
    }

    private Skin? _skin;

    /// <summary>The skin it wears now. Frames load lazily, so switching is instant and cheap.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Skin? Skin
    {
        get => _skin;
        set
        {
            if (value == null || ReferenceEquals(value, _skin)) return;
            _skin = value;
            if (_sprites == null) return;
            _sprites.SetSkin(value);
            _lastKey = default;
            Redraw();
        }
    }

    /// <summary>Memory the cached frames use, for the health log.</summary>
    public long FrameCacheBytes => _sprites?.CachedBytes ?? 0;

    private void LoadSprites(int dpi)
    {
        _sprites?.Dispose();
        _canvas?.Dispose();
        _sprites = new SpriteSet(Math.Max(32, BaseSize * dpi / 96 * _sizePercent / 100), _skin);
        _margin = (int)Math.Ceiling(_sprites.Size * MarginRatio);
        _canvas = new Canvas(_sprites.Size + 2 * _margin, _sprites.Size + 2 * _margin);
        _lastKey = default;
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        Log.Write("Display settings changed");
        Redraw();
        EnsureOnScreen();
    }

    private void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleConnect
            or Microsoft.Win32.SessionSwitchReason.RemoteConnect)
        {
            Log.Write($"Session: {e.Reason}");
            Redraw();
            EnsureOnScreen();
            KeepOnTop();
        }
    }

    // ---------- keeping it alive and on screen ----------

    /// <summary>
    /// Safety net, run from the ghost's own timer: if the ghost should be visible but Windows says
    /// it isn't, show it again, whatever WinForms thinks.
    /// </summary>
    private void Watchdog(double now)
    {
        _nextWatchdog = now + 2;
        bool want = ShouldBeVisible?.Invoke() ?? true;
        bool shown = Native.IsWindowVisible(Handle);
        if (want && !shown)
        {
            Log.Write($"Watchdog: ghost should be visible but isn't (WinForms says {Visible}); showing it again");
            if (!Visible) Show();
            Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
            Redraw();
            KeepOnTop();
        }
        if (want && shown) EnsureOnScreen();
        if (now >= _nextKeepOnTop) { _nextKeepOnTop = now + 5; KeepOnTop(); }
    }

    /// <summary>Every 5 minutes: a one-line health check in the log, to catch leaks or a lost window.</summary>
    private void LogHealth(double now)
    {
        _nextHealthLog = now + 300;
        var (gdi, user) = Native.GuiObjects();
        int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
        using var me = Process.GetCurrentProcess();
        long ws = me.WorkingSet64 >> 20, priv = me.PrivateMemorySize64 >> 20, heap = GC.GetTotalMemory(false) >> 20;
        Log.Write($"Health: up {now / 60:0} min, mode {_mode}, pos {(int)_x},{(int)_y}, visible {Visible}/{Native.IsWindowVisible(Handle)}, " +
                  $"topmost {(ex & Native.WS_EX_TOPMOST) != 0}, layered {(ex & Native.WS_EX_LAYERED) != 0}, GDI {gdi}, USER {user}, " +
                  $"RAM working set {ws} MB, private {priv} MB, .NET heap {heap} MB, skin {_skin?.Id ?? "ghost"}, frames {FrameCacheBytes >> 10} KB");
        if (gdi > 3000) Log.Write("Warning: GDI object count is high, possible leak");
    }

    /// <summary>Forces the next frame to be pushed to the screen again.</summary>
    private void Redraw()
    {
        _lastKey = default;
        _lastX = _lastY = int.MinValue;
        if (Visible) Render();
    }

    /// <summary>If the ghost ended up outside every screen (monitor unplugged, resolution change), put it back.</summary>
    public void EnsureOnScreen()
    {
        if (_sprites == null || _mode is Mode.Held or Mode.Splat) return;
        int s = _sprites.Size;
        var art = new Rectangle((int)_x + s / 4, (int)_y + s / 4, s / 2, s / 2);
        foreach (var screen in Screen.AllScreens)
            if (screen.WorkingArea.IntersectsWith(art)) return;
        Log.Write($"Ghost was off-screen at {(int)_x},{(int)_y}: moving it back");
        ResetPosition();
    }

    /// <summary>Re-asserts always-on-top for the ghost and its bubble.</summary>
    public void KeepOnTop()
    {
        if (!IsHandleCreated || !Visible) return;
        Native.KeepOnTop(Handle);
        if (_bubble.IsShowing && _bubble.IsHandleCreated) Native.KeepOnTop(_bubble.Handle);
    }

    /// <summary>Puts the pet back near the bottom-right of the main screen.</summary>
    public void ResetPosition()
    {
        var wa = Screen.PrimaryScreen!.WorkingArea;
        int s = _sprites!.Size;
        _x = wa.Right - s * 2.5;
        _y = wa.Top + wa.Height * 0.3;
        _vx = _vy = 0;
        _thrown = false;
        _effects.Angry = false;
        _effects.Gloom = false;
        _mode = Mode.Falling;
        Redraw();
        KeepOnTop();
    }

    // ---------- talking ----------

    /// <summary>
    /// Shows a bubble. frame names an optional reaction frame (wave, thinking, dizzy...);
    /// if the frame doesn't exist yet, say/reminder use the talking frames and thought uses idle.
    /// </summary>
    public void Say(string text, BubbleKind kind = BubbleKind.Say, string? frame = null)
    {
        if (string.IsNullOrWhiteSpace(text) || !Visible || _sprites == null) return;
        double now = Now;
        if (_mode == Mode.Sleep) WakeUp(now);
        if (_mode == Mode.Walk) StartIdle(now); // stop and look at you while talking

        double seconds = kind == BubbleKind.Reminder ? 30 : Math.Max(2.5, 0.06 * text.Length);
        float scale = DeviceDpi / 96f;

        // Above the head if it fits, otherwise flip below the ghost with the tail pointing up.
        _bubble.Prepare(text, kind, scale, BubbleOutline, flipped: false, now, seconds);
        var wa = Screen.FromHandle(Handle).WorkingArea;
        double headTop = _y + _sprites.Size * _sprites.HeadTopRatio - 8 * scale;
        if (headTop - _bubble.ImageSize.Height < wa.Top)
            _bubble.Prepare(text, kind, scale, BubbleOutline, flipped: true, now, seconds);

        _talkUntil = now + seconds;
        _talkMouth = kind != BubbleKind.Thought;
        _reactFrame = frame != null && _sprites.Has(frame) ? frame : null;
        _reactUntil = kind == BubbleKind.Thought ? _talkUntil : now + Math.Min(1.2, seconds);
        PlaceBubble(now);
    }

    private void PlaceBubble(double now)
    {
        if (!_bubble.IsShowing || _sprites == null) return;
        float scale = DeviceDpi / 96f;
        int cx = (int)Math.Round(_x + _sprites.Size / 2.0);
        int tipY = _bubble.Flipped
            ? (int)Math.Round(_y + _sprites.Size * SpriteSet.BaselineRatio + 8 * scale)
            : (int)Math.Round(_y + _sprites.Size * _sprites.HeadTopRatio - 8 * scale);

        // Keep the whole bubble inside the screen's working area.
        var wa = Screen.FromHandle(Handle).WorkingArea;
        var img = _bubble.ImageSize;
        float ax = _bubble.TailTip.X;
        cx = (int)Math.Clamp(cx, wa.Left + ax, Math.Max(wa.Left + ax, wa.Right - (img.Width - ax)));
        _bubble.Place(cx, tipY, now);
    }

    // ---------- typing squash ----------

    /// <summary>Called on each key-down (only counted, never which key). Rate-limited to one squash per 120 ms.</summary>
    public void TypingPulse()
    {
        double now = Now;
        if (_mode is not (Mode.Idle or Mode.Walk) || now - _squashAt < 0.12) return;
        _squashAt = now;
        if (_timer.Interval > 16) _timer.Interval = 16;
    }

    private (float sx, float sy) Squash(double now)
    {
        if (_mode == Mode.Sulk) return (1, 0.96f); // slump
        double t = now - _squashAt;
        if (t < 0 || t > 0.15 || _mode is not (Mode.Idle or Mode.Walk)) return (1, 1);
        double k = t < 0.09 ? 1 : 1 - (t - 0.09) / 0.06; // hold 90 ms, then ease back
        k = k * k * (3 - 2 * k);
        return ((float)(1 + 0.07 * k), (float)(1 - 0.08 * k));
    }

    // ---------- main loop ----------

    private void Tick()
    {
        double now = Now;
        double dt = Math.Min(0.05, now - _lastTick);
        _lastTick = now;

        if (!double.IsFinite(_x) || !double.IsFinite(_y) || !double.IsFinite(_vx) || !double.IsFinite(_vy))
        {
            Log.Write($"Bad position ({_x},{_y}) speed ({_vx},{_vy}): resetting");
            ResetPosition();
        }
        if (now >= _nextHealthLog) LogHealth(now);
        if (now >= _nextWatchdog) Watchdog(now);

        int size = _sprites!.Size;
        var wa = Screen.FromPoint(new Point((int)_x + size / 2, (int)_y + size / 2)).WorkingArea;
        double groundY = wa.Bottom - size * SpriteSet.BaselineRatio;

        switch (_mode)
        {
            case Mode.Falling: UpdateFalling(now, dt, wa, groundY); break;
            case Mode.Splat:
                // Stuck to the wall for a moment, sliding down 40 px.
                _y += 40 * U / SplatTime * dt;
                if (now >= _splatUntil) { _mode = Mode.Falling; _vx = -_splatSide * 120; _vy = 0; }
                break;
            case Mode.Angry:
                if (now >= _angryUntil)
                {
                    _effects.Angry = false;
                    if (_sulkAfterAngry) StartSulk(now);
                    else StartIdle(now);
                    AngryOver?.Invoke();
                }
                break;
            case Mode.Sulk:
                if (now >= _sulkUntil) EndSulk(now);
                break;
            case Mode.Idle or Mode.Walk or Mode.Sleep:
                // Stay glued to the taskbar even if it moves or the resolution changes.
                if (Math.Abs(_y - groundY) > 1) _mode = Mode.Falling;
                else UpdateGrounded(now, dt, wa);
                break;
        }

        if (now > _talkUntil) _reactFrame = null;
        Render();
        PlaceBubble(now);

        // Save CPU: tick fast only while something is moving.
        int wanted = _mode switch
        {
            Mode.Held or Mode.Falling or Mode.Splat => 16,
            _ when _effects.Active(now) || _bubble.Animating(now) => 16,
            _ when now - _squashAt < 0.2 => 16,
            Mode.Walk or Mode.Angry => 33,
            Mode.Sleep => 150,
            _ when now < _landUntil || now < _happyUntil || now < _groundSplatUntil || now < _turnBackUntil => 16,
            _ when now < _talkUntil => 66,
            _ => 100,
        };
        if (_timer.Interval != wanted) _timer.Interval = wanted;
    }

    private void UpdateFalling(double now, double dt, Rectangle wa, double groundY)
    {
        int size = _sprites!.Size;
        _vy += Gravity * dt;
        _x += _vx * dt;
        _y += _vy * dt;
        _vx *= Math.Pow(0.4, dt); // air drag

        // Screen sides. Normal sprite: body spans about 16..240 of 256.
        double minX = wa.Left - size * 0.15, maxX = wa.Right - size * 0.85;
        if (_x < minX || _x > maxX)
        {
            int side = _x < minX ? -1 : 1;
            if (Math.Abs(_vx) > WallHitSpeed && _sprites.Has("wall_splat"))
            {
                // Splat against the wall: the flat edge (x=186 of 256, or 69 when mirrored) touches it.
                _splatSide = side;
                _x = side > 0 ? wa.Right - 187 * U : wa.Left - 69 * U;
                _mode = Mode.Splat;
                _spinLeft = 0; _rot = 0; // after the wall it falls upright
                _splatUntil = now + SplatTime;
                _vx = _vy = 0;
                _effects.WallHit(now, side, side > 0 ? 186 : 69);
                return;
            }
            _x = side < 0 ? minX : maxX;
            _vx = -_vx * 0.5;
        }
        if (_y < wa.Top) { _y = wa.Top; _vy = Math.Abs(_vy) * 0.3; }

        if (_y < groundY) return;

        // Landing.
        bool hard = _vy > HardLanding;
        _y = groundY;
        if (hard)
        {
            _groundSplatUntil = now + GroundSplatTime;
            _effects.GroundHit(now, big: true);
        }
        else if (_vy > 400)
        {
            _landUntil = now + 0.28;
            _effects.GroundHit(now, big: false);
        }
        _vx = _vy = 0;

        if (_shakenPending) { _shakenPending = false; _thrown = false; StartIdle(now); Shaken?.Invoke(); }
        else if (_thrown)
        {
            _thrown = false;
            if (_bigThrows >= 3) StartAngry(now, hard);
            else { StartIdle(now); ThrownHard?.Invoke(); }   // throws 1-2: dizzy with its landing line
        }
        else
        {
            _bigThrows = 0;   // a plain drop breaks the run
            StartIdle(now);
            if (hard) ThrownHard?.Invoke();
        }
    }

    private void StartAngry(double now, bool afterSplat)
    {
        _thrown = false;
        // Only the third big throw in a row gets here: a longer temper, then it sulks with its back turned.
        bool fedUp = true;
        _bigThrows = 0;
        _sulkAfterAngry = fedUp;
        _mode = Mode.Angry;
        _angryFrom = now + (afterSplat ? GroundSplatTime : 0.15);
        _angryUntil = _angryFrom + (fedUp ? 5 : 2.5);
        _effects.Angry = true;
        _bubble.Dismiss(now);
    }

    private void StartSulk(double now)
    {
        _mode = Mode.Sulk;
        _sulkUntil = now + SulkTime;
        _sulkPoked = false;
        _effects.Gloom = true;
    }

    private void EndSulk(double now)
    {
        _effects.Gloom = false;

        _turnBackUntil = now + TurnBackTime; // a quick "surprised" as it turns back round
        StartIdle(now);
    }

    /// <summary>The pet's own decisions while it stands on the taskbar.</summary>
    private void UpdateGrounded(double now, double dt, Rectangle wa)
    {
        double userIdle = Native.UserIdleSeconds();

        if (_mode == Mode.Sleep)
        {
            // Wake when the user comes back (unless it was told to nap from the menu).
            if (!_manualNap && userIdle < 1) { WakeUp(now); WokeUp?.Invoke(); }
            return;
        }

        if (userIdle > SleepAfter && now >= _landUntil && now >= _happyUntil && now >= _wakeUntil && now >= _talkUntil)
        {
            GoToSleep(now, manual: false);
            return;
        }

        if (_mode == Mode.Walk)
        {
            double scale = _sprites!.Size / (double)BaseSize;
            _x += (_facingLeft ? -1 : 1) * WalkSpeed * scale * dt;
            double minX = wa.Left - _sprites.Size * 0.1, maxX = wa.Right - _sprites.Size * 0.9;
            if (_x <= minX) { _x = minX; _facingLeft = false; }
            if (_x >= maxX) { _x = maxX; _facingLeft = true; }
            if (!WalkingEnabled || now > _modeUntil) StartIdle(now);
        }
        else if (_mode == Mode.Idle)
        {
            bool calm = now >= _happyUntil && now >= _talkUntil && now >= _wakeUntil && now >= _moodUntil
                        && now >= _groundSplatUntil && now >= _turnBackUntil && now >= _landUntil && _prop == null;
            if (now >= _nextAction)
            {
                _nextAction = now + 8 + _rng.NextDouble() * 12; // every 8-20 s
                if (RandomActions && calm) { RandomAction(now); return; }
            }
            if (WalkingEnabled && now > _modeUntil && calm)
            {
                _mode = Mode.Walk;
                if (_rng.NextDouble() < 0.5) _facingLeft = !_facingLeft;
                _modeUntil = now + 3 + _rng.NextDouble() * 6;
            }
        }
    }

    /// <summary>A little jump of random height, or a mood face for a moment.</summary>
    private void RandomAction(double now)
    {
        // Skins with idle routines (the British ghost's tea, newspaper...) play one about half the time.
        if (_sprites!.Skin.Def.Idles.Count > 0 && _rng.NextDouble() < 0.5 && StartProp(now)) return;
        if (_rng.NextDouble() < 0.5)
        {
            // px/s up. With gravity 2600 that is about 80 to 300 px high (the ghost is 140 px).
            // Straight up, or sideways to the left or right (Jerry). Edges bounce it back gently.
            double side = _rng.Next(3) switch { 0 => 0, 1 => -1, _ => 1 };
            Jump(now, 650 + _rng.NextDouble() * 600, side * (180 + _rng.NextDouble() * 220));
            return;
        }
        string mood = Moods[_rng.Next(Moods.Length)];
        if (!_sprites!.Has(mood)) return;
        _moodFrame = mood;
        _moodUntil = now + 1.4 + _rng.NextDouble() * 1.2;
        if (mood == "surprised") Jump(now, 420);          // startled hop
    }

    /// <summary>Builds the timetable of a random idle routine of the skin. False if it has no frames.</summary>
    private bool StartProp(double now)
    {
        var skin = _sprites!.Skin;
        int n = skin.Def.Idles.Count, pick = _rng.Next(n);
        if (n > 1 && pick == _lastProp) pick = (pick + 1 + _rng.Next(n - 1)) % n; // never the same twice in a row
        _lastProp = pick;
        var idle = skin.Def.Idles[pick];
        var list = new List<(string, double)>();
        double t = now;
        foreach (var name in idle.Play)
        {
            var anim = skin.Anim(name);
            if (anim == null || anim.Frames.Count == 0) continue;
            int times = 1;
            if (name == idle.Loop && idle.Times is { Length: 2 } tt) times = _rng.Next(Math.Max(1, tt[0]), Math.Max(tt[0], tt[1]) + 1);
            // "play" lists the frame for each step (frames can repeat); "ms" then times each step.
            int steps = anim.Play?.Count ?? anim.Frames.Count;
            for (int k = 0; k < times; k++)
                for (int j = 0; j < steps; j++)
                {
                    int i = anim.Play != null ? anim.Play[j] : j;
                    if (i < 0 || i >= anim.Frames.Count) continue;
                    t += anim.Seconds(j);
                    list.Add((anim.Frames[i], t));
                }
        }
        if (list.Count == 0 || !_sprites.Has(list[0].Item1)) return false;
        _prop = list;
        return true;
    }

    /// <summary>The routine's frame for now, or null when there is none (or it just ended).</summary>
    private string? PropFrame(double now)
    {
        if (_prop == null) return null;
        if (_mode != Mode.Idle || now >= _prop[^1].end) { _prop = null; return null; }
        foreach (var (frame, end) in _prop) if (now < end) return frame;
        return null;
    }

    private void Jump(double now, double speed, double sideways = 0)
    {
        double scale = _sprites!.Size / (double)BaseSize;
        _vy = -speed * scale;
        _vx = Math.Clamp(sideways * scale, -WallHitSpeed * 0.8, WallHitSpeed * 0.8); // under WallHitSpeed, so a wall bounces it instead of a splat
        if (sideways != 0) _facingLeft = sideways < 0;
        _thrown = false;
        _mode = Mode.Falling;
        if (_moodFrame == null || now >= _moodUntil) _happyUntil = now + Math.Min(0.9, speed / 900);
    }

    private int _lastProp = -1;
    private string _lastDo = "";

    /// <summary>Tray "Do something": a skin idle routine if the skin has any, else a mood face or a jump.
    /// Never the same one twice in a row. Wakes the ghost first if it is asleep.</summary>
    public void DoSomething()
    {
        double now = Now;
        if (IsBusy) return;
        if (_mode == Mode.Sleep) { WakeUp(now); return; }
        if (_mode != Mode.Idle) StartIdle(now);
        _prop = null; _moodUntil = 0; _happyUntil = 0;
        _nextAction = now + 8 + _rng.NextDouble() * 12;
        if (_sprites!.Skin.Def.Idles.Count > 0 && StartProp(now)) return;
        var choices = Moods.Where(m => _sprites.Has(m)).Append("jump").Where(c => c != _lastDo).ToArray();
        string pick = choices[_rng.Next(choices.Length)];
        _lastDo = pick;
        if (pick == "jump")
        {
            double side = _rng.Next(3) switch { 0 => 0, 1 => -1, _ => 1 };
            Jump(now, 650 + _rng.NextDouble() * 600, side * (180 + _rng.NextDouble() * 220));
            return;
        }
        _moodFrame = pick;
        _moodUntil = now + 1.4 + _rng.NextDouble() * 1.2;
        if (pick == "surprised") Jump(now, 420);
    }

    private void StartIdle(double now)
    {
        _mode = Mode.Idle;
        _modeUntil = now + 4 + _rng.NextDouble() * 6;
    }

    private void GoToSleep(double now, bool manual)
    {
        // Sequence: drowsy -> yawn -> sleeping loop with Zzz (see PickFrame).
        _mode = Mode.Sleep;
        _manualNap = manual;
        _sleepStart = now;
        _bubble.Dismiss(now);
    }

    private void WakeUp(double now)
    {
        _manualNap = false;
        StartIdle(now);
        _wakeUntil = now + WakeTime;
    }

    /// <summary>Puts the pet to sleep until it is clicked.</summary>
    /// <summary>Another character is on screen: hide, stop the clock and drop the cached frames.</summary>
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

    public void Nap()
    {
        if (IsBusy || _mode == Mode.Sleep) return;
        GoToSleep(Now, manual: true);
    }

    // ---------- drawing ----------

    private string Pick(string name, string fallback) => _sprites!.Has(name) ? name : fallback;

    /// <summary>Which frame to show, and whether it's mirrored.</summary>
    private (string frame, bool mirrored) PickFrame(double now)
    {
        if (_mode != Mode.Idle) _prop = null; // dragged, walking or asleep: the routine is over
        switch (_mode)
        {
            case Mode.Held: return ("held_dragged", false);
            case Mode.Falling:
                if (_moodFrame != null && now < _moodUntil) return (_moodFrame, false);
                return (now < _happyUntil ? "happy_clicked" : "falling", _facingLeft);
            case Mode.Splat: return ("wall_splat", _splatSide < 0);
            case Mode.Angry:
                if (now < _groundSplatUntil) return (Pick("ground_splat", "landing_squash"), false);
                if (now < _angryFrom) return ("landing_squash", false);
                return ((int)(now * 4) % 2 == 0 ? Pick("angry_01", "held_dragged") : Pick("angry_02", "held_dragged"), false);
            case Mode.Sulk:
                // Back turned, slow 1.5 fps breathing loop.
                return ((int)(now * 1.5) % 2 == 0 ? Pick("sulk_back_01", "sad") : Pick("sulk_back_02", "sad"), false);
            case Mode.Sleep:
                double asleep = now - _sleepStart;
                if (asleep < DrowsyTime) return ("drowsy", false);
                if (asleep < DrowsyTime + YawnTime) return ("yawn", false);
                return ((int)(now * _sprites!.Fps("sleep", 1.1)) % 2 == 0 ? "sleeping_01" : "sleeping_02", false);
            case Mode.Walk:
                // Prefer the right-facing walk art; it is mirrored for walking left.
                int f = (int)(now * _sprites!.Fps("walk", 6)) % 4 + 1;
                return (_sprites!.Has($"walkR_0{f}") ? $"walkR_0{f}" : $"walk_0{f}", _facingLeft);
        }
        if (now < _turnBackUntil) return (Pick("surprised", "idle_01_up"), false);
        if (now < _groundSplatUntil) return (Pick("ground_splat", "landing_squash"), false);
        if (_reactFrame != null && now < _reactUntil) return (_reactFrame, false);
        if (_moodFrame != null && now < _moodUntil) return (_moodFrame, false);
        if (now < _landUntil) return ("landing_squash", false);
        if (now < _wakeUntil) return ("wake_up", false);
        if (now < _happyUntil) return ("happy_clicked", false);
        if (PropFrame(now) is { } prop) return (prop, false);
        if (now < _talkUntil && _talkMouth) return ((int)(now * _sprites!.Fps("talk", 6)) % 2 == 0 ? "talking_01" : "talking_02", false);

        if (now > _nextBlink)
        {
            _blinkUntil = now + 0.16;
            _nextBlink = now + 2.5 + _rng.NextDouble() * 3;
        }
        if (now < _blinkUntil) return ("blink", false);
        return ((int)(now * _sprites!.Fps("idle", 1.67)) % 2 == 0 ? "idle_01_up" : "idle_02_down", false);
    }

    private void Render()
    {
        if (_sprites == null || _canvas == null || !IsHandleCreated) return;
        double now = Now;
        var (frame, mirrored) = PickFrame(now);

        // Rotation while flying after a throw (up to ±25° toward the direction of travel).
        // A hard throw spins it gently once (about 8° a frame at 60 fps, 360° in all), then it falls
        // upright. After a wall splat it just drops, no spin.
        double rdt = Math.Clamp(now - _rotAt, 0, 0.1);
        _rotAt = now;
        if (_mode == Mode.Falling && _spinLeft > 0)
        {
            double step = Math.Min(_spinLeft, SpinSpeed * rdt);
            _rot += _spinDir * step;
            _spinLeft -= step;
            if (_spinLeft <= 0) _rot = 0; // a full turn: upright again
        }
        else { _spinLeft = 0; _rot = 0; }
        float rot = (float)_rot;
        var (sx, sy) = Squash(now);
        int zzz = _mode == Mode.Sleep && now - _sleepStart >= DrowsyTime + YawnTime ? (int)(now / 0.5) % SpriteSet.ZzzPhases : -1;
        bool fx = _effects.Active(now);

        var key = (frame, mirrored, (int)Math.Round(rot), (int)Math.Round(sx * 1000), (int)Math.Round(sy * 1000), zzz);
        int x = (int)Math.Round(_x) - _margin, y = (int)Math.Round(_y) - _margin;
        if (!fx && key == _lastKey)
        {
            if (x != _lastX || y != _lastY) Present(x, y); // same picture, new place
            return;
        }

        using (var g = Graphics.FromImage(_canvas.Bitmap))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int size = _sprites.Size;
            var img = _sprites.Get(frame);
            if (rot == 0 && sx == 1 && sy == 1 && !mirrored)
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor; // 1:1 copy
                SpriteSet.Draw(g, img, _margin, _margin, size);
            }
            else
            {
                // Squash pivots on the baseline (stays on the floor); rotation pivots on the middle.
                float px = _margin + size / 2f;
                float py = rot != 0 ? _margin + size / 2f : _margin + (float)(size * SpriteSet.BaselineRatio);
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TranslateTransform(px, py);
                if (rot != 0) g.RotateTransform(rot);
                g.ScaleTransform(mirrored ? -sx : sx, sy);
                g.TranslateTransform(-px, -py);
                SpriteSet.Draw(g, img, _margin, _margin, size);
                g.ResetTransform();
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }

            if (zzz >= 0) SpriteSet.DrawZzz(g, _margin, _margin, size, zzz);
            if (fx) _effects.Draw(g, now, _margin, _margin, size, _facingLeft);
        }
        _lastKey = fx ? default : key;
        Present(x, y);
    }

    private void Present(int x, int y)
    {
        if (!_canvas!.Present(Handle, x, y))
        {
            // Drawing failed: report it (at most once a minute) and try again on the next tick.
            int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            if (Now >= _nextDrawErrorLog)
            {
                _nextDrawErrorLog = Now + 60;
                var (gdi, user) = Native.GuiObjects();
                Log.Write($"Drawing the ghost failed (Win32 error {err}, GDI {gdi}, USER {user})");
            }
            _lastKey = default;
            return;
        }
        _lastX = x;
        _lastY = y;
    }

    // ---------- mouse ----------

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _pressed = true;
        _dragging = false;
        _pressScreen = Cursor.Position;
        _grabDx = _pressScreen.X - _x;
        _grabDy = _pressScreen.Y - _y;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed || _mode == Mode.Splat) return;
        var p = Cursor.Position;
        if (!_dragging && Math.Abs(p.X - _pressScreen.X) + Math.Abs(p.Y - _pressScreen.Y) > DragThreshold)
        {
            _dragging = true;
            _mode = Mode.Held;           // also cancels anger or a sulk
            _effects.Angry = false;
            _effects.Gloom = false;
            _dragTrail.Clear();
            _shakeFlips.Clear();
            _shakeDir = 0;
            _shakeAnchorX = p.X;
            _wasShaken = false;
            _timer.Interval = 16;
            Grabbed?.Invoke();
        }
        if (_dragging)
        {
            _x = p.X - _grabDx;
            _y = p.Y - _grabDy;
            _dragTrail.Enqueue((Now, _x, _y));
            while (_dragTrail.Count > 6) _dragTrail.Dequeue();
            TrackShake(p.X);
            Render();
            PlaceBubble(Now);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right)
        {
            MenuRequested?.Invoke(Cursor.Position);
            return;
        }
        if (e.Button != MouseButtons.Left || !_pressed) return;
        _pressed = false;
        double now = Now;
        Touched?.Invoke();

        if (_dragging)
        {
            // Throw: use the speed of the last few mouse moves.
            _vx = _vy = 0;
            if (_dragTrail.Count >= 2)
            {
                var a = _dragTrail.Peek();
                var b = _dragTrail.Last();
                double span = Math.Max(0.016, b.t - a.t);
                _vx = Math.Clamp((b.x - a.x) / span, -3000, 3000);
                _vy = Math.Clamp((b.y - a.y) / span, -3000, 3000);
            }
            if (Math.Abs(_vx) > 150) _facingLeft = _vx < 0;
            _shakenPending = _wasShaken;
            // A gentle drag and drop never makes it angry; a real throw does.
            _thrown = !_wasShaken && Math.Sqrt(_vx * _vx + _vy * _vy) > ThrowSpeed;
            if (_thrown)
            {
                Flung?.Invoke();
                if (now - _lastBigThrow > 30) _bigThrows = 0;
                _bigThrows++;
                _lastBigThrow = now;
                _spinLeft = 360;
                _spinDir = _vx < 0 ? -1 : 1;
                _rot = 0;
            }
            _mode = Mode.Falling;
        }
        else if (_mode == Mode.Sulk)
        {
            // It ignores you, but says so once.
            if (!_sulkPoked) { _sulkPoked = true; SulkPoked?.Invoke(); }
        }
        else if (_bubble.IsShowing && _bubble.Kind == BubbleKind.Reminder)
        {
            _bubble.Dismiss(now); // clicking the pet also clears a reminder
        }
        else if (_mode == Mode.Sleep)
        {
            WakeUp(now);
            WokeUp?.Invoke();
        }
        else if (_mode is Mode.Idle or Mode.Walk)
        {
            // Plain click: a happy little hop, then a line.
            _happyUntil = now + 0.8;
            _prop = null;
            _vy = -520;
            _mode = Mode.Falling;
            _bigThrows = 0;
            Clicked?.Invoke();
        }
        _dragging = false;
        _timer.Interval = 16;
    }

    /// <summary>Counts quick left-right reversals while held: 4 within a second is a shake.</summary>
    private void TrackShake(int mouseX)
    {
        double step = 25 * DeviceDpi / 96.0;
        double d = mouseX - _shakeAnchorX;
        if (Math.Abs(d) < step) return;
        int dir = Math.Sign(d);
        _shakeAnchorX = mouseX;
        if (dir == _shakeDir) return;
        _shakeDir = dir;
        double now = Now;
        _shakeFlips.Enqueue(now);
        while (_shakeFlips.Count > 0 && now - _shakeFlips.Peek() > 1.0) _shakeFlips.Dequeue();
        if (_shakeFlips.Count >= 4) _wasShaken = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
            _timer.Dispose();
            _bubble.Dispose();
            _sprites?.Dispose();
            _canvas?.Dispose();
        }
        base.Dispose(disposing);
    }
}
