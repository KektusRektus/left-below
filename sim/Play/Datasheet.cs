using System.Collections.Generic;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim.Play;

/// <summary>The few numbers of a part that decide whether to take it, straight from the parameters it works with.</summary>
public static class Datasheet
{
    /// <summary>One line, its entries set apart with a dot (empty: nothing to say).</summary>
    public static string Of(string id)
    {
        var l = new List<string>();
        void Say(string what) => l.Add(what);
        void Far(double m) => Say($"Range {m:0.#} m");
        void Heard(double m) => Say($"Heard {m:0} m away");
        switch (id)
        {
            case PartCatalogue.Camera: Say($"A picture every {new CameraParams().Period:0.#} s"); Say($"View {new CameraParams().HorizontalFov * 180 / System.Math.PI:0}°"); break;
            case PartCatalogue.Laser: Far(new LaserParams().MaxRange); break;
            case "sonar": Far(4); break;
            case "rangefinder": Far(40); break;
            case "wallradar": Say("Works to 0.9 m"); Say("Sees 125 cm into a wall"); break;
            case PartCatalogue.Sounder: Far(new SounderParams().Range); Heard(new SounderParams().HeardRange); Say($"Recharge {new SounderParams().Recharge:0.#} s"); break;
            case PartCatalogue.Strobe: Far(new Robots.HopperParams().StrobeRange); break;
            case PartCatalogue.Decoy: Say($"Calls for {World.DecoyTime:0} s"); Say($"Lures from {World.DecoyRange:0} m"); break;
            case PartCatalogue.Siren: Far(new SirenParams().Range); Heard(new SirenParams().HeardRange); break;
            case PartCatalogue.Mine: Far(World.ClaymoreRange); Say($"Live after {World.ClaymoreDelay:0} s"); break;
            case PartCatalogue.Launcher: Say($"{new LauncherParams().Rounds} grenades"); Say($"Splinters {new LauncherParams().SplinterRange:0.#} m"); Say($"Reload {new LauncherParams().Reload:0.#} s"); break;
            case PartCatalogue.Shotgun: Gun(new ShotgunParams()); break;
            case PartCatalogue.Autoloader: Gun(ShotgunParams.Autoloader); break;
            case PartCatalogue.Turret: Far(new TurretParams().Range); Say($"{new TurretParams().Rounds} rounds"); break;
            case PartCatalogue.Flamer: Far(new FlamerParams().Range); Say($"One burst, {new FlamerParams().Burn:0.#} s"); break;
            case PartCatalogue.Arm: Say($"Reach {new ArmParams().Reach:0.##} m"); Say($"Basket {new ArmParams().Basket:0.#} kg"); break;
            case PartCatalogue.Rig: Say($"Basket {ArmParams.Dismantling.Basket:0.#} kg"); Say("4 tools"); Say("Tracks, hexapod, heavy"); break;
            case PartCatalogue.Saw: Say($"Cuts {Work.WorkKinds.MostThick * 100:0} cm of concrete"); Heard(27); Say("Heavy unit only"); break;
            case PartCatalogue.Fibre: Say($"Length {new FibreParams().Length:0} m"); break;
            case PartCatalogue.Cable: Say($"Length {new CableParams().Length:0} m"); break;
            case PartCatalogue.Utility: Say($"Repairs {new UtilityParams().Repair * 100:0} %"); Say($"Charges {new UtilityParams().Charge * 100:0} %"); Say($"Takes {new UtilityParams().Time:0} s"); break;
        }
        if (PartCatalogue.Find(id) is { } p)
        {
            if (p.Power > 0) Say($"Draws {p.Power:0.##} W");
            Say(p.Mass < 1 ? $"Weighs {p.Mass * 1000:0} g" : $"Weighs {p.Mass:0.#} kg");
        }
        return string.Join(" · ", l);

        void Gun(ShotgunParams g)
        {
            Say(g.Shells == 1 ? "1 shell" : $"{g.Shells} shells");
            Far(g.Range);
            Heard(g.HeardRange);
        }
    }
}
