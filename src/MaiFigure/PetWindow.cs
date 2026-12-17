using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MaiFigure;

/// <summary>
/// The pet itself: a borderless, always-on-top layered window drawn with per-pixel alpha.
/// Fully transparent pixels let clicks fall through to whatever is behind the pet.
/// It moves on its own (idle, walk, sleep), can be dragged and thrown, and talks through a SpeechBubble.
/// </summary>
internal sealed class PetWindow : Form
{
    private enum Mode { Idle, Walk, Sleep, Held, Falling }

    private const int BaseSize = 140;          // pet size in pixels at 100% scaling
    private const double Gravity = 2600;       // px/s²
    private const double DragThreshold = 4;    // px before a press counts as a drag
    private const double WalkSpeed = 70;       // px/s at 100% scaling
    private const double HardLanding = 1500;   // px/s: landing faster than this makes it dizzy
    private const double HeadTopRatio = 40.0 / 256.0; // top of the head inside a frame
    private const double DrowsyTime = 1.6, YawnTime = 1.0, WakeTime = 0.7;

    private SpriteSet? _sprites;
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

    // Drag tracking
    private Point _pressScreen;
    private double _grabDx, _grabDy;
    private bool _pressed, _dragging;
    private readonly Queue<(double t, double x, double y)> _dragTrail = new();
    private readonly Queue<double> _shakeFlips = new();   // times the drag reversed direction
    private int _shakeDir;
    private double _shakeAnchorX;
    private bool _wasShaken, _shakenPending;

    // What was last drawn, so we only call UpdateLayeredWindow when something changed
    private IntPtr _lastBitmap;
    private int _lastX = int.MinValue, _lastY = int.MinValue;

    /// <summary>When off, the pet stays put instead of wandering.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool WalkingEnabled { get; set; } = true;

    /// <summary>Seconds without keyboard/mouse input before napping.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double SleepAfter { get; set; } = 120;

    /// <summary>Draw the bubble outline (the Designer's default) or a softer outline-free bubble.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool BubbleOutline { get; set; } = true;

    public event Action<Point>? MenuRequested;
    public event Action? Clicked;
    public event Action? Grabbed;
    public event Action? ThrownHard;
    public event Action? Shaken;
    /// <summary>Any click or drag on the pet.</summary>
    public event Action? Touched;
    public event Action? WokeUp;

    public bool IsAsleep => _mode == Mode.Sleep;
    public bool IsBusy => _mode is Mode.Held or Mode.Falling;
    public bool IsTalking => _bubble.IsShowing;
    public double Now => _clock.Elapsed.TotalSeconds;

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

    private double _nextDrawErrorLog, _nextHealthLog = 60, _nextWatchdog = 5;

    /// <summary>Set by the companion: false while the user or the fullscreen rule wants the ghost hidden.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<bool>? ShouldBeVisible { get; set; }

    /// <summary>
    /// Safety net, run from the ghost's own timer (which kept going in the v0.3.1 log): if the ghost
    /// should be visible but Windows says it isn't, show it again, whatever WinForms thinks.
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

    private double _nextKeepOnTop;

    /// <summary>Every 5 minutes: a one-line health check in the log, to catch leaks or a lost window.</summary>
    private void LogHealth(double now)
    {
        _nextHealthLog = now + 300;
        var (gdi, user) = Native.GuiObjects();
        bool onTop = (Native.GetWindowLong(Handle, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0;
        bool layered = (Native.GetWindowLong(Handle, Native.GWL_EXSTYLE) & Native.WS_EX_LAYERED) != 0;
        using var me = Process.GetCurrentProcess();
        long ws = me.WorkingSet64 >> 20, priv = me.PrivateMemorySize64 >> 20, heap = GC.GetTotalMemory(false) >> 20;
        Log.Write($"Health: up {now / 60:0} min, mode {_mode}, pos {(int)_x},{(int)_y}, visible {Visible}/{Native.IsWindowVisible(Handle)}, " +
                  $"topmost {onTop}, layered {layered}, GDI {gdi}, USER {user}, RAM working set {ws} MB, private {priv} MB, .NET heap {heap} MB");
        if (gdi > 3000) Log.Write("Warning: GDI object count is high, possible leak");
    }

    /// <summary>Forces the next frame to be pushed to the screen again.</summary>
    private void Redraw()
    {
        _lastBitmap = IntPtr.Zero;
        _lastX = _lastY = int.MinValue;
        if (Visible) Render();
    }

    /// <summary>If the ghost ended up outside every screen (monitor unplugged, resolution change), put it back.</summary>
    public void EnsureOnScreen()
    {
        if (_sprites == null || _mode == Mode.Held) return;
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
        _lastBitmap = IntPtr.Zero;
        Render();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) Redraw();
        else _bubble.Dismiss(Now);
    }

    private void LoadSprites(int dpi)
    {
        _sprites?.Dispose();
        _sprites = new SpriteSet(Math.Max(32, BaseSize * dpi / 96));
    }

    /// <summary>Puts the pet back near the bottom-right of the main screen.</summary>
    public void ResetPosition()
    {
        var wa = Screen.PrimaryScreen!.WorkingArea;
        int s = _sprites!.Size;
        _x = wa.Right - s * 2.5;
        _y = wa.Top + wa.Height * 0.3;
        _vx = _vy = 0;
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
        double headTop = _y + _sprites.Size * HeadTopRatio - 8 * scale;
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
            : (int)Math.Round(_y + _sprites.Size * HeadTopRatio - 8 * scale);

        // Keep the whole bubble inside the screen's working area.
        var wa = Screen.FromHandle(Handle).WorkingArea;
        var img = _bubble.ImageSize;
        float ax = _bubble.TailTip.X;
        cx = (int)Math.Clamp(cx, wa.Left + ax, Math.Max(wa.Left + ax, wa.Right - (img.Width - ax)));
        _bubble.Place(cx, tipY, now);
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

        var wa = Screen.FromPoint(new Point((int)_x + _sprites!.Size / 2, (int)_y + _sprites.Size / 2)).WorkingArea;
        double groundY = wa.Bottom - _sprites.Size * SpriteSet.BaselineRatio;

        if (_mode == Mode.Falling)
        {
            _vy += Gravity * dt;
            _x += _vx * dt;
            _y += _vy * dt;
            _vx *= Math.Pow(0.4, dt); // air drag

            double minX = wa.Left - _sprites.Size * 0.15, maxX = wa.Right - _sprites.Size * 0.85;
            if (_x < minX) { _x = minX; _vx = -_vx * 0.5; }
            if (_x > maxX) { _x = maxX; _vx = -_vx * 0.5; }
            if (_y < wa.Top) { _y = wa.Top; _vy = Math.Abs(_vy) * 0.3; }

            if (_y >= groundY)
            {
                bool hard = _vy > HardLanding;
                if (_vy > 400) _landUntil = now + 0.28;
                _y = groundY;
                _vx = _vy = 0;
                StartIdle(now);
                if (_shakenPending) { _shakenPending = false; Shaken?.Invoke(); }
                else if (hard) ThrownHard?.Invoke();
            }
        }
        else if (_mode is Mode.Idle or Mode.Walk or Mode.Sleep)
        {
            // Stay glued to the taskbar even if it moves or the resolution changes.
            if (Math.Abs(_y - groundY) > 1) { _mode = Mode.Falling; }
            else UpdateGrounded(now, dt, wa);
        }

        if (now > _talkUntil) _reactFrame = null;
        Render();
        PlaceBubble(now);

        // Save CPU: tick fast only while something is moving.
        int wanted = _mode switch
        {
            Mode.Held or Mode.Falling => 16,
            _ when _bubble.Animating(now) => 16,
            Mode.Walk => 33,
            Mode.Sleep => 150,
            _ when now < _landUntil || now < _happyUntil => 16,
            _ when now < _talkUntil => 66,
            _ => 100,
        };
        if (_timer.Interval != wanted) _timer.Interval = wanted;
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
            if (WalkingEnabled && now > _modeUntil && now >= _happyUntil && now >= _talkUntil && now >= _wakeUntil)
            {
                _mode = Mode.Walk;
                if (_rng.NextDouble() < 0.5) _facingLeft = !_facingLeft;
                _modeUntil = now + 3 + _rng.NextDouble() * 6;
            }
        }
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
    public void Nap()
    {
        if (_mode is Mode.Held or Mode.Falling or Mode.Sleep) return;
        GoToSleep(Now, manual: true);
    }

    private string PickFrame(double now)
    {
        switch (_mode)
        {
            case Mode.Held: return "held_dragged";
            case Mode.Falling: return now < _happyUntil ? "happy_clicked" : "falling";
            case Mode.Sleep:
                double asleep = now - _sleepStart;
                if (asleep < DrowsyTime) return "drowsy";
                if (asleep < DrowsyTime + YawnTime) return "yawn";
                string s = (int)(now / 0.9) % 2 == 0 ? "sleeping_01" : "sleeping_02";
                return $"{s}+z{(int)(now / 0.5) % SpriteSet.ZzzPhases}";
            case Mode.Walk:
                // Prefer the right-facing walk art; it is mirrored for walking left.
                int f = (int)(now * 6) % 4 + 1;
                return _sprites!.Has($"walkR_0{f}") ? $"walkR_0{f}" : $"walk_0{f}";
        }
        if (_reactFrame != null && now < _reactUntil) return _reactFrame;
        if (now < _landUntil) return "landing_squash";
        if (now < _wakeUntil) return "wake_up";
        if (now < _happyUntil) return "happy_clicked";
        if (now < _talkUntil && _talkMouth) return (int)(now * 6) % 2 == 0 ? "talking_01" : "talking_02";

        if (now > _nextBlink)
        {
            _blinkUntil = now + 0.16;
            _nextBlink = now + 2.5 + _rng.NextDouble() * 3;
        }
        if (now < _blinkUntil) return "blink";
        return ((int)(now / 0.6) % 2 == 0) ? "idle_01_up" : "idle_02_down";
    }

    private void Render()
    {
        if (_sprites == null || !IsHandleCreated) return;
        bool mirrored = _facingLeft && (_mode is Mode.Walk or Mode.Falling);
        IntPtr bmp = _sprites.Get(PickFrame(Now), mirrored);
        int x = (int)Math.Round(_x), y = (int)Math.Round(_y);
        if (bmp == _lastBitmap && x == _lastX && y == _lastY) return;

        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr old = Native.SelectObject(memDc, bmp);
        try
        {
            var size = new Native.SIZE(_sprites.Size, _sprites.Size);
            var src = new Native.POINT(0, 0);
            var dst = new Native.POINT(x, y);
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };
            if (!Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA))
            {
                // Drawing failed: report it (at most once a minute) and try again on the next tick.
                int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (Now >= _nextDrawErrorLog)
                {
                    _nextDrawErrorLog = Now + 60;
                    var (gdi, user) = Native.GuiObjects();
                    Log.Write($"Drawing the ghost failed (Win32 error {err}, GDI {gdi}, USER {user}, screenDc {screenDc}, memDc {memDc})");
                }
                return;
            }
        }
        finally
        {
            Native.SelectObject(memDc, old);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
        _lastBitmap = bmp;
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
        if (!_pressed) return;
        var p = Cursor.Position;
        if (!_dragging && Math.Abs(p.X - _pressScreen.X) + Math.Abs(p.Y - _pressScreen.Y) > DragThreshold)
        {
            _dragging = true;
            _mode = Mode.Held;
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
            _mode = Mode.Falling;
            _shakenPending = _wasShaken;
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
        else
        {
            // Plain click: a happy little hop, then a line.
            _happyUntil = now + 0.8;
            if (_mode is Mode.Idle or Mode.Walk) { _vy = -520; _mode = Mode.Falling; }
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
        }
        base.Dispose(disposing);
    }
}
