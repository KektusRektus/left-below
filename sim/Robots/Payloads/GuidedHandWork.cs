using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim.Robots.Payloads;

/// <summary>The hand and its tools at something that is taken apart or put right (<see cref="WorkPiece"/>). Every tool pushes back:
/// a blade stands on what it has not cut yet, a screw on its head, a part on whatever holds it.</summary>
public sealed partial class GuidedHand
{
    /// <summary>A screw takes so long under a driver that is pressed on well [s], and comes out so far [m].</summary>
    private const double ScrewTime = 1.1, ScrewOut = 0.012;
    private const double Light = 2.0, Firm = 6;

    private HandTool _wantsTool;
    private Vec3 _carry, _hold;
    private double _said, _tripped;
    private WorkPiece? _of;

    /// <summary>The tool in front, and how far it has come round (0..1).</summary>
    public HandTool Tool { get; private set; }
    public double Changed { get; private set; } = 1;
    /// <summary>The one before it (for the drawing).</summary>
    public HandTool Before { get; private set; }
    /// <summary>How fast the driver or the blade turns, and how hot it is (0..1). At 1 it stops until it has cooled down.</summary>
    public double Spin { get; private set; }
    public double Heat { get; private set; }
    public bool Tripped => _tripped > 0;
    /// <summary>The blade is stuck: pressed too hard.</summary>
    public bool Stalled { get; private set; }
    /// <summary>The chain of a saw has caught on a reinforcing bar: it stands still and is held fast until the trigger is let go.</summary>
    public bool Jammed { get; private set; }
    private Vec3 _jam;
    /// <summary>A chain that is pressed on to a bar this hard catches on it [N], and this is what it takes to pull it out as it is.</summary>
    private const double Catches = 9, Held = 120;
    /// <summary>How much it cuts right now (0..1), and where.</summary>
    public double Cutting { get; private set; }
    public Vec3 CutAt { get; private set; }
    /// <summary>How far the bar of a saw is out of its head beyond where it rests [m]: pressed into a wall it goes on to the other side of it.</summary>
    public double Feed { get; private set; }
    private double _feeds;
    /// <summary>How fast the bar runs out and in [m/s], and how far it shows on the other side of a wall [m].</summary>
    private const double FeedSpeed = 3, Shows = 0.02;
    /// <summary>How far the driver, the blade have turned [rad] (for the drawing).</summary>
    public double Angle { get; private set; }
    /// <summary>The wrist is turned this far off the straight line from the base, the head about its own axis [rad].</summary>
    public double Turned { get; private set; }
    public double Roll { get; private set; }
    /// <summary>The part it has hold of, and of what.</summary>
    public WorkPart? Part { get; private set; }
    public WorkPiece? PartOf => Part is null ? null : _of;
    /// <summary>What it is at (null: nothing near).</summary>
    public WorkPiece? At { get; private set; }
    /// <summary>It parted something that was still live.</summary>
    internal Action<Vec3, Peril>? Shocked { get; init; }
    /// <summary>It let go of a part that was out of its place.</summary>
    internal Action<WorkPiece, WorkPart>? Released { get; init; }

    private void LetGo()
    {
        if (Part is not { } p || _of is not { } w) return;
        Part = null;
        w.Version++;
        if (p.State == PartState.Held) Released?.Invoke(w, p);
    }

    private void Change(double dt)
    {
        if (_wantsTool != Tool && Array.IndexOf(ToolsArray, _wantsTool) >= 0 && Spin < 0.3)
        {
            LetGo();
            (Before, Tool, Changed, Grip) = (Tool, _wantsTool, 0, 0);
        }
        Changed = Math.Min(1, Changed + dt / Params.Swap);
    }
    internal HandTool[] ToolList => ToolsArray;
    private HandTool[] ToolsArray => _tools ??= new List<HandTool>(Params.Tools).ToArray();
    private HandTool[]? _tools;

    /// <summary>The unit works on it from the back (the blade itself goes through).</summary>
    private bool Behind(WorkPiece w) => w.Mirrored(_w.Position);

    private static double Beyond(WorkPiece w, Vec3 p)
    {
        if (!w.Blade) return (w.Nearest(p) - p).Length - (w.Spread ? 0.05 : w.Reach);
        // (however far in it is, it is still on that line)
        Vec3 d = w.Local(p) - w.Local(w.Nearest(p));
        return (d with { Y = d.Y < 0 ? Math.Min(0, d.Y + w.Thick) : d.Y }).Length - 0.05;
    }

    /// <summary>The fingers close: on a part if there is one between them.</summary>
    private bool Take(IReadOnlyList<WorkPiece> works, Action<Sound> heard)
    {
        double best = Params.Grasp;
        (WorkPiece, WorkPart, double)? found = null;
        foreach (WorkPiece w in works)
        {
            if (Beyond(w, Tip) > 0.1) continue;
            foreach (WorkPart p in w.Parts)
            {
                if (!w.Ready(p)) continue;
                Vec3 g = w.GripOf(p), along = w.Turn * p.GripAlong;
                double u = Math.Clamp(Vec3.Dot(Tip - g, along), -p.GripHalf, p.GripHalf), far = (g + along * u - Tip).Length;
                if (far < best) (best, found) = (far, (w, p, u));
            }
        }
        if (found is not { } f) return false;
        (_of, Part) = (f.Item1, f.Item2);
        _hold = f.Item2.GripAlong * f.Item3;
        heard(new Sound("grasp", Tip, 0.1));
        return true;
    }

    /// <summary>What it works on pushes back on the tip with this [N].</summary>
    /// <param name="inside">The blade is in this one: its solids are not in the way.</param>
    private Vec3 Work(double time, double dt, IReadOnlyList<WorkPiece> works, double strength, Mat3 body, ref bool touching, ref WorkPiece? inside, Action<Sound> heard)
    {
        bool turns = Tool is HandTool.Driver or HandTool.Grinder or HandTool.Saw or HandTool.Hammer;
        if (_tripped > 0) { _tripped -= dt; }
        bool on = turns && _wantsGrip && Changed >= 1 && _tripped <= 0 && !Jammed;
        Spin = Math.Clamp(Spin + (on ? dt / 0.35 : -dt / 0.45), 0, 1);
        Heat = Math.Max(0, Heat - 0.05 * dt);
        Angle = (Angle + Spin * dt * (Tool switch { HandTool.Driver => 16, HandTool.Hammer => 88, _ => 37 })) % Math.Tau;
        Cutting = 0;
        Stalled = false;
        _feeds = 0;
        if (Jammed && !_wantsGrip) Jammed = false;

        At = null;
        double least = 0.30;
        // (what can be cut anywhere only where there is nothing else: a trap often stands right before some)
        foreach (WorkPiece w in works) if (!w.Finished && Beyond(w, Tip) + (w.Carving is null ? 0 : 0.10) is var far && far < least) (least, At) = (far, w);
        // (blades close on what is between them, whatever else is about)
        if (Tool is HandTool.Shears or HandTool.Cutters)
        {
            double close = double.PositiveInfinity;
            foreach (WorkPiece w in works)
            {
                if (w.Finished || Beyond(w, Tip) > 0.30) continue;
                Vec3 l = w.Local(Tip);
                if (Between(w, Behind(w) ? l with { Y = -l.Y } : l, out double far) is not null && (far += w.Carving is null ? 0 : 0.02) < close) (close, At) = (far, w);
            }
        }
        if (Part is not null) At = _of;
        Face(dt, body);
        Vec3 force = Vec3.Zero;
        double pressed = 0;
        if (Jammed)
        {
            // (it hangs in its slit)
            Spin = Math.Max(0, Spin - 8 * dt);
            (touching, inside, _feeds) = (true, At, Feed);
            force = (_jam - Tip) * 6000 - Velocity * 25;
            if (force.Length > Held) force *= Held / force.Length;
        }
        else if (Part is not null) force = Pull(dt, ref touching, heard);
        else if (At is { } it && Changed >= 1)
        {
            // from behind, a thing with two sides is the same thing in a mirror
            Vec3 l = it.Local(Tip), v = it.Turn.TransposeMultiply(Velocity);
            bool behind = Behind(it);
            if (behind) (l, v) = (l with { Y = -l.Y }, v with { Y = -v.Y });
            Vec3 f = Tool switch
            {
                HandTool.Driver => Drive(it, l, v, dt, ref touching, out pressed, heard),
                HandTool.Grinder or HandTool.Saw => Cut(it, l, v, dt, strength, ref touching, ref inside, out pressed, heard),
                HandTool.Hammer => Hit(it, l, dt, strength, ref touching, out pressed, heard),
                HandTool.Cutters or HandTool.Shears => Close(it, l, v, dt, ref touching, ref inside, heard),
                _ => Vec3.Zero,
            };
            if (behind) f = f with { Y = -f.Y };
            force = it.Turn * f;
        }
        _pressed = pressed;
        if (Spin > 0.05 && time >= _said)
        {
            // it runs, and is heard: a blade that cuts far more than one that idles
            _said = time + 0.2;
            heard(new Sound(Tool switch { HandTool.Driver => "screw", HandTool.Grinder => "grind", HandTool.Hammer => "hammer", _ => "saw" }, Tip, Math.Clamp(0.25 * Spin + 0.75 * pressed / strength, 0, 1)));
        }
        Feed += Math.Clamp(_feeds - Feed, -FeedSpeed * dt, FeedSpeed * dt);
        if (Cutting > 0) force += new Vec3(Math.Sin(time * 211), Math.Sin(time * 173), Math.Sin(time * 257)) * (0.05 * strength * Cutting); // it shakes
        return force;
    }

    /// <summary>The wrist turns to face what is before it, as far as the arm reaches then, and the head to the line it cuts.</summary>
    private void Face(double dt, Mat3 body)
    {
        // (held free it is as the operator wants it)
        double want = 0, roll = Tool == HandTool.Saw ? Upright(-Wants) : 0, square = 0;
        if (Params.Swivel > 0 && At is { } w)
        {
            Vec3 out_ = w.Turn * (Vec3.UnitY * w.SideOf(_w.Position));
            Vec3 way = body.TransposeMultiply(out_ * -1);
            double off = square = Math.IEEERemainder(Math.Atan2(way.Y, way.X) - Math.Atan2(Rest.Y, Rest.X), Math.Tau);
            if (!w.Spread && Math.Abs(off) < Params.Swivel + 0.3)
            {
                off = Math.Clamp(off, -Params.Swivel, Params.Swivel);
                for (int i = 0; i <= 24; i++)
                {
                    want = off * (1 - i / 24.0);
                    double a = Math.Atan2(Rest.Y, Rest.X) + want;
                    Vec3 wrist = Rest - new Vec3(Math.Cos(a), Math.Sin(a), 0) * Params.Fingers;
                    if (MathUtil.Hypot(MathUtil.Hypot(wrist.X, wrist.Y), wrist.Z - Params.Rise) < Params.Wrist * 1.02) break;
                }
            }
            if (Tool is HandTool.Shears or HandTool.Cutters && Along(w) is { } along)
            {
                // blades part a bar where they stand square to it: the pin they turn on lies along it
                Vec3 d = body.TransposeMultiply(w.Turn * along);
                double to = Math.Atan2(Rest.Y, Rest.X) + want;
                roll = Math.Atan2(d.Z, d.Y * Math.Cos(to) - d.X * Math.Sin(to));
                if (roll > Math.PI / 2 + 0.01) roll -= Math.PI; else if (roll < -Math.PI / 2 + 0.01) roll += Math.PI;
            }
            if (Tool == HandTool.Saw)
            {
                double near = 0.12;
                Vec3 l = w.Local(Tip);
                foreach (Joint j in w.Joints)
                {
                    if (!j.Line || j.Done) continue;
                    double u = Math.Clamp(Vec3.Dot(l - j.At, j.To - j.At) / (j.Length * j.Length), 0, 1), far = MathUtil.Hypot(l.X - (j.At + (j.To - j.At) * u).X, l.Z - (j.At + (j.To - j.At) * u).Z);
                    if (far >= near - 1e-6) continue;
                    // (the plane of the blade lies along it, whichever way that is)
                    Vec3 d = body.TransposeMultiply(w.Turn * (j.To - j.At));
                    double to = Math.Atan2(Rest.Y, Rest.X) + want;
                    (near, roll) = (far, Upright(Math.Atan2(d.X * Math.Sin(to) - d.Y * Math.Cos(to), d.Z)));
                }
            }
        }
        double most = 2.2 * dt;
        Turned += Math.Clamp(want - Turned, -most, most);
        Askew = At is null or { Spread: true } ? 0 : Math.Abs(square - Turned);
        Roll += Math.Clamp(roll - Roll, -most, most);
    }

    /// <summary>A blade turned half round is the same blade.</summary>
    private static double Upright(double a)
    {
        a = Math.IEEERemainder(a, Math.PI);
        return a < -Math.PI / 2 + 0.02 ? a + Math.PI : a;
    }

    /// <summary>Which way the nearest thing runs that these blades are for (null: there is none near), in the frame of what it is on.</summary>
    private Vec3? Along(WorkPiece w)
    {
        Vec3 l = w.Local(Tip);
        if (Behind(w)) l = l with { Y = -l.Y };
        double near = 0.16;
        Vec3? way = null;
        foreach (Joint j in w.Joints)
        {
            if (j.Done || j.Path.Length < 2 || !j.Takes(Tool)) continue;
            for (int i = 0; i + 1 < j.Path.Length; i++)
            {
                Vec3 a = j.Path[i], d = j.Path[i + 1] - a;
                double u = Math.Clamp(Vec3.Dot(l - a, d) / Vec3.Dot(d, d), 0, 1), far = (a + d * u - l).Length;
                if (far < near) (near, way) = (far, d.Normalized());
            }
        }
        return way is { } v && Behind(w) ? v with { Y = -v.Y } : way;
    }

    /// <summary>How far off square the wrist stands to what is before it [rad]: it turns only so far, and reaches only so far when it does.</summary>
    public double Askew { get; private set; }
    /// <summary>A blade this far off square does not go into a wall at all: its motor would be the first to touch [rad].</summary>
    public const double TooAskew = 0.42;

    /// <summary>The front of the tool, before the middle of the ball it touches things with.</summary>
    private Vec3 Front(Vec3 l) => l - Vec3.UnitY * Params.Radius;

    private Vec3 Drive(WorkPiece w, Vec3 l, Vec3 v, double dt, ref bool touching, out double pressed, Action<Sound> heard)
    {
        pressed = 0;
        Vec3 p = Front(l);
        Joint? on = null;
        double best = 0.013, high = 0;
        foreach (Joint j in w.Joints)
        {
            if (j.Kind != JointKind.Screw || !w.Ready(j)) continue;
            Vec3 d = p - j.At;
            double up = Vec3.Dot(d, j.Out) - 0.004 - ScrewOut * j.Progress, off = (d - j.Out * Vec3.Dot(d, j.Out)).Length;
            if (up is > -0.012 and < 0.02 && off < best) (best, on, high) = (off, j, up);
        }
        if (on is null) return Vec3.Zero;
        Vec3 aside = (p - on.At) - on.Out * Vec3.Dot(p - on.At, on.Out);
        Vec3 f = aside * -1600 - (v - on.Out * Vec3.Dot(v, on.Out)) * 8;
        if (f.Length > 6) f *= 6 / f.Length;
        if (high >= 0) return f;
        touching = true;
        pressed = Math.Max(0, -high * Hard - Soft * Vec3.Dot(v, on.Out));
        f += on.Out * pressed;
        if (Spin < 0.7) return f;
        if (pressed < Light) { if (on.Progress > 0 || pressed > 0.4) Say("slip", 0.15, heard); return f; }
        on.Progress = Math.Min(1, on.Progress + dt / ScrewTime * Math.Min(1, pressed / Firm));
        Cutting = 0;
        w.Version++;
        if (on.Progress < 1) return f;
        on.Done = true;
        w.Bits.Add(new Bit { Model = ("fittings", "screw"), At = w.World(on.At + on.Out * (ScrewOut + 0.008)), Turn = w.Turn, Speed = w.Turn * on.Out * 0.25 });
        w.Moving = true;
        heard(new Sound("screw_out", Tip, 0.3));
        if (w.Live(on)) Shocked?.Invoke(Tip, on.Peril);
        return f;
    }

    private double _spoke;
    private void Say(string what, double loud, Action<Sound> heard)
    {
        if (_ordersAt - _spoke < 0.3) return;
        _spoke = _ordersAt;
        heard(new Sound(what, Tip, loud));
    }

    /// <summary>A disc or the nose of a bar that stands on the bottom of its own cut: it goes in where it is pressed, and along only as it cuts.</summary>
    private Vec3 Cut(WorkPiece w, Vec3 l, Vec3 v, double dt, double strength, ref bool touching, ref WorkPiece? inside, out double pressed, Action<Sound> heard)
    {
        pressed = 0;
        Vec3 p = Front(l);
        Joint? on = null;
        double best = 1, s = 0, deep = 0, off = 0, r = Params.Blade, past = Math.Max(0.8 * r, 0.05);
        Vec3 e = default, side = default;
        foreach (Joint j in w.Joints)
        {
            if (!j.Line || j.Tool != Tool || j.Done || !w.Clear(j.Behind)) continue;
            Vec3 d = p - j.At, way = (j.To - j.At) * (1 / j.Length), across = Vec3.Cross(way, j.Out);
            double u = Vec3.Dot(d, way), into = -Vec3.Dot(d, j.Out), a = Vec3.Dot(d, across);
            if (into < -0.03 || Math.Abs(a) > (into > 0.004 ? 0.03 : 0.016) || u < -past || u > j.Length + past) continue;
            if (Math.Abs(a) < best) (best, on, s, deep, off, e, side) = (Math.Abs(a), j, u, into, a, way, across);
        }
        if (on is null) return Vec3.Zero;
        Vec3 f = side * Math.Clamp(-3000 * off - 15 * Vec3.Dot(v, side), -14, 14);
        // (at the end of the line the blade finds its way too)
        double room = Tool == HandTool.Saw ? Math.Clamp((TooAskew - Askew) / 0.12, 0, 1) : 1;
        if (room > 0 && (deep > 0 || Spin > 0.3)) inside = w;
        if (deep <= 0 || room <= 0) return f;
        touching = true;
        if (Tool == HandTool.Saw) _feeds = Math.Min(1, deep / on.Deep) * Math.Max(0, w.Thick + Shows - on.Deep);
        int n = on.Cut.Length;
        double piece = on.Length / n;
        const double stiff = 2200;
        for (int i = 0; i < n; i++)
        {
            double q = (i + 0.5) * piece - s;
            if (Math.Abs(q) >= r || on.Cut[i] >= 1) continue;
            double most_ = Tool == HandTool.Saw ? w.Deepest(on, (i + 0.5) * piece) / on.Deep : 1;
            double drop = Math.Sqrt(r * r - q * q), over = deep - (r - drop) - on.Cut[i] * on.Deep;
            // (what stands back a little is reached for, and nothing stops a blade before it runs)
            if (w.Blade) over = Spin > 0.55 ? over - Further(on, i) : 0;
            if (over <= 0) continue;
            double push = stiff * over;
            f += (on.Out * drop - e * q) * (push / r);
            pressed += push;
            // concrete gives way, steel does not
            if (on.Cut[i] >= most_ - 1e-9) { if (push > Catches && Spin > 0.55 && most_ * on.Deep < WorkPiece.OnBar + 0.002) Jammed = true; continue; }
            if (Spin > 0.55) on.Cut[i] = Math.Min(most_, on.Cut[i] + Params.Bite * w.Ease * push * Spin / (piece * on.Deep) * dt);
            if (on.Cut[i] > 0.97) on.Cut[i] = most_ < 1 ? on.Cut[i] : 1;
        }
        // the hub, or what is under the weld
        double most = on.Deep * room + 0.003 + (w.Blade ? Further(on, Math.Clamp((int)(s / piece), 0, n - 1)) : 0);
        if (deep > most) f += on.Out * (Hard * (deep - most));
        f -= v * 10;
        if (pressed <= 0) return f;
        w.Version++;
        if (Jammed)
        {
            (_jam, Stalled) = (Tip, true);
            CutAt = w.World(Behind(w) ? (p with { Y = -p.Y }) : p);
            Heat = Math.Min(0.95, Heat + 0.06);
            heard(new Sound("jam", Tip, 0.8));
            return f;
        }
        if (Spin > 0.55)
        {
            double hard = Math.Min(1.2, pressed / strength);
            Cutting = Math.Min(1, 0.3 + hard);
            CutAt = w.World(Behind(w) ? (p with { Y = -p.Y }) : p);
            Heat += 0.11 * Math.Pow(hard, 1.5) * dt;
            if (hard > 0.92) { Spin = Math.Max(0, Spin - 4.5 * dt); Stalled = Spin < 0.75; }
            if (Heat >= 1) { (Heat, _tripped) = (1, 5); heard(new Sound("trip", Tip, 0.4)); }
        }
        else if (Spin > 0) { Stalled = true; Spin = Math.Max(0, Spin - 6 * dt); }
        if (w.Blade ? Parted(on) : on.Share > 0.965)
        {
            Array.Fill(on.Cut, 1);
            on.Done = true;
            heard(new Sound("cut_through", Tip, 0.5));
            if (w.Live(on)) Shocked?.Invoke(Tip, on.Peril);
        }
        return f;
    }

    /// <summary>What there is of something along a line is cut, but for a last bit that breaks by itself.</summary>
    private static bool Parted(Joint line)
    {
        int all = 0;
        double left = 0;
        for (int i = 0; i < line.Cut.Length; i++) if (!double.IsNaN(line.On![i])) { all++; left += 1 - line.Cut[i]; }
        return left < Math.Max(0.5, 0.035 * all);
    }

    /// <summary>So much further in than where a line begins there is something to cut [m]; what is far behind goes with what is before it.</summary>
    private static double Further(Joint line, int cell) => line.On is { } on && !double.IsNaN(on[cell]) ? Math.Min(on[cell], 0.10) : 0;

    /// <summary>A spot goes to pieces under a hammer that is pressed on well in so long [s].</summary>
    private const double HitTime = 1.6, Leans = 14;

    /// <summary>A chisel on concrete that stands by itself: it has to stay where it is and be pressed on, and then the cracks run.</summary>
    private Vec3 Hit(WorkPiece w, Vec3 l, double dt, double strength, ref bool touching, out double pressed, Action<Sound> heard)
    {
        pressed = 0;
        Vec3 p = Front(l);
        Joint? on = null;
        double best = 0.045;
        foreach (Joint j in w.Joints)
        {
            if (j.Kind != JointKind.Spot || !w.Ready(j)) continue;
            Vec3 d = p - j.At;
            double up = Vec3.Dot(d, j.Out), off = (d - j.Out * up).Length;
            if (Math.Abs(up) < 0.02 && off < best) (best, on) = (off, j);
        }
        if (on is null) return Vec3.Zero;
        double into = -Vec3.Dot(p - on.At, on.Out);
        if (into <= 0) return Vec3.Zero;
        touching = true;
        pressed = Math.Min(strength, into * Hard);
        Vec3 aside = p - on.At + on.Out * into, f = aside * -900;
        if (f.Length > 12) f *= 12 / f.Length;
        if (Spin < 0.7 || pressed < Light) return f;
        if (Math.Sin(Angle) > 0.8) f += on.Out * (0.5 * strength); // (it kicks back)
        on.Progress = Math.Min(1, on.Progress + dt / HitTime * Math.Min(1, pressed / Leans));
        Cutting = Math.Min(1, 0.4 + pressed / strength);
        CutAt = w.World(Behind(w) ? (p with { Y = -p.Y }) : p);
        w.Version++;
        if (on.Progress < 1) return f;
        on.Done = true;
        heard(new Sound("concrete_cracks", Tip, 1));
        return f;
    }

    /// <summary>Jaws that close on a cable, or slowly on a bar.</summary>
    private Vec3 Close(WorkPiece w, Vec3 l, Vec3 v, double dt, ref bool touching, ref WorkPiece? inside, Action<Sound> heard)
    {
        bool slow = Tool == HandTool.Shears;
        if (Between(w, l, out _) is not { } found) return Vec3.Zero;
        var (on, at) = found;
        touching = true;
        if (on.Free) (inside, on.Bitten) = (w, at); // (it is between the blades)
        Vec3 f = (at - l) * 500 - v * 6;
        if (f.Length > 6) f *= 6 / f.Length;
        if (slow)
        {
            if (!_wantsGrip) return f;
            f = (at - l) * 2500 - v * 25; // it bites
            on.Progress = Math.Max(on.Progress, Math.Min(1, Grip));
            Say("shears", 0.5, heard);
        }
        if (Grip < 0.93) return f;
        on.Progress = 1;
        on.Done = true;
        w.Version++;
        if (on.Across >= 0) Break(w, on);
        heard(new Sound(on.Kind == JointKind.Bar ? "bar_cut" : "snip", Tip, on.Kind == JointKind.Bar ? 1 : 0.25));
        if (w.Live(on)) Shocked?.Invoke(Tip, on.Peril);
        return f;
    }

    /// <summary>What the blades have between them, and where they meet it.</summary>
    /// <param name="l">Where they are, as the thing sees it.</param>
    /// <param name="best">How far off [m].</param>
    private (Joint On, Vec3 At)? Between(WorkPiece w, Vec3 l, out double best)
    {
        bool slow = Tool == HandTool.Shears;
        Joint? on = null;
        best = slow ? 0.036 : 0.020;
        Vec3 at = default;
        foreach (Joint j in w.Joints)
        {
            if (!j.Takes(Tool) || !w.Ready(j)) continue;
            if (j.Free)
            {
                Vec3 d = j.Path[^1] - j.Path[0], q = j.Path[0] + d * Math.Clamp(Vec3.Dot(l - j.Path[0], d) / Vec3.Dot(d, d), 0, 1);
                // (round something thick they close from further off)
                double far = (q - l).Length - (j.Radius > 0.01 ? j.Radius : 0);
                if (far < best) (best, on, at) = (far, j, q);
                continue;
            }
            // a cable anywhere along it but its very ends
            int a = slow ? 0 : 1, b = slow ? 0 : j.Path.Length - 2;
            for (int i = a; i <= b; i++)
            {
                Vec3 q = slow ? j.At : j.Path[i];
                if ((q - l).Length < best) (best, on, at) = ((q - l).Length, j, q);
            }
        }
        return on is null ? null : (on, at);
    }

    /// <summary>With the bar goes the concrete round it that no saw got at.</summary>
    private void Break(WorkPiece w, Joint bar)
    {
        Joint line = w.Joints[bar.Across];
        double at = Vec3.Dot(bar.At - line.At, line.To - line.At) / line.Length, piece = line.Length / line.Cut.Length;
        for (int i = 0; i < line.Cut.Length; i++) if (Math.Abs((i + 0.5) * piece - at) < WorkPiece.Nose + 0.015) line.Cut[i] = 1;
        if (line.Share > 0.965) { Array.Fill(line.Cut, 1); line.Done = true; }
    }

    /// <summary>A part in the fingers: on its slide it gives way against its friction, out of it it is carried.</summary>
    private Vec3 Pull(double dt, ref bool touching, Action<Sound> heard)
    {
        (WorkPiece w, WorkPart p) = (_of!, Part!);
        touching = true;
        if (p.State == PartState.Seated)
        {
            Vec3 grip = w.GripOf(p) + w.Turn * _hold, off = grip - Tip, way = w.Turn * p.Way;
            if (off.Length > Params.Slip) { _wantsGrip = false; heard(new Sound("slip", Tip, 0.3)); LetGo(); return Vec3.Zero; }
            Vec3 bond = off * 2500 - Velocity * 14;
            double along = -Vec3.Dot(bond, way), over = Math.Abs(along) - p.Friction, most = w.Loose(p) ? p.Travel : 0.0012;
            if (bond.Length > p.Tears && over > 0)
            {
                p.Torn = true;
                heard(new Sound("tear", Tip, 0.3));
            }
            if (over > 0)
            {
                double was = p.Out;
                p.Out = Math.Clamp(p.Out + Math.Sign(along) * Math.Min(0.45, over / 25) * dt, 0, Math.Max(most, p.Stays ? p.Travel : 0));
                if (p.Out != was)
                {
                    w.Version++;
                    p.Pulled |= p.Out > 0.8 * p.Travel;
                    if (p.Stays && (was <= 0.8 * p.Travel) != (p.Out <= 0.8 * p.Travel)) heard(new Sound(p.Role == PartRole.Drawer ? "drawer" : "isolator", Tip, 0.4));
                }
            }
            if (p.Stays || p.Out < p.Travel - 1e-9) return bond;
            (p.At, p.Turn) = w.Where(p);
            p.State = PartState.Held;
            _carry = p.At - Tip;
            w.Version++;
            heard(new Sound(p.Role == PartRole.Paper ? "paper" : "part_out", Tip, 0.3));
            w.OnOut?.Invoke(p);
            return bond;
        }
        p.At = Tip + _carry;
        w.Version++;
        Vec3 f = Velocity * (-10 * Math.Min(1, (p.Loot?.Mass ?? 0.2) * 2)); // it is something to carry
        if (p.Lead is not null && w.LeadOf(p) - p.At is var back && back.Length > 0.22) f += back * (400 * (1 - 0.22 / back.Length));
        // (any free place of its kind will do: the nearest)
        if (p.Fits.Length > 0)
            foreach (WorkPart o in w.Parts)
                if (o.Fits == p.Fits && !ReferenceEquals(o, p) && o.State != PartState.Plugged && (w.World(o.Socket!.Value) - p.At).Length < (w.World(p.Socket!.Value) - p.At).Length - 0.005) (o.Socket, p.Socket) = (p.Socket, o.Socket);
        if (p.Socket is not { } s || !w.Clear(p.SocketBehind)) return f;
        Vec3 to = w.World(s) - p.At;
        if (to.Length < 0.045) f += to * 150;
        if (to.Length > 0.013) return f;
        p.State = PartState.Plugged;
        Part = null;
        _wantsGrip = false;
        heard(new Sound("fuse_in", Tip, 0.4));
        return f;
    }
}
