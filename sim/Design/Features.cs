using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace LeftBelow.Sim.Design;

public enum UndercarriageKind { Wheels, Tracks, Quadruped, Hexapod, Biped, Rotors, Heavy }
/// <summary>Where a sketch lies: seen from above, from the front (nose) or from the left side.</summary>
public enum SketchPlane { Top, Front, Side }
public enum ProfileKind { Rectangle, Circle, Polygon }
public enum BodyOperation { Join, Cut }
public enum StructureMaterial { PrintedPlastic, Carbon, Aluminium, Steel, Foam }
/// <summary>Mirror across the middle of the unit: left to right, or front to back.</summary>
public enum MirrorAxis { LeftRight, FrontBack }

/// <summary>One step of the timeline. Dimensions are expressions in millimetres (degrees for angles); a step refers to an
/// earlier one by its <see cref="Id"/>.</summary>
[JsonDerivedType(typeof(UndercarriageFeature), "undercarriage")]
[JsonDerivedType(typeof(ExtrudeFeature), "extrude")]
[JsonDerivedType(typeof(ComponentFeature), "component")]
[JsonDerivedType(typeof(MirrorFeature), "mirror")]
[JsonDerivedType(typeof(PatternFeature), "pattern")]
public abstract record Feature
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    /// <summary>Skipped, but kept in the timeline.</summary>
    public bool Suppressed { get; init; }
}

/// <summary>What the unit moves on, with its frame. The body's middle is the origin of the design.</summary>
public sealed record UndercarriageFeature : Feature
{
    public UndercarriageKind Kind { get; init; }
    public string Length { get; init; } = "260";
    public string Width { get; init; } = "150";
    public string Height { get; init; } = "70";
    /// <summary>Wheel diameter, ground clearance of tracks, standing height of legs, rotor diameter.</summary>
    public string Size { get; init; } = "120";
}

/// <summary>A sketched profile pushed out along its plane's normal: a body, or a cut out of the bodies before it.</summary>
public sealed record ExtrudeFeature : Feature
{
    public SketchPlane Plane { get; init; }
    /// <summary>Plane's distance from the origin along its normal (up, forward, left).</summary>
    public string Offset { get; init; } = "0";
    public ProfileKind Profile { get; init; }
    /// <summary>Middle of the profile on the plane. Top: forward, left. Front: left, up. Side: forward, up.</summary>
    public string U { get; init; } = "0";
    public string V { get; init; } = "0";
    /// <summary>Rectangle: both sides and the corner radius. Circle: <see cref="Width"/> is the diameter.</summary>
    public string Width { get; init; } = "40";
    public string Height { get; init; } = "20";
    public string Corner { get; init; } = "0";
    /// <summary>Polygon: its corners relative to the middle [mm], u then v.</summary>
    public IReadOnlyList<double> Points { get; init; } = Array.Empty<double>();
    /// <summary>How far; negative goes the other way.</summary>
    public string Distance { get; init; } = "10";
    /// <summary>Hollow with walls this thick; 0: solid.</summary>
    public string Wall { get; init; } = "0";
    public BodyOperation Operation { get; init; }
    public StructureMaterial Material { get; init; }
}

/// <summary>A part from the catalogue, its middle at (X forward, Y left, Z up) from the origin.</summary>
public sealed record ComponentFeature : Feature
{
    /// <summary><see cref="CataloguePart.Id"/>.</summary>
    public string Part { get; init; } = "";
    public string X { get; init; } = "0";
    public string Y { get; init; } = "0";
    public string Z { get; init; } = "0";
    /// <summary>Sensor head: looks this far down [deg].</summary>
    public string Tilt { get; init; } = "15";
}

/// <summary>An earlier step again, mirrored.</summary>
public sealed record MirrorFeature : Feature
{
    public int Of { get; init; }
    public MirrorAxis Axis { get; init; }
}

/// <summary>An earlier step again and again in a row.</summary>
public sealed record PatternFeature : Feature
{
    public int Of { get; init; }
    /// <summary>How many altogether.</summary>
    public string Count { get; init; } = "2";
    public string StepX { get; init; } = "0";
    public string StepY { get; init; } = "0";
    public string StepZ { get; init; } = "0";
}

/// <summary>A robot as the editor keeps it: its parameters and the steps that build it, in order.</summary>
public sealed record RobotDesign
{
    public string Name { get; init; } = "Unit";
    public IReadOnlyList<DesignParameter> Parameters { get; init; } = Array.Empty<DesignParameter>();
    public IReadOnlyList<Feature> Timeline { get; init; } = Array.Empty<Feature>();

    public int NextId
    {
        get
        {
            int id = 0;
            foreach (Feature f in Timeline) id = Math.Max(id, f.Id);
            return id + 1;
        }
    }

    public Feature? Find(int id)
    {
        foreach (Feature f in Timeline) if (f.Id == id) return f;
        return null;
    }

    /// <summary>Puts a step in at <paramref name="at"/> (the timeline's marker).</summary>
    public RobotDesign Insert(Feature f, int at)
    {
        var t = new List<Feature>(Timeline);
        t.Insert(Math.Clamp(at, 0, t.Count), f);
        return this with { Timeline = t };
    }

    public RobotDesign Replace(Feature f)
    {
        var t = new List<Feature>(Timeline);
        for (int i = 0; i < t.Count; i++) if (t[i].Id == f.Id) t[i] = f;
        return this with { Timeline = t };
    }

    /// <summary>Without that step and the mirrors and patterns made of it.</summary>
    public RobotDesign Remove(int id)
    {
        var gone = new HashSet<int> { id };
        var t = new List<Feature>();
        foreach (Feature f in Timeline)
        {
            int of = f switch { MirrorFeature m => m.Of, PatternFeature p => p.Of, _ => -1 };
            if (gone.Contains(f.Id) || gone.Contains(of)) gone.Add(f.Id);
            else t.Add(f);
        }
        return this with { Timeline = t };
    }

    /// <summary>Moves a step to <paramref name="to"/>, never before what it is made of or behind what is made of it.</summary>
    public RobotDesign Move(int id, int to)
    {
        var t = new List<Feature>(Timeline);
        int at = t.FindIndex(f => f.Id == id);
        if (at < 0) return this;
        Feature f = t[at];
        t.RemoveAt(at);
        t.Insert(Math.Clamp(to, 0, t.Count), f);
        for (int i = 0; i < t.Count; i++)
        {
            int of = t[i] switch { MirrorFeature m => m.Of, PatternFeature p => p.Of, _ => -1 };
            if (of >= 0 && t.FindIndex(x => x.Id == of) >= i) return this;
        }
        return this with { Timeline = t };
    }
}
