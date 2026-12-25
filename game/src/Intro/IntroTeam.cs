using System.Collections.Generic;
using System.Linq;
using Godot;
using LeftBelow.Game.Audio;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Intro;

/// <summary>
/// The chosen units on their way into the bunker: simulated (<see cref="March"/>), so each moves and looks as it does in
/// the run, with its pack on. The simulation follows the animation's time; when they arrive is set here in the Inspector.
/// A hopper uses res://models/hopper.tscn if that file exists.
/// </summary>
public partial class IntroTeam : Node3D
{
    private const string HopperModel = "res://models/hopper.tscn";

    /// <summary>How far in front of the operator the dark begins [m] (past the gate, inside the bunker).</summary>
    [Export] public float Door { get; set; } = 26;
    /// <summary>When the last unit is in the door [s of the animation]; the others go in before it.</summary>
    [Export] public float LastAt { get; set; } = 13;
    [Export] public float LampEnergy { get; set; } = 2.5f;

    public SoundBank? Sounds { get; set; }

    private sealed class Walk
    {
        public required March.Marcher Who;
        public required UnitBodyView View;
        public Node3D? Model;
        public required List<Light3D> Lamps;
        public readonly List<bool> Stands = new();
        public bool Airborne;
        public string? Drive;
    }

    private March? _march;
    private readonly List<Walk> _team = new();

    /// <summary>Lets the team out.</summary>
    public void Send(PlaySetup setup)
    {
        _march = new March(setup, Door, LastAt);
        foreach (March.Marcher m in _march.Team)
        {
            var view = new UnitBodyView(m.Robot) { Diagnostic = false };
            AddChild(view);
            var w = new Walk { Who = m, View = view, Lamps = Lights(view, m.Robot), Drive = DriveOf(m.Robot) };
            if (m.Robot is Hopper && ResourceLoader.Exists(HopperModel) && GD.Load<PackedScene>(HopperModel)?.Instantiate() is Node3D model)
            {
                AddChild(w.Model = model);
                view.Shown = false;
            }
            _team.Add(w);
        }
        foreach (string loop in _team.Select(w => w.Drive).OfType<string>().Distinct()) Sounds?.StartLoop(loop, -60);
        Follow(0);
    }

    /// <summary>Goes on to <paramref name="time"/> of the animation.</summary>
    public void Follow(double time)
    {
        if (_march is null) return;
        double dt = Mathf.Min(time - _march.World.Time, 0.1);
        if (dt > 0) _march.Run(dt);
        foreach (Walk w in _team)
        {
            IRobot r = w.Who.Robot;
            w.View.Update(_march.World.Time);
            if (w.Model is { } model) model.Transform = new Transform3D(new Basis(Vector3.Up, (float)r.Attitude.Yaw - Mathf.Pi / 2), SimConvert.ToGodot(r is Hopper h ? h.FootPosition : r.Position));
            // swallowed by the dark
            float seen = Mathf.Clamp((Door + 0.5f - (float)r.Position.Y) / 0.5f, 0, 1);
            foreach (Light3D l in w.Lamps) l.LightEnergy = (float)l.GetMeta("full") * seen;
            Steps(w, seen);
        }
        foreach (var kind in _team.Where(w => w.Drive is not null).GroupBy(w => w.Drive!))
        {
            // far away and in the rain: the nearest one still outside is heard
            double loud = kind.Max(w => w.Who.Inside ? 0 : MathUtil.Clamp(0.25 + w.Who.Robot.Velocity.Length, 0, 1) * 6 / (6 + w.Who.Robot.Position.Y));
            Sounds?.FadeLoop(kind.Key, loud > 0 ? Mathf.LinearToDb((float)loud) - 8 : -60, 0.2);
        }
    }

    /// <summary>Whether everybody is through a gate this far off [m].</summary>
    public bool Past(double gate) => _team.Count > 0 && _team.TrueForAll(w => w.Who.Inside || w.Who.Robot.Position.Y > gate);

    /// <summary>Where to look [world]: between the door and those still outside; and how far apart they are [m].</summary>
    public (Vector3 At, float Spread) Focus()
    {
        var door = new Vector3(0, 0.45f, -Door + 0.5f);
        var outside = _team.Where(w => !w.Who.Inside).Select(w => SimConvert.ToGodot(w.Who.Robot.Position)).ToList();
        if (outside.Count == 0) return (door, 1.2f);
        Vector3 mean = outside.Aggregate(Vector3.Zero, (a, b) => a + b) / outside.Count;
        float near = outside.Max(p => p.Z);
        // a small one alone is looked at closer; several, or on the way: wider
        float across = outside.Max(p => p.X) - outside.Min(p => p.X);
        float size = _team.Where(w => !w.Who.Inside).Max(w => w.Who.Robot is WalkerRobot r ? (float)r.Params.Chassis.BodySize.X : 0.15f);
        return (door.Lerp(mean + Vector3.Up * 0.12f, 0.75f), 0.35f + 1.2f * size + 0.6f * across + 0.06f * (near - door.Z));
    }

    private void Steps(Walk w, float seen)
    {
        IRobot r = w.Who.Robot;
        void Heard(string cue, float db) { if (seen > 0 && _march!.World.Time > March.Go) Sounds?.Play(cue, db, this, SimConvert.ToGodot(r.Position)); }
        if (r is Hopper)
        {
            if (w.Airborne && !r.Airborne) Heard("hop_land", 0);
            w.Airborne = r.Airborne;
            return;
        }
        if (r is not WalkerRobot walker || walker.Params.Chassis is RoverParams) return;
        var feet = walker.Drive.Feet;
        for (int i = 0; i < feet.Count; i++)
        {
            if (w.Stands.Count <= i) w.Stands.Add(true);
            if (feet[i].Stands && !w.Stands[i]) Heard(UnitAudio.StepOf(walker), 0);
            w.Stands[i] = feet[i].Stands;
        }
    }

    private static string? DriveOf(IRobot r) => r is not WalkerRobot w ? null : w.Params.Chassis switch
    {
        RoverParams { Tracked: true } => "drive_tracks_loop",
        RoverParams => "drive_wheels_loop",
        ScoutParams => "drive_rotors_loop",
        _ => UnitAudio.Walks(w).Cue,
    };

    /// <summary>A headlamp and a red lamp at the back: what is left of a unit in the rain.</summary>
    private List<Light3D> Lights(UnitBodyView view, IRobot r)
    {
        Vec3 size = r is WalkerRobot w ? w.Params.Chassis.BodySize : new Vec3(0.05, 0.05, 0.05);
        var lamp = new SpotLight3D
        {
            Position = SimConvert.ToGodot(new Vec3(size.X / 2 + 0.03, 0, 0.02)), Rotation = new Vector3(-0.12f, -Mathf.Pi / 2, 0),
            LightColor = new Color(1, 0.93f, 0.8f), LightEnergy = LampEnergy, SpotRange = 6, SpotAngle = 32,
        };
        Vector3 back = SimConvert.ToGodot(new Vec3(-size.X / 2 - 0.005, 0, size.Z / 2));
        var glow = new OmniLight3D { Position = back + new Vector3(-0.05f, 0.05f, 0), LightColor = new Color(1, 0.2f, 0.1f), LightEnergy = 0.12f, OmniRange = 0.7f };
        view.Body.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.012f, Height = 0.024f, RadialSegments = 8, Rings = 4 }, Position = back,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(1, 0.15f, 0.1f), EmissionEnabled = true, Emission = new Color(1, 0.1f, 0.05f), EmissionEnergyMultiplier = 4 },
        });
        var all = new List<Light3D> { lamp, glow };
        foreach (Light3D l in all) { l.SetMeta("full", l.LightEnergy); view.Body.AddChild(l); }
        return all;
    }
}
