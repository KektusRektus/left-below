using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Sim.Radio;

/// <summary>Where a hop's signal comes from: received power [dBm], obstruction loss [dB], distance [m].</summary>
public readonly record struct HopLoss(double Rssi, double Obstruction, double Distance);

/// <summary>One hop of the way a unit's packets take: the node they reach (0 = base station, i = relay i - 1, own ones first,
/// then <see cref="RadioLink.SharedRelays"/>, <see cref="RadioLink.Mates"/>, <see cref="RadioLink.WiredNode"/>) and the
/// signal it hears [dBm].</summary>
public readonly record struct RadioHop(int Node, double Rssi);

/// <summary>Another unit as a node of the mesh: its radio, its antenna, and what the place it is in takes away [dB].</summary>
public readonly record struct RadioMate(RadioLink Link, Vec3 At, double Loss);

/// <summary>
/// The robot's radio link to the base station (optionally through relays): log-distance path loss plus the solid
/// material on the line of sight, slow fading, packet error rate from RSSI, one packet in the air at a time with
/// retries and store-and-forward. Owns its random stream. Reference: <c>class Link</c>.
/// </summary>
public sealed partial class RadioLink
{
    private sealed class Entry
    {
        public required Packet Packet;
        public double? Backoff;
    }

    private sealed class InFlight
    {
        public required Entry Entry;
        public required double Done;
        public required int Tries;
    }

    private readonly LinkParams _p;
    private readonly ITerrain _terrain;
    private readonly Rng _rng;
    private readonly LinkedList<Entry> _queue = new();
    private readonly Queue<(double T, int Bytes)> _rxLog = new();
    private InFlight? _inflight;
    private int _relayVersionSeen = -1;
    private double[] _nodeBest = [];
    private Vec3[] _nodes = [];
    private int[] _nodeNext = [];
    private double[] _nodeHears = [];
    private Dictionary<(Vec3, Vec3), double> _traced = new();
    private double _firstHop = -40;
    private int _lastNode = -1, _lastVersion = -1;
    private Vec2 _lastAt;

    public RadioLink(LinkParams p, ITerrain terrain, Rng rng, Vec2 basePosition)
    {
        _p = p;
        _terrain = terrain;
        _rng = rng;
        BasePosition = LastAntenna = basePosition;
    }

    public LinkParams Params => _p;
    public Vec2 BasePosition { get; }
    /// <summary>A second antenna of the base station, on a cable further in (null: none). Whichever hears better counts.</summary>
    public Vec2? SecondAntenna { get; init; }
    /// <summary>The antenna that hears <paramref name="from"/> better, and how well.</summary>
    private HopLoss ToBase(Vec3 from, bool lowEnd, out Vec3 at)
    {
        Vec3 Top(Vec2 p) => new(p.X, p.Y, _terrain.Height(p.X, p.Y) + _p.BaseAntennaHeight);
        at = Top(BasePosition);
        HopLoss h = Hop(from, at, lowEnd);
        if (SecondAntenna is not { } more) return h;
        Vec3 other = Top(more);
        HopLoss h2 = Hop(from, other, lowEnd);
        if (h2.Rssi <= h.Rssi) return h;
        at = other;
        return h2;
    }
    /// <summary>The base station's antenna the way ends at now.</summary>
    public Vec2 LastAntenna { get; private set; }
    /// <summary>Radio relays dropped by the robot (antenna positions). Bump <see cref="RelayVersion"/> after a change.</summary>
    public List<Vec3> Relays { get; } = new();
    public int RelayVersion { get; set; }

    /// <summary>Which radio of its floor this is.</summary>
    public int Number { get; internal set; }
    /// <summary>What the <paramref name="index"/>-th relay it dropped is called in a <see cref="MarkPacket"/>.</summary>
    public int MarkId(int index) => 256 * Number + index;

    /// <summary>Relays still carried by the robot.</summary>
    public int RelaysLeft => _p.MaxRelays + _more - Relays.Count;
    private int _more;
    /// <summary>It takes new ones for those it dropped.</summary>
    /// <returns>How many.</returns>
    internal int Restock()
    {
        int n = Math.Max(0, _p.MaxRelays - RelaysLeft);
        _more += n;
        return n;
    }
    /// <summary>Sets how many it still carries (it came from another floor).</summary>
    internal void Stock(int left) => _more += left - RelaysLeft;

    /// <summary>The robot drops a relay where it stands (antenna 6 cm above the ground); false when none are left.
    /// Reference: <c>Sim.dropRelay</c>.</summary>
    public bool DropRelay(Vec3 robotPosition)
    {
        if (RelaysLeft <= 0) return false;
        Relays.Add(new Vec3(robotPosition.X, robotPosition.Y, _terrain.Height(robotPosition.X, robotPosition.Y) + 0.06));
        RelayVersion++;
        return true;
    }
    private Vec3[] _shared = [];
    /// <summary>Relays the other units dropped: one network, so they carry this unit too.</summary>
    public IReadOnlyList<Vec3> SharedRelays => _shared;
    /// <summary>What carries the signal now, for the terminal: "R3", or "R2 of another unit".</summary>
    public bool ViaShared => Via > Relays.Count && Via <= Relays.Count + _shared.Length;
    internal void SetShared(List<Vec3> relays)
    {
        if (_shared.AsSpan().SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(relays))) return;
        _shared = relays.ToArray();
        RelayVersion++;
    }
    private RadioMate[] _mates = [];
    /// <summary>The other running units on the floor: every one passes on what it hears, like a relay on legs.</summary>
    public IReadOnlyList<RadioMate> Mates => _mates;
    /// <summary>The unit whose radio carries the signal on; null when it is none.</summary>
    public RadioMate? ViaMate => Via - 1 - Relays.Count - _shared.Length is >= 0 and var k && k < _mates.Length ? _mates[k] : null;
    internal void SetMates(List<RadioMate> mates)
    {
        bool same = mates.Count == _mates.Length;
        for (int i = 0; same && i < _mates.Length; i++)
            same = ReferenceEquals(mates[i].Link, _mates[i].Link) && (mates[i].At - _mates[i].At).Length < 0.25 && Math.Abs(mates[i].Loss - _mates[i].Loss) < 2;
        if (same) return;
        _mates = mates.ToArray();
        RelayVersion++;
    }
    /// <summary>The unit hangs on a fibre back to the base: nothing gets in the way of that.</summary>
    public bool Wired { get; internal set; }
    /// <summary>Antenna of another unit that hangs on a fibre (null: none): as good as the base station itself.</summary>
    public Vec3? WiredNode { get; private set; }
    internal void SetWiredNode(Vec3? at)
    {
        if (at is null == WiredNode is null && (at is null || (at.Value - WiredNode!.Value).Length < 0.25)) return;
        WiredNode = at;
        RelayVersion++;
    }
    /// <summary>The signal goes through the other unit's fibre.</summary>
    public bool ViaWired => WiredNode is not null && Via == Relays.Count + _shared.Length + _mates.Length + 1 || ViaMate is { Link.Wired: true };
    /// <summary>Until this time the channel is jammed (something very close to the antenna).</summary>
    public double JamUntil { get; set; }
    /// <summary>Somebody on the unit's own channel asks who it is: when they open fire, and when this was heard last.</summary>
    public (double FireAt, double Heard)? Challenge { get; internal set; }
    /// <summary>What the place takes away [dB] (a radio shadow; 0 = nothing).</summary>
    public double ExtraLoss { get; set; }

    /// <summary>Called at the base station side for every packet that arrived, with the arrival time.</summary>
    public Action<Packet, double>? Delivered { get; set; }

    public double Rssi { get; private set; } = -40;
    public double Fade { get; private set; }
    public double ObstructionLoss { get; private set; }
    public double Distance { get; private set; }
    /// <summary>Packet error rate at the current RSSI.</summary>
    public double PacketErrorRate { get; private set; }
    /// <summary>Node the signal goes through: 0 = base station, i = relay i - 1.</summary>
    public int Via { get; private set; }
    public double Latency { get; private set; }
    /// <summary>Time the robot last saw an acknowledgement [s] (-9 = never).</summary>
    public double LastAckTime { get; private set; } = -9;
    public int Transmitted { get; private set; }
    public int Received { get; private set; }
    public int Lost { get; private set; }
    public int Retries { get; private set; }
    public long BytesReceived { get; private set; }
    public double AirTime { get; private set; }
    public int Queued => _queue.Count;
    private double _busyUntil;

    /// <summary>One radio hop. Reference: <c>Link.hopLoss</c>.</summary>
    public HopLoss Hop(Vec3 a, Vec3 b, bool lowEnd)
    {
        double d = Math.Max(0.3, (a - b).Length);
        double blocked = 0;
        int n = (int)Math.Ceiling(d / 0.05);
        for (int i = 1; i < n; i++)
        {
            double t = (double)i / n;
            if (_terrain.SolidAt(new Vec3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t))) blocked += d / n;
        }
        double obs = Math.Min(_p.MaxObstructionLoss, blocked * _p.WallLossPerMetre + (blocked > 0 ? 6 : 0)) + (lowEnd ? 4 : 0);
        return new HopLoss(_p.TxPower + 2 + 2 - (40 + 10 * _p.PathLossExponent * Math.Log10(d)) - obs, obs, d);
    }

    private double Clear(double d) => _p.TxPower + 4 - (40 + 10 * _p.PathLossExponent * Math.Log10(Math.Max(0.3, d)));

    /// <summary>New channel state for the robot at <paramref name="robotPosition"/> (truth: physics decides).
    /// Reference: <c>Link.updateChannel</c> (every 50 ms).</summary>
    public void UpdateChannel(double time, Vec3 robotPosition)
    {
        Vec3 a = robotPosition + new Vec3(0, 0, 0.08);
        if (_relayVersionSeen != RelayVersion || _nodes.Length == 0)
        {
            // relay chain: best bottleneck signal from each node back to the base (links between nodes are cached)
            _relayVersionSeen = RelayVersion;
            var nodes = new List<Vec3> { new(BasePosition.X, BasePosition.Y, _terrain.Height(BasePosition.X, BasePosition.Y) + _p.BaseAntennaHeight) };
            nodes.AddRange(Relays);
            nodes.AddRange(_shared);
            int mates = nodes.Count;
            foreach (RadioMate u in _mates) nodes.Add(u.At);
            if (WiredNode is { } wired) nodes.Add(wired);
            int m = nodes.Count;
            var best = new double[m];
            Array.Fill(best, -999);
            var next = new int[m];
            best[0] = 99;
            if (WiredNode is not null) best[m - 1] = 99;
            var l = new double[m, m];
            // (units move, relays do not: what is between two places looked at before need not be traced again)
            var traced = new Dictionary<(Vec3, Vec3), double>();
            double Between(Vec3 from, Vec3 to)
            {
                if (!_traced.TryGetValue((from, to), out double v)) v = to == nodes[0] ? ToBase(from, true, out _).Rssi : from == nodes[0] ? ToBase(to, true, out _).Rssi : Hop(from, to, true).Rssi;
                return traced[(from, to)] = v;
            }
            double Loss(int i) => i >= mates && i < mates + _mates.Length ? _mates[i - mates].Loss : 0;
            for (int i = 0; i < m; i++)
                for (int j = 0; j < m; j++) l[i, j] = i == j ? 99 : Between(nodes[i], nodes[j]) - Loss(i) - Loss(j);
            _traced = traced;
            for (int it = 0; it < m; it++)
                for (int i = 1; i < m; i++)
                    for (int j = 0; j < m; j++)
                        if (i != j && Math.Min(best[j], l[i, j]) is var through && through > best[i])
                        {
                            best[i] = through;
                            next[i] = j;
                        }
            _nodes = nodes.ToArray();
            _nodeBest = best;
            _nodeNext = next;
            _nodeHears = new double[m];
            for (int i = 0; i < m; i++) _nodeHears[i] = l[i, next[i]];
        }
        bool ground = robotPosition.Z - _terrain.Height(robotPosition.X, robotPosition.Y) < 0.4;
        double bestR = -999, hears = -999;
        int via = 0;
        HopLoss h0 = default;
        for (int i = 0; i < _nodes.Length; i++)
        {
            // even with nothing in the way it could not beat what there is: no need to trace the walls
            // (another unit and the end of its fibre are one antenna: then it is the fibre)
            double more = WiredNode is not null && i == _nodes.Length - 1 ? 3 : 0;
            if (i > 0 && Math.Min(_nodeBest[i], Clear((a - _nodes[i]).Length)) + more <= bestR) continue;
            Vec3 heard = default;
            HopLoss h = i == 0 ? ToBase(a, ground, out heard) : Hop(a, _nodes[i], ground);
            if (i == 0) LastAntenna = new Vec2(heard.X, heard.Y);
            int u = i - 1 - Relays.Count - _shared.Length;
            if (u >= 0 && u < _mates.Length) h = h with { Rssi = h.Rssi - _mates[u].Loss };
            double v = Math.Min(h.Rssi, _nodeBest[i]);
            if (i == 0) h0 = h;
            if (v + more > bestR)
            {
                bestR = v;
                via = i;
                hears = h.Rssi;
            }
        }
        if (via != 0 && SecondAntenna is not null)
        {
            int last = via;
            for (int k = 0; k < _nodes.Length && _nodeNext[last] != 0 && last != 0; k++) last = _nodeNext[last];
            if (last != _lastNode || _relayVersionSeen != _lastVersion) { ToBase(_nodes[last], true, out Vec3 end); _lastAt = new Vec2(end.X, end.Y); }
            (_lastNode, _lastVersion) = (last, _relayVersionSeen);
            LastAntenna = _lastAt;
        }
        Fade = Fade * 0.98 + _rng.NextGaussian() * _p.FadingSigma * Math.Sqrt(1 - 0.98 * 0.98);
        ObstructionLoss = h0.Obstruction;
        Distance = h0.Distance;
        Via = via;
        Rssi = bestR + Fade;
        Rssi -= ExtraLoss;
        _firstHop = hears + Fade - ExtraLoss;
        if (time < JamUntil) Rssi = _firstHop = -120;
        PacketErrorRate = 1 / (1 + Math.Exp((Rssi + 91) / 2));
        if (Ideal || Wired)
        {
            Rssi = -40;
            PacketErrorRate = 0;
        }
    }

    /// <summary>The way packets take now, from the unit to the base station (or to the unit on a fibre): every relay reports
    /// how well it hears the one before.</summary>
    public List<RadioHop> Route()
    {
        var way = new List<RadioHop>();
        if (Ideal || Wired || _nodes.Length == 0)
        {
            way.Add(new RadioHop(0, Rssi));
            return way;
        }
        int at = Via;
        way.Add(new RadioHop(at, _firstHop));
        while (at != 0 && !(WiredNode is not null && at == _nodes.Length - 1) && way.Count <= _nodes.Length)
        {
            way.Add(new RadioHop(_nodeNext[at], _nodeHears[at]));
            at = _nodeNext[at];
        }
        return way;
    }

    /// <summary>Debug only (the operator terminal's debug panel): a perfect channel everywhere, so long expeditions can
    /// be tried without relays. Not in the reference; off in every real mission.</summary>
    public bool Ideal { get; set; }

    /// <summary>Queues a packet for sending. Reference: <c>Link.push</c>.</summary>
    public void Push(Packet packet)
    {
        if (Down) { Lost++; return; }
        _asked += Air(packet.Bytes);
        _queue.AddLast(new Entry { Packet = packet });
        _waiting += Air(packet.Bytes);
        if (_queue.Count > _p.MaxQueue)
        {
            TakeFirst();
            Lost++;
        }
        while (_waiting > _p.CatchUp && Thin()) { }
    }

    /// <summary>Air time of all that waits [s].</summary>
    private double _waiting;

    private void TakeFirst()
    {
        _waiting = _queue.Count > 1 ? _waiting - Air(_queue.First!.Value.Packet.Bytes) : 0;
        _queue.RemoveFirst();
    }

    /// <summary>What a kind of data is worth on record, by the air it takes: frames that hold the way together before the lidar's
    /// points, and those before pictures. Single small ones (call signs, bearings on relays) are left alone.</summary>
    private static readonly double[] Worth = { 2, 1, 0.5, 1 };
    private static int KindOf(Packet p) => p switch { TofPacket => 0, LidarPacket { Echo: false } or LaserPacket => 1, CameraPacket => 2, InstrumentPacket => 3, _ => -1 };

    /// <summary>More waits than can be sent in a moment: one packet of the kind that takes most is dropped, the one whose neighbours in
    /// time are nearest to each other. So however long it takes, what is left is spread evenly over it.</summary>
    private bool Thin()
    {
        Span<double> air = stackalloc double[Worth.Length];
        air.Clear();
        foreach (Entry e in _queue) if (KindOf(e.Packet) is >= 0 and var k) air[k] += Air(e.Packet.Bytes) / Worth[k];
        int most = 0;
        for (int k = 1; k < air.Length; k++) if (air[k] > air[most]) most = k;
        LinkedListNode<Entry>? before = null, middle = null, drop = null;
        double least = double.PositiveInfinity;
        // (the first of all may be on the air already)
        for (LinkedListNode<Entry>? n = _queue.First?.Next; n is not null; n = n.Next)
        {
            if (KindOf(n.Value.Packet) != most) continue;
            if (before is not null && middle is not null && n.Value.Packet.Time - before.Value.Packet.Time < least)
            {
                least = n.Value.Packet.Time - before.Value.Packet.Time;
                drop = middle;
            }
            (before, middle) = (middle, n);
        }
        if (drop is null) return false;
        _waiting -= Air(drop.Value.Packet.Bytes);
        _queue.Remove(drop);
        Thinned++;
        return true;
    }

    /// <summary>Packets left out of the record of times without signal.</summary>
    public int Thinned { get; private set; }

    /// <summary>Radio power draw at <paramref name="time"/> [W]. Reference: <c>Link.radioPower</c>.</summary>
    public double Power(double time) => time < _busyUntil ? _p.TxPowerDraw : 0.0;

    /// <summary>Air time of a packet of so many bytes, sent once [s].</summary>
    public double Air(double bytes) => (0.0004 + bytes * 8 / 1e6) * (Wired ? 1 : _p.DataCost);

    /// <summary>Share of the channel the unit asks for now, repeats on a weak link included (over 1: more than fits).</summary>
    public double Load { get; private set; }
    /// <summary>How near the network is to falling (0..1).</summary>
    public double Strain => double.IsInfinity(_p.OverloadFor) ? 0 : Math.Clamp(_over / _p.OverloadFor, 0, 1);
    /// <summary>The network fell under too much data: nothing goes either way until <see cref="DownUntil"/>.</summary>
    public bool Down { get; private set; }
    public double DownUntil { get; private set; }
    /// <summary>How many times it fell.</summary>
    public int Falls { get; private set; }
    private const double LoadOver = 2;
    private double _asked, _over, _processed = double.NaN;

    /// <summary>Keeps an eye on what is asked of the channel; false while the network is down.</summary>
    private bool Holds(double t)
    {
        double dt = double.IsNaN(_processed) ? 0 : t - _processed;
        _processed = t;
        if (Down && t >= DownUntil) Down = false;
        if (Down) return false;
        double f = Math.Exp(-dt / LoadOver);
        _asked *= f; // (air asked for lately, fading over LoadOver)
        Load = _asked / LoadOver / Math.Max(0.05, 1 - PacketErrorRate);
        if (double.IsInfinity(_p.OverloadFor)) return true;
        // a link that hardly gets through is a lost link, not an overloaded one
        bool over = Load > 1 && PacketErrorRate < 0.5 && !Ideal && !Wired;
        _over = Math.Max(0, _over + (over ? dt : -dt));
        if (_over < _p.OverloadFor) return true;
        Lost += _queue.Count;
        _queue.Clear();
        _waiting = 0;
        _inflight = null;
        (_asked, Load, _over) = (0, 0, 0);
        (Down, DownUntil) = (true, t + _p.RestartTime);
        Falls++;
        return false;
    }

    /// <summary>Throughput over the last second [kbit/s].</summary>
    public double Throughput
    {
        get
        {
            long b = 0;
            foreach ((double _, int bytes) in _rxLog) b += bytes;
            return b * 8 / 1000.0;
        }
    }

    /// <summary>Finishes the packet in the air, starts the next one. Reference: <c>Link.process</c> (every 1 ms).</summary>
    public void Process(double t)
    {
        if (!Holds(t))
        {
            while (_rxLog.Count > 0 && _rxLog.Peek().T < t - 1) _rxLog.Dequeue();
            return;
        }
        if (_inflight is { } f && t >= f.Done)
        {
            if (_rng.NextDouble() > PacketErrorRate)
            {
                Received++;
                int bytes = f.Entry.Packet.Bytes;
                BytesReceived += bytes;
                Latency = t + 0.002 - f.Entry.Packet.Time;
                LastAckTime = t; // the robot sees the ESP-NOW ACK
                _rxLog.Enqueue((t, bytes));
                Delivered?.Invoke(f.Entry.Packet, t);
                TakeFirst();
            }
            else
            {
                f.Tries++;
                Retries++;
                // The reference starts every attempt with tries = 0 (`this._tries` is never set), so a packet is never
                // given up after 3 tries: it is retried until it gets through. Ported as is.
                if (f.Tries > 3)
                {
                    if (_p.StoreForward) f.Entry.Backoff = t + 0.05;
                    else
                    {
                        TakeFirst();
                        Lost++;
                    }
                }
            }
            _inflight = null;
        }
        if (_inflight is null && _queue.Count > 0 && t >= _busyUntil)
        {
            Entry e = _queue.First!.Value;
            if (e.Backoff is { } bo && t < bo) return;
            int bytes = e.Packet.Bytes;
            double air = Air(bytes);
            _inflight = new InFlight { Entry = e, Done = t + air, Tries = 0 };
            _busyUntil = t + air + 0.0002 + _rng.NextDouble() * 0.0005;
            Transmitted++;
            AirTime += air;
        }
        while (_rxLog.Count > 0 && _rxLog.Peek().T < t - 1) _rxLog.Dequeue();
    }

    /// <summary>The base station's current correction, sent down every 0.5 s when it differs from what the robot
    /// applied (wired by whoever runs the base station; null = no downlink).</summary>
    public Func<MapCorrection>? CorrectionSource { get; set; }
    public int CorrectionsSent { get; private set; }
    public int CorrectionsReceived { get; private set; }

    /// <summary>Sends the correction down; true if it arrived. Reference: the downlink in <c>Sim.step</c>.</summary>
    /// <summary>The operator's settings go down to the robot (same chance as a correction). Not in the reference
    /// (there the settings panel writes the robot's parameters directly).</summary>
    public bool SendCommand()
    {
        CommandsSent++;
        if (Down) return false;
        bool ok = Rssi > -92 && _rng.NextDouble() > Math.Min(0.95, PacketErrorRate);
        if (ok) CommandsReceived++;
        return ok;
    }

    public int CommandsSent { get; private set; }
    public int CommandsReceived { get; private set; }

    public bool SendCorrection()
    {
        CorrectionsSent++;
        if (Down) return false;
        bool ok = Rssi > -92 && _rng.NextDouble() > Math.Min(0.95, PacketErrorRate);
        if (ok) CorrectionsReceived++;
        return ok;
    }
}
