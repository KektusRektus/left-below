using System;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Robots.Payloads;

/// <summary>What of a unit stands in the way of its own lidar: the deck and the arm on it, folded or stretched out.</summary>
public sealed class OwnBody
{
    /// <summary>The arm is looked up this often [s].</summary>
    private const double Fresh = 0.02;
    private readonly WalkerRobot _w;
    private readonly Func<double> _time;
    private readonly Vec3 _deck, _mount;
    private (Vec3 From, Vec3 To, double Radius)[] _arm = Array.Empty<(Vec3, Vec3, double)>();
    private double _at = double.NegativeInfinity;

    public OwnBody(WalkerRobot w, Func<double> time) => (_w, _time, _deck, _mount) = (w, time, w.Params.Chassis.BodySize * 0.5, ArmModel.Mount(w.Params));

    /// <summary>Whether a ray from there meets any of it (in the unit's frame).</summary>
    public bool InTheWay(Vec3 from, Vec3 dir)
    {
        if (Geometry.RayBox(from, dir, Vec3.Zero, _deck, 1, out _, out _)) return true;
        double now = _time();
        if (now - _at >= Fresh)
        {
            var (out_, goal) = ArmModel.Now(_w, now);
            (_at, _arm) = (now, RigModel.Rods(_w.Params.Loadout.Arm!, _mount, out_, goal, RigModel.State.Of(_w, goal, now)));
        }
        foreach (var (a, b, r) in _arm) if (Geometry.RayRod(from, dir, a, b, r, 2, out _, out _)) return true;
        return false;
    }
}
