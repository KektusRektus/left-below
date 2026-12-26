using System.Collections.Generic;
using Godot;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Looks;

namespace LeftBelow.Game.Debug;

/// <summary>One of the dead in the true view: the shapes of <see cref="RemainsModel"/>, the same that every sensor sees.</summary>
public sealed partial class RemainsView : Node3D
{
    private static readonly Dictionary<int, StandardMaterial3D> Dull = new();
    private Remains _body = null!;
    private RemainsModel _model = null!;
    private ModelNodes _nodes = null!;
    private int _shown = -1;

    public static RemainsView Build(Remains body)
    {
        var v = new RemainsView { Name = "Remains", _body = body, _model = new RemainsModel(body.Look) };
        v._nodes = new ModelNodes(v, v._model.Parts, RemainsModel.Joints, p => Paint(p.Paint));
        v.Refresh();
        return v;
    }

    /// <summary>Cloth and bone do not shine.</summary>
    private static StandardMaterial3D Paint(int paint)
    {
        if (Dull.TryGetValue(paint, out StandardMaterial3D? m)) return m;
        var (r, g, b) = Paints.Screen(paint);
        return Dull[paint] = new StandardMaterial3D { AlbedoColor = new Color((float)r, (float)g, (float)b), Roughness = 0.95f };
    }

    /// <summary>Puts it where it lies now (nothing to do while nobody moves it).</summary>
    public void Refresh()
    {
        if (_body.Gone) { Visible = false; return; }
        if (_shown == _body.Version) return;
        _shown = _body.Version;
        _model.Pose(_body.Points, _nodes.At, _nodes.Turn);
        _nodes.Place(false);
    }
}
