using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Sim;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Tools;

/// <summary>What an arm has in its basket: batteries and ammunition beside finds, put down, picked up and used.</summary>
public class BasketTests
{
    private readonly ITestOutputHelper _out;
    public BasketTests(ITestOutputHelper output) => _out = output;

    private static World Hall()
    {
        var t = new Terrain(12, 0.05);
        t.BuildGrid();
        return new World(t);
    }

    private static WalkerRobot Rover(World w, double x, Loadout l, ShotgunParams? gun = null, ulong seed = 3) =>
        w.AddWalker(new WalkerParams { Drive = RoverParams.Wheeled, Loadout = l, Shotgun = gun }, new Rng((int)seed), new Vec2(x, 0), 0);

    /// <summary>Uses its battery until so much is left.</summary>
    private static void Drain(IRobot r, double to)
    {
        double ah = r is WalkerRobot u ? u.Params.CapacityAh : ((Hopper)r).Params.CapacityAh;
        r.Battery.Draw(3.7, 3.7, (r.Battery.Soc - to) * ah * 3600);
        Assert.Equal(to, r.Battery.Soc, 6);
    }

    private static ArmOption On(World w, WalkerRobot u, int place, IRobot who) => w.UsesOf(u, place).Single(o => ReferenceEquals(o.Unit, who));

    [Fact]
    public void An_empty_battery_changes_places_with_the_one_in_the_basket()
    {
        World w = Hall();
        WalkerRobot u = Rover(w, 0, new Loadout { Arm = new(), Spares = new[] { "pack_m", "pack_s" } }), o = Rover(w, 0.55, new Loadout(), seed: 4);
        var h = w.AddHopper(new HopperParams(), new Rng(5), new Vec2(0.35, 0.3));
        w.Run(0.5);
        Assert.Equal(0.32, u.Carried, 6);
        Drain(u, 0.2);
        Drain(o, 0.1);
        Drain(h, 0.3);
        // the size decides who gets it: the medium one is for the rovers, the small one for the hopper
        Assert.Equal(new IRobot[] { u, o }, w.UsesOf(u, 0).Select(a => a.Unit!));
        Assert.Equal(new IRobot[] { h }, w.UsesOf(u, 1).Select(a => a.Unit!));
        _out.WriteLine("> " + w.Use(u, On(w, u, 0, o)));
        Assert.True(o.Battery.Soc < 0.11);
        w.Run(5);
        _out.WriteLine("> " + u.ArmReport);
        Assert.InRange(o.Battery.Soc, 0.98, 1);
        Assert.InRange(u.Spares[0].Left, 0.05, 0.1);
        Assert.Equal(0.32, u.Carried, 6); // the empty one is in the basket now
        Assert.Empty(w.UsesOf(u, 0));
    }

    [Fact]
    public void A_unit_with_a_flat_battery_wakes_up()
    {
        World w = Hall();
        WalkerRobot u = Rover(w, 0, new Loadout { Arm = new(), Spares = new[] { "pack_m" } }), o = Rover(w, 0.55, new Loadout(), seed: 4);
        w.Run(0.5);
        Drain(o, 0);
        w.Run(1);
        Assert.False(World.CanRun(o));
        w.Use(u, On(w, u, 0, o));
        w.Run(5);
        Assert.True(World.CanRun(o));
        Assert.Null(o.Limp);
        o.Input.Velocity = new Vec2(0.3, 0);
        double x = o.Position.X;
        w.Run(2);
        Assert.True(o.Position.X > x + 0.2);
    }

    [Fact]
    public void Ammunition_goes_into_the_weapon_it_is_for_as_much_as_it_takes()
    {
        World w = Hall();
        WalkerRobot u = Rover(w, 0, new Loadout { Arm = new(), Mines = 1, Spares = new[] { "spare_shells", "spare_mine", "spare_belt" } }, ShotgunParams.Autoloader);
        w.Run(0.5);
        Assert.Empty(w.UsesOf(u, 0)); // nothing is missing
        for (int i = 0; i < 3; i++) { Assert.NotNull(w.FireShotgun(u)); w.Run(2); }
        Assert.Equal(2, u.Gun!.Shells);
        Assert.True(w.SetClaymore(u));
        Assert.Equal(0, u.MinesLeft);
        w.Use(u, On(w, u, 0, u));
        w.Run(3);
        Assert.Equal(5, u.Gun.Shells);
        Assert.Equal(2, u.Spares[0].Left);
        w.Use(u, On(w, u, 1, u));
        w.Run(3);
        Assert.Equal(1, u.MinesLeft);
        Assert.Equal(new[] { "spare_shells", "spare_belt" }, u.Spares.Select(s => s.Kind.Id)); // what is used up is gone
        Assert.Empty(w.UsesOf(u, 1)); // no turret
    }

    [Fact]
    public void Things_are_put_down_and_picked_up_again_and_share_the_room()
    {
        World w = Hall();
        WalkerRobot u = Rover(w, 0, new Loadout { Arm = new ArmParams { Basket = 0.9 }, Spares = new[] { "pack_m", "pack_m" } });
        u.Basket.Add(SalvageKind.All[5]); // lens block, 0.25 kg
        w.Run(0.5);
        u.Spares[0].Left = 0.4;
        Assert.Contains("on the floor", w.Drop(u, 0));
        Assert.Contains("on the floor", w.Drop(u, 1)); // the find now
        Assert.Empty(u.Basket);
        Assert.Equal(2, w.PutDown.Count);
        Assert.True((w.PutDown[0].At - w.PutDown[1].At).Length > 0.1);
        List<ArmOption> there = w.ArmOptions(u);
        Assert.Equal(2, there.Count(o => o.Task == ArmTask.Take));
        // the lidar and the arm's camera see it, and wheels go over it
        Assert.True(((Terrain)w.Terrain).Prims.Count(p => p.Kind == "salvage" && p.Center.Z > 0) == 2);
        w.UseArm(u, there.First(o => o.What == "Battery M"));
        w.Run(3);
        Assert.Equal(0.4, u.Spares[1].Left);
        u.Basket.Add(SalvageKind.All[3]); // 0.55 kg: full
        Assert.Contains("basket full", w.UseArm(u, w.ArmOptions(u).First(o => o.Task == ArmTask.Take)));
        Assert.Contains("basket empty", w.Drop(u, 9));
    }

    /// <summary>In a run: to another floor, into a save, for the next run, and full again at the entry.</summary>
    [Fact]
    public void The_basket_goes_along_and_what_was_put_down_stays()
    {
        var setup = PlaySetup.Default(7) with { Floors = 2, Return = true, Unit = UnitKind.Tracks, Pack = Pack.Of("arm", "pack_l:2", "spare_shells", "shotgun"), Hazards = HazardLevel.None };
        var x = new Expedition(setup);
        TeamUnit u = x.Team[0];
        var r = (WalkerRobot)u.Robot;
        World w = u.Site.World;
        w.Run(0.5);
        Assert.Equal(new[] { "pack_l", "pack_l", "spare_shells" }, r.Spares.Select(s => s.Kind.Id));
        r.Spares[0].Left = 0.25;
        r.Spares[1].Left = 0.5;
        Assert.Contains("on the floor", w.Drop(r, 0));
        Dropped lies = w.PutDown[0];

        Expedition y = Expedition.Resume(RunState.Parse(x.Save().Write())!, UnitKind.All, out _)!;
        var r2 = (WalkerRobot)y.Team[0].Robot;
        Assert.Equal(new[] { ("pack_l", 0.5), ("spare_shells", 5) }, r2.Spares.Select(s => (s.Kind.Id, s.Left)));
        Dropped again = Assert.Single(y.Team[0].Site.World.PutDown);
        Assert.Equal((lies.At, 0.25), (again.At, again.Spare!.Left));

        // the next run finds it where it lies
        FloorState left = w.Keep(0);
        var z = new Expedition(setup with { Before = new PlaceState(0) { Floors = new[] { left } } });
        Assert.Equal(lies.At, Assert.Single(z.At(0).World.PutDown).At);
        // also once: a save out of that run has it in it too
        z = Expedition.Resume(RunState.Parse(z.Save().Write())!, UnitKind.All, out _)!;
        Assert.Equal(lies.At, Assert.Single(z.At(0).World.PutDown).At);
        Assert.Equal(1, z.At(0).Level.Terrain.Prims.Count(p => p.Kind == "salvage" && (p.Center - lies.At).Length < 0.01));

        // at the entry what it came with is there again
        Assert.Contains("restocked", x.Use(u));
        Assert.Equal(new[] { 1.0, 5, 1 }, r.Spares.Select(s => s.Left));
    }

    [Fact]
    public void A_pack_fills_the_basket_and_not_the_load()
    {
        Rack rover = UnitKind.Rover.RackOf(true);
        PackItem m = PackItem.Find("pack_m")!, l = PackItem.Find("pack_l")!;
        Assert.False(Pack.Empty.CanAdd(rover, m)); // no arm
        Pack p = Pack.Of("arm");
        double was = p.MassOn(rover);
        while (p.CanAdd(rover, l)) p = p.With(l, p.Count(l) + 1);
        Assert.Equal((4, was), (p.Count(l), p.MassOn(rover))); // 2.4 of 2.5 kg
        Assert.False(p.CanAdd(rover, m));
        Assert.True(p.CanAdd(rover with { Basket = PlaySetup.BasketWith(1) }, m));
        Assert.Equal(0, p.With(PackItem.Find("arm")!, 0).Count(l)); // without the arm they stay at home
        Assert.False(m.Fits(UnitKind.Hopper.RackOf(true)));
        // ammunition is there for the weapons one has
        var c = new Career { Techs = TechTree.Start.Concat(new[] { "arm", "ammo-1", "autoloader" }).ToList() };
        Assert.Equal(new[] { "relay", "arm", "autoloader", "spare_shells" }, PackItem.All.Where(c.Has).Select(i => i.Id));
    }
}
