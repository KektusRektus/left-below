using Godot;
using LeftBelow.Base.Exploration;
using LeftBelow.Game.Terminal;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Locomotion;

namespace LeftBelow.Game.Debug;

/// <summary>What the unit does by itself: back along its track (N), looking for unknown places (I, the scout), and
/// riding on a big one (O).</summary>
public partial class HopperDebugView
{
    private Explorer? _explorer;
    private bool _goingHome;
    private int _returnsSeen, _givenUpSeen;
    private MeshInstance3D? _goalMark;

    /// <summary>The base station sends the scout from one edge of the map to the next.</summary>
    public bool Exploring => _explorer is not null;

    /// <summary>The operator's orders reach the unit.</summary>
    private bool Heard => _world.Time - _link.LastAckTime < 0.5 && _link.Rssi > TrailPilot.DeafRssi;

    /// <summary>N: back along its own track to where it started; again: it stops.</summary>
    public void GoHome()
    {
        if (_walker?.Pilot is not { } pilot) return;
        if (!Heard) { CommandReport = "Command lost, no link"; return; }
        StopExploring();
        StopNavigation();
        if (pilot.Steering) { pilot.Release(); CommandReport = "Return cancelled"; }
        else CommandReport = pilot.GoHome() ? "Returning on own track. Cancel: N" : "No track recorded";
    }

    /// <summary>I: the scout looks through the bunker by itself; again: it stops.</summary>
    public void Explore()
    {
        if (_walker is not { Drive: Scout, Pilot: { } pilot }) { CommandReport = "AUTO-EXPLORE is scout only"; return; }
        if (!Heard) { CommandReport = "Command lost, no link"; return; }
        if (Exploring)
        {
            StopExploring();
            pilot.Release();
            CommandReport = "AUTO-EXPLORE off. Hovering";
            return;
        }
        StopNavigation();
        pilot.Release();
        _explorer = new Explorer(_host.CloudOf(Site).Map);
        (_returnsSeen, _givenUpSeen, _goingHome) = (pilot.Returns, pilot.GivenUp, false);
        _sitUp = false;
        CommandReport = "AUTO-EXPLORE on. Cancel: I";
    }

    private void StopExploring()
    {
        _explorer = null;
        _goingHome = false;
        if (_goalMark is not null) _goalMark.Visible = false;
    }

    /// <summary>Gives the scout its next leg when it is done with the last one.</summary>
    private void StepExplorer()
    {
        if (_explorer is not { } x || _walker is not { Pilot: { } pilot } w) return;
        if (Member.Carrier is not null || !w.Armed) { StopExploring(); return; }
        if (pilot.Steering || w.Fallen || !Heard || Member.Ride is not null || _station.LastFrame is not { } f) return;
        if (_goingHome)
        {
            StopExploring();
            _sitUp = true;
            CommandReport = $"AUTO-EXPLORE done. {x.Looked} points visited, landed";
            return;
        }
        if (_walkerAirborneFor < 1.2) return; // up first, a look round, then the first leg
        LegOutcome last = pilot.Returns > _returnsSeen ? LegOutcome.LostSignal : pilot.GivenUp > _givenUpSeen ? LegOutcome.Blocked : LegOutcome.Done;
        (_returnsSeen, _givenUpSeen) = (pilot.Returns, pilot.GivenUp);
        switch (x.Next(new Vec2(f.Position.X, f.Position.Y), last, _link.Rssi, _link.RelaysLeft, w.Battery.Soc))
        {
            case ExplorerStep.Fly:
                pilot.Take(x.Order!);
                ShowGoal(x.Goal!.Value);
                CommandReport = $"AUTO-EXPLORE {x.Looked} points visited, {x.Edges} frontiers";
                break;
            case ExplorerStep.DropRelay:
                DropRelay();
                break;
            default:
                _goingHome = true;
                CommandReport = $"AUTO-EXPLORE ends, {x.Why}. Returning";
                if (_goalMark is not null) _goalMark.Visible = false;
                if (!pilot.GoHome()) _goingHome = false;
                break;
        }
    }

    private double _walkerAirborneFor;

    private void ShowGoal(Vec2 at)
    {
        if (_goalMark is null)
        {
            _goalMark = new MeshInstance3D
            {
                Name = "ExploreGoal",
                Mesh = new TorusMesh { InnerRadius = 0.13f, OuterRadius = 0.16f, Rings = 24, RingSegments = 4 },
                MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = TerminalStyle.Acc },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_goalMark);
        }
        _goalMark.Position = SimConvert.ToGodot(at, (_station.Map.FloorZ ?? 0) + 0.05);
        _goalMark.Visible = true;
    }

    /// <summary>O: a small unit onto a big one, or down again.</summary>
    public void Dock()
    {
        if (!_link.SendCommand()) { CommandReport = "Command lost, no link"; return; }
        CommandReport = _host.Dock(Member);
    }

    /// <summary>Just set down: a drone stays on the floor until it is told to fly.</summary>
    public void SetDown()
    {
        _sitUp = _walker?.Drive is Scout;
        StopExploring();
        StopNavigation();
    }

    public void StepAutonomy(double delta)
    {
        _walkerAirborneFor = _walker?.Airborne == true ? _walkerAirborneFor + delta : 0;
        StepExplorer();
        StepNavigator();
    }
}
