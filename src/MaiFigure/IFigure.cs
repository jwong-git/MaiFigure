using System.Drawing;

namespace MaiFigure;

/// <summary>
/// The character on screen, whichever it is (the ghost's PetWindow, or a FigureWindow such as Yukino).
/// Only one is on screen at a time (Jerry, 2026-12-24); the companion talks, reminds and hides through this.
/// </summary>
internal interface IFigure
{
    bool Visible { get; }
    void Show();
    void Hide();
    bool IsHandleCreated { get; }
    IntPtr Handle { get; }
    double Now { get; }
    bool IsBusy { get; }
    bool IsTalking { get; }
    bool IsAsleep { get; }
    bool BubbleOutline { get; set; }
    Func<bool>? ShouldBeVisible { get; set; }
    void Say(string text, BubbleKind kind = BubbleKind.Say, string? frame = null);
    void Nap();
    /// <summary>Plays a random idle animation now (tray "Do something"), even with random actions off.</summary>
    void DoSomething();
    /// <summary>Typing bounce: one key-down (counted only, never which key).</summary>
    void TypingPulse();
    void ResetPosition();
    long FrameCacheBytes { get; }
    /// <summary>Off screen for a while: stop ticking and give the frames' memory back.</summary>
    void Suspend();
    void Resume();

    event Action? Clicked;
    event Action? Grabbed;
    event Action? Touched;
    event Action? WokeUp;
    event Action<Point>? MenuRequested;
}
