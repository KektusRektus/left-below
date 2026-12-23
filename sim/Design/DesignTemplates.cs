using System.Collections.Generic;

namespace Saltopto.Sim.Design;

/// <summary>Designs to start from: one ready unit on every undercarriage.</summary>
public static class DesignTemplates
{
    public static readonly RobotDesign Rover = Make("Courier", UndercarriageKind.Wheels, "260", "150", "70", "120", true, "cell_5000", 1,
        Part("microphone", "0", "length / 4", "0", "height / 2 + 10"), Part("sonar", "Sonar", "length / 2 + 8", "35", "10"),
        Part(PartCatalogue.Shotgun, "Shotgun", "length / 2 - 80", "-width / 2 + 20", "height / 2 + 11"));

    public static readonly RobotDesign Tracks = Make("Breacher", UndercarriageKind.Tracks, "300", "140", "75", "30", true, "cell_5000", 2,
        Part(PartCatalogue.Autoloader, "Autoloader", "20", "-width / 2 + 25", "height / 2 + 23"), Part("radar", "Radar", "length / 2 + 8", "35", "10"),
        Part(PartCatalogue.Mine, "Mine", "-length / 2 + 40", "20", "height / 2 + 25"));

    public static readonly RobotDesign Walker = Make("Strider", UndercarriageKind.Quadruped, "300", "160", "80", "180", true, "cell_3000", 1,
        Part("microphone", "Microphone", "-20", "30", "height / 2 + 10"), Part(PartCatalogue.Decoy, "Decoy", "-length / 2 + 60", "0", "height / 2 + 15"));

    public static readonly RobotDesign Heavy = Make("Percheron", UndercarriageKind.Heavy, "480", "256", "128", "288", true, "cell_5000", 4,
        Part(PartCatalogue.SalvageArm, "Salvage arm", "length / 2 - 70", "-50", "height / 2 + 35"), Part(PartCatalogue.Turret, "Turret", "-90", "0", "height / 2 + 45"),
        Part(PartCatalogue.Sounder, "Sounder", "20", "80", "height / 2 + 15"), Part("microphone", "Microphone", "-20", "70", "height / 2 + 10"));

    public static readonly RobotDesign Hexapod = Make("Beetle", UndercarriageKind.Hexapod, "360", "150", "75", "130", true, "cell_5000", 2,
        Part(PartCatalogue.Turret, "Turret", "-20", "0", "height / 2 + 45"), Part("geiger", "Geiger", "length / 2 - 20", "50", "height / 2 + 10"));

    public static readonly RobotDesign Biped = Make("Heron", UndercarriageKind.Biped, "140", "130", "130", "300", false, "cell_1500", 1,
        Part("microphone", "Microphone", "0", "0", "height / 2 + 10"));

    public static readonly RobotDesign Rotors = new()
    {
        Name = "Midge",
        Parameters = new DesignParameter[] { new("span", "110", "duct to duct") },
        Timeline = new Feature[]
        {
            new UndercarriageFeature { Id = 1, Name = "Undercarriage", Kind = UndercarriageKind.Rotors, Length = "span", Width = "span", Height = "35", Size = "40" },
            new ComponentFeature { Id = 2, Name = "Battery", Part = "cell_600", X = "-32", Z = "-8" },
            new ComponentFeature { Id = 3, Name = "Sensor head", Part = PartCatalogue.Head, X = "22", Z = "4" },
        },
    };

    public static readonly IReadOnlyList<RobotDesign> All = new[] { Rover, Tracks, Walker, Heavy, Hexapod, Biped, Rotors };

    private static ComponentFeature Part(string part, string name, string x, string y, string z) =>
        new() { Part = part, Name = name == "0" ? PartCatalogue.Find(part)!.Name : name, X = x, Y = y, Z = z };

    private static RobotDesign Make(string name, UndercarriageKind kind, string length, string width, string height, string size, bool lidar, string cell, int cells, params ComponentFeature[] more)
    {
        var t = new List<Feature>
        {
            new UndercarriageFeature { Name = "Undercarriage", Kind = kind, Length = "length", Width = "width", Height = "height", Size = size },
            new ComponentFeature { Name = "Battery", Part = cell, X = cells > 1 ? "-20" : "-length / 2 + 50", Y = cells > 1 ? "-15" : "0", Z = "-10" },
        };
        if (cells > 1) t.Add(new PatternFeature { Name = "Battery row", Of = 2, Count = cells.ToString(System.Globalization.CultureInfo.InvariantCulture), StepY = "30" });
        t.Add(new ComponentFeature { Name = "Sensor head", Part = PartCatalogue.Head, X = "length / 2 + 11", Z = "10" });
        if (lidar)
        {
            t.Add(new ExtrudeFeature { Name = "Lidar mast", Plane = SketchPlane.Top, Profile = ProfileKind.Circle, Offset = "height / 2", U = "length / 2 - 50", Width = "24", Distance = "mast", Wall = "2" });
            t.Add(new ComponentFeature { Name = "Lidar", Part = PartCatalogue.Lidar, X = "length / 2 - 50", Z = "height / 2 + mast + 30" });
        }
        t.AddRange(more);
        for (int i = 0; i < t.Count; i++) t[i] = t[i] with { Id = i + 1 };
        var ps = new List<DesignParameter> { new("length", length, "body"), new("width", width, "body"), new("height", height, "body") };
        if (lidar) ps.Add(new("mast", "40", "lidar over the deck"));
        return new RobotDesign { Name = name, Parameters = ps, Timeline = t };
    }
}
