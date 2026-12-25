using System;
using System.Linq;
using System.Threading.Tasks;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Walkers;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Localization;

/// <summary>A unit that something hits keeps its height on the map (Patrik: a spider's blow put the walker a metre under the floor).</summary>
public class BlowTests
{
    private readonly ITestOutputHelper _out;
    public BlowTests(ITestOutputHelper output) => _out = output;

    /// <summary>Blows of the given speeds [m/s], 15 s apart. Height errors on the map before the next one, and how often the floor
    /// put it right.</summary>
    private static (double Worst, int Regained) Hit(int seed, UnitKind kind, params double[] blows)
    {
        var rng = new Rng(70 + seed);
        SiteMap map = null!;
        int k = 0;
        double worst = 0;
        TeamMapScenario.Run(seed, 1, 15 * (blows.Length + 1), (m, st) => { map = m; foreach (BaseStation b in st) m.Join(b); }, kinds: new[] { kind },
            each: (t, x) =>
            {
                if (t < 15 * (k + 1) - 0.3) return;
                var r = (WalkerRobot)x.Team[0].Robot;
                if (!r.Fallen && map.Stations[0].LastFrame is { } f)
                    worst = Math.Max(worst, Math.Abs(f.Position.Z - f.Packet.EstimatedPosition.Z + r.Estimator.Position.Z - r.Position.Z));
                if (k < blows.Length)
                {
                    double a = 2 * Math.PI * rng.NextDouble(), v = blows[k];
                    r.Kick(new Vec3(v * Math.Cos(a), v * Math.Sin(a), 0.4 * v), new Vec3(3 * v * (rng.NextDouble() - 0.5), 3 * v * (rng.NextDouble() - 0.5), v));
                }
                k++;
            });
        return (worst, map.Stations[0].HeightsRegained);
    }

    [Fact]
    public void Blows_of_creatures_leave_the_height_alone()
    {
        UnitKind[] kinds = { UnitKind.Quadruped, UnitKind.Biped, UnitKind.Rover };
        var r = new (double Worst, int Regained)[6];
        Parallel.For(0, r.Length, i => r[i] = Hit(1 + i / 3, kinds[i % 3], 1.3, 2.4, 1.3));
        for (int i = 0; i < r.Length; i++) _out.WriteLine($"> {kinds[i % 3].Name} seed {1 + i / 3}: {100 * r[i].Worst:F0} cm");
        foreach (var x in r) Assert.True(x.Worst < 0.2, $"{100 * x.Worst:F0} cm off");
    }

    /// <summary>Whatever threw the unit's own height off by a metre: standing, it is put back on the floor its map had there.</summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(-1.0)]
    public void The_floor_of_the_map_puts_a_lost_height_right(double lift)
    {
        UnitKind[] kinds = { UnitKind.Quadruped, UnitKind.Biped };
        var r = new (double Off, int Regained)[4];
        Parallel.For(0, r.Length, i =>
        {
            SiteMap map = null!;
            bool thrown = false;
            TeamMapScenario.Run(1 + i / 2, 1, 25, (m, st) => { map = m; foreach (BaseStation b in st) m.Join(b); }, kinds: new[] { kinds[i % 2] },
                each: (t, x) =>
                {
                    var u = (WalkerRobot)x.Team[0].Robot;
                    if (!thrown && t > 15) { thrown = true; u.Estimator.Reset(u.Estimator.Position + new Vec3(0, 0, lift), u.Estimator.Attitude, u.Estimator.GyroBias); }
                    if (map.Stations[0].LastFrame is { } f) r[i].Off = f.Position.Z - f.Packet.EstimatedPosition.Z + u.Estimator.Position.Z - u.Position.Z;
                });
            r[i].Regained = map.Stations[0].HeightsRegained;
        });
        for (int i = 0; i < r.Length; i++) _out.WriteLine($"> {kinds[i % 2].Name} seed {1 + i / 2}, {lift:+0;-0} m: {100 * r[i].Off:F0} cm at the end, put right {r[i].Regained} times");
        foreach (var x in r)
        {
            Assert.InRange(x.Off, -0.15, 0.15);
            Assert.True(x.Regained > 0);
        }
    }

    /// <summary>A rover is hit, slides sideways with its wheels standing still, and is hit harder. Its own reckoning follows the slide (the
    /// wheels are not believed), it says how unsure it is, and after the harder blow the base looks for it all around.</summary>
    [Fact]
    public void A_rover_that_slides_knows_it_and_is_found_again()
    {
        var r = new (double Slid, double Reckoned, double Unsure, double Off, int Searches, double Reckoned2, bool Looks)[12];
        int[] seeds = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
        Parallel.For(0, r.Length, i =>
        {
            var rng = new Rng(70 + seeds[i]);
            SiteMap map = null!;
            int k = 0;
            double hit = 0;
            (Vec3 P, double Yaw, Vec3 True, double TrueYaw, double Wander) from = default;
            TeamMapScenario.Run(seeds[i], 1, 40, (m, st) => { map = m; foreach (BaseStation b in st) m.Join(b); }, kinds: new[] { UnitKind.Rover },
                each: (t, x) =>
                {
                    var u = (WalkerRobot)x.Team[0].Robot;
                    var (p, q) = Matcher.Raw(u.Estimator.Position, u.Estimator.Attitude, u.AppliedCorrection);
                    if (k > 0 && Math.Abs(t - hit - 3) < 0.1)
                    {
                        double turn = from.TrueYaw - from.Yaw, c = Math.Cos(turn), s = Math.Sin(turn);
                        Vec3 d = p - from.P, w = u.Position - from.True;
                        double off = MathUtil.Hypot(c * d.X - s * d.Y - w.X, s * d.X + c * d.Y - w.Y);
                        if (k == 1) (r[i].Slid, r[i].Reckoned) = (MathUtil.Hypot(w.X, w.Y), off);
                        else (r[i].Unsure, r[i].Reckoned2) = (u.Estimator.Wander - from.Wander, off);
                    }
                    if (map.Stations[0].LastFrame is { } f)
                    {
                        Vec3 e = f.Position - f.Packet.EstimatedPosition + u.Estimator.Position - u.Position;
                        r[i].Off = MathUtil.Hypot(e.X, e.Y);
                    }
                    if (k < 2 && t >= 12 + 13 * k - 0.1)
                    {
                        (from, hit) = ((p, q.Yaw, u.Position, u.Attitude.Yaw, u.Estimator.Wander), t);
                        double a = 2 * Math.PI * rng.NextDouble(), v = k++ == 0 ? 2.4 : 4;
                        u.Kick(new Vec3(v * Math.Cos(a), v * Math.Sin(a), 0.4 * v), new Vec3(3 * v * (rng.NextDouble() - 0.5), 3 * v * (rng.NextDouble() - 0.5), v));
                    }
                });
            (r[i].Searches, r[i].Looks) = (map.Stations[0].Searches, map.Stations[0].Seeking);
        });
        int found = 0;
        for (int i = 0; i < r.Length; i++)
        {
            var x = r[i];
            found += x.Searches;
            _out.WriteLine($"> seed {seeds[i]}: went {100 * x.Slid:F0} cm, reckoned {100 * x.Reckoned:F0} cm off; after the blast {100 * x.Reckoned2:F0} cm off and unsure by {100 * x.Unsure:F0} cm, found {x.Searches} times, {100 * x.Off:F0} cm off at the end");
        }
        foreach (var x in r)
        {
            Assert.True(x.Reckoned < 0.2, $"reckoned {100 * x.Reckoned:F0} cm off");
            // (how far the harder blow throws it is chance: against a wall it hardly moves and has no reason to doubt)
            Assert.True(x.Reckoned2 < 2 * x.Unsure + 0.05, $"{100 * x.Reckoned2:F0} cm off and sure to {100 * x.Unsure:F0} cm");
            Assert.True(x.Off < 0.15 || (x.Looks && x.Off < 0.4), $"{100 * x.Off:F0} cm off");
        }
        Assert.True(r.Count(x => x.Off < 0.15) >= r.Length - 1, "more than one is still looking for its place");
        Assert.True(found >= 5, $"found {found} times");
    }
}
