using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Protocol;
using LeftBelow.Sim.Robots.Payloads;

namespace LeftBelow.Game.Terminal;

/// <summary>Over the still: a box around everything the unit's recogniser made out, in the colour of what it takes it for,
/// with how sure it is. It can be wrong.</summary>
public partial class SightBoxes : Control
{
    private CameraPacket? _still;
    private System.Collections.Generic.IReadOnlyList<(Aim Aim, bool Ready)> _aims = System.Array.Empty<(Aim, bool)>();

    /// <summary>The weapons fixed to the hull, and whether each could fire now.</summary>
    public void Sights(System.Collections.Generic.IReadOnlyList<(Aim Aim, bool Ready)> aims)
    {
        if (System.Linq.Enumerable.SequenceEqual(aims, _aims)) return;
        _aims = aims;
        QueueRedraw();
    }

    private ArmParams? _arm;
    /// <summary>The arm the unit has: a full box is something it can work on, a dashed one needs another arm or any at all.</summary>
    public ArmParams? Arm { get => _arm; set { if (ReferenceEquals(value, _arm)) return; _arm = value; QueueRedraw(); } }

    public void Show(CameraPacket? still)
    {
        _still = still;
        QueueRedraw();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }

    /// <summary>A cross where the shot goes at the distance the sights are set to; round it what it covers there.</summary>
    private void Sight(CameraPacket p, Aim aim, bool ready, Vector2 from, Vector2 whole, Font font, bool dark)
    {
        if (p.Place(aim.At) is not { } at || at.X is < 0 or > 1 || at.Y is < 0 or > 1) return;
        Color c = ready ? TerminalStyle.Acc : TerminalStyle.Muted;
        Vector2 m = from + new Vector2((float)at.X, (float)at.Y) * whole;
        float r = p.Place(aim.At + new LeftBelow.Sim.Numerics.Vec3(0, aim.Spread, 0)) is { } edge ? Mathf.Max(5, (float)System.Math.Abs(edge.X - at.X) * whole.X) : 5;
        var picture = new Rect2(from, whole);
        void Line(Vector2 a, Vector2 b)
        {
            if (!picture.HasPoint(a) || !picture.HasPoint(b)) return;
            if (dark) DrawLine(a, b, Colors.Black with { A = 0.6f }, 3);
            else DrawLine(a, b, c, 1.6f);
        }
        foreach (Vector2 d in new[] { Vector2.Up, Vector2.Down, Vector2.Left, Vector2.Right })
        {
            // (a grenade: a mark to drop it on; a wide one: only ticks on its ring)
            if (aim.Spread == 0) { if (d.Y >= 0) Line(m, m + d * 9); }
            else if (r > 30) Line(m + d * (r - 5), m + d * (r + 5));
            else Line(m + d * 3, m + d * (r + 7));
        }
        if (aim.Spread > 0)
            for (int i = 0; i < 24; i++) Line(m + r * Vector2.FromAngle(i * Mathf.Tau / 24), m + r * Vector2.FromAngle((i + 0.55f) * Mathf.Tau / 24));
        if (!dark) DrawString(font, m + (aim.Weapon == "GRENADE" ? new Vector2(24, 18) : new Vector2(r + 10, 4)), Tr(aim.Weapon), HorizontalAlignment.Left, -1, 10, c);
    }

    private static (string Name, Color Colour) Of(Sighting s) => s switch
    {
        Sighting.Unit => ("FRIEND", HopperDebugView.UnitColour),
        Sighting.Hostile => ("HOSTILE", HopperDebugView.MovingColour),
        Sighting.Objective => ("TARGET", TerminalStyle.Acc),
        Sighting.Note => ("NOTE", Debug.TargetView.Paper),
        _ => ("ITEM", new Color("#4fc3ff")),
    };

    /// <summary>Something for an arm: its name, and what is missing (null: nothing).</summary>
    private (string Name, string? Needs) Item(Detection d)
    {
        var (_, name, needs) = d.What == Sighting.Work ? LeftBelow.Sim.Work.WorkKinds.Sorts[Mathf.Min(d.Of, LeftBelow.Sim.Work.WorkKinds.Sorts.Length - 1)] : ("", "", LeftBelow.Sim.Work.HandTool.Gripper);
        string text = name == "" ? Tr("ITEM") : $"{Tr("ITEM")}: {Tr(name)}";
        if (_arm is { } arm && arm.Has(needs)) return (text, null);
        return (text, Tr(needs switch { LeftBelow.Sim.Work.HandTool.Saw => "concrete saw required", LeftBelow.Sim.Work.HandTool.Driver => "dismantling arm required", LeftBelow.Sim.Work.HandTool.Shears => "shears required", LeftBelow.Sim.Work.HandTool.Cutters => "shears or cutters required", _ => "arm required" }));
    }

    private void Dashed(Rect2 r, Color c)
    {
        Vector2[] p = { r.Position, new(r.End.X, r.Position.Y), r.End, new(r.Position.X, r.End.Y) };
        for (int i = 0; i < 4; i++) DrawDashedLine(p[i], p[(i + 1) % 4], c, 1.5f, 6);
    }

    public override void _Draw()
    {
        if (_still is not { } p) return;
        // the picture is centred and keeps its shape
        float k = Mathf.Min(Size.X / p.ThumbWidth, Size.Y / p.ThumbHeight);
        Vector2 whole = new Vector2(p.ThumbWidth, p.ThumbHeight) * k, from = (Size - whole) / 2;
        Font font = TerminalStyle.FontOf(TerminalStyle.Type.Control);
        const int size = 11;
        // (first the dark edges of all of them, so that none hides another)
        if (p.Sequence > 0)
            foreach (bool edge in new[] { true, false })
                foreach (var (aim, ready) in _aims) Sight(p, aim, ready, from, whole, font, edge);
        for (int i = p.Detections.Length - 1; i >= 0; i--)
        {
            Detection d = p.Detections[i];
            var (name, colour) = Of(d.What);
            var box = new Rect2(from + new Vector2(d.X0, d.Y0) * whole, new Vector2(d.X1 - d.X0, d.Y1 - d.Y0) * whole).Grow(2);
            box = box.Intersection(new Rect2(from, whole));
            string? needs = null;
            string text = $"{Tr(name)} {d.Confidence * 100:F0}%";
            if (d.What is Sighting.Item or Sighting.Work)
            {
                (string item, needs) = Item(d);
                text = $"{item} {d.Confidence * 100:F0}%";
            }
            if (needs is null) DrawRect(box, colour, false, 1.5f); else Dashed(box, colour);
            Vector2 room = font.GetStringSize(text, HorizontalAlignment.Left, -1, size) + new Vector2(6, 2);
            Vector2 at = box.Position - new Vector2(0, room.Y);
            if (at.Y < from.Y) at.Y = box.Position.Y;
            at.X = Mathf.Clamp(at.X, from.X, Mathf.Max(from.X, from.X + whole.X - room.X));
            DrawRect(new Rect2(at, room), colour);
            DrawString(font, at + new Vector2(3, room.Y - 4), text, HorizontalAlignment.Left, -1, size, Colors.Black);
            // (what it takes, along the lower edge)
            if (needs is null) continue;
            room = font.GetStringSize(needs, HorizontalAlignment.Left, -1, size) + new Vector2(6, 2);
            if (box.Size.X < 30) continue;
            at = new Vector2(Mathf.Clamp(box.Position.X, from.X, Mathf.Max(from.X, from.X + whole.X - room.X)), Mathf.Min(box.End.Y, from.Y + whole.Y - room.Y));
            DrawRect(new Rect2(at, room), Colors.Black with { A = 0.7f });
            DrawString(font, at + new Vector2(3, room.Y - 4), needs, HorizontalAlignment.Left, -1, size, colour);
        }
    }
}
