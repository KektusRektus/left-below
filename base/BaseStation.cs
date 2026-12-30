using System;
using System.Collections.Generic;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base;

/// <summary>One chirp's echoes on the map: where the unit stood and the points that answered.</summary>
public sealed record EchoSounding(Vec3 From, IReadOnlyList<Vec3> Points, int Serial);

/// <summary>
/// The operator's base station for one robot: everything it knows comes from received packets. dToF frames are
/// corrected with the current scan-matching transform, collected into batches, registered to the map, pinned to the
/// floor frame by frame, checked for loop closure, and inserted. <see cref="Correction"/> is what the radio sends back
/// to the robot. Port of <c>Sim.base_receive</c> in reference/core.js.
/// </summary>
public sealed partial class BaseStation
{
    private BaseStationParams _p;

    public BaseStation(BaseStationParams p, MapBounds bounds)
    {
        _p = p;
        Bounds = bounds;
        Laser = new LaserMap(p.LaserSpacing);
        Matcher = new Matcher(p, bounds) { Trust = Counts };
        Map = NewMap();
        NewNav();
    }

    public BaseStationParams Params => _p;
    public MapBounds Bounds { get; }
    /// <summary>The map shown to the player (rebuilt on loop closure: watch <see cref="MapGeneration"/>).</summary>
    public Mapper Map { get; private set; }
    /// <summary>Fine display cells (&lt; 3 cm) get a 5 cm companion map for scan matching and navigation.</summary>
    public Mapper? NavMap { get; private set; }
    /// <summary>The map that scan matching, exploration and hop prediction use.</summary>
    public Mapper Nav => NavMap ?? Map;
    public Matcher Matcher { get; }
    /// <summary>Increments whenever <see cref="Map"/> is replaced.</summary>
    public int MapGeneration { get; private set; }

    /// <summary>The last received frame, placed with the correction of the moment.</summary>
    public PlacedFrame? LastFrame { get; private set; }
    public double LastReceiveTime { get; private set; }
    public int FramesReceived { get; private set; }

    /// <summary>The correction for the robot's odometry (zero while scan matching is off).</summary>
    public MapCorrection Correction => _p.ScanMatch ? Matcher.Correction : MapCorrection.Zero;

    /// <summary>Raised after the map was rebuilt by a loop closure.</summary>
    public event Action? MapRebuilt;

    /// <summary>The latest display point cloud (see <see cref="BaseStationParams.DisplayEveryBatches"/>).</summary>
    public PointCloud? DisplayPoints
    {
        get
        {
            // made only when somebody wants to see it: it is the whole map, however little is new
            if (DisplaySerial != _displayed && !Shifting) (_display, _displayed) = (_shown ? Map.View(m => m.BuildPointCloud()) : null, DisplaySerial);
            return _display;
        }
    }
    private PointCloud? _display;
    private int _displayed;
    private bool _shown;
    /// <summary>Increments with every display snapshot.</summary>
    public int DisplaySerial { get; private set; }
    private readonly SortedSet<int> _chunkUpdates = new();
    private bool _clearChunks;
    private int _batchesSinceDisplay;

    /// <summary>Meshes of the chunks that changed and were not taken yet (sorted by chunk), at most <paramref name="most"/>; the
    /// rest next time. <paramref name="clearAll"/>: the map was replaced, drop every chunk drawn so far first.</summary>
    public List<(int Chunk, ChunkMesh Mesh)> TakeChunkUpdates(out bool clearAll, int most = int.MaxValue)
    {
        if (Shifting) { clearAll = false; return new(); }
        clearAll = _clearChunks;
        _clearChunks = false;
        var list = new List<(int, ChunkMesh)>();
        while (_chunkUpdates.Count > 0 && list.Count < most)
        {
            int c = _chunkUpdates.Min;
            _chunkUpdates.Remove(c);
            list.Add((c, Map.View(m => m.MeshChunk(c))));
        }
        return list;
    }

    private void BatchDone(bool rebuilt)
    {
        if (rebuilt) { _clearChunks = true; _chunkUpdates.Clear(); _batchesSinceDisplay = int.MaxValue - 1; }
        if (_p.DisplayEveryBatches <= 0 || ++_batchesSinceDisplay < _p.DisplayEveryBatches) return;
        _batchesSinceDisplay = 0;
        Map.FitNew();
        if (Shifting) return;
        _shown = true;
        int[] dirty = rebuilt ? System.Linq.Enumerable.ToArray(Map.Chunks) : Map.TakeDirtyChunks();
        if (rebuilt) Map.TakeDirtyChunks();
        foreach (int c in dirty) _chunkUpdates.Add(c);
        DisplaySerial++;
    }

    private Mapper NewMap() => new(Bounds, _p.MapResolution, _p.ConeCarving) { Trust = Counts };

    /// <summary>What a look counts on the map and in the matching; null: all the same.</summary>
    private Func<TofPacket, double>? Counts => _p.Weigh ? f => Certainty.Weight(Certainty.Spread(f, _hops)) : null;
    /// <summary>It has a foot to hop on (it stands on it before it first takes off).</summary>
    private bool _hops;

    private void NewNav() => NavMap = _p.MapResolution < 0.029 ? new Mapper(Bounds, 0.05, _p.ConeCarving) { Trust = Counts } : null;

    private void MapInsert(PlacedFrame f)
    {
        Map.Insert(f.Packet, f.Position, f.Attitude);
        NavMap?.Insert(f.Packet, f.Position, f.Attitude);
    }

    /// <summary>Clears the map and the matcher (the operator starts over).</summary>
    public void ResetMap()
    {
        Map = NewMap();
        NewNav();
        Matcher.Reset();
        _spin.Clear(); _spinFix.Clear();
        Anchors = null; AnchorScans = 0; _anchorNodes.Clear(); LastSpinPath = null;
        _laserLog.Clear(); _lidarLog.Clear(); Laser.Clear(); Sweeps.Clear();
        _wait.Clear(); _loose.Clear(); _lost = 0; LostSince = null; Surfaces = new PlaneMap(); Held = false;
        _erased.Clear(); _since.Clear(); _relocate = 0; _seeking = 0; _votes.Clear(); _unplaced.Clear(); _heldBack.Clear();
        _markNode.Clear(); _markAt.Clear(); _markErr.Clear(); _wary.Clear(); (_markBad, _markFine, _markGood, _solvedAt, _solve, MarkOff) = (0, -1, -1000, -1000, false, null);
        _sole = null;
        Movables.Clear();
        _saves.Clear(); _making = null; _own = null; ChangedFrom = (0, 0);
        _whole = null; _between.Clear();
        Gauge = new PlaneMap(); (_swept, _tiedAt) = (0, -1000);
        MapGeneration++;
        _clearChunks = true; _chunkUpdates.Clear(); _shown = false; DisplaySerial++;
    }

    // ---- the other units on the floor

    /// <summary>The base stations of the other units here (<see cref="SiteMap.Join"/>).</summary>
    internal List<BaseStation> Others { get; } = new();
    /// <summary>The unit is not on this floor now (lift, on another's back, out).</summary>
    public bool Away { get; set; }
    /// <summary>How far its body reaches from its middle, across and up [m].</summary>
    public double Reach { get; set; } = 0.25;
    /// <summary>Its middle over the floor as it stands [m].</summary>
    public double Stands { get; set; } = 0.11;
    /// <summary>What the two units' positions may be off by, together [m].</summary>
    private const double UnitMargin = 0.12;

    private readonly List<(Vec3 Point, double Time)> _onUnits = new();
    /// <summary>Returns from other units in the last <see cref="MovingMemory"/> s (map frame), oldest first.</summary>
    public IReadOnlyList<(Vec3 Point, double Time)> OnUnits => _onUnits;
    public int UnitReturns { get; private set; }

    /// <summary>The point is where another unit says it is. What is seen there is that unit, and it moves on: it does not go
    /// into the map.</summary>
    /// <param name="flat">Only a direction and a distance are known, not the height.</param>
    private bool Ours(Vec3 p, double more = 0, bool flat = false)
    {
        foreach (BaseStation o in Others)
        {
            if (o.Away || o.LastFrame is not { } f) continue;
            double r = o.Reach + UnitMargin + more;
            if (MathUtil.Hypot(p.X - f.Position.X, p.Y - f.Position.Y) < r && (flat || (p.Z < f.Position.Z + r && p.Z > f.Position.Z - o.Stands + 0.04))) return true;
        }
        return false;
    }

    private void SawUnit(Vec3 p, double time)
    {
        int old = 0;
        while (old < _onUnits.Count && time - _onUnits[old].Time > MovingMemory) old++;
        if (old > 0) _onUnits.RemoveRange(0, old);
        _onUnits.Add((p, time));
        UnitReturns++;
    }

    /// <summary>The packet without what came back from other units.</summary>
    private Packet WithoutUnits(Packet packet, double time)
    {
        if (packet is TofPacket f)
        {
            PlacedFrame g = _p.ScanMatch ? Matcher.Correct(f) : new PlacedFrame(f, f.EstimatedPosition, f.EstimatedAttitude);
            byte[]? valid = null;
            var pts = Mapper.FramePoints(f, g.Position, g.Attitude);
            for (int k = 0, i = 0; k < f.Valid.Length; k++)
            {
                if (f.Valid[k] != 1) continue;
                Vec3 p = pts[i++].Point;
                if (!Ours(p)) continue;
                (valid ??= (byte[])f.Valid.Clone())[k] = TofPacket.OnUnit;
                SawUnit(p, time);
            }
            return valid is null ? f : f.With(valid);
        }
        if (packet is LidarPacket d)
        {
            var (p, q) = _p.ScanMatch ? Matcher.Correct(d) : (d.EstimatedPosition, d.EstimatedAttitude);
            Vec3[] pts = d.Place(p, q);
            bool[]? keep = null;
            for (int i = 0; i < pts.Length; i++)
            {
                if (!Ours(pts[i])) continue;
                if (keep is null) { keep = new bool[pts.Length]; Array.Fill(keep, true); }
                keep[i] = false;
                SawUnit(pts[i], time);
            }
            return keep is null ? d : d.With(keep);
        }
        return packet;
    }

    // ---- things that can be pushed about

    /// <summary>What the sensors saw of them, for the picture.</summary>
    public Movables Movables { get; } = new();

    /// <summary>What a packet tells of them goes on the picture; the rest of it is as if they were not there.</summary>
    private void SeeMovables(Packet packet)
    {
        if (packet is TofPacket { Movables: { } near } f)
        {
            var (p, q) = PlaceAt(f.Time, f.EstimatedPosition, f.EstimatedAttitude, f.AppliedCorrection);
            var look = new Movables.Look(f.Time, f.EstimatedPosition, f.EstimatedAttitude, f.AppliedCorrection);
            Mat3 r = Mat3.FromQuat(q);
            foreach (var (thing, zone, range) in near)
            {
                Vec3 at = f.MountPosition + Mapper.ZoneDirection(f, zone) * range;
                Movables.Add(thing, look, at, p + r * at);
            }
        }
        else if (packet is LidarPacket { Movables: { } far })
        {
            LidarPacket d = far.Points;
            var (p, q) = PlaceAt(d);
            var look = new Movables.Look(d.Time, d.EstimatedPosition, d.EstimatedAttitude, d.AppliedCorrection);
            Mat3 r = Mat3.FromQuat(q);
            Vec3[] pts = d.Place(p, q);
            for (int i = 0; i < pts.Length; i++) Movables.Add(far.Things[i], look, r.TransposeMultiply(pts[i] - p), pts[i]);
        }
    }

    // ---- taking back the last seconds

    /// <summary>Raised after <see cref="Erase"/>.</summary>
    public event Action? Erased;
    /// <summary>How often that was done.</summary>
    public int Erasures { get; private set; }
    private readonly List<(double From, double To)> _erased = new();
    private double _newest;
    private MapCorrection _before;
    private int _relocate;
    /// <summary>After an erased piece the unit's place on the map is being looked for: nothing goes into the map yet.</summary>
    public bool Relocating => _relocate > 0;

    /// <summary>
    /// Takes the last <paramref name="seconds"/> of the record out of the map again, whichever sensor made it: a unit that
    /// tumbles measures well but does not know from where, and no matching mends that. Pressed again it takes the seconds
    /// before those. The map is made anew from the frames that are left. Then the unit's place is looked for afresh, as its
    /// odometry went through the same tumble. Returns the frames and points taken out. Not in the reference.
    /// </summary>
    public (int Frames, int Points) Erase(double seconds)
    {
        if (!_p.ScanMatch || seconds <= 0) return (0, 0);
        // seconds that were recorded, not the holes from before
        double cut = _newest, left = seconds;
        for (int i = _erased.Count - 1; i >= 0 && cut - _erased[i].To < left; i--)
        {
            left -= Math.Max(0, cut - _erased[i].To);
            cut = _erased[i].From;
        }
        cut -= left;
        _erased.RemoveAll(e => e.To > cut);
        _erased.Add((cut, _newest));

        _before = Matcher.Correction;
        int frames = _spin.Count + Matcher.Forget(cut), points = 0;
        _spin.Clear(); _spinFix.Clear();
        foreach (LaserPacket l in _laserLog) if (l.Time > cut) points += l.Height;
        foreach (LidarPacket d in _lidarLog) if (d.Time > cut) { points += d.Count; if (d.Echo) LastEcho = null; }
        _laserLog.RemoveAll(l => l.Time > cut);
        (_swept, _tiedAt) = (Math.Min(_swept, _laserLog.Count), Math.Min(_tiedAt, Matcher.LastNode));
        _lidarLog.RemoveAll(d => d.Time > cut);
        Movables.Forget(cut);
        _wait.RemoveAll(d => d.Time > cut);
        _votes.Clear(); _unplaced.Clear(); _heldBack.Clear();
        Instruments.Forget(cut);
        _motion = new MotionDetector();
        _moving.Clear();
        _onUnits.Clear();
        if (Matcher.Graph is not null)
        {
            _anchorNodes.RemoveAll(n => n > Matcher.LastNode);
            AnchorScans = _anchorNodes.Count;
            if (AnchorScans == 0) Anchors = null;
        }
        LostSince = null; _lost = 0; _wary.Clear();
        (_markFine, _markGood, _solvedAt) = (Math.Min(_markFine, Matcher.LastNode), Math.Min(_markGood, Matcher.LastNode), Math.Min(_solvedAt, Matcher.LastNode));
        if (LastSpinPath > Matcher.Path) LastSpinPath = null;
        ChangedFrom = (Math.Min(ChangedFrom.Frames, Matcher.Log.Count), Math.Min(ChangedFrom.Scans, _lidarLog.Count));
        RebuildMaps(Matcher.Graph is null ? 0 : Matcher.LastNode + 1);
        MapRebuilt?.Invoke();
        BatchDone(true);
        _since.Clear();
        _relocate = Map.Count >= 200 ? RelocateBatches : 0;
        Erasures++;
        Erased?.Invoke();
        return (frames, points);
    }

    /// <summary>So many batches it looks for its place before it goes on with the correction from before the gap.</summary>
    private const int RelocateBatches = 30;
    private readonly List<TofPacket> _since = new();

    /// <summary>Looks on record: dToF frames, lidar scans.</summary>
    internal (int Frames, int Scans) OnRecord => (Matcher.Log.Count, _lidarLog.Count);
    /// <summary>The record was moved or cut from this look on since <see cref="SiteMap"/> last asked (none: beyond the end).</summary>
    internal (int Frames, int Scans) ChangedFrom { get; set; } = (int.MaxValue, int.MaxValue);

    /// <summary>Some of the record lies elsewhere than when <see cref="SiteMap"/> last asked.</summary>
    internal bool Stale { get; set; }

    private void Changed(int frame)
    {
        if (frame >= Matcher.Log.Count) return;
        Stale = true;
        double t = Matcher.Log[frame].Frame.Time;
        int scan = _lidarLog.Count;
        while (scan > 0 && _lidarLog[scan - 1].Time >= t) scan--;
        ChangedFrom = (Math.Min(ChangedFrom.Frames, frame), Math.Min(ChangedFrom.Scans, scan));
    }

    /// <summary>Adds everything the ranging sensors saw and that is still on record from <paramref name="after"/> on, look by look (see
    /// <see cref="Looked"/>). It is placed now; where the rays ended is worked out when asked, on any thread.</summary>
    internal void EveryLook(List<Func<(Vec3 From, IReadOnlyList<Vec3> Ends)>> looks, (int Frames, int Scans) after = default)
    {
        for (int i = after.Frames; i < Matcher.Log.Count; i++)
        {
            PlacedFrame f = Matcher.Place(Matcher.Log[i]);
            looks.Add(() => (f.Position + Mat3.FromQuat(f.Attitude) * f.Packet.MountPosition, Mapper.FramePoints(f.Packet, f.Position, f.Attitude).ConvertAll(x => x.Point)));
        }
        for (int i = after.Scans; i < _lidarLog.Count; i++)
        {
            LidarPacket d = _lidarLog[i];
            var (p, q) = PlaceAt(d);
            looks.Add(() => (p + Mat3.FromQuat(q) * d.MountPosition, d.Place(p, q)));
        }
    }

    // ---- what is mapped, for whoever counts it

    /// <summary>The whole map from before the record moved, while a small one serves (<see cref="Shifting"/>).</summary>
    private Mapper? _whole;
    /// <summary>Floor that only small maps have shown since then.</summary>
    private readonly HashSet<long> _between = new();
    private const double Square = 0.25;

    /// <summary>Adds the floor it has mapped, in squares (<see cref="Mapper.FloorSquares"/>). While its map is being made anew the
    /// one from before counts, and what lies clear of that and was seen since: the small map that serves meanwhile knows only what is
    /// round the unit.</summary>
    internal void FloorSquares(HashSet<long> into, double cell)
    {
        if (_whole is not { } whole) { Map.FloorSquares(into, cell); return; }
        var had = new HashSet<long>();
        whole.FloorSquares(had, cell);
        var now = new HashSet<long>();
        Map.FloorSquares(now, cell);
        if (cell == Square) now.UnionWith(_between);
        AddClear(had, now);
        into.UnionWith(had);
    }

    /// <summary>Adds the squares of <paramref name="now"/> that do not touch any of <paramref name="had"/>: the same floor may lie a
    /// little elsewhere now, and is not to count twice.</summary>
    private static void AddClear(HashSet<long> had, HashSet<long> now)
    {
        var clear = new List<long>();
        foreach (long k in now)
        {
            bool touches = false;
            for (int i = -1; i <= 1 && !touches; i++) for (int j = -1; j <= 1 && !touches; j++) touches = had.Contains(k + i * 1_000_003L + j);
            if (!touches) clear.Add(k);
        }
        had.UnionWith(clear);
    }

    /// <summary>Floor it has mapped [m²].</summary>
    public double FloorArea()
    {
        var squares = new HashSet<long>();
        FloorSquares(squares, Square);
        return squares.Count * Square * Square;
    }

    /// <summary>Occupied cells of its map in a box (min, max corners), of the whole map while a small one serves.</summary>
    public int CellsIn(Vec3 min, Vec3 max) => Math.Max(Map.CountIn(min, max), _whole?.CountIn(min, max) ?? 0);

    // ---- fitted to the master map (SiteMap)

    /// <summary>Raised after every batch that went into the map.</summary>
    internal event Action? Committed;
    /// <summary>How often the record, or its end, was moved to fit the master map.</summary>
    public int Refits { get; private set; }
    /// <summary>How well its last seconds agree with the master map, 0..1; null: it is where the master map shows nothing.</summary>
    public double? Fit { get; internal set; }

    /// <summary>Moves what was recorded from graph node <paramref name="node"/> on, and the unit with it. A long piece goes on the
    /// map some seconds later (<see cref="Shifting"/>).</summary>
    internal void MoveFrom(int node, MapMove move)
    {
        // (what is being made does not know of what came after it was begun)
        MapTransform[] lies = Matcher.LieMoved(node, move);
        if ((_making is { Meanwhile: null } m && node >= m.Nodes) || (_p.LidarMatch && NavMap is null && MakeAside(lies, node, again: true)))
        {
            Meanwhile small = BeginMeanwhile(lies, _making!.Moved, again: true);
            Move(node, move);
            Serve(small, _making.Moved);
            return;
        }
        Move(node, move);
        RebuildMaps(node);
        MapRebuilt?.Invoke();
        BatchDone(true);
    }

    /// <summary>Its record has moved and the map that shows it is being made; until then it holds on to what lies before the piece
    /// that moved, to what is round it and to its last seconds, and what is shown stays as it was.</summary>
    internal bool Shifting => _making is not null;

    /// <summary>Frames of the last seconds, and before the piece that moved, on the map that serves meanwhile.</summary>
    private const int MeanwhileFrames = 200;
    /// <summary>Frames taken from round it at most, and how far round [m].</summary>
    private const int MeanwhileNear = 300;
    private const double MeanwhileReach = 4;
    /// <summary>Lidar packets it is held by meanwhile, at most.</summary>
    private const int MeanwhileScans = 1500;

    /// <summary>The small map that serves meanwhile, in the making; the frames and lidar packets on record when it was begun, and
    /// those of the packets it left out because they were not placed yet.</summary>
    private sealed record Meanwhile(System.Threading.Tasks.Task<Mapper> Map, System.Threading.Tasks.Task<PlaneMap> Surfaces, int Frames, int Scans, LidarPacket[] Left);

    private Meanwhile BeginMeanwhile(MapTransform[] lies, int moved, bool again)
    {
        int cut = moved < lies.Length ? Matcher.NodeFrames(moved).First : Matcher.Log.Count, end = Matcher.Log.Count, k = _saves.Count - 1;
        while (k >= 0 && _saves[k].Nodes > moved) k--;
        Mapper? save = k >= 0 ? _saves[k].Map : null;
        // what it saw from round here, whenever that was, thinned if it is much; the last seconds and those before the cut in full
        var all = new List<PlacedFrame>();
        for (int node = k >= 0 ? _saves[k].Nodes : 0; node < lies.Length; node++)
        {
            var (first, count) = Matcher.NodeFrames(node);
            for (int i = first; i < first + count; i++) all.Add(Matcher.Place(new Matcher.LogEntry(Matcher.Log[i].Frame, 0, Matcher.Log[i].Dz) { T = lies[node] }));
        }
        int from = end - all.Count;
        Vec3 here = all.Count > 0 ? all[^1].Position : LastFrame?.Position ?? default;
        bool Beside(PlacedFrame g) => MathUtil.Hypot(g.Position.X - here.X, g.Position.Y - here.Y) < MeanwhileReach;
        int near = 0;
        foreach (PlacedFrame g in all) if (Beside(g)) near++;
        int every = 1 + near / MeanwhileNear;
        near = 0;
        var some = new List<PlacedFrame>();
        for (int i = from; i < end; i++)
            if (i >= end - MeanwhileFrames || (i < cut && i >= cut - MeanwhileFrames) || (Beside(all[i - from]) && near++ % every == 0)) some.Add(all[i - from]);

        var scans = new List<(LidarPacket D, Vec3 P, Quat Q)>();
        int step = 1 + _lidarLog.Count / MeanwhileScans;
        for (int i = _lidarLog.Count - 1; i >= 0; i -= i > _lidarLog.Count - 200 ? 1 : step)
        {
            LidarPacket d = _lidarLog[i];
            if ((!again && _loose.Contains(d)) || (_wait.Count > 0 && _wait.Contains(d))) continue;
            MapTransform t = lies[NodeAt(d.Time)];
            var (p, q) = Matcher.Apply(t.T, t.Theta, d.EstimatedPosition, d.EstimatedAttitude, d.AppliedCorrection);
            scans.Add((d, p, q));
        }
        return new Meanwhile(
            System.Threading.Tasks.Task.Run(() =>
            {
                Mapper map = save?.Clone(apart: true) ?? NewMap();
                foreach (PlacedFrame g in some) map.Insert(g.Packet, g.Position, g.Attitude);
                return map;
            }),
            System.Threading.Tasks.Task.Run(() =>
            {
                var surfaces = new PlaneMap();
                foreach (var (d, p, q) in scans) AddSurfaces(d, d.Place(p, q), surfaces);
                return surfaces;
            }), end, _lidarLog.Count, _wait.ToArray());
    }

    /// <summary>The graph node of the first frame at <paramref name="time"/> or later (the last one: none).</summary>
    private int NodeAt(double time)
    {
        int a = 0, b = Matcher.Log.Count - 1;
        while (a < b) { int m = (a + b) / 2; if (Matcher.Log[m].Frame.Time < time) a = m + 1; else b = m; }
        return Matcher.NodeOf(a);
    }

    /// <summary>From here on the unit holds on to the small map. The record has moved already.</summary>
    private void Serve(Meanwhile small, int moved)
    {
        Mapper map = small.Map.Result;
        for (int i = small.Frames; i < Matcher.Log.Count; i++) { PlacedFrame g = Matcher.Place(Matcher.Log[i]); map.Insert(g.Packet, g.Position, g.Attitude); }
        while (_saves.Count > 0 && _saves[^1].Nodes > moved) _saves.RemoveAt(_saves.Count - 1);
        if (_whole is null) _whole = Map;
        else Map.FloorSquares(_between, Square); // (moved again before the last one was made)
        Map = map;
        MapGeneration++;
        Surfaces = small.Surfaces.Result;
        void Late(LidarPacket d)
        {
            if (_loose.Contains(d) || (_wait.Count > 0 && _wait.Contains(d))) return;
            var (p, q) = PlaceAt(d);
            AddSurfaces(d, d.Place(p, q));
        }
        foreach (LidarPacket d in small.Left) Late(d);
        for (int i = small.Scans; i < _lidarLog.Count; i++) Late(_lidarLog[i]);
        RebuildAnchors();
        RebuildGauge();
        if (_ownNodes > moved) _own = null;
    }

    private void Move(int node, MapMove move)
    {
        Matcher.MoveFrom(node, move);
        _sole += move.Shift.Z;
        Changed(Matcher.NodeFrames(node).First);
        _loose.Clear(); _lost = 0; LostSince = null; _markErr.Clear(); _wary.Clear();
        if (_seeking > 0 && _lidarLog.Count > 0) (_sure, _seeking) = (_lidarLog[^1].Wander, 0);
        _votes.Clear(); _unplaced.Clear();
        _spin.Clear(); _spinFix.Clear();
        if (LastFrame is { } f) LastFrame = Matcher.Correct(f.Packet);
        _moving.Clear();
        _onUnits.Clear();
        _motion = new MotionDetector();
        Refits++;
    }

    private MapFit? _own;
    private int _ownNodes;

    /// <summary>What this unit had mapped before graph node <paramref name="end"/>, to hold its last seconds against. Kept and
    /// added to as the record grows.</summary>
    internal MapFit Before(int end)
    {
        if (_own is null || _ownNodes > end) (_own, _ownNodes) = (new MapFit(Bounds), 0);
        if (_ownNodes >= end) return _own;
        // where the rays ended for every node, on all threads; then the points in their order
        MapFit own = _own;
        int start = _ownNodes;
        var rays = new List<(Vec3 From, Vec3 To)>[end - start];
        System.Threading.Tasks.Parallel.For(0, rays.Length, n => own.SeeFree(rays[n] = Rays(start + n)));
        foreach (List<(Vec3 From, Vec3 To)> l in rays) foreach (var (_, to) in l) own.AddEnd(to);
        _ownNodes = end;
        return _own;
    }

    /// <summary>The near measurements of a graph node's frames and of the lidar meanwhile, as they lie now.</summary>
    internal List<(Vec3 From, Vec3 To)> Rays(int node)
    {
        var rays = new List<(Vec3 From, Vec3 To)>();
        var (first, count) = Matcher.NodeFrames(node);
        for (int k = first; k < first + count; k++)
        {
            PlacedFrame g = Matcher.Place(Matcher.Log[k]);
            Vec3 from = g.Position + Mat3.FromQuat(g.Attitude) * g.Packet.MountPosition;
            foreach (var (p, r) in Mapper.FramePoints(g.Packet, g.Position, g.Attitude)) if (r < 3) rays.Add((from, p));
        }
        double t0 = Matcher.Log[first].Frame.Time, t1 = Matcher.Log[first + count - 1].Frame.Time;
        int i = _lidarLog.Count;
        while (i > 0 && _lidarLog[i - 1].Time >= t0) i--;
        for (; i < _lidarLog.Count && _lidarLog[i].Time <= t1; i++)
        {
            LidarPacket d = _lidarLog[i];
            var (p, q) = PlaceAt(d);
            foreach (Vec3 v in d.Place(p, q)) if ((v - p).Length < 6) rays.Add((p, v));
        }
        for (i = LineFrom(t0); i < _laserLog.Count && _laserLog[i].Time <= t1; i++)
        {
            Vec3 from = PlaceAt(_laserLog[i]).P;
            foreach (Vec3 v in Line(_laserLog[i], 30)) rays.Add((from, v));
        }
        return rays;
    }

    /// <summary>What was seen of anything standing during the batches of some graph nodes, as it lies now, thinned to one
    /// point per 8 cm. The floor is left out: it looks the same everywhere.</summary>
    internal List<Vec3> Seen(int fromNode, int toNode, double floor)
    {
        var cells = new HashSet<(int, int, int)>();
        var pts = new List<Vec3>();
        void Add(Vec3 p)
        {
            if (p.Z < floor + 0.10 || p.Z > floor + 1.9) return;
            if (cells.Add(((int)Math.Floor(p.X / 0.08), (int)Math.Floor(p.Y / 0.08), (int)Math.Floor(p.Z / 0.08)))) pts.Add(p);
        }
        int first = Matcher.NodeFrames(fromNode).First, end = Matcher.NodeFrames(toNode).First + Matcher.NodeFrames(toNode).Count;
        for (int k = first; k < end; k++)
        {
            PlacedFrame g = Matcher.Place(Matcher.Log[k]);
            foreach (var (p, r) in Mapper.FramePoints(g.Packet, g.Position, g.Attitude)) if (r < 3) Add(p);
        }
        double t0 = Matcher.Log[first].Frame.Time, t1 = Matcher.Log[end - 1].Frame.Time;
        MapTransform tr = Matcher.Log[end - 1].T;
        for (int i = _lidarLog.Count - 1; i >= 0 && _lidarLog[i].Time >= t0; i--)
        {
            LidarPacket d = _lidarLog[i];
            if (d.Time > t1) continue;
            var (p, q) = Matcher.Apply(tr.T, tr.Theta, d.EstimatedPosition, d.EstimatedAttitude, d.AppliedCorrection);
            foreach (Vec3 v in d.Place(p, q)) if ((v - p).Length < 6) Add(v);
        }
        for (int i = LineFrom(t0); i < _laserLog.Count && _laserLog[i].Time <= t1; i++) foreach (Vec3 v in Line(_laserLog[i], 30)) Add(v);
        return pts;
    }

    /// <summary>The first laser frame made at <paramref name="time"/> or later.</summary>
    private int LineFrom(double time)
    {
        int a = 0, b = _laserLog.Count;
        while (a < b) { int m = (a + b) / 2; if (_laserLog[m].Time < time) a = m + 1; else b = m; }
        return a;
    }

    /// <summary>The most it leaned during a node's frames, as 1 - cos: a tumble shows here.</summary>
    internal double Lean(int node)
    {
        var (first, count) = Matcher.NodeFrames(node);
        double lean = 0;
        for (int k = first; k < first + count; k++) lean = Math.Max(lean, 1 - (Mat3.FromQuat(Matcher.Log[k].Frame.EstimatedAttitude) * Vec3.UnitZ).Z);
        return lean;
    }

    /// <summary>A packet arrived over the radio at <paramref name="time"/>.</summary>
    public void Receive(Packet packet, double time)
    {
        _newest = Math.Max(_newest, packet.Time);
        Now = time;
        if (_erased.Count > 0 && packet.Time <= _erased[^1].To && packet.Time > _erased[^1].From && packet is not CameraPacket) return; // (it was still on its way)
        if (packet is HandPacket h) { Hand = (h, time); return; }
        SeeMovables(packet);
        if (packet is TofPacket a) Track.Add(a.Time, a.EstimatedPosition, a.EstimatedAttitude, a.AppliedCorrection, a.ResetCount, a.Feet, a.FeetStance);
        else if (packet is LidarPacket b) Track.Add(b.Time, b.EstimatedPosition, b.EstimatedAttitude, b.AppliedCorrection, b.ResetCount);
        else if (packet is CameraPacket { Live: true } e) Track.Add(e.Time, e.EstimatedPosition, e.EstimatedAttitude, e.AppliedCorrection, e.ResetCount, e.Feet, e.FeetStance);
        if (Others.Count > 0) packet = WithoutUnits(packet, time);
        if (packet is TofPacket f)
        {
            if (_p.DetectMotion) DetectMotion(f, time);
            ReceiveTof(f, time);
        }
        else if (packet is CameraPacket c) ReceivePhoto(c, time);
        else if (packet is LaserPacket l) ReceiveLaser(l);
        else if (packet is LidarPacket d) ReceiveLidar(d);
        else if (packet is MarkPacket marks) ReceiveMarks(marks);
        else if (packet is StrayPacket stray) Stray = (stray, time);
        else if (packet is InstrumentPacket i)
        {
            var (p, q) = _p.ScanMatch ? Matcher.Correct(i) : (i.EstimatedPosition, i.EstimatedAttitude);
            Instruments.Add(i, p, q, time, x => Ours(x, 0.4, flat: true));
        }
    }

    /// <summary>How the unit moves, from every packet that says where it is.</summary>
    public UnitTrack Track { get; } = new();
    /// <summary>Where the unit is at <paramref name="time"/> on the map, between and a moment after the packets (null: nothing heard yet).</summary>
    public (Vec3 Position, Quat Attitude)? WhereAt(double time) => Track.At(time) is not { } t ? null : _p.ScanMatch ? Matcher.Apply(Correction.Translation, Correction.Theta, t.P, t.Q, null) : t;

    /// <summary>The newest picture from the arm's camera with what the arm says of itself, and when it came in (null: none yet).</summary>
    public (HandPacket Packet, double At)? Hand { get; private set; }

    /// <summary>The last word of a call sign that is not one of ours, and when it came in.</summary>
    public (StrayPacket Call, double At)? Stray { get; private set; }

    /// <summary>When the last packet came in [s].</summary>
    internal double Now { get; private set; }

    /// <summary>What the small instruments said.</summary>
    public InstrumentLog Instruments { get; } = new();

    private MotionDetector _motion = new();
    private readonly List<(Vec3 Point, double Time)> _moving = new();

    /// <summary>Returns from moving things in the last <see cref="MovingMemory"/> s (map frame), oldest first.</summary>
    public IReadOnlyList<(Vec3 Point, double Time)> Moving => _moving;
    public const double MovingMemory = 2.5;
    public int MovingSeen { get; private set; }

    private void DetectMotion(TofPacket f, double time)
    {
        var (p, q) = _p.ScanMatch ? (Matcher.Correct(f).Position, Matcher.Correct(f).Attitude) : (f.EstimatedPosition, f.EstimatedAttitude);
        Vec3 origin = p + Mat3.FromQuat(q) * f.MountPosition;
        foreach (Vec3 v in _motion.Add(origin, Mapper.FrameRays(f, q), Map.FloorZ ?? p.Z - 0.11))
        {
            _moving.Add((v, time));
            MovingSeen++;
        }
        int old = 0;
        while (old < _moving.Count && time - _moving[old].Time > MovingMemory) old++;
        if (old > 0) _moving.RemoveRange(0, old);
    }

    /// <summary>Camera stills received so far, oldest first, each placed with the correction of its arrival.</summary>
    public IReadOnlyList<Photo> Photos => _photos;
    private readonly List<Photo> _photos = new();

    /// <summary>Raised with every received still.</summary>
    public event Action<Photo>? PhotoReceived;

    /// <summary>Stores the still with its corrected pose. The reference also paints map cells with the photo's colours
    /// (<c>fuseCam</c>); the base station keeps the point cloud in its own colours instead (docs/DECISIONS.md).</summary>
    private readonly List<LaserPacket> _laserLog = new();

    /// <summary>Laser points (3 mm cells), placed with the corrected pose. Rebuilt with the map.</summary>
    public LaserMap Laser { get; private set; }
    public int LaserFramesReceived => _laserLog.Count;
    /// <summary>Raised with the new points of each laser frame.</summary>
    public event Action<IReadOnlyList<Vec3>>? LaserPoints;

    /// <summary>Reference: <c>base_receive_laser</c> (the simulation-only error statistics are not ported).</summary>
    private void ReceiveLaser(LaserPacket l)
    {
        _laserLog.Add(l);
        var (p, q) = _p.ScanMatch ? Matcher.Correct(l) : (l.EstimatedPosition, l.EstimatedAttitude);
        List<Vec3> pts = LaserMap.Triangulate(l, p, q);
        foreach (Vec3 v in pts) Laser.Add(v);
        LaserPoints?.Invoke(pts);
    }

    // ---- held in place by the lidar

    /// <summary>The surfaces it saw, for its own scans and those of the units behind it to be fitted to.</summary>
    internal PlaneMap Surfaces { get; private set; } = new();
    /// <summary>Its lidar holds it in place, or did: its map is a good one.</summary>
    internal bool Surveys => Surfaces.Points > 0;
    /// <summary>The surfaces of the units before it (<see cref="SiteMap"/>), the most binding first.</summary>
    internal List<BaseStation> Ahead { get; } = new();
    /// <summary>Its scans lie on what is known: it knows where it is.</summary>
    public bool Held { get; private set; }
    /// <summary>The last scan's fit.</summary>
    public SweepFit? LastSweep { get; private set; }
    /// <summary>Scans fitted, and those that did not fit.</summary>
    public int SweepsHeld { get; private set; }
    public int SweepsLost { get; private set; }
    private readonly List<LidarPacket> _wait = new();
    /// <summary>Scans that fitted nowhere: they are on record, but not on the map until their place is found.</summary>
    private readonly HashSet<LidarPacket> _loose = new(ReferenceEqualityComparer.Instance);
    private int _lost;
    /// <summary>The first graph node after its scans stopped fitting; null: they fit.</summary>
    internal int? LostSince { get; private set; }
    /// <summary>After so many scans without a fit it goes on from where it thinks it is.</summary>
    private const int LostFor = 250;
    /// <summary>Most points of one fit, farthest they may have been measured [m].</summary>
    private const int SweepPoints = 250;
    private const double SweepRange = 8;
    /// <summary>Packets of one fit (0.05 s each).</summary>
    private const int SweepPackets = 2;
    /// <summary>...and until there are so many points, or for so long [s]: a thin scan finds too few walls to hold on to.</summary>
    private const int SweepFull = 190;
    private const double SweepFor = 0.45;
    /// <summary>The unit's <see cref="LidarPacket.Wander"/> when its place was last known, and after which reset that was.</summary>
    private double _sure;
    private int _sureCount = -1;
    /// <summary>Its reckoning may be off by so much [m]: its place is looked for all around before anything more goes on the map.</summary>
    private const double Doubtful = 0.2;
    /// <summary>Scans without a place after which what it sees goes on record all the same (4 s).</summary>
    private const int SeekFor = 40;
    /// <summary>What was seen when it was less sure by more than this is left out [m].</summary>
    private const double Settled = 0.1;
    private int _seeking;
    private readonly List<LidarPacket> _unplaced = new();
    private readonly List<TofPacket> _heldBack = new();
    /// <summary>After a blow or a slide its place is being looked for.</summary>
    public bool Seeking => _seeking > 0 && _seeking < SeekFor;
    /// <summary>How often it was found again that way.</summary>
    public int Searches { get; private set; }
    /// <summary>The lidar has moved the correction so far since the last batch [m].</summary>
    private double _slid;

    /// <summary>The lidar's scans since the last batch are laid on the known surfaces, which moves the correction, and are then
    /// added to them.</summary>
    private void HoldByLidar()
    {
        if (_wait.Count == 0) return;
        Held = false;
        int n = 0;
        foreach (LidarPacket d in _wait) n += d.Count;
        var pts = new List<SweepPoint>();
        int every = 1 + n / SweepPoints, at = 0;
        foreach (LidarPacket d in _wait)
        {
            var (p, q) = Matcher.Correct(d);
            Vec3[] v = d.Place(p, q);
            for (int i = 0; i < v.Length; i++) if (at++ % every == 0 && d.Range[i] < SweepRange) pts.Add(new SweepPoint(v[i], d.Range[i]));
        }
        var maps = new List<PlaneMap>();
        foreach (BaseStation o in Ahead) if (o.Surfaces.Points >= 1500) maps.Add(o.Surfaces);
        maps.Add(Surfaces);
        LidarPacket last = _wait[^1];
        if (last.Wander < _sure || last.ResetCount != _sureCount) (_sure, _sureCount, _seeking) = (last.Wander, last.ResetCount, 0);
        double doubt = last.Wander - _sure;
        SweepFit? found = null;
        if (doubt > Doubtful && Surfaces.Points >= 1500 && _seeking < LostFor)
        {
            // it was hit or slid: a fit close by proves nothing now
            bool calm = last.Gyro.Length < 1 && (Mat3.FromQuat(last.EstimatedAttitude) * Vec3.UnitZ).Z > 0.9;
            if (_seeking++ % 3 == 0 && calm && PlaneMap.Search(maps, maps.Count - 1, pts, MathUtil.Clamp(3 * doubt, 1, 4)) is { } place && Again(place.Move)) found = place;
            if (found is null)
            {
                foreach (LidarPacket d in _wait) { _loose.Add(d); _unplaced.Add(d); }
                if (_seeking >= SeekFor) LostSince ??= Matcher.LastNode + 1; // (what comes goes on record; the site's map looks for it too)
                _wait.Clear();
                return;
            }
            Searches++;
            if (LostSince is int since && since <= Matcher.LastNode)
            {
                // all that was recorded meanwhile goes with it
                (_sure, _seeking) = (last.Wander, 0);
                _votes.Clear(); _unplaced.Clear();
                MoveFrom(since, found.Value.Move);
                return;
            }
        }
        SweepFit f = found ?? PlaneMap.Fit(maps, maps.Count - 1, pts);
        LastSweep = f;
        bool fits = f.Used >= 40 && f.On > 0.6 && f.Rms < 0.06;
        // (at the start, and where all is new, there is nothing to lie on)
        bool fresh = f.Known < 0.25;
        if (fits)
        {
            Matcher.Shift(f.Move);
            if (LastFrame is { } l)
            {
                PlacedFrame now = Matcher.Correct(l.Packet);
                _slid += (now.Position - l.Position).Length;
                LastFrame = now;
            }
            Held = f.Known > 0.3;
            if (Held) _sure = last.Wander;
            Fit = f.Mates > 0.3 ? f.On : Ahead.Count > 0 ? null : Fit;
        }
        if (fits || fresh || ++_lost > LostFor)
        {
            _lost = 0;
            LostSince = null;
            SweepsHeld++;
        }
        else
        {
            SweepsLost++;
            LostSince ??= Matcher.LastNode + 1;
            foreach (LidarPacket d in _wait) _loose.Add(d);
        }
        if (_unplaced.Count > 0)
        {
            // what it saw since it came to rest lies where it belongs now
            if (found is not null) foreach (LidarPacket d in _unplaced) if (last.Wander - d.Wander < Settled && _loose.Remove(d)) _wait.Add(d);
            _unplaced.Clear();
        }
        _seeking = 0;
        _votes.Clear();
        foreach (LidarPacket d in _wait)
        {
            if (_loose.Contains(d)) continue;
            var (p, q) = Matcher.Correct(d);
            Vec3[] v = d.Place(p, q);
            Sweep(d, v);
            AddSurfaces(d, v);
        }
        _wait.Clear();
    }

    /// <summary>Is this where most of the last scans said it is? While it reckons well again the right place comes out the same every
    /// time, those that only look alike do not.</summary>
    private bool Again(MapMove move)
    {
        Vec3 t = move.Apply(Matcher.T);
        double turn = Matcher.Theta + move.Turn;
        _votes.Add((t, turn));
        int same = 0;
        foreach (var (at, a) in _votes) if (MathUtil.Hypot(at.X - t.X, at.Y - t.Y) < 0.2 && Math.Abs(Pose4.Wrap(a - turn)) < 3 * MathUtil.Deg) same++;
        return same >= 3 && 2 * same > _votes.Count;
    }

    private readonly List<(Vec3 T, double Turn)> _votes = new();

    private void AddSurfaces(LidarPacket d, Vec3[] pts) => AddSurfaces(d, pts, Surfaces);

    private static void AddSurfaces(LidarPacket d, Vec3[] pts, PlaneMap surfaces)
    {
        // a unit that tumbles or whirls smears what it sees
        if (d.Echo || d.Gyro.Length > 3 || (Mat3.FromQuat(d.EstimatedAttitude) * Vec3.UnitZ).Z < 0.8) return;
        for (int i = 0; i < pts.Length; i++) if (d.Range[i] < SweepRange) surfaces.Add(pts[i]);
    }

    private readonly List<LidarPacket> _lidarLog = new();
    public int LidarPacketsReceived => _lidarLog.Count;
    public long LidarPointsReceived { get; private set; }

    /// <summary>Lidar points go into the same fine cloud as the laser's, placed with the corrected pose.</summary>
    private void ReceiveLidar(LidarPacket d)
    {
        _lidarLog.Add(d);
        LidarPointsReceived += d.Count;
        var (p, q) = _p.ScanMatch ? Matcher.Correct(d) : (d.EstimatedPosition, d.EstimatedAttitude);
        Vec3[] pts = d.Place(p, q);
        bool later = _p.LidarMatch && _p.ScanMatch && !d.Echo;
        if (later)
        {
            // little by little: over a longer time wheels that spin would smear the scan itself
            _wait.Add(d);
            int have = 0;
            foreach (LidarPacket w in _wait) have += w.Count;
            if (_wait.Count >= SweepPackets && (have >= SweepFull || d.Time - _wait[0].Time > SweepFor)) HoldByLidar();
        }
        else Sweep(d, pts);
        Looked?.Invoke(p + Mat3.FromQuat(q) * d.MountPosition, pts);
        LaserPoints?.Invoke(pts);
        if (d.Echo) LastEcho = new EchoSounding(p + Mat3.FromQuat(q) * d.MountPosition, pts, ++_echoes);
    }

    /// <summary>The far-seeing sensors (lidar, sounder) in 5 cm cells, for the site's one map (<see cref="SiteMap"/>).</summary>
    public LaserMap Sweeps { get; private set; } = new(SiteMap.Cell);
    /// <summary>What the sounder's last chirp brought back.</summary>
    public EchoSounding? LastEcho { get; private set; }
    private int _echoes;

    private void Sweep(LidarPacket d, Vec3[] pts) => Sweep(d, pts, Laser, Sweeps);

    private static void Sweep(LidarPacket d, Vec3[] pts, LaserMap laser, LaserMap sweeps)
    {
        foreach (Vec3 v in pts)
        {
            laser.Add(v);
            sweeps.Add(v, d.Echo ? 2 : 1); // a lone lidar hit may be anything; an echo is all there will be
        }
    }

    /// <summary>A lidar packet with the correction of the time it was made, once the record was moved in pieces; before that with
    /// the current one.</summary>
    private (Vec3 P, Quat Q) PlaceAt(LidarPacket d) => PlaceAt(d.Time, d.EstimatedPosition, d.EstimatedAttitude, d.AppliedCorrection);
    private (Vec3 P, Quat Q) PlaceAt(LaserPacket l) => PlaceAt(l.Time, l.EstimatedPosition, l.EstimatedAttitude, l.AppliedCorrection);

    internal (Vec3 P, Quat Q) PlaceAt(double time, Vec3 position, Quat attitude, MapCorrection? applied)
    {
        if (!_p.ScanMatch) return (position, attitude);
        List<Matcher.LogEntry> log = Matcher.Log;
        if ((Refits == 0 && !_p.LidarMatch) || log.Count == 0 || time >= log[^1].Frame.Time) return Matcher.Apply(Matcher.T, Matcher.Theta, position, attitude, applied);
        int a = 0, b = log.Count - 1;
        while (a < b) { int m = (a + b) / 2; if (log[m].Frame.Time < time) a = m + 1; else b = m; }
        return Matcher.Apply(log[a].T.T, log[a].T.Theta, position, attitude, applied);
    }

    /// <summary>After the map moved: every laser frame and lidar packet again, with the correction its time has now. (What was swept
    /// minutes ago does not move with the unit: with the current correction a swept cabinet jumped away on the way back.)</summary>
    private void RebuildLaser()
    {
        Laser.Clear();
        Sweeps.Clear();
        Surfaces = new PlaneMap();
        foreach (LaserPacket l in _laserLog)
        {
            var (p, q) = PlaceAt(l);
            foreach (Vec3 v in LaserMap.Triangulate(l, p, q)) Laser.Add(v);
        }
        foreach (LidarPacket d in _lidarLog)
        {
            if (_loose.Contains(d) || (_wait.Count > 0 && _wait.Contains(d))) continue;
            var (p, q) = PlaceAt(d);
            Vec3[] pts = d.Place(p, q);
            Sweep(d, pts);
            if (_p.LidarMatch) AddSurfaces(d, pts);
        }
    }

    /// <summary>What the lidar and the line laser saw, as it lies on a map in the making.</summary>
    private sealed record Scans(LaserMap Laser, LaserMap Sweeps, PlaneMap Surfaces);

    private static Scans PutScans(List<(LidarPacket D, Vec3 P, Quat Q)> placed, List<(LaserPacket L, Vec3 P, Quat Q)> lines, double resolution)
    {
        var all = new Scans(new LaserMap(resolution), new LaserMap(SiteMap.Cell), new PlaneMap());
        foreach (var (l, p, q) in lines) foreach (Vec3 v in LaserMap.Triangulate(l, p, q)) all.Laser.Add(v);
        foreach (var (d, p, q) in placed)
        {
            Vec3[] pts = d.Place(p, q);
            Sweep(d, pts, all.Laser, all.Sweeps);
            AddSurfaces(d, pts, all.Surfaces);
        }
        return all;
    }

    /// <summary>The newest of the moving picture (null: none yet), and how many came in.</summary>
    public Photo? Live { get; private set; }
    public int LivePictures { get; private set; }
    private const double KeepEvery = 2;
    private double _kept = -9;

    private void ReceivePhoto(CameraPacket c, double time)
    {
        var (p, q) = _p.ScanMatch ? Matcher.Correct(c) : (c.EstimatedPosition, c.EstimatedAttitude);
        var photo = new Photo(c, p, q, time);
        if (c.Live)
        {
            Live = photo;
            LivePictures++;
            // something is on it: now and then one is kept
            if (c.Detections.Length == 0 || c.Time - _kept < KeepEvery) return;
            _kept = c.Time;
        }
        _photos.Add(photo);
        PhotoReceived?.Invoke(photo);
    }

    /// <summary>Height error of the last batch with a stance floor fix [m] (map floor minus where the foot was placed).</summary>
    public double? LastStanceDz { get; private set; }

    /// <summary>The robot stands on the floor: the median gap between each stance frame's foot and the map's floor
    /// around it moves the whole batch and the correction. Not in the reference (docs/LOCALIZATION.md).</summary>
    private List<PlacedFrame> StanceFloorFix(List<PlacedFrame> fix)
    {
        var gaps = new List<double>();
        var feet = new List<Vec3>();
        foreach (PlacedFrame x in fix)
        {
            var under = new List<double>();
            foreach (Vec3 foot in Soles(x))
            {
                if (Nav.FloorAround(foot, _p.StanceFloorRadius, _p.StanceFloorReach, prior: _p.StanceFloorPrior, spread: _p.StanceFloorSpread) is double fz) under.Add(fz - foot.Z);
                feet.Add(foot);
            }
            if (under.Count == 0) continue;
            under.Sort();
            gaps.Add(under[under.Count / 2]);
        }
        if (feet.Count < 2) return fix;
        // from one step to the next the ground is not that much higher or lower: it was thrown, and may have drawn a floor in the air
        if (_sole is double before && Math.Abs(feet[^1].Z - before) > _p.StanceFloorReach)
        {
            List<double> found = FloorFromBefore(feet.FindAll(f => Math.Abs(f.Z - before) > _p.StanceFloorReach));
            if (found.Count >= 2)
            {
                found.Sort();
                double back = found[found.Count / 2], last = fix[^1].Position.Z;
                HeightsRegained++;
                _sole = feet[^1].Z + back;
                LastStanceDz = back;
                Matcher.ShiftZ(back);
                // (the frames from before it was thrown are where they belong)
                return fix.ConvertAll(x => Math.Abs(x.Position.Z - last) < Math.Abs(x.Position.Z - last - back)
                    ? x with { Position = new Vec3(x.Position.X, x.Position.Y, x.Position.Z + back) } : x);
            }
            // thrown in the middle of these frames: the next ones tell, against the height from before
            if (Math.Abs(feet[0].Z - before) <= _p.StanceFloorReach) return fix;
        }
        if (gaps.Count < 2) return fix;
        gaps.Sort();
        double dz = gaps[gaps.Count / 2];
        // (feet on rubble and wheels on edges say little about centimetres: the matching knows better)
        if (fix[^1].Packet.StanceFoot is null && Math.Abs(dz) < Uneven) { _sole = feet[^1].Z; return fix; }
        _sole = feet[^1].Z + dz;
        LastStanceDz = dz;
        Matcher.ShiftZ(dz);
        return fix.ConvertAll(x => x with { Position = new Vec3(x.Position.X, x.Position.Y, x.Position.Z + dz) });
    }

    /// <summary>The floor under a walker's feet or a rover's wheels has a say only from here on [m].</summary>
    private const double Uneven = 0.15;
    /// <summary>It rolls: what is under it is <see cref="Stands"/> below its middle, unless it is thrown about.</summary>
    public bool Rolls { get; set; }

    /// <summary>What it stands on in a frame, as it lies on the map: the hopper's foot, the feet a walker says are standing, the
    /// ground under wheels. None: it is in the air, or fell.</summary>
    private List<Vec3> Soles(PlacedFrame x)
    {
        var soles = new List<Vec3>();
        if (x.Packet.StanceFoot is Vec3 o)
        {
            // the foot offset is in the robot's own estimate frame: turn it by the yaw the base added
            double dy = x.Attitude.Yaw - x.Packet.EstimatedAttitude.Yaw, c = Math.Cos(dy), s = Math.Sin(dy);
            soles.Add(new Vec3(x.Position.X + c * o.X - s * o.Y, x.Position.Y + s * o.X + c * o.Y, x.Position.Z + o.Z - _p.FootSole));
            return soles;
        }
        Mat3 r = Mat3.FromQuat(x.Attitude);
        if (r.M22 < 0.95) return soles;
        if (x.Packet.Feet is { Length: > 0 } feet)
        {
            for (int i = 0; i < feet.Length; i++) if ((x.Packet.FeetStance & (1 << i)) != 0) soles.Add(x.Position + r * feet[i]);
        }
        else if (Rolls && x.Packet.GyroRate < 0.5) soles.Add(x.Position - r * new Vec3(0, 0, Stands));
        return soles;
    }

    /// <summary>Where it last stood on a floor the map knew: that height.</summary>
    private double? _sole;
    /// <summary>How often a unit stood more than <see cref="BaseStationParams.StanceFloorReach"/> above or below where it last did, and
    /// was put back on the floor the map has there.</summary>
    public int HeightsRegained { get; private set; }

    /// <summary>It stands far above or below where it last did: did a blow throw its height off? Is there a floor right at its feet where it
    /// stood last, on its own map or on another unit's? (In a pit there is none: the map has a hole there.)</summary>
    private List<double> FloorFromBefore(List<Vec3> feet)
    {
        var gaps = new List<double>();
        if (_sole is not double sole) return gaps;
        foreach (Vec3 foot in feet)
        {
            var at = new Vec3(foot.X, foot.Y, sole);
            double? floor = Nav.FloorAround(at, 0.12, _p.StanceFloorReach, prior: _p.StanceFloorPrior, spread: _p.StanceFloorSpread);
            for (int i = 0; floor is null && i < Others.Count; i++)
                floor = Others[i].Nav.FloorAround(at, 0.12, _p.StanceFloorReach, prior: _p.StanceFloorPrior, spread: _p.StanceFloorSpread);
            if (floor is double z) gaps.Add(z - foot.Z);
        }
        return gaps;
    }

    /// <summary>One look of a ranging sensor as it came in: from where, and where its rays ended.</summary>
    public event Action<Vec3, IReadOnlyList<Vec3>>? Looked;

    private void ShowLook(PlacedFrame f)
    {
        if (Looked is null) return;
        var pts = Mapper.FramePoints(f.Packet, f.Position, f.Attitude);
        Looked(f.Position + Mat3.FromQuat(f.Attitude) * f.Packet.MountPosition, pts.ConvertAll(x => x.Point));
    }

    private void ReceiveTof(TofPacket frame, double time)
    {
        FramesReceived++;
        _hops |= frame.StanceFoot is not null;
        Matcher m = Matcher;
        if (!_p.ScanMatch)
        {
            var placed = new PlacedFrame(frame, frame.EstimatedPosition, frame.EstimatedAttitude);
            MapInsert(placed);
            LastFrame = placed; LastReceiveTime = time;
            ShowLook(placed);
            if (FramesReceived % _p.Batch == 0) BatchDone(false);
            return;
        }
        if (frame.ResetCount != m.ResetCount)
        {
            if (_spin.Count > 0) FlushSpin(); // those frames belong to the old odometry
            if (m.ResetCount is not null) m.Restart(); // the robot was reset: its estimate restarted at the truth
            m.ResetCount = frame.ResetCount;
        }
        PlacedFrame fc = m.Correct(frame);
        m.RawBatch.Add(frame);
        LastFrame = fc; LastReceiveTime = time;
        ShowLook(fc);
        m.Batch.Add(fc);
        if (m.Batch.Count < _p.Batch) return;

        if (_relocate > 0)
        {
            // the odometry went through what was erased: where is it now?
            // (one look at one wall does not tell: everything since then together)
            _since.AddRange(m.RawBatch);
            var look = new List<TofPacket>(); // (some sixty of them do)
            for (int i = 0; i < _since.Count; i += 1 + _since.Count / 60) look.Add(_since[i]);
            if (m.Relocate(Nav, look, _before))
            {
                _relocate = 0;
                m.Batch.Clear(); m.RawBatch.Clear();
                Commit(new List<TofPacket>(_since), _since.ConvertAll(x => Matcher.RefineZ(Nav, m.Correct(x), -1)));
                _since.Clear();
                return;
            }
            if (--_relocate > 0) { m.Batch.Clear(); m.RawBatch.Clear(); return; }
            _since.Clear();
            for (int i = 0; i < m.Batch.Count; i++) m.Batch[i] = m.Correct(m.RawBatch[i]);
        }
        if (Seeking && _newest - _lidarLog[^1].Time < 0.5)
        {
            _heldBack.AddRange(m.RawBatch);
            m.Batch.Clear(); m.RawBatch.Clear();
            return;
        }
        if (_heldBack.Count > 0)
        {
            List<TofPacket> since = Held ? _heldBack.FindAll(x => Math.Abs(_sure - x.Wander) < Settled) : new List<TofPacket>(_heldBack);
            _heldBack.Clear();
            if (since.Count > 0) { var now = new List<TofPacket>(m.RawBatch); m.Batch.Clear(); m.RawBatch.Clear(); Commit(since, since.ConvertAll(m.Correct)); m.RawBatch.AddRange(now); }
        }
        MapCorrection before = m.Correction;
        if (Held && _wait.Count == 0 && _newest - _lidarLog[^1].Time > 0.5) Held = false; // (it is off)
        // it skidded: the frames before the last one were taken from elsewhere than the odometry says
        if (Held && _slid > 0.08 && m.RawBatch.Count > 1) m.RawBatch.RemoveRange(0, m.RawBatch.Count - 1);
        _slid = 0;
        List<PlacedFrame> fix = Held ? m.RawBatch.ConvertAll(m.Correct) : m.Register(Nav, m.RawBatch.ConvertAll(m.Correct));
        if (_p.StanceFloor) fix = StanceFloorFix(fix);
        if (_p.FrameZ) fix = fix.ConvertAll(x => Matcher.RefineZ(Nav, x, -1));
        var rawB = new List<TofPacket>(m.RawBatch);
        m.Batch.Clear(); m.RawBatch.Clear();
        if (_p.SpinScan && !(Held && _spin.Count == 0))
        {
            bool spinning = rawB.Exists(f => f.StanceFoot is not null && f.GyroRate > _p.SpinScanMinRate);
            if (spinning || (_spin.Count > 0 && rawB.Exists(f => f.StanceFoot is not null) && _spin.Count < _p.SpinScanMaxFrames / 2))
            {
                // spinning in place (or just stopped): the batch only moved the correction; its frames wait for the
                // whole turn
                if (_spin.Count == 0) m.BeginSpin(before);
                _spin.AddRange(rawB);
                _spinFix.AddRange(fix);
                if (_spin.Count >= _p.SpinScanMaxFrames) FlushSpin();
                else BatchDone(false);
                return;
            }
            if (_spin.Count > 0) FlushSpin();
        }
        Commit(rawB, fix);
    }

    private readonly List<TofPacket> _spin = new();
    private readonly List<PlacedFrame> _spinFix = new();

    /// <summary>Frames of the current spin not yet in the map (a preview until the turn is registered).</summary>
    public IReadOnlyList<PlacedFrame> PendingSpin => _spinFix;

    /// <summary>How far the held-back frames turned [rad] (the robot's own yaw, unwrapped).</summary>
    private double SpinTurn()
    {
        double turn = 0;
        for (int i = 1; i < _spin.Count; i++)
        {
            double d = _spin[i].EstimatedAttitude.Yaw - _spin[i - 1].EstimatedAttitude.Yaw;
            d -= 2 * Math.PI * Math.Round(d / (2 * Math.PI));
            turn += d;
        }
        return Math.Abs(turn);
    }

    /// <summary>
    /// Spin scans the base station trusts: the first one, and every later one that registered to them with enough
    /// information (or, where they do not reach, to the map). Spins register here first: unlike the map, which
    /// every frame updates and a drifting robot slowly redraws, these are never overwritten. Patrik's idea: overlapping
    /// scans snap together. Not in the reference (docs/LOCALIZATION.md).
    /// </summary>
    public Mapper? Anchors { get; private set; }
    public int AnchorScans { get; private set; }
    /// <summary>Path [m] at the last spin scan that was trusted.</summary>
    public double? LastSpinPath { get; private set; }

    /// <summary>The robot is back near a place it passed long ago and has not spun since: a scan spin here registers
    /// against the old scans and removes the drift (measured: 12-53 cm back to under 1 cm after a 10-16 m trip;
    /// docs/LOCALIZATION.md). The terminal asks the operator for it. Not in the reference.</summary>
    public bool SpinWanted => Matcher.LoopCandidatePath is double c && Matcher.Path - c < 0.8
                              && (LastSpinPath is not double s || s < c - 1.0);

    /// <summary>Registers the held-back spin as one scan and inserts it; a short turn goes in batch by batch.</summary>
    private void FlushSpin()
    {
        var raw = new List<TofPacket>(_spin);
        List<PlacedFrame> fix;
        if (SpinTurn() >= _p.SpinScanMinTurn)
        {
            Anchors ??= new Mapper(Bounds, 0.05, _p.ConeCarving) { Trust = Counts };
            bool trusted, anchored = false;
            if (AnchorScans == 0)
            {
                fix = raw.ConvertAll(Matcher.Correct);
                trusted = true;
            }
            else
            {
                fix = Matcher.RegisterSpin(Anchors, raw);
                trusted = Matcher.LastSpinApplied;
                anchored = trusted;
                if (!trusted && (Matcher.LastSpin?.Used ?? 0) < 60 && Nav.Count > 0)
                {
                    // the scan does not overlap any anchor: the map is the best reference there is
                    fix = Matcher.RegisterSpin(Nav, raw);
                    trusted = Matcher.LastSpinApplied;
                }
            }
            if (_p.StanceFloor) fix = StanceFloorFix(fix);
            if (_p.FrameZ) fix = fix.ConvertAll(x => Matcher.RefineZ(Nav, x, -1));
            _spin.Clear(); _spinFix.Clear();
            bool closed = Commit(raw, fix);
            if (trusted)
            {
                if (Matcher.Graph is not null) _anchorNodes.Add(Matcher.LastNode);
                if (closed && Matcher.Graph is not null) RebuildAnchors(); // the frames moved with the graph
                else foreach (PlacedFrame x in fix) Anchors.Insert(x.Packet, x.Position, x.Attitude);
                AnchorScans++;
                LastSpinPath = Matcher.Path;
            }
            if (anchored && Matcher.Graph is not null)
            {
                // the spin sits on the anchors: hold it there and let the path since the last anchor follow
                Matcher.AnchorLast(new PoseSigma(_p.AnchorSigmaXy, _p.AnchorSigmaXy, _p.AnchorSigmaYaw));
                ApplyGraph();
            }
            return;
        }
        fix = new List<PlacedFrame>(_spinFix);
        _spin.Clear(); _spinFix.Clear();
        Commit(raw, fix);
    }

    private readonly List<int> _anchorNodes = new();

    /// <summary>Solves the pose graph and moves the record and the unit; the maps follow, long ones some seconds later
    /// (<see cref="Shifting"/>). False: nothing has moved yet; it will with the next batch, or once the map being made is there.</summary>
    private bool ApplyGraph()
    {
        if (Shifting) { _solve = true; return false; }
        if (_p.LidarMatch && NavMap is null && Matcher.Log.Count >= AsideFrom)
        {
            PoseGraph solved = Matcher.Graph!.Copy();
            solved.Optimize();
            MapTransform[] lies = Matcher.Lie(solved);
            int from = FirstMoved(lies);
            if (MakeAside(lies, from, again: false))
            {
                // the small map takes a moment too: the next batch goes by it, and record and unit move then
                _making!.Solved = solved;
                _making.Meanwhile = BeginMeanwhile(lies, from, again: false);
                _solve = false;
                return false;
            }
        }
        Matcher.OptimizeGraph();
        int moved = _p.LidarMatch ? FirstMoved(Matcher.Lie(Matcher.Graph!)) : 0;
        Changed(moved <= Matcher.LastNode ? Matcher.NodeFrames(moved).First : Matcher.Log.Count);
        RebuildMaps(moved);
        Solved();
        MapRebuilt?.Invoke();
        BatchDone(true);
        return true;
    }

    private void Solved()
    {
        _solve = false;
        _solvedAt = Matcher.LastNode;
        _markErr.Clear();
        if (LastFrame is { } f) LastFrame = Matcher.Correct(f.Packet);
    }

    // ---- relays that know their place

    /// <summary>How far a unit was from where a relay in sight says it is, last time [m]; null: none seen yet.</summary>
    public double? MarkOff { get; private set; }
    public int MarksSeen { get; private set; }
    /// <summary>The relays it has measured so far, where they say they are.</summary>
    public IReadOnlyDictionary<int, Vec3> Marks => _markAt;
    private readonly SortedDictionary<int, Vec3> _markAt = new();
    private readonly Dictionary<int, int> _markNode = new();
    private int _markBad, _markFine = -1, _markGood = -1000, _solvedAt = -1000;
    /// <summary>The graph knows something new that the map does not show yet.</summary>
    private bool _solve;
    /// <summary>Nodes between two sights of one relay on record, and between two solves for them.</summary>
    private const int MarkNodes = 3, SolveNodes = 25;
    /// <summary>Sights that contradict each other are waited with for so many nodes (about 4 s): by then those from before a jump are gone.</summary>
    private const int ClearNodes = 12;
    /// <summary>So far off [m] (beside what the measurement itself may be off) the map is mended.</summary>
    private const double MarkSlack = 0.05;

    /// <summary>What the sights of the last nodes said it is off by, all together: noise evens out, a real error stays.</summary>
    private readonly List<(int Node, Vec3 Seen, Vec3 At, double Weight)> _markErr = new();

    /// <summary>Two relays in sight have just confirmed where it is and which way it faces (one alone does not tell the heading).</summary>
    internal bool Marked => Matcher.LastNode - _markGood < 12;

    private void ReceiveMarks(MarkPacket m)
    {
        if (!_p.ScanMatch || Matcher.Graph is not { } graph) return;
        int n = Matcher.LastNode;
        while (n > 0 && Matcher.Log[Matcher.NodeFrames(n).First].Frame.Time > m.Time) n--;
        if (n < 0 || Math.Abs(NodeTime(n) - m.Time) > 1.5) return; // (nothing on the map to hold it against)
        var (p, q) = Matcher.Correct(m);
        var here = new Pose4(p, q.Yaw);
        Pose4 step = Pose4.Between(graph[n], here);
        bool bad = false;
        double apart = 0;
        _markErr.RemoveAll(e => e.Node > n || e.Node < n - 8);
        foreach (MarkSight s in m.Sights)
        {
            MarksSeen++;
            _markAt[s.Id] = s.At;
            Vec3 at = p + Mat3.FromQuat(q) * s.Seen;
            double off = (at - s.At).Length; // (a drone gets its height wrong too)
            MarkOff = off;
            if (off > MarkSlack + 2 * s.Sigma) bad = true;
            foreach (MarkSight o in m.Sights) apart = Math.Max(apart, (o.At - s.At).Length);
            _markErr.Add((n, at, s.At, 1 / (s.Sigma * s.Sigma)));
            if (_markNode.TryGetValue(s.Id, out int was) && n - was < MarkNodes && was <= n) continue;
            _markNode[s.Id] = n;
            Vec3 seen = Pose4.Compose(step, Pose4.Between(here, new Pose4(at, here.Yaw))).P;
            _wary.Add((n, s.Id, s.At, seen, Math.Max(0.03, s.Sigma), null));
        }
        if (_p.Ranging) { RangesSeen += m.Ranges.Length; foreach (MarkRange s in m.Ranges) _markAt[s.Id] = s.At; }
        if (_p.Ranging && Trilaterate(m, p + Mat3.FromQuat(q) * m.Antenna) is { } fix)
        {
            Vec3 thought = p + Mat3.FromQuat(q) * m.Antenna;
            FixOff = MathUtil.Hypot(fix.At.X - thought.X, fix.At.Y - thought.Y);
            (Fixes, FixTime, FixRelays, FixSigma) = (Fixes + 1, m.Time, m.Ranges.Length + m.Sights.Length, fix.Sigma);
            if (FixOff > MarkSlack + 2 * fix.Sigma) bad = true;
            _markErr.Add((n, thought, fix.At, 1 / (fix.Sigma * fix.Sigma)));
            // only together do they go into the graph: one or two leave a way to give in, and the turn gives in first (15 deg in a corridor)
            foreach (MarkRange s in m.Ranges)
            {
                if (_markNode.TryGetValue(s.Id, out int was) && n - was < MarkNodes && was <= n) continue;
                _markNode[s.Id] = n;
                // (where the antenna is as seen from the node: its body turns and leans with it)
                _wary.Add((n, s.Id, s.At, Pose4.Compose(step, Pose4.Between(here, new Pose4(thought, here.Yaw))).P, s.Sigma, s.Distance));
            }
        }
        else if (m.Sights.Length == 0) return; // (one or two distances do not say where it is)
        double ex = 0, ey = 0, w = 0;
        foreach (var e in _markErr) { ex += (e.At.X - e.Seen.X) * e.Weight; ey += (e.At.Y - e.Seen.Y) * e.Weight; w += e.Weight; }
        bool drifted = _markErr.Count >= 4 && MathUtil.Hypot(ex, ey) / w > MarkSlack + 2 / Math.Sqrt(w);
        if (!bad && !drifted)
        {
            _markBad = 0;
            _markFine = n;
            if (apart > 1.5) _markGood = n;
            Trust(0);
        }
        else if (++_markBad >= 2)
        {
            int cut = Slip(Math.Min(_markFine + 1, n), n);
            if (Astray(out bool clear) is { } move)
            {
                _markBad = 0;
                Trust(cut);
                MoveFrom(cut, move);
            }
            else if (clear || n - _markFine > ClearNodes)
            {
                // it drifted, or one relay is all there is; what still contradicts itself is from about a jump
                _markBad = 0;
                Trust(clear ? 0 : cut);
                _solve = true;
            }
        }
    }

    /// <summary>Distances measured, and places found from three or more of them.</summary>
    public int RangesSeen { get; private set; }
    public int Fixes { get; private set; }
    /// <summary>The last such place: when, from how many relays, how sure it is and how far from it the unit was thought to be [m].</summary>
    public double FixTime { get; private set; } = double.NegativeInfinity;
    public int FixRelays { get; private set; }
    public double FixSigma { get; private set; }
    public double FixOff { get; private set; }

    /// <summary>The place from the distances to three relays or more, as satellite navigation does it. Relays on a floor say little about the
    /// height, so that is held to what is believed. Null: too few, in a line, or two places fit and neither is near.</summary>
    private static (Vec3 At, double Sigma)? Trilaterate(MarkPacket m, Vec3 thought)
    {
        var l = new List<(Vec3 At, double D, double W)>();
        foreach (MarkRange r in m.Ranges) l.Add((r.At, r.Distance, 1 / (r.Sigma * r.Sigma)));
        foreach (MarkSight s in m.Sights) l.Add((s.At, (s.Seen - m.Antenna).Length, 1 / (0.03 * 0.03)));
        if (l.Count < 3 || m.Ranges.Length == 0) return null; // (relays close by say more by themselves)
        const double height = 0.15;
        Vec3 mid = Vec3.Zero;
        foreach (var r in l) mid += r.At * (1.0 / l.Count);
        var found = new List<(Vec3 At, double Sigma, double Off)>();
        for (int k = 0; k <= 8; k++)
        {
            Vec3 x = k == 0 ? thought : new Vec3(mid.X + 4 * Math.Cos(k * Math.PI / 4), mid.Y + 4 * Math.Sin(k * Math.PI / 4), thought.Z);
            double sigma = 0, off = 0;
            bool ok = false;
            for (int it = 0; it < 15; it++)
            {
                double xx = 0, xy = 0, yy = 0, bx = 0, by = 0;
                off = 0;
                // (the height goes into the distances only slantwise: it widens their error instead of being solved for)
                foreach (var (at, d, w0) in l)
                {
                    Vec3 v = x - at;
                    double far = Math.Max(0.05, v.Length), r = far - d, slant = height * v.Z / far, w = 1 / (1 / w0 + slant * slant);
                    double ax = v.X / far, ay = v.Y / far;
                    xx += w * ax * ax; xy += w * ax * ay; yy += w * ay * ay;
                    bx -= w * ax * r; by -= w * ay * r;
                    off += r * r;
                }
                double det = xx * yy - xy * xy;
                if (det < 1e-3 * (xx + yy) * (xx + yy)) { ok = false; break; }
                double dx = (yy * bx - xy * by) / det, dy = (xx * by - xy * bx) / det, step = MathUtil.Hypot(dx, dy);
                if (step > 2) (dx, dy) = (dx * 2 / step, dy * 2 / step);
                x = new Vec3(x.X + dx, x.Y + dy, x.Z);
                sigma = Math.Sqrt((xx + yy) / det);
                ok = true;
                if (step < 1e-4) break;
            }
            off = Math.Sqrt(off / l.Count);
            if (!ok || sigma > 0.3 || off > 0.15 || found.Exists(f => (f.At - x).Length < 0.3)) continue;
            found.Add((x, sigma, off));
        }
        if (found.Count == 0) return null;
        found.Sort((a, b) => (a.At - thought).Length.CompareTo((b.At - thought).Length));
        // relays nearly in a line do not tell their two sides apart: only what is believed does
        if (found.Count > 1 && (found[0].At - thought).Length > 0.3 * (found[1].At - thought).Length) return null;
        return (found[0].At, found[0].Sigma);
    }

    /// <summary>Sights that did not fit and are not in the graph yet. When it was thrown some of them hang on a node from before
    /// that, turned by all that it was thrown: they would pull the graph out of shape.</summary>
    private readonly List<(int Node, int Id, Vec3 At, Vec3 Seen, double Sigma, double? Range)> _wary = new();

    /// <summary>The waiting sights go into the graph, those from before node <paramref name="from"/> do not.</summary>
    private void Trust(int from)
    {
        foreach (var s in _wary)
        {
            if (s.Node >= from && s.Range is { } d)
            {
                Matcher.Graph!.AddRange(s.Node, s.At, s.Seen, d, s.Sigma);
                double off = (Pose4.Compose(Matcher.Graph[s.Node], new Pose4(s.Seen, 0)).P - s.At).Length - d;
                if (Math.Abs(off) > MarkSlack + 2 * s.Sigma) _solve = true;
            }
            else if (s.Node >= from) Matcher.Graph!.AddSight(s.Node, s.At, s.Seen, s.Sigma);
            else if (_markNode.TryGetValue(s.Id, out int at) && at == s.Node) _markNode.Remove(s.Id);
        }
        _wary.Clear();
    }

    /// <summary>It is far off (it fell, it was knocked about): the move that puts it right, from the last sights. One relay
    /// alone gives the shift, two the turn too. Done at once and as one piece: it is a jump, or its wheels spin and it slides on
    /// while a solve is still under way.</summary>
    /// <param name="clear">The sights agree with each other.</param>
    private MapMove? Astray(out bool clear)
    {
        clear = false;
        double w = 0, apart = 0;
        Vec3 a = default, b = default;
        foreach (var e in _markErr)
        {
            (a, b, w) = (a + e.Seen * e.Weight, b + e.At * e.Weight, w + e.Weight);
            foreach (var o in _markErr) apart = Math.Max(apart, (o.At - e.At).Length);
        }
        if (_markErr.Count < 4) return null;
        (a, b) = (a * (1 / w), b * (1 / w));
        double c = 0, s = 0, spread = 0;
        foreach (var e in _markErr)
        {
            Vec3 p = e.Seen - a, q = e.At - b;
            spread += e.Weight * (q.X * q.X + q.Y * q.Y);
            c += e.Weight * (p.X * q.X + p.Y * q.Y);
            s += e.Weight * (p.X * q.Y - p.Y * q.X);
        }
        // relays that stand close together tell the turn too, if it is a large one for how well they were measured
        double turn = Math.Atan2(s, c), left = 0, unsure = spread > 0 ? 1 / Math.Sqrt(spread) : double.PositiveInfinity;
        if (apart < 1.5 && (unsure > 4 * MathUtil.Deg || Math.Abs(turn) < 4 * unsure)) turn = 0;
        Vec3 turned = new(Math.Cos(turn) * a.X - Math.Sin(turn) * a.Y, Math.Sin(turn) * a.X + Math.Cos(turn) * a.Y, 0);
        var move = new MapMove(new Vec3(b.X - turned.X, b.Y - turned.Y, b.Z - a.Z), turn);
        foreach (var e in _markErr) { Vec3 d = move.Apply(e.Seen) - e.At; left += e.Weight * Vec3.Dot(d, d); }
        double far = 0;
        foreach (var e in _markErr) { Vec3 d = move.Apply(e.Seen) - e.Seen; far = Math.Max(far, d.Length); }
        clear = Math.Sqrt(left / w) < 0.15;
        return clear && (far > 0.35 || Math.Abs(turn) > 8 * MathUtil.Deg) ? move : null;
    }

    /// <summary>Where between two nodes it most likely lost its place: where it leaned or was moved most.</summary>
    private int Slip(int from, int to)
    {
        int cut = from;
        double most = -1;
        for (int i = Math.Max(1, from); i <= to; i++)
        {
            Pose4 step = Pose4.Between(Matcher.Graph![i - 1], Matcher.Graph[i]);
            double much = Lean(i) + Math.Abs(step.Yaw) + MathUtil.Hypot(step.P.X, step.P.Y);
            if (much > most) (most, cut) = (much, i);
        }
        return cut;
    }

    private double NodeTime(int n)
    {
        var (first, count) = Matcher.NodeFrames(n);
        return Matcher.Log[first + count - 1].Frame.Time;
    }

    // ---- the map as it was at some points of the record, so that not all of it has to be made again when only its end moved

    private readonly List<(int Nodes, Mapper Map, MapTransform[] Placed)> _saves = new();
    /// <summary>Graph nodes between two saves (about 15 s).</summary>
    private const int SaveEvery = 40;

    private void KeepMap()
    {
        if (!_p.LidarMatch || NavMap is not null || Matcher.Graph is null || _making is not null) return;
        int nodes = Matcher.LastNode + 1;
        if (nodes - (_saves.Count > 0 ? _saves[^1].Nodes : 0) < SaveEvery) return;
        var placed = new MapTransform[nodes];
        for (int i = 0; i < nodes; i++) placed[i] = Matcher.Log[Matcher.NodeFrames(i).First].T;
        _saves.Add((nodes, Map.Clone(), placed));
        // the older, the fewer: going back costs at most about as much again as what moved
        for (int i = _saves.Count - 2; i >= 1; i--)
            if (_saves[i + 1].Nodes - _saves[i - 1].Nodes < 0.8 * (nodes - _saves[i - 1].Nodes)) _saves.RemoveAt(i);
        if (_saves.Count > 1 && _saves[0].Nodes < 0.3 * nodes) _saves.RemoveAt(0); // (hardly less than all of it again)
    }

    // ---- a long map made anew beside everything else

    /// <summary>A map in the making (<see cref="Meanwhile"/> serves until it is there).</summary>
    private sealed class Making
    {
        public required System.Threading.Tasks.Task<Mapper> Map;
        public required System.Threading.Tasks.Task<Scans> Scans;
        /// <summary>From which node on it was made, the nodes and frames on record then, the lidar packets it has.</summary>
        public required int Moved, Nodes, Frames;
        /// <summary>Frames put on it.</summary>
        public required int Remade;
        public required HashSet<LidarPacket> Has;
        /// <summary>The laser frames it has.</summary>
        public required HashSet<LaserPacket> Lines;
        /// <summary>A solved graph the record has still to follow, and the small map for then.</summary>
        public PoseGraph? Solved;
        public Meanwhile? Meanwhile;
        public int Batches;
        /// <summary>When it was begun [s].</summary>
        public required double Begun;
    }

    private Making? _making;
    /// <summary>When more frames than this have moved, the map is made on another thread.</summary>
    public int AsideFrom { get; init; } = 1200;
    /// <summary>Maps made that way so far.</summary>
    public int MadeAside { get; private set; }
    /// <summary>It takes over after so many batches (about 5 s), and one more for every so many frames on it, however fast the
    /// computer is: a run is the same every time.</summary>
    private const int AsideBatches = 12, AsideFrames = 800;
    /// <summary>A batch takes about so long, at least [s].</summary>
    internal const double BatchTime = 0.35;

    /// <summary>Starts a map on which the nodes lie at <paramref name="lies"/>, those before <paramref name="moved"/> as now. False:
    /// that is so little that it is done at once.</summary>
    /// <param name="again">Scans that fitted nowhere count again: it is known now where they belong.</param>
    private bool MakeAside(MapTransform[] lies, int moved, bool again)
    {
        int k = _saves.Count - 1;
        while (k >= 0 && _saves[k].Nodes > moved) k--;
        Mapper? save = k >= 0 ? _saves[k].Map : null;
        int node = k >= 0 ? _saves[k].Nodes : 0, from = node <= Matcher.LastNode ? Matcher.NodeFrames(node).First : Matcher.Log.Count;
        if (Matcher.Log.Count - from < AsideFrom) return false;
        var frames = new List<PlacedFrame>(Matcher.Log.Count - from);
        for (; node <= Matcher.LastNode; node++)
        {
            var (first, count) = Matcher.NodeFrames(node);
            for (int i = first; i < first + count; i++) frames.Add(Matcher.Place(new Matcher.LogEntry(Matcher.Log[i].Frame, 0, Matcher.Log[i].Dz) { T = lies[node] }));
        }
        var scans = new List<(LidarPacket, Vec3, Quat)>(_lidarLog.Count);
        var has = new HashSet<LidarPacket>(_lidarLog.Count, ReferenceEqualityComparer.Instance);
        double end = Matcher.Log[^1].Frame.Time;
        int at = 0;
        foreach (LidarPacket d in _lidarLog)
        {
            if (d.Time >= end) continue;
            if ((!again && _loose.Contains(d)) || (_wait.Count > 0 && _wait.Contains(d))) continue;
            while (at < Matcher.Log.Count - 1 && Matcher.Log[at].Frame.Time < d.Time) at++;
            MapTransform t = lies[Matcher.NodeOf(at)];
            var (p, q) = Matcher.Apply(t.T, t.Theta, d.EstimatedPosition, d.EstimatedAttitude, d.AppliedCorrection);
            scans.Add((d, p, q));
            has.Add(d);
        }
        var lines = new List<(LaserPacket, Vec3, Quat)>(_laserLog.Count);
        var drawn = new HashSet<LaserPacket>(_laserLog.Count, ReferenceEqualityComparer.Instance);
        foreach (LaserPacket l in _laserLog)
        {
            if (l.Time >= end) continue;
            MapTransform t = lies[NodeAt(l.Time)];
            var (p, q) = Matcher.Apply(t.T, t.Theta, l.EstimatedPosition, l.EstimatedAttitude, l.AppliedCorrection);
            lines.Add((l, p, q));
            drawn.Add(l);
        }
        double fine = Laser.Resolution;
        if (_making is { Solved: not null }) _solve = true; // (that has not moved yet: it is solved again)
        _making = new Making
        {
            Begun = Now, Remade = frames.Count, Moved = moved, Nodes = Matcher.LastNode + 1, Frames = Matcher.Log.Count, Has = has, Lines = drawn,
            Map = System.Threading.Tasks.Task.Run(() =>
            {
                Mapper map = save?.Clone(apart: true) ?? NewMap();
                foreach (PlacedFrame g in frames) map.Insert(g.Packet, g.Position, g.Attitude);
                return map;
            }),
            Scans = System.Threading.Tasks.Task.Run(() => PutScans(scans, lines, fine)),
        };
        return true;
    }

    /// <summary>The new map takes over when it is time, the small one before it. True: one did.</summary>
    private bool TakeOver()
    {
        if (_making is not { } m) return false;
        m.Batches++;
        if (m.Meanwhile is { } small)
        {
            Matcher.TakeGraph(m.Solved!); // (what came in since hangs on as it is)
            Changed(m.Moved <= Matcher.LastNode ? Matcher.NodeFrames(m.Moved).First : Matcher.Log.Count);
            Solved();
            Serve(small, m.Moved);
            (m.Meanwhile, m.Solved) = (null, null);
            return true;
        }
        int due = AsideBatches + m.Remade / AsideFrames;
        if (m.Batches < due || Now - m.Begun < due * BatchTime) return false; // (what a link that was lost held back comes in all at once)
        Mapper map = m.Map.Result;
        Scans scans = m.Scans.Result;
        _making = null;
        while (_saves.Count > 0 && _saves[^1].Nodes > m.Moved) _saves.RemoveAt(_saves.Count - 1);
        for (int i = m.Frames; i < Matcher.Log.Count; i++) { PlacedFrame g = Matcher.Place(Matcher.Log[i]); map.Insert(g.Packet, g.Position, g.Attitude); }
        Map = map;
        _whole = null;
        _between.Clear();
        MapGeneration++;
        scans.Laser.Follow(Laser);
        scans.Sweeps.Follow(Sweeps);
        (Laser, Sweeps, Surfaces) = (scans.Laser, scans.Sweeps, scans.Surfaces);
        foreach (LaserPacket l in _laserLog)
        {
            if (m.Lines.Contains(l)) continue;
            var (p, q) = PlaceAt(l);
            foreach (Vec3 v in LaserMap.Triangulate(l, p, q)) Laser.Add(v);
        }
        foreach (LidarPacket d in _lidarLog)
        {
            if (m.Has.Contains(d) || _loose.Contains(d) || (_wait.Count > 0 && _wait.Contains(d))) continue;
            var (p, q) = PlaceAt(d);
            Vec3[] pts = d.Place(p, q);
            Sweep(d, pts);
            AddSurfaces(d, pts);
        }
        RebuildAnchors();
        RebuildGauge();
        if (_ownNodes > m.Moved) _own = null;
        MadeAside++;
        MapRebuilt?.Invoke();
        BatchDone(true);
        return true;
    }

    /// <summary>The first graph node that a solved graph has moved noticeably since the last save (a tenth of a cell).</summary>
    private int FirstMoved(MapTransform[] lies)
    {
        if (_saves.Count == 0) return 0;
        MapTransform[] was = _saves[^1].Placed;
        for (int i = 0; i < was.Length; i++)
        {
            MapTransform now = lies[i];
            if ((now.T - was[i].T).Length > 0.005 || Math.Abs(Pose4.Wrap(now.Theta - was[i].Theta)) > 3e-4) return i;
        }
        return was.Length;
    }

    /// <param name="moved">The first graph node that lies elsewhere now (0: maybe all of them).</param>
    private void RebuildMaps(int moved = 0)
    {
        if (_making is { Solved: not null }) _solve = true; // (it has not moved yet)
        _making = null; // (out of date)
        while (_saves.Count > 0 && _saves[^1].Nodes > moved) _saves.RemoveAt(_saves.Count - 1);
        Mapper map = _saves.Count > 0 ? _saves[^1].Map.Clone() : NewMap();
        int from = _saves.Count == 0 ? 0 : _saves[^1].Nodes <= Matcher.LastNode ? Matcher.NodeFrames(_saves[^1].Nodes).First : Matcher.Log.Count;
        // (the two have nothing in common but the record, which neither changes)
        System.Threading.Tasks.Parallel.Invoke(() =>
        {
            for (int i = from; i < Matcher.Log.Count; i++)
            {
                PlacedFrame g = Matcher.Place(Matcher.Log[i]);
                map.Insert(g.Packet, g.Position, g.Attitude);
            }
        }, RebuildLaser);
        Map = map;
        _whole = null;
        _between.Clear();
        MapGeneration++;
        NewNav();
        if (NavMap is not null)
            foreach (Matcher.LogEntry e in Matcher.Log)
            {
                PlacedFrame g = Matcher.Place(e);
                NavMap.Insert(g.Packet, g.Position, g.Attitude);
            }
        RebuildAnchors();
        RebuildGauge();
        if (_ownNodes > moved) _own = null;
    }

    /// <summary>The anchor map from the anchor spins at their current placement (graph mode).</summary>
    private void RebuildAnchors()
    {
        if (Anchors is null || Matcher.Graph is null) return;
        var a = new Mapper(Bounds, 0.05, _p.ConeCarving) { Trust = Counts };
        foreach (int node in _anchorNodes)
        {
            var (first, count) = Matcher.NodeFrames(node);
            for (int k = first; k < first + count; k++)
            {
                PlacedFrame g = Matcher.Place(Matcher.Log[k]);
                a.Insert(g.Packet, g.Position, g.Attitude);
            }
        }
        Anchors = a;
    }

    /// <summary>Loop closure check, then insert and record; true if a loop closed (the maps were rebuilt).
    /// Reference: the tail of <c>base_receive</c>.</summary>
    private bool Commit(List<TofPacket> rawB, List<PlacedFrame> fix)
    {
        Matcher m = Matcher;
        if (_p.LoopClose && !Held && m.TryLoop(fix) is MatchResult lr)
        {
            m.Record(rawB, fix);
            if (m.Graph is not null)
            {
                m.AddLoopEdge(lr);
                if (ApplyGraph()) return true;
                foreach (PlacedFrame x in fix) MapInsert(x);
                BatchDone(false);
                Committed?.Invoke();
                return false;
            }
            Map = m.CloseLoop(lr);
            MapGeneration++;
            NewNav();
            if (NavMap is not null)
                foreach (Matcher.LogEntry e in m.Log)
                {
                    PlacedFrame g = Matcher.Place(e);
                    NavMap.Insert(g.Packet, g.Position, g.Attitude);
                }
            MapRebuilt?.Invoke();
            BatchDone(true);
            return true;
        }
        foreach (PlacedFrame x in fix) MapInsert(x);
        m.Record(rawB, fix);
        Lay();
        if (_wary.Count > 0 && m.LastNode - _wary[^1].Node > ClearNodes)
        {
            // the relays went out of sight before it was clear
            (_markBad, _solve) = (0, true);
            Trust(Slip(Math.Min(_markFine + 1, _wary[^1].Node), _wary[^1].Node));
        }
        if (TakeOver() || (_solve && _making is null && m.LastNode - _solvedAt >= SolveNodes && ApplyGraph()))
        {
            Committed?.Invoke();
            return true;
        }
        KeepMap();
        BatchDone(false);
        Committed?.Invoke();
        return false;
    }
}
