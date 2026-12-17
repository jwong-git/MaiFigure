using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MaiFigure;

/// <summary>
/// The pet itself: a borderless, always-on-top layered window drawn with per-pixel alpha.
/// Fully transparent pixels let clicks fall through to whatever is behind the pet.
/// </summary>
internal sealed class PetWindow : Form
{
    private enum Mode { Idle, Walk, Sleep, Held, Falling }

    private const int BaseSize = 140;          // pet size in pixels at 100% scaling
    private const double Gravity = 2600;       // px/s²
    private const double DragThreshold = 4;    // px before a press counts as a drag
    private const double WalkSpeed = 70;       // px/s at 100% scaling
    private const double SleepAfter = 120;     // seconds without keyboard/mouse input before napping

    private SpriteSet? _sprites;
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _rng = new();

    private Mode _mode = Mode.Falling;
    private double _x, _y, _vx, _vy;
    private double _lastTick;
    private bool _facingLeft;

    // Timed overlays and behaviour timers (seconds on _clock)
    private double _happyUntil, _landUntil, _blinkUntil, _nextBlink = 3;
    private double _chatterUntil, _nextChatter = 20;
    private double _modeUntil = 5;   // when the current idle/walk spell ends
    private bool _manualNap;         // napping from the menu: only a click wakes it
    private double _sleepStart, _wakeUntil;
    private const double DrowsyTime = 1.6, YawnTime = 1.0, WakeTime = 0.7;

    /// <summary>When off, the pet stays put instead of wandering.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool WalkingEnabled { get; set; } = true;

    // Drag tracking
    private Point _pressScreen;
    private double _grabDx, _grabDy;
    private bool _pressed, _dragging;
    private readonly Queue<(double t, double x, double y)> _dragTrail = new();

    // What was last drawn, so we only call UpdateLayeredWindow when something changed
    private IntPtr _lastBitmap;
    private int _lastX = int.MinValue, _lastY = int.MinValue;

    /// <summary>Raised when the user right-clicks the pet.</summary>
    public event Action<Point>? MenuRequested;

    public PetWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "MaiFigure";
        _timer.Tick += (_, _) => Tick();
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

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        LoadSprites(DeviceDpi);
        ResetPosition();
        _lastTick = _clock.Elapsed.TotalSeconds;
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
        if (Visible) { _lastBitmap = IntPtr.Zero; Render(); }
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
        Render();
    }

    // ---------- main loop ----------

    private void Tick()
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Min(0.05, now - _lastTick);
        _lastTick = now;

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
                if (_vy > 400) _landUntil = now + 0.28;
                _y = groundY;
                _vx = _vy = 0;
                StartIdle(now);
            }
        }
        else if (_mode is Mode.Idle or Mode.Walk or Mode.Sleep)
        {
            // Stay glued to the taskbar even if it moves or the resolution changes.
            if (Math.Abs(_y - groundY) > 1) { _mode = Mode.Falling; }
            else UpdateGrounded(now, dt, wa);
        }

        Render();

        // Save CPU: tick fast only while something is moving.
        int wanted = _mode switch
        {
            Mode.Held or Mode.Falling => 16,
            Mode.Walk => 33,
            Mode.Sleep => 150,
            _ => (now < _landUntil || now < _happyUntil) ? 16 : 100,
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
            if (!_manualNap && userIdle < 1) WakeUp(now);
            return;
        }

        if (userIdle > SleepAfter && now >= _landUntil && now >= _happyUntil && now >= _wakeUntil)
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
            if (WalkingEnabled && now > _modeUntil && now >= _happyUntil && now >= _chatterUntil && now >= _wakeUntil)
            {
                _mode = Mode.Walk;
                if (_rng.NextDouble() < 0.5) _facingLeft = !_facingLeft;
                _modeUntil = now + 3 + _rng.NextDouble() * 6;
            }
            else if (now > _nextChatter)
            {
                // Hums to itself now and then (speech bubbles arrive in v0.3).
                _chatterUntil = now + 1.2;
                _nextChatter = now + 15 + _rng.NextDouble() * 25;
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
        GoToSleep(_clock.Elapsed.TotalSeconds, manual: true);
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
                // Prefer dedicated right-facing walk art when the Designer adds it; mirror it for walking left.
                int f = (int)(now * 6) % 4 + 1;
                return _sprites!.Has($"walkR_0{f}") ? $"walkR_0{f}" : $"walk_0{f}";
        }
        if (now < _landUntil) return "landing_squash";
        if (now < _wakeUntil) return "wake_up";
        if (now < _happyUntil) return "happy_clicked";
        if (now < _chatterUntil) return (int)(now * 6) % 2 == 0 ? "talking_01" : "talking_02";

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
        IntPtr bmp = _sprites.Get(PickFrame(_clock.Elapsed.TotalSeconds), mirrored);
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
            Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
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
            _timer.Interval = 16;
        }
        if (_dragging)
        {
            _x = p.X - _grabDx;
            _y = p.Y - _grabDy;
            _dragTrail.Enqueue((_clock.Elapsed.TotalSeconds, _x, _y));
            while (_dragTrail.Count > 6) _dragTrail.Dequeue();
            Render();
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
        double now = _clock.Elapsed.TotalSeconds;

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
        }
        else
        {
            // Plain click: wake up, or a happy little hop.
            if (_mode == Mode.Sleep) WakeUp(now);
            else
            {
                _happyUntil = now + 0.8;
                if (_mode is Mode.Idle or Mode.Walk) { _vy = -520; _mode = Mode.Falling; }
            }
        }
        _dragging = false;
        _timer.Interval = 16;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _sprites?.Dispose();
        }
        base.Dispose(disposing);
    }
}
