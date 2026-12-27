using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Work;

/// <summary>Where a blade went: along <paramref name="Way"/> from <paramref name="From"/> to <paramref name="To"/>, and in <paramref name="Into"/> so deep [m].</summary>
internal readonly record struct Slice(Vec3 At, Vec3 Way, Vec3 Into, double From, double To, double Deep)
{
    public Vec3 Side => Vec3.Cross(Way, Into);
}

/// <summary>
/// A thing that saws and shears get at: shards that touch hold together and are a <see cref="Body"/>. A blade parts whatever it went
/// through, along its own plane and only as far as it went, so that several cuts add up. What is no longer fixed to the building or to what
/// is, is a thing of its own from then on. Furniture goes to pieces when it falls, steel does not. All that was done is kept, and doing it
/// again gives the same pieces.
/// </summary>
internal sealed class Carving
{
    /// <summary>What came of a thing that was cut.</summary>
    public const string Piece = Prim.Cut;
    // (what a blade parts has to be further apart than what still touches: which side it is on tells those apart)
    /// <summary>How much of a shape there has to be on either side of a blade [m].</summary>
    internal const double Bite = 0.007;
    private const double Touching = 0.012, Kerf = 0.004, Leftover = 0.025, OnFloor = 0.04, AtWall = 0.10, Long = 0.9, Splinter = 0.04, Before = 0.10;

    private readonly Terrain _t;
    private readonly Tumble _tumble;
    private readonly List<(int Prim, Vec3 At, Mat3 Turn, Vec3 Axis, bool Porous)> _was = new();
    private readonly List<(int A, int B)> _bonds = new();
    /// <summary>How much of what lies along a seam is cut already (0..1), for what a blade has parted only in part.</summary>
    private readonly Dictionary<(int A, int B), double> _seams = new();
    private readonly List<int> _made = new();
    private int _shard, _body;

    /// <summary>By this a save knows it again.</summary>
    public string Key { get; }
    public string Name { get; }
    /// <summary>It goes to pieces when it falls.</summary>
    public bool Furniture { get; }
    /// <summary>The furniture of the level it is (null: it is a part of the building).</summary>
    public Furnishing? Of { get; }
    public List<Body> Bodies { get; } = new();
    /// <summary>All that was done to it.</summary>
    public List<double> Done { get; } = new();
    public bool Whole => Done.Count == 0;
    public bool Moves { get { foreach (Body b in Bodies) if (!b.Still) return true; return false; } }

    /// <param name="prims">The shapes of the level that it is made of.</param>
    public Carving(Terrain t, Tumble tumble, string key, string name, bool furniture, Furnishing? of, IEnumerable<int> prims)
    {
        (_t, _tumble, Key, Name, Furniture, Of) = (t, tumble, key, name, furniture, of);
        var all = new Body { Of = this, Id = _body++ };
        foreach (int i in prims)
        {
            if (Shard.Of(t.Prims[i], i) is not { } s) continue;
            s.Id = _shard++;
            all.Shards.Add(s);
            _was.Add((i, t.Prims[i].Center, t.Prims[i].Rotation, t.Prims[i].Axis, t.Prims[i].Porous));
        }
        all.Weigh();
        for (int i = 0; i < all.Shards.Count; i++)
            for (int k = i + 1; k < all.Shards.Count; k++) if (Placed.Touch(all.Solids[i], all.Solids[k], Touching)) _bonds.Add((all.Shards[i].Id, all.Shards[k].Id));
        // what lies in it loosely, or hangs a little apart, belongs to it all the same
        if (of is not null)
            foreach (double gap in new[] { 0.03, 0.06, 0.12 })
            {
                List<List<int>> l = Together(all);
                if (l.Count < 2) break;
                for (int k = 1; k < l.Count; k++)
                    foreach (int i in l[k])
                    {
                        int to = -1;
                        for (int m = 0; m < all.Shards.Count && to < 0; m++) if (!l[k].Contains(m) && Placed.Touch(all.Solids[m], all.Solids[i], gap)) to = m;
                        if (to < 0) continue;
                        _bonds.Add((all.Shards[Math.Min(i, to)].Id, all.Shards[Math.Max(i, to)].Id));
                        break;
                    }
            }
        // what does not stand on the floor hangs on a wall or under the ceiling
        foreach (List<int> g in Together(all))
        {
            bool stands = false;
            foreach (int i in g) foreach (Vec3 p in all.Solids[i].Points) stands |= p.Z - t.Height(p.X, p.Y) < OnFloor;
            if (stands && of is not null) continue;
            bool any = false;
            foreach (int i in g) any |= all.Shards[i].Held = AtBuilding(all.Solids[i]);
            if (!any && !stands) foreach (int i in g) all.Shards[i].Held = true;
        }
        Bodies.Add(all);
        Part(all, false);
        foreach (Body b in Bodies) b.Breaks = Furniture;
    }

    /// <summary>It is next to a wall, the ceiling or the rock.</summary>
    /// <summary>How long a piece of pipe has at least one bracket [m].</summary>
    private const double Bracket = 0.5;

    private static double Longest(Placed s)
    {
        Aabb b = s.Bounds;
        return Math.Max(b.X1 - b.X0, Math.Max(b.Y1 - b.Y0, b.Z1 - b.Z0));
    }

    private bool AtBuilding(Placed s)
    {
        var near = new List<int>();
        Aabb b = s.Bounds;
        _t.Near(new Aabb(b.X0 - AtWall, b.Y0 - AtWall, b.Z0 - AtWall, b.X1 + AtWall, b.Y1 + AtWall, b.Z1 + AtWall), near);
        foreach (int i in near) if (_t.Prims[i] is { Kind: "wall" or "ceiling" or "door frame" } q && Shard.Solid(q) is { } solid && Placed.Touch(solid, s, AtWall)) return true;
        return false;
    }

    /// <summary>Nothing has moved it since it was looked at (a duct that came down).</summary>
    public bool Fresh => !Whole || _was.TrueForAll(w => _t.Prims[w.Prim].Center == w.At && _t.Prims[w.Prim].Rotation == w.Turn);
    /// <summary>Its shapes as the level has them.</summary>
    public IEnumerable<int> Built() { foreach (var w in _was) yield return w.Prim; }

    public bool Owns(int prim)
    {
        foreach (var w in _was) if (w.Prim == prim) return true;
        return _made.Contains(prim);
    }

    public Body? BodyOf(int shard) => Bodies.Find(b => b.Shards.Exists(s => s.Id == shard));
    public (Body Body, Shard Shard)? Find(int shard) => BodyOf(shard) is { } b ? (b, b.Shards.Find(s => s.Id == shard)!) : null;

    // ---------------------------------------------------------------- cuts

    /// <summary>There is something of a body where a blade goes.</summary>
    public bool Reaches(Body b, Slice c)
    {
        var l = new Slice(b.Local(c.At), b.Turn.TransposeMultiply(c.Way), b.Turn.TransposeMultiply(c.Into), c.From, c.To, c.Deep);
        return b.Shards.Exists(s => Crossed(s, l)) || Across(b, l).Count > 0;
    }

    /// <summary>A blade goes through one body of it.</summary>
    /// <returns>Something came loose of something.</returns>
    public bool Cut(Body b, Slice c)
    {
        Slice l = new(b.Local(c.At), b.Turn.TransposeMultiply(c.Way), b.Turn.TransposeMultiply(c.Into), c.From, c.To, c.Deep);
        Done.AddRange(new[] { 0.0, b.Id, l.At.X, l.At.Y, l.At.Z, l.Way.X, l.Way.Y, l.Way.Z, l.Into.X, l.Into.Y, l.Into.Z, l.From, l.To, l.Deep });
        return Slit(b, l);
    }

    private bool Slit(Body b, Slice c)
    {
        Vec3 n = c.Side;
        double o = Vec3.Dot(n, c.At), a = Vec3.Dot(c.Way, c.At), d = Vec3.Dot(c.Into, c.At);
        // what is hollow is opened where the blade gets into it
        foreach (Shard s in b.Shards.ToArray()) if (Crossed(s, c) && s.Opened() is { } inside) Swap(b, s, inside, inside: true);
        foreach (Shard s in b.Shards.ToArray())
        {
            if (!Crossed(s, c)) continue;
            Shard? mid = s;
            var rest = new List<Shard>();
            void Off(Vec3 way, double far)
            {
                if (mid is null || Range(mid, way) is var r && (r.Hi <= far + Leftover || r.Lo >= far)) return;
                Shard? over = mid.Behind(way * -1, -far), keep = mid.Behind(way, far);
                if (over is null || keep is null) return;
                rest.Add(over);
                mid = keep;
            }
            Off(c.Way, a + c.To);
            Off(c.Way * -1, -(a + c.From));
            Off(c.Into, d + c.Deep);
            if (Range(mid!, n) is var x && (x.Hi < o + Bite || x.Lo > o - Bite)) continue;
            Shard? left = mid!.Behind(n * -1, -(o + Kerf)), right = mid.Behind(n, o - Kerf);
            if (left is null && right is null) continue;
            if (left is not null) rest.Add(left);
            if (right is not null) rest.Add(right);
            Swap(b, s, rest, inside: false);
        }
        // nothing holds across the slit
        foreach (var (i, share) in Across(b, c))
        {
            var bond = _bonds[i];
            double so = share + (_seams.TryGetValue(bond, out double was) ? was : 0);
            if (so > 0.97) { _bonds.RemoveAt(i); _seams.Remove(bond); }
            else _seams[bond] = so;
        }
        return Part(b, true);
    }

    /// <summary>What holds together only across a slit: where in the bonds, the last first, and how much of that it parts.</summary>
    private List<(int Bond, double Share)> Across(Body b, Slice c)
    {
        Vec3 n = c.Side;
        double o = Vec3.Dot(n, c.At), a = Vec3.Dot(c.Way, c.At), d = Vec3.Dot(c.Into, c.At);
        // (what the blade only grazed counts for the side that nearly all of it is on)
        const double by = Bite + 0.001;
        var l = new List<(int, double)>();
        for (int i = _bonds.Count - 1; i >= 0; i--)
        {
            if (b.Shards.Find(s => s.Id == _bonds[i].A) is not { } p || b.Shards.Find(s => s.Id == _bonds[i].B) is not { } q) continue;
            (double Lo, double Hi) pn = Range(p, n), qn = Range(q, n);
            if (!(pn.Lo >= o - by && qn.Hi <= o + by || qn.Lo >= o - by && pn.Hi <= o + by)) continue;
            (double Lo, double Hi) pa = Range(p, c.Way), qa = Range(q, c.Way), pd = Range(p, c.Into), qd = Range(q, c.Into);
            double a0 = Math.Max(pa.Lo, qa.Lo) - a, a1 = Math.Min(pa.Hi, qa.Hi) - a, d0 = Math.Max(pd.Lo, qd.Lo) - d, d1 = Math.Min(pd.Hi, qd.Hi) - d;
            if (a1 < c.From || a0 > c.To || d0 > c.Deep || d1 - c.Deep > 0.03) continue;
            double left = Math.Max(c.From - a0, 0) + Math.Max(a1 - c.To, 0), share = left < 0.03 ? 1 : 1 - left / Math.Max(1e-9, a1 - a0);
            if (share > 0.02) l.Add((i, share));
        }
        return l;
    }

    private static (double Lo, double Hi) Range(Shard s, Vec3 n)
    {
        Vec3 m = s.Turn.TransposeMultiply(n);
        double at = Vec3.Dot(n, s.At), lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (Vec3 p in s.Shape.Points) (lo, hi) = (Math.Min(lo, Vec3.Dot(m, p)), Math.Max(hi, Vec3.Dot(m, p)));
        return (at + lo, at + hi);
    }

    /// <summary>The blade goes into it, and there is enough of it on both sides.</summary>
    private static bool Crossed(Shard s, Slice c)
    {
        double o = Vec3.Dot(c.Side, c.At), a = Vec3.Dot(c.Way, c.At), d = Vec3.Dot(c.Into, c.At), least = Math.Min(Bite, 0.6 * s.Least);
        var n = Range(s, c.Side);
        if (n.Lo > o - least || n.Hi < o + least) return false;
        var l = Range(s, c.Way);
        if (l.Hi < a + c.From + 0.004 || l.Lo > a + c.To - 0.004) return false;
        var i = Range(s, c.Into);
        return i.Lo < d + c.Deep - 0.002 && i.Hi > d - Before;
    }

    /// <summary>Other shards take the place of one: they hold on to what that held on to, if they still touch it.</summary>
    private void Swap(Body b, Shard s, List<Shard> by, bool inside)
    {
        var with = new List<Shard>();
        for (int i = _bonds.Count - 1; i >= 0; i--)
        {
            if (_bonds[i].A != s.Id && _bonds[i].B != s.Id) continue;
            int o = _bonds[i].A == s.Id ? _bonds[i].B : _bonds[i].A;
            with.Insert(0, b.Shards.Find(x => x.Id == o)!);
            _bonds.RemoveAt(i);
        }
        int at = b.Shards.IndexOf(s);
        b.Shards.RemoveAt(at);
        _t.MovePrim(s.Prim, _t.Prims[s.Prim].Center with { Z = -12 });
        _t.Prims[s.Prim].Body = null;
        var solid = with.ConvertAll(x => new Placed(x.Shape, x.At, x.Turn));
        var mine = by.ConvertAll(x => new Placed(x.Shape, x.At, x.Turn));
        for (int i = 0; i < by.Count; i++)
        {
            Shard n = by[i];
            n.Id = _shard++;
            n.Prim = n.Lay(_t, b.World(n.At), b.Turn * n.Turn, Piece);
            _made.Add(n.Prim);
            b.Shards.Insert(at + i, n);
            var here = new Placed(n.Shape, b.World(n.At), b.Turn * n.Turn);
            // (a short piece of a pipe has no bracket of its own)
            n.Held &= !b.Fixed || AtBuilding(here) && !(Name is "pipes" or "air duct" && Longest(here) < Bracket);
            for (int k = 0; k < with.Count; k++) if (Placed.Touch(mine[i], solid[k], Touching)) _bonds.Add((with[k].Id, n.Id));
            // (the two sides of a slit lie closer than that)
            for (int k = 0; k < i; k++) if (Placed.Touch(mine[i], mine[k], inside ? Touching : Kerf)) _bonds.Add((by[k].Id, n.Id));
        }
    }

    /// <summary>Shears close on a thin part, so far along it from its middle [m].</summary>
    public bool Snip(int shard, double at)
    {
        if (Find(shard) is not { } f) return false;
        Done.AddRange(new[] { 1.0, shard, at });
        (Body b, Shard s) = f;
        int k = s.Along;
        Vec3 n = s.Axis(k);
        double h = s.Size(k), o = Vec3.Dot(n, s.At) + Math.Clamp(at, -h + 0.01, h - 0.01);
        var by = new List<Shard>();
        if (s.Behind(n * -1, -(o + 0.006)) is { } left) by.Add(left);
        if (s.Behind(n, o - 0.006) is { } right) by.Add(right);
        Swap(b, s, by, false);
        bool loose = Part(b, true);
        // (a stump that is cut off does not stay on its end)
        foreach (Body p in Bodies) if (loose && !p.Fixed && p.Mass < 3 && p.Shards.Count == 1 && by.Contains(p.Shards[0])) p.Spin += Vec3.Cross(Vec3.UnitZ, p.Turn * s.Axis((k + 1) % 3)) * 1.5;
        return loose;
    }

    /// <summary>It goes to pieces: every joint of it gives, what is hollow falls apart into its plates and long boards break.</summary>
    public void Break(int body)
    {
        if (Bodies.Find(x => x.Id == body) is not { } b) return;
        Done.AddRange(new[] { 2.0, body });
        var rng = new Rng(unchecked(Key.Length * 7919 + body * 104729 + _shard * 31 + 17));
        foreach (Shard s in b.Shards.ToArray()) if (!s.Soft && s.Form != ShardForm.Ring && s.Opened() is { } inside) Swap(b, s, inside, true);
        foreach (Shard s in b.Shards.ToArray())
        {
            if (s.Material != Materials.Wood || 2 * s.Size(s.Along) < Long) continue;
            // (not straight across)
            Vec3 way = s.Axis(s.Along), n = (way + s.Axis((s.Along + 1) % 3) * (0.5 * (rng.NextDouble() - 0.5)) + s.Axis((s.Along + 2) % 3) * (0.5 * (rng.NextDouble() - 0.5))).Normalized();
            double o = Vec3.Dot(n, s.At + way * (0.5 * s.Size(s.Along) * (rng.NextDouble() - 0.5)));
            if (s.Behind(n, o - 0.002) is { } l && s.Behind(n * -1, -(o + 0.002)) is { } r) Swap(b, s, new List<Shard> { l, r }, false);
        }
        var its = new HashSet<int>(b.Shards.ConvertAll(s => s.Id));
        _bonds.RemoveAll(e => its.Contains(e.A) && its.Contains(e.B));
        Vec3 middle = b.Middle;
        foreach (Shard s in b.Shards) s.Held = false;
        b.Fixed = false;
        Part(b, true);
        foreach (Body p in Bodies)
        {
            if (p.Shards.Count != 1 || !its.Contains(p.Shards[0].Id)) continue;
            p.Breaks = false;
            if ((p.Middle - middle) is { Length: > 0.05 } off) p.Speed += p.Turn * off.Normalized() * (0.25 * rng.NextDouble());
            p.Spin += new Vec3(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5);
        }
    }

    /// <summary>What hangs together, as places in the list of shards.</summary>
    private List<List<int>> Together(Body b)
    {
        int n = b.Shards.Count;
        var of = new int[n];
        var at = new Dictionary<int, int>();
        for (int i = 0; i < n; i++) (of[i], at[b.Shards[i].Id]) = (i, i);
        int Root(int i) { while (of[i] != i) i = of[i] = of[of[i]]; return i; }
        foreach (var (p, q) in _bonds) if (at.TryGetValue(p, out int i) && at.TryGetValue(q, out int k)) of[Math.Max(Root(i), Root(k))] = Math.Min(Root(i), Root(k));
        var l = new List<List<int>>();
        var place = new int[n];
        for (int i = 0; i < n; i++)
        {
            int r = Root(i);
            if (r == i) { place[i] = l.Count; l.Add(new List<int>()); }
            l[place[r]].Add(i);
        }
        return l;
    }

    /// <summary>What does not hang together any more is a body of its own.</summary>
    /// <param name="cut">Something was done to it: from now on it moves by itself.</param>
    /// <returns>There are more of them than before.</returns>
    private bool Part(Body b, bool cut)
    {
        List<List<int>> g = Together(b);
        int at = Bodies.IndexOf(b);
        if (cut) foreach (Body x in Bodies) _tumble.Add(x);
        if (g.Count == 0) { Bodies.Remove(b); _tumble.Remove(b); return true; }
        var its = b.Shards.ToArray();
        for (int k = 0; k < g.Count; k++)
        {
            Body p = b;
            if (k > 0)
            {
                p = new Body { Of = this, Id = _body++, At = b.At, Turned = b.Turned, Turn = b.Turn, Middle = b.Middle, Mass = b.Mass, Speed = b.Speed, Spin = b.Spin, Breaks = b.Breaks, HurtAt = b.HurtAt };
                Bodies.Insert(at + k, p);
                if (cut) _tumble.Add(p);
            }
            p.Shards.Clear();
            p.Fixed = false;
            foreach (int i in g[k])
            {
                p.Shards.Add(its[i]);
                p.Fixed |= its[i].Held;
                if (cut) _t.Prims[its[i].Prim].Body = p;
            }
        }
        for (int k = 0; k < g.Count; k++)
        {
            Body p = Bodies[at + k];
            p.Weigh();
            if (p.Fixed) (p.Speed, p.Spin, p.Still) = (Vec3.Zero, Vec3.Zero, true); else if (cut) { Tumble.Wake(p); if (g.Count > 1) p.Shaken = 1.0; }
        }
        if (!cut) return g.Count > 1;
        // (dust and splinters are not worth a thing of their own)
        for (int k = Bodies.Count - 1; k >= 0; k--)
        {
            Body p = Bodies[k];
            if (p.Fixed || p.Mass > Splinter) continue;
            foreach (Shard s in p.Shards) { _t.MovePrim(s.Prim, _t.Prims[s.Prim].Center with { Z = -12 }); _t.Prims[s.Prim].Body = null; }
            Bodies.RemoveAt(k);
            _tumble.Remove(p);
        }
        foreach (Body x in Bodies) foreach (Shard s in x.Shards) _t.Prims[s.Prim].Body = x;
        return g.Count > 1;
    }

    // ---------------------------------------------------------------- how it is kept

    /// <summary>What was done, and where everything lies.</summary>
    public double[] Keep()
    {
        var l = new List<double> { Done.Count };
        l.AddRange(Done);
        foreach (Body b in Bodies) l.AddRange(new[] { b.Id, b.At.X, b.At.Y, b.At.Z, b.Turned.W, b.Turned.X, b.Turned.Y, b.Turned.Z, b.Still ? 1 : 0 });
        return l.ToArray();
    }

    /// <summary>The same once more, and everything lies where it lay.</summary>
    public void Recall(IReadOnlyList<double> was)
    {
        if (was.Count == 0) return;
        int n = (int)was[0];
        for (int i = 1; i <= n && i < was.Count;)
        {
            double V(int k) => i + k < was.Count ? was[i + k] : 0;
            switch ((int)V(0))
            {
                case 0:
                    if (Bodies.Find(x => x.Id == (int)V(1)) is { } b)
                        Cut(b, new Slice(b.World(new Vec3(V(2), V(3), V(4))), b.Turn * new Vec3(V(5), V(6), V(7)), b.Turn * new Vec3(V(8), V(9), V(10)), V(11), V(12), V(13)));
                    i += 14;
                    break;
                case 1: Snip((int)V(1), V(2)); i += 3; break;
                case 2: Break((int)V(1)); i += 2; break;
                default: return;
            }
        }
        for (int i = n + 1; i + 9 <= was.Count; i += 9)
        {
            if (Bodies.Find(x => x.Id == (int)was[i]) is not { } b) continue;
            (b.At, b.Turned) = (new Vec3(was[i + 1], was[i + 2], was[i + 3]), new Quat(was[i + 4], was[i + 5], was[i + 6], was[i + 7]));
            // (what was still falling goes on from there)
            (b.Speed, b.Spin, b.Still, b.Calm, b.Awake, b.Shaken) = (Vec3.Zero, Vec3.Zero, was[i + 8] > 0, 0, 0, 0);
            b.Put();
            b.Show(_t);
        }
    }

    /// <summary>It is whole again (the test lab).</summary>
    public void Restore()
    {
        foreach (Body b in Bodies) _tumble.Remove(b);
        foreach (int i in _made) { _t.MovePrim(i, _t.Prims[i].Center with { Z = -12 }); _t.Prims[i].Body = null; }
        foreach (var (i, at, turn, axis, porous) in _was)
        {
            Prim p = _t.Prims[i];
            (p.Body, p.Porous) = (null, porous);
            if (p.Type is PrimType.Cylinder or PrimType.Ring) _t.TurnPrim(i, at, axis); else _t.PosePrim(i, at, turn);
        }
    }
}
