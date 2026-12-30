using System.Collections.Generic;
using Godot;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Debug;

/// <summary>A unit as it really is: its body, legs and what is mounted on it, posed from the simulation. In the truth view
/// and in the intro, where the operator sees it go in.</summary>
public partial class UnitBodyView : Node3D
{
    private readonly Hopper? _hopper;
    private readonly WalkerRobot? _walker;
    private readonly StandardMaterial3D[] _legMaterials = new StandardMaterial3D[4];
    private readonly ChassisModel? _model;
    private readonly ModelNodes? _nodes;
    private readonly Node3D _body = new() { Name = "Body" };
    /// <summary>What sits behind the joint in the back hangs on this, which goes with the rear half.</summary>
    private readonly Node3D _rear = new() { Name = "Rear" };
    private readonly StandardMaterial3D _footMaterial = new() { AlbedoColor = new Color(0.1f, 0.1f, 0.11f), Roughness = 0.9f };
    private readonly StandardMaterial3D[] _propMaterials = new StandardMaterial3D[4];
    private double _time;
    private bool _shown = true;

    public UnitBodyView(IRobot? unit)
    {
        Name = "UnitBody";
        _hopper = unit as Hopper;
        _walker = unit as WalkerRobot;
        AddChild(_body);
        if (_walker is { } w)
        {
            _model = new ChassisModel(w.Params.Chassis);
            for (int i = 0; i < 4; i++) _legMaterials[i] = (StandardMaterial3D)ModelNodes.Paint(Paints.WalkerLeg).Duplicate();
            _nodes = new ModelNodes(_body, _model.Parts, _model.Joints, p => p.Of is > 0 and <= 4 ? _legMaterials[p.Of - 1] : null);
            BuildWalker(w);
        }
        else if (_hopper is { } h)
        {
            _model = new ChassisModel(h.Params);
            for (int i = 0; i < 4; i++) _propMaterials[i] = new StandardMaterial3D { AlbedoColor = new Color(0.86f, 0.88f, 0.9f), EmissionEnabled = true };
            _nodes = new ModelNodes(_body, _model.Parts, _model.Joints, p => p.Of == 5 ? _footMaterial : p.Of > 0 ? _propMaterials[p.Of - 1] : null);
        }
    }

    // Godot needs a parameterless constructor for scripts; this view is only created from code.
    public UnitBodyView() : this(null) { }

    /// <summary>The node that follows the body (cameras, lamps).</summary>
    public Node3D Body => _body;

    /// <summary>The legs show what they are doing by their colour (false: plain metal).</summary>
    public bool Diagnostic { get; init; } = true;

    public bool Shown
    {
        get => _shown;
        set { _shown = value; _body.Visible = value; if (_strap is not null) _strap.Visible &= value; }
    }

    /// <summary>Takes the pose from the simulation.</summary>
    /// <param name="time">Simulation time [s].</param>
    public void Update(double time)
    {
        _time = time;
        if (_walker is { } w) UpdateWalker(w);
        else if (_hopper is { } h) UpdateHopper(h);
    }

    private void UpdateHopper(Hopper h)
    {
        Mat3 r = Mat3.FromQuat(h.Attitude);
        _body.Transform = new Transform3D(SimConvert.ToGodot(r), SimConvert.ToGodot(h.Position));
        _model!.Pose(new[] { r.TransposeMultiply(h.FootPosition - h.Position) }, ChassisModel.Motion(h, _time), _nodes!.At, _nodes.Turn);
        _nodes.Place(h.Battery.Soc > 0.001);
        if (Diagnostic) _footMaterial.AlbedoColor = h.Contact ? new Color(0.2f, 1f, 0.3f) : new Color(0.1f, 0.1f, 0.11f);
        System.ReadOnlySpan<double> thrust = h.Props.Thrust;
        for (int i = 0; i < _propMaterials.Length; i++)
        {
            float k = (float)Mathf.Clamp(thrust[i] / h.Params.ThrustMaxRef, 0, 1);
            _propMaterials[i].Emission = new Color(1f, 0.55f, 0.1f) * k * 3f;
        }
    }

    /// <summary>A unit-length mesh for one of the undercarriage's shapes; <see cref="PlacePart"/> puts it in place.</summary>
    public static Mesh PartMesh(BodyPart p) => p.Shape == PartShape.Box
        ? new BoxMesh { Size = SimConvert.ToGodot(p.Size).Abs() }
        : new CylinderMesh { TopRadius = (float)p.Radius, BottomRadius = (float)p.Radius, Height = 1, RadialSegments = p.Radius > 0.015 ? 24 : 8, Rings = 1 };

    /// <summary>Places a shape's mesh in the body frame.</summary>
    public static void PlacePart(MeshInstance3D m, BodyPart p)
    {
        Vector3 a = SimConvert.ToGodot(p.A), b = SimConvert.ToGodot(p.B), d = b - a;
        float len = d.Length();
        if (p.Shape == PartShape.Box || len < 1e-5f) { m.Position = a; return; }
        Vector3 y = d / len, x = Mathf.Abs(y.Y) < 0.9f ? Vector3.Up.Cross(y).Normalized() : Vector3.Right.Cross(y).Normalized(), z = x.Cross(y);
        m.Transform = new Transform3D(new Basis(x, y * len, z), (a + b) / 2);
    }

    private void BuildWalker(WalkerRobot w)
    {
        _body.AddChild(_rear);
        Node3D On(double x) => w.Params.Chassis.SpineJoint is { } j && x < j.X ? _rear : _body;
        foreach (MountedPart m in MountedPart.On(w))
        {
            Node3D n = PartLook.Solid(m.Model, m.At, m.Turn);
            On(m.At.X).AddChild(n);
            _mounted.Add((n, m));
        }
        if (w.Gun is { } gun)
        {
            Vec3 middle = LeftBelow.Sim.Looks.UnitLook.Barrel(gun.Params).A;
            var tube = new MeshInstance3D
            {
                Name = "Shotgun",
                Mesh = new BoxMesh { Size = SimConvert.ToGodot(new Vec3(0.14, 0.022, 0.022)).Abs() },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.24f, 0.22f), Metallic = 0.7f, Roughness = 0.4f },
                Position = SimConvert.ToGodot(middle),
            };
            _body.AddChild(tube);
            _tilting.Add(tube);
        }
        if (w.Turret is not null) _body.AddChild(_turret = new TurretLook { Position = SimConvert.ToGodot(TurretModel.Mount(w.Params.Chassis.BodySize)) });
        if (w.Lidar is not null)
            On(w.Params.Lidar.Position.X).AddChild(_lidar = new LidarLook { Position = SimConvert.ToGodot(w.Params.Lidar.Position - new Vec3(0, 0, LidarModel.AxisHeight)) });
        if (w.Lidar is not null && w.Params.Chassis.Fittings.Count == 0 && LidarModel.Post(w.Params) is { } post)
        {
            var mast = new MeshInstance3D { Mesh = PartMesh(post), MaterialOverride = ModelNodes.Paint(Paints.Limb) };
            PlacePart(mast, post);
            On(post.A.X).AddChild(mast);
        }
        foreach (BodyPart part in w.Params.Chassis.Fittings)
        {
            if (PartModel.Draws(part.Of)) continue;
            var m = new MeshInstance3D { Mesh = PartMesh(part), MaterialOverride = ModelNodes.Paint(part.Shape == PartShape.Box ? Paints.Shell : Paints.Limb) };
            PlacePart(m, part);
            On(part.A.X).AddChild(m);
            if (part.Shape == PartShape.Box && LeftBelow.Sim.Robots.Payloads.Gimbal.Tilts(part.Of)) _tilting.Add(m);
        }
    }

    private readonly List<(Node3D Node, MountedPart Part)> _mounted = new();
    /// <summary>Weapons, which turn about their middle with the sensor head.</summary>
    private readonly List<Node3D> _tilting = new();
    private double _tilt;
    private TurretLook? _turret;
    private LidarLook? _lidar;
    private RigLook? _rig;
    private MeshInstance3D? _strap;
    private static readonly StandardMaterial3D StrapMaterial = new() { AlbedoColor = new Color(0.85f, 0.5f, 0.1f), Roughness = 0.9f };
    private double _armOut;
    private Vec3 _armGoal = new(0.2, 0, 0.05);

    /// <summary>The manipulator: folded over the deck, or stretched out to its work (the true view only).</summary>
    private void UpdateArm(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is not { } arm) return;
        if (_rig is null) _body.AddChild(_rig = new RigLook());
        var (reach, goal) = ArmModel.Now(w, _time);
        if (w.Hand is not null)
        {
            (_armOut, _armGoal) = (reach, goal);
            _rig.Pose(RigModel.Pose(arm, ArmModel.Mount(w.Params), reach, goal, RigModel.State.Of(w, goal, _time), raised: RigModel.Raised(w.Params.Chassis, arm)));
            return;
        }
        LimpBody? tow = w.Towing?.Limp;
        if (w.ArmJob is not null) _armGoal = goal;
        else if (tow is not null) _armGoal += (goal - _armGoal) * 0.15; // (it swings round)
        // given up halfway it folds as calmly
        _armOut += System.Math.Clamp(reach - _armOut, -0.03, 0.03);
        Vec3 mount = ArmModel.Mount(w.Params), at = _armGoal + new Vec3(0, tow is null ? 0.004 * System.Math.Sin(9 * _time) : 0, 0);
        _rig.Pose(RigModel.Pose(arm, mount, _armOut, at, RigModel.State.Of(w, at, _time), raised: RigModel.Raised(w.Params.Chassis, arm)));
        if (tow is null) { if (_strap is not null) _strap.Visible = false; return; }
        if (_strap is null) AddChild(_strap = new MeshInstance3D { Name = "Strap", Mesh = new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.004f, Height = 1, RadialSegments = 6, Rings = 1 }, MaterialOverride = StrapMaterial });
        Vec3 wrist = w.Position + Mat3.FromQuat(w.Attitude) * RigModel.Wrist(mount, _armOut, at);
        Stretch(_strap, SimConvert.ToGodot(wrist), SimConvert.ToGodot(tow.HookAt));
    }

    private void UpdateWalker(WalkerRobot w)
    {
        if (w.Armed && w.Limp is null && w.Lidar is { Params.On: true }) _lidar?.Turn(_time);
        if (_turret is not null && w.Turret is { } tu) _turret.Point(tu.Bearing, tu.Elevation);
        _body.Transform = new Transform3D(SimConvert.ToGodot(Mat3.FromQuat(w.Attitude)), SimConvert.ToGodot(w.Position));
        if (w.Params.Chassis.SpineJoint is { } joint)
        {
            Mat3 bend = w.Drive.Spine.Turned;
            _rear.Transform = new Transform3D(SimConvert.ToGodot(bend), SimConvert.ToGodot(joint - bend * joint));
        }
        foreach (var (n, m) in _mounted) n.Visible = m.StillOn(w);
        if (w.Tilt != _tilt)
        {
            // (a servo, not a jump)
            _tilt += System.Math.Clamp(w.Tilt - _tilt, -0.03, 0.03);
            foreach (var (n, m) in _mounted)
                if (m.Pivot is not null)
                {
                    var (at, turn) = m.Placed(_tilt);
                    n.Transform = new Transform3D(ModuleMesh.Turn(turn), SimConvert.ToGodot(at));
                }
            Basis up = SimConvert.ToGodot(LeftBelow.Sim.Robots.Payloads.Gimbal.Turn(_tilt));
            foreach (Node3D n in _tilting) n.Basis = up;
        }
        UpdateArm(w);
        Mat3 r = Mat3.FromQuat(w.Attitude);
        var feet = new Vec3[w.Drive.Feet.Count];
        for (int i = 0; i < feet.Length; i++) feet[i] = r.TransposeMultiply(w.Drive.Feet[i].World - w.Position);
        _model!.Pose(feet, ChassisModel.Motion(w, _time), _nodes!.At, _nodes.Turn);
        _nodes.Place(w.Battery.Soc > 0.001 && w.Integrity > 0);
        if (!Diagnostic || w.Quad is not { } q) return;
        for (int i = 0; i < 4; i++)
        {
            QuadrupedLeg l = q.Legs[i];
            _legMaterials[i].AlbedoColor = l.Phase == LegPhase.Swing ? new Color(1f, 0.7f, 0.2f)
                : l.Phase == LegPhase.Free ? new Color(0.75f, 0.45f, 1f)
                : l.Slipping || l.OutOfReach ? new Color(1f, 0.25f, 0.2f) : new Color(0.9f, 0.92f, 0.95f);
        }
    }

    /// <summary>Stretches a unit cylinder from <paramref name="a"/> to <paramref name="b"/> (hidden when the truth is).</summary>
    private void Stretch(MeshInstance3D m, Vector3 a, Vector3 b)
    {
        Vector3 d = b - a;
        float len = d.Length();
        m.Visible = _shown && len > 1e-5f;
        if (len < 1e-5f) return;
        Vector3 y = d / len, x = Mathf.Abs(y.Y) < 0.9f ? Vector3.Up.Cross(y).Normalized() : Vector3.Right.Cross(y).Normalized(), z = x.Cross(y);
        m.Transform = new Transform3D(new Basis(x, y * len, z), (a + b) / 2);
    }
}
