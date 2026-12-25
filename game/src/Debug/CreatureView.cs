using Godot;
using LeftBelow.Sim.Creatures;
using LeftBelow.Sim.Looks;

namespace LeftBelow.Game.Debug;

/// <summary>A hostile machine in the true view: the shapes and joints of <see cref="MachineModel"/>, the same that the
/// units' cameras see.</summary>
public sealed partial class CreatureView : Node3D
{
    private MachineModel _model = null!;
    private ModelNodes _nodes = null!;

    public static CreatureView Build(Breed b, int seed)
    {
        var v = new CreatureView { Name = b.Name + seed, _model = new MachineModel(b, seed) };
        v._nodes = new ModelNodes(v, v._model.Parts, v._model.Joints);
        return v;
    }

    public void Show(Thing t, double time)
    {
        Visible &= t.State != ThingState.Duct;
        _model.Pose(t, time, _nodes.At, _nodes.Turn);
        _nodes.Place(MachineModel.Lit(t, time));
    }
}
