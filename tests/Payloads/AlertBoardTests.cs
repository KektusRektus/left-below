using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;
using Xunit;

namespace LeftBelow.Tests.Payloads;

/// <summary>The terminal's alarms: what comes on, what sounds, and when it keeps quiet.</summary>
public class AlertBoardTests
{
    private static readonly UnitReadings Fine = new(true, 0, 3, 0.9, 1, false, false);

    private static List<(double At, string Cue)> Run(AlertBoard b, UnitReadings r, double from, double to, InstrumentLog? log = null)
    {
        var heard = new List<(double, string)>();
        log ??= new InstrumentLog();
        for (int i = 0; from + i * 0.05 < to; i++) if (b.Update(from + i * 0.05, r, log) is { } cue) heard.Add((from + i * 0.05, cue));
        return heard;
    }

    [Fact]
    public void Nothing_wrong_is_silent()
    {
        var b = new AlertBoard();
        Assert.Empty(Run(b, Fine, 0, 30));
        Assert.Empty(b.Active);
    }

    [Fact]
    public void A_caution_sounds_once_and_a_critical_one_until_it_is_silenced()
    {
        var b = new AlertBoard();
        Assert.Equal(new[] { "alarm_battery" }, Run(b, Fine with { Battery = 0.2 }, 0, 40).Select(h => h.Cue));
        var worse = Run(b, Fine with { Battery = 0.08 }, 40, 61);
        Assert.All(worse, h => Assert.Equal("alarm_battery_critical", h.Cue));
        Assert.InRange(worse.Count, 4, 5);
        b.Silence();
        Assert.Empty(Run(b, Fine with { Battery = 0.08 }, 61, 90));
        Assert.Single(b.Active); // still on the screen
    }

    [Fact]
    public void Getting_worse_breaks_the_silence()
    {
        var b = new AlertBoard();
        Run(b, Fine with { Battery = 0.2 }, 0, 5);
        b.Silence();
        Assert.Equal("alarm_battery_critical", Run(b, Fine with { Battery = 0.05 }, 5, 6).Single().Cue);
    }

    [Fact]
    public void The_worst_goes_first_and_they_do_not_talk_over_each_other()
    {
        var b = new AlertBoard();
        var heard = Run(b, Fine with { Battery = 0.2, Fallen = true, Integrity = 0.2 }, 0, 4.5);
        Assert.Equal(new[] { "alarm_damage_critical", "alarm_fallen", "alarm_battery" }, heard.Select(h => h.Cue));
        for (int i = 1; i < heard.Count; i++) Assert.True(heard[i].At - heard[i - 1].At >= AlertBoard.Apart - 1e-9);
    }

    [Fact]
    public void A_reading_on_the_edge_does_not_chatter()
    {
        var b = new AlertBoard();
        int sounds = 0;
        for (int i = 0; i < 400; i++) if (b.Update(i * 0.1, Fine with { Battery = 0.25 + (i % 2 == 0 ? -0.005 : 0.005) }, new InstrumentLog()) is not null) sounds++;
        Assert.Equal(1, sounds);
    }

    [Fact]
    public void Without_a_link_the_unit_may_be_anything()
    {
        var b = new AlertBoard();
        Run(b, Fine, 0, 1);
        Run(b, Fine with { Linked = false, Fallen = true, Battery = 0.01 }, 1, 3); // nobody can know that
        Assert.Equal("link", Assert.Single(b.Active).Id);
        Run(b, Fine with { Fallen = true, Battery = 0.01 }, 3, 4);
        Assert.Equal(new[] { "battery", "stance" }, b.Active.Select(a => a.Id));
    }

    [Fact]
    public void A_hit_is_told_once_and_what_a_unit_lost_before_is_not_a_hit()
    {
        var b = new AlertBoard();
        b.Reset(0.7);
        Assert.Empty(Run(b, Fine with { Integrity = 0.7 }, 0, 5));
        Assert.Equal("alarm_damage", Run(b, Fine with { Integrity = 0.55 }, 5, 20).Single().Cue);
        Assert.Empty(b.Active);
        Assert.Equal("alarm_unit_lost", Run(b, Fine with { Integrity = 0, Linked = false }, 20, 60).Single().Cue);
    }

    [Fact]
    public void One_ghost_on_the_radar_is_no_contact_but_two_looks_are()
    {
        var b = new AlertBoard();
        var station = new BaseStation(new BaseStationParams(), LeftBelow.Base.Mapping.MapBounds.Bunker);
        InstrumentLog log = station.Instruments;
        void Look(double t, params RadarTarget[] seen) => station.Receive(new InstrumentPacket
        {
            Time = t, Sequence = 0, EstimatedPosition = default, EstimatedAttitude = Quat.Identity, AppliedCorrection = null, Radar = seen,
        }, t);
        Look(0, new RadarTarget(5, 0, 0.3));
        Assert.Empty(Run(b, Fine, 0, 3, log));
        Look(3, new RadarTarget(5, 0, 0.3));
        Run(b, Fine, 3, 3.5, log);
        Look(3.5, new RadarTarget(4.5, 0, 0.3));
        Assert.Equal("alarm_contact", Run(b, Fine, 3.5, 4, log).Single().Cue);
        Look(4, new RadarTarget(2, 0, 0.3));
        Assert.Equal("alarm_contact_close", Run(b, Fine, 4, 7, log).Single().Cue);
        Run(b, Fine, 7, 9, log);
        Assert.Empty(b.Active);
    }
}
