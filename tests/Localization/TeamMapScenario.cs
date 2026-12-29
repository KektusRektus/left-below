using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Exploration;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Walkers;

namespace LeftBelow.Tests.Localization;

/// <summary>How well a team's one map fits the truth.</summary>
/// <param name="Far">Share of the points more than 10 cm from any surface.</param>
/// <param name="Lost">The largest position error of a unit at the end [m].</param>
public sealed record TeamMapResult(int Points, double Median, double P90, double Far, double[] Units, double Lost, double Seconds, string Turned = "")
{
    public override string ToString() => FormattableString.Invariant($"{Points,6} points, median {Median * 100,4:F1} cm, 90 % within {P90 * 100,4:F1} cm, {Far * 100,4:F1} % further than 10 cm = {Far * Points:F0}; units off by {string.Join(" / ", Units.Select(u => (u * 100).ToString("F0")))} cm {Turned} ({Seconds:F0} s)");
}

/// <summary>Several units wander about one bunker over the real radio, and the map they make is held against the truth
/// (which is used only to steer them clear of walls and to measure).</summary>
public static class TeamMapScenario
{
    public static readonly UnitKind[] Kinds = { UnitKind.Rover, UnitKind.Quadruped, UnitKind.Tracks, UnitKind.Hexapod };

    public static BaseStation Station(TeamUnit u, int aside = 1200)
    {
        Terrain t = u.Site.Level.Terrain;
        var b = new BaseStation(new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true, DetectMotion = true, LidarMatch = true }, new MapBounds(t.Origin, t.Size)) { AsideFrom = aside };
        ChassisParams c = ((WalkerRobot)u.Robot).Params.Chassis;
        b.Reach = 0.5 * MathUtil.Hypot(c.BodySize.X, c.BodySize.Y) + 0.12;
        b.Stands = c.RideHeight;
        b.Rolls = c is LeftBelow.Sim.Robots.Locomotion.RoverParams;
        return b;
    }

    /// <param name="turns">One unit drives at a time, 10 s each (a lone operator); else all at once.</param>
    public static TeamMapResult Run(int seed, int units, double seconds, Action<SiteMap, IReadOnlyList<BaseStation>> join, bool turns = false, Action<double, SiteMap>? during = null, UnitKind[]? kinds = null, bool follow = false, bool rough = false, bool fast = false, double jolt = 0, Action<string>? log = null, int aside = 1200, double relays = 0, bool marks = true, Action<double, Expedition>? each = null, bool fort = true, bool dear = true, Action<int, LeftBelow.Sim.Protocol.Packet, double>? heard = null, Pack? pack = null)
    {
        kinds ??= Kinds;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var x = new Expedition(PlaySetup.Default(seed) with { Works = false, Fort = fort, DearData = dear, Marks = marks, Hazards = HazardLevel.None, Pits = rough ? PitLevel.Few : PitLevel.None, Unit = kinds[0], Pack = pack ?? Pack.Empty, Mates = kinds.Skip(1).Take(units - 1).Select(k => new Crew(k, Pack.Empty)).ToArray() });
        World w = x.Team[0].Site.World;
        Terrain ter = x.Team[0].Site.Level.Terrain;
        var stations = new List<BaseStation>();
        foreach (TeamUnit u in x.Team)
        {
            BaseStation b = Station(u, aside);
            stations.Add(b);
            int which = stations.Count - 1;
            u.Link.Delivered = (p, t) => { b.Receive(p, t); heard?.Invoke(which, p, t); };
            u.Link.CorrectionSource = () => b.Correction;
        }
        var map = new SiteMap();
        join(map, stations);
        var rng = new Rng(900 + seed);
        // where each unit really was, to hold a packet against the time it was made, not the time it is looked at
        var truth = x.Team.Select(_ => new List<(double T, Vec3 P, double Yaw)>()).ToArray();
        (double T, Vec3 P, double Yaw) At(int i, double time)
        {
            int k = truth[i].FindIndex(q => q.T >= time);
            return truth[i][k < 0 ? truth[i].Count - 1 : k];
        }
        var trail = new List<Vec3>();
        int gone = 0;
        var worst = new double[units]; var worstRaw = new double[units]; var falls = new int[units];
        var way = x.Team.Select(_ => 0).ToArray();
        void Trace(string what)
        {
            if (log is null) return;
            log(FormattableString.Invariant($"{w.Time,5:F1} {what} ") + string.Join("  ", stations.Select((b, i) =>
            {
                if (b.LastFrame is not { } f) return "-";
                var q = At(i, f.Packet.Time);
                return FormattableString.Invariant($"[{(f.Position.X - q.P.X) * 100,4:F0} {(f.Position.Y - q.P.Y) * 100,4:F0} {(f.Position.Z - q.P.Z) * 100,3:F0} cm {Pose4.Wrap(f.Attitude.Yaw - q.Yaw) / MathUtil.Deg,4:F0} deg {(x.Team[i].Robot.Fallen ? "F" : " ")} fit {b.Fit ?? -1:F2} age {w.Time - f.Packet.Time:F1}]");
            })));
        }
        map.Fitted += (b, m) => Trace($"FIT unit {stations.ToList().IndexOf(b)} turn {m.Turn / MathUtil.Deg:F0}");
        double told = 0;
        Explorer? explorer = null;
        int returns = 0, given = 0;
        bool home = false;
        for (double t = 0; t < seconds; t += 0.2)
        {
            if (t >= told) { told += 4; if (t > 0) Trace("    "); }
            if (relays > 0 && (int)((t + 0.2) / relays) > (int)(t / relays)) foreach (TeamUnit u in x.Team) u.Link.DropRelay(u.Robot.Position);
            for (int i = 0; i < x.Team.Count; i++)
            {
                var r = (WalkerRobot)x.Team[i].Robot;
                if (r.Laser is { Busy: true }) continue; // (it stands and sweeps)
                if (turns && (int)(t / 10) % units != i) { r.Input.Velocity = default; r.Input.TurnRate = 0; continue; }
                if (r.Drive is Scout)
                {
                    // the drone looks round by itself, as in the game
                    TeamUnit u = x.Team[i];
                    TrailPilot pilot = r.Pilot!;
                    if (t < 1.5 || pilot.Steering || r.Fallen || home || w.Time - u.Link.LastAckTime > 0.5 || stations[i].LastFrame is not { } seen) continue;
                    LegOutcome last = pilot.Returns > returns ? LegOutcome.LostSignal : pilot.GivenUp > given ? LegOutcome.Blocked : LegOutcome.Done;
                    (returns, given) = (pilot.Returns, pilot.GivenUp);
                    explorer ??= new Explorer(map);
                    switch (explorer.Next(new Vec2(seen.Position.X, seen.Position.Y), last, u.Link.Rssi, u.Link.RelaysLeft, r.Battery.Soc))
                    {
                        case ExplorerStep.Fly: pilot.Take(explorer.Order!); break;
                        case ExplorerStep.DropRelay: u.Link.DropRelay(r.Position); break;
                        default: home = true; pilot.GoHome(); break;
                    }
                    continue;
                }
                double yaw = r.Attitude.Yaw;
                double pace = fast ? r.Params.Chassis.TopSpeed : 0.35, turn = fast ? r.Params.Chassis.TopTurn : 0.8;
                if (fast) r.Input.Gait = WalkerGait.Auto;
                // the first goes ahead for half the time, then the second along the same way
                if (follow)
                {
                    if (i == 0 && t < seconds / 2 && (trail.Count == 0 || (trail[^1] - r.Position).Length > 0.25)) trail.Add(r.Position);
                    if ((i == 0) != (t < seconds / 2)) { r.Input.Velocity = default; r.Input.TurnRate = 0; continue; }
                    if (i > 0)
                    {
                        while (gone < trail.Count - 4 && MathUtil.Hypot(trail[gone].X - r.Position.X, trail[gone].Y - r.Position.Y) < 0.3) gone++;
                        double to = Math.Atan2(trail[gone].Y - r.Position.Y, trail[gone].X - r.Position.X) - yaw;
                        to = Math.Atan2(Math.Sin(to), Math.Cos(to));
                        r.Input.Velocity = new Vec2(Math.Abs(to) < 0.5 && gone < trail.Count - 4 ? pace : 0, 0);
                        r.Input.TurnRate = MathUtil.Clamp(2 * to, -turn, turn);
                        continue;
                    }
                }
                double Free(double a)
                {
                    double d = 3;
                    foreach (double h in new[] { 0.06, 0.2 })
                        foreach (double side in new[] { -0.15, 0, 0.15 })
                        {
                            var o = new Vec3(r.Position.X - side * Math.Sin(yaw + a), r.Position.Y + side * Math.Cos(yaw + a), h);
                            if (ter.RayAll(o, new Vec3(Math.Cos(yaw + a), Math.Sin(yaw + a), 0), d, null) is { } hit) d = hit.T;
                        }
                    foreach (TeamUnit o in x.Team)
                    {
                        Vec3 to = o.Robot.Position - r.Position;
                        if (!ReferenceEquals(o.Robot, r) && Math.Abs(Math.Atan2(Math.Sin(Math.Atan2(to.Y, to.X) - yaw - a), Math.Cos(Math.Atan2(to.Y, to.X) - yaw - a))) < 0.6) d = Math.Min(d, to.Length - 0.2);
                    }
                    return d;
                }
                bool clear = Free(0) > 0.6;
                if (clear) way[i] = 0;
                else if (way[i] == 0) way[i] = Free(0.9) > Free(-0.9) ? 1 : -1;
                r.Input.Velocity = new Vec2(clear ? pace : 0, 0);
                r.Input.TurnRate = clear ? 0.25 * rng.NextGaussian() : turn * way[i];
            }
            // the last unit's own idea of where it is goes wrong, as in a bad tumble
            if (jolt != 0 && Math.Abs(t - (follow ? 0.6 : 0.4) * seconds) < 0.1)
            {
                var r = (WalkerRobot)x.Team[units - 1].Robot;
                r.Estimator.Reset(r.Estimator.Position + new Vec3(0.5, -0.4, 0), Quat.FromAxisAngle(Vec3.UnitZ, jolt) * r.Estimator.Attitude, r.Estimator.GyroBias);
            }
            for (int k = 0; k < 10; k++)
            {
                w.Run(0.02);
                for (int i = 0; i < units; i++) truth[i].Add((w.Time, x.Team[i].Robot.Position, x.Team[i].Robot.Attitude.Yaw));
            }
            during?.Invoke(t, map);
            each?.Invoke(t, x);
            for (int i = 0; i < units; i++)
            {
                if (stations[i].LastFrame is not { } f) continue;
                double Wrap(double a) => Math.Abs(Math.Atan2(Math.Sin(a), Math.Cos(a))) / MathUtil.Deg;
                IRobot b = x.Team[i].Robot;
                worst[i] = Math.Max(worst[i], Wrap(f.Attitude.Yaw - At(i, f.Packet.Time).Yaw));
                worstRaw[i] = Math.Max(worstRaw[i], Wrap(Matcher.Raw(f.Packet).Q.Yaw - At(i, f.Packet.Time).Yaw));
                if (b.Fallen) falls[i]++;
            }
        }
        map.Refresh();
        var far = new List<double>();
        for (int i = 0; i < map.Count; i++) far.Add(ToSurface(ter, new Vec3(map.Points[i * 3], map.Points[i * 3 + 1], map.Points[i * 3 + 2])));
        far.Sort();
        var off = new double[units];
        for (int i = 0; i < units; i++)
            off[i] = stations[i].LastFrame is { } f ? MathUtil.Hypot(f.Position.X - At(i, f.Packet.Time).P.X, f.Position.Y - At(i, f.Packet.Time).P.Y) : double.NaN;
        return new TeamMapResult(map.Count, far[far.Count / 2], far[far.Count * 9 / 10], far.Count(d => d > 0.10) / (double)far.Count, off, off.Max(), clock.Elapsed.TotalSeconds,
            $"yaw off at most {string.Join(" / ", worst.Select(v => v.ToString("F0")))}, own {string.Join(" / ", worstRaw.Select(v => v.ToString("F0")))} deg, fallen {string.Join(" / ", falls)}, refits {string.Join(" / ", stations.Select(b => b.Refits))}, end yaw {string.Join(" / ", stations.Select((b, i) => (Pose4.Wrap(b.LastFrame!.Value.Attitude.Yaw - At(i, b.LastFrame!.Value.Packet.Time).Yaw) / MathUtil.Deg).ToString("F0")))}");
    }

    internal static double ToSurface(Terrain t, Vec3 p)
    {
        bool Solid(Vec3 q) => q.Z <= t.Height(q.X, q.Y) || t.SolidAt(q);
        bool here = Solid(p);
        for (double r = 0.01; r < 0.5; r += 0.01)
            foreach (Vec3 d in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
                if (Solid(p + d * r) != here || Solid(p - d * r) != here) return r;
        return 0.5;
    }
}
