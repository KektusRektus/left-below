using System;
using System.Collections.Generic;
using System.Linq;
using LeftBelow.Base;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim;
using LeftBelow.Sim.Firmware;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Missions;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;
using Xunit;
using Xunit.Abstractions;

namespace LeftBelow.Tests.Localization;

/// <summary>The job as Patrik plays it: without a lidar to the cabinet, sweep it with the line laser, back to the way in. What was
/// mapped and scanned has to be there still.</summary>
public class CabinetTripTests(ITestOutputHelper o)
{
    internal sealed record Look(double Time, double Area, int Points, double Off, double Turn, double High, string Doing);
    internal sealed record Trip(string Name, List<Look> Looks, double Right, bool Fell, string Note, double Median, double P90, double Far)
    {
        public Look Last => Looks[^1];
        public required BaseStation Station { get; init; }
        public int MostPoints => Looks.Max(l => l.Points);
        /// <summary>The points the sweep would have on the cabinet if the unit had known exactly where it was. (Swept from a little beside, some
        /// of the wall behind counts as cabinet until the map is put right, so the most there ever was says nothing.)</summary>
        public required int TruePoints { get; init; }
        /// <summary>So often a part of the record was moved to where it seemed to fit better.</summary>
        public required int Moves { get; init; }
        /// <summary>The most the area fell back from what it had been [share].</summary>
        public double AreaLost { get { double most = 0, lost = 0; foreach (Look l in Looks) { most = Math.Max(most, l.Area); if (most > 5) lost = Math.Max(lost, 1 - l.Area / most); } return lost; } }
    }

    /// <summary>The way one walks between two places, in the middle of the passages, a point every so many metres.</summary>
    private static List<Vec2> Way(BunkerLevel level, Vec2 from, Vec2 to, double spacing)
    {
        int n = level.OpenN;
        double g = level.OpenCell, z = level.Terrain.Origin;
        bool[] walk = level.Walk();
        int Cell(Vec2 p) => (int)Math.Floor((p.Y - z) / g) * n + (int)Math.Floor((p.X - z) / g);
        Vec2 Centre(int k) => new(z + (k % n + 0.5) * g, z + (k / n + 0.5) * g);
        bool Free(int i, int j) => i >= 0 && j >= 0 && i < n && j < n && walk[j * n + i];
        int Clear(int k)
        {
            int r = 0;
            while (r < 3 && Enumerable.Range(-r - 1, 2 * r + 3).All(a => Enumerable.Range(-r - 1, 2 * r + 3).All(b => Free(k % n + a, k / n + b)))) r++;
            return r;
        }
        var cost = new double[n * n];
        Array.Fill(cost, double.MaxValue);
        var prev = new int[n * n];
        var pq = new PriorityQueue<int, double>();
        int start = Cell(level.NearestWalked(from)), end = Cell(level.NearestWalked(to));
        cost[start] = 0;
        pq.Enqueue(start, 0);
        while (pq.TryDequeue(out int k, out double c))
        {
            if (c > cost[k]) continue;
            foreach (var (a, b) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                if (!Free(k % n + a, k / n + b)) continue;
                int kk = k + a + b * n;
                double nc = c + g * (1 + 4.0 / (1 + Clear(kk)));
                if (nc < cost[kk]) { cost[kk] = nc; prev[kk] = k; pq.Enqueue(kk, nc); }
            }
        }
        var path = new List<Vec2>();
        if (cost[end] == double.MaxValue) return path;
        for (int k = end; k != start; k = prev[k]) path.Add(Centre(k));
        path.Reverse();
        var few = new List<Vec2>();
        double since = 0;
        Vec2 last = from;
        foreach (Vec2 p in path) { since += (p - last).Length; last = p; if (since >= spacing) { few.Add(p); since = 0; } }
        if (few.Count == 0 || (few[^1] - to).Length > 0.1) few.Add(to);
        return few;
    }

    /// <param name="sweepHome">The way in is swept before and after too.</param>
    /// <param name="relays">A relay is dropped every so many metres on the way there (0: none).</param>
    internal static Trip Go(string unit, int seed, double spacing = 1.2, bool spinHome = true, double relays = 5, Func<BaseStationParams, BaseStationParams>? with = null, Action<LeftBelow.Sim.Protocol.Packet, Vec3, Quat, Terrain>? heard = null, bool sweepHome = false, bool stay = false)
    {
        UnitKind kind = UnitKind.All.Single(k => k.Name == unit);
        var x = new Expedition(PlaySetup.Default(seed) with
        {
            Difficulty = Difficulty.Empty, Unrest = false, Hazards = HazardLevel.None, Pits = PitLevel.None, DearData = false, Doors = 0, Return = true,
            Unit = kind, Pack = kind.Walker ? Pack.Of("camera", "laser", "-lidar") : Pack.Empty,
        });
        TeamUnit u = x.Team[0];
        Site site = u.Site;
        World w = site.World;
        BunkerLevel l = site.Level;
        Terrain t = l.Terrain;
        var game = new BaseStationParams { DisplayEveryBatches = 1, StanceFloor = true, SpinScan = true, PoseGraph = true, DetectMotion = true, LidarMatch = true };
        var b = new BaseStation(with?.Invoke(game) ?? game, new MapBounds(t.Origin, t.Size));
        if (u.Robot is WalkerRobot k) (b.Reach, b.Stands, b.Rolls) = (0.5 * MathUtil.Hypot(k.Params.Chassis.BodySize.X, k.Params.Chassis.BodySize.Y) + 0.12, k.Params.Chassis.RideHeight, k.Params.Chassis is LeftBelow.Sim.Robots.Locomotion.RoverParams);
        else (b.Reach, b.Stands) = (0.1, 0.1);
        // where each frame was really taken from: the map as it ought to be
        var right = new Mapper(new MapBounds(t.Origin, t.Size), 0.05);
        var swept = new LaserMap(b.Laser.Resolution);
        var poses = new List<(double Time, Vec3 P, Quat Q)>();
        u.Link.Ideal = true;
        u.Link.Delivered = (p, time) =>
        {
            b.Receive(p, time);
            if (p is not (LeftBelow.Sim.Protocol.TofPacket or LeftBelow.Sim.Protocol.LaserPacket)) return;
            var at = poses[^1];
            for (int i = poses.Count - 1; i >= 0 && poses[i].Time >= p.Time - 1e-9; i--) at = poses[i];
            heard?.Invoke(p, at.P, at.Q, t);
            if (p is LeftBelow.Sim.Protocol.TofPacket f) right.Insert(f, at.P, at.Q);
            if (p is LeftBelow.Sim.Protocol.LaserPacket s) foreach (Vec3 v in LaserMap.Triangulate(s, at.P, at.Q)) swept.Add(v);
        };
        u.Link.CorrectionSource = () => b.Correction;
        var map = new SiteMap();
        map.Join(b);
        int moves = 0;
        map.Fitted += (_, _) => moves++;
        var hopper = u.Robot as Hopper;
        var walker = u.Robot as WalkerRobot;
        if (walker is not null) walker.Input.SitUp = false;
        var looks = new List<Look>();
        Aabb c = site.Mission.Cabinet;
        var margin = new Vec3(Mission.LaserMargin, Mission.LaserMargin, Mission.LaserMargin);
        string doing = "start";
        double due = 0;
        Quat Believed() => hopper?.Firmware.Estimator.Attitude ?? walker!.Estimator.Attitude;
        Vec3 Where() => hopper?.Firmware.Estimator.Position ?? walker!.Estimator.Position;
        void Run(double seconds)
        {
            for (double end = w.Time + seconds; w.Time < end - 1e-9;)
            {
                poses.Add((w.Time, u.Robot.Position, u.Robot.Attitude));
                w.Run(0.005);
                if (w.Time < due) continue;
                due = w.Time + 1;
                Vec3 e = Where() - u.Robot.Position;
                looks.Add(new Look(w.Time, map.FloorArea(), b.Laser.CountIn(new Vec3(c.X0, c.Y0, c.Z0) - margin, new Vec3(c.X1, c.Y1, c.Z1) + margin),
                    MathUtil.Hypot(e.X, e.Y), Math.IEEERemainder(Believed().Yaw - u.Robot.Attitude.Yaw, Math.Tau) / MathUtil.Deg, e.Z, doing));
            }
        }
        bool Down() => u.Robot.Fallen;
        void Turn(double angle, double rate)
        {
            double done = 0, was = Believed().Yaw, from = w.Time;
            while (Math.Abs(done) < Math.Abs(angle) && w.Time - from < 40 && !Down())
            {
                double r = Math.Sign(angle) * Math.Min(rate, 0.15 + 2 * (Math.Abs(angle) - Math.Abs(done)));
                if (hopper is not null) hopper.Input.YawRate = r; else walker!.Input.TurnRate = r;
                Run(0.05);
                done += Math.IEEERemainder(Believed().Yaw - was, Math.Tau);
                was = Believed().Yaw;
            }
            if (hopper is not null) hopper.Input.YawRate = 0; else walker!.Input.TurnRate = 0;
            Run(1);
        }
        void Face(Vec2 at)
        {
            Vec3 p = u.Robot.Position;
            Turn(Math.IEEERemainder(Math.Atan2(at.Y - p.Y, at.X - p.X) - u.Robot.Attitude.Yaw, Math.Tau), 0.8);
        }
        // the operator steers by what they see round the unit, so it keeps to the passages however far off it believes to be
        void Drive(Vec2 to)
        {
            double from = w.Time;
            if (hopper is not null)
            {
                double turned = Believed().Yaw - hopper.Attitude.Yaw, cs = Math.Cos(turned), sn = Math.Sin(turned);
                double tx = to.X - hopper.Position.X, ty = to.Y - hopper.Position.Y;
                hopper.Assist.GoTo(new Vec2(Where().X + cs * tx - sn * ty, Where().Y + sn * tx + cs * ty), w.Time);
                while (hopper.Assist.State == GoToState.Going && w.Time - from < 25 && !Down()) Run(0.05);
                if (hopper.Assist.State == GoToState.Going) hopper.Assist.Cancel();
                Run(0.6);
                return;
            }
            double least = double.MaxValue, nearer = from;
            while (w.Time - from < 25 && !Down())
            {
                Vec3 p = u.Robot.Position;
                double dx = to.X - p.X, dy = to.Y - p.Y, far = MathUtil.Hypot(dx, dy);
                if (far < 0.12) break;
                if (far < least - 0.05) (least, nearer) = (far, w.Time);
                if (w.Time - nearer > 5)
                {
                    // it is caught on something: back a little, and round it by the next place
                    walker!.Input.TurnRate = 0;
                    walker.Input.Velocity = new Vec2(-0.2, 0);
                    Run(1.2);
                    break;
                }
                double off = Math.IEEERemainder(Math.Atan2(dy, dx) - u.Robot.Attitude.Yaw, Math.Tau);
                walker!.Input.TurnRate = MathUtil.Clamp(2 * off, -0.9, 0.9);
                walker.Input.Velocity = new Vec2(Math.Abs(off) < 0.5 ? 0.25 : 0, 0);
                Run(0.05);
            }
            walker!.Input.TurnRate = 0;
            walker.Input.Velocity = default;
        }
        void Sweep()
        {
            if ((hopper is not null ? w.StartLaser(hopper) : w.StartLaser(walker!)) is null) return;
            LaserLine laser = (hopper?.Laser ?? walker!.Laser)!;
            for (double from = w.Time; laser.Busy && w.Time - from < 70 && !Down();) Run(0.1);
            Run(0.5);
        }
        Run(1.5);
        Turn(2 * Math.PI, 1.5);
        if (sweepHome) Sweep();
        var mid = new Vec2((c.X0 + c.X1) / 2, (c.Y0 + c.Y1) / 2);
        // a place to stand a good half metre before it, where one can walk to
        Vec2 stand = default;
        double best = double.MaxValue;
        bool[] walk = l.Walk();
        for (int i = 0; i < 24; i++)
        {
            var p = new Vec2(mid.X + 0.95 * Math.Cos(i * Math.Tau / 24), mid.Y + 0.95 * Math.Sin(i * Math.Tau / 24));
            if ((l.NearestWalked(p) - p).Length > 0.2) continue;
            var eye = new Vec3(p.X, p.Y, c.Z0 + 0.25);
            Vec3 to = new Vec3(mid.X, mid.Y, eye.Z) - eye;
            if (t.RayAll(eye, to * (1 / to.Length), to.Length - 0.45, null) is not null) continue; // (from the next room it is not seen)
            List<Vec2> try_ = Way(l, l.Spawn, p, 0.5);
            if (try_.Count > 0 && try_.Count < best) (best, stand) = (try_.Count, p);
        }
        List<Vec2> way = stay ? new List<Vec2>() : Way(l, l.Spawn, stand, spacing);
        doing = "there";
        Vec3 dropped = u.Robot.Position;
        if (relays > 0) u.Link.DropRelay(dropped);
        foreach (Vec2 p in way)
        {
            if (Down()) break;
            Drive(p);
            if (relays > 0 && (u.Robot.Position - dropped).Length > relays && u.Link.DropRelay(u.Robot.Position)) dropped = u.Robot.Position;
        }
        if (!stay) Face(mid);
        doing = "sweep";
        if (!Down()) Sweep();
        doing = "back";
        way.Reverse();
        foreach (Vec2 p in way.Skip(1).Append(l.Spawn)) if (!Down() && !stay) Drive(p);
        Run(1);
        doing = "home";
        if (spinHome && !Down()) Turn(2 * Math.PI, 1.5);
        if (sweepHome && !Down()) Sweep();
        Run(3);
        double far = 0;
        for (int i = 1; i < way.Count; i++) far += (way[i] - way[i - 1]).Length;
        double[] errs = Enumerable.Range(0, b.Map.Count).Where(b.Map.Occupied).Select(i => TeamMapScenario.ToSurface(t, b.Map.Position(i))).OrderBy(e => e).ToArray();
        double[] drawn = Enumerable.Range(0, b.Laser.Count).Where(i => i % 7 == 0).Select(i => TeamMapScenario.ToSurface(t, b.Laser[i])).OrderBy(e => e).DefaultIfEmpty(0).ToArray();
        return new Trip($"{unit} {seed}", looks, right.FloorArea(), Down(),
            $"{far:F0} m, {b.Matcher.Loops} loops of {b.Matcher.LoopTries}, spins {b.AnchorScans}, solves {b.Matcher.GraphSolves}, aside {b.MadeAside}, {b.LaserFramesReceived} laser frames ({b.SweepsLaid} laid, {b.Tied} tied), {b.RangesSeen} ranges, {b.Fixes} fixes, relays {u.Link.Relays.Count}, drawn {drawn[drawn.Length / 2] * 100:F1}/{drawn[(int)(0.9 * drawn.Length)] * 100:F0} cm", errs[errs.Length / 2], errs[(int)(0.9 * errs.Length)], errs.Count(e => e > 0.1) / (double)errs.Length) { Station = b, Moves = moves, TruePoints = swept.CountIn(new Vec3(c.X0, c.Y0, c.Z0) - margin, new Vec3(c.X1, c.Y1, c.Z1) + margin) };
    }

    internal static string Say(Trip r)
    {
        var s = new System.Text.StringBuilder($"> {r.Name}: {r.Note}{(r.Fell ? ", FELL" : "")}; area at most {r.Looks.Max(l => l.Area):F0}, last {r.Last.Area:F0}, right {r.Right:F0} m², fell back by {100 * r.AreaLost:F0} %; cabinet at most {r.MostPoints}, last {r.Last.Points}, right {r.TruePoints}; map {r.Median * 100:F0}/{r.P90 * 100:F0} cm, {r.Far * 100:F0} % far; off");
        foreach (var g in r.Looks.GroupBy(l => l.Doing)) s.Append($" {g.Key} {g.Last().Off * 100:F0} cm {g.Last().Turn:F1}° z {g.Last().High * 100:F0}");
        return s.ToString();
    }

    /// <summary>How far from what they hit the points of one look lie: from where the unit really was, and from where its own reckoning
    /// puts it a third of a second after a look it is held to (what one batch cannot mend).</summary>
    [Fact]
    public void Spread()
    {
        if (Environment.GetEnvironmentVariable("LEFTBELOW_TRIPS") is null) return;
        var jobs = new List<(string U, int S)>();
        foreach (string u in new[] { "Hopper", "Rover", "Tracks", "Walker" }) foreach (int s in new[] { 7, 12, 21 }) jobs.Add((u, s));
        var rows = jobs.AsParallel().AsOrdered().WithDegreeOfParallelism(12).Select(j =>
        {
            var l = new List<(string Key, double Sensor, double Drift, double Turn)>();
            var past = new Queue<(double T, Vec3 P, Quat Q, Vec3 Tp, Quat Tq)>();
            Go(j.U, j.S, heard: (p, tp, tq, t) =>
            {
                (Vec3 e, Quat q, string state, List<Vec3> pts) = p switch
                {
                    LeftBelow.Sim.Protocol.LaserPacket a => (a.EstimatedPosition, a.EstimatedAttitude, "laser", LaserMap.Triangulate(a, tp, tq).Where((_, i) => i % 40 == 0).ToList()),
                    LeftBelow.Sim.Protocol.TofPacket f => (f.EstimatedPosition, f.EstimatedAttitude, $"{(j.U == "Hopper" ? f.StanceFoot is null ? "flight" : "stance" : "ground")} gyro {(f.GyroRate < 0.1 ? "0-0.1" : f.GyroRate < 0.5 ? "0.1-0.5" : f.GyroRate < 1.2 ? "0.5-1.2" : f.GyroRate < 2.5 ? "1.2-2.5" : "2.5+")}",
                        Mapper.FramePoints(f, tp, tq).Where((x, i) => i % 3 == 0 && x.Range < 2.5).Select(x => x.Point).ToList()),
                    _ => default,
                };
                if (pts.Count == 0) return;
                pts.Sort((x, y) => x.X.CompareTo(y.X));
                double[] d = pts.Select(x => TeamMapScenario.ToSurface(t, x)).OrderBy(x => x).ToArray();
                while (past.Count > 0 && p.Time - past.Peek().T > 0.45) past.Dequeue();
                double drift = double.NaN, turn = double.NaN;
                if (past.Count > 0 && p.Time - past.Peek().T > 0.3)
                {
                    var o0 = past.Peek();
                    double was = o0.Q.Yaw - o0.Tq.Yaw, cs = Math.Cos(was), sn = Math.Sin(was);
                    Vec3 de = e - o0.P, dt = tp - o0.Tp;
                    drift = MathUtil.Hypot(de.X - (cs * dt.X - sn * dt.Y), de.Y - (sn * dt.X + cs * dt.Y));
                    turn = Math.Abs(Math.IEEERemainder(q.Yaw - tq.Yaw - was, Math.Tau)) / MathUtil.Deg;
                }
                past.Enqueue((p.Time, e, q, tp, tq));
                l.Add(($"{(j.U == "Hopper" ? "Hopper" : "ground units")} {state}", d[d.Length / 2], drift, turn));
            });
            return l;
        }).SelectMany(x => x).GroupBy(x => x.Key).OrderBy(g => g.Key);
        double Mid(IEnumerable<double> v, double at = 0.5) { double[] a = v.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToArray(); return a.Length == 0 ? double.NaN : a[(int)(at * (a.Length - 1))]; }
        foreach (var g in rows)
            o.WriteLine($"> {g.Key,-36} {g.Count(),6} looks: points {1000 * Mid(g.Select(x => x.Sensor)),5:F1} mm (90 %: {1000 * Mid(g.Select(x => x.Sensor), 0.9):F0}), reckoning in 0.35 s {1000 * Mid(g.Select(x => x.Drift)):F1} mm (90 %: {1000 * Mid(g.Select(x => x.Drift), 0.9):F0}), {Mid(g.Select(x => x.Turn)):F2} deg (90 %: {Mid(g.Select(x => x.Turn), 0.9):F2})");
    }

    /// <summary>One trip second by second (LEFTBELOW_TRIP="Hopper 33").</summary>
    [Fact]
    public void One()
    {
        if (Environment.GetEnvironmentVariable("LEFTBELOW_TRIP") is not { Length: > 0 } asked) return;
        string[] n = asked.Split(' ');
        Trip r = Go(n[0], int.Parse(n[1]), with: p => p with { Weigh = true, LaserMatch = n.Contains("laser"), Ranging = !n.Contains("near") });
        o.WriteLine(Say(r));
        foreach (Look l in r.Looks) o.WriteLine($"> {l.Time:F0} {l.Doing} area {l.Area:F1} points {l.Points} off {l.Off * 100:F0} cm {l.Turn:F1} z {l.High * 100:F0}");
    }

    /// <summary>It only stands, turns and sweeps, again and again: what is left is what the turning itself gets wrong.</summary>
    [Fact]
    public void Standing()
    {
        if (Environment.GetEnvironmentVariable("LEFTBELOW_TRIPS") is null) return;
        var all = (from u in new[] { "Hopper", "Tracks", "Walker" } from s in new[] { 7, 12 } from laser in new[] { false, true } select (u, s, laser)).AsParallel().AsOrdered().WithDegreeOfParallelism(12)
            .Select(j => (j.laser ? "laser " : "none  ") + Say(Go(j.u, j.s, with: p => p with { Weigh = true, LaserMatch = j.laser }, sweepHome: true, stay: true))).ToList();
        foreach (string l in all) o.WriteLine("> " + l);
    }

    /// <summary>The same trips with one thing different at a time: which of it helps.</summary>
    [Fact]
    public void Compare()
    {
        if (Environment.GetEnvironmentVariable("LEFTBELOW_TRIPS") is not { Length: > 0 } asked) return;
        var known = new Dictionary<string, Func<BaseStationParams, BaseStationParams>>
        {
            ["plain"] = p => p with { Weigh = false, LaserMatch = false },
            ["certain"] = p => p with { Weigh = true, LaserMatch = false },
            ["laser"] = p => p with { Weigh = false, LaserMatch = true },
            ["both"] = p => p with { Weigh = true, LaserMatch = true },
            ["near"] = p => p with { Weigh = true, LaserMatch = true, Batch = 6, Ranging = false },
            ["both3"] = p => p with { Weigh = true, LaserMatch = true, Batch = 3 },
            ["both12"] = p => p with { Weigh = true, LaserMatch = true, Batch = 12 },
        };
        bool twice = Environment.GetEnvironmentVariable("LEFTBELOW_TWICE") == "1";
        bool few = Environment.GetEnvironmentVariable("LEFTBELOW_FEW") == "1"; // (about a minute for two ways)
        var ways = asked.Split(',').Select(n => (Name: n, With: known[n])).ToArray();
        var jobs = (from w in ways from u in new[] { "Hopper", "Rover", "Tracks", "Walker" } from s in u == "Hopper" ? few ? new[] { 9, 12, 21, 33 } : new[] { 3, 5, 7, 9, 12, 21, 33, 40 } : few ? new[] { 12, 21 } : new[] { 7, 12, 21, 33 } select (w, u, s)).ToList();
        var all = jobs.OrderBy(j => j.s).AsParallel().WithDegreeOfParallelism(16).Select(j => (j.w.Name, Hopper: j.u == "Hopper", Trip: Go(j.u, j.s, with: j.w.With, sweepHome: twice))).ToList();
        static double Mid(IEnumerable<double> v) { double[] a = v.OrderBy(x => x).ToArray(); return a[a.Length / 2]; }
        foreach (var a in all.OrderBy(a => a.Trip.Name)) o.WriteLine($"  {a.Name,-8} {Say(a.Trip)}");
        foreach (var w in ways)
            foreach (bool hopper in new[] { true, false })
            {
                var l = all.Where(a => a.Name == w.Name && a.Hopper == hopper).Select(a => a.Trip).ToList();
                double Off(string doing) => Mid(l.Select(t => t.Looks.LastOrDefault(x => x.Doing == doing)?.Off ?? 9));
                o.WriteLine($"> {w.Name,-18} {(hopper ? "Hopper" : "ground"),-7} map {100 * l.Average(t => t.Median):F1}/{100 * l.Average(t => t.P90):F1} cm, {100 * l.Average(t => t.Far):F1} % far (middle one {100 * Mid(l.Select(t => t.Far)):F1}); off at the cabinet {100 * Off("sweep"):F0} cm, home {100 * Off("home"):F0} cm; area {100 * l.Average(t => t.Last.Area / t.Right):F0} % of right, fell back {100 * l.Max(t => t.AreaLost):F0} %; scanned {l.Count(t => t.Last.Points > 600)} of {l.Count}; fell {l.Count(t => t.Fell)}");
            }
    }

    /// <summary>What Patrik saw: the cabinet is swept and acknowledged, and on the way back it is gone, together with the metres. The map as the
    /// game makes it (<see cref="MapTuning"/>) keeps both, whatever it moves about.</summary>
    [Fact]
    public void Metres_and_cabinet_are_still_there_on_the_way_back()
    {
        var all = new[] { ("Hopper", 21), ("Hopper", 40), ("Tracks", 12), ("Walker", 12) }.AsParallel().AsOrdered().WithDegreeOfParallelism(4)
            .Select(j => Go(j.Item1, j.Item2, with: p => new MapTuning().On(p))).ToList();
        foreach (Trip r in all) o.WriteLine(Say(r));
        foreach (Trip r in all)
        {
            Assert.False(r.Fell, r.Name);
            Assert.True(r.Moves == 0, $"{r.Name}: on its feet all the way, and its map was moved {r.Moves} times"); // (rooms look alike)
            Assert.True(r.AreaLost < 0.08, $"{r.Name} lost {r.AreaLost:P0}");
            Assert.InRange(r.Last.Area, 0.85 * r.Right, 1.15 * r.Right);
            Assert.True(r.TruePoints > 600 && r.Last.Points > 0.85 * r.TruePoints, $"{r.Name}: {r.Last.Points} of {r.TruePoints} points on the cabinet");
        }
    }
}
