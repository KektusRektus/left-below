using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Looks;

/// <summary>A unit as a camera sees it: every part in its colour, the lidar and the turret as they were drawn, turned to
/// where they are. The ranging sensors make do with <see cref="UnitShape"/>.</summary>
public sealed class UnitLook
{
    private const double Fresh = 0.02;
    private readonly ChassisModel? _model;
    private readonly Vec3[] _joints = System.Array.Empty<Vec3>();
    private readonly Mat3[] _turns = System.Array.Empty<Mat3>();

    private readonly World _world;
    private readonly IRobot _unit;
    private readonly List<(BodyPart Part, int Paint, bool Tilts)> _parts = new();
    private Mat3 _tilt = Mat3.Identity;
    private readonly List<Placed> _meshes = new();
    private List<MountedPart>? _mounted;
    private double _at = double.NegativeInfinity;
    private Vec3 _position;
    private Mat3 _attitude;

    private readonly bool _armOnly, _handOnly;

    /// <param name="armOnly">Only what its own camera has before it: the arm while it works.</param>
    /// <param name="handOnly">Only what the arm's own camera has before it: the hand (it hangs beside the links).</param>
    internal UnitLook(World world, IRobot unit, bool armOnly = false, bool handOnly = false)
    {
        (_armOnly, _handOnly) = (armOnly || handOnly, handOnly);
        armOnly = _armOnly;
        _world = world;
        _unit = unit;
        _model = armOnly ? null : unit is WalkerRobot r ? new ChassisModel(r.Params.Chassis) : unit is Hopper hop ? new ChassisModel(hop.Params) : null;
        if (_model is not null) (_joints, _turns) = (new Vec3[_model.Joints], new Mat3[_model.Joints]);
        Reach = unit is WalkerRobot w ? 0.20 + 0.5 * w.Params.Chassis.BodySize.Length + w.Params.Chassis.RideHeight + (w.Params.Loadout.Arm is { } a ? (a.Model == "arm" ? 0.6 : 0.9) * a.Reach : 0) : 0.16;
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
        if (_armOnly) Arm((WalkerRobot)_unit);
        else if (_unit is WalkerRobot w) Walker(w);
        else if (_unit is Hopper h) Hopper(h);
        return this;
    }

    private void Walker(WalkerRobot w)
    {
        ChassisParams c = w.Params.Chassis;
        Vec3 s = c.BodySize;
        var feet = new Vec3[w.Drive.Feet.Count];
        for (int i = 0; i < feet.Length; i++) feet[i] = _attitude.TransposeMultiply(w.Drive.Feet[i].World - w.Position);
        _model!.Pose(feet, ChassisModel.Motion(w, _world.Time), _joints, _turns);
        foreach (BodyPart p in c.Fittings) if (!PartModel.Draws(p.Of)) _parts.Add((p, p.Shape == PartShape.Box ? Paints.Shell : Paints.Limb, p.Shape == PartShape.Box && Gimbal.Tilts(p.Of)));
        _tilt = Gimbal.Turn(w.Tilt);
        foreach (MountedPart m in _mounted ??= MountedPart.On(w))
            if (m.StillOn(w))
            {
                var (at, turn) = m.Placed(w.Tilt);
                _meshes.Add(new(m.Model.Mesh, at, turn));
            }
        if (w.Gun is { } gun) _parts.Add((Barrel(gun.Params), Paints.Tube, true));
        Arm(w);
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

    /// <summary>The barrel of a gun that looks straight ahead.</summary>
    public static BodyPart Barrel(ShotgunParams p) => BodyPart.Box(p.Muzzle - new Vec3(Gimbal.HalfBarrel, 0, 0), new Vec3(2 * Gimbal.HalfBarrel, 0.022, 0.022));

    private void Arm(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is null) return;
        var (out_, goal) = ArmModel.Now(w, _world.Time);
        if (w.Params.Loadout.Arm is { Model: not "arm" } big)
        {
            _meshes.AddRange(RigModel.Pose(big, ArmModel.Mount(w.Params), out_, goal, RigModel.State.Of(w, goal, _world.Time), _handOnly));
            if (w.Towing?.Limp is { } hangs) _parts.Add((BodyPart.Rod(RigModel.Wrist(ArmModel.Mount(w.Params), out_, goal), _attitude.TransposeMultiply(hangs.HookAt - w.Position), 0.004), Paints.Limb, false));
            return;
        }
        var pose = ArmModel.Pose(ArmModel.Mount(w.Params), out_, goal, w.Hand is not null);
        if (w.Hand is { } led) foreach (var (a, b) in ArmModel.Fingers(pose, led.Grip)) _parts.Add((BodyPart.Rod(a, b, ArmModel.FingerRadius), Paints.Limb, false));
        for (int i = _handOnly ? pose.Length - 1 : 0; i < pose.Length; i++) _meshes.Add(new(ArmModel.Bodies[ArmModel.Names[i]], pose[i].At, pose[i].Turn));
        if (w.Towing?.Limp is { } l) _parts.Add((BodyPart.Rod(ArmModel.Wrist(pose), _attitude.TransposeMultiply(l.HookAt - w.Position), 0.004), Paints.Limb, false));
    }

    private void Hopper(Hopper h)
    {
        _model!.Pose(new[] { _attitude.TransposeMultiply(h.FootPosition - h.Position) }, ChassisModel.Motion(h, _world.Time), _joints, _turns);
    }

    /// <summary>Where a ray meets it before <paramref name="tMax"/>, and the colour there.</summary>
    public RayHit? Hit(Vec3 origin, Vec3 dir, double tMax)
    {
        Vec3 c = _position - origin;
        double along = Vec3.Dot(c, dir);
        if (along < -Reach || along > tMax + Reach || Vec3.Dot(c, c) - along * along > Reach * Reach) return null;
        Vec3 o = _attitude.TransposeMultiply(c * -1), d = _attitude.TransposeMultiply(dir), n = default;
        double best = tMax;
        int paint = _model?.Shapes.Hit(_joints, _turns, o, d, ref best, out n) ?? 0;
        foreach (var (p, colour, tilts) in _parts)
        {
            if (tilts)
            {
                // (the ray as the turned box has it)
                if (!Geometry.RayBox(p.A + _tilt.TransposeMultiply(o - p.A), _tilt.TransposeMultiply(d), p.A, p.Size * 0.5, best, out double far, out Vec3 face)) continue;
                (best, n, paint) = (far, _tilt * face, colour);
                continue;
            }
            if (p.Shape == PartShape.Box ? !Geometry.RayBox(o, d, p.A, p.Size * 0.5, best, out double t, out Vec3 at) : !Geometry.RayRod(o, d, p.A, p.B, p.Radius, best, out t, out at)) continue;
            (best, n, paint) = (t, at, colour);
        }
        foreach (Placed m in _meshes)
            m.Ray(o, d, ref best, ref n, ref paint);
        return paint == 0 ? null : new RayHit(best, _attitude * n, Materials.PaintedSteel, false, paint);
    }
}
