using System;
using System.Collections.Generic;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Looks;

/// <summary>Patrik's drawing of a part that does not move: the sensor head, a small instrument, the siren and what is left on
/// the floor. The game and the simulated cameras show the same one. In the files the front looks along -y.</summary>
public sealed class PartModel
{
    private static readonly Dictionary<string, PartModel> All = Make();

    /// <summary>Name of its .look file, and of the .glb in the game.</summary>
    public string File { get; }
    public MeshLook Mesh { get; }
    /// <summary>Length, width and height with the front along +x [m].</summary>
    public Vec3 Size { get; }
    /// <summary>The middle of its underside in the file's axes [m].</summary>
    public Vec3 Foot { get; }

    private PartModel(string file)
    {
        File = file;
        foreach (MeshLook m in MeshLook.Load(file, file is "wallscan" or PartCatalogue.Fibre or PartCatalogue.Cable ? Paints.Named : Paints.Cad).Values) Mesh = m;
        if (Mesh is null) throw new InvalidOperationException($"{file}: no body in it");
        Vec3 s = Mesh.High - Mesh.Low;
        Size = new Vec3(s.Y, s.X, s.Z);
        Foot = new Vec3((Mesh.Low.X + Mesh.High.X) / 2, (Mesh.Low.Y + Mesh.High.Y) / 2, Mesh.Low.Z);
    }

    private static Dictionary<string, PartModel> Make()
    {
        var d = new Dictionary<string, PartModel>();
        foreach (string id in new[] { PartCatalogue.Head, PartCatalogue.Relay, PartCatalogue.Decoy, PartCatalogue.Mine, PartCatalogue.Charge, PartCatalogue.Siren, PartCatalogue.Fibre, PartCatalogue.Cable }) d[id] = new(id);
        var instrument = new PartModel("instrument");
        foreach (InstrumentParams p in InstrumentParams.All) d[p.Kind.ToString().ToLowerInvariant()] = p.Kind == InstrumentKind.WallRadar ? new PartModel("wallscan") : instrument;
        return d;
    }

    /// <summary>The drawing of a catalogue part, or null.</summary>
    public static PartModel? Of(string part) => All.GetValueOrDefault(part);

    /// <summary>Whether a mounted part is shown by a drawing, so that its box is not.</summary>
    public static bool Draws(string part) => part is PartCatalogue.Lidar or PartCatalogue.Arm or PartCatalogue.Rig or PartCatalogue.Saw || All.ContainsKey(part);

    /// <summary>The file's axes to those of what it stands on, facing <paramref name="yaw"/>.</summary>
    public static Mat3 Turn(double yaw = 0) => Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitZ, yaw + Math.PI / 2));

    /// <summary>Where the file's origin comes when the part stands on <paramref name="foot"/>.</summary>
    public Vec3 On(Vec3 foot, Mat3 turn) => foot - turn * Foot;
}

/// <summary>A part drawn on a unit.</summary>
/// <param name="At">Where the file's origin is in the body frame.</param>
/// <param name="Nth">Which of several alike it is, from 0: the last ones are set down first.</param>
public sealed record MountedPart(string Part, PartModel Model, Vec3 At, Mat3 Turn, int Nth)
{
    /// <summary>What it turns about when the unit tilts what looks ahead [m, body frame]; null: it does not.</summary>
    public Vec3? Pivot { get; init; }

    /// <summary>Where it is at a tilt.</summary>
    public (Vec3 At, Mat3 Turn) Placed(double tilt)
    {
        if (tilt == 0 || Pivot is not { } p) return (At, Turn);
        Mat3 t = Gimbal.Turn(tilt);
        return (p + t * (At - p), t * Turn);
    }

    /// <summary>What is drawn on a unit: where its design has it, or for a standard unit the head in front and the small
    /// things on the deck.</summary>
    public static List<MountedPart> On(WalkerRobot w)
    {
        WalkerParams p = w.Params;
        var l = new List<MountedPart>();
        void Stand(string part, Vec3 foot, int nth = 0)
        {
            if (PartModel.Of(part) is { } m) l.Add(new(part, m, m.On(foot, PartModel.Turn()), PartModel.Turn(), nth) { Pivot = Gimbal.Tilts(part) ? foot + new Vec3(0, 0, m.Size.Z / 2) : null });
        }

        bool designed = false;
        var count = new Dictionary<string, int>();
        foreach (BodyPart b in p.Chassis.Fittings)
        {
            if (b.Of == "") continue;
            designed = true;
            if (b.Of == PartCatalogue.Head) continue;
            int n = count.GetValueOrDefault(b.Of);
            count[b.Of] = n + 1;
            Stand(b.Of, b.A - new Vec3(0, 0, b.Size.Z / 2), n);
        }

        // the head looks down as its sensor does; a standard one is half sunk into the front
        PartModel head = PartModel.Of(PartCatalogue.Head)!;
        Mat3 turn = Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitY, p.Tof.Depression)) * PartModel.Turn();
        Vec3 middle = head.Foot + new Vec3(0, 0, head.Size.Z / 2);
        l.Add(new(PartCatalogue.Head, head, p.Tof.Position - new Vec3(designed ? head.Size.X / 2 : 0, 0, 0) - turn * middle, turn, 0) { Pivot = p.Tof.Position });

        if (designed) return l;
        Vec3 s = p.Chassis.BodySize;
        double x = s.X / 2 - (s.X < 0.2 ? 0.05 : 0.14); // behind the folded arm
        foreach (InstrumentKind k in p.Loadout.Instruments)
        {
            Stand(k.ToString().ToLowerInvariant(), new Vec3(x, Math.Max(0, s.Y / 2 - 0.017), s.Z / 2));
            x -= 0.02;
        }
        if (p.Loadout.Siren is not null) Stand(PartCatalogue.Siren, new Vec3(-Math.Max(0, s.X / 2 - 0.03), Math.Max(0, s.Y / 2 - 0.03), s.Z / 2));
        if (p.Loadout.Fibre is not null) Stand(PartCatalogue.Fibre, new Vec3(-Math.Max(0, s.X / 2 - 0.04), 0, s.Z / 2));
        if (p.Loadout.Cable is not null) Stand(PartCatalogue.Cable, new Vec3(-Math.Max(0, s.X / 2 - 0.10), 0, s.Z / 2));
        return l;
    }

    /// <summary>Not set down yet.</summary>
    public bool StillOn(WalkerRobot w) => Part switch
    {
        PartCatalogue.Decoy => Nth < w.DecoysLeft,
        PartCatalogue.Mine => Nth < w.MinesLeft,
        PartCatalogue.Charge => Nth < w.ChargesLeft,
        PartCatalogue.Relay => Nth < (w.Radio?.RelaysLeft ?? int.MaxValue),
        PartCatalogue.Fibre => w.Fibre is not null,
        PartCatalogue.Cable => w.Cable is not null,
        _ => true,
    };
}

/// <summary>Something left on the floor, for cameras.</summary>
public sealed class DroppedLook
{
    private readonly PartModel _model;
    private readonly Mat3 _turn;
    private readonly Vec3 _at, _middle;
    private readonly double _reach;

    internal DroppedLook(PartModel model, Vec3 floor, double yaw)
    {
        _model = model;
        _turn = PartModel.Turn(yaw);
        _at = model.On(floor, _turn);
        _middle = floor + new Vec3(0, 0, model.Size.Z / 2);
        _reach = model.Size.Length / 2 + 0.001;
    }

    public RayHit? Hit(Vec3 origin, Vec3 dir, double tMax)
    {
        Vec3 c = _middle - origin;
        double along = Vec3.Dot(c, dir);
        if (along < -_reach || along > tMax + _reach || Vec3.Dot(c, c) - along * along > _reach * _reach) return null;
        return _model.Mesh.Ray(_turn.TransposeMultiply(origin - _at), _turn.TransposeMultiply(dir), tMax, out double t, out Vec3 n, out int paint)
            ? new RayHit(t, _turn * n, Materials.PaintedSteel, false, paint) : null;
    }
}
