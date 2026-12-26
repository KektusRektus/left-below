using Godot;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Debug camera orbiting a target point. Left mouse drag: orbit. Wheel: zoom. WASD / arrows: move the target.
/// Q / E: target down / up. With <see cref="Follow"/> set, the target follows that node and the keys are left to it.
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

    public override void _Ready() => UpdateTransform();

    public override void _UnhandledInput(InputEvent e)
    {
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
            Target = Target.Lerp(Follow.GlobalPosition, 1f - Mathf.Exp(-8f * (float)delta));
            if (_turns)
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
        var yaw = new Basis(Vector3.Up, Mathf.DegToRad(YawDeg));
        Target += yaw * input * MoveSpeed * (float)delta * Mathf.Max(1f, Distance / 10f);
        UpdateTransform();
    }

    public void UpdateTransform()
    {
        var rot = new Basis(Vector3.Up, Mathf.DegToRad(YawDeg)) * new Basis(Vector3.Right, Mathf.DegToRad(PitchDeg));
        Transform = new Transform3D(rot, Target + rot * new Vector3(0, 0, Distance));
    }
}
