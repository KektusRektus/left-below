using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Looks;

// The building round the gate and the field before it, as the operator sees them through the binoculars.
public sealed partial record Entrance
{
    /// <summary>So far to both sides nothing stands on the way to the gate [m].</summary>
    public const double Lane = 1.5;
    /// <summary>Where the field before the gate ends: the operator's vehicle [m].</summary>
    public const double Field = -24;

    /// <summary>Everything outside: gate, building, earth, and what was left on the field.</summary>
    /// <param name="plate">Where the number is painted: the middle of it on the wall.</param>
    public Pieces Outside(out Vec3 plate)
    {
        var o = new Pieces();
        var rng = new Rng(unchecked(Seed * 7919 + 103));
        o.Add(GateParts(inside: false), Vec3.Zero, 0);
        var b = new Builder(o, rng);
        plate = Front switch { FrontKind.Block => b.Block(), FrontKind.Portal => b.Portal(), FrontKind.Pillbox => b.Pillbox(), _ => b.Works() };
        b.Dress();
        b.Litter();
        return o;
    }

    private sealed class Builder
    {
        private readonly Pieces _o;
        private readonly Rng _rng;
        /// <summary>The building: half its width, its height, and where its roof can be stood on.</summary>
        private double _half, _high, _roof;
        /// <summary>What stands on the field: where, and how much room it takes.</summary>
        private readonly List<(double X, double Y, double R)> _taken = new();

        public Builder(Pieces o, Rng rng) => (_o, _rng) = (o, rng);

        private double In(double a, double b) => a + (b - a) * _rng.NextDouble();
        private bool Chance(double p) => _rng.NextDouble() < p;
        private int Side() => _rng.NextDouble() < 0.5 ? -1 : 1;
        private const double Door = Width / 2;

        /// <summary>A block of concrete with the passage through it.</summary>
        private void Shell(double half, double high, double deep)
        {
            _o.Block(-half, -Door, Face, Face + deep, -0.4, high, Stuff.Concrete);
            _o.Block(Door, half, Face, Face + deep, -0.4, high, Stuff.Concrete);
            _o.Block(-Door, Door, Face, Face + deep, Height, high, Stuff.Concrete);
            _o.Block(-Door, Door, Dark, Dark + 0.2, -0.1, Height, Stuff.Dark);
            (_half, _high, _roof) = (half, high, high);
        }

        /// <summary>A slit to shoot from, in a frame that steps in.</summary>
        private void Embrasure(Pieces to, double x, double y, double z, double w)
        {
            to.Box(x, y, z, w, 0.02, 0.24, Stuff.Dark);
            foreach (int s in new[] { -1, 1 })
            {
                to.Box(x, y - 0.04, z + s * 0.19, w + 0.44, 0.10, 0.14, Stuff.Concrete);
                to.Box(x, y - 0.10, z + s * 0.32, w + 0.66, 0.22, 0.12, Stuff.Concrete);
                to.Box(x + s * (w / 2 + 0.11), y - 0.04, z, 0.22, 0.10, 0.52, Stuff.Concrete);
                to.Box(x + s * (w / 2 + 0.27), y - 0.10, z, 0.12, 0.22, 0.76, Stuff.Concrete);
            }
        }

        /// <summary>A heavy concrete block, half sunk into its mound.</summary>
        public Vec3 Block()
        {
            double half = In(5.5, 8), high = In(3.7, 4.6);
            Shell(half, high, 8);
            double over = In(0.2, 0.6);
            _o.Block(-half - 0.25, half + 0.25, Face - over, Face + 8.2, high, high + 0.38, Stuff.Concrete);
            _roof = high + 0.38;
            foreach (int s in new[] { -1, 1 })
            {
                if (Chance(0.8)) Embrasure(_o, s * (half - 2.1), Face, In(1.45, 1.75), In(1.0, 1.6));
                // buttresses at the corners
                if (Chance(0.7)) _o.Box(s * (half - 0.45), Face - 0.28, high / 2 - 0.5, 0.7, 0.55, high + 0.6, Stuff.Concrete, roll: -0.13);
                _o.Ball(s * (half + 1.6), 4.0, -0.4, 6.0, 11, In(4, 7), Stuff.Earth);
            }
            Hood(In(2.86, 3.0));
            if (Chance(0.5))
            {
                // an upper storey, set back, or what is left of it
                double w = In(1.6, 3), x = In(-0.5, 0.5) * (half - w), up = In(1.0, 1.7);
                _o.Block(x - w, x + w, Face + 1.6, Face + 6, _roof, _roof + up, Stuff.Concrete);
                Embrasure(_o, x, Face + 1.6, _roof + 0.55 * up, w);
            }
            _o.Ball(0, 13, -1, 24, 15, In(8, 12), Stuff.Earth);
            return new Vec3(-Door - 1.0, Face, 2.15);
        }

        /// <summary>A gate into a hillside, between wing walls.</summary>
        public Vec3 Portal()
        {
            double half = In(3.0, 3.9), high = In(3.6, 4.5);
            Shell(half, high, 2.4);
            _o.Block(-half - 0.18, half + 0.18, Face - 0.18, Face + 0.9, high, high + 0.28, Stuff.Concrete);
            double crown = In(0, 0.9);
            if (crown > 0.3) _o.Block(-1.5, 1.5, Face - 0.06, Face + 0.7, high + 0.28, high + 0.28 + crown, Stuff.Concrete);
            foreach (int s in new[] { -1, 1 })
            {
                _o.Block(Math.Min(s * (Door + 0.12), s * (Door + 0.62)), Math.Max(s * (Door + 0.12), s * (Door + 0.62)), Face - 0.16, Face, -0.3, high, Stuff.Concrete);
                // the wing walls step down as they come forward
                double open = In(0.45, 0.8), x = s * half, y = Face;
                const int n = 5;
                for (int i = 0; i < n; i++)
                {
                    double h = high - 0.2 - (high - 1.1) * (i + 0.5) / n, cx = x + s * Math.Sin(open) * (i + 0.5), cy = y - Math.Cos(open) * (i + 0.5) * 0.9;
                    double yaw = Math.Atan2(-Math.Cos(open) * 0.9, s * Math.Sin(open));
                    _o.Box(cx, cy, h / 2 - 0.2, 1.08, 0.45, h + 0.4, Stuff.Concrete, yaw: yaw);
                    _o.Box(cx, cy, h + 0.05, 1.12, 0.58, 0.12, Stuff.Concrete, yaw: yaw);
                    _taken.Add((cx, cy, 0.8));
                }
                _o.Ball(s * (half + 5.2), 2.0, -0.6, 9.4, 11, 2 * In(3.4, 4.6), Stuff.Earth);
            }
            _o.Ball(0, 11.5, -1, 26, 19.0, 2 * In(5.6, 7.4), Stuff.Earth);
            (_half, _roof) = (half, high + 0.28);
            return new Vec3(0, Face, (Height + 0.5 + high) / 2 + 0.05);
        }

        /// <summary>A round fort with a steel cupola; the gate is in a porch before it.</summary>
        public Vec3 Pillbox()
        {
            double high = In(2.9, 3.3), r = In(4.8, 6.0), y = 2.0 + r, drum = high + In(0.3, 1.0);
            Shell(In(2.0, 2.7), high, 3.4);
            double porch = _half;
            _o.Block(-porch - 0.15, porch + 0.15, Face - 0.3, Face + 3, high, high + 0.25, Stuff.Concrete);
            _o.Rod(new Vec3(0, y, -0.4), new Vec3(0, y, drum), r, Stuff.Concrete);
            _o.Rod(new Vec3(0, y, drum), new Vec3(0, y, drum + 0.42), r + 0.4, Stuff.Concrete);
            foreach (double a in new[] { -1.15, -0.72, 0.72, 1.15 })
            {
                if (!Chance(0.85)) continue;
                var e = new Pieces();
                Embrasure(e, 0, -r * 0.995, In(1.5, 1.9), 1.1);
                _o.Add(e, new Vec3(0, y, 0), a);
            }
            // the cupola
            double cx = In(-1.5, 1.5), cy = y - In(0.5, 2), top = drum + 0.42;
            _o.Rod(new Vec3(cx, cy, top), new Vec3(cx, cy, top + 0.35), 1.25, Stuff.Rust);
            _o.Ball(cx, cy, top + 0.35, 2.4, 2.4, 1.9, Stuff.Rust);
            _o.Box(cx + In(-0.4, 0.4), cy - 1.02, top + 0.72, 0.5, 0.35, 0.10, Stuff.Dark);
            foreach (int s in new[] { -1, 1 })
            {
                _o.Ball(s * (r + 1.6), y + In(-1.5, 1), -0.5, 6.5, 9, In(3.6, 5.5), Stuff.Earth);
                _taken.Add((s * 0.8 * r, y - 0.75 * r, 1.5));
            }
            _o.Ball(0, y + 7, -1, 24, 14, In(7, 10), Stuff.Earth);
            (_half, _high, _roof) = (porch, high, high + 0.25);
            return new Vec3(0, Face - 0.3, high + 0.125);
        }

        /// <summary>The way into some works: a low hall, a tower beside it, a stack, pipes.</summary>
        public Vec3 Works()
        {
            double half = In(4.4, 6), high = In(3.1, 3.6);
            Shell(half, high, 7);
            _o.Block(-half - 0.1, half + 0.1, Face - 0.12, Face + 7, high, high + 0.16, Stuff.Concrete);
            int s = Side();
            // the tower, with louvres
            double tw = In(1.3, 2.0), th = high + In(2.2, 4.2), tx = s * (half + tw - 0.3);
            _o.Block(tx - tw, tx + tw, Face + 0.6, Face + 5, -0.4, th, Stuff.Concrete);
            _o.Block(tx - tw - 0.2, tx + tw + 0.2, Face + 0.4, Face + 5.2, th, th + 0.2, Stuff.Concrete);
            _o.Box(tx, Face + 0.6, th - 1.0, 1.4 * tw, 0.04, 1.3, Stuff.Dark);
            for (int i = 0; i < 6; i++) if (Chance(0.85)) _o.Box(tx + In(-0.03, 0.03), Face + 0.55, th - 1.55 + 0.22 * i, 1.4 * tw, 0.14, 0.025, Stuff.Rust, roll: 0.6, pitch: Chance(0.2) ? In(-0.2, 0.2) : 0);
            _taken.Add((tx, 0.3, tw + 0.3));
            // the stack
            double sx = -s * In(0.4, 0.8) * half, sh = high + In(3, 6.5);
            _o.Rod(new Vec3(sx, 3.5, high), new Vec3(sx, 3.5, sh), In(0.3, 0.5), Stuff.Rust);
            _o.Rod(new Vec3(sx, 3.5, sh - 0.4), new Vec3(sx, 3.5, sh - 0.2), 0.58, Stuff.Rust);
            // windows, boarded up
            foreach (int f in new[] { -1, 1 })
            {
                double wx = f * (Door + half) / 2 + f * 0.25;
                if (half - Door < 2.6 && Chance(0.3)) continue;
                _o.Box(wx, Face - 0.005, 1.85, 1.3, 0.02, 0.9, Stuff.Dark);
                _o.Box(wx, Face - 0.05, 1.34, 1.5, 0.14, 0.09, Stuff.Concrete);
                for (int i = 0; i < 4; i++) if (Chance(0.75)) _o.Box(wx + In(-0.05, 0.05), Face - 0.04, 1.52 + 0.22 * i, 1.55, 0.03, 0.17, Stuff.Timber, pitch: In(-0.07, 0.07));
            }
            // a pipe along the front, over the gate
            double pz = high - 0.28;
            _o.Rod(new Vec3(-half + 0.2, Face - 0.22, pz), new Vec3(half - 0.2, Face - 0.22, pz), 0.09, Stuff.Rust);
            for (double x = -half + 0.5; x < half; x += 1.4) _o.Box(x, Face - 0.12, pz, 0.06, 0.26, 0.28, Stuff.Steel);
            double down = -s * (half - 0.3);
            _o.Rod(new Vec3(down, Face - 0.22, 0), new Vec3(down, Face - 0.22, pz), 0.09, Stuff.Rust);
            _o.Ball(0, 13, -1, 30, 14, In(5, 9), Stuff.Earth);
            _o.Ball(-s * (half + 3), 5, -0.5, 6, 9, In(2.5, 4.5), Stuff.Earth);
            return new Vec3(-s * (Door + 0.78), Face, 2.55);
        }

        /// <summary>A small roof over the gate.</summary>
        private void Hood(double z)
        {
            if (!Chance(0.6)) return;
            _o.Block(-1.75, 1.75, Face - 0.95, Face, z, z + 0.2, Stuff.Concrete);
            foreach (int s in new[] { -1, 1 }) _o.Box(s * 1.55, Face - 0.3, z - 0.2, 0.2, 0.6, 0.42, Stuff.Concrete, roll: 0.35);
        }

        // ---------------------------------------------------------------- what age and war did to it

        public void Dress()
        {
            // water ran down it for decades
            for (int i = (int)In(5, 12); i > 0; i--)
            {
                double x = In(-_half + 0.2, _half - 0.2), z1 = Math.Abs(x) < Door + 0.1 ? _high : In(0.6, 1) * _high, l = In(0.4, 0.8 * z1), w = In(0.05, 0.3);
                if (Math.Abs(x) < Door + 0.2) l = Math.Min(l, z1 - Height - 0.05);
                if (l > 0.1) _o.Block(x - w / 2, x + w / 2, Face - 0.006, Face, z1 - l, z1, Stuff.Stain);
            }
            // hits: a dark hollow in a ring of broken edge
            for (int i = (int)In(0, 7); i > 0; i--)
            {
                double x = Side() * In(Door + 0.45, _half - 0.3), z = In(0.5, _high - 0.4), r = In(0.10, 0.32);
                if (Math.Abs(x) > _half - 0.2) continue;
                _o.Ball(x, Face, z, 2.5 * r, 0.05, 2.3 * r, Stuff.Stain);
                _o.Ball(x, Face, z, 1.5 * r, 0.075, 1.4 * r, Stuff.Dark);
                if (r > 0.2) for (int k = 0; k < 3; k++) _o.Rod(new Vec3(x + In(-0.8, 0.8) * r, Face + 0.02, z + In(-0.8, 0.8) * r), new Vec3(x + In(-1.2, 1.2) * r, Face - In(0.1, 0.3), z + In(-1.2, 1.2) * r), 0.009, Stuff.Rust);
            }
            // a lamp over the gate, dead
            _o.Box(0.02, Face - 0.05, Height + 0.62, 0.22, 0.12, 0.12, Stuff.Steel);
            _o.Ball(0.02, Face - 0.14, Height + 0.58, 0.16, 0.16, 0.16, Stuff.Glass);
            // stripes on the edge of the opening
            if (Chance(0.45))
                foreach (int s in new[] { -1, 1 })
                    for (int i = 0; i < 9; i++) _o.Box(s * (Door + 0.09), Face - 0.004, 0.13 + 0.244 * i, 0.16, 0.008, 0.234, i % 2 == 0 ? Stuff.Sign : Stuff.Black);
            // what came down lies at the foot of the wall
            for (int i = (int)In(6, 16); i > 0; i--)
            {
                double x = Side() * In(Lane + 0.3, _half + 0.8), d = In(0.12, 0.6);
                _o.Box(x, Face - In(0.2, 1.5), d * 0.18, d, d * In(0.6, 1), d * In(0.4, 0.8), Stuff.Concrete, yaw: In(0, 3), pitch: In(-0.4, 0.4), roll: In(-0.4, 0.4));
            }
            // the roof: breathers and an aerial
            for (int i = (int)In(0, 4); i > 0; i--)
            {
                double x = In(-_half + 0.4, _half - 0.4), y = Face + In(0.5, 1.6), h = In(0.4, 1.1), r = In(0.06, 0.13), a = In(-0.6, 0.6);
                var to = new Vec3(x + 0.35 * Math.Sin(a), y - 0.35 * Math.Cos(a), _roof + h);
                _o.Rod(new Vec3(x, y, _roof), new Vec3(x, y, _roof + h + r), r, Stuff.Rust);
                _o.Rod(new Vec3(x, y, _roof + h), to, r, Stuff.Rust);
                _o.Rod(to + new Vec3(0, 0, r), to - new Vec3(0, 0, 0.16), r * 1.15, Stuff.Rust);
            }
            if (Chance(0.6)) Mast(In(-0.8, 0.8) * _half, Face + 1.4, _roof, In(3, 7));
        }

        /// <summary>A mast of lattice with stays.</summary>
        private void Mast(double x, double y, double z, double h)
        {
            const double r = 0.14;
            double lean = Chance(0.3) ? In(-0.25, 0.25) : In(-0.03, 0.03);
            Vec3 P(double up, int leg) => new(x + lean * up + r * Math.Cos(leg * 2.094), y + r * Math.Sin(leg * 2.094), z + up);
            for (int k = 0; k < 3; k++) _o.Rod(P(0, k), P(h, k), 0.018, Stuff.Rust);
            int n = (int)(h / 0.45);
            for (int i = 0; i < n; i++) for (int k = 0; k < 3; k++) _o.Rod(P(h * i / n, k), P(h * (i + 1) / n, (k + 1) % 3), 0.009, Stuff.Rust);
            for (int i = 0; i < 4; i++) _o.Rod(new Vec3(x + lean * h - 0.5 + 0.08 * i, y, z + h - 0.25 * i), new Vec3(x + lean * h + 0.5 - 0.08 * i, y, z + h - 0.25 * i), 0.012, Stuff.Rust);
            foreach (int s in new[] { -1, 1 }) if (Chance(0.8)) _o.Rod(new Vec3(x + lean * 0.8 * h, y, z + 0.8 * h), new Vec3(x + s * Math.Min(2.2, 0.5 * h), y + 0.5, z), 0.007, Stuff.Black);
        }

        // ---------------------------------------------------------------- the field

        /// <summary>A free place on the field, its edges kept off the way to the gate (null: no luck).</summary>
        private (double X, double Y)? Spot(double r, double y0, double y1, double x1 = 11)
        {
            for (int i = 0; i < 25; i++)
            {
                double x = Side() * In(Lane + r, x1), y = In(y0, y1);
                bool free = true;
                foreach (var (tx, ty, tr) in _taken) free &= Math.Sqrt((x - tx) * (x - tx) + (y - ty) * (y - ty)) > r + tr;
                if (!free) continue;
                _taken.Add((x, y, r));
                return (x, y);
            }
            return null;
        }

        public void Litter()
        {
            // a slab before the gate, ruts that lead to it
            if (Chance(0.6)) _o.Block(-In(2.2, 3.4), In(2.2, 3.4), Face - In(2.5, 5), Face, -0.2, 0.004, Stuff.Concrete);
            foreach (int s in new[] { -1, 1 })
            {
                double x = s * In(0.75, 0.95);
                for (double y = Field + 2; y < Face - 0.6; y += 0.55) _o.Box(x + 0.12 * Math.Sin(0.6 * y), y, 0, 0.24, 0.6, 0.012, Stuff.Mud, yaw: -0.072 * Math.Cos(0.6 * y));
            }
            int big = (int)In(0, 4.99);
            if (big == 0 && Spot(2.6, -13, -5) is { } w) Truck(w.X, w.Y, In(0, 6.28));
            if (big == 1 && Spot(1.4, -8, -3) is { } g) Booth(g.X, g.Y, g.X > 0 ? 1.57 + In(-0.2, 0.2) : -1.57 + In(-0.2, 0.2));
            if (big == 2 && Spot(2.0, -10, -4) is { } t) Tank(t.X, t.Y);
            if (big == 3) for (int i = 0; i < 9; i++) Tooth(Side() * (Lane + 0.7 + 1.35 * (i / 2) + In(-0.1, 0.1)), -11.5 + In(-0.15, 0.15) - (i % 2) * 1.6);
            if (big == 4 && Spot(2.2, -14, -6) is { } c) Graves(c.X, c.Y, (int)In(3, 7));
            if (Chance(0.65)) foreach (int s in new[] { -1, 1 }) if (Chance(0.75)) Sacks(s * (Lane + 0.95), Face - In(1.0, 2.2), In(-0.35, 0.35));
            for (int i = (int)In(0, 5); i > 0; i--) if (Spot(0.8, -17, -3) is { } h) Hedgehog(h.X, h.Y, In(0.55, 0.8));
            if (Chance(0.6) && Spot(0.9, -9, -1.6, 6) is { } d)
                for (int i = 0; i < (int)In(2, 6); i++)
                {
                    double x = d.X + In(-0.6, 0.6), y = d.Y + In(-0.6, 0.6), a = In(0, 3.1);
                    if (Chance(0.6)) _o.Rod(new Vec3(x, y, 0), new Vec3(x, y, 0.88), 0.29, Chance(0.7) ? Stuff.Rust : Stuff.Steel);
                    else _o.Rod(new Vec3(x - 0.44 * Math.Cos(a), y - 0.44 * Math.Sin(a), 0.28), new Vec3(x + 0.44 * Math.Cos(a), y + 0.44 * Math.Sin(a), 0.28), 0.29, Stuff.Rust);
                }
            if (Chance(0.75)) Fence(In(-10.5, -7));
            for (int i = (int)In(1, 3.5); i > 0; i--) if (Spot(0.4, -18, -4) is { } p) Board(p.X, p.Y);
            if (Chance(0.55) && Spot(0.4, -12, -3, 7) is { } l) Lamp(l.X, l.Y);
            // water, craters, humps of earth
            for (int i = (int)In(3, 9); i > 0; i--) if (Spot(0.9, -20, -2, 13) is { } p) _o.Ball(p.X, p.Y, 0, In(0.8, 2.2), In(0.6, 1.5), 0.02, Stuff.Glass, yaw: In(0, 3));
            for (int i = (int)In(2, 5); i > 0; i--)
            {
                double x = Side() * In(8, 15), y = In(-19, -6);
                _o.Ball(x, y, -0.3, In(6, 12), In(6, 12), In(1.2, 2.6), Stuff.Earth);
            }
        }

        private void Hedgehog(double x, double y, double l)
        {
            double a = In(0, 3), h = 0.58 * l;
            for (int k = 0; k < 3; k++)
            {
                double b = a + k * 2.094;
                var d = new Vec3(0.816 * Math.Cos(b), 0.816 * Math.Sin(b), 0.577) * l;
                _o.Rod(new Vec3(x, y, h) - d, new Vec3(x, y, h) + d, 0.06, Stuff.Rust);
            }
        }

        private void Tooth(double x, double y)
        {
            double yaw = In(-0.15, 0.15);
            _taken.Add((x, y, 0.6));
            for (int i = 0; i < 4; i++) _o.Box(x, y, 0.13 + 0.24 * i, 0.95 - 0.2 * i, 0.95 - 0.2 * i, 0.26, Stuff.Concrete, yaw: yaw);
        }

        private void Sacks(double x, double y, double yaw)
        {
            _taken.Add((x, y, 1.0));
            var w = new Pieces();
            int rows = (int)In(3, 6);
            for (int r = 0; r < rows; r++)
                for (int i = 0; i < 4 - (r % 2); i++)
                    if (r < 2 || Chance(0.85)) w.Ball(-0.66 + 0.44 * i + 0.22 * (r % 2), In(-0.03, 0.03), 0.08 + 0.145 * r, 0.52, 0.34, 0.2, Stuff.Sack, yaw: In(-0.12, 0.12));
            _o.Add(w, new Vec3(x, y, 0), yaw);
        }

        /// <summary>Posts and wire right across the field, with a gap where the way is.</summary>
        private void Fence(double y)
        {
            foreach (int s in new[] { -1, 1 })
            {
                Vec3? was = null;
                for (double x = Lane + 0.5; x < 14; x += In(1.9, 2.4))
                {
                    var foot = new Vec3(s * x, y + In(-0.2, 0.2), -0.1);
                    Vec3 top = foot + new Vec3(In(-0.2, 0.2), In(-0.25, 0.25), 1.45);
                    bool down = false;
                    foreach (var (tx, ty, tr) in _taken) down |= Math.Abs(tx - foot.X) < tr + 0.1 && Math.Abs(ty - foot.Y) < tr + 0.1;
                    if (down || Chance(0.08)) { was = null; continue; }
                    _o.Rod(foot, top, 0.035, Stuff.Rust);
                    if (was is { } from)
                        foreach (double up in new[] { 0.3, 0.62, 0.95 })
                        {
                            if (Chance(0.15)) continue;
                            Vec3 a = from + new Vec3(0, 0, -(1 - up) * 1.35), b = top + new Vec3(0, 0, -(1 - up) * 1.35), m = (a + b) * 0.5 - new Vec3(0, 0, In(0.02, 0.18));
                            _o.Rod(a, m, 0.007, Stuff.Rust);
                            _o.Rod(m, b, 0.007, Stuff.Rust);
                        }
                    was = top;
                }
            }
        }

        private void Board(double x, double y)
        {
            double a = In(-0.3, 0.3), lean = In(-0.15, 0.15);
            _o.Box(x, y, 0.55, 0.05, 0.05, 1.3, Stuff.Timber, yaw: a, pitch: lean);
            _o.Box(x + lean * 0.5, y - 0.03, 1.05, 0.5, 0.02, 0.34, Stuff.Sign, yaw: a, pitch: lean);
            _o.Box(x + lean * 0.5, y - 0.045, 1.05, 0.4, 0.02, 0.05, Stuff.Black, yaw: a, pitch: lean + 0.7);
            _o.Box(x + lean * 0.5, y - 0.045, 1.05, 0.4, 0.02, 0.05, Stuff.Black, yaw: a, pitch: lean - 0.7);
        }

        private void Lamp(double x, double y)
        {
            double h = In(3.6, 5), lean = In(-0.08, 0.08), s = x > 0 ? -1 : 1;
            var top = new Vec3(x + lean * h, y, h);
            _o.Rod(new Vec3(x, y, -0.1), top, 0.06, Stuff.Rust);
            _o.Rod(top, top + new Vec3(s * 0.7, 0, 0.15), 0.035, Stuff.Rust);
            _o.Rod(top + new Vec3(s * 0.7, 0, 0.18), top + new Vec3(s * 0.7, 0, 0.0), 0.16, Stuff.Steel);
            if (Chance(0.5)) _o.Box(x + lean * 2.6, y - 0.16, 2.6, 0.26, 0.3, 0.22, Stuff.Steel, yaw: In(-0.4, 0.4));
        }

        private void Booth(double x, double y, double yaw)
        {
            var b = new Pieces();
            b.Block(-0.8, 0.8, -0.8, 0.8, 0, 0.95, Stuff.Timber);
            foreach (int s in new[] { -1, 1 }) foreach (int f in new[] { -1, 1 }) b.Box(s * 0.75, f * 0.75, 1.45, 0.1, 0.1, 1.05, Stuff.Timber);
            b.Block(-0.72, 0.72, -0.72, 0.72, 0.95, 1.95, Stuff.Dark);
            b.Box(0, 0, 2.05, 2.0, 2.0, 0.12, Stuff.Rust, roll: 0.08);
            _o.Add(b, new Vec3(x, y, 0), yaw);
            // the barrier it was there for, up or broken off
            double to = x > 0 ? -1 : 1, up = In(0.9, 1.25);
            _o.Rod(new Vec3(x + to * 1.1, y - 1.1, 0), new Vec3(x + to * 1.1, y - 1.1, 1.0), 0.06, Stuff.Steel);
            for (int i = 0; i < 6; i++)
            {
                Vec3 At(double l) => new(x + to * (1.1 - l * Math.Cos(up) * 0.4), y - 1.1, 0.95 + l * Math.Sin(up));
                _o.Rod(At(0.5 * i), At(0.5 * i + 0.5), 0.04, i % 2 == 0 ? Stuff.Sign : Stuff.Rust);
            }
        }

        private void Tank(double x, double y)
        {
            double r = In(0.9, 1.25), z = r + In(0.8, 1.6), l = In(1.4, 1.9);
            _o.Rod(new Vec3(x - l, y, z), new Vec3(x + l, y, z), r, Stuff.Rust);
            foreach (int s in new[] { -1, 1 })
            {
                _o.Ball(x + s * l, y, z, 0.6, 2 * r, 2 * r, Stuff.Rust);
                foreach (int f in new[] { -1, 1 }) _o.Rod(new Vec3(x + s * 0.7 * l, y + f * 0.8 * r, -0.1), new Vec3(x + s * 0.7 * l, y + f * 0.6 * r, z), 0.06, Stuff.Rust);
            }
            _o.Rod(new Vec3(x, y - 0.5 * r, z), new Vec3(x, y - 0.5 * r, 0), 0.05, Stuff.Rust);
        }

        /// <summary>A lorry that got no further.</summary>
        private void Truck(double x, double y, double yaw)
        {
            var t = new Pieces();
            t.Box(0, 0, 0.72, 4.6, 0.8, 0.18, Stuff.Rust);
            t.Box(1.75, 0, 1.35, 1.0, 1.85, 1.15, Stuff.Rust);
            t.Box(1.78, 0, 1.62, 1.02, 1.6, 0.42, Stuff.Black);
            t.Box(2.45, 0, 1.05, 0.6, 1.3, 0.6, Stuff.Rust);
            t.Box(-0.75, 0, 0.92, 3.1, 1.95, 0.12, Stuff.Timber);
            foreach (int s in new[] { -1, 1 })
            {
                if (Chance(0.8)) t.Box(-0.75, s * 0.95, 1.2, 3.1, 0.06, 0.45, Stuff.Timber, roll: s * In(0, 0.25));
                foreach (double wx in new[] { 1.9, -0.9, -1.9 }) if (Chance(0.8)) t.Rod(new Vec3(wx, s * 0.78, 0.44), new Vec3(wx, s * 1.03, 0.44), 0.46, Stuff.Black);
                // hoops of the cover
            }
            for (int i = 0; i < 4; i++)
            {
                double hx = -2.1 + 0.9 * i;
                if (!Chance(0.8)) continue;
                foreach (int s in new[] { -1, 1 })
                {
                    t.Rod(new Vec3(hx, s * 0.95, 0.95), new Vec3(hx, s * 0.95, 1.9), 0.02, Stuff.Rust);
                    t.Rod(new Vec3(hx, s * 0.95, 1.9), new Vec3(hx, 0, 2.25), 0.02, Stuff.Rust);
                }
            }
            _o.Add(t, new Vec3(x, y, -0.12), yaw);
        }

        private void Graves(double x, double y, int count)
        {
            for (int i = 0; i < count; i++)
            {
                double gx = x + (i % 3 - 1) * 1.15 + In(-0.1, 0.1), gy = y + (i / 3) * 1.9 - 0.9;
                if (Math.Abs(gx) < Lane + 0.5) continue;
                double lean = In(-0.18, 0.18);
                _o.Ball(gx, gy - 0.6, 0, 0.75, 1.7, 0.4, Stuff.Earth);
                _o.Box(gx, gy + 0.35, 0.45, 0.07, 0.05, 1.1, Stuff.Timber, pitch: lean);
                _o.Box(gx + 0.3 * lean, gy + 0.32, 0.74, 0.5, 0.05, 0.07, Stuff.Timber, pitch: lean);
                if (Chance(0.3)) _o.Ball(gx + 0.55 * lean, gy + 0.35, 1.02, 0.26, 0.3, 0.2, Stuff.Rust);
            }
        }
    }
}
