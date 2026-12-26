using Godot;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Debug camera orbiting a target point. Left mouse drag: orbit. Wheel: zoom. WASD / arrows: move the target.
/// Q / E: target down / up. With <see cref="Follow"/> set, the target follows that node and the keys are left to it.
/// <see cref="TopDown"/>: straight from above without perspective, like a plan. There a drag moves the plan, and one with Shift or Ctrl draws on it.
/// </summary>
public partial class OrbitCamera : Camera3D
{
    [Export] public Vector3 Target = Vector3.Zero;
    [Export] public float Distance = 18f;
    [Export] public float YawDeg = 30f;
    [Export] public float PitchDeg = -60f;
    [Export] public float MoveSpeed = 6f;
    /// <summary>Node to follow (smoothed); null = free camera moved with the keys.</summary>
    public Node3D? Follow;

    /// <summary>It turns with what it follows: ahead of the unit is up on the screen.</summary>
    public bool Turns
    {
        get => _turns;
        set { _turns = value; _headed = null; }
    }
    private bool _turns;
    /// <summary>The operator has turned the view by hand, and zoomed (the training asks for it).</summary>
    public bool Tried => _swung > 40 && _zoomed > 2;
    private float _swung;
    private int _zoomed;
    private float? _headed;
    private bool _dragging;

    /// <summary>What is higher over the floor than this is cut away from above, the ceiling with all that hangs there [m].</summary>
    public const float CutAt = 1.9f;
    /// <summary>Height of the floor, for the cut [m].</summary>
    public float Floor { get; set; }
    /// <summary>How much of the floor is on the screen from its top to its bottom [m].</summary>
    public float Span { get; private set; } = 12;
    /// <summary>With Shift held down: from where to where [pixels], and whether the button was let go.</summary>
    public System.Action<Vector2, Vector2, bool>? Draws;
    private bool _topDown, _moved;
    private Vector2? _drawFrom;
    /// <summary>The drag is a line (Ctrl) and not a zone (Shift).</summary>
    private bool _line;
    /// <summary>With Ctrl held down: a line from where to where, and whether the button was let go.</summary>
    public System.Action<Vector2, Vector2, bool>? Lines;

    /// <summary>Straight from above, north up, without perspective.</summary>
    public bool TopDown
    {
        get => _topDown;
        set
        {
            _topDown = value;
            (_moved, _dragging, _drawFrom) = (false, false, null);
            Projection = value ? ProjectionType.Orthogonal : ProjectionType.Perspective;
            UpdateTransform();
        }
    }

    private bool FromAbove(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
                if (mb.Pressed && (mb.ShiftPressed || mb.CtrlPressed)) (_drawFrom, _line) = (mb.Position, mb.CtrlPressed);
                else if (!mb.Pressed && _drawFrom is { } from) { _drawFrom = null; (_line ? Lines : Draws)?.Invoke(from, mb.Position, true); }
                else _dragging = mb.Pressed;
                return true;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } mb:
                Span = Mathf.Clamp(Span * (mb.ButtonIndex == MouseButton.WheelUp ? 0.9f : 1 / 0.9f), 2, 60);
                _zoomed++;
                return true;
            case InputEventMouseMotion mm when _drawFrom is { } from:
                (_line ? Lines : Draws)?.Invoke(from, mm.Position, false);
                return true;
            case InputEventMouseMotion mm when _dragging:
                // the floor stays under the hand
                float scale = Span / GetViewport().GetVisibleRect().Size.Y;
                Target -= new Vector3(mm.Relative.X, 0, mm.Relative.Y) * scale;
                _moved = true;
                return true;
            default:
                return false;
        }
    }

    public override void _Ready() => UpdateTransform();

    public override void _UnhandledInput(InputEvent e)
    {
        if (_topDown) { if (FromAbove(e)) UpdateTransform(); return; }
        switch (e)
        {
            case InputEventMouseButton mb when mb.ButtonIndex == MouseButton.Left:
                _dragging = mb.Pressed;
                break;
            case InputEventMouseButton mb when mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp:
                Distance = Mathf.Max(0.15f, Distance * 0.9f);
                break;
            case InputEventMouseButton mb when mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown:
                Distance = Mathf.Min(80f, Distance / 0.9f);
                break;
            case InputEventMouseMotion mm when _dragging:
                _swung += Mathf.Abs(mm.Relative.X) * 0.3f;
                YawDeg -= mm.Relative.X * 0.3f;
                PitchDeg = Mathf.Clamp(PitchDeg - mm.Relative.Y * 0.3f, -89f, -5f);
                break;
            default:
                return;
        }
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown }) _zoomed++;
        UpdateTransform();
    }

    public override void _Process(double delta)
    {
        if (Follow != null && IsInstanceValid(Follow))
        {
            // (moved by hand the plan stays, until the view is switched)
            if (!_topDown || !_moved) Target = Target.Lerp(Follow.GlobalPosition, 1f - Mathf.Exp(-8f * (float)delta));
            if (_turns && !_topDown)
            {
                // (the unit's nose is its x axis)
                Vector3 nose = Follow.GlobalBasis.X;
                float heading = Mathf.RadToDeg(Mathf.Atan2(-nose.Z, nose.X)) - 90;
                if (_headed is not { } was) YawDeg = heading;
                else YawDeg += Mathf.Wrap(heading - was, -180, 180);
                _headed = heading;
            }
            UpdateTransform();
            return;
        }
        var input = new Vector3(
            (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right) ? 1 : 0) - (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left) ? 1 : 0),
            (Input.IsKeyPressed(Key.E) ? 1 : 0) - (Input.IsKeyPressed(Key.Q) ? 1 : 0),
            (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down) ? 1 : 0) - (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up) ? 1 : 0));
        if (input == Vector3.Zero) return;
        // Move in the horizontal plane relative to where the camera looks; faster when zoomed out.
        var yaw = new Basis(Vector3.Up, _topDown ? 0 : Mathf.DegToRad(YawDeg));
        Target += yaw * input * MoveSpeed * (float)delta * Mathf.Max(1f, (_topDown ? Span : Distance) / 10f);
        UpdateTransform();
    }

    public void UpdateTransform()
    {
        if (_topDown)
        {
            // the lens is at the height of the cut: what is above it is behind it
            float cut = Floor + CutAt;
            if (Follow is not null && IsInstanceValid(Follow)) cut = Mathf.Max(cut, Follow.GlobalPosition.Y + 0.3f);
            Size = Span;
            Transform = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2), new Vector3(Target.X, cut, Target.Z));
            return;
        }
        var rot = new Basis(Vector3.Up, Mathf.DegToRad(YawDeg)) * new Basis(Vector3.Right, Mathf.DegToRad(PitchDeg));
        Transform = new Transform3D(rot, Target + rot * new Vector3(0, 0, Distance));
    }
}
