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
/// hop_to_bed, sleep, and the random actions wave, thinking, surprised, idle_phone, idle_eat1.
/// </summary>
internal sealed class FigureWindow : Form
{
    private enum Mode { Idle, TurnOut, Walk, TurnBack, Action, Held, Falling, ToBed, Sleep }

    private const int BaseSize = 140;          // a 256 cell at 100% scaling, the same scale as the ghost
    private const double Gravity = 2600, WalkSpeed = 55, DragThreshold = 4;
    private static readonly string[] Actions = { "wave", "thinking", "surprised", "idle_phone", "idle_eat1" };

    private readonly Skin _skin;
    private SpriteSet? _sprites;
    private Canvas? _canvas;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _rng = new();

    private Mode _mode = Mode.Falling;
    private double _x, _y, _vy, _lastTick;   // _x/_y = top-left of the cell on screen
    private bool _walkRight;                 // walking (and turning) to the right = mirrored art
    private string _anim = "idle";
    private double _animStart, _modeUntil = 4, _nextAction = 20;
    private bool _animOnce;                  // play once, then OnAnimDone
    private (string? frame, bool mirror) _lastKey;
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

    public FigureWindow(Skin skin)
    {
        _skin = skin;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "MaiFigure " + skin.Name;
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

    private void LoadSprites(int dpi)
    {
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
        _vy = 0;
        Go(Mode.Falling, "idle", Now);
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

    private void Go(Mode mode, string anim, double now, bool once = false)
    {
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

        switch (_mode)
        {
            case Mode.Falling:
                _vy += Gravity * dt;
                _y += _vy * dt;
                if (_y >= groundY) { _y = groundY; _vy = 0; StartIdle(now); }
                break;
            case Mode.Held:
                break;
            case Mode.Idle:
                if (idleFor >= SleepAfter) { Go(Mode.ToBed, "hop_to_bed", now, once: true); break; }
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
            case Mode.ToBed:
                if (idleFor < 1) { StartIdle(now); break; }
                if (done || !Has("hop_to_bed")) Go(Mode.Sleep, "sleep", now);
                break;
            case Mode.Sleep:
                if (idleFor < 1) StartIdle(now);
                break;
        }

        if (now >= _nextTop) { _nextTop = now + 5; KeepOnTop(); }
        if (ShouldShow != null && Visible != ShouldShow()) { if (ShouldShow()) { Show(); KeepOnTop(); } else Hide(); }
        if (Visible) Render(now);
        // Calm modes don't need 60 redraws a second: the frame times are 50 ms and up.
        _timer.Interval = _mode is Mode.Falling or Mode.Held or Mode.Walk ? 16 : 33;
    }

    /// <summary>Follows the ghost: shown when the ghost is shown (hide, fullscreen).</summary>
    public Func<bool>? ShouldShow { get; set; }

    private void StartIdle(double now)
    {
        Go(Mode.Idle, "idle", now);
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

    private bool Mirrored => _walkRight && _mode is Mode.TurnOut or Mode.Walk or Mode.TurnBack;

    // ---------- drawing ----------

    private void Redraw() { _lastKey = default; _lastX = _lastY = int.MinValue; if (Visible) Render(Now); }

    private void Render(double now)
    {
        if (_sprites == null || _canvas == null) return;
        string frame = Frame(now, out _);
        var key = (frame, Mirrored);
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
                g.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height);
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
            Go(Mode.Held, "drag", Now);
        }
        if (_dragging) { _x = p.X - _grabDx; _y = p.Y - _grabDy; Render(Now); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { MenuRequested?.Invoke(Cursor.Position); return; }
        if (e.Button != MouseButtons.Left || !_pressed) return;
        _pressed = false;
        double now = Now;
        if (_dragging) { _vy = 0; Go(Mode.Falling, "drag", now); }
        else if (_mode is Mode.Sleep or Mode.ToBed) StartIdle(now);
        else if (_mode is not Mode.Falling) { Go(Mode.Action, "happy_clicked", now, once: true); _modeUntil = now + 3; }
        _dragging = false;
    }

    public event Action<Point>? MenuRequested;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _sprites?.Dispose();
            _canvas?.Dispose();
        }
        base.Dispose(disposing);
    }
}
