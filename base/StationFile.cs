using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using LeftBelow.Base.Exploration;
using LeftBelow.Base.Mapping;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

// A unit's base station in a save (docs/SAVES.md): the record, not the maps. They are made again from it.
namespace LeftBelow.Base
{
    /// <summary>Packets and poses in a file. Poses to the last bit; measurements a little coarser than they come out of memory and
    /// much finer than they were measured.</summary>
    internal static class PacketFile
    {
        /// <summary>Ranges [m], angles [rad] and times in a window [s] are kept to this.</summary>
        private const double Range = 0.00025, FarRange = 0.0005, Angle = Math.Tau / 65536, Age = 1e-5;

        public static void Write(this BinaryWriter w, Vec3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        public static Vec3 Vec3(this BinaryReader r) => new(r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
        public static void Write(this BinaryWriter w, Quat q) { w.Write(q.W); w.Write(q.X); w.Write(q.Y); w.Write(q.Z); }
        public static Quat Quat(this BinaryReader r) => new(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
        public static void Write(this BinaryWriter w, MapCorrection? c)
        {
            w.Write(c is not null);
            if (c is { } m) { w.Write(m.Translation); w.Write(m.Theta); }
        }
        public static MapCorrection? Correction(this BinaryReader r) => r.ReadBoolean() ? new MapCorrection(r.Vec3(), r.ReadDouble()) : null;

        private static void Fine(this BinaryWriter w, float v, double grain) => w.Write(float.IsNaN(v) ? ushort.MaxValue : (ushort)Math.Clamp(Math.Round(v / grain), 0, ushort.MaxValue - 1));
        private static float Fine(this BinaryReader r, double grain) => r.ReadUInt16() is var v && v == ushort.MaxValue ? float.NaN : (float)(v * grain);
        private static void Turn(this BinaryWriter w, float a) => w.Write((ushort)(long)Math.Round((a - Math.Tau * Math.Floor(a / Math.Tau)) / Angle));
        private static float Turn(this BinaryReader r) => (float)(r.ReadUInt16() * Angle);

        /// <summary>A list's length: nothing that a broken file could make huge.</summary>
        public static int Many(this BinaryReader r, int most = 50_000_000) => r.ReadInt32() is var n && n >= 0 && n <= most ? n : throw new InvalidDataException("length");

        public static void Write(this BinaryWriter w, TofPacket f)
        {
            w.Write(f.Time); w.Write(f.Sequence); w.Write(f.Zones); w.Write(f.FieldOfView); w.Write(f.Depression); w.Write(f.MountPosition);
            for (int z = 0; z < f.Zones * f.Zones; z++)
            {
                w.Fine(f.Ranges[z], Range); w.Write(f.Valid[z]); w.Write(f.TargetCount[z]);
                for (int k = z * TofPacket.MaxTargets; k < z * TofPacket.MaxTargets + f.TargetCount[z]; k++)
                {
                    w.Fine(f.TargetDistance[k], Range);
                    w.Write((Half)f.TargetSigma[k]); w.Write((Half)f.TargetSignal[k]); w.Write((Half)f.TargetReflectance[k]);
                }
            }
            w.Write(f.EstimatedPosition); w.Write(f.EstimatedAttitude); w.Write(f.GyroRate); w.Write(f.ResetCount); w.Write(f.AppliedCorrection);
            w.Write(f.StanceFoot is not null);
            if (f.StanceFoot is { } foot) w.Write(foot);
            w.Write((byte)(f.Feet?.Length ?? 0));
            if (f.Feet is { } feet) foreach (Vec3 p in feet) { w.Write((float)p.X); w.Write((float)p.Y); w.Write((float)p.Z); }
            w.Write(f.FeetStance); w.Write(f.Wander);
        }

        public static TofPacket Tof(this BinaryReader r)
        {
            double time = r.ReadDouble();
            int sequence = r.ReadInt32(), zones = r.Many(64), n = zones * zones;
            double fov = r.ReadDouble(), depression = r.ReadDouble();
            Vec3 mount = r.Vec3();
            var (ranges, valid, count) = (new float[n], new byte[n], new byte[n]);
            var (distance, sigma, signal, reflectance) = (new float[n * TofPacket.MaxTargets], new float[n * TofPacket.MaxTargets], new float[n * TofPacket.MaxTargets], new float[n * TofPacket.MaxTargets]);
            for (int z = 0; z < n; z++)
            {
                (ranges[z], valid[z], count[z]) = (r.Fine(Range), r.ReadByte(), r.ReadByte());
                if (count[z] > TofPacket.MaxTargets) throw new InvalidDataException("targets");
                for (int k = z * TofPacket.MaxTargets; k < z * TofPacket.MaxTargets + count[z]; k++)
                    (distance[k], sigma[k], signal[k], reflectance[k]) = (r.Fine(Range), (float)r.ReadHalf(), (float)r.ReadHalf(), (float)r.ReadHalf());
            }
            Vec3 at = r.Vec3();
            Quat attitude = r.Quat();
            double gyro = r.ReadDouble();
            int resets = r.ReadInt32();
            MapCorrection? applied = r.Correction();
            Vec3? foot = r.ReadBoolean() ? r.Vec3() : null;
            var feet = new Vec3[r.ReadByte()];
            for (int i = 0; i < feet.Length; i++) feet[i] = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            return new TofPacket
            {
                Time = time, Sequence = sequence, Zones = zones, FieldOfView = fov, Depression = depression, MountPosition = mount, Ranges = ranges, Valid = valid, TargetCount = count,
                TargetDistance = distance, TargetSigma = sigma, TargetSignal = signal, TargetReflectance = reflectance, EstimatedPosition = at, EstimatedAttitude = attitude, GyroRate = gyro,
                ResetCount = resets, AppliedCorrection = applied, StanceFoot = foot, Feet = feet.Length > 0 ? feet : null, FeetStance = r.ReadByte(), Wander = r.ReadDouble(),
            };
        }

        public static void Write(this BinaryWriter w, LidarPacket d)
        {
            w.Write(d.Time); w.Write(d.Sequence); w.Write(d.Echo); w.Write(d.Count);
            for (int i = 0; i < d.Count; i++) { w.Fine(d.Age[i], Age); w.Turn(d.Head[i]); w.Turn(d.Fast[i]); w.Fine(d.Range[i], FarRange); }
            w.Write(d.MountPosition); w.Write(d.Tilt); w.Write(d.EstimatedPosition); w.Write(d.EstimatedAttitude); w.Write(d.EstimatedVelocity); w.Write(d.Gyro);
            w.Write(d.ResetCount); w.Write(d.AppliedCorrection); w.Write(d.Wander);
        }

        public static LidarPacket Lidar(this BinaryReader r)
        {
            double time = r.ReadDouble();
            int sequence = r.ReadInt32();
            bool echo = r.ReadBoolean();
            int n = r.Many(1_000_000);
            var (age, head, fast, range) = (new float[n], new float[n], new float[n], new float[n]);
            for (int i = 0; i < n; i++) (age[i], head[i], fast[i], range[i]) = (r.Fine(Age), r.Turn(), r.Turn(), r.Fine(FarRange));
            return new LidarPacket
            {
                Time = time, Sequence = sequence, Echo = echo, Age = age, Head = head, Fast = fast, Range = range, MountPosition = r.Vec3(), Tilt = r.ReadDouble(), EstimatedPosition = r.Vec3(),
                EstimatedAttitude = r.Quat(), EstimatedVelocity = r.Vec3(), Gyro = r.Vec3(), ResetCount = r.ReadInt32(), AppliedCorrection = r.Correction(), Wander = r.ReadDouble(),
            };
        }

        public static void Write(this BinaryWriter w, LaserPacket l)
        {
            w.Write(l.Time); w.Write(l.Sequence); w.Write(l.Width); w.Write(l.Height); w.Write(l.HorizontalFov); w.Write(l.Readout);
            w.Write(l.Rows.Length);
            foreach (float v in l.Rows) w.Write(v);
            LaserGeometry g = l.Geometry;
            foreach (Vec3 v in new[] { g.F, g.Ly, g.Up, g.C, g.L, g.D, g.N }) w.Write(v);
            w.Write(g.Baseline);
            w.Write(l.EstimatedPosition); w.Write(l.EstimatedAttitude); w.Write(l.EstimatedVelocity); w.Write(l.Gyro); w.Write(l.ResetCount); w.Write(l.AppliedCorrection);
        }

        public static LaserPacket LaserLine(this BinaryReader r)
        {
            var (time, sequence, width, height, fov, readout) = (r.ReadDouble(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadDouble(), r.ReadDouble());
            var rows = new float[r.Many(100_000)];
            for (int i = 0; i < rows.Length; i++) rows[i] = r.ReadSingle();
            var g = new LaserGeometry(r.Vec3(), r.Vec3(), r.Vec3(), r.Vec3(), r.Vec3(), r.Vec3(), r.Vec3(), r.ReadDouble());
            return new LaserPacket
            {
                Time = time, Sequence = sequence, Width = width, Height = height, HorizontalFov = fov, Readout = readout, Rows = rows, Geometry = g, EstimatedPosition = r.Vec3(), EstimatedAttitude = r.Quat(),
                EstimatedVelocity = r.Vec3(), Gyro = r.Vec3(), ResetCount = r.ReadInt32(), AppliedCorrection = r.Correction(),
            };
        }

        public static void Write(this BinaryWriter w, CameraPacket c)
        {
            w.Write(c.Time); w.Write(c.Sequence); w.Write(c.ThumbWidth); w.Write(c.ThumbHeight); w.Write(c.Thumb.Length); w.Write(c.Thumb);
            w.Write(c.TilesX); w.Write(c.TilesY); w.Write(c.Labels.Length);
            for (int i = 0; i < c.Labels.Length; i++) { w.Write(c.Labels[i]); w.Write((Half)c.Confidence[i]); }
            w.Write(c.Gain); w.Write(c.Led); w.Write(c.BlurPx); w.Write(c.HorizontalFov); w.Write(c.Readout); w.Write(c.AtApex); w.Write(c.MountPosition); w.Write(c.Depression);
            w.Write(c.EstimatedPosition); w.Write(c.EstimatedAttitude); w.Write(c.Gyro); w.Write(c.ResetCount); w.Write(c.AppliedCorrection);
            w.Write(c.Detections.Length);
            foreach (Detection d in c.Detections) { w.Write((byte)((int)d.What | d.Of << 3)); foreach (float v in new[] { d.Confidence, d.X0, d.Y0, d.X1, d.Y1 }) w.Write(v); }
        }

        public static CameraPacket Still(this BinaryReader r)
        {
            var (time, sequence, width, height) = (r.ReadDouble(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            byte[] thumb = r.ReadBytes(r.Many(4_000_000));
            if (thumb.Length != 3 * width * height) throw new InvalidDataException("picture");
            int tx = r.ReadInt32(), ty = r.ReadInt32();
            var labels = new sbyte[r.Many(100_000)];
            var sure = new float[labels.Length];
            for (int i = 0; i < labels.Length; i++) (labels[i], sure[i]) = (r.ReadSByte(), (float)r.ReadHalf());
            var (gain, led, blur, fov, readout, apex, mount, depression) = (r.ReadDouble(), r.ReadBoolean(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadBoolean(), r.Vec3(), r.ReadDouble());
            var (at, attitude, gyro, resets, applied) = (r.Vec3(), r.Quat(), r.Vec3(), r.ReadInt32(), r.Correction());
            var seen = new Detection[r.Many(1000)];
            for (int i = 0; i < seen.Length; i++)
            {
                byte what = r.ReadByte();
                seen[i] = new Detection((Sighting)(what & 7), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), (byte)(what >> 3));
            }
            return new CameraPacket
            {
                Time = time, Sequence = sequence, ThumbWidth = width, ThumbHeight = height, Thumb = thumb, TilesX = tx, TilesY = ty, Labels = labels, Confidence = sure, Gain = gain, Led = led, BlurPx = blur,
                HorizontalFov = fov, Readout = readout, AtApex = apex, MountPosition = mount, Depression = depression, EstimatedPosition = at, EstimatedAttitude = attitude, Gyro = gyro, ResetCount = resets,
                AppliedCorrection = applied, Detections = seen,
            };
        }
    }

    public sealed partial class BaseStation
    {
        private const int StationMagic = 0x31545342; // "BST1"
        /// <summary>So many of the last stills go into a save, and all in which something was recognised.</summary>
        public const int StillsKept = 40;

        /// <summary>The unit's record as it is now. A spin that is not registered yet and what is still being looked for are left out.</summary>
        public byte[] Save()
        {
            using var file = new MemoryStream();
            using (var packed = new GZipStream(file, CompressionLevel.Fastest, leaveOpen: true))
            using (var w = new BinaryWriter(new BufferedStream(packed, 1 << 16)))
            {
                w.Write(StationMagic);
                Matcher.Write(w);
                w.Write(_laserLog.Count);
                foreach (LaserPacket l in _laserLog) w.Write(l);
                w.Write(_lidarLog.Count);
                foreach (LidarPacket d in _lidarLog) { w.Write(d); w.Write(_loose.Contains(d)); }
                w.Write(LidarPointsReceived);

                w.Write(_erased.Count);
                foreach (var (from, to) in _erased) { w.Write(from); w.Write(to); }
                w.Write(_newest); w.Write(Now); w.Write(LastReceiveTime); w.Write(FramesReceived); w.Write(Refits);
                w.Write(_anchorNodes.Count);
                foreach (int n in _anchorNodes) w.Write(n);
                w.Write(LastSpinPath ?? double.NaN);
                w.Write(_sure); w.Write(_sureCount); w.Write(LostSince ?? -1); w.Write(_lost); w.Write(Held); w.Write(_sole ?? double.NaN);
                w.Write(_markFine); w.Write(_markGood); w.Write(_solvedAt); w.Write(_solve || _making is { Solved: not null });
                w.Write(_markAt.Count);
                foreach (var (id, at) in _markAt) { w.Write(id); w.Write(at); }

                var stills = new List<Photo>();
                for (int i = 0; i < _photos.Count; i++) if (i >= _photos.Count - StillsKept || _photos[i].Packet.Detections.Length > 0) stills.Add(_photos[i]);
                w.Write(stills.Count);
                foreach (Photo p in stills) { w.Write(p.Packet); w.Write(p.Position); w.Write(p.Attitude); w.Write(p.ReceivedAt); }
                Instruments.Write(w);
                Movables.Write(w);
                w.Write(StationMagic);
            }
            return file.ToArray();
        }

        /// <summary>Takes up a saved record and makes the maps from it. False: that is none; the station is empty then.</summary>
        public bool Load(byte[] saved)
        {
            ResetMap();
            try
            {
                using var r = new BinaryReader(new BufferedStream(new GZipStream(new MemoryStream(saved), CompressionMode.Decompress), 1 << 16));
                if (r.ReadInt32() != StationMagic) throw new InvalidDataException("no record");
                Matcher.Read(r);
                for (int n = r.Many(); n > 0; n--) _laserLog.Add(r.LaserLine());
                for (int n = r.Many(); n > 0; n--) { LidarPacket d = r.Lidar(); _lidarLog.Add(d); if (r.ReadBoolean()) _loose.Add(d); }
                LidarPointsReceived = r.ReadInt64();
                for (int n = r.Many(); n > 0; n--) _erased.Add((r.ReadDouble(), r.ReadDouble()));
                (_newest, Now, LastReceiveTime, FramesReceived, Refits) = (r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadInt32(), r.ReadInt32());
                for (int n = r.Many(); n > 0; n--) _anchorNodes.Add(r.ReadInt32());
                if (_anchorNodes.Exists(n => n < 0 || n > Matcher.LastNode)) throw new InvalidDataException("anchor");
                LastSpinPath = Known(r.ReadDouble());
                (_sure, _sureCount) = (r.ReadDouble(), r.ReadInt32());
                LostSince = r.ReadInt32() is >= 0 and var since ? since : null;
                (_lost, Held, _sole) = (r.ReadInt32(), r.ReadBoolean(), Known(r.ReadDouble()));
                (_markFine, _markGood, _solvedAt, _solve) = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean());
                for (int n = r.Many(); n > 0; n--) _markAt[r.ReadInt32()] = r.Vec3();
                _photos.Clear();
                for (int n = r.Many(); n > 0; n--) _photos.Add(new Photo(r.Still(), r.Vec3(), r.Quat(), r.ReadDouble()));
                Instruments.Read(r);
                Movables.Read(r, look => PlaceAt(look.Time, look.Position, look.Attitude, look.Applied));
                if (r.ReadInt32() != StationMagic) throw new InvalidDataException("end");
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or OverflowException)
            {
                ResetMap();
                _photos.Clear();
                return false;
            }
            _swept = _laserLog.Count;
            _hops = Matcher.Log.Exists(e => e.Frame.StanceFoot is not null);
            if (_anchorNodes.Count > 0) (Anchors, AnchorScans) = (new Mapper(Bounds, 0.05, _p.ConeCarving) { Trust = Counts }, _anchorNodes.Count);
            if (Matcher.Log.Count > 0) LastFrame = Matcher.Correct(Matcher.Log[^1].Frame);
            RebuildMaps();
            MapRebuilt?.Invoke();
            BatchDone(true);
            return true;
        }

        private static double? Known(double v) => double.IsNaN(v) ? null : v;
    }

    public sealed partial class SiteMap
    {
        /// <summary>The units' records were taken up from a save: who fits to whom, and the plan of all they have seen.</summary>
        public void Resume()
        {
            _lidars = 0;
            Rank();
            Bind();
            _plans.Clear();
            _planning = null;
            _seen = -1;
            if (_stations.Count == 0) return;
            foreach (BaseStation s in _stations)
            {
                _now = Math.Max(_now, s.Now);
                (s.ChangedFrom, s.Stale) = ((int.MaxValue, int.MaxValue), false);
            }
            FloorPlan plan = Blank(_stations[0].Bounds);
            if (FloorZ is double floor)
            {
                var looks = new List<Func<(Vec3 From, IReadOnlyList<Vec3> Ends)>>();
                foreach (BaseStation s in _stations) s.EveryLook(looks);
                foreach (var look in looks) { var (from, ends) = look(); plan.See(from, ends, floor); }
            }
            if (Plan is null) Plan = plan; else Plan.Restore(plan);
        }
    }

    public sealed partial class InstrumentLog
    {
        internal void Write(BinaryWriter w)
        {
            w.Write(Received); w.Write(LastTime);
            w.Write(_marks.Count);
            foreach (Mark m in _marks) { w.Write((int)m.Kind); w.Write(m.Point); w.Write(m.Direction); w.Write(m.Value); w.Write(m.Time); w.Write(m.Name); }
            w.Write(_counts.Count);
            foreach (double c in _counts) w.Write(c);
        }

        internal void Read(BinaryReader r)
        {
            (Received, LastTime) = (r.ReadInt32(), r.ReadDouble());
            _marks.Clear();
            for (int n = r.Many(); n > 0; n--) _marks.Add(new Mark((MarkKind)r.ReadInt32(), r.Vec3(), r.Vec3(), r.ReadDouble(), r.ReadDouble()) { Name = r.ReadString() });
            _counts.Clear();
            for (int n = r.Many(); n > 0; n--) _counts.Add(r.ReadDouble());
        }
    }
}

namespace LeftBelow.Base.Mapping
{
    public sealed partial class Matcher
    {
        internal void Write(BinaryWriter w)
        {
            w.Write(Graph is not null);
            w.Write(Log.Count);
            MapTransform? last = null;
            foreach (LogEntry e in Log)
            {
                w.Write(e.Frame); w.Write(e.S); w.Write(e.Dz);
                bool same = last is { } t && t.T == e.T.T && t.Theta == e.T.Theta;
                w.Write(same);
                if (!same) { w.Write(e.T.T); w.Write(e.T.Theta); }
                last = e.T;
            }
            w.Write(Keys.Count);
            foreach (Keyframe k in Keys) { w.Write(k.I); w.Write(k.S); w.Write(k.C); }
            w.Write(T); w.Write(Theta); w.Write(Path); w.Write(_coolS); w.Write(LoopCandidatePath ?? double.NaN); w.Write(ResetCount ?? -1);
            w.Write(_gap); w.Write(_newSegment); w.Write(Loops);
            if (Graph is null) return;
            w.Write(_nodes.Count);
            foreach (var (first, count, _, _) in _nodes) { w.Write(first); w.Write(count); }
            Graph.Write(w);
        }

        internal void Read(BinaryReader r)
        {
            if (r.ReadBoolean() != Graph is not null) throw new InvalidDataException("graph");
            int n = r.Many();
            MapTransform last = new(Vec3.Zero, 0);
            for (int i = 0; i < n; i++)
            {
                TofPacket f = r.Tof();
                double s = r.ReadDouble(), dz = r.ReadDouble();
                if (!r.ReadBoolean()) last = new MapTransform(r.Vec3(), r.ReadDouble());
                Log.Add(new LogEntry(f, s, dz) { T = last });
            }
            for (int k = r.Many(); k > 0; k--) Keys.Add(new Keyframe(r.ReadInt32(), r.ReadDouble()) { C = r.Vec3() });
            if (Keys.Exists(k => k.I < 0 || k.I >= n)) throw new InvalidDataException("keyframe");
            (T, Theta, Path, _coolS) = (r.Vec3(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
            LoopCandidatePath = r.ReadDouble() is var at && double.IsNaN(at) ? null : at;
            ResetCount = r.ReadInt32() is >= 0 and var count ? count : null;
            (_gap, _newSegment, Loops) = (r.ReadBoolean(), r.ReadBoolean(), r.ReadInt32());
            _lastPos = Log.Count > 0 ? Place(Log[^1]).Position : null;
            if (Graph is null) return;
            int end = 0;
            for (int k = r.Many(); k > 0; k--)
            {
                int first = r.ReadInt32(), many = r.ReadInt32();
                if (first != end || many < 1 || first + many > n) throw new InvalidDataException("node");
                end = first + many;
                var (p, q) = Raw(Log[end - 1].Frame);
                _nodes.Add((first, many, p, q.Yaw));
            }
            Graph.Read(r);
            if (end != n || Graph.Count != _nodes.Count) throw new InvalidDataException("nodes");
            _lastSeqEdge = -1;
        }
    }

    public sealed partial class PoseGraph
    {
        private static void Write(BinaryWriter w, Pose4 p) { w.Write(p.P); w.Write(p.Yaw); }
        private static Pose4 Pose(BinaryReader r) => new(r.Vec3(), r.ReadDouble());
        private static void Write(BinaryWriter w, PoseSigma s) { w.Write(s.Xy); w.Write(s.Z); w.Write(s.Yaw); }
        private static PoseSigma Sigma(BinaryReader r) => new(r.ReadDouble(), r.ReadDouble(), r.ReadDouble());

        internal void Write(BinaryWriter w)
        {
            w.Write(_x.Count);
            foreach (Pose4 p in _x) Write(w, p);
            w.Write(_rel.Count);
            foreach (var (i, j, z, s, full) in _rel)
            {
                w.Write(i); w.Write(j); Write(w, z);
                // (no number in place of the first sigma: the whole information follows; saves from before never have it)
                Write(w, full is null ? s : new PoseSigma(double.NaN, 0, 0));
                if (full is not null) foreach (double v in full) w.Write(v);
            }
            w.Write(_prior.Count);
            foreach (var (i, z, s) in _prior) { w.Write(i); Write(w, z); Write(w, s); }
            w.Write(_sights.Count + _ranges.Count);
            foreach (var (i, mark, seen, s) in _sights) { w.Write(i); w.Write(mark); w.Write(seen); w.Write(s); }
            // (a mere distance: with a minus, and the distance after it; saves from before have none)
            foreach (var (i, mark, from, d, s) in _ranges) { w.Write(i); w.Write(mark); w.Write(from); w.Write(-s); w.Write(d); }
        }

        internal void Read(BinaryReader r)
        {
            for (int n = r.Many(); n > 0; n--) _x.Add(Pose(r));
            int Node(int i) => i >= 0 && i < _x.Count ? i : throw new InvalidDataException("edge");
            for (int n = r.Many(); n > 0; n--)
            {
                var (i, j, z, s) = (Node(r.ReadInt32()), Node(r.ReadInt32()), Pose(r), Sigma(r));
                double[]? full = double.IsNaN(s.Xy) ? new double[16] : null;
                if (full is not null) for (int k = 0; k < 16; k++) full[k] = r.ReadDouble();
                _rel.Add((i, j, z, full is null ? s : new PoseSigma(1, 1, 1), full));
            }
            for (int n = r.Many(); n > 0; n--) _prior.Add((Node(r.ReadInt32()), Pose(r), Sigma(r)));
            for (int n = r.Many(); n > 0; n--)
            {
                var (i, mark, seen, s) = (Node(r.ReadInt32()), r.Vec3(), r.Vec3(), r.ReadDouble());
                if (s >= 0) _sights.Add((i, mark, seen, s));
                else _ranges.Add((i, mark, seen, r.ReadDouble(), -s));
            }
        }
    }

    public sealed partial class Movables
    {
        internal void Write(BinaryWriter w)
        {
            w.Write(_things.Count);
            foreach (var (which, t) in _things)
            {
                w.Write(which); w.Write(t.Tag); w.Write(t.Seen); w.Write(t.Points.Count);
                Look? last = null;
                foreach (var (look, at) in t.Points)
                {
                    w.Write(ReferenceEquals(look, last));
                    if (!ReferenceEquals(look, last)) { w.Write(look.Time); w.Write(look.Position); w.Write(look.Attitude); w.Write(look.Applied); }
                    last = look;
                    w.Write((float)at.X); w.Write((float)at.Y); w.Write((float)at.Z);
                }
            }
        }

        /// <param name="placed">Where a look was taken from, as it lies on the map.</param>
        internal void Read(BinaryReader r, Func<Look, (Vec3 P, Quat Q)> placed)
        {
            Clear();
            for (int n = r.Many(); n > 0; n--)
            {
                int which = r.ReadInt32();
                var t = new Thing { Tag = r.ReadUInt16(), Seen = r.ReadDouble() };
                Look? last = null;
                Vec3 from = default;
                Mat3 turn = Mat3.Identity;
                for (int k = r.Many(); k > 0; k--)
                {
                    if (!r.ReadBoolean())
                    {
                        last = new Look(r.ReadDouble(), r.Vec3(), r.Quat(), r.Correction());
                        (from, Quat q) = placed(last);
                        turn = Mat3.FromQuat(q);
                    }
                    var at = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    Vec3 lies = from + turn * at;
                    t.Taken.Add(((int)Math.Floor(lies.X / Cell), (int)Math.Floor(lies.Y / Cell), (int)Math.Floor(lies.Z / Cell)));
                    t.Points.Add((last ?? throw new InvalidDataException("look"), at));
                }
                _things[which] = t;
            }
            Version++;
        }
    }
}
