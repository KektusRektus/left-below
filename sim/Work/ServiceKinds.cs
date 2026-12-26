using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Payloads;

namespace LeftBelow.Sim.Work;

/// <summary>What a unit holds out on a tray to be looked after by hand: its battery, its broken electronics, a weapon to be loaded, each in
/// its own way. New things stand on the right of the tray as the arm sees it (x &lt; 0), old ones go to the left. Fingers are
/// enough for all of it.</summary>
public static class ServiceKinds
{
    public const string Battery = "battery", Reload = "reload", Repair = "repair";
    /// <summary>Half of a tray and how high it is [m].</summary>
    public static readonly Vec3 Size = new(0.13, 0.06, 0.19);

    private const string File = "service";
    private static readonly Vec3 Bin = new(0.088, -0.005, 0.085);

    /// <summary>One of them somewhere for practice: its foot there, its front that way.</summary>
    public static WorkPiece Stand(WorkPiece w, Vec3 at, double yaw)
    {
        (w.At, w.Turn) = (at, Mat3.FromYawPitchRoll(yaw, 0, 0));
        return w;
    }

    private static WorkPiece Tray(string kind, string name, WorkPart[] parts, params (string, Vec3)[] stand)
    {
        var fixed_ = new List<(string, string, Vec3)> { (File, "tray", Vec3.Zero) };
        foreach (var (body, at) in stand) fixed_.Add((File, body, at));
        return new WorkPiece { Kind = kind, Name = name, Service = true, ByHand = true, AutoTime = 8, Reach = 0.20, Centre = new Vec3(0, 0, 0.09), Parts = parts, Fixed = fixed_ };
    }

    private static WorkPart New(string name, string body, Vec3 seat, Vec3 grip, Vec3 socket, int behind = -1, string fits = "", bool sinks = false, double half = 0.012, int[]? after = null, PartRole role = PartRole.Fuse) => new()
    {
        Role = role, Name = name, Model = (File, body), Seat = seat, Grip = grip, GripHalf = half, Travel = 0.022, Friction = 3, Socket = socket, SocketBehind = behind, Fits = fits, Sinks = sinks, After = after ?? Array.Empty<int>(),
    };

    private static WorkPart Old(string name, string body, Vec3 seat, Vec3 grip, int behind, Vec3? to = null) => new()
    {
        Role = PartRole.Burnt, Name = name, Model = (File, body), Seat = seat, Grip = grip, GripHalf = 0.012, Travel = 0.025, Friction = 5, Behind = behind, Socket = to ?? Bin, Sinks = to is null,
    };

    /// <summary>Something on a slide that is pulled, and pushed back in at the end if it shuts.</summary>
    private static WorkPart Slide(string name, string body, Vec3 seat, Vec3 grip, bool shuts, int[]? after = null, Vec3? way = null) => new()
    {
        Role = PartRole.Isolator, Name = name, Model = (File, body), Seat = seat, Grip = grip, GripHalf = 0.015, Travel = 0.030, Friction = 5, Stays = true, Shuts = shuts, Needed = !shuts, After = after ?? Array.Empty<int>(), Way = way ?? Vec3.UnitY,
    };

    /// <summary>The contact block comes off, the packs change places, and it goes back on.</summary>
    public static WorkPiece ForBattery(SpareKind size)
    {
        string s = size.Id[^1..];
        double deep = s == "s" ? 0.015 : s == "m" ? 0.0225 : 0.0275;
        Vec3 grip = new(0, deep + 0.018, 0), bay = new(0, -0.005, 0.070);
        return Tray(Battery, "battery change", new[]
        {
            Slide("contact block", "contacts", new Vec3(0, -0.005, 0.150), new Vec3(0, 0.040, 0), true),
            Old("old battery", "pack_old_" + s, bay, grip, 0, bay with { X = 0.088 }),
            New("new battery", "pack_new_" + s, bay with { X = -0.088 }, grip, bay, 1, role: PartRole.Fuse),
        }, ("bay", Vec3.Zero));
    }

    /// <summary>A torn plate off, the burnt board behind it out, a new one in and plugged, a new plate on.</summary>
    public static WorkPiece ForRepair()
    {
        Vec3 hole = new(0, 0.022, 0.100), slot = new(0, -0.030, 0.100);
        return Tray(Repair, "hull repair", new[]
        {
            Old("torn plate", "plate_torn", hole, new Vec3(0, 0.018, 0), -1),
            Old("burnt board", "board_burnt", slot, new Vec3(0, 0.026, 0.020), 0),
            New("new board", "board", new Vec3(-0.088, -0.030, 0.050), new Vec3(0, 0.026, 0.020), slot, 1),
            new WorkPart
            {
                Role = PartRole.Plug, Name = "plug", Model = (File, "plug"), Seat = new Vec3(0, 0.010, 0.026), Grip = new Vec3(0, 0.014, 0), GripHalf = 0.008, Travel = 0.012, Friction = 1, After = new[] { 2 },
                Socket = new Vec3(0, -0.020, 0.086), Lead = new Vec3(0.040, -0.045, 0.030),
            },
            New("new plate", "plate", new Vec3(-0.088, 0.000, 0.143), new Vec3(0, 0.018, 0), hole, 0, after: new[] { 3 }),
        }, ("hull", Vec3.Zero), ("bin", Vec3.Zero));
    }

    /// <summary>A weapon or a holder is loaded with so many pieces.</summary>
    public static WorkPiece ForLoading(SpareKind what, int pieces)
    {
        var parts = new List<WorkPart>();
        int[] All() { var l = new int[parts.Count]; for (int i = 0; i < l.Length; i++) l[i] = i; return l; }
        switch (what.Use)
        {
            case SpareUse.Shells:
                // one by one through the gate, then the pump back and forth
                for (int i = 0; i < Math.Min(5, pieces); i++) parts.Add(New("shell", "shell", new Vec3(-0.085, 0, 0.026 + 0.034 * i), new Vec3(0, 0.026, 0), new Vec3(0, -0.010, 0.085), sinks: true, half: 0.004));
                parts.Add(Slide("pump", "pump", new Vec3(0.070, -0.005, 0.085), new Vec3(0, 0.040, 0), true, All()));
                return Tray(Reload, "shotgun loading", parts.ToArray(), ("gate", Vec3.Zero), ("shell_rack", Vec3.Zero));
            case SpareUse.Belt:
                // the cover up, the box out and a full one in, the end of its belt into the feed, the cover down
                parts.Add(Slide("feed cover", "cover", new Vec3(0, 0, 0.128), new Vec3(0, 0.046, 0.004), true, way: Vec3.UnitZ));
                parts.Add(Old("empty box", "box_empty", new Vec3(0, -0.005, 0.048), new Vec3(0, 0.040, 0), 0));
                parts.Add(New("full box", "box_full", new Vec3(-0.088, -0.005, 0.048), new Vec3(0, 0.040, 0), new Vec3(0, -0.005, 0.048), 1));
                parts.Add(new WorkPart
                {
                    Role = PartRole.Plug, Name = "belt end", Model = (File, "belt"), Seat = new Vec3(0.012, 0.036, 0.046), On = 2, Lead = new Vec3(0.012, 0.010, 0.034), Grip = new Vec3(0, 0.016, 0), GripHalf = 0.010, Travel = 0.010, Friction = 1,
                    After = new[] { 2 }, Socket = new Vec3(0, 0.012, 0.112),
                });
                return Tray(Reload, "turret loading", parts.ToArray(), ("feed", Vec3.Zero), ("bin", Vec3.Zero));
            case SpareUse.Grenades:
                // each into a chamber of the drum, whichever is free, then the lock out
                for (int i = 0; i < Math.Min(3, pieces); i++)
                {
                    double a = Math.PI / 2 + i * Math.Tau / 3;
                    parts.Add(New("grenade", "grenade", new Vec3(-0.088, 0, 0.035 + 0.050 * i), new Vec3(0, 0.030, 0), new Vec3(0.034 * Math.Cos(a), -0.012, 0.090 + 0.034 * Math.Sin(a)), fits: "chamber", half: 0.006));
                }
                parts.Add(Slide("drum lock", "lock", new Vec3(0.088, -0.005, 0.090), new Vec3(0, 0.040, 0), false, All()));
                return Tray(Reload, "launcher loading", parts.ToArray(), ("drum", Vec3.Zero), ("shell_rack", Vec3.Zero));
            case SpareUse.Fuel:
                // the valve shut, the bottles changed, the hose on, the valve open again
                parts.Add(Slide("valve", "valve", new Vec3(0.050, -0.010, 0.158), new Vec3(0, 0.036, 0), true));
                parts.Add(Old("empty tank", "tank_empty", new Vec3(0, -0.010, 0.062), new Vec3(0, 0.040, 0), 0));
                parts.Add(New("full tank", "tank_full", new Vec3(-0.088, -0.010, 0.062), new Vec3(0, 0.040, 0), new Vec3(0, -0.010, 0.062), 1));
                parts.Add(new WorkPart
                {
                    Role = PartRole.Plug, Name = "hose", Model = (File, "coupling"), Seat = new Vec3(-0.045, 0, 0.165), Grip = new Vec3(0, 0.022, 0), GripHalf = 0.008, Travel = 0.012, Friction = 1, After = new[] { 2 },
                    Socket = new Vec3(0, 0.002, 0.124), Lead = new Vec3(0.030, -0.045, 0.160),
                });
                return Tray(Reload, "flamer loading", parts.ToArray(), ("cradle", Vec3.Zero), ("bin", Vec3.Zero));
            default:
                // into its holder, and the strap over it off
                string body = what.Use switch { SpareUse.Mine => "mine", SpareUse.Charge => "charge", SpareUse.Decoy => "decoy", _ => "flashbang" };
                for (int i = 0; i < Math.Min(3, pieces); i++)
                    parts.Add(New(body, body, new Vec3(-0.088, 0, 0.035 + 0.050 * i), new Vec3(0, 0.032, 0), new Vec3(0, -0.005, 0.035 + 0.050 * i), fits: "holder", half: 0.008));
                parts.Add(Slide("safety pin", "lock", new Vec3(0.080, -0.005, 0.090), new Vec3(0, 0.040, 0), false, All()));
                return Tray(Reload, body + " loading", parts.ToArray(), ("holder", Vec3.Zero), ("shell_rack", Vec3.Zero));
        }
    }
}
