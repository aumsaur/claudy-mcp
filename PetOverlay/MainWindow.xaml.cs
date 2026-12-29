using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Point = System.Windows.Point;

namespace PetOverlay;

public enum PetMode
{
    Idle,
    FollowingCursor,
    Playing,
    Catching,
    Eating,
    ReturningHome,
    Socializing,
    Wandering,
    Summoned, // walking to the middle of the screen after a summon
    Raving, // from walking to the dance floor until the dance ends
}

public partial class MainWindow : Window
{
    // Mood is optional (null = just show the bubble, no expression sprite change) -
    // only some moods map cleanly onto a "happy"/"scared" bucket right now.
    private static readonly (string Text, string? Mood)[] Moods =
    {
        ("Just vibing 😊", "happy"),
        ("Kinda sleepy... 😴", null),
        ("Bored, entertain me? 🥱", null),
        ("Feeling bouncy today! 🤩", "happy"),
        ("*stares at the cursor* 👀", null),
        ("Snack time? 🍪", "happy"),
        ("Booping around ✨", "happy"),
    };

    private static readonly (string Label, string Emoji)[] Toys =
    {
        ("Ball", "🎾"),
        ("Yarn", "🧶"),
        ("Wand", "✨"),
    };

    private readonly DispatcherTimer _tickTimer;
    private readonly PipeServer _pipeServer;
    private SkinDef _baseSkin = null!; // set in LoadSprites(), before which ApplySprite() no-ops
    private SkinDef _currentSkin = null!;
    private readonly Dictionary<string, SkinDef> _skins = new(StringComparer.OrdinalIgnoreCase); // "Base" + anything found under skins/
    private readonly string? _savedSkinName; // this folder's last pick, applied once LoadSprites() has the skins

    // Patting: non-null _patHand means one is under way, and the pet holds still.
    private readonly List<(DateTime Time, double X)> _patSamples = new();
    private readonly DispatcherTimer _patTimer;
    private PatHand? _patHand;
    private int _patBeat;
    private double _patHeadTop; // both measured off the sprite, in PetImage units
    private double _patFoot;
    private Point _patCursor;
    private DateTime _patUntil = DateTime.MinValue;

    // Rave: outlives PetMode.Raving by the second or so the small crabs take to leave.
    private RaveParty? _rave;
    private Point _raveSpot;

    private readonly Random _rng = new();

    // Expression overlay on top of the plain directional sprite: talking (driven
    // directly by whether a real PromptWindow is open) always wins, then a timed
    // mood expression, then the normal facing sprite.
    private string? _expressionMood;
    private DateTime _expressionUntil = DateTime.MinValue;
    private int _talkFrameIndex;
    private DateTime _nextTalkFrameFlip = DateTime.MinValue;
    private int _walkFrameIndex;
    private DateTime _nextWalkFrameFlip = DateTime.MinValue;
    private DateTime _lastStepAt = DateTime.MinValue;

    private const double TickSeconds = 0.04;

    private Forms.NotifyIcon? _trayIcon;
    private Window? _activeBubble;
    private ToyMarker? _toyMarker;
    private Point _toyPos;

    private ToyMarker? _ballMarker;
    private Vector _ballVelocity;

    private ToyMarker? _foodMarker;
    private Point _foodPos;
    private bool _reachedFood;
    private DateTime _eatingUntil = DateTime.MinValue;

    private PlacementOverlay? _placementOverlay;

    // Fence: a rectangle the user drew that the pet stays inside. The window is
    // the source of truth for "fenced or not"; _fenceCramped picks the sulky lines.
    private FenceWindow? _fenceWindow;
    private FenceDrawOverlay? _fenceDrawOverlay;
    private bool _fenceCramped;
    private bool _dragging;

    // Summon: a pet launched by one starts mid-screen instead of in its corner,
    // and one already running walks to _summonTarget before calling out.
    private readonly bool _startSummoned;
    private Point _summonTarget;

    private string _displayName;
    private readonly string _defaultName;
    private RenameWindow? _renameWindow;
    private PulseHud? _pulseHud;
    private readonly int _parentPid;
    private readonly string _sessionCwd;
    private DateTime _nextParentCheck = DateTime.MinValue;
    private Nameplate? _nameplate;
    private List<PetRegistry.SiblingInfo> _siblingPositions = new();
    private DateTime _nextRegistryPublish = DateTime.MinValue;
    private DateTime _nextRegistryRead = DateTime.MinValue;

    private enum SocialKind { HangOut, Prank, Poke }
    private SocialKind _socialKind;
    private int _socialTargetPid;
    private string _socialTargetName = "";
    private bool _socialGreeted;
    private DateTime _nextSocialCheck = DateTime.MinValue;

    private PetMode _mode = PetMode.Idle;
    private DateTime _sessionUntil = DateTime.MinValue;
    private DateTime _nextToyMove = DateTime.MinValue;
    private DateTime _nextWanderCheck = DateTime.MinValue;
    private DateTime _nextMoodCheck = DateTime.MinValue;
    private DateTime _alertUntil = DateTime.MinValue;

    private Point _restPosition;
    private Point _wanderTarget;
    private string _facing = "south";
    private double _phase;

    public MainWindow(string pipeName, string displayName, int parentPid, string sessionCwd, bool startSummoned = false)
    {
        InitializeComponent();

        _defaultName = displayName;
        // Before CreateTrayIcon/the nameplate read it: a name the user set by hand in
        // an earlier session for this same folder wins over the folder-derived default,
        // and so does the skin they last picked there.
        var prefs = PetPrefs.Load(sessionCwd);
        _displayName = prefs.Name ?? displayName;
        _savedSkinName = prefs.Skin;
        _parentPid = parentPid;
        _sessionCwd = sessionCwd;
        _startSummoned = startSummoned;

        Loaded += (_, _) =>
        {
            PositionBottomRight();
            // Home stays the corner slot either way; a summoned pet just starts
            // out in the middle and drifts back there after its next outing.
            _restPosition = new Point(Left, Top);
            if (_startSummoned)
            {
                var center = GetScreenCenterPosition();
                Left = center.X;
                Top = center.Y;
            }
            LoadSprites();
            _nameplate = new Nameplate(_displayName, GetNameplateAnchorPoint());
            _nameplate.Show();
            _nextWanderCheck = DateTime.UtcNow.AddSeconds(_rng.Next(8, 16));
            _nextMoodCheck = DateTime.UtcNow.AddSeconds(_rng.Next(30, 60));
        };

        // DragMove is modal until release; the flag keeps the fence from
        // tugging the pet back mid-drag (it walks back in once let go).
        MouseLeftButtonDown += (_, _) =>
        {
            CancelRave();
            _dragging = true;
            try { DragMove(); }
            finally { _dragging = false; }
        };
        MouseRightButtonUp += (_, _) => ShowRadialMenu();
        PreviewMouseMove += OnPetMouseMove;

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _tickTimer.Tick += (_, _) => Tick();
        _tickTimer.Start();

        _patTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _patTimer.Tick += (_, _) => TickPat();

        CreateTrayIcon();

        _pipeServer = new PipeServer(pipeName, HandlePipeRequestAsync);
        _pipeServer.Start();

        Closed += (_, _) =>
        {
            _pipeServer.Stop();
            _trayIcon?.Dispose();
            _patTimer.Stop();
            _patHand?.Close();
            _rave?.Close();
            _toyMarker?.Close();
            _ballMarker?.Close();
            _foodMarker?.Close();
            _placementOverlay?.Close();
            _fenceDrawOverlay?.Close();
            _fenceWindow?.Close();
            _renameWindow?.Close();
            _pulseHud?.Close();
            _nameplate?.Close();
            PetRegistry.Unpublish();
        };
    }

    // ---- setup ----

    private void PositionBottomRight()
    {
        // SystemParameters.WorkArea, not Forms.Screen.WorkingArea: the latter is in
        // physical pixels, which on a scaled display lands every window far past the
        // corner and off-screen. WPF's Left/Top/Width are device-independent units.
        var working = SystemParameters.WorkArea;

        // Fan concurrent instances out diagonally from the corner instead of stacking
        // them on top of each other. Ranked by process start order (not a raw "how many
        // others are running right now" count) so two pets launched back-to-back don't
        // both see "1 other instance" and land on the identical offset.
        var slot = GetInstanceSlot();
        const double stagger = 130;
        double offsetX = (slot % 5) * stagger;
        double offsetY = (slot / 5) * stagger;

        Left = working.Right - Width - 24 - offsetX;
        Top = working.Bottom - Height - 24 - offsetY;
    }

    private static int GetInstanceSlot()
    {
        try
        {
            var current = System.Diagnostics.Process.GetCurrentProcess();
            var all = System.Diagnostics.Process.GetProcessesByName(current.ProcessName);

            var ranked = new List<(int Id, DateTime Start)>();
            foreach (var p in all)
            {
                DateTime start;
                try { start = p.StartTime; } catch { start = DateTime.MaxValue; }
                ranked.Add((p.Id, start));
            }
            ranked.Sort((a, b) =>
            {
                var cmp = a.Start.CompareTo(b.Start);
                return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
            });

            return Math.Max(0, ranked.FindIndex(p => p.Id == current.Id));
        }
        catch
        {
            return 0;
        }
    }

    private void LoadSprites()
    {
        // Every skin, including the default look, lives under Assets/claudy/skins/
        // with the identical layout (south/east/west/north required, mood_*/talk_*
        // optional) - no special-casing a "base" skin against everything else, the
        // only asymmetry is which folder name maps to the display name "Base" and
        // becomes _baseSkin (the fallback source for other skins' missing mood/talk).
        var skinsRoot = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "claudy", "skins");
        foreach (var skinDir in System.IO.Directory.GetDirectories(skinsRoot))
        {
            var folderName = System.IO.Path.GetFileName(skinDir);
            if (!System.IO.File.Exists(System.IO.Path.Combine(skinDir, "south.png"))) continue; // not a real skin folder

            var isBase = folderName.Equals("base", StringComparison.OrdinalIgnoreCase);
            var skin = LoadSkin(isBase ? "Base" : folderName, skinDir);
            _skins[skin.Name] = skin;
            if (isBase) _baseSkin = skin;
        }

        // A saved skin whose folder has since been removed or renamed just falls
        // back to the base look; the stale entry is overwritten on the next pick.
        _currentSkin = _savedSkinName is not null && _skins.TryGetValue(_savedSkinName, out var saved)
            ? saved
            : _baseSkin;
        PetImage.Source = _currentSkin.Sprites["south"];
    }

    // Loads one skin's sprites from a directory - every skin (the base look and
    // anything under skins/) goes through this exact same loader, no special-casing.
    private static SkinDef LoadSkin(string name, string dir)
    {
        var sprites = new Dictionary<string, BitmapImage>();
        foreach (var direction in new[] { "south", "east", "west", "north" })
        {
            var path = System.IO.Path.Combine(dir, direction + ".png");
            if (System.IO.File.Exists(path)) sprites[direction] = LoadBitmap(path);
        }

        Dictionary<string, BitmapImage>? moodSprites = null;
        foreach (var mood in new[] { "happy", "scared" })
        {
            var path = System.IO.Path.Combine(dir, $"mood_{mood}.png");
            if (!System.IO.File.Exists(path)) continue;
            moodSprites ??= new Dictionary<string, BitmapImage>();
            moodSprites[mood] = LoadBitmap(path);
        }

        // Numbered sequence (talk_0.png, talk_1.png, ...) generated together as one
        // animation via PixelLab's animate-character, so the eyes/body stay identical
        // frame to frame and only the mouth moves.
        var talkFrames = LoadFrames(dir, "talk");

        // Per-direction numbered walk cycle (walk_south_0.png, walk_south_1.png, ...),
        // generated as one PixelLab template animation per direction so the gait stays
        // in phase.
        Dictionary<string, List<BitmapImage>>? walkFrames = null;
        foreach (var direction in new[] { "south", "east", "west", "north" })
        {
            var cycle = LoadFrames(dir, $"walk_{direction}");
            if (cycle is null) continue;
            walkFrames ??= new Dictionary<string, List<BitmapImage>>();
            walkFrames[direction] = cycle;
        }

        return new SkinDef
        {
            Name = name,
            Dir = dir,
            Sprites = sprites,
            MoodSprites = moodSprites,
            TalkFrames = talkFrames,
            WalkFrames = walkFrames,
            RaveFrames = LoadFrames(dir, "rave"),
        };
    }

    // <prefix>_0.png, <prefix>_1.png, ... stopping at the first missing number;
    // null when there are none.
    private static List<BitmapImage>? LoadFrames(string dir, string prefix)
    {
        List<BitmapImage>? frames = null;
        for (var i = 0; ; i++)
        {
            var path = System.IO.Path.Combine(dir, $"{prefix}_{i}.png");
            if (!System.IO.File.Exists(path)) return frames;
            frames ??= new List<BitmapImage>();
            frames.Add(LoadBitmap(path));
        }
    }

    internal static BitmapImage LoadBitmap(string path)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path, UriKind.Absolute);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    // ---- main loop ----

    private void Tick()
    {
        TickRaveCrew(); // first: it sets the beat the pet dances to below
        AnimateIdleBobAndSquish();
        _nameplate?.MoveTo(GetNameplateAnchorPoint());
        UpdatePetRegistry();
        CheckParentAlive();

        if (_activeBubble is PromptWindow) return; // freeze movement while a real question is pending
        if (_patHand != null) return; // and while being patted, or it would walk out from under the hand

        if (WalkBackIntoFence()) return;

        // Skip while actively socializing - the approach logic already stops at a
        // deliberate close distance, and separation would just fight it the whole way.
        // A raving pet holds its place too, or it would drift out of the line-up.
        if (_mode is not (PetMode.Socializing or PetMode.Raving)) ApplySeparation();

        CheckSocialInbox();

        switch (_mode)
        {
            case PetMode.FollowingCursor:
                if (DateTime.UtcNow >= _sessionUntil)
                {
                    _mode = PetMode.ReturningHome;
                }
                else
                {
                    var c = GetGlobalCursorPos();
                    // Stop as soon as it actually reaches the cursor instead of
                    // camping there for the rest of the session timer - if the
                    // cursor moves again before that, this recomputes next tick
                    // same as before.
                    StepToward(new Point(c.X - (Width / 2), c.Y - Height - 30), arrivalMode: PetMode.Idle);
                }
                break;

            case PetMode.Playing:
                if (DateTime.UtcNow >= _sessionUntil)
                {
                    EndPlay();
                    _mode = PetMode.ReturningHome;
                }
                else
                {
                    if (DateTime.UtcNow >= _nextToyMove)
                    {
                        MoveToyRandomly();
                        _nextToyMove = DateTime.UtcNow.AddSeconds(_rng.Next(1, 3));
                    }
                    StepToward(new Point(_toyPos.X - (Width / 2) + 12, _toyPos.Y - (Height / 2) + 12));
                }
                break;

            case PetMode.Catching:
                TickBallPhysics();
                break;

            case PetMode.Eating:
                TickEating();
                break;

            case PetMode.ReturningHome:
                StepToward(_restPosition, arrivalMode: PetMode.Idle);
                break;

            case PetMode.Socializing:
                TickSocial();
                break;

            case PetMode.Wandering:
                StepToward(_wanderTarget, arrivalMode: PetMode.Idle);
                break;

            case PetMode.Summoned:
                StepToward(_summonTarget, arrivalMode: PetMode.Idle, speed: 10);
                if (_mode == PetMode.Idle) CallOutToSummoner("I'm already here! 👋");
                break;

            case PetMode.Raving:
                TickRave();
                break;

            case PetMode.Idle:
                MaybeSpontaneousWander();
                MaybeShowMood();
                MaybeInitiateSocial();
                break;
        }
    }

    private string GetStatus() => _mode == PetMode.Idle && _activeBubble is not PromptWindow ? "idle" : "busy";

    private void UpdatePetRegistry()
    {
        var now = DateTime.UtcNow;
        if (now >= _nextRegistryPublish)
        {
            PetRegistry.Publish(new Point(Left + (Width / 2), Top + (Height / 2)), _displayName, GetStatus());
            _nextRegistryPublish = now.AddMilliseconds(250);
        }
        if (now >= _nextRegistryRead)
        {
            _siblingPositions = PetRegistry.ReadOthers();
            _nextRegistryRead = now.AddMilliseconds(300);
        }
    }

    // Node spawns the pet detached so it survives between individual ask_user
    // calls within a session - but that also means nothing kills it when the
    // whole Claude Code session ends normally (closing the terminal, etc.)
    // without going through the radial menu's Close item. Self-close instead of
    // lingering as an orphan once the parent process that launched us is gone.
    private void CheckParentAlive()
    {
        if (_parentPid <= 0) return; // launched without tracking (manual/legacy launch)

        var now = DateTime.UtcNow;
        if (now < _nextParentCheck) return;
        _nextParentCheck = now.AddSeconds(5);

        try
        {
            var proc = System.Diagnostics.Process.GetProcessById(_parentPid);
            // Also guard against the OS having recycled the pid onto an unrelated
            // process once the real parent (always "node") has exited.
            if (proc.HasExited || !string.Equals(proc.ProcessName, "node", StringComparison.OrdinalIgnoreCase))
            {
                System.Windows.Application.Current.Shutdown();
            }
        }
        catch (ArgumentException)
        {
            // no process with that id exists anymore
            System.Windows.Application.Current.Shutdown();
        }
    }

    // Gently steers this pet away from any sibling Claudy (a different process,
    // read from the shared position registry) that's crowding its space, so
    // multiple concurrent instances drift apart instead of sitting on top of
    // each other while wandering, following the cursor, etc.
    private void ApplySeparation()
    {
        if (_siblingPositions.Count == 0) return;

        var myCenter = new Point(Left + (Width / 2), Top + (Height / 2));
        double pushX = 0, pushY = 0;
        const double minDist = 150;

        foreach (var other in _siblingPositions)
        {
            double dx = myCenter.X - other.X;
            double dy = myCenter.Y - other.Y;
            double dist = Math.Sqrt((dx * dx) + (dy * dy));
            if (dist < 1)
            {
                dx = _rng.NextDouble() - 0.5;
                dy = _rng.NextDouble() - 0.5;
                dist = 1;
            }
            if (dist < minDist)
            {
                double strength = (minDist - dist) / minDist;
                pushX += (dx / dist) * strength;
                pushY += (dy / dist) * strength;
            }
        }

        if (pushX == 0 && pushY == 0) return;

        var bounds = GetMoveBounds();
        const double maxNudge = 3.0; // px/tick - gentle, doesn't fight normal movement
        Left = Math.Clamp(Left + (pushX * maxNudge), bounds.Left, bounds.Right);
        Top = Math.Clamp(Top + (pushY * maxNudge), bounds.Top, bounds.Bottom);
    }

    // ---- socializing (prank / hang out with other Claudy instances) ----

    private void MaybeInitiateSocial()
    {
        if (DateTime.UtcNow < _nextSocialCheck) return;
        if (_fenceWindow != null) return; // can't go visiting from inside a pen (siblings can still come to it)

        var candidates = new List<PetRegistry.SiblingInfo>();
        foreach (var s in _siblingPositions)
        {
            if (s.Status == "idle") candidates.Add(s);
        }

        if (candidates.Count == 0)
        {
            // No one to socialize with right now (or a freshly-launched sibling's
            // registry entry hasn't shown up yet) - retry soon instead of burning
            // the long cooldown on a check that never had a real chance.
            _nextSocialCheck = DateTime.UtcNow.AddSeconds(_rng.Next(5, 12));
            return;
        }

        _nextSocialCheck = DateTime.UtcNow.AddSeconds(_rng.Next(50, 110));
        if (_rng.NextDouble() > 0.4) return; // don't socialize every single eligible window

        var target = candidates[_rng.Next(candidates.Count)];
        _socialTargetPid = target.Pid;
        _socialTargetName = string.IsNullOrWhiteSpace(target.Name) ? "a friend" : target.Name;
        _socialKind = _rng.Next(3) switch
        {
            0 => SocialKind.Prank,
            1 => SocialKind.Poke,
            _ => SocialKind.HangOut,
        };
        _socialGreeted = false;
        _sessionUntil = DateTime.UtcNow.AddSeconds(_socialKind switch
        {
            SocialKind.HangOut => _rng.Next(15, 30),
            SocialKind.Poke => 4,
            _ => 6, // Prank
        });
        _mode = PetMode.Socializing;
    }

    private void TickSocial()
    {
        // Fenced in mid-approach: the clamped walk would never get close enough
        // to count as arrived, so drop the visit instead of pacing the fence forever.
        if (_fenceWindow != null)
        {
            _mode = PetMode.Idle;
            return;
        }

        PetRegistry.SiblingInfo? target = null;
        foreach (var s in _siblingPositions)
        {
            if (s.Pid == _socialTargetPid) { target = s; break; }
        }
        if (target is null)
        {
            // sibling closed / went out of view mid-approach - give up gracefully
            _mode = PetMode.ReturningHome;
            return;
        }

        const double approachDist = 120;
        var myCenter = new Point(Left + (Width / 2), Top + (Height / 2));
        double dx = target.X - myCenter.X;
        double dy = target.Y - myCenter.Y;
        double dist = Math.Sqrt((dx * dx) + (dy * dy));
        if (dist < 1) dist = 1;

        if (dist > approachDist + 4)
        {
            double ratio = (dist - approachDist) / dist;
            var standoff = new Point(myCenter.X + (dx * ratio), myCenter.Y + (dy * ratio));
            StepToward(new Point(standoff.X - (Width / 2), standoff.Y - (Height / 2)));
            return;
        }

        UpdateFacing(dx, dy, dist);

        if (!_socialGreeted)
        {
            _socialGreeted = true;
            switch (_socialKind)
            {
                case SocialKind.Prank:
                    Bounce();
                    TryShowCasualBubble($"Boo, {_socialTargetName}! 😈", TimeSpan.FromSeconds(2.5), "happy");
                    PetRegistry.SendEvent(_socialTargetPid, "prank");
                    break;

                case SocialKind.Poke:
                    var hand = new GhostHand(new Point(target.X, target.Y - 24));
                    hand.Show();
                    TryShowCasualBubble($"*pokes {_socialTargetName}* 👉", TimeSpan.FromSeconds(2), "happy");
                    PetRegistry.SendEvent(_socialTargetPid, "poke");
                    break;

                default: // HangOut
                    TryShowCasualBubble($"Hey {_socialTargetName}, mind if I hang out? 👋", TimeSpan.FromSeconds(3), "happy");
                    break;
            }
        }

        if (DateTime.UtcNow >= _sessionUntil)
        {
            _mode = PetMode.ReturningHome;
        }
    }

    private void CheckSocialInbox()
    {
        var evt = PetRegistry.ReadAndClearEvent();
        if (evt is null) return;

        switch (evt.Type)
        {
            case "prank":
                Bounce();
                TryShowCasualBubble("Hey!! You got me! 😆", TimeSpan.FromSeconds(2.5), "scared");
                break;

            case "poke":
                Bounce();
                TryShowCasualBubble("💕", TimeSpan.FromSeconds(1.8), "happy");
                break;
        }
    }

    // Every deliberate walk funnels through here, so this is where a fence bites:
    // the target is pulled inside it first, which also makes arrival happen at the
    // fence edge rather than never.
    private void StepToward(Point target, PetMode? arrivalMode = null, double speed = 4.0)
    {
        if (_fenceWindow != null) target = ClampToMoveBounds(target);

        double dx = target.X - Left;
        double dy = target.Y - Top;
        double dist = Math.Sqrt((dx * dx) + (dy * dy));
        UpdateFacing(dx, dy, dist);

        if (dist < 2)
        {
            Left = target.X;
            Top = target.Y;
            if (arrivalMode.HasValue) _mode = arrivalMode.Value;
            return;
        }

        double step = Math.Min(speed, dist);
        Left += (dx / dist) * step;
        Top += (dy / dist) * step;
        _lastStepAt = DateTime.UtcNow;
    }

    private void UpdateFacing(double dx, double dy, double dist)
    {
        if (dist < 3) return;
        string next = Math.Abs(dx) > Math.Abs(dy)
            ? (dx > 0 ? "east" : "west")
            : (dy > 0 ? "south" : "north");
        if (next != _facing)
        {
            _facing = next;
        }
        ApplySprite();
    }

    private void AnimateIdleBobAndSquish()
    {
        BodyBob.X = 0; // only a rave sways

        if (_patHand != null)
        {
            // The pat does the squashing; a bob on top would slide the head around
            // under the hand.
            BodyBob.Y = 0;
            BodyScale.ScaleX = 1;
            BodyScale.ScaleY = 1;
            ApplySprite();
            return;
        }

        if (_rave is { IsDancing: true } rave)
        {
            BodyBob.X = 6 * rave.SwayNow; // the art sways too; more would leave the window
            BodyBob.Y = -8 * rave.HopNow;
            BodyScale.ScaleX = 1;
            BodyScale.ScaleY = 1;
            ApplySprite();
            return;
        }

        bool alert = DateTime.UtcNow < _alertUntil;
        double amplitude = alert ? 8 : 4;
        double speed = alert ? 0.35 : 0.12;

        _phase += speed;
        BodyBob.Y = amplitude * Math.Sin(_phase);

        double scale = alert ? 1.0 + (0.04 * Math.Abs(Math.Sin(_phase * 2))) : 1.0;
        BodyScale.ScaleX = scale;
        BodyScale.ScaleY = scale;

        ApplySprite();
    }

    // Talking (real ask_user conversation) beats dancing, which beats a timed mood
    // expression, which beats the plain directional idle sprite. Only one active source of truth
    // (this method) ever assigns PetImage.Source. Resolves through _currentSkin,
    // falling back to _baseSkin for anything the current skin doesn't define its
    // own version of (expected for the first pass - a skin only needs its own
    // south/east/west/north, mood/talk sprites are optional per skin).
    private void ApplySprite()
    {
        if (_baseSkin == null) return; // LoadSprites() hasn't run yet (pre-Loaded tick)

        var now = DateTime.UtcNow;
        var talkFrames = _currentSkin.TalkFrames ?? _baseSkin.TalkFrames;

        if (_activeBubble is PromptWindow && talkFrames is { Count: > 0 })
        {
            if (now >= _nextTalkFrameFlip)
            {
                _talkFrameIndex = (_talkFrameIndex + 1) % talkFrames.Count;
                _nextTalkFrameFlip = now.AddMilliseconds(180);
            }
            PetImage.Source = talkFrames[_talkFrameIndex];
            return;
        }

        if (_rave is { IsDancing: true } rave && _currentSkin.RaveFrames is { } raveFrames)
        {
            PetImage.Source = raveFrames[rave.Frame % raveFrames.Count];
            return;
        }

        if (_expressionMood != null)
        {
            var moodSprites = _currentSkin.MoodSprites ?? _baseSkin.MoodSprites;
            if (now < _expressionUntil && (moodSprites?.TryGetValue(_expressionMood, out var moodBmp) ?? false))
            {
                PetImage.Source = moodBmp;
                return;
            }
            _expressionMood = null;
        }

        // Walk cycle, gated on the pet having actually stepped this instant rather
        // than on PetMode - it walks in several modes (following, fetching a toy,
        // approaching a sibling, heading home) and stands still in others. The
        // ~2-tick grace keeps the cycle running between steps instead of strobing.
        //
        // Deliberately NOT falling back to _baseSkin the way mood/talk do: a walk
        // cycle is tied to the body it was drawn for, so a legless slime's gait on
        // a four-legged cat would look worse than no gait at all. A skin without
        // its own walk frames just keeps using its static directional sprite.
        if (now - _lastStepAt < TimeSpan.FromMilliseconds(120) &&
            (_currentSkin.WalkFrames?.TryGetValue(_facing, out var walkCycle) ?? false) &&
            walkCycle.Count > 0)
        {
            if (now >= _nextWalkFrameFlip)
            {
                _walkFrameIndex = (_walkFrameIndex + 1) % walkCycle.Count;
                _nextWalkFrameFlip = now.AddMilliseconds(90);
            }
            PetImage.Source = walkCycle[_walkFrameIndex];
            return;
        }

        var sprites = _currentSkin.Sprites.ContainsKey(_facing) ? _currentSkin.Sprites : _baseSkin.Sprites;
        PetImage.Source = sprites[_facing];
    }

    private void SetExpression(string mood, TimeSpan duration)
    {
        _expressionMood = mood;
        _expressionUntil = DateTime.UtcNow.Add(duration);
        // Expression art is only drawn front-facing, so turn to face the viewer
        // whenever one shows (patting, moods, interaction reactions) instead of
        // risking it appearing sideways mid-walk.
        _facing = "south";
        ApplySprite();
    }

    private void Bounce() => _alertUntil = DateTime.UtcNow.AddMilliseconds(900);

    // ---- follow / lure / play ----

    private void StartFollowCursor(TimeSpan duration)
    {
        _mode = PetMode.FollowingCursor;
        _sessionUntil = DateTime.UtcNow.Add(duration);
    }

    // "Wandering" used to mean a coin flip every 25-50s that briefly followed the
    // cursor - which moved the pet zero pixels whenever the cursor happened to be
    // parked near it, so a pet left alone read as frozen rather than idle. It now
    // strolls to a spot of its own choosing, and only sometimes comes to visit the
    // cursor instead.
    private void MaybeSpontaneousWander()
    {
        if (DateTime.UtcNow < _nextWanderCheck) return;
        _nextWanderCheck = DateTime.UtcNow.AddSeconds(_rng.Next(12, 26));

        var roll = _rng.NextDouble();
        if (roll < 0.25)
        {
            StartFollowCursor(TimeSpan.FromSeconds(_rng.Next(4, 8)));
        }
        else if (roll < 0.85)
        {
            StartWander();
        }
        // the remaining ~15% is a deliberate pause - a pet that moves on every
        // single check reads as restless rather than alive.
    }

    // Somewhere within a short stroll of where it already stands, kept fully
    // on-screen. A random point anywhere in the work area would read as a sprint
    // across the desktop instead of a pet mooching around its own corner.
    private void StartWander()
    {
        var angle = _rng.NextDouble() * Math.PI * 2;
        var distance = 90 + (_rng.NextDouble() * 190);

        // On-screen, or inside the fence when there is one.
        var target = ClampToMoveBounds(new Point(
            Left + (Math.Cos(angle) * distance),
            Top + (Math.Sin(angle) * distance)));

        // Clamping can pin the target straight back onto the pet - it's already in
        // a corner and rolled a heading that leaves the screen. Skip rather than
        // spend the whole interval walking nowhere.
        if (Math.Abs(target.X - Left) + Math.Abs(target.Y - Top) < 20) return;

        _wanderTarget = target;
        _mode = PetMode.Wandering;
    }

    private void StartPlay(string label, string emoji)
    {
        EndAllToys();
        _mode = PetMode.Playing;
        _sessionUntil = DateTime.UtcNow.AddSeconds(15);
        _nextToyMove = DateTime.UtcNow;

        var working = SystemParameters.WorkArea;
        _toyPos = new Point(
            _rng.Next((int)working.Left + 80, (int)working.Right - 80),
            _rng.Next((int)working.Top + 80, (int)working.Bottom - 80));

        _toyMarker?.Close();
        _toyMarker = new ToyMarker(emoji, _toyPos);
        _toyMarker.Show();

        TryShowCasualBubble($"Ooh, {label}! 🎉", TimeSpan.FromSeconds(2.5), "happy");
    }

    private void MoveToyRandomly()
    {
        var working = SystemParameters.WorkArea;
        _toyPos = new Point(
            _rng.Next((int)working.Left + 80, (int)working.Right - 80),
            _rng.Next((int)working.Top + 80, (int)working.Bottom - 80));
        _toyMarker?.MoveTo(_toyPos);
    }

    private void EndPlay()
    {
        _toyMarker?.Close();
        _toyMarker = null;
    }

    // Cancels whatever toy interaction is currently active (any of: teleport-
    // chase toy, thrown/in-flight ball, food-eating, or a still-pending
    // placement click) before starting a new one - every toy-start path should
    // call this first so switching toys mid-interaction can't leave stray
    // markers/overlays or a stale PetMode behind.
    private void EndAllToys()
    {
        EndPlay();
        EndBallCatch();
        EndFoodEating();
        _placementOverlay?.Close();
        _placementOverlay = null;
        if (_mode is PetMode.Playing or PetMode.Catching or PetMode.Eating) _mode = PetMode.Idle;
    }

    // ---- rave (skins with a dance only) ----

    private void ToggleRave()
    {
        if (_mode == PetMode.Raving)
        {
            _rave?.Leave(); // TickRave sees them off
            return;
        }
        if (_activeBubble is PromptWindow) return; // a question is waiting

        EndAllToys();
        _rave?.Close(); // the last crowd may still be on its way out

        // Dance where it stands, or as near as leaves room for everyone.
        var screen = SystemParameters.WorkArea;
        var room = RaveParty.HalfWidth - (Width / 2);
        var farRight = screen.Right - Width - room;
        _raveSpot = ClampToMoveBounds(new Point(
            Math.Min(Math.Max(Left, screen.Left + room), farRight), Top));

        const double feet = 126; // down from the window's top
        _rave = new RaveParty(_raveSpot.X + (Width / 2), _raveSpot.Y + feet, screen);
        _mode = PetMode.Raving;
        // No mood: the expression would cover the scuttle over.
        TryShowCasualBubble("Crab rave! 🎉", TimeSpan.FromSeconds(2));
    }

    // The pet's side of it: get to the spot, wait for the others, dance, go home.
    private void TickRave()
    {
        if (_rave is null || _rave.IsLeaving)
        {
            _mode = PetMode.ReturningHome;
            TryShowCasualBubble("Phew! ✨", TimeSpan.FromSeconds(2));
            return;
        }
        if (_rave.IsDancing) return;

        StepToward(_raveSpot, speed: 9);
        // Not an exact match: a scaled display rounds Left/Top to whole physical pixels.
        if ((new Point(Left, Top) - _raveSpot).Length > 2) return;

        _facing = "south";
        if (_rave.CrewReady) _rave.StartDancing();
    }

    private void TickRaveCrew()
    {
        // Called away mid-rave (a toy, a summon, a new fence): the party's over.
        if (_mode != PetMode.Raving && _rave is { IsLeaving: false }) CancelRave();

        _rave?.Tick();
        if (_rave is { IsOver: true }) _rave = null;
    }

    // Stops everything at once, for when the user needs the pet or the screen.
    private void CancelRave()
    {
        _rave?.Close();
        _rave = null;
        if (_mode == PetMode.Raving) _mode = PetMode.Idle;
    }

    // ---- throw-and-catch (ball) ----

    // Two steps: arm placement (next click anywhere places the ball there,
    // via PlacementOverlay), then the existing drag-to-slingshot interaction
    // on the placed ball takes over exactly as before.
    private void StartBallCatch()
    {
        EndAllToys();

        var ballSprite = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "toys", "ball.png");
        TryShowCasualBubble("Press anywhere and drag to throw! 🎾", TimeSpan.FromSeconds(4));

        _placementOverlay = new PlacementOverlay(ballSprite);
        _placementOverlay.Placed += PlaceBall;
        _placementOverlay.Cancelled += () => _placementOverlay = null;
        _placementOverlay.Show();
    }

    private void PlaceBall(Point point)
    {
        _placementOverlay = null;

        var ballSprite = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "toys", "ball.png");
        _ballMarker = new ToyMarker("🎾", point, ballSprite) { IsThrowable = true };
        _ballMarker.Thrown += OnBallThrown;
        _ballMarker.Show();

        // The placing click's button is still held, so roll straight into the
        // slingshot pull - one gesture (press anywhere, drag, release) does
        // place-aim-throw, rather than making the user click the ball again.
        _ballMarker.BeginDrag();

        TryShowCasualBubble("Now drag to pull back, and let go to throw! 🎾", TimeSpan.FromSeconds(4));
    }

    private void OnBallThrown(Vector displacement)
    {
        if (_ballMarker == null) return;

        // Slingshot: pull back, release forward — throw direction is opposite the drag.
        var velocity = displacement * -4.0;
        if (velocity.Length > 1800)
        {
            velocity *= 1800 / velocity.Length;
        }

        _ballVelocity = velocity;
        _mode = PetMode.Catching;
    }

    private void TickBallPhysics()
    {
        if (_ballMarker == null)
        {
            _mode = PetMode.Idle;
            return;
        }

        var working = SystemParameters.WorkArea;
        var pos = _ballMarker.CenterPoint;
        pos = new Point(pos.X + (_ballVelocity.X * TickSeconds), pos.Y + (_ballVelocity.Y * TickSeconds));
        _ballVelocity *= 0.94; // friction

        if (pos.X < working.Left + 22 || pos.X > working.Right - 22)
        {
            _ballVelocity.X = -_ballVelocity.X * 0.6;
            pos.X = Math.Clamp(pos.X, working.Left + 22, working.Right - 22);
        }
        if (pos.Y < working.Top + 22 || pos.Y > working.Bottom - 22)
        {
            _ballVelocity.Y = -_ballVelocity.Y * 0.6;
            pos.Y = Math.Clamp(pos.Y, working.Top + 22, working.Bottom - 22);
        }

        _ballMarker.MoveTo(pos);
        var chaseTarget = new Point(pos.X - (Width / 2), pos.Y - (Height / 2));
        StepToward(chaseTarget);

        double dx = (Left + (Width / 2)) - pos.X;
        double dy = (Top + (Height / 2)) - pos.Y;
        bool closeEnough = Math.Sqrt((dx * dx) + (dy * dy)) < 55;
        bool slowEnough = _ballVelocity.Length < 25;
        if (closeEnough && slowEnough)
        {
            CatchBall();
        }
        else if (slowEnough && _fenceWindow != null && !CanReachFromFence(chaseTarget, 50))
        {
            // Came to rest outside the pen - waiting for it would be forever.
            _mode = PetMode.Idle;
            EndBallCatch();
            TryShowCasualBubble("I can't reach it from in here... 😳", TimeSpan.FromSeconds(3), "scared");
        }
    }

    private void CatchBall()
    {
        _mode = PetMode.Idle;
        Bounce();
        TryShowCasualBubble("Got it! 🎾", TimeSpan.FromSeconds(2), "happy");
        EndBallCatch();
    }

    private void EndBallCatch()
    {
        _ballMarker?.Close();
        _ballMarker = null;
        _ballVelocity = new Vector(0, 0);
    }

    // ---- food (click-to-place, walk over, then sit and eat for a bit) ----

    // Same placement step as the ball, but no drag/throw afterward - once
    // placed the food just sits there as a walk-to target.
    private void ArmFoodPlacement()
    {
        EndAllToys();

        var foodSprite = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "toys", "food.png");
        TryShowCasualBubble("Click anywhere to place food! 🍪", TimeSpan.FromSeconds(4));

        _placementOverlay = new PlacementOverlay(foodSprite);
        _placementOverlay.Placed += PlaceFood;
        _placementOverlay.Cancelled += () => _placementOverlay = null;
        _placementOverlay.Show();
    }

    private void PlaceFood(Point point)
    {
        _placementOverlay = null;

        var foodSprite = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "toys", "food.png");
        _foodMarker = new ToyMarker("🍪", point, foodSprite);
        _foodMarker.Show();
        // Food should always read as sitting under the pet (not just once eating
        // starts) - set this once, deterministically, right away rather than
        // reacting at arrival time.
        PlaceWindowBehind(_foodMarker, this);

        _foodPos = point;
        _reachedFood = false;
        _mode = PetMode.Eating;
    }

    private void TickEating()
    {
        if (_foodMarker == null)
        {
            _mode = PetMode.Idle;
            return;
        }

        if (!_reachedFood)
        {
            var target = new Point(_foodPos.X - (Width / 2), _foodPos.Y - (Height / 2));
            if (_fenceWindow != null)
            {
                if (!CanReachFromFence(target, 40))
                {
                    EndFoodEating();
                    _mode = PetMode.Idle;
                    TryShowCasualBubble("The food's outside my fence... 😳", TimeSpan.FromSeconds(3), "scared");
                    return;
                }
                // Close enough to the edge to eat through the rails: aim for the
                // clamped spot so the arrival check below can actually succeed.
                target = ClampToMoveBounds(target);
            }
            StepToward(target);

            double dx = target.X - Left;
            double dy = target.Y - Top;
            if (Math.Sqrt((dx * dx) + (dy * dy)) < 4)
            {
                _reachedFood = true;
                _eatingUntil = DateTime.UtcNow.AddSeconds(3.5);

                // Back to the viewer, hunched over the food - expression art is
                // always front-facing so this skips SetExpression entirely and
                // just points the plain idle sprite north (z-order already
                // handled once in PlaceFood, via PlaceWindowBehind).
                _facing = "north";
                ApplySprite();

                TryShowCasualBubble("nom nom 🍪", TimeSpan.FromSeconds(3.5));
            }
        }
        else if (DateTime.UtcNow >= _eatingUntil)
        {
            EndFoodEating();
            _mode = PetMode.ReturningHome;
        }
    }

    private void EndFoodEating()
    {
        _foodMarker?.Close();
        _foodMarker = null;
    }

    // ---- mood bubbles / prompt bubbles (shared ownership, prompt always wins) ----

    private void MaybeShowMood()
    {
        if (DateTime.UtcNow < _nextMoodCheck) return;
        _nextMoodCheck = DateTime.UtcNow.AddSeconds(_rng.Next(90, 180));
        if (_activeBubble != null) return;

        if (_fenceCramped && _rng.NextDouble() < 0.5)
        {
            TryShowCasualBubble(CrampedMoods[_rng.Next(CrampedMoods.Length)], TimeSpan.FromSeconds(4));
            Sulk();
            return;
        }

        var (text, mood) = Moods[_rng.Next(Moods.Length)];
        TryShowCasualBubble(text, TimeSpan.FromSeconds(4), mood);
    }

    // There's no sad sprite in any skin, so "sad" is the pet turning its back -
    // the same north-facing pose eating uses, held until its next step.
    private static readonly string[] CrampedMoods =
    {
        "It's so cramped in here...",
        "Can I have a bigger yard? 🥱",
        "I can barely turn around in here...",
    };

    private void Sulk()
    {
        _facing = "north";
        ApplySprite();
    }

    private Point GetPetAnchorPoint() => new(Left + (Width / 2), Top + BodyBob.Y);

    // Casual bubbles make room for the patting hand. Prompts don't: their buttons
    // shouldn't move while someone might be reaching for them.
    private Point GetBubbleAnchorPoint()
    {
        var p = GetPetAnchorPoint();
        if (_patHand != null) p.Y = Math.Min(p.Y, PatHeadTop(1) - PatHand.Reach);
        return p;
    }

    // Below the sprite's feet, not above the head - the badge's top edge sits here.
    private Point GetNameplateAnchorPoint() => new(Left + (Width / 2), Top + Height - 10);

    private void TryShowCasualBubble(string text, TimeSpan duration, string? mood = null)
    {
        if (_activeBubble is PromptWindow) return;
        if (_renameWindow != null) return; // don't cover the box being typed in
        if (_pulseHud != null) return; // same for the pulse panel - it sits where bubbles do
        if (_activeBubble is InfoBubble existing) existing.Close();

        if (mood != null) SetExpression(mood, duration + TimeSpan.FromMilliseconds(300));

        var anchorTop = Math.Min(Top, GetBubbleAnchorPoint().Y);
        var anchor = new Rect(Left, anchorTop, Width, Top + Height - anchorTop);
        var bubble = new InfoBubble(text, anchor, duration, GetBubbleAnchorPoint);
        bubble.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeBubble, bubble)) _activeBubble = null;
        };
        _activeBubble = bubble;
        bubble.Show();
    }

    private Task<PromptResponse> HandlePipeRequestAsync(PromptRequest request) =>
        string.Equals(request.Type, "summon", StringComparison.OrdinalIgnoreCase)
            ? HandleSummonAsync(request.Fresh)
            : ShowPromptAsync(request);

    // The manual "summon" from the session's slash command. It arrives over this
    // session's own pipe, so whichever pet answers it is by construction the one
    // the session's ask_user calls go to, and there can't be a second: index.js
    // only launches when nothing answers the pipe, and the per-pipe mutex in App
    // turns away a duplicate anyway. So a repeat summon just gets a wave from the
    // pet that's already here.
    //
    // A fresh pet was launched with --summoned and is already mid-screen, so it
    // just greets. One already running walks to the middle first and calls out
    // when it gets there (Tick's Summoned case) - unless it's fenced in, in which
    // case it stays put and calls out from its pen.
    private async Task<PromptResponse> HandleSummonAsync(bool fresh)
    {
        var status = fresh ? "summoned" : "already_here";

        // A just-launched pet can get this before its Loaded handler has positioned
        // it and loaded the sprites; ApplicationIdle runs after Loaded has.
        await Dispatcher.InvokeAsync(() =>
        {
            // Something else may have gone topmost over it since it was shown.
            Topmost = false;
            Topmost = true;

            if (fresh)
            {
                CallOutToSummoner("Hi! I'm here 👋");
                return;
            }

            if (_fenceWindow != null)
            {
                status = "fenced";
                CallOutToSummoner("I'm right here, in my pen! 👋");
                return;
            }

            EndAllToys();
            _summonTarget = GetScreenCenterPosition();
            _mode = PetMode.Summoned;
            // No mood here: an expression would freeze it facing south mid-walk.
            TryShowCasualBubble("Coming!", TimeSpan.FromSeconds(1.5));
        }, DispatcherPriority.ApplicationIdle);

        return new PromptResponse { Status = status, Answer = _displayName };
    }

    // Face the user (the happy expression is front-facing) and say so - and stay
    // put while saying it: the wander/social timers have usually run out during
    // the walk over, so without the hold it would stroll off on the very next tick.
    private void CallOutToSummoner(string text)
    {
        _mode = PetMode.Idle;
        var hold = DateTime.UtcNow.AddSeconds(6);
        if (_nextWanderCheck < hold) _nextWanderCheck = hold;
        if (_nextSocialCheck < hold) _nextSocialCheck = hold;
        Bounce();
        TryShowCasualBubble(text, TimeSpan.FromSeconds(3.5), "happy");
    }

    // Window position that centers the pet in the primary work area.
    private Point GetScreenCenterPosition()
    {
        var working = SystemParameters.WorkArea;
        return new Point(
            working.Left + ((working.Width - Width) / 2),
            working.Top + ((working.Height - Height) / 2));
    }

    // ---- fence ----

    // The window is 140 square around a 128 sprite, and no skin's art reaches the
    // outer ~10 of that, so this much of the window may overhang the fence: the
    // visible pet can walk right up to the rails, and "fits" means the art fits.
    private const double FenceBodyInset = 10;

    private double BodyWidth => Width - (2 * FenceBodyInset);
    private double BodyHeight => Height - (2 * FenceBodyInset);

    // Allowed range for the window's top-left: inside the fence when there is
    // one, otherwise fully on the primary work area.
    private Rect GetMoveBounds()
    {
        if (_fenceWindow is { } fence)
        {
            var a = fence.Area;
            return new Rect(
                new Point(a.Left - FenceBodyInset, a.Top - FenceBodyInset),
                new Point(a.Right - Width + FenceBodyInset, a.Bottom - Height + FenceBodyInset));
        }

        var working = SystemParameters.WorkArea;
        return new Rect(
            new Point(working.Left, working.Top),
            new Point(Math.Max(working.Left, working.Right - Width), Math.Max(working.Top, working.Bottom - Height)));
    }

    private Point ClampToMoveBounds(Point p)
    {
        var b = GetMoveBounds();
        return new Point(Math.Clamp(p.X, b.Left, b.Right), Math.Clamp(p.Y, b.Top, b.Bottom));
    }

    private bool CanReachFromFence(Point windowTarget, double reach) =>
        (ClampToMoveBounds(windowTarget) - windowTarget).Length <= reach;

    // Outside its fence (just fenced from afar, or dragged out by hand): walk
    // straight back in before doing anything else. Not while still being dragged.
    private bool WalkBackIntoFence()
    {
        if (_fenceWindow == null || _dragging) return false;

        var here = new Point(Left, Top);
        var inside = ClampToMoveBounds(here);
        if ((inside - here).Length < 0.5) return false;

        StepToward(inside, speed: 8);
        return true;
    }

    // One menu item: draws a fence when there's none, takes it down when there is.
    private void ToggleFence()
    {
        if (_fenceWindow != null)
        {
            RemoveFence();
            return;
        }
        if (_fenceDrawOverlay != null) return; // already drawing

        TryShowCasualBubble("Drag a box to fence me in! 👉", TimeSpan.FromSeconds(4));
        var overlay = new FenceDrawOverlay();
        overlay.Drawn += OnFenceDrawn;
        overlay.Cancelled += () => _fenceDrawOverlay = null;
        _fenceDrawOverlay = overlay;
        overlay.Show();
    }

    private void OnFenceDrawn(Rect area)
    {
        _fenceDrawOverlay = null;

        if (area.Width < BodyWidth || area.Height < BodyHeight)
        {
            Bounce();
            TryShowCasualBubble("Hey! I can't even fit in that! 😳", TimeSpan.FromSeconds(3.5), "scared");
            return;
        }

        var fence = new FenceWindow(area);
        fence.Show();
        PlaceWindowBehind(fence, this);
        _fenceWindow = fence;

        // Outings that would now end at the rails instead of where they were headed.
        if (_mode is PetMode.Socializing or PetMode.ReturningHome or PetMode.Summoned or PetMode.FollowingCursor or PetMode.Raving)
        {
            _mode = PetMode.Idle;
        }

        // Fits, but not by much: under twice its own size either way.
        _fenceCramped = area.Width < BodyWidth * 2 || area.Height < BodyHeight * 2;
        if (_fenceCramped)
        {
            TryShowCasualBubble("Aww... it's so small in here...", TimeSpan.FromSeconds(3.5));
            Sulk();
        }
        else
        {
            TryShowCasualBubble("My own little yard! ✨", TimeSpan.FromSeconds(3), "happy");
        }
    }

    private void RemoveFence()
    {
        _fenceWindow?.Close();
        _fenceWindow = null;
        _fenceCramped = false;
        Bounce();
        TryShowCasualBubble("Free! 🎉", TimeSpan.FromSeconds(2.5), "happy");
    }

    public async Task<PromptResponse> ShowPromptAsync(PromptRequest request)
    {
        PromptWindow? prompt = null;

        await Dispatcher.InvokeAsync(() =>
        {
            _activeBubble?.Close();
            _renameWindow?.Close();
            _pulseHud?.Close();
            CancelRave();
            Bounce();

            prompt = new PromptWindow(request, GetPetAnchorPoint);
            prompt.Closed += (_, _) =>
            {
                if (ReferenceEquals(_activeBubble, prompt)) _activeBubble = null;
            };
            _activeBubble = prompt;
            prompt.Show();
            prompt.Activate();
        });

        return await prompt!.ResultTask;
    }

    // ---- patting (rub the cursor back and forth over the pet) ----

    private void OnPetMouseMove(object sender, MouseEventArgs e)
    {
        if (_patHand != null || _dragging) return; // TickPat follows the cursor from here

        var pos = e.GetPosition(this);
        var now = DateTime.UtcNow;
        _patSamples.Add((now, pos.X));
        while (_patSamples.Count > 0 && (now - _patSamples[0].Time) > TimeSpan.FromSeconds(1.2))
        {
            _patSamples.RemoveAt(0);
        }

        if (CountReversals(_patSamples, minDelta: 6) >= 3)
        {
            _patSamples.Clear();
            StartPat();
        }
    }

    private static int CountReversals(List<(DateTime Time, double X)> samples, double minDelta)
    {
        int reversals = 0;
        int sign = 0;
        if (samples.Count == 0) return 0;
        double lastX = samples[0].X;
        for (int i = 1; i < samples.Count; i++)
        {
            double delta = samples[i].X - lastX;
            if (Math.Abs(delta) < minDelta) continue;
            int s = Math.Sign(delta);
            if (sign != 0 && s != sign) reversals++;
            sign = s;
            lastX = samples[i].X;
        }
        return reversals;
    }

    private void StartPat()
    {
        if (_patHand != null || _mode == PetMode.Raving) return; // too busy dancing

        // A stroll or the walk home is dropped rather than resumed afterwards;
        // anything with a point to it (food, a ball, a summon) carries on.
        if (_mode is PetMode.Wandering or PetMode.ReturningHome) _mode = PetMode.Idle;

        // First, so the measurements come off the sprite the hand will be patting.
        SetExpression("happy", TimeSpan.FromMilliseconds(400));
        if (PetImage.Source is not BitmapSource art) return; // sprites not loaded yet
        (_patHeadTop, _patFoot) = MeasureArt(art);

        _patHand = new PatHand();
        _patBeat = 0;
        _patCursor = GetGlobalCursorPos();
        _patUntil = DateTime.UtcNow.AddSeconds(1.2); // a few pats even for a quick rub
        ShowPatBeat();
        _patHand.Show();
        _patTimer.Start();
        TryShowCasualBubble("💕", TimeSpan.FromSeconds(1.8), "happy");
    }

    // Patting lasts as long as the rubbing does. That's read off the real cursor, not
    // mouse events: the squash pulls the head out from under the cursor every beat,
    // and WPF also raises moves for a still cursor when what's under it changes.
    private void TickPat()
    {
        var now = DateTime.UtcNow;
        var cursor = GetGlobalCursorPos();
        var reach = new Rect(Left, Top - 30, Width, Height + 30); // up to about the hand
        if (reach.Contains(cursor) && (cursor - _patCursor).Length >= 2)
        {
            _patCursor = cursor;
            var until = now.AddSeconds(0.5);
            if (_patUntil < until) _patUntil = until;
        }

        // Ends on the last beat, hand lifting, rather than vanishing mid-squash.
        if (_dragging || (now >= _patUntil && _patBeat == PatHand.Beats.Length - 1))
        {
            EndPat();
            return;
        }

        _patBeat = (_patBeat + 1) % PatHand.Beats.Length;
        SetExpression("happy", TimeSpan.FromMilliseconds(400));
        ShowPatBeat();
        if (_activeBubble == null) TryShowCasualBubble("💕", TimeSpan.FromSeconds(1.8), "happy");
    }

    private void ShowPatBeat()
    {
        var beat = PatHand.Beats[_patBeat];
        PatSquash.CenterX = PetImage.Width / 2;
        PatSquash.CenterY = _patFoot;
        PatSquash.ScaleX = beat.SquashX;
        PatSquash.ScaleY = beat.SquashY;
        _patHand!.Pose(_patBeat, new Point(Left + (Width / 2), PatHeadTop(beat.SquashY)));
    }

    // Where the top of the head is on screen at a given squash.
    private double PatHeadTop(double squashY) =>
        Top + ((Height - PetImage.Height) / 2) + _patFoot - ((_patFoot - _patHeadTop) * squashY);

    private void EndPat()
    {
        if (_patHand == null) return;

        _patTimer.Stop();
        _patHand.Close();
        _patHand = null;
        PatSquash.ScaleX = 1;
        PatSquash.ScaleY = 1;
        _phase = 0; // the bob picks up from where the pat held it

        // Savour it for a moment instead of strolling off on the next tick.
        var hold = DateTime.UtcNow.AddSeconds(3);
        if (_nextWanderCheck < hold) _nextWanderCheck = hold;
        if (_nextSocialCheck < hold) _nextSocialCheck = hold;
    }

    // Skins differ in height and stance, so find the head and feet from the pixels.
    // The head is the median top edge across the middle third: that ignores an
    // antenna, a tuft or a floating heart, and lands between a cat's ears.
    private (double HeadTop, double Foot) MeasureArt(BitmapSource art)
    {
        var bgra = new FormatConvertedBitmap(art, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var pixels = new byte[w * h * 4];
        bgra.CopyPixels(pixels, w * 4, 0);

        var tops = new List<int>();
        var foot = 0;
        for (var x = 0; x < w; x++)
        {
            var top = -1;
            for (var y = 0; y < h; y++)
            {
                if (pixels[(((y * w) + x) * 4) + 3] <= 40) continue;
                if (top < 0) top = y;
                foot = Math.Max(foot, y + 1);
            }
            if (top >= 0 && x >= w / 3 && x < w * 2 / 3) tops.Add(top);
        }
        if (tops.Count == 0) return (0, PetImage.Height);

        tops.Sort();
        var unit = PetImage.Height / h;
        return (tops[tops.Count / 2] * unit, foot * unit);
    }

    // ---- global cursor position (only needed for follow-pointer) ----

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Win32Point lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Point
    {
        public int X;
        public int Y;
    }

    private Point GetGlobalCursorPos()
    {
        GetCursorPos(out var p);
        // GetCursorPos is in physical pixels; the caller offsets this by Width/Height
        // and hands it to StepToward, which sets Left/Top - all device-independent
        // units. Without the conversion the pet aims past the cursor by the DPI factor.
        return DpiUtil.PhysicalToDiu(this, new Point(p.X, p.Y));
    }

    // ---- explicit window z-order (food needs to sit visually behind the pet) ----

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;

    // Window.Activate() (tried first) only asks the OS to bring a window to the
    // front of the shared Topmost band - it's a request, not a guarantee, and in
    // practice something shown afterward (e.g. the "nom nom" bubble) could still
    // end up back in front of it. SetWindowPos's hWndInsertAfter is an explicit,
    // deterministic ordering command instead: place `window` immediately behind
    // `reference` and leave it there.
    private static void PlaceWindowBehind(Window window, Window reference)
    {
        var target = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var behind = new System.Windows.Interop.WindowInteropHelper(reference).Handle;
        if (target == IntPtr.Zero || behind == IntPtr.Zero) return;
        SetWindowPos(target, behind, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    // ---- radial menu (right-click on Claudy) ----

    private void ShowRadialMenu()
    {
        EndPat(); // the ring opens right where the hand is
        var center = new Point(Left + (Width / 2), Top + (Height / 2));
        var menuIconsDir = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "icons", "menu");
        var ballSprite = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "toys", "ball.png");
        var foodSprite = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "toys", "food.png");

        var items = new List<RadialItem>
        {
            new()
            {
                SpritePath = System.IO.Path.Combine(menuIconsDir, "follow.png"),
                Tooltip = "Follow",
                OnSelect = () => StartFollowCursor(TimeSpan.FromSeconds(10)),
            },
            new()
            {
                SpritePath = ballSprite,
                Tooltip = "Toy",
                Children = new List<RadialItem>
                {
                    new() { SpritePath = ballSprite, Tooltip = "Ball", OnSelect = () => StartBallCatch() },
                    new() { SpritePath = foodSprite, Tooltip = "Food", OnSelect = () => ArmFoodPlacement() },
                },
            },
            new()
            {
                SpritePath = System.IO.Path.Combine(menuIconsDir, "prompt.png"),
                Tooltip = "Prompt",
                OnSelect = ActivatePromptFreeText,
            },
            new()
            {
                SpritePath = System.IO.Path.Combine(menuIconsDir, "clothing.png"),
                Tooltip = "Clothing",
                Children = BuildSkinMenuItems(),
            },
            new()
            {
                SpritePath = System.IO.Path.Combine(menuIconsDir, "pulse.png"),
                Tooltip = "Pulse",
                OnSelect = TogglePulseHud,
            },
            new()
            {
                SpritePath = System.IO.Path.Combine(menuIconsDir, "nametag.png"),
                Tooltip = "Rename",
                OnSelect = ShowRenameDialog,
            },
            new()
            {
                SpritePath = System.IO.Path.Combine(menuIconsDir, "fence.png"),
                Tooltip = _fenceWindow != null ? "Remove fence" : "Fence",
                OnSelect = ToggleFence,
            },
            new()
            {
                SpritePath = System.IO.Path.Combine(menuIconsDir, "close.png"),
                Tooltip = "Close",
                OnSelect = () => System.Windows.Application.Current.Shutdown(),
            },
        };

        // Next to Clothing, since the outfit is what brings it.
        if (_currentSkin.RaveFrames != null)
        {
            items.Insert(4, new RadialItem
            {
                SpritePath = RaveParty.IconPath,
                Tooltip = _mode == PetMode.Raving ? "Stop rave" : "Rave",
                OnSelect = ToggleRave,
            });
        }

        var menu = new RadialMenu(center, items);
        menu.Show();
    }

    // Each skin's own south sprite doubles as its submenu icon - same pattern as
    // the Toy submenu using ball.png as both the category icon and the Ball item.
    private List<RadialItem> BuildSkinMenuItems()
    {
        var items = new List<RadialItem>();
        foreach (var skin in _skins.Values)
        {
            items.Add(new RadialItem
            {
                SpritePath = System.IO.Path.Combine(skin.Dir, "south.png"),
                Tooltip = skin.Name,
                OnSelect = () => SelectSkin(skin.Name),
            });
        }
        return items;
    }

    // ---- pulse HUD ----

    // Unlike the rename dialog this is a toggle rather than a re-activate: the panel
    // takes no focus by design, so "pick it again" is the natural way to dismiss it
    // for anyone who doesn't discover click-to-close.
    private void TogglePulseHud()
    {
        if (_pulseHud != null)
        {
            _pulseHud.Close();
            return;
        }

        var hud = new PulseHud(GetPetAnchorPoint);
        hud.Closed += (_, _) =>
        {
            if (ReferenceEquals(_pulseHud, hud)) _pulseHud = null;
        };
        _pulseHud = hud;
        hud.Show();
    }

    // ---- name tag ----

    private void ShowRenameDialog()
    {
        if (_renameWindow != null)
        {
            _renameWindow.Activate();
            return;
        }

        var window = new RenameWindow(_displayName, _defaultName, GetPetAnchorPoint, ApplyRename);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_renameWindow, window)) _renameWindow = null;
        };
        _renameWindow = window;
        window.Show();
        window.Activate();
    }

    // An empty box means "drop my custom name", so the override is removed and the
    // folder-derived default comes back rather than the badge going blank.
    private void ApplyRename(string typed)
    {
        var name = string.IsNullOrWhiteSpace(typed) ? _defaultName : typed;
        if (string.Equals(name, _displayName, StringComparison.Ordinal)) return;

        PetPrefs.SaveName(_sessionCwd, string.IsNullOrWhiteSpace(typed) ? null : name);

        ApplyDisplayName(name);
        TryShowCasualBubble($"I'm {name} now! ✨", TimeSpan.FromSeconds(3), "happy");
    }

    // Everything the name feeds except the registry, which siblings re-read from the
    // next publish (250ms away) on its own.
    private void ApplyDisplayName(string name)
    {
        _displayName = name;
        _nameplate?.SetName(name);
        if (_trayIcon != null) _trayIcon.Text = BuildTrayText();
    }

    private string BuildTrayText()
    {
        var text = $"Claudy — {_displayName}";
        return text.Length > 63 ? text[..63] : text;
    }

    private void SelectSkin(string name)
    {
        if (!_skins.TryGetValue(name, out var skin)) return;
        _currentSkin = skin;
        if (skin.RaveFrames is null) CancelRave(); // no dance in this outfit
        ApplySprite();

        // Remembered per folder like the name; picking Base drops the override
        // rather than pinning it, the same way an empty rename does.
        PetPrefs.SaveSkin(_sessionCwd, ReferenceEquals(skin, _baseSkin) ? null : skin.Name);
    }

    // There's no live channel for the pet to push a message into an idle Claude
    // Code session (the pipe only exists while Claude is already blocked on an
    // open ask_user call), so this only overrides that open question - typing
    // there answers it directly, same conversation, no new process involved.
    //
    // The idle-case ("nothing's pending, message Claude anyway") had a real
    // implementation - QueueMessageWindow + SpawnClaudeWithMessage below, which
    // spawns `claude -p` in its own terminal - but it's disabled per explicit user
    // request: every use is a disconnected new session (not this conversation)
    // AND leaves behind an open terminal window with no cleanup, and none of the
    // considered fixes (auto-close terminal / queue-file-only / /loop polling)
    // felt right yet. Left the working code in place rather than deleting it -
    // reconnect by restoring the else-branch that called QueueMessageWindow if
    // this gets revisited. See project memory for the full tradeoff writeup.
    private void ActivatePromptFreeText()
    {
        if (_activeBubble is PromptWindow prompt)
        {
            prompt.ShowFreeTextOverride();
            prompt.Activate();
            return;
        }

        TryShowCasualBubble("Nothing's asking right now! 👀", TimeSpan.FromSeconds(2.5));
    }

    // Fires the message off immediately as its own `claude -p` run in a visible
    // terminal, rather than just queuing it for whenever Claude next happens to be
    // invoked some other way - that's what actually satisfies "message it like chat"
    // instead of silently waiting on a listener. Falls back to the file queue
    // (checked via CLAUDE.md's inbox instruction) only if the spawn itself fails.
    private void QueueMessageForClaude(string message)
    {
        try
        {
            SpawnClaudeWithMessage(message);
            TryShowCasualBubble("On it! Opening a terminal now... ✨", TimeSpan.FromSeconds(3), "happy");
        }
        catch
        {
            QueueMessageToInboxFile(message);
        }
    }

    private void SpawnClaudeWithMessage(string message)
    {
        // The message is never embedded as literal text in the generated script - it's
        // written to its own temp file and read back via Get-Content, so arbitrary
        // typed content (quotes, semicolons, backticks, $(...) etc.) can't affect the
        // script. A real .ps1 file (not an inline -Command string) so it can log its
        // own diagnostics - a debug log next to it is what let this get root-caused
        // after the first version silently failed for the user with no visible cause.
        var msgFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"claudy-msg-{Guid.NewGuid():N}.txt");
        System.IO.File.WriteAllText(msgFile, message);

        var scriptFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"claudy-run-{Guid.NewGuid():N}.ps1");
        var logFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "claudy-spawn-debug.log");

        var script = string.Join("\n", new[]
        {
            $"\"=== spawn $(Get-Date -Format o) ===\" | Out-File -FilePath \"{logFile}\" -Append -Encoding utf8",
            "Write-Host \"Sending your message to Claude...\"",
            "try {",
            "    $claudeCmd = Get-Command claude -ErrorAction Stop",
            $"    \"claude resolved to: $($claudeCmd.Source)\" | Out-File -FilePath \"{logFile}\" -Append -Encoding utf8",
            "} catch {",
            $"    \"claude NOT FOUND: $_\" | Out-File -FilePath \"{logFile}\" -Append -Encoding utf8",
            "    Write-Host \"claude command not found on PATH\" -ForegroundColor Red",
            "}",
            $"Set-Location -LiteralPath \"{_sessionCwd}\"",
            $"$msg = Get-Content -Raw -LiteralPath \"{msgFile}\"",
            $"claude -p $msg 2>&1 | Tee-Object -FilePath \"{logFile}\" -Append",
            $"Remove-Item -LiteralPath \"{msgFile}\" -ErrorAction SilentlyContinue",
            $"\"=== done ===\" | Out-File -FilePath \"{logFile}\" -Append -Encoding utf8",
        });
        System.IO.File.WriteAllText(scriptFile, script);

        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "powershell.exe",
            WorkingDirectory = _sessionCwd,
            // UseShellExecute=false (not true) so EnvironmentVariables below is
            // actually mutable - a console-subsystem child spawned from this
            // no-console WPF app still gets its own visible new console window
            // without it, same as UseShellExecute=true would have given.
            UseShellExecute = false,
            CreateNoWindow = false,
        };
        psi.ArgumentList.Add("-NoExit");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptFile);

        // Root cause of an earlier version of this hanging indefinitely (confirmed
        // via the debug log: it stalled right after resolving `claude`, before any
        // output): this pet process inherited CLAUDE_CODE_SESSION_ID/SSE_PORT/etc.
        // from Claude Code's own MCP child-process environment, all the way down
        // through Node -> PetOverlay.exe -> here. The spawned `claude -p` picked
        // those up and appears to hang trying to negotiate with a "parent" session
        // that isn't really there (the pet, not an actual Claude Code process).
        // Strip them so this starts as a genuinely independent session.
        var envKeysToStrip = psi.EnvironmentVariables.Keys
            .Cast<string>()
            .Where(k => k.StartsWith("CLAUDE", StringComparison.OrdinalIgnoreCase)
                || k.StartsWith("ANTHROPIC", StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var key in envKeysToStrip)
        {
            psi.EnvironmentVariables.Remove(key);
        }

        System.Diagnostics.Process.Start(psi);
    }

    private void QueueMessageToInboxFile(string message)
    {
        try
        {
            var path = System.IO.Path.Combine(_sessionCwd, ".claudy-inbox.json");
            var json = System.Text.Json.JsonSerializer.Serialize(new
            {
                message,
                queuedAt = DateTime.UtcNow,
            });
            System.IO.File.WriteAllText(path, json);
            TryShowCasualBubble("Couldn't open a terminal directly - queued for next time instead. 😳", TimeSpan.FromSeconds(3.5), "scared");
        }
        catch
        {
            TryShowCasualBubble("Hmm, couldn't send that at all. 😳", TimeSpan.FromSeconds(2.5), "scared");
        }
    }

    // ---- tray icon ----

    private void CreateTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = BuildIcon(),
            Visible = true,
            Text = BuildTrayText(),
        };

        var menu = new Forms.ContextMenuStrip();

        var playMenu = new Forms.ToolStripMenuItem("Play");
        foreach (var (label, emoji) in Toys)
        {
            var action = label == "Ball"
                ? new Action(StartBallCatch)
                : () => StartPlay(label, emoji);
            playMenu.DropDownItems.Add($"{emoji} {label}", null, (_, _) => Dispatcher.Invoke(action));
        }
        playMenu.DropDownItems.Add("🍪 Food", null, (_, _) => Dispatcher.Invoke(new Action(ArmFoodPlacement)));
        menu.Items.Add(playMenu);

        menu.Items.Add("Call Claudy", null, (_, _) => Dispatcher.Invoke(() => StartFollowCursor(TimeSpan.FromSeconds(10))));
        menu.Items.Add("Rename...", null, (_, _) => Dispatcher.Invoke(new Action(ShowRenameDialog)));
        menu.Items.Add("Fence on/off", null, (_, _) => Dispatcher.Invoke(new Action(ToggleFence)));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => System.Windows.Application.Current.Shutdown());

        _trayIcon.ContextMenuStrip = menu;
    }

    private static System.Drawing.Icon BuildIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.Transparent);
            using var brush = new SolidBrush(System.Drawing.Color.FromArgb(255, 124, 156, 255));
            g.FillEllipse(brush, 2, 4, 28, 24);
        }
        return System.Drawing.Icon.FromHandle(bmp.GetHicon());
    }
}
