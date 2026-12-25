namespace LeftBelow.Sim.Robots.Payloads;

/// <summary>State of a unit's turret.</summary>
public sealed class Turret
{
    public Turret(TurretParams p)
    {
        Params = p;
        Rounds = p.Rounds;
    }

    public TurretParams Params { get; internal set; }
    /// <summary>Watching (the operator switches it).</summary>
    public bool On { get; internal set; }
    public int Rounds { get; internal set; }
    /// <summary>Barrel in the body frame, left + [rad].</summary>
    public double Bearing { get; internal set; }
    /// <summary>Barrel over the level [rad].</summary>
    public double Elevation { get; internal set; }
    public bool Tracking { get; internal set; }
    internal double ReadyAt;
}
