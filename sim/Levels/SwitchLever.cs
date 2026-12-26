using System;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Levels;

/// <summary>How a breaker's lever behaves.</summary>
public sealed record LeverParams
{
    /// <summary>The pin over the floor [m] (low enough for a small arm), and the lever's length from there to the grip [m].</summary>
    public double Height { get; init; } = 0.25;
    public double Length { get; init; } = 0.15;
    /// <summary>How far it goes from the middle each way [rad].</summary>
    public double Swing { get; init; } = 50 * MathUtil.Deg;
    /// <summary>The spring that pulls it to the nearer end: its largest moment, half way to the middle [N m].</summary>
    public double Spring { get; init; } = 0.75;
    /// <summary>What its own weight takes when it stands level [N m].</summary>
    public double Weight { get; init; } = 0.12;
    public double Drag { get; init; } = 0.02;
    public double Inertia { get; init; } = 0.008;
    /// <summary>Once closed it stays closed (false: a hand can open it again).</summary>
    public bool Latches { get; init; } = true;
    /// <summary>The catch that holds one that can be opened: what it takes to pull it out [N m].</summary>
    public double Catch { get; init; } = 0.5;
}

/// <summary>
/// A breaker's lever: a rod with a cross grip on a pin, with a spring that pulls it to the nearer end. It hangs while the
/// breaker is open and stands up once it is closed. A hand turns it by pushing or pulling at it; let go before the middle, it
/// falls back. Closed it sits in a catch: nothing that brushes against it opens it, nor does the hand that closed it, until it
/// has let go, taken hold again and pulls.
/// </summary>
public sealed class SwitchLever
{
    public const double RodRadius = 0.013, GripRadius = 0.017, GripHalf = 0.06;

    /// <summary>Its blades meet at this share of the swing.</summary>
    private const double Contact = 0.84;
    /// <summary>In its catch; pulled out of it; and a hand took hold of it while it was closed.</summary>
    private bool _caught, _loose, _taken;

    private readonly Terrain _t;
    private readonly Mat3 _r;
    private readonly int _rod, _grip, _lamp;
    private readonly Vec3 _lampAt;
    private double _drawn = double.NaN;
    private bool _lit;

    /// <param name="r">The breaker's frame: x across, y out of its front, z up.</param>
    /// <param name="lampAt">Where its lamp is while it is closed.</param>
    internal SwitchLever(Terrain t, Vec3 pin, Mat3 r, Vec3 lampAt, LeverParams p, string kind)
    {
        (_t, _r, _lampAt, Pin, Params, Angle) = (t, r, lampAt, pin, p, -p.Swing);
        Vec3 d = Along(Angle);
        _rod = t.AddCylinder(pin + d * (0.5 * p.Length), d, RodRadius, p.Length, Materials.Sign, kind);
        _grip = t.AddCylinder(pin + d * p.Length, Across, GripRadius, 2 * GripHalf, Materials.Sign, kind);
        _lamp = t.AddBox(lampAt with { Z = DoorPlanner.Parked }, new Vec3(0.03, 0.02, 0.03), r, Materials.Lamp, kind);
        _drawn = Angle;
    }

    public LeverParams Params { get; }
    public Vec3 Pin { get; }
    /// <summary>Its angle over level [rad]: from minus the swing (open) to the swing (closed), and how fast it turns [rad/s].</summary>
    public double Angle { get; private set; }
    public double Speed { get; private set; }
    public Vec3 Across => _r * Vec3.UnitX;
    private Vec3 Along(double a) => _r * new Vec3(0, Math.Cos(a), Math.Sin(a));
    /// <summary>The middle of its grip.</summary>
    public Vec3 Grip => Pin + Along(Angle) * Params.Length;
    /// <summary>Where the grip is while it hangs open.</summary>
    public Vec3 OpenGrip => Pin + Along(-Params.Swing) * Params.Length;
    /// <summary>The way the grip goes when it turns to closed.</summary>
    public Vec3 Way => _r * new Vec3(0, -Math.Sin(Angle), Math.Cos(Angle));
    /// <summary>How far it is from open (0) to closed (1).</summary>
    public double Travel => 0.5 + 0.5 * Angle / Params.Swing;
    /// <summary>It is one of the solids the lever is made of.</summary>
    public bool Owns(int prim) => prim == _rod || prim == _grip;

    /// <summary>The breaker is closed. Set from outside, it goes there by itself.</summary>
    public bool On { get; private set; }
    /// <summary>Raised when a hand has brought it to an end: closed or not, and how hard it struck there (0..1).</summary>
    internal Action<bool, double>? Thrown { get; set; }

    /// <summary>How loud it is when it strikes an end this fast (0..1).</summary>
    internal static double Loud(double struck) => struck < 0.6 ? 0 : Math.Min(1, struck / 9);

    internal bool AtRest => Speed == 0 && Angle == (On ? Params.Swing : -Params.Swing);

    /// <summary>Closes or opens it. <paramref name="atOnce"/>: it is found like that.</summary>
    internal void Set(bool on, bool atOnce)
    {
        On = on;
        (_caught, _loose, _taken) = (on && atOnce, false, false);
        if (atOnce) { (Angle, Speed) = (on ? Params.Swing : -Params.Swing, 0); Draw(); return; }
        // whoever threw it had it over the middle
        if (on ? Angle < 0 : Angle > 0) (Angle, Speed) = (0, on ? 2 : -2);
    }

    /// <summary>What a force at <paramref name="at"/> turns it with [N m].</summary>
    internal double Moment(Vec3 force, Vec3 at) => Vec3.Dot(Vec3.Cross(at - Pin, force), Across);

    /// <summary>One step under a moment from a hand.</summary>
    /// <returns>How hard it struck an end [rad/s] (0: it did not).</returns>
    public double Step(double moment, double dt)
    {
        double end = Params.Swing;
        double spring = Params.Spring * Math.Sin(Math.PI * Math.Clamp(Angle / end, -1, 1));
        // (at an end the spring still holds it there)
        double hold = 0.15 * Params.Spring * Math.Sign(Angle);
        double all = moment + spring + hold - Params.Weight * Math.Cos(Angle) - Params.Drag * Speed;
        Speed += all / Params.Inertia * dt;
        Angle += Speed * dt;
        // the blades meet, or part, a little before the end
        double meet = Contact * end;
        if (Math.Abs(Angle) > meet && Angle > 0 != On) { On = Angle > 0; (_loose, _taken) = (false, false); Thrown?.Invoke(On, Loud(Math.Abs(Speed))); }
        if (On && Angle < meet && _caught) (Angle, Speed) = (meet, Math.Max(0, Speed));
        _caught = On && Angle >= meet && !_loose;
        if (Math.Abs(Angle) < end) return 0;
        if (Angle > 0) { double last = Speed; (Angle, Speed, _caught, _loose) = (end, 0, true, false); return last; }
        double struck = Math.Max(0, Speed * Math.Sign(Angle));
        Angle = end * Math.Sign(Angle);
        Speed = struck < 0.6 ? 0 : -0.18 * Speed;
        return struck;
    }

    /// <summary>Closed and in its catch: nothing moves it but <see cref="Give"/>.</summary>
    internal bool Held => On && _caught && Angle >= Params.Swing;

    /// <summary>A hand has taken hold of it.</summary>
    internal void Grasped() => _taken = On;

    /// <summary>A hand that took hold of it while it was closed pulls hard enough: it comes out of its catch.</summary>
    internal bool Give(double moment)
    {
        if (Params.Latches || !_taken || moment > -Params.Catch) return false;
        (_caught, _loose) = (false, true);
        return true;
    }

    /// <summary>Its solids go where it is now.</summary>
    internal void Draw()
    {
        if (Math.Abs(Angle - _drawn) > 1e-9)
        {
            Vec3 d = Along(Angle);
            _t.TurnPrim(_rod, Pin + d * (0.5 * Params.Length), d);
            _t.MovePrim(_grip, Pin + d * Params.Length);
            _drawn = Angle;
        }
        if (_lit == On) return;
        _lit = On;
        _t.MovePrim(_lamp, On ? _lampAt : _lampAt with { Z = DoorPlanner.Parked });
    }
}
