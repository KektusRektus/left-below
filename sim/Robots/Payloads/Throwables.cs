namespace LeftBelow.Sim.Robots.Payloads;

/// <summary>A sounder: one very loud chirp, and an array of microphones that hears it come back from all round. It needs
/// no light and no clear air; flat walls seen at a slant throw the sound away, and everything hears the chirp.</summary>
public sealed record SounderParams
{
    public double Range { get; init; } = 14;
    /// <summary>Beams round the unit and rings of them one over the other.</summary>
    public int Around { get; init; } = 144;
    public int Rings { get; init; } = 6;
    /// <summary>Range noise [m] and share of the range.</summary>
    public double Noise { get; init; } = 0.03;
    /// <summary>Time to charge up again [s].</summary>
    public double Recharge { get; init; } = 4;
    public double HeardRange { get; init; } = 14;
    public double Power { get; init; } = 0.4;
    public double Mass { get; init; } = 0.07;
}

/// <summary>A tube with small grenades: they fly in an arc and go off where they hit, but not closer than
/// <see cref="ArmsAfter"/>.</summary>
public sealed record LauncherParams
{
    public int Rounds { get; init; } = 3;
    public double Speed { get; init; } = 13;
    /// <summary>How far up the tube looks [rad].</summary>
    public double Elevation { get; init; } = 0.10;
    public double ArmsAfter { get; init; } = 1.2;
    /// <summary>The blast (1 = a hand-sized mine).</summary>
    public double Size { get; init; } = 0.6;
    /// <summary>Splinters, thrown all round, and how far they fly [m]. Each does this much to a creature and to a unit close by,
    /// less further out, more or less by chance.</summary>
    public int Splinters { get; init; } = 400;
    public double SplinterRange { get; init; } = 6;
    public double SplinterHarm { get; init; } = 18;
    public double SplinterDamage { get; init; } = 0.2;
    public double Reload { get; init; } = 2.5;
    /// <summary>[N·s]</summary>
    public double Recoil { get; init; } = 0.7;
    public double Mass { get; init; } = 0.70;
}

/// <summary>The utility pack: a spare cell, patches, tape and a pump. Good for one stop.</summary>
public sealed record UtilityParams
{
    /// <summary>How much of the unit it makes good again, and how much charge it brings.</summary>
    public double Repair { get; init; } = 0.45;
    public double Charge { get; init; } = 0.35;
    /// <summary>How long the unit has to stand [s].</summary>
    public double Time { get; init; } = 12;
    public double Mass { get; init; } = 0.35;
}
