using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots.Locomotion;

/// <summary>The hexapod's clambering (<see cref="Clamber"/>): over obstacles, and with the feet for it on walls.</summary>
public sealed partial class Stepper
{
    private Clamber? _clamber;

    public override double Strain => _clamber is { OnWall: true } ? (_p.WallFeet ? 2.6 : 1.8) : 1;

    private Clamber NewClamber()
    {
        var hips = new Vec3[_p.Legs.Count];
        var homes = new Vec2[hips.Length];
        var groups = new int[hips.Length];
        for (int i = 0; i < hips.Length; i++) (hips[i], homes[i], groups[i]) = (_p.Legs[i].Hip - _p.CentreOfMass, _p.Legs[i].Home * 0.95, _p.Legs[i].Group);
        return new Clamber(Terrain, new ClamberShape
        {
            Stand = _p.Stand, HalfLength = _p.BodySize.X / 2, HalfWidth = _p.BodySize.Y / 2, Hips = hips, Homes = homes, Groups = groups,
            Reach = 1.02 * _p.Reach, MostRise = _p.MostRise, Speed = 0.7 * _p.Speed, Walls = _p.WallFeet,
        });
    }

    /// <summary>Whether it clambers this step (and does it).</summary>
    protected override bool Moves()
    {
        if (_p.MostRise <= 0 || Fallen || Trapped) { _clamber?.Stop(); return false; }
        if (_clamber is not { Active: true })
        {
            if (!Input.RearUp || Input.Velocity.X <= 0.01) return false;
            _clamber ??= NewClamber();
            var feet = new Vec3[_legs.Length];
            for (int i = 0; i < feet.Length; i++) feet[i] = _legs[i].Foot;
            if (!_clamber.Begin(Position, Attitude, _ground, feet)) return false;
        }
        (Vec3 p, Vec3 v, Quat q, Vec3 w) = (Position, Velocity, Attitude, AngularVelocity);
        int steps = _clamber.Steps;
        bool on = _clamber.Step(Dt, Input.Velocity, Input.TurnRate, Input.RearUp, ref p, ref v, ref q, ref w, out bool torn);
        (Position, Velocity, Attitude, AngularVelocity) = (p, v, q, w);
        Steps += _clamber.Steps - steps;
        Stalled = false;
        for (int i = 0; i < _legs.Length; i++)
        {
            _legs[i].Foot = _clamber.Feet[i];
            _legs[i].Stands = _clamber.Holds(i);
            _feet[i] = new FootState(_legs[i].Foot, _legs[i].Stands);
        }
        if (on) return true;
        if (!torn) OnUpright(); // it stands on its feet again
        return !torn;
    }
}
