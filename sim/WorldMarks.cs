using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Radio;

namespace LeftBelow.Sim;

/// <summary>
/// Relays as fixed points: some seconds after it was dropped a relay knows its own place to a centimetre or so, and a unit
/// that has a clear line to one measures distance and direction to it (<see cref="MarkPacket"/>). How the relay finds its place
/// is left open on purpose (docs/DECISIONS.md): it is given to it.
/// </summary>
public sealed partial class World
{
    /// <summary>How far a unit makes out a relay, how long a relay needs to find its place, how often a unit looks.</summary>
    public const double MarkRange = 6, MarkSettle = 3, MarkEvery = 0.5;
    /// <summary>Error of a relay's own place, of the distance [m] and of the direction [rad], standard deviations.</summary>
    private const double MarkPlace = 0.01, MarkDistance = 0.02, MarkBearing = 1.2 * MathUtil.Deg;

    /// <summary>With a clear line the distance alone is measured much farther: so far [m]; the error of one measurement and of one pair of
    /// radios [m], standard deviations (a DW3000 in the open: a few centimetres each). Through walls it would be tens of centimetres
    /// too long; the receiver tells by the first pulse, and such are thrown away.</summary>
    public const double RangeReach = 30;
    private const double RangeNoise = 0.04, RangeBias = 0.03;

    private readonly Rng _rangeRng = new(7741);
    private readonly Dictionary<(RadioLink Link, RadioLink Of, int Index), double> _rangeBias = new();
    private readonly Rng _markRng = new(4409);
    private readonly Dictionary<(RadioLink Link, int Index), (double Since, Vec3 At)> _marks = new();
    private readonly Dictionary<RadioLink, double> _markDue = new();

    /// <summary>What the unit with this radio sees of the relays now, if it is time to look and there is anything.</summary>
    private void LookForMarks(RadioLink link, Vec3 position, Quat attitude, Vec3 believed, Quat believedAttitude, MapCorrection? applied)
    {
        if (!link.Params.Marks) return;
        if (Time < _markDue.GetValueOrDefault(link)) return;
        _markDue[link] = Time + MarkEvery;
        Vec3 up = new(0, 0, 0.08);
        Mat3 r = Mat3.FromQuat(attitude);
        Vec3 eye = position + r * up;
        List<MarkSight>? seen = null;
        List<Protocol.MarkRange>? ranged = null;
        foreach (RadioLink o in _links)
            for (int i = 0; i < o.Relays.Count; i++)
            {
                Vec3 at = o.Relays[i];
                if (!_marks.TryGetValue((o, i), out var m))
                {
                    m = (Time, at + new Vec3(_markRng.NextGaussian(), _markRng.NextGaussian(), _markRng.NextGaussian()) * MarkPlace);
                    _marks[(o, i)] = m;
                }
                Vec3 d = at - eye;
                double far = d.Length;
                if (Time - m.Since < MarkSettle || far > (link.Params.Ranging ? RangeReach : MarkRange) || far < 0.02) continue;
                Vec3 dir = d * (1 / far);
                if (Terrain.RayAll(eye, dir, far - 0.05, null) is not null) continue;
                if (far > MarkRange)
                {
                    if (!_rangeBias.TryGetValue((link, o, i), out double bias)) _rangeBias[(link, o, i)] = bias = RangeBias * _rangeRng.NextGaussian();
                    (ranged ??= new()).Add(new(o.MarkId(i), m.At, far + bias + RangeNoise * _rangeRng.NextGaussian(), Math.Sqrt(RangeNoise * RangeNoise + RangeBias * RangeBias + MarkPlace * MarkPlace)));
                    continue;
                }
                double off = Math.Sqrt(MarkDistance * MarkDistance + far * far * MarkBearing * MarkBearing);
                Vec3 body = r.TransposeMultiply(dir) * (far + MarkDistance * _markRng.NextGaussian());
                body += new Vec3(_markRng.NextGaussian(), _markRng.NextGaussian(), _markRng.NextGaussian()) * (far * MarkBearing);
                (seen ??= new()).Add(new MarkSight(o.MarkId(i), m.At, body + up, off));
            }
        if (seen is null && ranged is null) return;
        link.Push(new MarkPacket { Time = Time, EstimatedPosition = believed, EstimatedAttitude = believedAttitude, AppliedCorrection = applied, Sights = seen?.ToArray() ?? Array.Empty<MarkSight>(), Ranges = ranged?.ToArray() ?? Array.Empty<Protocol.MarkRange>(), Antenna = up });
    }
}
