using System.Collections.Generic;
using Godot;
using Saltopto.Sim.Numerics;
using Saltopto.Sim.Robots;
using Saltopto.Sim.Robots.Locomotion;
using Saltopto.Sim.Robots.Walkers;

namespace Saltopto.Game.Debug;

/// <summary>A unit as it really is: its body, legs and what is mounted on it, posed from the simulation. In the truth view
/// and in the intro, where the operator sees it go in.</summary>
public partial class UnitBodyView : Node3D
{
    private readonly Hopper? _hopper;
    private readonly WalkerRobot? _walker;
    private readonly List<(MeshInstance3D Mesh, BodyPart Part)> _parts = new();
    private readonly MeshInstance3D[] _walkerSegments = new MeshInstance3D[8];
    private readonly StandardMaterial3D[] _walkerLegMats = new StandardMaterial3D[4];
    private readonly List<Node3D> _nodes = new();
    private Node3D _body = null!;
    private MeshInstance3D _leg = null!, _foot = null!;
    private readonly StandardMaterial3D _footMaterial = new() { AlbedoColor = Colors.Gray };
    private StandardMaterial3D[] _propMaterials = [];
    private double _time;
    private bool _shown = true;

    public UnitBodyView(IRobot? unit)
    {
        Name = "UnitBody";
        _hopper = unit as Hopper;
        _walker = unit as WalkerRobot;
        if (_walker is { } w) BuildWalker(w);
        else if (_hopper is { } h) BuildHopper(h);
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
        set { _shown = value; foreach (Node3D n in _nodes) n.Visible = value; }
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
        Vector3 body = SimConvert.ToGodot(h.Position);
        _body.Transform = new Transform3D(SimConvert.ToGodot(Mat3.FromQuat(h.Attitude)), body);
        Vector3 foot = SimConvert.ToGodot(h.FootPosition);
        _foot.Position = foot;
        if (Diagnostic) _footMaterial.AlbedoColor = h.Contact ? new Color(0.2f, 1f, 0.3f) : Colors.Gray;
        // Leg: a unit-height cylinder stretched from the body to the foot.
        Vector3 span = body - foot;
        float len = span.Length();
        if (len > 1e-4f)
        {
            var basis = new Basis(new Quaternion(Vector3.Up, span / len)) * Basis.FromScale(new Vector3(1, len, 1));
            _leg.Transform = new Transform3D(basis, (body + foot) * 0.5f);
        }
        System.ReadOnlySpan<double> thrust = h.Props.Thrust;
        for (int i = 0; i < _propMaterials.Length; i++)
        {
            float k = (float)Mathf.Clamp(thrust[i] / h.Params.ThrustMaxRef, 0, 1);
            _propMaterials[i].Emission = new Color(1f, 0.55f, 0.1f) * k * 3f;
        }
    }

    private static readonly StandardMaterial3D ShellMaterial = new() { AlbedoColor = new Color(0.55f, 0.57f, 0.6f), Roughness = 0.6f };
    public static readonly StandardMaterial3D LimbMaterial = new() { AlbedoColor = new Color(0.16f, 0.16f, 0.18f), Roughness = 0.8f };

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
        _body = new Node3D { Name = "Body" };
        AddChild(_body);
        _body.AddChild(new MeshInstance3D
        {
            Name = "Shell",
            Mesh = new BoxMesh { Size = SimConvert.ToGodot(w.Params.Chassis.BodySize).Abs() },
            MaterialOverride = ShellMaterial,
            Visible = w.Quad is not null, // the others draw their own parts
        });
        _body.AddChild(new MeshInstance3D
        {
            Name = "Nose",
            Mesh = new BoxMesh { Size = new Vector3(0.012f, 0.03f, 0.06f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Colors.Red, EmissionEnabled = true, Emission = Colors.Red },
            Position = SimConvert.ToGodot(w.Params.Tof.Position),
        });
        if (w.Gun is { } gun)
            _body.AddChild(new MeshInstance3D
            {
                Name = "Shotgun",
                Mesh = new BoxMesh { Size = SimConvert.ToGodot(new Vec3(0.14, 0.022, 0.022)).Abs() },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.24f, 0.22f), Metallic = 0.7f, Roughness = 0.4f },
                Position = SimConvert.ToGodot(gun.Params.Muzzle - new Vec3(0.07, 0, 0)),
            });
        if (w.Turret is not null)
        {
            _turret = new Node3D { Position = SimConvert.ToGodot(new Vec3(-0.05, 0, w.Params.Chassis.BodySize.Z / 2 + 0.04)) };
            _turret.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.028f, BottomRadius = 0.035f, Height = 0.05f, RadialSegments = 12 }, MaterialOverride = LimbMaterial });
            _turret.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = SimConvert.ToGodot(new Vec3(0.12, 0.012, 0.012)).Abs() }, MaterialOverride = LimbMaterial, Position = SimConvert.ToGodot(new Vec3(0.06, 0, 0.015)) });
            _body.AddChild(_turret);
        }
        if (w.Lidar is not null)
            _body.AddChild(new MeshInstance3D
            {
                Name = "Lidar",
                Mesh = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.035f, Height = 0.05f, RadialSegments = 16 },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.12f, 0.14f), Roughness = 0.3f },
                Position = SimConvert.ToGodot(w.Params.Lidar.Position + new Vec3(0, 0, -0.01)),
            });
        _nodes.Add(_body);
        if (w.Quad is null)
        {
            foreach (BodyPart part in w.Params.Chassis.Parts(System.Array.Empty<Vec3>()))
            {
                var m = new MeshInstance3D { Mesh = PartMesh(part), MaterialOverride = part.Shape == PartShape.Box ? ShellMaterial : LimbMaterial };
                _body.AddChild(m);
                _parts.Add((m, part));
            }
            return;
        }
        var seg = new CylinderMesh { TopRadius = 0.007f, BottomRadius = 0.007f, Height = 1, RadialSegments = 8, Rings = 1 };
        for (int i = 0; i < 4; i++)
        {
            _walkerLegMats[i] = new StandardMaterial3D { Roughness = 0.5f, AlbedoColor = new Color(0.9f, 0.92f, 0.95f) };
            for (int j = 0; j < 2; j++)
            {
                var m = new MeshInstance3D { Mesh = seg, MaterialOverride = _walkerLegMats[i] };
                AddChild(m);
                _walkerSegments[2 * i + j] = m;
                _nodes.Add(m);
            }
        }
    }

    private Node3D? _turret;
    private readonly MeshInstance3D[] _armRods = new MeshInstance3D[2];
    private Vec3 _hand;

    /// <summary>The manipulator: folded over the deck, or stretched out to its work (the true view only).</summary>
    private void UpdateArm(WalkerRobot w)
    {
        if (w.Params.Loadout.Arm is not { } arm) return;
        Vec3 s = w.Params.Chassis.BodySize;
        var shoulder = new Vec3(s.X / 2 - 0.05, 0.035, s.Z / 2 + 0.02);
        Vec3 folded = shoulder + new Vec3(-0.6 * arm.Reach, 0, 0.03), goal = folded;
        if (w.ArmJob is { } j)
        {
            double busy = 0.02 * System.Math.Sin(9 * _time);
            goal = shoulder + new Vec3(0.75 * arm.Reach + busy, 0.02 + busy, j.Task == Saltopto.Sim.ArmTask.PickUp ? 0.04 - w.Params.Chassis.RideHeight : 0.05);
        }
        if (_armRods[0] is null)
        {
            _hand = folded;
            for (int i = 0; i < 2; i++)
            {
                _armRods[i] = new MeshInstance3D { Mesh = PartMesh(BodyPart.Rod(Vec3.Zero, Vec3.UnitX, i == 0 ? 0.013 : 0.010)), MaterialOverride = LimbMaterial };
                _body.AddChild(_armRods[i]);
            }
            if (arm.Basket > 1)
                _body.AddChild(new MeshInstance3D
                {
                    Name = "Basket", Mesh = new BoxMesh { Size = SimConvert.ToGodot(new Vec3(0.12, 0.8 * s.Y, 0.05)).Abs() }, MaterialOverride = LimbMaterial,
                    Position = SimConvert.ToGodot(new Vec3(-s.X / 2 + 0.07, 0, s.Z / 2 + 0.03)),
                });
        }
        _hand += (goal - _hand) * 0.08;
        // two equal links, the elbow up
        Vec3 d = _hand - shoulder;
        double half = d.Length / 2, link = 0.55 * arm.Reach;
        Vec3 elbow = shoulder + d * 0.5 + new Vec3(0, 0, System.Math.Sqrt(System.Math.Max(0.0004, link * link - half * half)));
        PlacePart(_armRods[0], BodyPart.Rod(shoulder, elbow, 0.013));
        PlacePart(_armRods[1], BodyPart.Rod(elbow, _hand, 0.010));
    }

    private void UpdateWalker(WalkerRobot w)
    {
        if (_turret is not null && w.Turret is { } tu) _turret.Rotation = new Vector3(0, (float)tu.Bearing, 0);
        _body.Transform = new Transform3D(SimConvert.ToGodot(Mat3.FromQuat(w.Attitude)), SimConvert.ToGodot(w.Position));
        UpdateArm(w);
        Mat3 r = Mat3.FromQuat(w.Attitude);
        if (w.Quad is not { } q)
        {
            var feet = new List<Vec3>();
            foreach (FootState f in w.Drive.Feet) feet.Add(r.TransposeMultiply(f.World - w.Position));
            int k = 0;
            foreach (BodyPart part in w.Params.Chassis.Parts(feet)) if (k < _parts.Count) PlacePart(_parts[k++].Mesh, part);
            return;
        }
        for (int i = 0; i < 4; i++)
        {
            QuadrupedLeg l = q.Legs[i];
            if (Diagnostic) _walkerLegMats[i].AlbedoColor = l.Phase == LegPhase.Swing ? new Color(1f, 0.7f, 0.2f)
                : l.Phase == LegPhase.Free ? new Color(0.75f, 0.45f, 1f)
                : l.Slipping || l.OutOfReach ? new Color(1f, 0.25f, 0.2f) : new Color(0.9f, 0.92f, 0.95f);
            Vector3 hip = SimConvert.ToGodot(q.Position + r * l.Hip), knee = SimConvert.ToGodot(q.Knee(i)), foot = SimConvert.ToGodot(l.Foot);
            Stretch(_walkerSegments[2 * i], hip, knee);
            Stretch(_walkerSegments[2 * i + 1], knee, foot);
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

    private void BuildHopper(Hopper h)
    {
        HopperParams p = h.Params;
        var hull = new StandardMaterial3D { AlbedoColor = new Color(0.85f, 0.8f, 0.7f), Roughness = 0.6f };
        _body = new Node3D { Name = "Body" };
        AddChild(_body);
        // Everything below is in the body frame, converted with the same axis mapping as the world.
        _body.AddChild(new MeshInstance3D
        {
            Name = "Hub",
            Mesh = new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.018f, Height = 0.025f, RadialSegments = 16 },
            MaterialOverride = hull,
        });
        _body.AddChild(new MeshInstance3D
        {
            Name = "Heading",
            Mesh = new BoxMesh { Size = new Vector3(0.025f, 0.006f, 0.006f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Colors.Red, EmissionEnabled = true, Emission = Colors.Red },
            Position = SimConvert.ToGodot(new Vec3(0.028, 0, 0.0)),
        });
        Prop[] props = h.Props.Props;
        _propMaterials = new StandardMaterial3D[props.Length];
        for (int i = 0; i < props.Length; i++)
        {
            Vector3 at = SimConvert.ToGodot(props[i].Position);
            var arm = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.004f, 0.004f, at.Length()) },
                MaterialOverride = hull,
            };
            _body.AddChild(arm);
            arm.LookAtFromPosition(at * 0.5f, at, at.Cross(Vector3.Up).LengthSquared() > 1e-8f ? Vector3.Up : Vector3.Right);
            _propMaterials[i] = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.3f, 0.35f, 0.6f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, EmissionEnabled = true };
            _body.AddChild(new MeshInstance3D
            {
                Name = "Prop" + props[i].Name,
                Mesh = new CylinderMesh { TopRadius = 0.017f, BottomRadius = 0.017f, Height = 0.002f, RadialSegments = 20 },
                MaterialOverride = _propMaterials[i],
                // Disc axis = thrust direction (CylinderMesh runs along local Y).
                Transform = new Transform3D(new Basis(new Quaternion(Vector3.Up, SimConvert.ToGodot(props[i].Direction).Normalized())), at),
            });
        }
        _leg = new MeshInstance3D
        {
            Name = "Leg",
            Mesh = new CylinderMesh { TopRadius = 0.003f, BottomRadius = 0.003f, Height = 1f, RadialSegments = 8 },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.6f, 0.6f, 0.65f), Metallic = 0.8f, Roughness = 0.3f },
        };
        AddChild(_leg);
        _foot = new MeshInstance3D { Name = "Foot", Mesh = new SphereMesh { Radius = 0.007f, Height = 0.014f }, MaterialOverride = _footMaterial };
        AddChild(_foot);
        _nodes.Add(_body);
        _nodes.Add(_leg);
        _nodes.Add(_foot);
    }
}
