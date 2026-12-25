using System.Diagnostics;
using System.Windows.Threading;
using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>
/// 长按 Ctrl+Shift。Windows 的全局快捷键必须带一个普通键，单按修饰键注册不了，
/// 所以每 0.1 秒看一眼这两个键（按住时看得更勤，免得漏掉中途按的别的键）。
/// </summary>
internal sealed class CtrlShiftHold
{
    private static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(100), Fast = TimeSpan.FromMilliseconds(30);
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Input) { Interval = Slow };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Action _held, _takenBack;
    private HoldDetector _detector = new(TimeSpan.FromSeconds(1));
    private bool _wasDown;

    /// <param name="takenBack">长按之后没松手，又按了别的键：要把刚才做的恢复原样。</param>
    public CtrlShiftHold(Action held, Action takenBack)
    {
        _held = held;
        _takenBack = takenBack;
        _timer.Tick += (_, _) => Look();
    }

    /// <summary>要按多久；null = 不用长按。</summary>
    public void Set(TimeSpan? hold)
    {
        _timer.Stop();
        _wasDown = false;
        if (hold is not { } h || Win32WindowHost.TestQuiet) return; // 后台测试时不看用户的键盘
        _detector = new HoldDetector(h);
        _timer.Interval = Slow;
        _timer.Start();
    }

    private void Look()
    {
        bool down = KeyState.CtrlShiftDown();
        bool other = down && KeyState.OtherKeyDown(sinceLast: _wasDown);
        if (down != _wasDown) _timer.Interval = down ? Fast : Slow;
        _wasDown = down;
        switch (_detector.Update(_clock.Elapsed, down, other))
        {
            case HoldEvent.Held: _held(); break;
            case HoldEvent.TakenBack: _takenBack(); break;
        }
    }
}
