using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim;

/// <summary>
/// The world as one unit's sensors see it: the terrain (creatures are in it) and the bodies of the other units and of the dead, so every
/// ray of the dToF, lidar, camera, laser line, sounder and the small instruments ends on them too. Alone on a floor it is
/// the terrain itself, to the last bit. The other units stand in nobody's way: this is for looking only.
/// </summary>
public sealed class UnitSight : ITerrain
{
    private readonly World _world;
    private readonly ITerrain _t;
    /// <summary>Whose sensors look (it does not see itself).</summary>
    public IRobot? Owner { get; init; }
    /// <summary>For a camera: the others in every detail and colour (<see cref="Looks.UnitLook"/>).</summary>
    public bool Detailed { get; init; }

    /// <summary>The camera is on the arm itself: it sees the hand where it is.</summary>
    public bool OnArm { get; init; }

    /// <summary>For what the map is made of: it looks through the dead, who are pushed about and would drag the map with them.</summary>
    public bool PastRemains { get; init; }

    /// <summary>With fewer units than this there is none to see (the owner does not see itself).</summary>
    private int Least => Owner is null ? 1 : 2;

    public UnitSight(World world)
    {
        _world = world;
        _t = world.Terrain;
    }

    public double Height(double x, double y) => _t.Height(x, y);
    public Vec3 Normal(double x, double y) => _t.Normal(x, y);
    public int MaterialAt(double x, double y) => _t.MaterialAt(x, y);
    public Contact? Contact(Vec3 p) => _t.Contact(p);
    public bool SolidAt(Vec3 p) => _t.SolidAt(p);
    public double TopAt(double x, double y) => _t.TopAt(x, y);

    public RayHit? RayAll(Vec3 origin, Vec3 dir, double tMax, Rng? rng)
    {
        RayHit? hit = _t.RayAll(origin, dir, tMax, rng);
        if (Detailed)
        {
            hit = Past(hit, origin, dir, tMax, _t, null, null, rng);
            foreach (Looks.Sight s in _world.Sights()) if (s.Hit(origin, dir, hit?.T ?? tMax) is { } part) hit = part;
            if (_world.Things.Count > 0)
            {
                foreach (Looks.MachineLook m in _world.Machines()) if (m.Hit(origin, dir, hit?.T ?? tMax) is { } it) hit = it;
            }
            foreach (Looks.DroppedLook d in _world.Dropped()) if (d.Hit(origin, dir, hit?.T ?? tMax) is { } there) hit = there;
            if (_world.Apparition()?.Hit(origin, dir, hit?.T ?? tMax) is { } nobody) hit = nobody;
        }
        if (OwnArm() is { } mine) hit = Hand(mine, hit, origin, dir, tMax, OnArm ? 0 : Into);
        if (!PastRemains && _world.HitRemains(origin, dir, hit?.T ?? tMax) is { } dead) hit = dead;
        if (_world.Units.Count < Least) return hit;
        foreach (IRobot o in _world.Units)
            if (!ReferenceEquals(o, Owner) && (Detailed ? _world.LookOf(o).Now().Hit(origin, dir, hit?.T ?? tMax) : _world.ShapeOf(o).Hit(origin, dir, hit?.T ?? tMax)) is { } on) hit = on;
        return hit;
    }

    /// <summary>The arm of the unit the camera is on, while it works before it.</summary>
    private Looks.UnitLook? OwnArm() => Detailed && Owner is WalkerRobot w && (w.ArmJob is not null || w.Hand is not null) ? (OnArm ? _hand ??= new Looks.UnitLook(_world, w, handOnly: true) : _world.ArmOf(w)).Now() : null;
    private Looks.UnitLook? _hand;

    /// <summary>With its nose on the thing it works on the hand is still seen on it, not lost in it [m].</summary>
    private const double Into = 0.25;

    private static RayHit? Hand(Looks.UnitLook arm, RayHit? hit, Vec3 origin, Vec3 dir, double tMax, double into) =>
        arm.Hit(origin, dir, Math.Min(tMax, (hit?.T ?? tMax) + into)) is not { } on ? hit : hit is { } h && h.T < on.T ? on with { T = h.T } : on;

    /// <summary>A camera sees the machine itself, not the cylinder it is for everything else, and what is drawn in detail elsewhere: on
    /// through those.</summary>
    private static RayHit? Past(RayHit? hit, Vec3 origin, Vec3 dir, double tMax, ITerrain? terrain, IRayBatch? batch, RayNotes? notes, Rng? rng)
    {
        double gone = 0;
        for (int i = 0; i < 8 && hit is { Material: Materials.Unknown, Paint: 0 } or { Paint: Looks.Paints.Elsewhere }; i++)
        {
            gone = hit.Value.T + 1e-4;
            if (gone >= tMax) return null;
            Vec3 from = origin + dir * gone;
            hit = (batch is null ? terrain!.RayAll(from, dir, tMax - gone, rng) : batch.Cast(from, dir, tMax - gone, notes!)) is { } next ? next with { T = next.T + gone } : null;
        }
        return hit;
    }

    public IRayBatch? Batch()
    {
        if (_t.Batch() is not { } batch) return null;
        Looks.UnitLook? arm = OwnArm();
        if (arm is null && _world.Units.Count < Least && _world.Remains.Count == 0 && (!Detailed || (_world.Dropped().Count == 0 && _world.Things.Count == 0 && _world.Sights().Count == 0))) return batch;
        if (Detailed)
        {
            var looks = new List<Looks.UnitLook>();
            foreach (IRobot o in _world.Units) if (!ReferenceEquals(o, Owner)) looks.Add(_world.LookOf(o).Now());
            return new WithLooks(batch, _world.Sights(), looks, arm, OnArm ? 0 : Into, _world.Dropped(), _world.Machines(), _world.Apparition() is { } nobody ? new List<Looks.RemainsSight>(_world.RemainsSeen()) { nobody } : _world.RemainsSeen());
        }
        var others = new List<UnitShape>();
        foreach (IRobot o in _world.Units) if (!ReferenceEquals(o, Owner)) others.Add(_world.ShapeOf(o).Now());
        return new WithUnits(batch, others, _world.RemainsSeen());
    }

    private sealed class WithLooks(IRayBatch terrain, IReadOnlyList<Looks.Sight> sights, List<Looks.UnitLook> units, Looks.UnitLook? arm, double into, IReadOnlyList<Looks.DroppedLook> dropped, IReadOnlyList<Looks.MachineLook> machines, IReadOnlyList<Looks.RemainsSight> dead) : IRayBatch
    {
        public RayHit? Cast(Vec3 origin, Vec3 dir, double tMax, RayNotes notes)
        {
            RayHit? hit = terrain.Cast(origin, dir, tMax, notes);
            hit = Past(hit, origin, dir, tMax, null, terrain, notes, null);
            foreach (Looks.Sight s in sights) if (s.Hit(origin, dir, hit?.T ?? tMax) is { } part) hit = part;
            foreach (Looks.MachineLook m in machines) if (m.Hit(origin, dir, hit?.T ?? tMax) is { } it) hit = it;
            foreach (Looks.DroppedLook d in dropped) if (d.Hit(origin, dir, hit?.T ?? tMax) is { } there) hit = there;
            foreach (Looks.RemainsSight b in dead) if (b.Hit(origin, dir, hit?.T ?? tMax) is { } lies) hit = lies;
            foreach (Looks.UnitLook u in units) if (u.Hit(origin, dir, hit?.T ?? tMax) is { } on) hit = on;
            if (arm is not null) hit = Hand(arm, hit, origin, dir, tMax, into);
            return hit;
        }
    }

    private sealed class WithUnits(IRayBatch terrain, List<UnitShape> units, IReadOnlyList<Looks.RemainsSight> dead) : IRayBatch
    {
        public RayHit? Cast(Vec3 origin, Vec3 dir, double tMax, RayNotes notes)
        {
            RayHit? hit = terrain.Cast(origin, dir, tMax, notes);
            foreach (Looks.RemainsSight b in dead) if (b.Hit(origin, dir, hit?.T ?? tMax) is { } lies) hit = lies;
            foreach (UnitShape u in units) if (u.Hit(origin, dir, hit?.T ?? tMax) is { } on) hit = on;
            return hit;
        }
    }
}

/// <summary>A unit's body for rays: its simple shapes (<see cref="BodyPart"/>) where it is now. The legs are looked up again
/// every <see cref="Fresh"/>, and only when a ray comes near.</summary>
public sealed class UnitShape
{
    private const double Fresh = 0.02;
    private readonly World _world;
    private readonly IRobot _unit;
    private readonly List<BodyPart> _parts = new();
    private readonly double _reach;
    private double _at = double.NegativeInfinity;

    internal UnitShape(World world, IRobot unit)
    {
        _world = world;
        _unit = unit;
        // nothing on it is further from its middle than this
        _reach = unit is WalkerRobot w ? 0.12 + 0.5 * w.Params.Chassis.BodySize.Length + w.Params.Chassis.RideHeight : 0.16;
    }

    /// <summary>Its shapes looked up for this moment, so that several threads may ask.</summary>
    internal UnitShape Now()
    {
        Look();
        return this;
    }

    /// <summary>Its shapes in its own frame.</summary>
    internal IReadOnlyList<BodyPart> Parts()
    {
        Look();
        return _parts;
    }

    private void Look()
    {
        if (_world.Time - _at < Fresh) return;
        _at = _world.Time;
        _parts.Clear();
        Mat3 r = Mat3.FromQuat(_unit.Attitude);
        if (_unit is WalkerRobot w)
        {
            var feet = new Vec3[w.Drive.Feet.Count];
            for (int i = 0; i < feet.Length; i++) feet[i] = r.TransposeMultiply(w.Drive.Feet[i].World - w.Position);
            _parts.AddRange(w.Params.Chassis.Parts(feet, w.Drive.Spine));
        }
        else if (_unit is Hopper h)
        {
            // hub, leg, and the four small props standing on edge around it
            _parts.Add(BodyPart.Rod(new Vec3(0, 0, -0.0125), new Vec3(0, 0, 0.0125), 0.018));
            _parts.Add(BodyPart.Rod(Vec3.Zero, r.TransposeMultiply(h.FootPosition - h.Position), 0.005));
            foreach (Prop p in h.Props.Props)
            {
                _parts.Add(BodyPart.Rod(p.Position - p.Direction * 0.004, p.Position + p.Direction * 0.004, 0.017));
                _parts.Add(BodyPart.Rod(Vec3.Zero, p.Position, 0.003));
            }
        }
    }

    /// <summary>Where a ray meets it before <paramref name="tMax"/>.</summary>
    public RayHit? Hit(Vec3 origin, Vec3 dir, double tMax)
    {
        Vec3 c = _unit.Position - origin;
        double along = Vec3.Dot(c, dir);
        if (along < -_reach || along > tMax + _reach || Vec3.Dot(c, c) - along * along > _reach * _reach) return null;
        Look();
        Mat3 r = Mat3.FromQuat(_unit.Attitude);
        Vec3 o = r.TransposeMultiply(c * -1), d = r.TransposeMultiply(dir), n = default;
        double best = tMax;
        bool hit = false;
        foreach (BodyPart p in _parts)
        {
            if (p.Shape == PartShape.Box ? !Geometry.RayBox(o, d, p.A, p.Size * 0.5, best, out double t, out Vec3 at) : !Geometry.RayRod(o, d, p.A, p.B, p.Radius, best, out t, out at)) continue;
            (best, n, hit) = (t, at, true);
        }
        // one that runs is warm from its motors
        return hit ? new RayHit(best, r * n, _unit.Battery.Soc > 0.001 && _unit.Integrity > 0 ? Materials.Machine : Materials.PaintedSteel, false) : null;
    }
}

public sealed partial class World
{
    private readonly List<(IRobot Unit, UnitShape Shape)> _shapes = new();

    private readonly List<Looks.UnitLook> _looks = new();

    private List<Looks.DroppedLook> _dropped = new();
    private double _droppedAt = double.NegativeInfinity;

    /// <summary>What units left on the floor, as cameras see it (looked up again every 20 ms).</summary>
    internal IReadOnlyList<Looks.DroppedLook> Dropped()
    {
        if (Time - _droppedAt < 0.02) return _dropped;
        _droppedAt = Time;
        var l = new List<Looks.DroppedLook>();
        void Add(string part, Vec3 at, double yaw) => l.Add(new(Looks.PartModel.Of(part)!, OnFloor(at), yaw));
        foreach (Radio.RadioLink link in _links) foreach (Vec3 at in link.Relays) Add(Design.PartCatalogue.Relay, at, 0);
        foreach (Decoy d in _decoys) Add(Design.PartCatalogue.Decoy, d.At, 0);
        foreach (Claymore c in _claymores) if (!c.Spent) Add(Design.PartCatalogue.Mine, c.At, Math.Atan2(c.Facing.Y, c.Facing.X));
        foreach (Charge c in _charges) if (!c.Spent) Add(Design.PartCatalogue.Charge, c.At, c.Yaw);
        return _dropped = l;
    }

    private readonly List<(int Version, bool Lit, Looks.Sight Sight)> _workLooks = new();
    private readonly List<Looks.Sight?> _findLooks = new(), _putLooks = new();
    private List<Looks.Sight> _sights = new();
    private double _sightsAt = double.NegativeInfinity;

    /// <summary>What is worked on, the finds on the floor and what flies off a blade, as cameras see them (looked up again every 20 ms).</summary>
    public IReadOnlyList<Looks.Sight> Sights()
    {
        if (Time - _sightsAt < 0.02) return _sights;
        _sightsAt = Time;
        var l = new List<Looks.Sight>();
        for (int i = 0; i < _works.Count; i++)
        {
            Work.WorkPiece w = _works[i];
            bool lit = false;
            if (w.Kind is "wall" or "furniture" && !w.Finished) foreach (WalkerRobot r in _walkers) if (r.Hand is { } h && ReferenceEquals(h.At, w)) (lit, w.Struck) = (true, w.Mirrored(r.Position) ? -1 : 1);
            if (i >= _workLooks.Count) _workLooks.Add((w.Version, lit, Looks.WorkLook.Of(w, lit)));
            else if (_workLooks[i].Version != w.Version || _workLooks[i].Lit != lit) _workLooks[i] = (w.Version, lit, Looks.WorkLook.Of(w, lit));
            l.Add(_workLooks[i].Sight);
        }
        Looks.Sight? Lies(SalvageKind? find, int prim, Vec3 at) =>
            find is null || !Terrain_.Prims[prim].Drawn ? null : Looks.WorkLook.Find(find.Name, at - new Vec3(0, 0, find.Size.Z / 2), Terrain_.Prims[prim].Rotation);
        for (int i = _findLooks.Count; i < _salvage.Count; i++) _findLooks.Add(Lies(_salvage[i].Kind, _salvage[i].Prim, _salvage[i].At));
        for (int i = _putLooks.Count; i < _put.Count; i++) _putLooks.Add(Lies(_put[i].Find, _put[i].Prim, _put[i].At));
        for (int i = 0; i < _findLooks.Count; i++) if (!_taken[i] && _findLooks[i] is { } s) l.Add(s);
        for (int i = 0; i < _putLooks.Count && i < _put.Count; i++) if (!_put[i].Gone && _putLooks[i] is { } s) l.Add(s);
        SeeLines(l);
        foreach (WalkerRobot r in _walkers)
            if (r.Hand is { Cutting: > 0 } h) l.Add(Looks.WorkLook.Sparks(h.CutAt, (r.Position + new Vec3(0, 0, 0.1) - h.CutAt).Normalized(), h.Cutting, h.Tool is Work.HandTool.Saw or Work.HandTool.Hammer, Steps));
        return _sights = l;
    }
    private Terrain Terrain_ => (Terrain)Terrain;

    private readonly List<Looks.MachineLook> _machines = new();

    /// <summary>The hostile machines as cameras see them.</summary>
    internal IReadOnlyList<Looks.MachineLook> Machines()
    {
        while (_machines.Count < _things.Count) _machines.Add(new Looks.MachineLook(_things[_machines.Count], _machines.Count));
        foreach (Looks.MachineLook m in _machines) m.Now(Time);
        return _machines;
    }

    /// <summary>A unit as the others' cameras see it.</summary>
    internal Looks.UnitLook LookOf(IRobot r)
    {
        foreach (Looks.UnitLook l in _looks) if (ReferenceEquals(l.Unit, r)) return l;
        var look = new Looks.UnitLook(this, r);
        _looks.Add(look);
        return look;
    }

    /// <summary>The arm of a unit as its own camera sees it.</summary>
    internal Looks.UnitLook ArmOf(WalkerRobot w)
    {
        foreach (Looks.UnitLook l in _arms) if (ReferenceEquals(l.Unit, w)) return l;
        var look = new Looks.UnitLook(this, w, armOnly: true);
        _arms.Add(look);
        return look;
    }
    private readonly List<Looks.UnitLook> _arms = new();

    /// <summary>The body of a unit as the others' sensors meet it.</summary>
    internal UnitShape ShapeOf(IRobot r)
    {
        foreach (var (u, s) in _shapes) if (ReferenceEquals(u, r)) return s;
        var shape = new UnitShape(this, r);
        _shapes.Add((r, shape));
        return shape;
    }
}
