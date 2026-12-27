using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>What an arm can have at its end.</summary>
public enum HandTool { Gripper, Driver, Grinder, Cutters, Saw, Shears, Hammer }

/// <summary>What holds things together.</summary>
public enum JointKind
{
    /// <summary>A screw: the driver, pressed on.</summary>
    Screw,
    /// <summary>A weld: the grinder, along it.</summary>
    Weld,
    /// <summary>A cable: the cutters.</summary>
    Cable,
    /// <summary>A line through brickwork: the saw, along it.</summary>
    Seam,
    /// <summary>A reinforcing bar: the shears.</summary>
    Bar,
    /// <summary>A place where concrete that stands by itself breaks: the hammer.</summary>
    Spot,
    /// <summary>A root, a cable that hangs down: whatever has blades.</summary>
    Vine,
}

/// <summary>What happens to whoever parts something that was still live.</summary>
public enum Peril
{
    /// <summary>It is under current.</summary>
    Current,
    /// <summary>Hot water under pressure.</summary>
    Steam,
    /// <summary>It is wound up.</summary>
    Spring,
    /// <summary>It fires.</summary>
    Round,
}

/// <summary>One thing that has to go before something comes loose. Everything in the frame of its <see cref="WorkPiece"/> [m].</summary>
public sealed class Joint
{
    public required JointKind Kind { get; init; }
    /// <summary>A screw's head; a line's start and end; the place of a cable or a bar that is cut.</summary>
    public required Vec3 At { get; init; }
    public Vec3 To { get; init; }
    /// <summary>Out of the surface it is on.</summary>
    public Vec3 Out { get; init; } = Vec3.UnitY;
    /// <summary>It can be got at once this part is off (-1: at any time).</summary>
    public int Behind { get; init; } = -1;
    /// <summary>A bar: the line it crosses, which has to be open there first (-1: none).</summary>
    public int Across { get; init; } = -1;
    /// <summary>It is in the open: blades take it anywhere along its path.</summary>
    public bool Free { get; init; }
    /// <summary>It comes after this one (-1: at any time).</summary>
    public int After { get; init; } = -1;
    /// <summary>It bites until this part is pulled (-1: it does not), and how.</summary>
    public int LiveBy { get; init; } = -1;
    public Peril Peril { get; init; }
    /// <summary>A line: what is cut, and what is left of it then (null: a weld, and nothing).</summary>
    public (string File, string Whole, string Parted)? Band { get; init; }
    /// <summary>A line: how deep it has to go [m].</summary>
    public double Deep { get; init; } = 0.006;
    /// <summary>A cable or a bar: the points it runs through, how thick it is [m] and its colour.</summary>
    public Vec3[] Path { get; init; } = Array.Empty<Vec3>();
    public double Radius { get; init; }
    public int Paint { get; init; }

    /// <summary>A line: how deep each piece of it is cut, 0..1 of <see cref="Deep"/>.</summary>
    public double[] Cut { get; init; } = Array.Empty<double>();
    /// <summary>A line on furniture: it ends where that ends, not where the arm does.</summary>
    internal (bool Start, bool End) Open { get; init; }
    /// <summary>A line on furniture: how far behind the line there is anything there [m] (NaN: nothing). Null: it is on a flat face.</summary>
    public double[]? On { get; init; }
    /// <summary>A thin part of furniture: which one, and where blades have closed on it.</summary>
    internal int Shard { get; init; } = -1;
    internal Vec3 Bitten { get; set; }
    /// <summary>What comes of it was seen to.</summary>
    internal bool Seen { get; set; }
    /// <summary>A screw, a cable, a bar: how far it is, 0..1.</summary>
    public double Progress { get; internal set; }
    public bool Done { get; internal set; }
    internal double DoneAt { get; set; } = double.NegativeInfinity;

    public double Length => (To - At).Length;
    public bool Line => Kind is JointKind.Weld or JointKind.Seam;
    public HandTool Tool => Kind switch { JointKind.Screw => HandTool.Driver, JointKind.Weld => HandTool.Grinder, JointKind.Cable => HandTool.Cutters, JointKind.Seam => HandTool.Saw, JointKind.Spot => HandTool.Hammer, _ => HandTool.Shears };

    /// <summary>This tool can do it.</summary>
    public bool Takes(HandTool t) => t == Tool || Kind == JointKind.Vine && t == HandTool.Cutters;
    /// <summary>What an arm that has these takes for it.</summary>
    public HandTool With(Func<HandTool, bool>? has) => Kind == JointKind.Vine && has?.Invoke(Tool) == false ? HandTool.Cutters : Tool;

    /// <summary>0..1.</summary>
    public double Share
    {
        get
        {
            if (Done) return 1;
            if (!Line) return Progress;
            double sum = 0;
            foreach (double c in Cut) sum += Math.Min(1, c);
            return sum / Cut.Length;
        }
    }

    /// <summary>Where a line is best worked on next: the middle of its first piece that is not through.</summary>
    public Vec3 Next
    {
        get
        {
            if (!Line) return At;
            for (int i = 0; i < Cut.Length; i++) if (Cut[i] < 1) return Middle(i);
            return To;
        }
    }
    /// <summary>The middle of a piece of a line.</summary>
    public Vec3 Middle(int piece) => At + (To - At) * ((piece + 0.5) / Cut.Length);
}

public enum PartState
{
    /// <summary>In its place, or on its slide.</summary>
    Seated,
    /// <summary>Out of its place and in the fingers.</summary>
    Held,
    Falling,
    /// <summary>It lies where it fell.</summary>
    Lying,
    /// <summary>On its way into the basket.</summary>
    Stowing,
    /// <summary>Back to where it hangs on its lead.</summary>
    Returning,
    /// <summary>In its socket.</summary>
    Plugged,
    /// <summary>It is no longer there.</summary>
    Gone,
}

/// <summary>What a part is for.</summary>
public enum PartRole { Cover, Loot, Isolator, Drawer, Paper, Fuse, Burnt, Plug, Block, Bystander, Piece, Mesh }

/// <summary>Something fingers can take hold of and pull out of a <see cref="WorkPiece"/>. In its frame [m].</summary>
public sealed class WorkPart
{
    public required PartRole Role { get; init; }
    /// <summary>What the operator reads.</summary>
    public required string Name { get; init; }
    public (string File, string Body) Model { get; init; }
    public Vec3 Seat { get; internal set; }
    public Mat3 Turned { get; init; } = Mat3.Identity;
    /// <summary>It comes out this way, slides so far, and that takes this much [N].</summary>
    public Vec3 Way { get; init; } = Vec3.UnitY;
    public double Travel { get; init; } = 0.03;
    public double Friction { get; init; } = 4;
    /// <summary>It stays on its slide (a drawer, a switch).</summary>
    public bool Stays { get; init; }
    /// <summary>The middle of what fingers hold, from <see cref="Seat"/>, along what and how far to either side.</summary>
    public Vec3 Grip { get; init; }
    public Vec3 GripAlong { get; init; } = Vec3.UnitX;
    public double GripHalf { get; init; }
    /// <summary>It is held by these joints, and out of reach until this part is off (-1: none).</summary>
    public int[] HeldBy { get; init; } = Array.Empty<int>();
    public int Behind { get; init; } = -1;
    /// <summary>What it is worth outside (null: nothing).</summary>
    public SalvageKind? Loot { get; init; }
    /// <summary>Where it belongs (null: nowhere), once this part is off (-1: at any time).</summary>
    public Vec3? Socket { get; internal set; }
    public int SocketBehind { get; init; } = -1;
    /// <summary>It hangs on this part and goes where that goes: <see cref="Seat"/> and <see cref="Lead"/> are from there (-1: on nothing).</summary>
    public int On { get; init; } = -1;
    /// <summary>It fits into the socket of every other part of the same family (empty: only into its own), and is out of sight once it is in.</summary>
    public string Fits { get; init; } = "";
    public bool Sinks { get; init; }
    /// <summary>It can be taken once these are where they belong.</summary>
    public int[] After { get; init; } = Array.Empty<int>();
    /// <summary>It has to be pulled before all is done, or pulled and, when nothing else is left to do, pushed back in.</summary>
    public bool Needed { get; init; }
    public bool Shuts { get; init; }
    /// <summary>Its cable runs to here.</summary>
    public Vec3? Lead { get; init; }
    /// <summary>It tears when it is pulled harder than this [N].</summary>
    public double Tears { get; init; } = double.PositiveInfinity;
    /// <summary>What else can see and touch of it: boxes from <see cref="Seat"/>.</summary>
    public (Vec3 At, Vec3 Size)[] Solids { get; init; } = Array.Empty<(Vec3, Vec3)>();

    public PartState State { get; internal set; }
    /// <summary>How far it is out on its slide [m].</summary>
    public double Out { get; internal set; }
    public bool Torn { get; internal set; }
    /// <summary>It was all the way out on its slide.</summary>
    public bool Pulled { get; internal set; }
    /// <summary>Once it has left its place: where it is in the world, how it is turned and how it moves.</summary>
    public Vec3 At { get; internal set; }
    public Mat3 Turn { get; internal set; } = Mat3.Identity;
    internal Vec3 Speed;
    internal double Since, Tip;
    internal Vec3 From;
    internal Func<Vec3>? To;
    internal int[] Prims = Array.Empty<int>();

    /// <summary>It is out of the way.</summary>
    public bool Off => State is not PartState.Seated || Stays && Out > 0.8 * Travel;
}

/// <summary>Something small that fell off.</summary>
public sealed class Bit
{
    public required (string File, string Body) Model { get; init; }
    public Vec3 At { get; internal set; }
    public Mat3 Turn { get; internal set; } = Mat3.Identity;
    internal Vec3 Speed;
    public bool Lies { get; internal set; }
}

/// <summary>
/// Something an arm takes apart or puts right: parts in their places, held by joints. It stands still (a letter in a pocket goes
/// where the pocket goes). x is across, y out of its front, z up, from the middle of its foot.
/// </summary>
public sealed class WorkPiece
{
    public required string Kind { get; init; }
    /// <summary>What the operator reads.</summary>
    public required string Name { get; init; }
    public Vec3 At { get; internal set; }
    public Mat3 Turn { get; internal set; } = Mat3.Identity;
    public IReadOnlyList<WorkPart> Parts { get; init; } = Array.Empty<WorkPart>();
    public IReadOnlyList<Joint> Joints { get; init; } = Array.Empty<Joint>();
    /// <summary>What does not move, drawn, and as boxes for all else.</summary>
    public IReadOnlyList<(string File, string Body, Vec3 At)> Fixed { get; init; } = Array.Empty<(string, string, Vec3)>();
    public IReadOnlyList<(Vec3 At, Vec3 Size)> Solids { get; init; } = Array.Empty<(Vec3, Vec3)>();
    public int Stuff { get; init; } = Materials.PaintedSteel;
    /// <summary>How long an arm takes over it by itself [s].</summary>
    public double AutoTime { get; init; } = 30;
    /// <summary>And over what is at the back of a wall once that is open [s].</summary>
    public double BackTime { get; init; }
    /// <summary>It looks the same from behind and can be worked on from there too.</summary>
    public bool TwoSided { get; init; }
    /// <summary>No tool but fingers is needed.</summary>
    public bool ByHand { get; init; }
    /// <summary>Nothing of it is further from <see cref="Middle"/> [m].</summary>
    public double Reach { get; init; } = 0.4;
    public Vec3 Centre { get; init; } = new(0, 0, 0.15);
    /// <summary>By this a save knows it again (empty: it is not kept).</summary>
    public string Key { get; internal set; } = "";
    /// <summary>The cells one can walk through once it is open.</summary>
    public int[] Cells { get; internal set; } = Array.Empty<int>();
    /// <summary>A tray that a unit holds out to be looked after: nothing of the place, gone when that is done.</summary>
    public bool Service { get; init; }
    /// <summary>Its rails run back to here.</summary>
    public Vec3? Rails { get; internal set; }
    /// <summary>What it works on besides itself, by index (a door), -1: nothing.</summary>
    public int Of { get; init; } = -1;

    /// <summary>A wall: how thick it is [m], how fast a saw goes through it (1: as usual), and whether it is a piece of the building
    /// itself, which looks like the rest of it, not something bricked up.</summary>
    public double Thick { get; init; }
    public double Ease { get; init; } = 1;
    public bool Plain { get; init; }
    /// <summary>There is nothing but rock behind it: the first slit that is through shows that.</summary>
    public bool Blind { get; init; }

    /// <summary>Something that is cut up: what it is made of, whether there are lines of a way through it, and what comes out inside them (in its frame).</summary>
    internal Carving? Carving { get; init; }
    public bool Lined { get; init; }
    internal (Vec3 Lo, Vec3 Hi) Way { get; init; }
    /// <summary>It is the plane of a blade in the operator's hands: it goes with that until it bites. How much of it was open before, and where the hand was then.</summary>
    internal bool Blade { get; init; }
    internal double Begun { get; set; }
    internal Vec3 LaidTip { get; set; }
    internal Vec3 LaidFrom { get; set; }
    internal double LaidTurn { get; set; }
    internal double LaidAt { get; set; }
    /// <summary>What was inside the lines is out.</summary>
    public bool Through { get; internal set; }
    /// <summary>There is more of it than one cut goes through.</summary>
    internal bool Behind { get; init; }
    /// <summary>What to tell whoever cut furniture.</summary>
    internal string CameOf => Behind ? "Cut through. More of it behind" : "Cut through. Way open";

    public Vec3 Middle => At + Turn * Centre;
    /// <summary>Counts up whenever something of it changes its look.</summary>
    public int Version { get; internal set; }
    /// <summary>All of it is done.</summary>
    public bool Finished { get; internal set; }
    /// <summary>An arm did it by itself, or some of it.</summary>
    internal bool Automatic { get; set; }
    /// <summary>Something of it moves by itself.</summary>
    internal bool Moving { get; set; }
    /// <summary>So many cuts of its rods have been seen to.</summary>
    internal int Seen { get; set; }
    /// <summary>Raised once when it is done, with what the parts come to.</summary>
    internal Action? OnFinished { get; set; }
    /// <summary>A part has come out of its place.</summary>
    internal Action<WorkPart>? OnOut { get; set; }
    /// <summary>Tells what comes out of its place.</summary>
    public void OnOutOf(Action<WorkPart> what) => OnOut += what;
    /// <summary>Which side of it the unit was that opened it (1: before its front): a block falls away from there.</summary>
    public double Side { get; internal set; } = 1;
    /// <summary>On this side of it somebody works with a hammer (1: before its front), for the drawing.</summary>
    internal double Struck { get; set; } = 1;
    /// <summary>Long thin things that are cut off and come down.</summary>
    public IReadOnlyList<Rod> Rods { get; init; } = Array.Empty<Rod>();
    /// <summary>It is all over the place: what counts is the nearest thing to do, not its middle.</summary>
    public bool Spread => Rods.Count > 0;
    /// <summary>What somebody who comes for it goes to.</summary>
    public Vec3 Nearest(Vec3 from)
    {
        Vec3 l = Local(from), best = Centre;
        if (Blade) return World(Joints[0] is var b ? b.At + (b.To - b.At) * Math.Clamp(Vec3.Dot(l - b.At, b.To - b.At) / (b.Length * b.Length), 0, 1) : best);
        if (!Spread) return Middle;
        double least = double.PositiveInfinity;
        foreach (Joint j in Joints)
        {
            if (!Ready(j)) continue;
            Vec3 d = j.Path[^1] - j.Path[0], q = j.Path[0] + d * Math.Clamp(Vec3.Dot(l - j.Path[0], d) / Vec3.Dot(d, d), 0, 1);
            if ((q - l).Length < least) (least, best) = ((q - l).Length, q);
        }
        return World(best);
    }
    internal int[] Prims = Array.Empty<int>();
    /// <summary>A prim of its rods, whole or in pieces.</summary>
    internal bool Owns(int prim)
    {
        if (Carving is { } c && c.Owns(prim)) return true;
        foreach (Rod r in Rods)
        {
            if (Array.IndexOf(r.Prims, prim) >= 0) return true;
            if (r.Pieces is { } l) foreach (Rod.Piece p in l) if (p.Prim == prim) return true;
        }
        return false;
    }
    /// <summary>The prims of what its concrete became.</summary>
    internal List<int> Litter { get; } = new();
    /// <summary>Screws that fell out, and other small things that lie about (drawn from the fittings).</summary>
    public List<Bit> Bits { get; } = new();

    public Vec3 World(Vec3 p) => At + Turn * p;
    public Vec3 Local(Vec3 p) => Turn.TransposeMultiply(p - At);

    /// <summary>The concrete of a wall is out: what was behind it can be got at.</summary>
    public bool Fell => Plain && Parts[0].State != PartState.Seated;
    /// <summary>Everything about it is the other way round for whoever stands there: it has two sides. Once it is open that goes by the side it was opened from.</summary>
    public bool Mirrored(Vec3 from) => TwoSided && (Fell ? Side < 0 : Local(from).Y < 0);
    /// <summary>On which side of what there is to do somebody stands (1: before its front).</summary>
    internal double SideOf(Vec3 from) => Local(from).Y - (Fell ? Parts[^1].Seat.Y : 0) < 0 && TwoSided ? -1 : 1;

    /// <summary>One can get at it: what is before it is off.</summary>
    public bool Clear(int behind) => behind < 0 || Parts[behind].Off;

    public bool Ready(Joint j)
    {
        if (j.Done || !Clear(j.Behind) || j.After >= 0 && !Joints[j.After].Done) return false;
        if (j.Line) return Open(j) >= 0;
        // (it breaks only where nothing holds it any more)
        if (j.Kind == JointKind.Spot) { foreach (Joint o in Joints) if (!o.Done && (o.Line || o.Across >= 0)) return false; return true; }
        if (j.Across < 0) return true;
        // the bar shows once the line is open on both sides of it
        Joint line = Joints[j.Across];
        double u = Vec3.Dot(j.At - line.At, line.To - line.At) / Math.Max(1e-9, line.Length * line.Length);
        for (int i = 0; i < line.Cut.Length; i++) if (Math.Abs((i + 0.5) / line.Cut.Length - u) * line.Length is > LeftOut - 0.015 and < LeftOut + 0.012 && line.Cut[i] < 0.5) return false;
        return true;
    }

    /// <summary>A bar lies this deep under the surface, and a blade gets no further than on to it [m]. The bar of a saw has a nose of this radius.</summary>
    internal const double BarDeep = 0.050, Nose = 0.045, OnBar = BarDeep - 0.006;

    /// <summary>How deep a saw gets into a line there, so far from its start [m]: on to a bar that crosses it, and beside that as far as its nose is round.</summary>
    internal double Deepest(Joint line, double from)
    {
        double most = line.Deep;
        foreach (Joint b in Joints)
        {
            if (b.Kind != JointKind.Bar || b.Done || b.Across < 0 || !ReferenceEquals(Joints[b.Across], line)) continue;
            double q = Math.Max(0, Math.Abs(from - Vec3.Dot(b.At - line.At, line.To - line.At) / line.Length) - 0.006);
            if (q < Nose) most = Math.Min(most, OnBar + Nose - Math.Sqrt(Nose * Nose - q * q));
        }
        return most;
    }

    /// <summary>The first piece of a line that a saw can still do something about (-1: none, but for what bars are in the way of).</summary>
    internal int Open(Joint line)
    {
        for (int i = 0; i < line.Cut.Length; i++) if (line.Cut[i] < 1 && !Barred(line, i)) return i;
        return -1;
    }

    /// <summary>So far to either side of a bar a saw stays away from it [m]: what is left there breaks out with the bar.</summary>
    internal const double LeftOut = Nose + 0.008;

    /// <summary>A bar is in the way of a saw there.</summary>
    internal bool Barred(Joint line, int piece)
    {
        double from = (piece + 0.5) * line.Length / line.Cut.Length;
        foreach (Joint b in Joints)
            if (b.Kind == JointKind.Bar && !b.Done && b.Across >= 0 && ReferenceEquals(Joints[b.Across], line) && Math.Abs(from - Vec3.Dot(b.At - line.At, line.To - line.At) / line.Length) < LeftOut) return true;
        return false;
    }

    /// <summary>Where a joint is best worked on next.</summary>
    public Vec3 Place(Joint j)
    {
        if (!j.Line || Open(j) is not (>= 0 and var i)) return j.Next;
        // (the nose of a saw is round: right beside a bar it would stand on what is left over that, a little further off it gets the same piece)
        double from = (i + 0.5) * j.Length / j.Cut.Length;
        foreach (Joint b in Joints)
        {
            if (b.Kind != JointKind.Bar || b.Done || b.Across < 0 || !ReferenceEquals(Joints[b.Across], j)) continue;
            double bar = Vec3.Dot(b.At - j.At, j.To - j.At) / j.Length, off = from - bar;
            if (Math.Abs(off) < Beside) return j.At + (j.To - j.At) * ((bar + Math.Sign(off) * Beside) / j.Length);
        }
        return j.Middle(i);
    }
    private const double Beside = 0.072;

    /// <summary>Fingers can take it.</summary>
    public bool Ready(WorkPart p) => p.State == PartState.Seated && p.Role is not (PartRole.Block or PartRole.Bystander or PartRole.Mesh) && Clear(p.Behind) && Array.TrueForAll(p.After, i => Settled(Parts[i]));

    /// <summary>All that is left to do with it is to push it back in.</summary>
    public bool Closing(WorkPart p)
    {
        if (!p.Shuts || !p.Pulled || p.State != PartState.Seated || p.Out <= ShutAt * p.Travel) return false;
        foreach (WorkPart o in Parts) if (!o.Shuts && !Settled(o)) return false;
        return true;
    }
    private const double ShutAt = 0.15;

    /// <summary>Nothing holds it any more.</summary>
    public bool Loose(WorkPart p)
    {
        foreach (int j in p.HeldBy) if (!Joints[j].Done) return false;
        return true;
    }

    public bool Live(Joint j) => j.LiveBy >= 0 && !Parts[j.LiveBy].Off;

    /// <summary>A part's origin and turn in the world.</summary>
    public (Vec3 At, Mat3 Turn) Where(WorkPart p) => p.State switch
    {
        // (what stands in a drawer goes with it)
        PartState.Seated when p.Behind >= 0 && Parts[p.Behind] is { Role: PartRole.Drawer } d => (World(p.Seat + p.Way * p.Out + d.Way * (d.Out - d.Travel)), Turn * p.Turned),
        PartState.Seated when p.On >= 0 => (Where(Parts[p.On]).At + Turn * (p.Seat + p.Way * p.Out), Turn * p.Turned),
        PartState.Seated => (World(p.Seat + p.Way * p.Out), Turn * p.Turned),
        PartState.Plugged => (World(p.Socket ?? p.Seat), Turn * p.Turned),
        _ => (p.At, p.Turn),
    };

    /// <summary>Where a part that is not in its place goes back to, and where its cable comes from.</summary>
    internal Vec3 Home(WorkPart p) => p.On >= 0 ? Where(Parts[p.On]).At + Turn * p.Seat : World(p.Seat);
    internal Vec3 LeadOf(WorkPart p) => p.On >= 0 ? Where(Parts[p.On]).At + Turn * p.Lead!.Value : World(p.Lead!.Value);

    /// <summary>The middle of what fingers hold of a part now.</summary>
    public Vec3 GripOf(WorkPart p)
    {
        var (at, turn) = Where(p);
        return at + turn * p.Turned.TransposeMultiply(p.Grip);
    }

    /// <summary>How many things there are to do, and how many are done.</summary>
    public (int Done, int Of) Count
    {
        get
        {
            int done = 0, of = 0;
            // (with lines on it, legs are only there for who wants them off)
            foreach (Joint j in Joints) { if (Lined && !j.Line && !j.Done) continue; of++; if (j.Done) done++; }
            foreach (WorkPart p in Parts)
            {
                if (p.Role is PartRole.Block or PartRole.Bystander or PartRole.Mesh) continue;
                of++;
                if (p.Socket is not null || p.Shuts ? Settled(p) : p.Off) done++;
            }
            return (done, of);
        }
    }

    /// <summary>What there is to do next (null: nothing).</summary>
    public (Vec3 At, HandTool Tool, string What)? Next(Func<HandTool, bool>? has = null, Vec3? from = null)
    {
        foreach (WorkPart p in Parts)
            if (p.State == PartState.Held) return p.Socket is not null ? (World(p.Socket.Value + p.Grip), HandTool.Gripper, "insert " + p.Name) : (GripOf(p), HandTool.Gripper, "let go of " + p.Name);
        foreach (WorkPart p in Parts) if (Closing(p)) return (GripOf(p), HandTool.Gripper, "push in " + p.Name);
        foreach (WorkPart p in Parts) if (p.Role == PartRole.Isolator && Ready(p) && !p.Off && !(p.Shuts && Settled(p))) return (GripOf(p), HandTool.Gripper, "pull " + p.Name);
        // (with many things all over the place, whichever is nearest to whoever asks)
        if (Spread && from is { } here)
        {
            Joint? near = null;
            // (free ends first: they are what one runs into)
            double Off(Joint j) => (World(j.At) - here).Length + (j.After >= 0 ? 10 : 0);
            foreach (Joint j in Joints) if (Ready(j) && (near is null || Off(j) < Off(near))) near = j;
            return near is null ? null : (World(near.At), near.With(has), What(near));
        }
        foreach (Joint j in Joints) if (Ready(j)) return (World(Place(j)), j.With(has), What(j));
        foreach (WorkPart p in Parts)
        {
            if (Ready(p) && !p.Off && Loose(p) && (p.Socket is null || Clear(p.SocketBehind))) return (GripOf(p), HandTool.Gripper, p.Socket is null ? "pull out " + p.Name : "take " + p.Name);
        }
        return null;
    }

    private static string What(Joint j) => j.Kind switch
    {
        JointKind.Screw => "unscrew", JointKind.Weld => "cut the weld", JointKind.Cable => "cut the cable", JointKind.Seam => "saw along the line", JointKind.Spot => "break it at the mark", JointKind.Vine => "cut it anywhere", _ => "cut the bar",
    };

    /// <summary>For the operator's picture: every place one could work at now.</summary>
    public IEnumerable<(Vec3 At, HandTool Tool)> Marks(Func<HandTool, bool>? has = null)
    {
        if (Finished) yield break;
        foreach (Joint j in Joints) if (Ready(j)) yield return (World(Place(j)), j.With(has));
        foreach (WorkPart p in Parts)
        {
            if (p.State == PartState.Held && p.Socket is { } s && Clear(p.SocketBehind)) yield return (World(s + p.Grip), HandTool.Gripper);
            else if (Closing(p) || Ready(p) && !p.Off && !(p.Shuts && Settled(p)) && Loose(p) && (p.Socket is null || Clear(p.SocketBehind))) yield return (GripOf(p), HandTool.Gripper);
        }
    }

    /// <summary>Whether everything it is about is done: what is worth something is out, everything that belongs somewhere is there.</summary>
    internal bool Complete()
    {
        foreach (WorkPart p in Parts) if (!Settled(p)) return false;
        if (Spread) foreach (Joint j in Joints) if (!j.Done) return false;
        if (Carving is not null) return Lined && Through;
        return true;
    }

    private bool Settled(WorkPart p)
    {
        if (p.Role is PartRole.Loot or PartRole.Paper && p.State is PartState.Seated or PartState.Held) return false;
        if (p.Socket is not null && p.State != PartState.Plugged) return false;
        if (p.Role is PartRole.Block or PartRole.Mesh && !Loose(p)) return false;
        if (p.Needed && !p.Off) return false;
        return !p.Shuts || p.Pulled && p.Out <= ShutAt * p.Travel;
    }

    // ---------------------------------------------------------------- how it is kept

    /// <summary>What was done to it, as a few numbers: how far each joint is, then what became of each part.</summary>
    public double[] Keep()
    {
        var l = new List<double>();
        foreach (Joint j in Joints) l.Add(j.Done ? 1 : 0.999 * j.Share);
        // (a find that is in the air or in the fingers is back in its place, loose)
        foreach (WorkPart p in Parts) l.Add(p.State switch { PartState.Held or PartState.Falling or PartState.Stowing when p.Loot is not null => 0, not PartState.Seated when p.Role is PartRole.Block or PartRole.Mesh => Side > 0 ? 1 : 1.5, PartState.Seated => p.Stays ? p.Out / p.Travel * 0.5 : 0, PartState.Plugged => 2, PartState.Held or PartState.Returning when p.Socket is not null => 0, _ => 1 });
        return l.ToArray();
    }

    /// <summary>How something that stood lies once it has fallen on its front.</summary>
    internal (Vec3 At, Mat3 Turn) Flat(WorkPart p) => (World(p.Seat + p.Turned * new Vec3(0, 0.155, 0.155)), Turn * p.Turned * Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitX, -Math.PI / 2)));

    /// <summary>The mesh at the back of a wall, seen from whoever opened it.</summary>
    internal void Hang(WorkPart p) => p.Seat = new Vec3(0, -Side * (Thick / 2 - BarDeep), 0.03);
    /// <summary>A mesh that goes over, away from whoever cut it.</summary>
    internal (Vec3 At, Mat3 Turn) Leaning(WorkPart p, double tip) => (World(p.Seat), Turn * Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitX, Side * tip)));
    internal const double MeshLies = 1.42;

    internal bool Touched
    {
        get
        {
            foreach (double d in Keep()) if (d != 0) return true;
            return false;
        }
    }

    /// <summary>Puts it the way <see cref="Keep"/> found it.</summary>
    public void Recall(IReadOnlyList<double> was)
    {
        if (was.Count != Joints.Count + Parts.Count)
        {
            // (a wall from before there was a hammer: how far its lines were, or that it was open)
            if (Plain && was.Count > 3)
            {
                var now = new double[Joints.Count + Parts.Count];
                if (was[^1] >= 1) { Array.Fill(now, 1); for (int i = 0; i < Parts.Count; i++) now[Joints.Count + i] = was[^1]; }
                else for (int i = 0; i < 3; i++) now[i] = was[i];
                Recall(now);
                return;
            }
            // it was another make of machine when it was kept: whether it was emptied is what matters
            if (was.Count == 0 || Parts.Count == 0 || Parts[^1].Role != PartRole.Loot || was[^1] < 1) return;
            var all = new double[Joints.Count + Parts.Count];
            Array.Fill(all, 1);
            was = all;
        }
        for (int i = 0; i < Joints.Count; i++)
        {
            Joint j = Joints[i];
            j.Done = was[i] >= 1;
            if (!j.Line) { j.Progress = j.Kind is JointKind.Cable or JointKind.Bar or JointKind.Vine && !j.Done ? 0 : was[i]; continue; }
            // (from its start on; how it was spread along the line is not worth keeping)
            for (int k = 0; k < j.Cut.Length; k++) j.Cut[k] = Math.Clamp(was[i] * j.Cut.Length - k, 0, 1);
        }
        for (int i = 0; i < Parts.Count; i++)
        {
            WorkPart p = Parts[i];
            double w = was[Joints.Count + i];
            if (p.Stays) (p.Out, p.Pulled) = (Math.Min(1, 2 * w) * p.Travel, w > 0.4);
            else p.State = w >= 2 ? PartState.Plugged : w < 1 ? PartState.Seated : p.Role is PartRole.Bystander or PartRole.Mesh ? PartState.Lying : PartState.Gone;
            if (p.Role == PartRole.Block && w >= 1) Side = w > 1.2 ? -1 : 1;
            if (p.Role == PartRole.Mesh) Hang(p);
            if (p.State == PartState.Lying) (p.At, p.Turn) = p.Role == PartRole.Mesh ? Leaning(p, MeshLies) : Flat(p);
        }
        Finished = Complete();
        Version++;
    }
}
