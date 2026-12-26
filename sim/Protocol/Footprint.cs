namespace LeftBelow.Sim.Protocol;

/// <summary>What a unit needs of the ground it is sent over, as its drawing says.</summary>
/// <param name="HalfWidth">Room it needs on either side [m].</param>
/// <param name="Step">Higher things over the floor stop it [m].</param>
/// <param name="Top">Lower things over the floor stop it: it does not go under them [m].</param>
/// <param name="Flies">Holes are nothing to it.</param>
public sealed record Footprint(double HalfWidth, double Step, double Top, bool Flies = false);
