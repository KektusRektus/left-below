using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Game.Terminal;

/// <summary>Over the still: a box around everything the unit's recogniser made out, in the colour of what it takes it for,
/// with how sure it is. It can be wrong.</summary>
public partial class SightBoxes : Control
{
    private CameraPacket? _still;

    public void Show(CameraPacket? still)
    {
        _still = still;
        QueueRedraw();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) QueueRedraw();
    }

    private static (string Name, Color Colour) Of(Sighting s) => s switch
    {
        Sighting.Unit => ("FRIEND", HopperDebugView.UnitColour),
        Sighting.Hostile => ("HOSTILE", HopperDebugView.MovingColour),
        Sighting.Objective => ("TARGET", TerminalStyle.Acc),
        _ => ("ITEM", new Color("#4fc3ff")),
    };

    public override void _Draw()
    {
        if (_still is not { Detections.Length: > 0 } p) return;
        // the picture is centred and keeps its shape
        float k = Mathf.Min(Size.X / p.ThumbWidth, Size.Y / p.ThumbHeight);
        Vector2 whole = new Vector2(p.ThumbWidth, p.ThumbHeight) * k, from = (Size - whole) / 2;
        Font font = TerminalStyle.FontOf(TerminalStyle.Type.Control);
        const int size = 11;
        for (int i = p.Detections.Length - 1; i >= 0; i--)
        {
            Detection d = p.Detections[i];
            var (name, colour) = Of(d.What);
            var box = new Rect2(from + new Vector2(d.X0, d.Y0) * whole, new Vector2(d.X1 - d.X0, d.Y1 - d.Y0) * whole).Grow(2);
            box = box.Intersection(new Rect2(from, whole));
            DrawRect(box, colour, false, 1.5f);
            string text = $"{Tr(name)} {d.Confidence * 100:F0}%";
            Vector2 room = font.GetStringSize(text, HorizontalAlignment.Left, -1, size) + new Vector2(6, 2);
            Vector2 at = box.Position - new Vector2(0, room.Y);
            if (at.Y < from.Y) at.Y = box.Position.Y;
            at.X = Mathf.Clamp(at.X, from.X, Mathf.Max(from.X, from.X + whole.X - room.X));
            DrawRect(new Rect2(at, room), colour);
            DrawString(font, at + new Vector2(3, room.Y - 4), text, HorizontalAlignment.Left, -1, size, Colors.Black);
        }
    }
}
