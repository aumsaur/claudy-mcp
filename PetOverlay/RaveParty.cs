using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Media.Imaging;

namespace PetOverlay;

// Everything at a rave except the pet: the small crabs, the beat, and the one clock
// they all dance to. MainWindow moves the pet, reads Beat to dance it in step, and
// says when to start and stop.
//
// The crabs scuttle in, wait for StartDancing, dance the track out, then scuttle off.
internal sealed class RaveParty
{
    // Both fixed by the assets: beat.wav is 16 beats at 125 BPM (art/ravebeat.js),
    // and the dance is 8 frames over two beats (art/crab.px.js).
    private const double BeatMs = 480;
    private const int FramesPerBeat = 4;
    private const int DanceFrames = 8;

    private const int DanceBeats = 32; // the track twice over, about 15 seconds

    // The line-up, measured out from the pet's middle.
    private const double FirstOffset = 108;
    private const double OffsetStep = 58;
    private const double Sway = 10;
    private const double Hop = 10;

    // Room the full line-up needs on each side of the pet's middle.
    public const double HalfWidth = FirstOffset + (2 * OffsetStep) + (RaveCrowd.CrabSize / 2) + Sway;

    private const double ScuttleMs = 900;
    private const double ScuttleDistance = 320;
    private const double StaggerMs = 70;

    private static readonly string[] Colours = { "yellow", "blue", "orange", "purple", "green", "red" };
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "Assets", "rave");

    // A dancer that isn't the pet, doubling as the menu icon.
    public static string IconPath => Path.Combine(Dir, "mini_orange_0.png");

    private enum Phase { Arriving, Dancing, Leaving, Over }

    private readonly List<(BitmapImage[] Frames, double X, double Floor, int Side)> _crew = new();
    private readonly RaveCrowd _crowd;
    private readonly Stopwatch _clock = Stopwatch.StartNew(); // time in the current phase
    private Phase _phase = Phase.Arriving;
    private SoundPlayer? _music;

    public RaveParty(double petCenterX, double floor, Rect screen)
    {
        var slot = 0;
        foreach (var offset in LineUp(petCenterX, screen))
        {
            var frames = Enumerable.Range(0, DanceFrames)
                .Select(i => MainWindow.LoadBitmap(Path.Combine(Dir, $"mini_{Colours[slot]}_{i}.png")))
                .ToArray();
            // Every other pair stands a little further back.
            var depth = slot / 2 % 2 == 0 ? 6 : -8;
            _crew.Add((frames, petCenterX + offset, floor + depth, Math.Sign(offset)));
            slot++;
        }

        // Everywhere they go, cut off at the screen's edge: they come from off it, not
        // from the next monitor.
        var left = petCenterX - HalfWidth - ScuttleDistance;
        var right = petCenterX + HalfWidth + ScuttleDistance;
        foreach (var crab in _crew)
        {
            left = Math.Min(left, crab.X - ScuttleDistance);
            right = Math.Max(right, crab.X + ScuttleDistance);
        }
        left = Math.Max(left, screen.Left);
        right = Math.Min(right, screen.Right);
        _crowd = new RaveCrowd(new Rect(left, floor - 84, right - left, 96), _crew.Count);

        Tick(); // everyone in place before it shows
        _crowd.Show();
    }

    public bool IsDancing => _phase == Phase.Dancing;
    public bool IsLeaving => _phase is Phase.Leaving or Phase.Over;
    public bool IsOver => _phase == Phase.Over;
    public bool CrewReady => _clock.Elapsed.TotalMilliseconds >= ScuttleMs + (StaggerMs * _crew.Count);

    // Beats since the dancing started, and the pose that goes with it. Read off the
    // clock once a tick, not by each dancer: a frame change landing between two of them
    // would put them out of step.
    public double Beat { get; private set; }
    public int Frame => (int)(Beat * FramesPerBeat) % DanceFrames;

    // Right on one beat and left on the next (1 to -1), and off the floor in between
    // (0 to 1). The pet uses these too, which is what keeps everyone together.
    public double SwayNow => Math.Cos(Beat * Math.PI);
    public double HopNow => Math.Abs(Math.Sin(Beat * Math.PI));

    // Nearest places first, taking turns left and right. A place off the edge of the
    // screen goes to the next one along on the other side instead.
    private static IEnumerable<double> LineUp(double petCenterX, Rect screen)
    {
        const double reach = (RaveCrowd.CrabSize / 2) + Sway;
        var placed = 0;
        for (var step = 0; step < Colours.Length; step++)
        {
            foreach (var side in new[] { -1, 1 })
            {
                var offset = side * (FirstOffset + (step * OffsetStep));
                var x = petCenterX + offset;
                if (x - reach < screen.Left || x + reach > screen.Right) continue;
                yield return offset;
                if (++placed == Colours.Length) yield break;
            }
        }
    }

    public void StartDancing()
    {
        try
        {
            _music = new SoundPlayer(Path.Combine(Dir, "beat.wav"));
            _music.PlayLooping();
        }
        catch (Exception)
        {
            _music = null; // a silent rave beats no rave
        }
        Enter(Phase.Dancing);
    }

    public void Leave()
    {
        if (IsLeaving) return;
        StopMusic();
        Enter(Phase.Leaving);
    }

    // Everyone gone, right now.
    public void Close()
    {
        StopMusic();
        _crowd.Close();
        _crew.Clear();
        _phase = Phase.Over;
    }

    public void Tick()
    {
        if (_phase == Phase.Dancing)
        {
            Beat = _clock.Elapsed.TotalMilliseconds / BeatMs;
            if (Beat >= DanceBeats) Leave();
        }

        var ms = _clock.Elapsed.TotalMilliseconds;
        for (var i = 0; i < _crew.Count; i++)
        {
            var (frames, x, floor, side) = _crew[i];
            if (_phase == Phase.Dancing)
            {
                _crowd.Pose(i, frames[Frame], x + (Sway * SwayNow), floor - (Hop * HopNow), 1);
                continue;
            }

            // The dance frames at double time make a good scuttle.
            var t = Math.Clamp((ms - (StaggerMs * i)) / ScuttleMs, 0, 1);
            var away = _phase == Phase.Arriving ? (1 - t) * (1 - t) : t * t;
            var moving = t is > 0 and < 1;
            _crowd.Pose(i, frames[moving ? (int)(ms / 60) % DanceFrames : 0], x + (side * ScuttleDistance * away), floor, Math.Min(1, (1 - away) * 3));
        }

        if (_phase == Phase.Leaving && CrewReady) Close();
    }

    private void Enter(Phase phase)
    {
        _phase = phase;
        _clock.Restart();
    }

    private void StopMusic()
    {
        _music?.Stop();
        _music?.Dispose();
        _music = null;
    }
}
