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
    /// <summary>How much it cuts right now (0..1), and where.</summary>
    public double Cutting { get; private set; }
    public Vec3 CutAt { get; private set; }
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
    private bool Behind(WorkPiece w) => w.TwoSided && w.Local(_w.Position).Y < 0;

    private static double Beyond(WorkPiece w, Vec3 p) => (w.Middle - p).Length - w.Reach;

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
        bool turns = Tool is HandTool.Driver or HandTool.Grinder or HandTool.Saw;
        if (_tripped > 0) { _tripped -= dt; }
        bool on = turns && _wantsGrip && Changed >= 1 && _tripped <= 0;
        Spin = Math.Clamp(Spin + (on ? dt / 0.35 : -dt / 0.45), 0, 1);
        Heat = Math.Max(0, Heat - 0.05 * dt);
        Angle = (Angle + Spin * dt * (Tool == HandTool.Driver ? 16 : 37)) % Math.Tau;
        Cutting = 0;
        Stalled = false;

        At = null;
        double least = 0.30;
        foreach (WorkPiece w in works) if (!w.Finished && Beyond(w, Tip) is var far && far < least) (least, At) = (far, w);
        if (Part is not null) At = _of;
        Face(dt, body);
        Vec3 force = Vec3.Zero;
        double pressed = 0;
        if (Part is not null) force = Pull(dt, ref touching, heard);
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
                HandTool.Cutters or HandTool.Shears => Close(it, l, v, dt, ref touching, heard),
                _ => Vec3.Zero,
            };
            if (behind) f = f with { Y = -f.Y };
            force = it.Turn * f;
        }
        if (Spin > 0.05 && time >= _said)
        {
            // it runs, and is heard: a blade that cuts far more than one that idles
            _said = time + 0.2;
            heard(new Sound(Tool switch { HandTool.Driver => "screw", HandTool.Grinder => "grind", _ => "saw" }, Tip, Math.Clamp(0.25 * Spin + 0.75 * pressed / strength, 0, 1)));
        }
        if (Cutting > 0) force += new Vec3(Math.Sin(time * 211), Math.Sin(time * 173), Math.Sin(time * 257)) * (0.05 * strength * Cutting); // it shakes
        return force;
    }

    /// <summary>The wrist turns to face what is before it, as far as the arm reaches then, and the head to the line it cuts.</summary>
    private void Face(double dt, Mat3 body)
    {
        double want = 0, roll = 0, square = 0;
        if (Params.Swivel > 0 && At is { } w)
        {
            Vec3 out_ = w.Turn * Vec3.UnitY;
            if (Behind(w)) out_ *= -1;
            Vec3 way = body.TransposeMultiply(out_ * -1);
            double off = square = Math.IEEERemainder(Math.Atan2(way.Y, way.X) - Math.Atan2(Local.Y, Local.X), Math.Tau);
            if (Math.Abs(off) < Params.Swivel + 0.3)
            {
                off = Math.Clamp(off, -Params.Swivel, Params.Swivel);
                for (int i = 0; i <= 24; i++)
                {
                    want = off * (1 - i / 24.0);
                    double a = Math.Atan2(Local.Y, Local.X) + want;
                    Vec3 wrist = Local - new Vec3(Math.Cos(a), Math.Sin(a), 0) * Params.Fingers;
                    if (MathUtil.Hypot(MathUtil.Hypot(wrist.X, wrist.Y), wrist.Z - Params.Rise) < Params.Wrist * 1.02) break;
                }
            }
            if (Tool == HandTool.Saw)
            {
                double near = 0.12;
                Vec3 l = w.Local(Tip);
                foreach (Joint j in w.Joints)
                {
                    if (!j.Line || j.Done) continue;
                    double u = Math.Clamp(Vec3.Dot(l - j.At, j.To - j.At) / (j.Length * j.Length), 0, 1), far = MathUtil.Hypot(l.X - (j.At + (j.To - j.At) * u).X, l.Z - (j.At + (j.To - j.At) * u).Z);
                    if (far < near - 1e-6) (near, roll) = (far, Math.Abs(j.To.X - j.At.X) > Math.Abs(j.To.Z - j.At.Z) ? Math.PI / 2 : 0);
                }
            }
        }
        double most = 2.2 * dt;
        Turned += Math.Clamp(want - Turned, -most, most);
        Askew = At is null ? 0 : Math.Abs(square - Turned);
        Roll += Math.Clamp(roll - Roll, -most, most);
    }

    /// <summary>How far off square the wrist stands to what is before it [rad]: it turns only so far, and reaches only so far when it does.</summary>
    public double Askew { get; private set; }
    /// <summary>A disc this far off square does not go into a wall at all: its motor would be the first to touch [rad].</summary>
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

    /// <summary>A disc that stands on the bottom of its own cut: it goes in where it is pressed, and along only as it cuts.</summary>
    private Vec3 Cut(WorkPiece w, Vec3 l, Vec3 v, double dt, double strength, ref bool touching, ref WorkPiece? inside, out double pressed, Action<Sound> heard)
    {
        pressed = 0;
        Vec3 p = Front(l);
        Joint? on = null;
        double best = 1, s = 0, deep = 0, off = 0, r = Params.Blade;
        Vec3 e = default, side = default;
        foreach (Joint j in w.Joints)
        {
            if (!j.Line || j.Tool != Tool || !w.Ready(j)) continue;
            Vec3 d = p - j.At, way = (j.To - j.At) * (1 / j.Length), across = Vec3.Cross(way, j.Out);
            double u = Vec3.Dot(d, way), into = -Vec3.Dot(d, j.Out), a = Vec3.Dot(d, across);
            if (into < -0.03 || Math.Abs(a) > (into > 0.004 ? 0.03 : 0.016) || u < -0.8 * r || u > j.Length + 0.8 * r) continue;
            if (Math.Abs(a) < best) (best, on, s, deep, off, e, side) = (Math.Abs(a), j, u, into, a, way, across);
        }
        if (on is null) return Vec3.Zero;
        Vec3 f = side * Math.Clamp(-3000 * off - 15 * Vec3.Dot(v, side), -14, 14);
        // at the end of the line the disc finds its way too
        double room = Tool == HandTool.Saw ? Math.Clamp((TooAskew - Askew) / 0.12, 0, 1) : 1;
        if (room > 0 && (deep > 0 || Spin > 0.3)) inside = w;
        if (deep <= 0 || room <= 0) return f;
        touching = true;
        int n = on.Cut.Length;
        double piece = on.Length / n;
        const double stiff = 2200;
        for (int i = 0; i < n; i++)
        {
            double q = (i + 0.5) * piece - s;
            if (Math.Abs(q) >= r || on.Cut[i] >= 1) continue;
            double drop = Math.Sqrt(r * r - q * q), over = deep - (r - drop) - on.Cut[i] * on.Deep;
            if (over <= 0) continue;
            double push = stiff * over;
            f += (on.Out * drop - e * q) * (push / r);
            pressed += push;
            if (Spin > 0.55) on.Cut[i] = Math.Min(1, on.Cut[i] + Params.Bite * w.Ease * push * Spin / (piece * on.Deep) * dt);
        }
        // the hub, or what is under the weld
        double most = on.Deep * room + 0.003;
        if (deep > most) f += on.Out * (Hard * (deep - most));
        f -= v * 10;
        if (pressed <= 0) return f;
        w.Version++;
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
        if (on.Share > 0.965)
        {
            Array.Fill(on.Cut, 1);
            on.Done = true;
            heard(new Sound("cut_through", Tip, 0.5));
            if (w.Live(on)) Shocked?.Invoke(Tip, on.Peril);
        }
        return f;
    }

    /// <summary>Jaws that close on a cable, or slowly on a bar.</summary>
    private Vec3 Close(WorkPiece w, Vec3 l, Vec3 v, double dt, ref bool touching, Action<Sound> heard)
    {
        JointKind kind = Tool == HandTool.Shears ? JointKind.Bar : JointKind.Cable;
        Joint? on = null;
        double best = kind == JointKind.Bar ? 0.036 : 0.020;
        Vec3 at = default;
        foreach (Joint j in w.Joints)
        {
            if (j.Kind != kind || !w.Ready(j)) continue;
            // a cable anywhere along it but its very ends
            int a = kind == JointKind.Cable ? 1 : 0, b = kind == JointKind.Cable ? j.Path.Length - 2 : 0;
            for (int i = a; i <= b; i++)
            {
                Vec3 q = kind == JointKind.Bar ? j.At : j.Path[i];
                if ((q - l).Length < best) (best, on, at) = ((q - l).Length, j, q);
            }
        }
        if (on is null) return Vec3.Zero;
        touching = true;
        Vec3 f = (at - l) * 500 - v * 6;
        if (f.Length > 6) f *= 6 / f.Length;
        if (kind == JointKind.Bar)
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
        heard(new Sound(kind == JointKind.Bar ? "bar_cut" : "snip", Tip, kind == JointKind.Bar ? 1 : 0.25));
        if (w.Live(on)) Shocked?.Invoke(Tip, on.Peril);
        return f;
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
