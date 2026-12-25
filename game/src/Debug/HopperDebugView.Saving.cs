using System;
using System.Collections.Generic;
using Godot;
using LeftBelow.Sim;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Game.Debug;

/// <summary>Something put down, where the operator has it on the map (in the picture's axes).</summary>
public sealed record LaidMark(string Part, string Colour, float X, float Y, float Z, double Yaw);

/// <summary>What a unit's view has beside the unit and its base station.</summary>
public sealed record ViewState(int Unit, int Floor)
{
    public string Gait { get; init; } = "";
    public bool Raised { get; init; }
    public IReadOnlyList<LaidMark> Relays { get; init; } = Array.Empty<LaidMark>();
    public IReadOnlyList<LaidMark> Laid { get; init; } = Array.Empty<LaidMark>();
    /// <summary>Where the fibre lies, three numbers a point.</summary>
    public IReadOnlyList<float> Fibre { get; init; } = Array.Empty<float>();
}

public partial class HopperDebugView
{
    private static readonly Color RelayColour = new("#9ad8ff");
    private readonly List<LaidMark> _laid = new();

    public ViewState Save()
    {
        var relays = new List<LaidMark>();
        foreach (Node3D m in _relayMarkers) relays.Add(new LaidMark(PartCatalogue.Relay, RelayColour.ToHtml(), m.Position.X, m.Position.Y, m.Position.Z, m.Rotation.Y));
        var fibre = new List<float>();
        foreach (Vector3 v in _fibreTrail) fibre.AddRange(new[] { v.X, v.Y, v.Z });
        return new ViewState(Member.Index, Site.Floor) { Gait = _walkerGait.ToString(), Raised = _sitUp, Relays = relays, Laid = _laid, Fibre = fibre };
    }

    /// <summary>After the unit and its base station were taken up from a save.</summary>
    public void Restore(ViewState s)
    {
        if (Enum.TryParse(s.Gait, out WalkerGait gait)) _walkerGait = gait;
        _sitUp = s.Raised;
        for (int i = 0; i < _link.Relays.Count; i++)
        {
            // (where the operator had it; one that was not on the screen is where it stands)
            Vec3 at = _link.Relays[i];
            Node3D marker = i < s.Relays.Count ? OnMap(s.Relays[i]) : PartLook.OnMap(PartCatalogue.Relay, RelayColour, 0);
            if (i >= s.Relays.Count) marker.Position = SimConvert.ToGodot(new Vec2(at.X, at.Y), at.Z - 0.06);
            AddChild(marker);
            _relayMarkers.Add(marker);
            Node3D body = PartLook.Standing(PartCatalogue.Relay, new Vec3(at.X, at.Y, _world.Terrain.Height(at.X, at.Y)), i < s.Relays.Count ? s.Relays[i].Yaw : 0);
            AddChild(TrueLayer.Put(body));
            _relayBodies.Add(body);
        }
        foreach (LaidMark m in s.Laid) { AddChild(OnMap(m)); _laid.Add(m); }
        for (int i = 0; i + 2 < s.Fibre.Count; i += 3) _fibreTrail.Add(new Vector3(s.Fibre[i], s.Fibre[i + 1], s.Fibre[i + 2]));
        _fibreCut = _walker?.Fibre is { Whole: false };
        DrawFibre();
    }

    private static Node3D OnMap(LaidMark m)
    {
        Node3D marker = PartLook.OnMap(m.Part, Color.FromString(m.Colour, RelayColour), m.Yaw);
        marker.Position = new Vector3(m.X, m.Y, m.Z);
        return marker;
    }

    /// <summary>What lies about on this floor since before the save, in the true view.</summary>
    public void ShowLaid()
    {
        void Lay(string part, Vec3 at, double yaw, Func<bool>? gone)
        {
            Node3D body = PartLook.Standing(part, new Vec3(at.X, at.Y, _world.Terrain.Height(at.X, at.Y)), yaw);
            AddChild(TrueLayer.Put(body));
            _leftBodies.Add((body, gone));
        }
        foreach (Decoy d in _world.Decoys) Lay(PartCatalogue.Decoy, d.At, 0, null);
        foreach (Claymore c in _world.Claymores) Lay(PartCatalogue.Mine, c.At, Math.Atan2(c.Facing.Y, c.Facing.X), () => c.Spent);
        foreach (Charge c in _world.Charges) Lay(PartCatalogue.Charge, c.At, c.Yaw, () => c.Spent);
    }
}
