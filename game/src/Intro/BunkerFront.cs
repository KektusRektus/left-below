using System.Collections.Generic;
using Godot;
using LeftBelow.Game.Debug;
using LeftBelow.Sim.Looks;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Game.Intro;

/// <summary>
/// The bunker the units go into, made from its seed (<see cref="Entrance"/>): the gate is the one that is in the first room
/// afterwards. Change the seed in the Inspector and it is built anew in the editor at once. This node is the gate's
/// threshold; the field before it lies along +Z.
/// </summary>
[Tool]
public partial class BunkerFront : Node3D
{
    [Export] public int Seed { get => _seed; set { _seed = value; Rebuild(); } }
    /// <summary>What it is made of; the concrete is tinted a little by the seed.</summary>
    [Export] public StandardMaterial3D? Concrete { get => _concrete; set { _concrete = value; Rebuild(); } }
    [Export] public Material? Earth { get => _earth; set { _earth = value; Rebuild(); } }
    [Export] public Material? Rust { get => _rust; set { _rust = value; Rebuild(); } }

    /// <summary>The crew's grate behind the gate: 0 folded up at the side, 1 shut and locked.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float Shut
    {
        get => _shut;
        set
        {
            if (_shut == value) return;
            _shut = value;
            if (_grate is null) return;
            foreach (Node c in _grate.GetChildren()) { _grate.RemoveChild(c); c.QueueFree(); }
            Put(_grate, Entrance.Grate(_shut), Entrance.Of(_seed));
        }
    }

    /// <summary>What the place is called; painted over its number.</summary>
    public string Place { get; set; } = "";

    private int _seed = 1;
    private float _shut;
    private Node3D? _grate;
    private readonly Dictionary<Stuff, Material> _materials = new();
    private StandardMaterial3D? _concrete;
    private Material? _earth, _rust;

    public override void _Ready() => Rebuild();

    private void Rebuild()
    {
        if (!IsInsideTree()) return;
        foreach (Node c in GetChildren()) { RemoveChild(c); c.QueueFree(); }
        _materials.Clear();
        Entrance look = Entrance.Of(_seed);
        Pieces pieces = look.Outside(out Vec3 plate);
        Put(this, pieces, look);
        AddChild(_grate = new Node3D { Name = "Grate" });
        Put(_grate, Entrance.Grate(_shut), look);
        string text = Place.Length > 0 ? $"{Place.ToUpperInvariant()}\n{look.Number}" : look.Number;
        AddChild(new Label3D
        {
            Name = "Number", Text = text, Position = SimConvert.ToGodot(plate) + new Vector3(0, 0, 0.012f), PixelSize = 0.0042f, FontSize = 64, OutlineSize = 0, Shaded = true, DoubleSided = false,
            Font = Terminal.TerminalStyle.MonoBold, Modulate = new Color(0.10f, 0.095f, 0.085f, 0.8f), AlphaCut = Label3D.AlphaCutMode.Disabled, LineSpacing = -14,
        });
    }

    /// <summary>Draws pieces under a node, one batch per shape and material.</summary>
    private void Put(Node3D to, Pieces pieces, Entrance look)
    {
        var sets = new Dictionary<(PieceShape, Stuff), List<Transform3D>>();
        foreach (Piece p in pieces.All)
        {
            if (!sets.TryGetValue((p.Shape, p.Of), out List<Transform3D>? list)) sets[(p.Shape, p.Of)] = list = new List<Transform3D>();
            // (sizes are along the piece's own x, y, z, and those are Godot's x, -z, y)
            Basis turn = SimConvert.ToGodot(p.Turn) * Basis.FromScale(new Vector3((float)p.Size.X, (float)p.Size.Z, (float)p.Size.Y));
            list.Add(new Transform3D(turn, SimConvert.ToGodot(p.At)));
        }
        foreach (var ((shape, of), list) in sets)
        {
            // (built anew while it is pulled shut: its materials are kept)
            Mesh mesh = shape switch
            {
                PieceShape.Box => new BoxMesh(),
                PieceShape.Rod => new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1, RadialSegments = of == Stuff.Concrete ? 32 : 10, Rings = 1 },
                _ => new SphereMesh { Radius = 0.5f, Height = 1, RadialSegments = of == Stuff.Earth ? 28 : 12, Rings = of == Stuff.Earth ? 12 : 6 },
            };
            var many = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = list.Count };
            for (int i = 0; i < list.Count; i++) many.SetInstanceTransform(i, list[i]);
            if (!_materials.TryGetValue(of, out Material? material)) _materials[of] = material = MaterialOf(of, look);
            to.AddChild(new MultiMeshInstance3D { Name = $"{of}{shape}", Multimesh = many, MaterialOverride = material });
        }
    }

    private Material MaterialOf(Stuff of, Entrance look)
    {
        static StandardMaterial3D Plain(float r, float g, float b, float rough = 0.95f, float metal = 0) => new() { AlbedoColor = new Color(r, g, b), Roughness = rough, Metallic = metal };
        switch (of)
        {
            case Stuff.Concrete:
                var c = (StandardMaterial3D)(_concrete ?? Plain(0.42f, 0.41f, 0.38f)).Duplicate();
                // (paler, darker, greener with moss, browner with rust: by the seed)
                float a = 0.8f + 0.4f * ((_seed * 37 % 100 + 100) % 100) / 100f;
                c.AlbedoColor *= look.Air switch { 1 => new Color(0.95f * a, a, 1.06f * a), 2 => new Color(0.92f * a, 1.03f * a, 0.88f * a), 3 => new Color(1.08f * a, 0.97f * a, 0.86f * a), _ => new Color(a, a, a) };
                return c;
            case Stuff.Earth: return _earth ?? Plain(0.16f, 0.13f, 0.10f);
            case Stuff.Rust: return _rust ?? Plain(0.23f, 0.13f, 0.08f);
            case Stuff.Mud: return Plain(0.075f, 0.062f, 0.048f, 0.35f);
            case Stuff.Stain: return new StandardMaterial3D { AlbedoColor = new Color(0.07f, 0.065f, 0.055f, 0.55f), Roughness = 1, Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
            case Stuff.Steel: return Plain(0.21f, 0.24f, 0.25f, 0.6f, 0.4f);
            case Stuff.Black: return Plain(0.008f, 0.008f, 0.008f, 1);
            case Stuff.Dark: return new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, DisableFog = true, AlbedoColor = new Color(0.006f, 0.006f, 0.006f) };
            case Stuff.Timber: return Plain(0.20f, 0.155f, 0.11f);
            case Stuff.Sack: return Plain(0.27f, 0.235f, 0.17f);
            case Stuff.Sign: return Plain(0.50f, 0.36f, 0.06f);
            default: return Plain(0.05f, 0.055f, 0.06f, 0.08f, 0.2f);
        }
    }
}
