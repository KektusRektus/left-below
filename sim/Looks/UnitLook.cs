using System.Collections.Generic;
using Saltopto.Sim.Levels;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots;
using Saltopto.Sim.Robots.Locomotion;
using Saltopto.Sim.Robots.Payloads;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Sim.Looks;

/// <summary>A unit as a camera sees it: every part in its colour, the lidar and the turret as they were drawn, turned to
/// where they are. The ranging sensors make do with <see cref="UnitShape"/>.</summary>
public sealed class UnitLook
{
    private const double Fresh = 0.02;
    private readonly record struct Meshed(MeshLook Mesh, Vec3 At, Mat3 Turn);

    private readonly World _world;
    private readonly IRobot _unit;
    private readonly List<(BodyPart Part, int Paint)> _parts = new();
    private readonly List<Meshed> _meshes = new();
    private List<MountedPart>? _mounted;
    private double _at = double.NegativeInfinity;
    private Vec3 _position;
    private Mat3 _attitude;

    internal UnitLook(World world, IRobot unit)
    {
        _world = world;
        _unit = unit;
        Reach = unit is WalkerRobot w ? 0.20 + 0.5 * w.Params.Chassis.BodySize.Length + w.Params.Chassis.RideHeight + (w.Params.Loadout.Arm is { } a ? 0.6 * a.Reach : 0) : 0.16;
    }

    /// <summary>Nothing on it is further from its middle than this [m].</summary>
    public double Reach { get; }
    public IRobot Unit => _unit;

    /// <summary>Looks up where everything is now; afterwards several threads may ask.</summary>
    internal UnitLook Now()
    {
        if (_world.Time - _at < Fresh) return this;
        _at = _world.Time;
        _position = _unit.Position;
        _attitude = Mat3.FromQuat(_unit.Attitude);
        _parts.Clear();
        _meshes.Clear();
        if (_unit is WalkerRobot w) Walker(w);
        else if (_unit is Hopper h) Hopper(h);
        return this;
    }

    private void Walker(WalkerRobot w)
    {
        ChassisParams c = w.Params.Chassis;
        Vec3 s = c.BodySize;
        var feet = new Vec3[w.Drive.Feet.Count];
        for (int i = 0; i < feet.Length; i++) feet[i] = _attitude.TransposeMultiply(w.Drive.Feet[i].World - w.Position);
        int leg = w.Quad is null ? Paints.Limb : Paints.WalkerLeg;
        foreach (BodyPart p in c.Parts(feet)) if (!PartModel.Draws(p.Of)) _parts.Add((p, p.Shape == PartShape.Box ? Paints.Shell : leg));
        foreach (MountedPart m in _mounted ??= MountedPart.On(w))
            if (m.StillOn(w)) _meshes.Add(new(m.Model.Mesh, m.At, m.Turn));
        if (w.Gun is { } gun) _parts.Add((BodyPart.Box(gun.Params.Muzzle - new Vec3(0.07, 0, 0), new Vec3(0.14, 0.022, 0.022)), Paints.Tube));
        if (ArmModel.Is(w.Params.Loadout.Arm))
        {
            var pose = ArmModel.Pose(ArmModel.Mount(c), ArmModel.Stretch(w.ArmJob, _world.Time), ArmModel.Goal(w.ArmJob, c));
            for (int i = 0; i < pose.Length; i++) _meshes.Add(new(ArmModel.Bodies[ArmModel.Names[i]], pose[i].At, pose[i].Turn));
        }
        else if (w.Params.Loadout.Arm is { } arm)
        {
            var shoulder = new Vec3(s.X / 2 - 0.05, 0.035, s.Z / 2 + 0.02);
            Vec3 hand = shoulder + (w.ArmJob is null ? new Vec3(-0.6 * arm.Reach, 0, 0.03) : new Vec3(0.75 * arm.Reach, 0.02, 0.05)), d = hand - shoulder;
            double link = 0.55 * arm.Reach;
            Vec3 elbow = shoulder + d * 0.5 + new Vec3(0, 0, System.Math.Sqrt(System.Math.Max(0.0004, link * link - d.Length * d.Length / 4)));
            _parts.Add((BodyPart.Rod(shoulder, elbow, 0.013), Paints.Limb));
            _parts.Add((BodyPart.Rod(elbow, hand, 0.010), Paints.Limb));
            if (arm.Basket > 1) _parts.Add((BodyPart.Box(new Vec3(-s.X / 2 + 0.07, 0, s.Z / 2 + 0.03), new Vec3(0.12, 0.8 * s.Y, 0.05)), Paints.Limb));
        }
        if (w.Lidar is { } lidar)
        {
            double t = w.Armed && lidar.Params.On ? _world.Time : 0;
            Vec3 at = w.Params.Lidar.Position - new Vec3(0, 0, LidarModel.AxisHeight);
            Mat3 tower = Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitZ, LidarModel.Tower(t)));
            var pivot = new Vec3(0, 0, LidarModel.AxisHeight);
            Mat3 head = Mat3.FromQuat(Quat.FromAxisAngle(LidarModel.Axis, LidarModel.Head(t)));
            _meshes.Add(new(LidarModel.Bodies["tower"], at, tower));
            _meshes.Add(new(LidarModel.Bodies["head"], at + tower * (pivot - head * pivot), tower * head));
        }
        if (w.Turret is { } turret)
        {
            Mat3 turn = TurretModel.Turn(turret.Bearing), raise = TurretModel.Raise(turret.Elevation);
            Vec3 at = TurretModel.Mount(s);
            _meshes.Add(new(TurretModel.Bodies[TurretModel.Base], at, turn));
            _meshes.Add(new(TurretModel.Bodies[TurretModel.HeadBody], at + turn * (TurretModel.Pivot - raise * TurretModel.Pivot), turn * raise));
        }
    }

    private void Hopper(Hopper h)
    {
        _parts.Add((BodyPart.Rod(new Vec3(0, 0, -0.0125), new Vec3(0, 0, 0.0125), 0.018), Paints.HopperHull));
        _parts.Add((BodyPart.Box(new Vec3(0.028, 0, 0), new Vec3(0.025, 0.006, 0.006)), Paints.Nose));
        _parts.Add((BodyPart.Rod(Vec3.Zero, _attitude.TransposeMultiply(h.FootPosition - h.Position), 0.003), Paints.HopperHull));
        foreach (Prop p in h.Props.Props)
        {
            _parts.Add((BodyPart.Rod(p.Position - p.Direction * 0.001, p.Position + p.Direction * 0.001, 0.017), Paints.HopperProp));
            _parts.Add((BodyPart.Rod(Vec3.Zero, p.Position, 0.002), Paints.HopperHull));
        }
    }

    /// <summary>Where a ray meets it before <paramref name="tMax"/>, and the colour there.</summary>
    public RayHit? Hit(Vec3 origin, Vec3 dir, double tMax)
    {
        Vec3 c = _position - origin;
        double along = Vec3.Dot(c, dir);
        if (along < -Reach || along > tMax + Reach || Vec3.Dot(c, c) - along * along > Reach * Reach) return null;
        Vec3 o = _attitude.TransposeMultiply(c * -1), d = _attitude.TransposeMultiply(dir), n = default;
        double best = tMax;
        int paint = 0;
        foreach (var (p, colour) in _parts)
        {
            if (p.Shape == PartShape.Box ? !Geometry.RayBox(o, d, p.A, p.Size * 0.5, best, out double t, out Vec3 at) : !Geometry.RayRod(o, d, p.A, p.B, p.Radius, best, out t, out at)) continue;
            (best, n, paint) = (t, at, colour);
        }
        foreach (Meshed m in _meshes)
            if (m.Mesh.Ray(m.Turn.TransposeMultiply(o - m.At), m.Turn.TransposeMultiply(d), best, out double t, out Vec3 at, out int colour))
                (best, n, paint) = (t, m.Turn * at, colour);
        return paint == 0 ? null : new RayHit(best, _attitude * n, Materials.PaintedSteel, false, paint);
    }
}
