namespace LeftBelow.Sim.Radio;

/// <summary>
/// The robot's radio (ESP-NOW-like, 2.4 GHz) and the base station antenna. A tech-tree part: a weak transmitter at the
/// start, more power and relays later. Reference: <c>txPower, baseHeight, pathN, wallLossPerM, fadingSigma,
/// storeForward</c>.
/// </summary>
public sealed record LinkParams
{
    /// <summary>Transmit power [dBm].</summary>
    public double TxPower { get; init; } = 19.5;
    /// <summary>Base station antenna above the ground [m].</summary>
    public double BaseAntennaHeight { get; init; } = 1.0;
    /// <summary>Path-loss exponent.</summary>
    public double PathLossExponent { get; init; } = 2.4;
    /// <summary>Loss per metre of solid material on the line of sight [dB/m].</summary>
    public double WallLossPerMetre { get; init; } = 110;
    /// <summary>Most the walls can take away [dB] (diffraction finds a way; underground the cap is high).
    /// Reference: 110 for the bunker, 45 outdoors.</summary>
    public double MaxObstructionLoss { get; init; } = 110;
    /// <summary>Slow fading, standard deviation [dB].</summary>
    public double FadingSigma { get; init; } = 3;
    /// <summary>Keep frames that failed (back off and retry) instead of dropping them.</summary>
    public bool StoreForward { get; init; } = true;
    /// <summary>Frames kept on board before the oldest is dropped.</summary>
    public int MaxQueue { get; init; } = 6000;
    /// <summary>What waits is thinned out so that it can be sent within this much air time [s] (infinite: all of it is kept, as in the
    /// reference). Without it a unit that was out of signal shows the past for longer than it was away.</summary>
    public double CatchUp { get; init; } = double.PositiveInfinity;
    /// <summary>Radio power while transmitting [W].</summary>
    public double TxPowerDraw { get; init; } = 0.6;
    /// <summary>Relays the robot carries and can drop behind itself. Reference: <c>relays</c>.</summary>
    public int MaxRelays { get; init; } = 4;
    /// <summary>How much more air a packet takes than on the reference's 1 Mbit/s radio (a slow, tough coding that gets through
    /// concrete). A unit on a fibre does not pay it.</summary>
    public double DataCost { get; init; } = 1;
    /// <summary>A unit that asks for more than the channel carries for this long loses its network [s] (infinite: never)...</summary>
    public double OverloadFor { get; init; } = double.PositiveInfinity;
    /// <summary>...which is back after this long [s].</summary>
    public double RestartTime { get; init; } = 15;
    /// <summary>Relays know their own place and units measure where they are from them. Not in the reference.</summary>
    public bool Marks { get; init; }
    /// <summary>With <see cref="Marks"/>: the distance to relays in a clear line is measured far beyond where they are made out.</summary>
    public bool Ranging { get; init; } = true;
}
