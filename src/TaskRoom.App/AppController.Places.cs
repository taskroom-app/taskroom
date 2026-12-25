using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>显示器拔插以后，窗口回到原来的位置。</summary>
internal sealed partial class AppController
{
    private sealed class PlaceHost : IPlaceHost
    {
        /// <summary>仅供测试：这个文件里的字当作显示器摆法的一部分，改它 = 拔插了显示器。</summary>
        private static readonly string? TestFile = Environment.GetEnvironmentVariable("TASKROOM_TEST_DISPLAYS");

        public string Arrangement()
        {
            string real = WindowPlaces.Arrangement();
            return TestFile is null || !File.Exists(TestFile) ? real : real + File.ReadAllText(TestFile);
        }

        public IReadOnlyList<WindowPlace> Read() => WindowPlaces.Read(TestFile is null ? null : h => Win32WindowHost.Allowed(WindowApi.Snapshot(h)))
            .Select(s => new WindowPlace(KeyOf(s), s.ShowCmd switch { 2 => PlaceState.Minimized, 3 => PlaceState.Maximized, _ => PlaceState.Normal }, From(s.Now), From(s.Restored)))
            .ToList();

        public bool Put(WindowPlace place, WindowPlace now) => WindowPlaces.Put(
            new WindowSpot((IntPtr)place.Key.Hwnd, new ProcessIdentity(place.Key.Pid, place.Key.ProcessStartTime), Command(place.State), To(place.Now), To(place.Restored)), Command(now.State));

        private static WindowKey KeyOf(WindowSpot s) => new((long)s.Handle, s.Process.Pid, s.Process.StartTime);
        private static Place From(WindowRect r) => new(r.Left, r.Top, r.Right, r.Bottom);
        private static WindowRect To(Place p) => new(p.Left, p.Top, p.Right, p.Bottom);
        private static int Command(PlaceState s) => s switch { PlaceState.Minimized => 2, PlaceState.Maximized => 3, _ => 1 };
    }

    private PlaceKeeper _places = new(new PlaceHost());
    private readonly Lock _placesGate = new();
    private int _placesQueued;

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        if (!_settings.RestorePlaces) return;
        Task.Run(() =>
        {
            lock (_placesGate) _places.Changed();
            _log.Write($"displays: changed, now {WindowPlaces.Arrangement()}");
            LookAtPlaces(TimeSpan.FromMilliseconds(500));
        });
    }

    private void OnUserPlaced() => Task.Run(() =>
    {
        lock (_placesGate) _places.UserMoved();
        LookAtPlaces(TimeSpan.FromMilliseconds(500));
    });

    /// <summary>过一会儿在后台看一眼窗口的位置。已经排着一次时不再加。</summary>
    private void LookAtPlaces(TimeSpan wait)
    {
        if (!_settings.RestorePlaces) // 关掉了：以前记的也忘掉，再打开时从头记
        {
            lock (_placesGate) _places = new PlaceKeeper(new PlaceHost());
            return;
        }
        if (_exiting || Interlocked.Exchange(ref _placesQueued, 1) == 1) return;
        Task.Run(async () =>
        {
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            Volatile.Write(ref _placesQueued, 0);
            if (_exiting) return;
            int moved;
            bool busy;
            lock (_placesGate)
            {
                moved = _places.Look();
                busy = _places.Busy;
            }
            if (moved > 0)
            {
                _log.Write($"displays: {moved} windows put back");
                _ = _ui.BeginInvoke(() => _toast.Show(T("窗口回到了原位"), F($"显示器变了，{moved} 个窗口放回了原来的位置。"), seconds: 3));
            }
            if (busy) LookAtPlaces(TimeSpan.FromMilliseconds(500));
        });
    }
}
