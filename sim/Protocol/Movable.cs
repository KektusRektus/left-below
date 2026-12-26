namespace LeftBelow.Sim.Protocol;

/// <summary>The mark of a return that came from something a unit can push about (one of the dead): which thing it was and which of the
/// places it has lain in, in one number. 0: from something that stays.</summary>
public static class Movable
{
    /// <summary>Most things on a floor that can be told apart.</summary>
    public const int Most = 64;
    /// <summary>The index of what only a camera sees, and is not there.</summary>
    public const int Nobody = Most - 2;
    private const int Places = 65536 / Most - 1;

    public static ushort Tag(int index, int place) => (ushort)(1 + index % (Most - 1) + Most * (place % Places));
    public static int IndexOf(ushort tag) => tag % Most - 1;
}
