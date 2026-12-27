using System;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Sim.Work;

/// <summary>How somebody who has done it before leads an arm through a <see cref="WorkPiece"/>, step by step, with the same orders an
/// operator gives. For tests and demonstrations: it knows where everything is.</summary>
public sealed class PractisedHand(WalkerRobot u, WorkPiece w)
{
    private object? _at;
    private int _phase;
    private double _since;
    /// <summary>How hard it leans on its blades: how far beyond the tip it aims [m].</summary>
    public double Lean { get; init; } = 0.017;

    /// <summary>It parts whatever it can without looking whether that is live.</summary>
    public bool Careless { get; init; }

    /// <summary>What it is doing, for a report.</summary>
    public string Doing { get; private set; } = "";

    /// <summary>To be called every few hundredths of a second while the arm is out.</summary>
    public void Step(double time)
    {
        if (u.Hand is not { } h || w.Finished) return;
        bool behind = w.Mirrored(u.Position);
        Vec3 Side(Vec3 p) => behind ? w.World(w.Local(p) with { Y = -w.Local(p).Y }) : p;
        Vec3 out_ = w.Turn * (Vec3.UnitY * w.SideOf(u.Position));
        if (w.Spread) out_ = ((u.Position - h.Tip) with { Z = 0 }).Normalized(); // (from wherever it stands)
        bool Has(HandTool t) => Array.IndexOf(h.ToolList, t) >= 0;
        void To(Vec3 at, bool on, HandTool t) => h.Order(Mat3.FromQuat(u.Attitude).TransposeMultiply(at - u.Position) - ArmModel.Mount(u.Params), on, t);

        if (h.Part is { } p)
        {
            Begin(p, time);
            Doing = "carries " + p.Name;
            if (w.Closing(p)) { To(h.Tip - w.Turn * p.Way * 0.05, true, HandTool.Gripper); return; }
            if (p.Off && p.Stays) { To(h.Tip + out_ * 0.03, false, HandTool.Gripper); return; }
            if (p.State == PartState.Seated) { To(h.Tip + w.Turn * p.Way * 0.05, true, HandTool.Gripper); return; }
            if (p.Socket is { } s && w.Clear(p.SocketBehind))
            {
                // first before it, then in
                Vec3 goal = w.World(s) + (h.Tip - p.At), before = goal + out_ * 0.05;
                if (_phase == 0 && (h.Tip - before).Length < 0.012) _phase = 1;
                To(_phase == 0 ? before : goal, true, HandTool.Gripper);
                return;
            }
            // out of the way, and let go
            if (_phase == 0) (_phase, _carried) = (1, h.Tip);
            Vec3 away = _carried + out_ * 0.05 + new Vec3(0, 0, 0.02);
            To(away, (h.Tip - away).Length > 0.02 && time - _since < 1.5, HandTool.Gripper);
            return;
        }
        // whatever it was at stays the thing to do until it is done
        Joint? hasty = Careless ? Hasty() : null;
        (Vec3 At, HandTool Tool, string What)? next = hasty is { } sure ? (w.World(w.Place(sure)), sure.Tool, "part") : Careless && Hiding() is { } lid ? (w.GripOf(lid), HandTool.Gripper, "pull out " + lid.Name) : w.Next(Has, _trim is { } last ? w.World(last.At) : h.Tip);
        if (next is not { } n) { To(h.Tip, false, h.Tool); return; }
        Joint? j = hasty;
        if (j is null) foreach (Joint o in w.Joints) if (w.Ready(o) && (w.World(w.Place(o)) - n.At).Length < 1e-9) j = o;
        if (j is null)
        {
            Begin(n.What, time);
            Doing = n.What;
            WorkPart? part = null;
            foreach (WorkPart o in w.Parts) if ((w.Ready(o) && !o.Off || w.Closing(o)) && (w.GripOf(o) - n.At).Length < 1e-9) part = o;
            Vec3 way = part is null ? out_ : w.Turn * part.Way, before = n.At + way * 0.045;
            if (_phase == 0 && ((h.Tip - before).Length < 0.015 && h.Changed >= 1 && h.Tool == HandTool.Gripper || time - _since > 4)) _phase = 1;
            To(_phase == 0 ? before : n.At, _phase == 1 && (h.Tip - n.At).Length < 0.016, HandTool.Gripper);
            if (time - _since > 8) _at = null;
            return;
        }
        _trim = w.Spread ? j : null;
        Begin(j, time);
        Doing = $"{j.Kind} {j.Share:F2}";
        Vec3 on = Side(w.World(w.Place(j))), clear = on + out_ * (h.Params.Radius + 0.03);
        switch (j.Kind)
        {
            case JointKind.Screw:
                clear = on + out_ * (h.Params.Radius + 0.022);
                if (_phase == 0 && (h.Tip - clear).Length < 0.008 && h.Tool == HandTool.Driver && h.Changed >= 1) _phase = 1;
                To(_phase == 0 ? clear : on + out_ * (h.Params.Radius + 0.004 + 0.012 * j.Progress - 0.007), _phase == 1, HandTool.Driver);
                break;
            case JointKind.Weld or JointKind.Seam:
                if (_phase == 0 && (h.Tip - clear).Length < 0.02 && h.Tool == j.Tool && h.Changed >= 1) _phase = 1;
                if (h.Params.Slide > 0)
                {
                    // the head is held a little before the wall and led along, its slide does the rest
                    Vec3 hold = on + out_ * (h.Params.Radius + 0.02);
                    To(hold, _phase == 1 && !h.Jammed && !h.Tripped, j.Tool);
                    break;
                }
                double deep = Vec3.Dot(on - h.Tip, out_) + h.Params.Radius; // (of the disc's front under the surface)
                if (_phase == 0) To(clear, h.Tool == j.Tool, j.Tool);
                else if (h.Jammed) To(h.Tip + out_ * 0.02, false, j.Tool); // (let go, and it comes free)
                else if (h.Spin < 0.9 && deep < 0 || h.Stalled || h.Tripped) To(h.Tip + out_ * 0.01, true, j.Tool); // (up to speed first)
                else
                {
                    Vec3 aim = on + out_ * (h.Params.Radius - Math.Min(deep + Lean * (1 - 0.6 * h.Heat), Math.Min(j.Deep + 0.006, w.Deepest(j, Vec3.Dot(Side(h.Tip) - w.World(j.At), w.Turn * (j.To - j.At)) / j.Length) + 0.002)));
                    To(aim, true, j.Tool);
                }
                break;
            case JointKind.Spot:
                if (_phase == 0 && (h.Tip - clear).Length < 0.02 && h.Tool == HandTool.Hammer && h.Changed >= 1) _phase = 1;
                To(clear, _phase == 1, HandTool.Hammer);
                break;
            case JointKind.Cable:
                Snip(j, h, out_, To, time);
                break;
            default:
                HandTool blade = j.With(Has);
                if (_phase == 0 && ((h.Tip - clear).Length < 0.02 && h.Tool == blade && h.Changed >= 1)) _phase = 1;
                Vec3 bite = Side(w.World(j.At)) + out_ * (j.Free ? 0 : h.Params.Radius);
                To(_phase == 0 ? clear : bite, _phase == 1 && (h.Tip - bite).Length < (blade == HandTool.Shears ? 0.03 : 0.013), blade);
                break;
        }
    }

    private Vec3 _carried;
    private Joint? _trim;

    private Joint? Hasty()
    {
        foreach (Joint j in w.Joints) if (j.LiveBy >= 0 && w.Ready(j)) return j;
        return null;
    }

    /// <summary>What sits in front of something live and comes out as it is.</summary>
    private WorkPart? Hiding()
    {
        foreach (WorkPart p in w.Parts) if (p.Role == PartRole.Piece && w.Ready(p) && !p.Off && w.Loose(p)) return p;
        return null;
    }

    private void Snip(Joint j, GuidedHand h, Vec3 out_, Action<Vec3, bool, HandTool> to, double time)
    {
        Begin(j, time);
        Vec3 mid = w.World(j.Path[j.Path.Length / 2]), clear = mid + out_ * 0.05;
        if (_phase == 0 && (h.Tip - clear).Length < 0.015 && h.Tool == HandTool.Cutters && h.Changed >= 1) _phase = 1;
        to(_phase == 0 ? clear : mid, _phase == 1 && (h.Tip - mid).Length < 0.013, HandTool.Cutters);
    }

    private void Begin(object what, double time)
    {
        if (Equals(_at, what)) return;
        (_at, _phase, _since) = (what, 0, time);
    }
}
