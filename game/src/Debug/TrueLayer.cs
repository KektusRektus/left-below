using Godot;

namespace LeftBelow.Game.Debug;

/// <summary>What is really there is drawn on a layer of its own. The operator's camera leaves it out, so the instructor's drone
/// on the training ground can film it (<see cref="Terminal.EscortPlate"/>) without anything of it showing on the map.</summary>
public static class TrueLayer
{
    public const uint Bit = 2, All = 0xFFFFF;

    public static T Put<T>(T node) where T : Node
    {
        if (node is VisualInstance3D v and not Light3D) v.Layers = Bit;
        foreach (Node n in node.GetChildren()) Put(n);
        return node;
    }
}
