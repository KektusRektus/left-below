using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Editor;

/// <summary>The robot editor's model: expressions, solids, the timeline, and that what it builds really drives.</summary>
public class DesignTests
{
    private readonly ITestOutputHelper _out;
    public DesignTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData("12", 12)]
    [InlineData("2 cm + 5 mm", 25)]
    [InlineData("width / 2 - 8", 52)]
    [InlineData("-(rail + 3) * 2", -110)]
    [InlineData("1,5 in", 38.1)]
    [InlineData("10 - 4 - 3", 3)]
    public void Expressions_work_out(string s, double mm)
    {
        var ex = new Expressions(new DesignParameter[] { new("width", "120"), new("rail", "width / 2 - 8") });
        Assert.Equal(mm, ex.Evaluate(s), 9);
    }

    [Theory]
    [InlineData("", "missing")]
    [InlineData("2 +", "missing")]
    [InlineData("(2", "bracket")]
    [InlineData("nope", "nope")]
    [InlineData("a", "itself")]
    [InlineData("1 / 0", "zero")]
    [InlineData("2 $", "$")]
    public void Bad_expressions_say_why(string s, string word)
    {
        var ex = new Expressions(new DesignParameter[] { new("a", "b + 1"), new("b", "a") });
        Assert.False(ex.TryEvaluate(s, out _, out string e));
        Assert.Contains(word, e);
        Assert.Equal(4, ex.Evaluate("4")); // still usable after an error
    }

    private static RobotDesign Of(params Feature[] f) => new() { Timeline = f.Select((x, i) => x with { Id = i + 1, Name = x.Name.Length > 0 ? x.Name : $"S{i + 1}" }).ToArray() };
    private static double Plastic(double cubicMm) => cubicMm * 1e-9 * 500;

    [Fact]
    public void A_plate_with_a_hole_weighs_what_it_should()
    {
        BuiltRobot b = DesignBuilder.Build(Of(
            new ExtrudeFeature { Width = "100", Height = "60", Distance = "10" },
            new ExtrudeFeature { Profile = ProfileKind.Circle, U = "25", Width = "30", Offset = "-5", Distance = "30", Operation = BodyOperation.Cut }));
        double hole = Math.PI * 15 * 15 * 10, m = Plastic(60000 - hole);
        Assert.InRange(b.StructureMass / m, 0.99, 1.01);
        Assert.InRange(b.CentreOfMass.X * 1000, -25 * hole / (60000 - hole) - 0.3, -25 * hole / (60000 - hole) + 0.3);
        Assert.InRange(b.CentreOfMass.Z * 1000, 4.9, 5.1);
    }

    [Fact]
    public void Overlaps_count_once_and_a_cut_spares_what_comes_after_it()
    {
        var box = new ExtrudeFeature { Width = "40", Height = "40", Distance = "40" };
        double one = DesignBuilder.Build(Of(box)).StructureMass;
        Assert.InRange(DesignBuilder.Build(Of(box, box)).StructureMass / one, 0.999, 1.001);
        var cut = box with { Operation = BodyOperation.Cut };
        Assert.Equal(0, DesignBuilder.Build(Of(box, cut)).StructureMass, 9);
        Assert.InRange(DesignBuilder.Build(Of(box, cut, box)).StructureMass / one, 0.999, 1.001);
    }

    [Fact]
    public void Shells_polygons_mirrors_and_patterns()
    {
        double shell = DesignBuilder.Build(Of(new ExtrudeFeature { Width = "50", Height = "50", Distance = "50", Wall = "5" })).StructureMass;
        Assert.InRange(shell / Plastic(125000 - 64000), 0.97, 1.03);
        var tri = new ExtrudeFeature { Plane = SketchPlane.Side, Profile = ProfileKind.Polygon, Points = new double[] { 0, 0, 40, 0, 0, 30 }, Offset = "20", Distance = "10" };
        BuiltRobot b = DesignBuilder.Build(Of(tri, new MirrorFeature { Of = 1 }, new PatternFeature { Of = 1, Count = "3", StepZ = "50" }));
        Assert.Equal(4, b.Solids.Count);
        Assert.InRange(b.StructureMass / Plastic(4 * 600 * 10), 0.97, 1.03);
        Assert.InRange(b.Solids[0].From, 0.0199, 0.0201);
        Assert.InRange(b.Solids[1].To, -0.0201, -0.0199); // the other side
        BuiltRobot pair = DesignBuilder.Build(Of(tri, new MirrorFeature { Of = 1 }));
        Assert.InRange(pair.CentreOfMass.Y, -1e-6, 1e-6);
    }

    [Fact]
    public void Timeline_steps_can_be_skipped_moved_and_rolled_back()
    {
        RobotDesign d = Of(new ExtrudeFeature { Width = "40", Height = "40", Distance = "10" }, new MirrorFeature { Of = 1, Axis = MirrorAxis.FrontBack }, new ComponentFeature { Part = "cell_3000" });
        Assert.Single(DesignBuilder.Build(d, 1).Solids);
        Assert.Empty(DesignBuilder.Build(d.Replace(d.Timeline[0] with { Suppressed = true })).Solids);
        Assert.Same(d, d.Move(2, 0)); // a mirror cannot come before what it mirrors
        Assert.Equal(new[] { 3, 1, 2 }, d.Move(3, 0).Timeline.Select(f => f.Id));
        Assert.Equal(new[] { 3 }, d.Remove(1).Timeline.Select(f => f.Id));
        Assert.Equal(4, d.NextId);
        var h = new DesignHistory(d);
        h.Do(d.Remove(3));
        h.Undo();
        Assert.Same(d, h.Current);
        h.Redo();
        Assert.Equal(2, h.Current.Timeline.Count);
        Assert.False(h.CanRedo);
    }

    [Fact]
    public void A_design_survives_the_file()
    {
        foreach (RobotDesign d in DesignTemplates.All)
        {
            string s = DesignFile.Write(d);
            RobotDesign? r = DesignFile.Read(s, out string e);
            Assert.True(r is not null, e);
            Assert.Equal(s, DesignFile.Write(r!));
            Assert.Equal(DesignBuilder.Build(d).Mass, DesignBuilder.Build(r!).Mass);
        }
        Assert.Null(DesignFile.Read("{ nonsense", out string why));
        Assert.NotEmpty(why);
    }

    public static IEnumerable<object[]> Templates => DesignTemplates.All.Select(t => new object[] { t.Name });

    private bool Drives(WalkerParams p, string name, double share = 0.6)
    {
        var t = new Terrain(20, 0.05);
        t.BuildGrid();
        var w = new World(t);
        WalkerRobot u = w.AddWalker(p, new Rng(3), new Vec2(0, 0), 0);
        w.Run(1);
        u.Input.Velocity = new Vec2(p.Chassis.TopSpeed, 0);
        bool fell = false;
        for (int i = 0; i < 50; i++) { w.Run(0.1); fell |= u.Fallen; }
        _out.WriteLine($"> {name}: {u.Position.X:F2} of {5 * p.Chassis.TopSpeed:F2} m, side {u.Position.Y:F2}, fell {fell}");
        return !fell && u.Position.X > share * 5 * p.Chassis.TopSpeed && Math.Abs(u.Position.Y) < 0.35;
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void Every_template_is_ready_and_drives(string name)
    {
        BuiltRobot b = DesignBuilder.Build(DesignTemplates.All.First(t => t.Name == name));
        _out.WriteLine($"> {name}: {b.Mass:F3} kg (frame {b.FrameMass:F3}), load {b.Load * 1000:F0} of {b.Payload * 1000:F0} g, com {b.CentreOfMass.X * 1000:F1} {b.CentreOfMass.Y * 1000:F1} {b.CentreOfMass.Z * 1000:F1} mm, {b.Endurance:F0} min, tips {b.TipSide * 57.3:F0}/{b.TipForward * 57.3:F0}; {string.Join("; ", b.Problems.Select(p => p.Text))}");
        Assert.True(b.Ready, string.Join("; ", b.Problems.Select(p => p.Text)));
        Assert.True(Drives(b.Unit!, name));
        PlaySetup s = PlaySetup.Default(7) with { Unit = b.Kind!, Pack = Pack.Of("radar", "thermal", "autoloader", "flamer", "turret") };
        Assert.Same(b.Unit, s.Outfit); // no kit on top of it
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void The_smallest_and_the_biggest_still_drive(string name)
    {
        RobotDesign d = DesignTemplates.All.First(t => t.Name == name);
        var u = (UndercarriageFeature)d.Timeline[0];
        UndercarriageType type = UndercarriageType.Of(u.Kind);
        foreach (bool big in new[] { false, true })
        {
            string S(SizeRange r) => Expressions.Text((big ? r.High : r.Low) * 1000);
            // rotors as big as the frame lets them
            string size = u.Kind == UndercarriageKind.Rotors ? big ? "100" : "31" : S(type.Size);
            RobotDesign e = d.Replace(u with { Length = S(type.Length), Width = S(type.Width), Height = S(type.Height), Size = size });
            e = e with { Timeline = e.Timeline.Where(f => f is UndercarriageFeature || f is ComponentFeature { Part: PartCatalogue.Head } || f is ComponentFeature c && c.Part.StartsWith("cell")).ToArray() };
            if (u.Kind == UndercarriageKind.Rotors && !big) e = e.Replace(((ComponentFeature)e.Timeline[1]) with { Part = "cell_300", X = "-40" });
            var head = (ComponentFeature)e.Timeline.First(f => f is ComponentFeature { Part: PartCatalogue.Head });
            if (u.Kind != UndercarriageKind.Rotors) e = e.Replace(head with { X = S(type.Length) + " / 2 + 11" });
            BuiltRobot b = DesignBuilder.Build(e);
            string all = string.Join("; ", b.Problems.Select(p => p.Text));
            _out.WriteLine($"> {name} big {big}: {b.Mass:F3} kg, {all}");
            Assert.True(b.Ready, all);
            Assert.True(Drives(b.Unit!, name));
        }
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void The_test_track_tells_the_undercarriages_apart(string name)
    {
        BuiltRobot b = DesignBuilder.Build(DesignTemplates.All.First(t => t.Name == name));
        DesignTrial r = DesignTrial.Run(b.Unit!);
        _out.WriteLine($"> {name}: {r}");
        Assert.InRange(r.Speed, 0.6 * b.Chassis!.TopSpeed, 1.15 * b.Chassis.TopSpeed);
        Assert.InRange(r.Turn, 0.3 * b.Chassis.TopTurn, 1.2 * b.Chassis.TopTurn);
        Assert.False(r.Fell);
        Assert.Equal(name == "Midge", r.Step is null);
    }

    [Fact]
    public void What_is_wrong_is_said()
    {
        static string Problems(RobotDesign d) => string.Join("\n", DesignBuilder.Build(d).Problems.Select(p => p.Text));
        Assert.Contains("no undercarriage", Problems(new RobotDesign()));
        RobotDesign r = DesignTemplates.Rover;
        int Id(string part) => r.Timeline.OfType<ComponentFeature>().First(c => c.Part.StartsWith(part)).Id;
        Assert.Contains("no battery", Problems(r.Remove(Id("cell"))));
        Assert.Contains("no sensor head", Problems(r.Remove(Id(PartCatalogue.Head))));
        var head = (ComponentFeature)r.Find(Id(PartCatalogue.Head))!;
        Assert.Contains("looks into the unit", Problems(r.Replace(head with { X = "0" })));
        Assert.Contains("more than it carries", Problems(r.Insert(new ExtrudeFeature { Id = 90, Name = "Ingot", Width = "100", Height = "100", Offset = "40", Distance = "60", Material = StructureMaterial.Steel }, 99)));
        Assert.Contains("reaches the floor", Problems(r.Insert(new ExtrudeFeature { Id = 90, Name = "Skid", Width = "10", Height = "10", Distance = "-200", Material = StructureMaterial.Foam }, 99)));
        Assert.Contains("outside 180 to 400", Problems(r with { Parameters = r.Parameters.Select(p => p.Name == "length" ? p with { Expression = "900" } : p).ToArray() }));
        Assert.Contains("only one fits", Problems(r.Insert(new ComponentFeature { Id = 90, Name = "Gun 2", Part = PartCatalogue.Autoloader, Z = "60" }, 99)));
        RobotDesign h = DesignTemplates.Biped;
        Assert.Contains("off the middle", Problems(h.Insert(new ComponentFeature { Id = 90, Name = "Decoy", Part = PartCatalogue.Decoy, X = "150", Z = "0" }, 99)));
    }

    [Fact]
    public void Fittings_bump_into_things_and_the_walker_knows_it_got_wider()
    {
        RobotDesign d = DesignTemplates.Walker;
        RobotDesign wide = d.Insert(new ExtrudeFeature { Id = 90, Name = "Boom", Width = "20", Height = "300", Distance = "5", Offset = "height / 2", Material = StructureMaterial.Foam }, 99);
        double Reach(RobotDesign x, double hole)
        {
            // a wall across with a hole a little wider than the bare body
            var t = new Terrain(20, 0.05);
            t.AddBox(new Vec3(0.9, hole / 2 + 1.5, 0.5), new Vec3(0.2, 3, 1), Materials.Concrete, "wall");
            t.AddBox(new Vec3(0.9, -hole / 2 - 1.5, 0.5), new Vec3(0.2, 3, 1), Materials.Concrete, "wall");
            t.BuildGrid();
            var w = new World(t);
            BuiltRobot b = DesignBuilder.Build(x);
            Assert.True(b.Ready, string.Join("; ", b.Problems.Select(p => p.Text)));
            WalkerRobot u = w.AddWalker(b.Unit!, new Rng(3), new Vec2(0, 0), 0);
            w.Run(1);
            u.Input.Velocity = new Vec2(0.2, 0);
            w.Run(45);
            _out.WriteLine($"> hole {hole}: {u.Position.X:F2} m, {u.Drive.Status}");
            return u.Position.X;
        }
        Assert.True(Reach(d, 0.20) > 1.2);
        Assert.True(Reach(wide, 0.20) < 0.8);
    }

    [Fact]
    public void Instruments_measure_from_where_they_sit()
    {
        RobotDesign d = DesignTemplates.Rover;
        BuiltRobot b = DesignBuilder.Build(d);
        Assert.Equal(b.Unit!.Loadout.Instruments.Count, b.Unit.Loadout.Mounts.Count);
        int i = b.Unit.Loadout.Instruments.ToList().IndexOf(InstrumentKind.Sonar);
        Vec3 at = b.Unit.Loadout.Mounts[i] + b.CentreOfMass;
        Assert.InRange((at - new Vec3(0.138, 0.035, 0.010)).Length, 0, 1e-9);
    }
}
