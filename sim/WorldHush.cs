using LeftBelow.Sim.Creatures;

namespace LeftBelow.Sim;

/// <summary>A while in which the bunker leaves the units alone: after a letter was read, so that it keeps its weight. Whatever
/// hunts lets go and walks off, the sentries ask nobody, nothing knocks, falls or opens by itself. What a unit walks into itself
/// (a wire, a pit) still counts, and one that is hurt fights back.</summary>
public sealed partial class World
{
    /// <summary>How long after a letter [s]. The game stands still while it is read, so this is all for afterwards.</summary>
    public const double HushTime = 75;

    /// <summary>Until then it lasts [s] (0: there was none yet).</summary>
    public double HushUntil { get; private set; }
    public bool Hushed => Time < HushUntil;

    public void Hush(double seconds = HushTime)
    {
        if (Time + seconds <= HushUntil) return;
        HushUntil = Time + seconds;
        foreach (Thing th in _things) th.Quiet(HushUntil);
        // (not everything at once when it is over)
        _knockDue = System.Math.Max(_knockDue, HushUntil + 4);
        _sendDue = System.Math.Max(_sendDue, HushUntil + 10);
        _doorDue = System.Math.Max(_doorDue, HushUntil + 15);
    }

    private void ResumeHush(double until)
    {
        HushUntil = until;
        foreach (Thing th in _things) th.QuietUntil = until;
    }
}
