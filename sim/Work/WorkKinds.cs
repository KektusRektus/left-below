using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>How each kind of thing an arm works on is put together. The measures go with tools/models/make_work.py.</summary>
public static class WorkKinds
{
    /// <summary>Machines with a cover over something worth having: the opening's middle and the front [m], the housing (half of its
    /// width, how far back it goes, from and to what height), and what is found in it.</summary>
    /// <param name="Welds">How many of the cover's four fastenings are welds, at most.</param>
    private sealed record Housing(string Kind, string Name, double Middle, double Front, double Half, double Back, double Low, double High, int Welds, string[] Loot, (Vec3 At, Vec3 Size)[] More);

    private static readonly Housing[] Housings =
    {
        new("loader", "power unit", 0.150, 0.120, 0.150, 0.120, 0.0, 0.262, 1, new[] { "motor", "battery pack", "copper wire" }, new[] { (new Vec3(-0.09, -0.06, 0.285), new Vec3(0.03, 0.03, 0.05)) }),
        new("stalker", "sensor head", 0.130, 0.095, 0.145, 0.095, 0.0, 0.215, 1, new[] { "lens block", "gyroscope" }, new[] { (new Vec3(-0.12, -0.046, 0.27), new Vec3(0.02, 0.02, 0.11)) }),
        new("rigger", "cable drum", 0.125, 0.095, 0.135, 0.185, 0.0, 0.206, 1, new[] { "platinum contacts", "motor", "copper wire" }, Array.Empty<(Vec3, Vec3)>()),
        new("sentry", "gun post", 0.145, 0.085, 0.131, 0.060, 0.0, 0.226, 2, new[] { "circuit boards", "data core", "lens block" }, new[] { (new Vec3(0, -0.09, 0.15), new Vec3(0.12, 0.12, 0.30)) }),
        new("pump", "pump set", 0.150, 0.130, 0.150, 0.145, 0.0, 0.262, 1, new[] { "valve set", "motor", "copper wire" }, new[] { (new Vec3(0.21, -0.06, 0.20), new Vec3(0.16, 0.19, 0.40)) }),
        new("rack", "equipment rack", 0.170, 0.200, 0.220, 0.200, 0.0, 0.880, 0, new[] { "circuit boards", "platinum contacts", "data core" }, Array.Empty<(Vec3, Vec3)>()),
    };
    public static readonly string[] Machines = Array.ConvertAll(Housings, h => h.Kind);

    /// <summary>Width and depth of a machine's place on the floor, and how far its front is before its middle [m].</summary>
    public static (double Width, double Depth, double Front, double Height) Footprint(string kind)
    {
        if (Array.Find(Housings, x => x.Kind == kind) is not { } h) return kind == "cabinet" ? (0.46, 0.40, 0.20, 0.66) : (0.30, 0.30, 0.15, 0.30);
        double half = kind == "pump" ? 0.30 : h.Half;
        return (2 * half, h.Front + h.Back + (kind == "rack" ? 0.05 : 0), h.Front, h.High);
    }

    /// <summary>Everything there is to work on, for a recogniser: its kind, what the operator reads and what an arm has to have for it.
    /// Kept in records by its number: only ever add at the end (31 at most).</summary>
    public static readonly (string Kind, string Name, HandTool Needs)[] Sorts =
    {
        ("", "", HandTool.Gripper), ("wall", "bricked-up doorway", HandTool.Saw), ("circuit", "door circuit", HandTool.Gripper), ("cabinet", "filing cabinet", HandTool.Gripper), ("letter", "letter", HandTool.Gripper),
        ("loader", "power unit", HandTool.Driver), ("stalker", "sensor head", HandTool.Driver), ("rigger", "cable drum", HandTool.Driver), ("sentry", "gun post", HandTool.Driver), ("pump", "pump set", HandTool.Driver), ("rack", "equipment rack", HandTool.Driver),
        (ServiceKinds.Battery, "battery change", HandTool.Gripper), (ServiceKinds.Reload, "weapon loading", HandTool.Gripper), (ServiceKinds.Repair, "hull repair", HandTool.Gripper),
        ("cut", "concrete wall", HandTool.Saw), (TrapKinds.Bars, "rebar trap", HandTool.Shears), (TrapKinds.Vines, "vines", HandTool.Cutters),
        ("furniture", "furniture", HandTool.Saw),
    };
    public static byte SortOf(WorkPiece w) => SortOf(w.Plain ? "cut" : w.Kind);
    public static byte SortOf(string kind) => (byte)Math.Max(0, Array.FindIndex(Sorts, s => s.Kind == kind));

    /// <summary>The box round all of it, in its own frame: middle and half its size [m].</summary>
    public static (Vec3 Middle, Vec3 Half) Bounds(WorkPiece w)
    {
        if (w.Spread)
        {
            Vec3 lo = new(1e9, 1e9, 1e9), hi = lo * -1;
            foreach (Joint j in w.Joints)
                if (!j.Done) foreach (Vec3 p in j.Path) (lo, hi) = (new(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z)), new(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z)));
            return lo.X > hi.X ? (w.Centre, new Vec3(0.1, 0.1, 0.1)) : ((lo + hi) * 0.5, (hi - lo) * 0.5 + new Vec3(0.03, 0.03, 0.03));
        }
        if (w.Plain) return (new Vec3(0, 0, BlockHigh / 2), new Vec3(BlockWide / 2, w.Thick / 2 + 0.01, BlockHigh / 2));
        if (w.Kind == "wall") return (new Vec3(0, 0, WallHigh / 2), new Vec3(WallWide / 2, WallThick / 2 + 0.02, WallHigh / 2));
        if (w.Kind == "circuit") return (new Vec3(0, 0, CircuitSize.Z / 2), CircuitSize * 0.5 + new Vec3(0, 0.03, 0));
        if (w.Service) return (new Vec3(0, 0, ServiceKinds.Size.Z / 2), ServiceKinds.Size with { Z = ServiceKinds.Size.Z / 2 });
        if (w.Carving is not null) return (new Vec3(0, 0, 0.32), new Vec3(0.37, w.Thick / 2 + 0.02, 0.32));
        if (w.Kind == "letter") return (Vec3.Zero, new Vec3(0.05, 0.03, 0.05));
        var (wide, depth, front, high) = Footprint(w.Kind);
        return (new Vec3(0, front - depth / 2, high / 2), new Vec3(wide / 2, depth / 2 + 0.02, high / 2));
    }

    private const double OpenHalf = 0.100, OpenTall = 0.065, Hollow = 0.110;

    /// <summary>A cable or a hose from one place over another to a third.</summary>
    private static Joint Wire(Vec3 a, Vec3 b, Vec3 c, int paint, double thick, int behind, int liveBy = -1, Peril peril = Peril.Current)
    {
        var path = new Vec3[9];
        for (int i = 0; i < path.Length; i++) { double t = i / 8.0; path[i] = a * ((1 - t) * (1 - t)) + b * (2 * t * (1 - t)) + c * (t * t); }
        return new Joint { Kind = JointKind.Cable, At = path[4], Path = path, Radius = thick, Paint = Paint(paint), Behind = behind, LiveBy = liveBy, Peril = peril };
    }

    /// <summary>A machine with a cover, and behind it what every kind has in another way: a bar on studs, a board, bands under tension, a belt,
    /// hoses, cards. The seed says which way round it is built, how it is fastened and what is in it.</summary>
    /// <param name="floor">How far down: the better things are found there.</param>
    public static WorkPiece Machine(string kind, Vec3 at, double yaw, int seed, int floor = 0)
    {
        Housing h = Array.Find(Housings, x => x.Kind == kind) ?? throw new ArgumentException(kind);
        var rng = new Rng(unchecked(seed * 31 + 977));
        double z = h.Middle, y = h.Front;
        // what is in it: the first is common, the last rare
        var can = new List<SalvageKind>();
        foreach (string n in h.Loot) if (SalvageKind.Named(n) is { } k && k.Deep <= floor + 1) can.Add(k);
        SalvageKind loot = can[Math.Min(can.Count - 1, (int)(rng.NextDouble() * rng.NextDouble() * 1.35 * can.Count))];

        var joints = new List<Joint>();
        const int cover = 0;
        int welds = h.Welds == 0 ? 0 : h.Welds == 2 ? 2 : rng.NextDouble() < 0.5 ? 2 : 0;
        // which way round it is built, and which of the upper screws somebody has lost
        double s = rng.NextDouble() < 0.5 ? 1 : -1;
        int lost = kind != "rack" && rng.NextDouble() < 0.4 ? (rng.NextDouble() < 0.5 ? 1 : -1) : 0;
        foreach (int up in new[] { 1, -1 })
            foreach (int side in new[] { -1, 1 })
            {
                if (up > 0 && side == lost || up < 0 && kind == "rack") continue; // (a rack's cover stands on pins)
                if (up < 0 && welds > 0) joints.Add(new Joint { Kind = JointKind.Weld, At = new Vec3(side * 0.116, y + 0.006, z + 0.030), To = new Vec3(side * 0.116, y + 0.006, z - 0.030), Cut = new double[8] });
                else joints.Add(new Joint { Kind = JointKind.Screw, At = new Vec3(side * 0.102, y + 0.0106, z + up * 0.057) });
            }
        var parts = new List<WorkPart>
        {
            new()
            {
                Role = PartRole.Cover, Name = "cover", Model = ("housings", "lid_" + kind), Seat = new Vec3(0, y, z), Travel = 0.03, Friction = 5, Grip = new Vec3(0, 0.025, 0.004), GripHalf = 0.028, HeldBy = Range(0, joints.Count),
                Solids = new[] { (new Vec3(0, 0.006, 0), new Vec3(0.232, 0.008, 0.158)) },
            },
        };
        // the find stands to one side, against the back
        double top = loot.Size.Z;
        Vec3 seat = new(-s * 0.028, y - Math.Max(0.062, 0.107 - loot.Size.Y / 2), z - OpenTall);
        var held = new List<int>();
        int behind = cover;
        const double column = 0.068, strip = 0.042;
        void Switch(string name, string model, double up, double friction) => parts.Add(new()
        {
            Role = PartRole.Isolator, Name = name, Model = ("insides", model), Seat = new Vec3(s * column, y - 0.058, z + up), Travel = 0.030, Friction = friction, Stays = true, Grip = new Vec3(0, 0.030, 0), GripHalf = 0.020, Behind = cover,
        });
        void Lead(int side, int paint, double thick, int liveBy, Peril peril)
        {
            Vec3 a = new(seat.X + side * 0.036, y - 0.105, z + 0.046), b = new(seat.X + side * 0.036, y - 0.030, z + 0.040), c = new(seat.X + side * 0.34 * loot.Size.X, seat.Y, seat.Z + 0.9 * top);
            held.Add(joints.Count);
            joints.Add(Wire(a, b, c, paint, thick, behind, liveBy, peril));
        }
        switch (kind)
        {
            case "loader": // a main switch, then a copper bar on two studs across everything
                Switch("main switch", "knife", -0.026, 8);
                foreach (int side in new[] { -1, 1 }) joints.Add(new Joint { Kind = JointKind.Screw, At = new Vec3(side * 0.075, y - 0.018, z + strip), Behind = cover, LiveBy = 1 });
                parts.Add(new() { Role = PartRole.Piece, Name = "copper bar", Model = ("insides", "busbar"), Seat = new Vec3(0, y - 0.022, z + strip), Travel = 0.025, Friction = 4, Grip = new Vec3(0, 0.012, 0), GripHalf = 0.020, Behind = cover, HeldBy = new[] { joints.Count - 2, joints.Count - 1 } });
                behind = 2;
                break;
            case "stalker": // the camera's board, on a ribbon; what is behind it hangs on one or two thin leads
                joints.Add(Wire(new Vec3(s * 0.094, y - 0.060, z - 0.040), new Vec3(s * 0.096, y - 0.016, z - 0.030), new Vec3(s * 0.070, y - 0.012, z - 0.024), 0xB8B4A8, 0.0040, cover));
                parts.Add(new() { Role = PartRole.Piece, Name = "camera board", Model = ("insides", "board"), Seat = new Vec3(0, y - 0.016, z), Travel = 0.020, Friction = 5, Grip = new Vec3(0, 0.010, -0.018), GripHalf = 0.018, Behind = cover, HeldBy = new[] { joints.Count - 1 } });
                behind = 1;
                Lead((int)s, 0xC9A24A, 0.0022, -1, Peril.Current);
                if (rng.NextDouble() < 0.5) Lead((int)-s, 0xD9D8D0, 0.0022, -1, Peril.Current);
                break;
            case "rigger": // the drum is wound up: a brake, and one or two steel bands
                Switch("brake", "brake", -0.026, 10);
                int bands = loot.Size.Z < 0.06 && rng.NextDouble() < 0.6 ? 2 : 1;
                for (int i = 0; i < bands; i++)
                {
                    double at_ = i == 0 ? z - 0.030 : z + 0.036, x = i == 0 ? seat.X : -seat.X;
                    held.Add(joints.Count);
                    joints.Add(new Joint { Kind = JointKind.Weld, At = new Vec3(x, y - 0.004, at_ + 0.010), To = new Vec3(x, y - 0.004, at_ - 0.010), Cut = new double[4], Behind = cover, LiveBy = 1, Peril = Peril.Spring, Band = ("insides", "strap", "strap_cut") });
                }
                break;
            case "sentry": // the belt out of the way, a safety pin, the trigger's leads
                Switch("safety pin", "pin", -0.030, 6);
                parts.Add(new() { Role = PartRole.Piece, Name = "ammunition belt", Model = ("insides", "belt"), Seat = new Vec3(0, y - 0.034, z + strip), Travel = 0.045, Friction = 7, Grip = new Vec3(0, 0.032, 0.004), GripHalf = 0.018, Behind = cover });
                behind = 2;
                Lead(-1, 0xB01C14, 0.0030, 1, Peril.Round);
                Lead(1, 0x2E6B3C, 0.0030, 1, Peril.Round);
                break;
            case "pump": // a cock to close, a filter in front of two hoses
                Switch("valve", "valve", -0.036, 9);
                parts.Add(new() { Role = PartRole.Piece, Name = "filter", Model = ("insides", "filter"), Seat = new Vec3(s * column, y - 0.052, z + 0.028), Travel = 0.050, Friction = 6, Grip = new Vec3(0, 0.044, 0), GripHalf = 0.010, Behind = cover });
                behind = 2;
                Lead(-1, 0x1E1E20, 0.0062, 1, Peril.Steam);
                Lead(1, 0x2C4F86, 0.0062, 1, Peril.Steam);
                break;
            default: // two or three cards on edge; behind them what feeds the rest
                int cards = 2 + (rng.NextDouble() < 0.5 ? 1 : 0);
                for (int i = 0; i < cards; i++)
                    parts.Add(new() { Role = PartRole.Piece, Name = $"card {i + 1}", Model = ("insides", i switch { 0 => "card_a", 1 => "card_b", _ => "card_c" }), Seat = new Vec3(s * (0.048 + 0.018 * i), y - 0.062, z), Travel = 0.050, Friction = 5, Grip = new Vec3(0, 0.052, 0), GripAlong = Vec3.UnitZ, GripHalf = 0.018, Behind = cover });
                for (int i = 1; i < cards; i++) { behind = 1 + i; Lead(i == 1 ? (int)s : (int)-s, i == 1 ? 0xD2A319 : 0x2A2A2C, 0.0032, -1, Peril.Current); }
                behind = 1;
                break;
        }
        parts.Add(new()
        {
            Role = PartRole.Loot, Name = loot.Name, Model = ("finds", loot.Name), Seat = seat, Travel = 0.075, Friction = 6, Grip = new Vec3(0, Math.Min(0.045, loot.Size.Y / 2), 0.55 * top), GripHalf = 0.3 * loot.Size.X,
            HeldBy = held.ToArray(), Behind = behind, Loot = loot,
        });
        double w = h.Half, deep = y + h.Back;
        var solids = new List<(Vec3, Vec3)>
        {
            (new Vec3(0, (y - Hollow - 0.006 - h.Back) / 2, (h.Low + h.High) / 2), new Vec3(2 * w, Math.Max(0.02, deep - Hollow - 0.006), h.High - h.Low)),
            (new Vec3(0, y - Hollow / 2, (h.High + z + OpenTall) / 2), new Vec3(2 * w, Hollow, h.High - z - OpenTall)),
            (new Vec3(0, y - Hollow / 2, (h.Low + z - OpenTall) / 2), new Vec3(2 * w, Hollow, z - OpenTall - h.Low)),
        };
        foreach (int side in new[] { -1, 1 }) solids.Add((new Vec3(side * (w + OpenHalf) / 2, y - Hollow / 2, z), new Vec3(w - OpenHalf, Hollow, 2 * OpenTall)));
        solids.AddRange(h.More);
        return new WorkPiece
        {
            Kind = kind, Name = h.Name, At = at, Turn = Mat3.FromYawPitchRoll(yaw, 0, 0), Joints = joints, Parts = parts, Fixed = new[] { ("housings", kind, Vec3.Zero) }, Solids = solids,
            AutoTime = 6 + 1.2 * (joints.Count + parts.Count), Reach = kind == "rack" ? 0.62 : 0.45, Centre = new Vec3(0, 0, kind == "rack" ? 0.44 : 0.17),
        };
    }

    private static int Paint(int rgb) => rgb | 1 << 24;
    private static int[] Range(int from, int count)
    {
        var l = new int[count];
        for (int i = 0; i < count; i++) l[i] = from + i;
        return l;
    }

    // ---------------------------------------------------------------- papers

    /// <summary>A filing cabinet: the lowest drawer comes out, and out of it the folder with the red tab.</summary>
    public static WorkPiece Cabinet(Vec3 at, double yaw)
    {
        const double f = 0.198, low = 0.128;
        var parts = new WorkPart[]
        {
            new() { Role = PartRole.Drawer, Name = "drawer", Model = ("papers", "drawer"), Seat = new Vec3(0, f, low), Travel = 0.19, Friction = 5, Stays = true, Grip = new Vec3(0, 0.025, -0.022), GripHalf = 0.05 },
            new() { Role = PartRole.Paper, Name = "folder", Model = ("papers", "folder"), Seat = new Vec3(0, f + 0.19 - 0.075, low - 0.075), Way = Vec3.UnitZ, Travel = 0.10, Friction = 1.5, Grip = new Vec3(0, 0, 0.178), GripHalf = 0.035, Behind = 0, Loot = SalvageKind.Files },
        };
        return new WorkPiece
        {
            Kind = "cabinet", Name = "filing cabinet", At = at, Turn = Mat3.FromYawPitchRoll(yaw, 0, 0), Parts = parts, ByHand = true, AutoTime = 6, Reach = 0.62, Centre = new Vec3(0, 0.05, 0.33),
            Fixed = new[] { ("papers", "cabinet", Vec3.Zero), ("papers", "drawer", new Vec3(0, f, 0.332)), ("papers", "drawer", new Vec3(0, f, 0.536)) },
            Solids = new (Vec3, Vec3)[]
            {
                (new Vec3(0, 0, 0.445), new Vec3(0.46, 0.41, 0.43)), (new Vec3(0, -0.19, 0.115), new Vec3(0.46, 0.02, 0.23)), (new Vec3(0, 0, 0.015), new Vec3(0.46, 0.40, 0.03)),
                (new Vec3(-0.222, 0, 0.13), new Vec3(0.016, 0.40, 0.20)), (new Vec3(0.222, 0, 0.13), new Vec3(0.016, 0.40, 0.20)),
            },
        };
    }

    /// <summary>A letter in a pocket. It goes where the pocket goes (<see cref="WorkPiece.At"/>); pulled too hard it tears.</summary>
    public static WorkPiece Letter(Vec3 at, Mat3 turn) => new()
    {
        Kind = "letter", Name = "pocket", At = at, Turn = turn, ByHand = true, AutoTime = 4, Reach = 0.16, Centre = Vec3.Zero,
        Parts = new WorkPart[] { new() { Role = PartRole.Paper, Name = "letter", Model = ("papers", "envelope"), Way = Vec3.UnitY, Travel = 0.09, Friction = 1.2, Grip = new Vec3(0, 0.012, 0), GripHalf = 0.032, Loot = SalvageKind.Letter, Tears = 9 } },
    };

    // ---------------------------------------------------------------- the circuit of a locked door

    public static readonly Vec3 CircuitSize = new(0.24, 0.11, 0.30);

    /// <summary>The box beside a door that has no current. Its back is on the wall 55 mm behind <paramref name="at"/>.</summary>
    /// <param name="door">Which door it opens.</param>
    public static WorkPiece Circuit(Vec3 at, double yaw, int door)
    {
        const double back = -0.044;
        const int cover = 0, burnt = 1;
        Vec3 clip = new(-0.052, back + 0.008, 0.214), spare = new(0.052, back + 0.008, 0.214), socket = new(-0.060, back + 0.006, 0.045);
        Vec3 grip = new(0, 0.022, 0);
        return new WorkPiece
        {
            Kind = "circuit", Name = "door circuit", At = at, Turn = Mat3.FromYawPitchRoll(yaw, 0, 0), ByHand = true, AutoTime = 10, Reach = 0.26, Centre = new Vec3(0, 0, 0.15), Of = door,
            Fixed = new[] { ("circuit", "box", Vec3.Zero), ("fittings", "clip", clip), ("fittings", "clip", spare), ("fittings", "socket", socket) },
            Parts = new WorkPart[]
            {
                new() { Role = PartRole.Cover, Name = "cover", Model = ("circuit", "cover"), Seat = new Vec3(0, 0.055, 0.15), Travel = 0.02, Friction = 7, Grip = new Vec3(0, 0.023, -0.040), GripHalf = 0.034, Solids = new[] { (new Vec3(0, 0.003, 0), new Vec3(0.236, 0.006, 0.296)) } },
                new() { Role = PartRole.Burnt, Name = "burnt fuse", Model = ("fittings", "fuse_burnt"), Seat = clip, Travel = 0.025, Friction = 6, Grip = grip, GripHalf = 0.008, Behind = cover },
                new() { Role = PartRole.Fuse, Name = "spare fuse", Model = ("fittings", "fuse"), Seat = spare, Travel = 0.025, Friction = 4, Grip = grip, GripHalf = 0.008, Behind = cover, Socket = clip, SocketBehind = burnt },
                new() { Role = PartRole.Plug, Name = "plug", Model = ("fittings", "plug"), Seat = new Vec3(0.045, -0.014, 0.100), Travel = 0.012, Friction = 1, Grip = new Vec3(0, 0.030, 0), GripHalf = 0.009, Behind = cover, Socket = socket + new Vec3(0, 0.006, 0), Lead = new Vec3(0.020, -0.034, 0.100) },
            },
            Solids = new (Vec3, Vec3)[]
            {
                (new Vec3(0, -0.050, 0.15), new Vec3(0.24, 0.012, 0.30)), (new Vec3(-0.116, 0, 0.15), new Vec3(0.008, 0.11, 0.30)), (new Vec3(0.116, 0, 0.15), new Vec3(0.008, 0.11, 0.30)),
                (new Vec3(0, 0, 0.004), new Vec3(0.24, 0.11, 0.008)), (new Vec3(0, 0, 0.296), new Vec3(0.24, 0.11, 0.008)),
            },
        };
    }

    // ---------------------------------------------------------------- a bricked-up doorway

    /// <summary>A bricked-up doorway: its size, and the block that can be sawn out of it [m].</summary>
    public const double WallWide = 1.0, WallHigh = 2.0, WallThick = 0.12, BlockWide = 0.8, BlockHigh = 0.648;
    /// <summary>An arm takes this long over a bricked-up doorway, and over the usual wall between two rooms [s].</summary>
    private const double WeakTime = 48, PlainTime = 80, MeshTime = 14;
    /// <summary>The usual wall between two rooms, and the thickest a saw gets through [m].</summary>
    public const double PlainThick = 0.75, MostThick = 1.25;

    /// <summary>Three lines round a block, and the bars that cross them.</summary>
    /// <param name="skin">The surface is this far from the middle of the wall [m].</param>
    /// <param name="low">How high the bars are that cross the lines at the sides [m].</param>
    /// <param name="upright">Two more cross the one on top.</param>
    private static List<Joint> Outline(double skin, double[] low, bool upright)
    {
        const double w = BlockWide / 2, h = BlockHigh;
        var o = new Vec3(0, skin, 0);
        Joint Line(Vec3 a, Vec3 b) => new() { Kind = JointKind.Seam, At = a + o, To = b + o, Deep = 0.075, Cut = new double[(int)Math.Round((b - a).Length / 0.025)] };
        Joint Bar(int line, Vec3 at, Vec3 along) => new() { Kind = JointKind.Bar, At = at + o - new Vec3(0, 0.012, 0), Across = line, Path = new[] { at + o - new Vec3(0, WorkPiece.BarDeep, 0) - along * 0.05, at + o - new Vec3(0, WorkPiece.BarDeep, 0) + along * 0.05 }, Radius = 0.006, Paint = Paint(0x6B3E26) };
        var l = new List<Joint> { Line(new Vec3(-w, 0, 0.02), new Vec3(-w, 0, h)), Line(new Vec3(-w, 0, h), new Vec3(w, 0, h)), Line(new Vec3(w, 0, h), new Vec3(w, 0, 0.02)) };
        foreach (double z in low) l.Add(Bar(0, new Vec3(-w, 0, z), Vec3.UnitX));
        if (upright) foreach (double x in new[] { -MeshX, MeshX }) l.Add(Bar(1, new Vec3(x, 0, h), Vec3.UnitZ));
        foreach (double z in low) l.Add(Bar(2, new Vec3(w, 0, z), Vec3.UnitX));
        return l;
    }

    /// <summary>The upright bars of a mesh are this far from its middle, the level ones at these heights, and those are cut this far from the middle [m].</summary>
    internal const double MeshX = 0.17, MeshCut = 0.345;
    internal static readonly double[] MeshZ = { 0.28, 0.48 };
    /// <summary>A wall this thick has a mesh on both sides, a thinner one has one [m].</summary>
    private const double TwoMeshes = 0.30;

    /// <summary>A piece of any wall of the building, as wide as a bricked-up doorway and just higher than the block that is sawn out of it. It
    /// takes longer, the thicker it is.</summary>
    /// <param name="at">On the floor in the middle of the wall.</param>
    /// <param name="blind">There is rock behind it: the block will not come out.</param>
    public static WorkPiece Cut(Vec3 at, double yaw, double thick, bool blind)
    {
        const double w = BlockWide / 2, h = BlockHigh, side = (WallWide - BlockWide) / 2;
        double ease = 1.3 / (0.7 + 0.8 * (blind ? PlainThick : thick));
        List<Joint> l = Outline(thick / 2 + 0.0005, MeshZ, false);
        // where it breaks is another place in every wall, and always the same in this one
        var rng = new Rng(unchecked((int)Math.Round(at.X * 40) * 7919 + (int)Math.Round(at.Y * 40) * 104729 + 17));
        var spots = new List<Vec3>();
        for (int n = 3 + (int)(2 * rng.NextDouble()), tries = 0; spots.Count < n && tries < 200; tries++)
        {
            var s = new Vec3(0.27 * (2 * rng.NextDouble() - 1), thick / 2 + 0.0005, 0.25 + 0.28 * rng.NextDouble());
            if (spots.TrueForAll(o => (o - s).Length > 0.17)) spots.Add(s);
        }
        foreach (Vec3 s in spots) l.Add(new Joint { Kind = JointKind.Spot, At = s });
        int front = l.Count;
        var parts = new List<WorkPart> { new() { Role = PartRole.Block, Name = "block", HeldBy = Range(0, front), Solids = new[] { (new Vec3(0, 0, h / 2), new Vec3(BlockWide, thick, h)) } } };
        // the bars at the back lie behind those at the front: where the saw left those out it left these out too
        if (thick > TwoMeshes && !blind)
        {
            foreach (int s in new[] { -1, 1 })
                foreach (double z in MeshZ)
                {
                    var p = new Vec3(s * MeshCut, -(thick / 2 - WorkPiece.BarDeep), z);
                    l.Add(new Joint { Kind = JointKind.Bar, At = p, Behind = 0, Free = true, Path = new[] { p - new Vec3(0.035, 0, 0), p + new Vec3(0.035, 0, 0) }, Radius = 0.006, Paint = Paint(0x6B3E26) });
                }
            parts.Add(new() { Role = PartRole.Mesh, Name = "mesh", HeldBy = Range(front, 4), Behind = 0 });
        }
        Joint[] joints = l.ToArray();
        return new WorkPiece
        {
            Kind = "wall", Name = "concrete wall", At = at, Turn = Mat3.FromYawPitchRoll(yaw, 0, 0), Joints = joints, TwoSided = true, Plain = true, Blind = blind, Thick = thick, Ease = ease, AutoTime = PlainTime / ease * (blind ? 0.25 : 1),
            Reach = 0.75 + thick / 2, Centre = new Vec3(0, 0, 0.35), Stuff = Materials.Concrete,
            Parts = parts, BackTime = parts.Count > 1 ? MeshTime : 0,
            Solids = new (Vec3, Vec3)[]
            {
                (new Vec3(-w - side / 2, 0, h / 2), new Vec3(side, thick, h)), (new Vec3(w + side / 2, 0, h / 2), new Vec3(side, thick, h)), (new Vec3(0, 0, h + CutOver / 2), new Vec3(WallWide, thick, CutOver)),
            },
        };
    }
    /// <summary>So much of the wall over the block belongs to it [m].</summary>
    internal const double CutOver = 0.10;

    /// <param name="locker">Something stands behind it on this side (-1, 1 across), 0: nothing.</param>
    public static WorkPiece Wall(Vec3 at, double yaw, int locker)
    {
        double w = BlockWide / 2, h = BlockHigh, side = (WallWide - BlockWide) / 2;
        Joint[] joints = Outline(WallThick / 2 + 0.0045, new[] { 0.30 }, true).ToArray(); // (bricks stand out a little)
        var parts = new List<WorkPart>
        {
            new() { Role = PartRole.Block, Name = "block", Model = ("brickwork", "block"), HeldBy = Range(0, joints.Length), Solids = new[] { (new Vec3(0, 0, h / 2), new Vec3(BlockWide, WallThick, h)) } },
        };
        if (locker != 0)
            parts.Add(new() { Role = PartRole.Bystander, Name = "locker", Model = ("brickwork", "locker"), Seat = new Vec3(locker * 0.29, -0.28, 0), Turned = Mat3.FromYawPitchRoll(Math.PI, 0, 0), Solids = new[] { (new Vec3(0, 0, 0.525), new Vec3(0.38, 0.31, 1.05)), (new Vec3(0, 0.155 + 0.525, 0.155), new Vec3(0.38, 1.05, 0.31)) } }); // (standing, lying)
        return new WorkPiece
        {
            Kind = "wall", Name = "bricked-up doorway", At = at, Turn = Mat3.FromYawPitchRoll(yaw, 0, 0), Joints = joints, Parts = parts, TwoSided = true, AutoTime = WeakTime, Ease = 1.6, Thick = WallThick, Reach = 1.35, Centre = new Vec3(0, 0, 0.9), Stuff = Materials.Brick,
            Fixed = new[] { ("brickwork", "wall", Vec3.Zero) },
            Solids = new (Vec3, Vec3)[]
            {
                (new Vec3(-w - side / 2, 0, h / 2), new Vec3(side, WallThick, h)), (new Vec3(w + side / 2, 0, h / 2), new Vec3(side, WallThick, h)), (new Vec3(0, 0, (WallHigh + h) / 2), new Vec3(WallWide, WallThick, WallHigh - h)),
            },
        };
    }
}
