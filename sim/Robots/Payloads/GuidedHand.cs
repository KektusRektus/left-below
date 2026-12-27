using System;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Work;

namespace LeftBelow.Sim.Robots.Payloads;

/// <summary>What the hand can do.</summary>
public sealed record HandParams
{
    /// <summary>What it can have at its end, in the order of the operator's keys.</summary>
    public System.Collections.Generic.IReadOnlyList<HandTool> Tools { get; init; } = new[] { HandTool.Gripper };
    /// <summary>How high its shoulder is over its base [m], and how long another tool takes to come round [s].</summary>
    public double Rise { get; init; }
    public double Swap { get; init; } = 0.4;
    /// <summary>The wrist turns this far to either side to face what it works on [rad].</summary>
    public double Swivel { get; init; }
    /// <summary>The blade it has: its radius (a bar: of its nose) [m], and how much it cuts for each newton it is pressed with [m2/s/N].</summary>
    public double Blade { get; init; } = 0.025;
    public double Bite { get; init; } = 1.1e-5;
    /// <summary>The tip from the wrist [m]; the wrist reaches this far from the arm's base.</summary>
    public double Fingers { get; init; } = 0.05;
    public double Wrist { get; init; } = 0.29;
    /// <summary>The tip's distance from the base's axis, at least [m], and how far it swings to either side [rad].</summary>
    public double Least { get; init; } = 0.06;
    public double Side { get; init; } = 120 * MathUtil.Deg;
    /// <summary>How fast it goes [m/s].</summary>
    public double Speed { get; init; } = 0.32;
    /// <summary>It pushes with this moment at the shoulder [N m]: the further out, the weaker. Never more than <see cref="Force"/> [N].</summary>
    public double Torque { get; init; } = 2.6;
    public double Force { get; init; } = 14;
    /// <summary>What moves with the tip [kg], and how stiffly it follows [N/m, N s/m].</summary>
    public double Mass { get; init; } = 0.25;
    public double Stiffness { get; init; } = 900;
    public double Damping { get; init; } = 30;
    /// <summary>The tip is a ball of this radius [m]; it takes hold of what is this near [m].</summary>
    public double Radius { get; init; } = 0.012;
    public double Grasp { get; init; } = 0.028;
    /// <summary>How long the fingers take to close, the arm to unfold and to fold again [s].</summary>
    public double Close { get; init; } = 0.22;
    public double Unfold { get; init; } = 0.9;
    /// <summary>What it holds slips out when it is this far away [m].</summary>
    public double Slip { get; init; } = 0.035;
    /// <summary>The unit creeps while the hand is out [m/s, rad/s].</summary>
    public double Creep { get; init; } = 0.10;
    public double CreepTurn { get; init; } = 0.35;
    /// <summary>Its head runs out by itself while the trigger is held, so far [m], and leans on what it meets with this share of what the arm holds against (0: it has no slide).</summary>
    public double Slide { get; init; }
    public double Lean { get; init; } = 0.58;
    /// <summary>Its camera from the wrist [m], and how far down it looks [rad].</summary>
    public Vec3 Lens { get; init; } = new(-0.07, 0, 0.065);
    public double LooksDown { get; init; } = 20 * MathUtil.Deg;
    /// <summary>Pictures a second, at most.</summary>
    public double Pictures { get; init; } = 14;
}

/// <summary>
/// The arm led by the operator: they say where the tip should be and whether it grips, over the radio. It goes there as fast and
/// as hard as it can, stops at what is in the way, and turns what gives way. The unit stands where it was parked, and
/// everything is worked on from there.
/// </summary>
public sealed partial class GuidedHand
{
    private const double Hard = 5000, Soft = 12, OrderPeriod = 0.05;

    private readonly WalkerRobot _w;
    private readonly Vec3 _mount;
    private readonly Rng _radio;
    private Vec3 _wanted, _goal, _held;
    private bool _wantsGrip, _leaving;
    private (Vec3 Aim, bool Grip, HandTool Tool, double Turn)? _order;
    private double _ordersAt, _tapped = -9, _slipped;
    private bool _touched;

    internal GuidedHand(WalkerRobot w, HandParams p, double time, Vec3 aim, Rng radio)
    {
        (_w, Params, Started, _radio, _mount) = (w, p, time, radio, ArmModel.Mount(w.Params));
        Tool = _wantsTool = p.Tools[0];
        _wanted = _goal = Within(aim);
        Local = _goal;
        Tip = World(_goal);
    }

    public HandParams Params { get; }
    public double Started { get; }
    /// <summary>The tip in the world and from the arm's base in the unit's frame [m] (truth), and its speed.</summary>
    public Vec3 Tip { get; private set; }
    public Vec3 Local { get; private set; }
    public Vec3 Velocity { get; private set; }
    /// <summary>Where the last order that came through wants it, from the arm's base in the unit's frame [m].</summary>
    public Vec3 Wanted => _wanted;
    /// <summary>How far it is unfolded, and how far the fingers are closed (0..1).</summary>
    public double Out { get; private set; }
    public double Grip { get; private set; }
    /// <summary>How much of what it can do it uses (0..1).</summary>
    public double Load { get; private set; }
    public bool Touching { get; private set; }
    /// <summary>The lever it has hold of (null: none).</summary>
    public SwitchLever? Holding { get; private set; }
    /// <summary>It folds and is gone then.</summary>
    public bool Leaving => _leaving;
    /// <summary>The work is low down: a tall unit goes down on its legs for it.</summary>
    public bool Low { get; internal init; }
    internal bool Gone => _leaving && Out <= 0;
    /// <summary>The loudest it was so far (0..1).</summary>
    public double Loudest { get; private set; }
    /// <summary>Its camera (null: nobody looks), and how many pictures went out.</summary>
    internal Sensors.CameraSensor? Eye { get; init; }
    internal int Pictures { get; set; }
    internal double NextPicture { get; set; }
    /// <summary>Where its camera was when it took the picture that is being worked out.</summary>
    internal (Vec3 At, Quat Turned) Shot { get; set; }

    private Vec3 World(Vec3 local) => _w.Position + Mat3.FromQuat(_w.Attitude) * (_mount + local);

    /// <summary>The nearest to <paramref name="aim"/> the hand can be (from the arm's base, in the unit's frame).</summary>
    public Vec3 Within(Vec3 aim) => Within(aim, _w.Params.Chassis.BodySize, _mount, Params);

    /// <summary>As the operator's side works it out.</summary>
    public static Vec3 Within(Vec3 aim, Vec3 body, Vec3 mount, HandParams p)
    {
        double yaw = Math.Clamp(Math.Atan2(aim.Y, aim.X), -p.Side, p.Side), far = Math.Max(p.Least, MathUtil.Hypot(aim.X, aim.Y)), up = aim.Z;
        double x = mount.X + far * Math.Cos(yaw), y = mount.Y + far * Math.Sin(yaw);
        // (not into its own deck)
        if (Math.Abs(x) < body.X / 2 + 0.015 && Math.Abs(y) < body.Y / 2 + 0.015) up = Math.Max(up, 0.03);
        double wrist = far - p.Fingers, l = MathUtil.Hypot(wrist, up - p.Rise);
        if (l > p.Wrist)
        {
            up = Math.Clamp(up, p.Rise - 0.97 * p.Wrist, p.Rise + 0.97 * p.Wrist);
            wrist = Math.Min(wrist, Math.Sqrt(p.Wrist * p.Wrist - (up - p.Rise) * (up - p.Rise)));
            far = Math.Max(p.Least, wrist + p.Fingers);
        }
        return new Vec3(far * Math.Cos(yaw), far * Math.Sin(yaw), up);
    }

    /// <summary>How far its head has run out on its slide [m].</summary>
    public double Slide { get; private set; }
    private Vec3 _ahead = Vec3.UnitX;
    /// <summary>Where the tip would be with the slide in: this is what the arm holds.</summary>
    public Vec3 Rest => Local - _ahead * Slide;
    /// <summary>How fast the slide runs out and in at most [m/s], and by how much for each newton that it leans too little [m/s/N].</summary>
    private const double SlideOut = 0.14, SlideIn = 0.30, SlideGain = 0.010;
    private double _pressed;

    /// <summary>The slide pushes the blade in as hard as is good for it. Let go, it draws it back out.</summary>
    private void Run(double dt, double strength)
    {
        if (Params.Slide <= 0) return;
        bool on = Tool is HandTool.Saw or HandTool.Hammer && _wantsGrip && Changed >= 1;
        // (a blade that was stopped by what it leans on gets room to run up again)
        // (and one that stands too far off square comes out of the wall before its head touches it)
        double v = !on || Tool == HandTool.Saw && Askew > TooAskew && !Jammed ? -SlideIn : Jammed ? 0 : Spin < 0.8 ? _pressed > 0 ? -SlideOut : 0 : Math.Clamp((Params.Lean * strength - _pressed) * SlideGain, -SlideOut, SlideOut);
        Slide = Math.Clamp(Slide + v * dt, 0, Params.Slide);
    }

    /// <summary>How far out of its reach the tip is (0: at the base, 1: as far as it goes).</summary>
    public double Stretch => Math.Min(1, MathUtil.Hypot(Math.Max(0, MathUtil.Hypot(Rest.X, Rest.Y) - Params.Fingers), Rest.Z - Params.Rise) / Params.Wrist);

    /// <summary>The operator says where the tip should be and whether it grips. It goes out with the next order, if the link carries it.</summary>
    /// <param name="tool">Which tool it should have in front (null: the one it has).</param>
    /// <param name="turn">How far the blade is to be turned from upright where nothing else says how it has to be (null: as it is) [rad].</param>
    public void Order(Vec3 aim, bool grip, HandTool? tool = null, double? turn = null) => _order = (aim, grip, tool ?? _wantsTool, turn ?? _order?.Turn ?? Wants);

    /// <summary>The blade is to be turned so far from upright where it is free to [rad].</summary>
    public double Wants { get; private set; }
    /// <summary>The trigger is held.</summary>
    public bool Triggered => _wantsGrip;
    /// <summary>It has parted something, and the trigger has not been let go since: it does not start on the next thing.</summary>
    internal bool Spent { get; set; }
    /// <summary>Shapes it goes through until it is out of them: it has just parted them.</summary>
    internal Func<int, bool>? Clears { get; set; }
    /// <summary>It is out of them on this side of a plane.</summary>
    internal Vec3 ClearsAt { get; set; }
    internal Vec3 ClearsWay { get; set; }
    /// <summary>What it leans on (-1: nothing), and how hard [N].</summary>
    internal (int Prim, Vec3 Force) LeansOn { get; private set; } = (-1, Vec3.Zero);

    /// <summary>It lets go, folds and is put away.</summary>
    public void Leave()
    {
        LetGo();
        (_leaving, _wantsGrip, Holding) = (true, false, null);
    }

    /// <summary>The wrist's goal from the base, as the drawing wants it.</summary>
    internal Vec3 WristGoal
    {
        get
        {
            Vec3 at = Rest;
            if (Turned != 0) return at - new Vec3(Math.Cos(Yaw), Math.Sin(Yaw), 0) * Params.Fingers;
            double far = MathUtil.Hypot(at.X, at.Y), k = Math.Max(0.02, far - Params.Fingers) / Math.Max(1e-6, far);
            return new Vec3(at.X * k, at.Y * k, at.Z);
        }
    }

    /// <summary>The way the fingers point in the unit's frame: level, straight away from the base, but for what the wrist turns.</summary>
    internal double Yaw => Math.Atan2(Rest.Y, Rest.X) + Turned;

    /// <summary>Where its camera is and how it looks: behind and over the wrist, down on the fingers.</summary>
    internal (Vec3 At, Quat Attitude) Lens()
    {
        Quat turn = Quat.FromAxisAngle(Vec3.UnitZ, Yaw);
        Vec3 at = _mount + WristGoal + Mat3.FromQuat(turn) * Params.Lens;
        return (_w.Position + Mat3.FromQuat(_w.Attitude) * at, _w.Attitude * turn * Quat.FromAxisAngle(Vec3.UnitY, Params.LooksDown));
    }

    /// <summary>What happened in a step that is heard: a knock on something, or a lever that struck its end.</summary>
    internal readonly record struct Sound(string Kind, Vec3 At, double Loud);

    /// <summary>One step of <paramref name="dt"/>.</summary>
    /// <param name="moments">What it turns each lever with is added to these [N m].</param>
    internal void Step(double time, double dt, Terrain t, System.Collections.Generic.IReadOnlyList<SwitchLever> levers, double[] moments, System.Collections.Generic.IReadOnlyList<WorkPiece> works, Action<Sound> heard)
    {
        Out = Math.Clamp(Out + (_leaving ? -dt : dt) / (Low ? Math.Max(Params.Unfold, 0.4 + 9 * _w.Params.Chassis.Kneel) : Params.Unfold), 0, 1);
        if (time >= _ordersAt)
        {
            _ordersAt = time + OrderPeriod;
            bool through = _w.Radio is not { } r || !r.Down && r.Rssi > -92 && _radio.NextDouble() >= r.PacketErrorRate;
            if (through && !_leaving && _order is { } o) (_wanted, _wantsGrip, _wantsTool, Wants) = (Within(o.Aim), o.Grip, o.Tool, o.Turn);
        }
        Mat3 turn = Mat3.FromQuat(_w.Attitude);
        if (Out < 1)
        {
            // (it touches nothing until it is out)
            Tip = World(_goal);
            (Local, Velocity, Load, Touching) = (_goal, Vec3.Zero, 0, false);
            return;
        }
        Vec3 way = _wanted - _goal;
        double most = Params.Speed * dt;
        _goal = way.Length <= most ? _wanted : _goal + way * (most / way.Length);
        // (it does not run away from a tip that is held up: let go, it would shoot off)
        Vec3 lead = _goal - Rest;
        if (lead.Length > 0.05) _goal = Rest + lead * (0.05 / lead.Length);

        double strength = Math.Min(Params.Force, Params.Torque / Math.Max(0.12, Local.Length));
        Run(dt, strength);
        Vec3 pull = (World(_goal + _ahead * Slide) - Tip) * Params.Stiffness, drag = Velocity * -Params.Damping;
        if (pull.Length > strength) pull *= strength / pull.Length;
        Load = pull.Length / strength;
        Vec3 force = pull + drag;
        // at the end of its reach the arm itself holds the tip back, however hard something pulls
        Vec3 out_ = Within(Rest) - Rest;
        if (out_.Length > 0.004 && Rest.Length > Params.Wrist) force += turn * out_ * Hard;

        Change(dt);
        Grip = Math.Clamp(Grip + (_wantsGrip && Changed >= 1 ? dt : -dt) / (Tool == HandTool.Shears ? _wantsGrip ? 1.6 : 0.5 : Params.Close), 0, 1);
        if (Holding is not null && Grip < 0.7) Holding = null;
        if (Part is not null && Grip < 0.7) LetGo();
        if (Tool == HandTool.Gripper && Holding is null && Part is null && Grip is > 0.7 and < 1 && _wantsGrip && !Take(works, heard))
            foreach (SwitchLever l in levers)
            {
                if (OnGrip(l, Tip) is var on && (on - Tip).Length > Params.Grasp) continue;
                Holding = l;
                l.Grasped();
                _held = new Vec3(Vec3.Dot(on - l.Grip, l.Across), 0, 0);
                heard(new Sound("grasp", Tip, 0.1));
                break;
            }

        bool touching = false;
        double into = 0;
        WorkPiece? inside = null;
        force += Work(time, dt, works, strength, turn, ref touching, ref inside, heard);
        for (int i = 0; i < levers.Count; i++)
        {
            SwitchLever l = levers[i];
            if ((l.Pin - Tip).Length > 0.6) continue;
            if (ReferenceEquals(l, Holding))
            {
                Vec3 at = l.Grip + l.Across * _held.X, off = at - Tip, slide = l.Way * (l.Speed * l.Params.Length) - Velocity;
                if (off.Length > Params.Slip) { if ((_slipped += dt) > 0.03) { Holding = null; _wantsGrip = false; heard(new Sound("slip", Tip, 0.3)); } }
                else _slipped = 0;
                Vec3 bond = off * 2500 + slide * 12;
                force += bond;
                moments[i] += l.Moment(bond * -1, at);
                touching = true;
            }
            else if (!l.Held)
            {
                // against the grip or the rod, whichever is deeper
                Vec3 a = OnGrip(l, Tip), b = OnRod(l, Tip);
                double da = SwitchLever.GripRadius + Params.Radius - (Tip - a).Length, db = SwitchLever.RodRadius + Params.Radius - (Tip - b).Length;
                (Vec3 on, double deep) = da > db ? (a, da) : (b, db);
                if (deep > 0)
                {
                    Vec3 n = (Tip - on).Normalized();
                    double arm = (on - l.Pin).Length, closing = Vec3.Dot(l.Way * (l.Speed * arm) - Velocity, n);
                    Vec3 push = n * Math.Max(0, Hard * deep + Soft * closing);
                    force += push;
                    moments[i] += l.Moment(push * -1, on);
                    touching = true;
                    into = Math.Max(into, closing);
                }
            }
        }
        bool Own(int prim)
        {
            if (inside is not null && Array.IndexOf(inside.Prims, prim) >= 0 || Part is { } mine && Array.IndexOf(mine.Prims, prim) >= 0) return true;
            if (inside?.Owns(prim) == true || Clears?.Invoke(prim) == true) return true;
            if (inside is not null) foreach (WorkPart p in inside.Parts) if (Array.IndexOf(p.Prims, prim) >= 0) return true;
            foreach (SwitchLever l in levers) if (l.Owns(prim) && !(l.Held && !ReferenceEquals(l, Holding))) return true;
            return false;
        }
        LeansOn = (-1, Vec3.Zero);
        if (t.Touch(Tip, Params.Radius, Own, out int on_) is { } c)
        {
            double closing = -Vec3.Dot(Velocity, c.Normal);
            Vec3 back = c.Normal * Math.Max(0, Hard * Math.Min(c.Depth, 0.03) + Soft * closing);
            force += back;
            LeansOn = (on_, back * -1);
            touching = true;
            into = Math.Max(into, closing);
        }
        if (touching && !_touched && into > 0.10 && time - _tapped > 0.25)
        {
            _tapped = time;
            heard(new Sound("tap", Tip, Math.Min(1, into / 0.35)));
        }
        Touching = _touched = touching;
        Velocity += force * (dt / Params.Mass);
        Tip += Velocity * dt;
        Local = turn.TransposeMultiply(Tip - _w.Position) - _mount;
        _ahead = new Vec3(Math.Cos(Yaw), Math.Sin(Yaw), 0);
    }

    internal void Heard(double loud) => Loudest = Math.Max(Loudest, loud);

    /// <summary>The nearest point to <paramref name="p"/> on the middle line of the cross grip, and of the rod.</summary>
    private static Vec3 OnGrip(SwitchLever l, Vec3 p) => l.Grip + l.Across * Math.Clamp(Vec3.Dot(p - l.Grip, l.Across), -SwitchLever.GripHalf, SwitchLever.GripHalf);
    private static Vec3 OnRod(SwitchLever l, Vec3 p)
    {
        Vec3 d = (l.Grip - l.Pin).Normalized();
        return l.Pin + d * Math.Clamp(Vec3.Dot(p - l.Pin, d), 0, l.Params.Length);
    }
}
