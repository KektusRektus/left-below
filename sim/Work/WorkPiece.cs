using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>What an arm can have at its end.</summary>
public enum HandTool { Gripper, Driver, Grinder, Cutters, Saw, Shears }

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
    /// <summary>A screw, a cable, a bar: how far it is, 0..1.</summary>
    public double Progress { get; internal set; }
    public bool Done { get; internal set; }
    internal double DoneAt { get; set; } = double.NegativeInfinity;

    public double Length => (To - At).Length;
    public bool Line => Kind is JointKind.Weld or JointKind.Seam;
    public HandTool Tool => Kind switch { JointKind.Screw => HandTool.Driver, JointKind.Weld => HandTool.Grinder, JointKind.Cable => HandTool.Cutters, JointKind.Seam => HandTool.Saw, _ => HandTool.Shears };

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
            for (int i = 0; i < Cut.Length; i++) if (Cut[i] < 1) return At + (To - At) * ((i + 0.5) / Cut.Length);
            return To;
        }
    }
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
public enum PartRole { Cover, Loot, Isolator, Drawer, Paper, Fuse, Burnt, Plug, Block, Bystander, Piece }

/// <summary>Something fingers can take hold of and pull out of a <see cref="WorkPiece"/>. In its frame [m].</summary>
public sealed class WorkPart
{
    public required PartRole Role { get; init; }
    /// <summary>What the operator reads.</summary>
    public required string Name { get; init; }
    public (string File, string Body) Model { get; init; }
    public Vec3 Seat { get; init; }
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

    public Vec3 Middle => At + Turn * Centre;
    /// <summary>Counts up whenever something of it changes its look.</summary>
    public int Version { get; internal set; }
    /// <summary>All of it is done.</summary>
    public bool Finished { get; internal set; }
    /// <summary>An arm did it by itself, or some of it.</summary>
    internal bool Automatic { get; set; }
    /// <summary>Something of it moves by itself.</summary>
    internal bool Moving { get; set; }
    /// <summary>Raised once when it is done, with what the parts come to.</summary>
    internal Action? OnFinished { get; set; }
    /// <summary>A part has come out of its place.</summary>
    internal Action<WorkPart>? OnOut { get; set; }
    /// <summary>Tells what comes out of its place.</summary>
    public void OnOutOf(Action<WorkPart> what) => OnOut += what;
    /// <summary>Which side of it the unit was that opened it (1: before its front): a block falls away from there.</summary>
    public double Side { get; internal set; } = 1;
    internal int[] Prims = Array.Empty<int>();
    /// <summary>Screws that fell out, and other small things that lie about (drawn from the fittings).</summary>
    public List<Bit> Bits { get; } = new();

    public Vec3 World(Vec3 p) => At + Turn * p;
    public Vec3 Local(Vec3 p) => Turn.TransposeMultiply(p - At);

    /// <summary>One can get at it: what is before it is off.</summary>
    public bool Clear(int behind) => behind < 0 || Parts[behind].Off;

    public bool Ready(Joint j)
    {
        if (j.Done || !Clear(j.Behind)) return false;
        if (j.Across < 0) return true;
        // the bar shows once the line is open on both sides of it
        Joint line = Joints[j.Across];
        double u = Vec3.Dot(j.At - line.At, line.To - line.At) / Math.Max(1e-9, line.Length * line.Length);
        for (int i = 0; i < line.Cut.Length; i++) if (Math.Abs((i + 0.5) / line.Cut.Length - u) * line.Length < 0.05 && line.Cut[i] < 0.6) return false;
        return true;
    }

    /// <summary>Fingers can take it.</summary>
    public bool Ready(WorkPart p) => p.State == PartState.Seated && p.Role is not (PartRole.Block or PartRole.Bystander) && Clear(p.Behind) && Array.TrueForAll(p.After, i => Settled(Parts[i]));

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
            foreach (Joint j in Joints) { of++; if (j.Done) done++; }
            foreach (WorkPart p in Parts)
            {
                if (p.Role is PartRole.Block or PartRole.Bystander) continue;
                of++;
                if (p.Socket is not null || p.Shuts ? Settled(p) : p.Off) done++;
            }
            return (done, of);
        }
    }

    /// <summary>What there is to do next (null: nothing).</summary>
    public (Vec3 At, HandTool Tool, string What)? Next()
    {
        foreach (WorkPart p in Parts)
            if (p.State == PartState.Held) return p.Socket is not null ? (World(p.Socket.Value + p.Grip), HandTool.Gripper, "insert " + p.Name) : (GripOf(p), HandTool.Gripper, "let go of " + p.Name);
        foreach (WorkPart p in Parts) if (Closing(p)) return (GripOf(p), HandTool.Gripper, "push in " + p.Name);
        foreach (WorkPart p in Parts) if (p.Role == PartRole.Isolator && Ready(p) && !p.Off && !(p.Shuts && Settled(p))) return (GripOf(p), HandTool.Gripper, "pull " + p.Name);
        foreach (Joint j in Joints) if (Ready(j)) return (World(j.Next), j.Tool, What(j));
        foreach (WorkPart p in Parts)
        {
            if (Ready(p) && !p.Off && Loose(p) && (p.Socket is null || Clear(p.SocketBehind))) return (GripOf(p), HandTool.Gripper, p.Socket is null ? "pull out " + p.Name : "take " + p.Name);
        }
        return null;
    }

    private static string What(Joint j) => j.Kind switch
    {
        JointKind.Screw => "unscrew", JointKind.Weld => "cut the weld", JointKind.Cable => "cut the cable", JointKind.Seam => "saw along the line", _ => "cut the bar",
    };

    /// <summary>For the operator's picture: every place one could work at now.</summary>
    public IEnumerable<(Vec3 At, HandTool Tool)> Marks()
    {
        if (Finished) yield break;
        foreach (Joint j in Joints) if (Ready(j)) yield return (World(j.Next), j.Tool);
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
        return true;
    }

    private bool Settled(WorkPart p)
    {
        if (p.Role is PartRole.Loot or PartRole.Paper && p.State is PartState.Seated or PartState.Held) return false;
        if (p.Socket is not null && p.State != PartState.Plugged) return false;
        if (p.Role == PartRole.Block && !Loose(p)) return false;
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
        foreach (WorkPart p in Parts) l.Add(p.State switch { PartState.Held or PartState.Falling or PartState.Stowing when p.Loot is not null => 0, not PartState.Seated when p.Role == PartRole.Block => Side > 0 ? 1 : 1.5, PartState.Seated => p.Stays ? p.Out / p.Travel * 0.5 : 0, PartState.Plugged => 2, PartState.Held or PartState.Returning when p.Socket is not null => 0, _ => 1 });
        return l.ToArray();
    }

    /// <summary>How something that stood lies once it has fallen on its front.</summary>
    internal (Vec3 At, Mat3 Turn) Flat(WorkPart p) => (World(p.Seat + p.Turned * new Vec3(0, 0.155, 0.155)), Turn * p.Turned * Mat3.FromQuat(Quat.FromAxisAngle(Vec3.UnitX, -Math.PI / 2)));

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
            if (!j.Line) { j.Progress = j.Kind is JointKind.Cable or JointKind.Bar && !j.Done ? 0 : was[i]; continue; }
            // (from its start on; how it was spread along the line is not worth keeping)
            for (int k = 0; k < j.Cut.Length; k++) j.Cut[k] = Math.Clamp(was[i] * j.Cut.Length - k, 0, 1);
        }
        for (int i = 0; i < Parts.Count; i++)
        {
            WorkPart p = Parts[i];
            double w = was[Joints.Count + i];
            if (p.Stays) (p.Out, p.Pulled) = (Math.Min(1, 2 * w) * p.Travel, w > 0.4);
            else p.State = w >= 2 ? PartState.Plugged : w < 1 ? PartState.Seated : p.Role == PartRole.Bystander ? PartState.Lying : PartState.Gone;
            if (p.Role == PartRole.Block && w >= 1) Side = w > 1.2 ? -1 : 1;
            if (p.State == PartState.Lying) (p.At, p.Turn) = Flat(p);
        }
        Finished = Complete();
        Version++;
    }
}
