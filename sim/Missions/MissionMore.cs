using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;

namespace LeftBelow.Sim.Missions;

/// <summary>What is not the plain cabinet job: a second cabinet with drawings in it, the search for a transmitter, and the
/// training ground.</summary>
public sealed partial class Mission
{
    // ---------------------------------------------------------------- the archive

    /// <summary>A cabinet with drawings in it that nobody sells (null: none here). It is swept like the job's own.</summary>
    public Aabb? Archive { get; private set; }
    private double _archiveYaw;
    /// <summary>The base station has it well enough to read what is in it.</summary>
    public bool ArchiveRead { get; private set; }
    private string _archiveWay = "";

    /// <summary>Puts it on this floor: into the job's own cabinet, or into one of its own in another room.</summary>
    internal void LayArchive(BunkerLevel level, Rng rng)
    {
        if (Kind == JobKind.Cabinet && Final) { Archive = Cabinet; return; }
        List<Room> far = Far(level);
        if (Goal is { } goal && far.Count > 1)
        {
            Room near = far[0];
            foreach (Room r in far) if (MathUtil.Hypot(r.Center.X - goal.X, r.Center.Y - goal.Y) < MathUtil.Hypot(near.Center.X - goal.X, near.Center.Y - goal.Y)) near = r;
            far.Remove(near);
        }
        Room room = far[(int)(rng.NextDouble() * far.Count)];
        Vec2 at = SpotIn(level, ref room, far);
        _archiveYaw = rng.NextDouble() * Math.PI;
        int prim = _terrain.AddBox(new Vec3(at.X, at.Y, _terrain.Height(at.X, at.Y) + CabinetSize.Z / 2), CabinetSize, Materials.PaintedSteel, "archive", _archiveYaw);
        Archive = _terrain.Prims[prim].Bounds;
        _archiveWay = Way(new Vec3(at.X, at.Y, 0));
    }

    /// <summary>How much of a cabinet the base station has, and how much it takes.</summary>
    /// <param name="most">The most it ever had: what was scanned once stays scanned, however the map is moved about later.</param>
    private (int Has, int Goal) Swept(MissionEvidence seen, Aabb b, IReadOnlyList<IRobot> units, ref int most)
    {
        most = Math.Max(most, In(seen, b));
        foreach (IRobot u in units)
            if (MathUtil.Hypot(u.Position.X - 0.5 * (b.X0 + b.X1), u.Position.Y - 0.5 * (b.Y0 + b.Y1)) < ScanNear) most = Math.Max(most, In(seen, AsBelieved(b, u)));
        return (most, Laser ? LaserGoal : MapCellGoal);
    }

    /// <summary>A unit this near may be scanning it [m].</summary>
    private const double ScanNear = 3;

    private int In(MissionEvidence seen, Aabb b)
    {
        var max = new Vec3(b.X1 + LaserMargin, b.Y1 + LaserMargin, b.Z1 + LaserMargin);
        // laser points may sit a little below the cabinet's foot; dToF cells there would be the floor
        return Laser
            ? seen.LaserPointsIn(new Vec3(b.X0 - LaserMargin, b.Y0 - LaserMargin, b.Z0 - LaserMargin), max)
            : seen.MapCellsIn?.Invoke(new Vec3(b.X0 - LaserMargin, b.Y0 - LaserMargin, b.Z0 + 0.06), max) ?? 0;
    }

    /// <summary>Where a unit that is wrong about its own place puts a thing it looks at. The operator sees the whole cabinet on the map,
    /// only elsewhere: that is a scan of it as well.</summary>
    private static Aabb AsBelieved(Aabb b, IRobot u)
    {
        (Vec3 at, Quat q) = u switch
        {
            Hopper h => (h.Firmware.Estimator.Position, h.Firmware.Estimator.Attitude),
            Robots.Walkers.WalkerRobot w => (w.Estimator.Position, w.Estimator.Attitude),
            _ => (u.Position, u.Attitude),
        };
        double turn = q.Yaw - u.Attitude.Yaw, c = Math.Cos(turn), s = Math.Sin(turn);
        double x = 0.5 * (b.X0 + b.X1) - u.Position.X, y = 0.5 * (b.Y0 + b.Y1) - u.Position.Y, rise = at.Z - u.Position.Z;
        double hx = 0.5 * (b.X1 - b.X0), hy = 0.5 * (b.Y1 - b.Y0), wx = Math.Abs(c) * hx + Math.Abs(s) * hy, wy = Math.Abs(s) * hx + Math.Abs(c) * hy;
        double mx = at.X + c * x - s * y, my = at.Y + s * x + c * y;
        return new Aabb(mx - wx, my - wy, b.Z0 + rise, mx + wx, my + wy, b.Z1 + rise);
    }

    private int _swept, _sweptArchive;
    private bool _mapped;

    /// <summary>So much floor is on the map, or was once.</summary>
    private bool Mapped(MissionEvidence seen, double goal) => _mapped |= seen.MappedFloorArea >= goal;

    /// <summary>What the list says: never less than what was asked for, once that is done.</summary>
    private double Shown(MissionEvidence seen, double goal) => _mapped ? Math.Max(goal, seen.MappedFloorArea) : seen.MappedFloorArea;

    private Objective? LookAtArchive(MissionEvidence seen, IReadOnlyList<IRobot> units)
    {
        if (Archive is not { } b) return null;
        var (has, goal) = Swept(seen, b, units, ref _sweptArchive);
        ArchiveRead |= has >= goal;
        if (Kind == JobKind.Cabinet) return new Objective("Cabinet holds technical drawings", ArchiveRead, ArchiveRead ? 1 : 0, ArchiveRead ? "plans recovered" : "optional");
        return new Objective($"Scan drawings archive, {_archiveWay}", ArchiveRead, Math.Min(1, (double)has / goal), ArchiveRead ? "plans recovered" : $"optional, {has}/{goal}");
    }

    // ---------------------------------------------------------------- the signal

    /// <summary>Floor asked for round a transmitter [m²].</summary>
    public const double SignalArea = 60;
    /// <summary>A unit this near can tell what it is [m].</summary>
    public const double SourceReach = 0.9;
    /// <summary>So strong it can only be close by: the direction finder has it [dBm].</summary>
    public const double LockLevel = -44;
    /// <summary>Places where a hazard has to be measured before it counts as logged.</summary>
    public const int HazardMarks = 3;
    public IReadOnlyList<HazardKind> Wanted { get; private init; } = Array.Empty<HazardKind>();
    /// <summary>Somebody has been to the transmitter and knows what it is.</summary>
    public bool Traced { get; internal set; }
    private bool _locked;

    private static readonly string[] Sources =
    {
        "Emergency beacon, set off by hand. Battery changed recently", "Telephone relay. Line still open", "Number station on a tape loop. No operator", "Handset. Key taped down",
        "Seismic logger. Last event: today", "Unit beacon. Serial number struck off", "Door intercom. Somebody pressed it from inside", "Weather probe. Reports 21 °C, clear sky",
    };
    /// <summary>What sends down here.</summary>
    public string Source { get; private set; } = "";

    /// <summary>What an instrument has to say about a kind of hazard, for a list.</summary>
    public static string NameOf(HazardKind h) => h switch { HazardKind.Radiation => "radiation", HazardKind.Gas => "gas", _ => "magnetic field" };
    private static string ProbeFor(HazardKind h) => h switch { HazardKind.Radiation => "Geiger counter", HazardKind.Gas => "environment sensor", _ => "magnetometer" };

    private (List<Objective>, bool) JudgeSignal(MissionEvidence seen)
    {
        _locked |= seen.Signal > LockLevel;
        bool mapped = Mapped(seen, SignalArea), met = Traced && mapped;
        var l = new List<Objective>
        {
            new("Find signal source and identify it (R)", Traced, Traced ? 1 : 0, Traced ? "identified" : seen.Signal is { } dbm ? $"strongest {dbm:F0} dBm" : "no signal"),
            new($"Map {SignalArea:F0} m² of this level", mapped, Math.Min(1, Shown(seen, SignalArea) / SignalArea), $"{Shown(seen, SignalArea):F0}/{SignalArea:F0} m²"),
        };
        foreach (HazardKind h in Wanted)
        {
            int n = seen.Readings?.Invoke(h) ?? 0;
            met &= n >= HazardMarks;
            l.Add(new Objective($"Log {NameOf(h)} hazard with {ProbeFor(h)}", n >= HazardMarks, Math.Min(1, (double)n / HazardMarks), $"{Math.Min(n, HazardMarks)}/{HazardMarks} readings"));
        }
        return (l, met);
    }

    // ---------------------------------------------------------------- the training ground

    /// <summary>One thing the instructor says there.</summary>
    /// <param name="Say">The words themselves.</param>
    /// <param name="Task">What is to be done before it goes on, for the list (null: it goes on when the operator has read it).</param>
    /// <param name="Keys">The keys for it, in a line of their own.</param>
    public sealed record Lesson(string Id, string Say, string? Task = null, string? Keys = null);

    public static readonly IReadOnlyList<Lesson> Course = new Lesson[]
    {
        new("hello", "Welcome to the unmanned systems operator training grounds. This training covers the basics of drone controls, tasks and dangers."),
        new("view", "This is the operator view. Notice that nothing is here yet. Each drone has some form of sensors and sends what they measure by radio. The base station joins it all into one point cloud, the one you are about to see."),
        new("model", "This model represents your drone. It stands where the drone believes it is, in relation to the map it built. For this training you have a tracked one on loan. It is slow, but it does not fall over, and nothing down here can hurt it. A small training drone flies behind it and shows it as it really is, in the picture on the right. On a real job there is no such picture."),
        new("mouse", "First the view. Hold the left mouse button and drag: you walk round the drone, while the drone itself stays where it is. The wheel brings you closer and takes you further away.",
            "Turn the view and zoom (mouse)", "LEFT BUTTON + DRAG: turn the view. WHEEL: zoom."),
        new("spin", "To start a map, a good strategy is to first rotate on the spot. This goes for any type of drone. It also builds a picture of the entrance, which the map will use as a reference.",
            "Turn once around (C)", "C: one full turn. Q and E: turn by hand."),
        new("drive", "Now drive it. W is always forward for the drone, where its front points, no matter how you have turned the view. This goes for every drone you will ever have. As you move and scan more surfaces, they are added to the map.",
            "Drive 1 m by hand (W A S D)", "W: forward. S: back. A and D: turn. SHIFT: slowly. SHIFT + F: the view turns with the drone."),
        new("camera", "Below the training drone is the picture from your own camera. It has a small lamp and sees a few metres. Use the map to find your way, and the camera to see what a thing is.",
            null, "PAGE UP and PAGE DOWN: tilt the camera, sensors and weapons. F10: larger picture."),
        new("send", "You do not have to drive all the time. Click a place on the map with the right mouse button: the drone finds its own way there, round everything it has scanned so far. Any movement key gives it back to you.",
            "Send the drone 3 m from the entry (right click)", "RIGHT CLICK on the map: go there. A blue ring marks the place, a dashed line the way. F11: the map from straight above."),
        new("relay", "The line on the map is the link between the drone and the base station. Concrete walls block it, so you must use relays, which resend the signal. Drones also resend it for each other. Place a relay before the signal is gone, not after.",
            "Drop a relay (X)", "X: drop a relay."),
        new("anchor", "Relays do not move. The map uses them as fixed points, and that helps to keep it true to reality."),
        new("help", "You need not remember any of this. The squares at the bottom are the tools of the drone you are driving, each with its key. Rest the mouse on one and it says what it is for; a click does the same as the key.",
            null, "F9: list of all keys."),
        new("rollback", "You may notice that the point cloud is not entirely true to reality. When a drone gets knocked over, its sensors saturate, the odometry gets lost and the map falls apart. The best way to avoid it is prevention: keep enough overlap between scans. If it happens anyway, roll back the last few seconds of scans. Try it now.",
            "Roll back the scans (BACKSPACE)", "BACKSPACE: erase the last 5 seconds. C: turn around, so that the drone finds its place again."),
        new("cabinet", "Keep a good eye on the state of your map. It is your main tool as an operator. Now try to find the cabinet and scan it.",
            "Scan the cabinet", "It is somewhere in the dashed circle. Drop another relay at the next corner on the way. Drive up to it, closer than a metre, then look at it from another side."),
        new("home", "That is the main objective done. Now get back before your battery runs out. Before you extract, you may want to take a look at the modules and telemetry tabs. Your own first unit is a hopper. It moves by jumping and it can fall, but everything you have learned here works the same.",
            "Return to entry and extract (U twice)", "U at the entry: fresh battery. U again: extract. F6: modules. F7: telemetry."),
    };

    private static readonly int Escort = Index("model");
    private static int Index(string id) { for (int i = 0; i < Course.Count; i++) if (Course[i].Id == id) return i; return -1; }

    private int _step;
    /// <summary>What it asks for was done before it was asked: it is read all the same.</summary>
    private bool _early;
    private int _judged = -1;
    /// <summary>How far the units have turned since they were asked to [rad], and where they faced last.</summary>
    private double[] _turned = Array.Empty<double>(), _faced = Array.Empty<double>();

    /// <summary>What the instructor says now (null: not a training ground, or all said).</summary>
    public Lesson? Now => Kind == JobKind.Training && _step < Course.Count ? Course[_step] : null;
    /// <summary>Which one of how many.</summary>
    public (int At, int Of) Step => (_step + 1, Course.Count);
    /// <summary>It goes on when the operator says so (<see cref="Next"/>), not by something done.</summary>
    public bool Waits => Now is { } now && (now.Task is null || _early && _judged == _step && now.Id != "home");
    /// <summary>Nothing runs yet: it is still being told what one will see.</summary>
    public bool Held => Now is { Id: "hello" or "view" };
    /// <summary>The instructor's drone follows the unit and shows it as it is.</summary>
    public bool Escorted => Kind == JobKind.Training && _step >= Escort;

    /// <summary>The operator has read it.</summary>
    public bool Next()
    {
        if (!Waits) return false;
        _step++;
        return true;
    }

    private (List<Objective>, bool) JudgeCourse(MissionEvidence seen, IReadOnlyList<IRobot> units)
    {
        (int has, int goal) = Swept(seen, Cabinet, units, ref _swept);
        Turn();
        if (Now is { Task: not null } now)
        {
            bool did = Did(now.Id);
            if (_judged != _step) (_judged, _early) = (_step, did);
            else if (did && !_early) _step++;
        }
        var l = new List<Objective>();
        for (int i = 0; i < Course.Count && i <= _step; i++)
        {
            if (Course[i].Task is not { } task) continue;
            bool done = i < _step, scan = Course[i].Id == "cabinet";
            l.Add(new Objective(task, done, done ? 1 : scan ? Math.Min(1, (double)has / goal) : 0, done ? "done" : scan ? $"{has}/{goal}" : ""));
        }
        return (l, _step >= Course.Count - 1);

        void Turn()
        {
            bool first = _judged != _step || _faced.Length != units.Count;
            if (first) (_turned, _faced) = (new double[units.Count], new double[units.Count]);
            for (int i = 0; i < units.Count; i++)
            {
                Vec3 ahead = Mat3.FromQuat(units[i].Attitude) * new Vec3(1, 0, 0);
                double yaw = Math.Atan2(ahead.Y, ahead.X);
                if (!first) _turned[i] += Math.IEEERemainder(yaw - _faced[i], 2 * Math.PI);
                _faced[i] = yaw;
            }
        }

        bool Away(double far)
        {
            foreach (IRobot u in units) if (MathUtil.Hypot(u.Position.X - _spawn.X, u.Position.Y - _spawn.Y) > far) return true;
            return false;
        }

        bool Did(string id)
        {
            switch (id)
            {
                case "spin": return Array.Exists(_turned, t => Math.Abs(t) > 5.5);
                case "mouse": return seen.Looked;
                case "drive": return Away(1);
                case "send": return seen.Sent > 0 && Away(3);
                case "relay":
                    foreach (IRobot u in units) if (u.Radio is { Relays.Count: > 0 }) return true;
                    return false;
                case "rollback": return seen.Erased > 0;
                case "cabinet": return has >= goal;
                default: return false; // (out is out)
            }
        }
    }
}
