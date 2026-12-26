using System;
using Godot;
using LeftBelow.Base.Exploration;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Game.Debug;

/// <summary>Where the unit was sent (right click), or after whom (F): the base station finds the way on the map and sends the
/// unit from corner to corner.</summary>
public partial class HopperDebugView
{
    private Navigator? _nav;
    private HopperDebugView? _leader;
    private int _navGaveUp, _navReturns;
    private readonly ImmediateMesh _routeMesh = new();

    /// <summary>The unit this one goes after (null: nobody).</summary>
    public HopperDebugView? Leader => _nav is { State: NavState.Following } ? _leader : null;
    /// <summary>How often it got to where it was sent.</summary>
    public int RoutesDone { get; private set; }
    /// <summary>On its way to where it was sent.</summary>
    public bool Going => _nav is { State: NavState.Going };
    /// <summary>What the navigation is at, for the telemetry.</summary>
    public string NavLine => _nav is not { } n ? "idle" : n.State switch
    {
        NavState.Going when _station.LastFrame is { } f => $"route, {n.Left(new Vec2(f.Position.X, f.Position.Y)):F1} m",
        NavState.Following => $"follows {Leader?.Member.Kind.Code}",
        NavState.Arrived => "arrived",
        NavState.Blocked => "no way through",
        _ => "idle",
    };

    private Navigator Fresh()
    {
        _spinUntil = _world.Time; // (a turn it was told before)
        StopExploring();
        if (Autopilot.Busy(_unit)) Autopilot.Stop(_unit);
        if (_walker?.Pilot is { State: PilotState.Home } home) home.Release();
        _navGaveUp = _walker?.Pilot?.GivenUp ?? 0;
        _navReturns = _walker?.Pilot?.Returns ?? _hopper?.Recovery?.Retraces ?? 0;
        _sitUp = false; // (a drone takes off)
        // one that sees its way only ahead looks where it goes
        if (_walker?.Lidar is null && _unit.Tilt != 0) TiltTo(0);
        return _nav = new Navigator(_host.CloudOf(Site).Map, Autopilot.FootprintOf(_unit));
    }

    /// <summary>Null: it takes orders now.</summary>
    private string? Deaf() => !Heard ? "Command lost, no link" : _unit.Limp is not null ? "Unit is folded. Stand up: R" : _unit.Fallen ? "Unit is down" : !Autopilot.Can(_unit) ? "Not available on this chassis" : null;

    /// <summary>Sends the unit there; it finds its way round what is on the map.</summary>
    public void SendTo(Vec2 goal)
    {
        if (Deaf() is { } why) { CommandReport = why; return; }
        if (NoGoZone.Any(_host.CloudOf(Site).Map.Zones, goal)) { CommandReport = "That place is in a no-go zone"; return; }
        Fresh().Go(goal);
        _leader = null;
        CommandReport = "Route set. Any movement key: manual";
    }

    /// <summary>Sends the unit after another one.</summary>
    public void FollowUnit(HopperDebugView other)
    {
        if (ReferenceEquals(other, this)) return;
        for (HopperDebugView? v = other; v is not null; v = v.Leader)
            if (ReferenceEquals(v, this)) { CommandReport = $"{other.Member.Kind.Code} follows this unit"; return; }
        if (!ReferenceEquals(other.Site, Site) || !other.Afoot) { CommandReport = "Not on this level"; return; }
        if (Deaf() is { } why) { CommandReport = why; return; }
        int behind = 0;
        foreach (HopperDebugView v in _host.On(Site)) if (ReferenceEquals(v.Leader, other)) behind++;
        Fresh().Follow();
        _nav!.Keep = Navigator.Gap + behind * Navigator.More;
        _leader = other;
        CommandReport = $"Follows {other.Member.Kind.Code}. Any movement key: manual";
    }

    /// <summary>F: everybody on this level comes after this unit; again: they stay where they are.</summary>
    public void CallTeam()
    {
        int with = 0, able = 0;
        string? why = null;
        foreach (HopperDebugView v in _host.On(Site))
        {
            if (ReferenceEquals(v, this) || !v.Afoot) continue;
            able++;
            if (ReferenceEquals(v.Leader, this)) with++;
        }
        if (able == 0) { CommandReport = "No other unit on this level"; return; }
        if (with > 0)
        {
            foreach (HopperDebugView v in _host.On(Site)) if (ReferenceEquals(v.Leader, this)) v.StopNavigation();
            CommandReport = "Team holds position";
            return;
        }
        // (the one that leads follows nobody)
        if (_nav?.Active == true) StopNavigation();
        foreach (HopperDebugView v in _host.On(Site))
        {
            if (ReferenceEquals(v, this) || !v.Afoot) continue;
            v.FollowUnit(this);
            if (ReferenceEquals(v.Leader, this)) { with++; v.CommandReport = null; }
            else (why, v.CommandReport) = ($"{v.Member.Kind.Code}: {v.CommandReport}", null);
        }
        CommandReport = why ?? $"{with} following. Stop: F";
    }

    /// <summary>One of the others comes after this unit, or stops if it already does.</summary>
    public void Call(HopperDebugView mate)
    {
        if (ReferenceEquals(mate.Leader, this)) { mate.StopNavigation(); CommandReport = $"{mate.Member.Kind.Code} holds position"; return; }
        if (ReferenceEquals(Leader, mate)) StopNavigation();
        mate.FollowUnit(this);
        (CommandReport, mate.CommandReport) = (ReferenceEquals(mate.Leader, this) ? $"{mate.Member.Kind.Code} follows" : $"{mate.Member.Kind.Code}: {mate.CommandReport}", null);
    }

    /// <summary>It stays where it is.</summary>
    public void StopNavigation()
    {
        if (_nav is not { Active: true } n) return;
        n.Stop();
        _leader = null;
        Autopilot.Stop(_unit);
    }

    /// <summary>The operator's hands are on the keys: the unit is theirs again.</summary>
    private void TakeOver()
    {
        if (_nav is not { Active: true }) return;
        StopNavigation();
        CommandReport = "Manual control";
    }

    private void StepNavigator()
    {
        if (_nav is not { Active: true } n) return;
        if (_unit.Limp is not null || _unit.Fallen || Member.Carrier is not null) { StopNavigation(); CommandReport = "Route cancelled"; return; }
        if (Member.Ride is not null || _station.LastFrame is not { } f) return;
        int returns = _walker?.Pilot?.Returns ?? _hopper?.Recovery?.Retraces ?? 0;
        if (returns != _navReturns)
        {
            // (sent there again it would lose the radio again)
            _navReturns = returns;
            if (n.State == NavState.Going) { n.Stop(); CommandReport = "Route cancelled, signal lost. Returning to coverage"; return; }
        }
        bool stuck = Autopilot.Stuck(_unit, ref _navGaveUp);
        if (Autopilot.Astray(_unit) || !Heard || _hopper?.Laser is { Busy: true } || _world.Time < _spinUntil) return;
        Vec2? ahead = _leader is { Afoot: true } l && l._station.LastFrame is { } lead ? new Vec2(lead.Position.X, lead.Position.Y) : null;
        if (n.State == NavState.Following && ahead is null) n.Keep = 0.1; // (to where the other one left: the lift)
        if (n.Step(_world.Time, new Vec2(f.Position.X, f.Position.Y), f.Attitude.Yaw, Autopilot.Busy(_unit), stuck, ahead) is { } order) Autopilot.Send(_unit, order, _world.Time);
        if (n.State == NavState.Arrived) { CommandReport = "Arrived"; RoutesDone++; }
        else if (n.State == NavState.Blocked)
        {
            // (it may be on its way still, to a place that has been closed)
            Autopilot.Stop(_unit);
            CommandReport = _host.CloudOf(Site).Map.Zones.Length > 0 ? "No way through on the map, or only through a no-go zone" : "No way through on the map";
        }
    }

    /// <summary>The way ahead as a dashed line, and a ring where it ends.</summary>
    private void UpdateTarget()
    {
        _routeMesh.ClearSurfaces();
        bool shown = _nav is { State: not NavState.Idle } && Afoot;
        _targetMarker.Visible = shown && _nav!.Goal is not null;
        if (!shown) return;
        double floor = _station.Map.FloorZ ?? 0;
        if (_nav!.Goal is { } t)
        {
            _targetMarker.Position = SimConvert.ToGodot(t, floor + 0.01);
            // workspace colours of the terminal (docs/UI.md): selection, edit, error
            _targetMaterial.AlbedoColor = _nav.State switch { NavState.Going => new Color("#3fc6ff"), NavState.Arrived => new Color("#ffd400"), _ => new Color("#ff5823") };
        }
        if (!_nav.Active || _nav.Way.Count == 0 || _station.LastFrame is not { } f) return;
        _routeMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        Vector3 at = SimConvert.ToGodot(new Vec2(f.Position.X, f.Position.Y), floor + 0.03);
        foreach (Vec2 p in _nav.Way)
        {
            Vector3 to = SimConvert.ToGodot(p, floor + 0.03);
            int dashes = Math.Max(1, (int)(at.DistanceTo(to) / 0.16f));
            for (int k = 0; k < dashes; k++)
            {
                _routeMesh.SurfaceAddVertex(at.Lerp(to, (float)k / dashes));
                _routeMesh.SurfaceAddVertex(at.Lerp(to, (k + 0.6f) / dashes));
            }
            at = to;
        }
        _routeMesh.SurfaceEnd();
    }

    /// <summary>Right click: on another unit, go after it; anywhere else, go there.</summary>
    private void PickTarget(Vector2 mouse)
    {
        foreach (HopperDebugView v in _host.On(Site))
            if (!ReferenceEquals(v, this) && v.Afoot && v.MapRobot is { } r && !_camera.IsPositionBehind(r.GlobalPosition) && _camera.UnprojectPosition(r.GlobalPosition).DistanceTo(mouse) < 26) { FollowUnit(v); return; }
        Vec3 from = SimConvert.ToSim(_camera.ProjectRayOrigin(mouse));
        Vec3 dir = SimConvert.ToSim(_camera.ProjectRayNormal(mouse)).Normalized();
        // on the base station's map: the unit's estimate lives in the map's frame, so a target picked there is where the operator meant.
        // Where there is nothing on it yet, the floor as it would go on
        Vec3? p = PickOnMap(from, dir);
        double floor = _station.Map.FloorZ ?? 0;
        if (p is null && dir.Z < -0.02 && (floor - from.Z) / dir.Z is > 0 and < 60 and var t) p = from + dir * t;
        if (p is Vec3 q) SendTo(new Vec2(q.X, q.Y));
    }
}
