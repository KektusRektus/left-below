using System;
using System.Collections.Generic;
using Godot;

namespace LeftBelow.Game.Terminal;

/// <summary>A small moving drawing of what a module does, for the help window: a few seconds, over and over. Seen from the side
/// (a floor, a unit, what comes) or, for what looks all round, from above. Nothing in it is measured or simulated.</summary>
public partial class ModuleDemo : Control
{
    private const float W = 380, H = 124, Floor = 106;
    private static readonly Color Data = TerminalStyle.WsSel, Hot = new("#ffe27a"), Wall = new("#4a4332"), Dim = new("#6d6146"), Enemy = TerminalStyle.Bad, Unit = TerminalStyle.Acc, Soft = new("#ffb00033");

    private readonly Action<ModuleDemo> _play;
    private readonly float _period;
    /// <summary>Seconds since the scene began, and since the window opened.</summary>
    private float _t, _all;

    private ModuleDemo(Action<ModuleDemo> play, float period)
    {
        (_play, _period) = (play, period);
        CustomMinimumSize = new Vector2(W, H);
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        TextureFilter = TextureFilterEnum.Nearest;
    }

    public ModuleDemo() : this(_ => { }, 1) { }

    public static bool Has(string id) => Scenes.ContainsKey(id);
    /// <summary>Null: there is none for this.</summary>
    public static ModuleDemo? Of(string id) => Scenes.TryGetValue(id, out var s) ? new ModuleDemo(s.Play, s.Period) : null;
    public static IReadOnlyCollection<string> All => Scenes.Keys;

    public override void _Process(double delta)
    {
        _all += (float)delta;
        _t = _all % _period;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(0, 0, W, H), TerminalStyle.View);
        _play(this);
        DrawRect(new Rect2(0.5f, 0.5f, W - 1, H - 1), TerminalStyle.Line2, false, 1);
    }

    // ---------------------------------------------------------------- what the drawings are made of

    /// <summary>How far the time is from a to b [0..1].</summary>
    private float K(float a, float b) => Mathf.Clamp((_t - a) / (b - a), 0, 1);
    private bool In(float a, float b) => _t >= a && _t < b;
    private static Vector2 P(float x, float y) => new(x, y);
    private void Line(Vector2 a, Vector2 b, Color c, float w = 1.5f) => DrawLine(a, b, c, w);
    private void Box(float x, float y, float w, float h, Color c) => DrawRect(new Rect2(Mathf.Round(x), Mathf.Round(y), w, h), c);
    private void Frame(float x, float y, float w, float h, Color c) => DrawRect(new Rect2(Mathf.Round(x) + .5f, Mathf.Round(y) + .5f, w, h), c, false, 1);
    private void Dot(Vector2 p, Color c, float s = 3) => Box(p.X - s / 2, p.Y - s / 2, s, s, c);
    private void Ground() => Line(P(0, Floor), P(W, Floor), Wall, 2);
    private void Ring(Vector2 c, float r, Color col, float from = 0, float to = Mathf.Tau, float w = 1.5f) { if (r > 1) DrawArc(c, r, from, to, 40, col, w); }
    private static Color Fade(Color c, float a) => c with { A = c.A * Mathf.Clamp(a, 0, 1) };

    /// <summary>A cone of light or of anything else, ahead of a point.</summary>
    private void Cone(Vector2 from, float reach, float half, Color c, float up = 0)
    {
        var l = new Vector2[10];
        l[0] = from;
        for (int i = 0; i < 9; i++) l[i + 1] = from + reach * Vector2.FromAngle(-up - half + 2 * half * i / 8);
        if (reach > 2) DrawColoredPolygon(l, c);
    }

    /// <summary>A tracked unit from the side, its nose at <paramref name="x"/> + 34. Where its sensors are is returned.</summary>
    private Vector2 Robot(float x, Color? colour = null, float y = Floor)
    {
        Color c = colour ?? Unit;
        Box(x, y - 9, 34, 8, Fade(c, .45f));
        Frame(x, y - 9, 33, 8, c);
        for (int i = 0; i < 4; i++) Dot(P(x + 5 + 8 * i, y - 5), c);
        Box(x + 4, y - 18, 24, 9, Fade(c, .3f));
        Frame(x + 4, y - 18, 24, 9, c);
        Box(x + 24, y - 23, 6, 5, c);
        return P(x + 31, y - 20);
    }

    /// <summary>What hunts: tall and thin.</summary>
    private void Thing(float x, Color? colour = null, bool walks = true, float lean = 0, float y = Floor)
    {
        Color c = colour ?? Enemy;
        float s = walks ? Mathf.Sin(_all * 9) * 6 : 3;
        Vector2 hip = P(x + lean * 14, y - 26), neck = P(x + lean * 34, y - 52);
        Line(hip, P(x - s, y), c, 2);
        Line(hip, P(x + s, y), c, 2);
        Line(hip, neck, c, 4);
        Line(neck + P(0, 6), neck + P(-9, 22 + s), c, 1.5f);
        Line(neck + P(0, 6), neck + P(9, 22 - s), c, 1.5f);
        Box(neck.X - 4, neck.Y - 8, 8, 8, c);
    }

    /// <summary>One that was hit: it lies.</summary>
    private void Down(float x) { Line(P(x - 22, Floor - 4), P(x + 14, Floor - 4), Fade(Enemy, .6f), 4); Box(x + 14, Floor - 8, 8, 7, Fade(Enemy, .6f)); }

    private void Bar(float x, float y, float w, float k, Color c) { Frame(x, y, w, 7, Dim); Box(x + 2, y + 2, Mathf.Round((w - 3) * Mathf.Clamp(k, 0, 1)), 4, c); }
    private void Battery(float x, float y, float k) { Bar(x, y, 28, k, k < .25f ? Enemy : Unit); Box(x + 29, y + 2, 2, 4, Dim); }

    private void Text(Vector2 at, string s, Color c, int size = 12) => DrawString(TerminalStyle.FontOf(TerminalStyle.Type.Control), at, s, HorizontalAlignment.Left, -1, size, c);
    private static string N(double v, string f = "0.0") => v.ToString(f, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A blast: a flash, a ring, pieces.</summary>
    private void Blast(Vector2 at, float k, float size)
    {
        if (k is <= 0 or >= 1) return;
        DrawCircle(at, size * (.35f + .65f * k), Fade(Hot, .8f * (1 - k)));
        Ring(at, size * 1.3f * k, Fade(Enemy, 1 - k), w: 2);
        for (int i = 0; i < 14; i++) Dot(at + Vector2.FromAngle(i * 2.4f) * size * (1 + .5f * (i % 3)) * k, Fade(Unit, 1 - k), 2);
    }

    private void Waves(Vector2 from, float reach, float every, Color c, float half = Mathf.Pi, float toward = 0)
    {
        for (int i = 0; i < 3; i++)
        {
            float k = (_all / every + i / 3f) % 1;
            Ring(from, reach * k, Fade(c, 1 - k), toward - half, toward + half);
        }
    }

    /// <summary>A room from above, for what looks all round: walls as pairs of points.</summary>
    private static readonly (Vector2 A, Vector2 B)[] Room =
    {
        (P(70, 14), P(230, 14)), (P(230, 14), P(230, 40)), (P(230, 40), P(330, 40)), (P(330, 40), P(330, 78)), (P(330, 78), P(230, 78)), (P(230, 78), P(230, 110)), (P(230, 110), P(70, 110)), (P(70, 110), P(70, 14)),
        (P(170, 78), P(190, 78)), (P(190, 78), P(190, 94)), (P(190, 94), P(170, 94)), (P(170, 94), P(170, 78)),
    };

    private void Plan(float seen)
    {
        foreach (var (a, b) in Room) Line(a, b, Fade(Wall, seen));
    }

    /// <summary>Where a ray from there ends in the room.</summary>
    private static Vector2 Ends(Vector2 from, float angle)
    {
        Vector2 d = Vector2.FromAngle(angle);
        float best = 400;
        foreach (var (a, b) in Room)
        {
            Vector2 e = b - a, o = a - from;
            float n = d.X * e.Y - d.Y * e.X;
            if (Mathf.Abs(n) < 1e-4f) continue;
            float t = (o.X * e.Y - o.Y * e.X) / n, u = (o.X * d.Y - o.Y * d.X) / n;
            if (t > 0 && t < best && u is >= 0 and <= 1) best = t;
        }
        return from + d * best;
    }

    private void Above(Vector2 at, Color c) { Box(at.X - 8, at.Y - 6, 16, 12, Fade(c, .4f)); Frame(at.X - 8, at.Y - 6, 16, 12, c); Box(at.X + 4, at.Y - 2, 4, 4, c); }

    /// <summary>A door seen from the side, standing or gone.</summary>
    private void Door(float x, float up)
    {
        Box(x - 3, 20, 10, 14, Wall);
        Box(x, 34, 4, (Floor - 34) * (1 - up), Dim);
    }

    // ---------------------------------------------------------------- the scenes

    private static readonly Dictionary<string, (Action<ModuleDemo> Play, float Period)> Scenes = new()
    {
        ["tof"] = (d =>
        {
            d.Ground();
            float x = 40 + 90 * d.K(0, 4);
            Vector2 eye = d.Robot(x);
            d.Box(300, 24, 8, Floor - 24, Wall);
            d.Cone(eye, 150, .38f, Fade(Data, .10f));
            for (int i = 0; i < 8; i++)
            {
                float a = -.36f + .72f * i / 7;
                Vector2 to = eye + Vector2.FromAngle(a) * 150;
                if (Mathf.Sin(a) > 0) to = eye + Vector2.FromAngle(a) * Mathf.Min(150, (Floor - eye.Y) / Mathf.Sin(a));
                float wall = (300 - eye.X) / Mathf.Cos(a);
                if (wall < (to - eye).Length()) to = eye + Vector2.FromAngle(a) * wall;
                if ((to - eye).Length() < 149) d.Dot(to, Data, 4);
            }
        }, 4.6f),
        ["lidar"] = (d =>
        {
            Vector2 at = P(125, 60);
            float spin = d._t * 5;
            for (int i = 0; i < 150; i++)
            {
                float a = i * Mathf.Tau / 150;
                if (a < spin) d.Dot(Ends(at, a), Fade(Data, .9f), 2);
            }
            d.Line(at, Ends(at, spin), Fade(Data, .8f));
            d.Above(at, Unit);
        }, 4),
        ["camera"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(20);
            d.Cone(eye, 150, .34f, Fade(Hot, .14f), .05f);
            float x = 214 - 60 * d.K(.5f, 3);
            d.Thing(x, x < 200 ? Enemy : Fade(Enemy, .15f), d._t < 3);
            d.Box(262, 14, 104, 78, new Color("#1b1d20"));
            d.Frame(262, 14, 104, 78, Dim);
            if (d._t < 1.4f) return;
            Color grey = new("#9a9a94");
            d.Line(P(262, 78), P(366, 78), Fade(grey, .4f));
            d.Box(308, 34, 8, 8, grey);
            d.Box(310, 42, 4, 22, grey);
            d.Line(P(312, 62), P(306, 78), grey, 3);
            d.Line(P(312, 62), P(318, 78), grey, 3);
            if (d._t > 2) d.Frame(298, 29, 28, 52, Enemy);
        }, 5),
        ["laser"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(70);
            var shape = new[] { P(200, Floor), P(200, 70), P(226, 70), P(226, 44), P(238, 44), P(238, Floor) };
            for (int i = 0; i + 1 < shape.Length; i++) d.Line(shape[i], shape[i + 1], Wall, 2);
            float k = d.K(.4f, 4);
            for (int i = 0; i < 40; i++)
            {
                if (i / 40f > k) break;
                float y = Floor - 62f * i / 40;
                d.Dot(P(y > 70 ? 199 : 225, y), Data, 2);
            }
            float now = Floor - 62 * k;
            if (k is > 0 and < 1) d.Line(eye, P(now > 70 ? 199 : 225, now), Enemy, 1);
        }, 5),
        ["thermal"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(20);
            d.Cone(eye, 200, .32f, Fade(new Color("#7a3cff"), .12f), .05f);
            d.Box(120, 60, 26, Floor - 60, Fade(Wall, .35f));
            float x = 215 - 25 * d.K(0, 4);
            d.Thing(x, Fade(Wall, .4f), false);
            d.Box(262, 14, 104, 78, new Color("#140a2a"));
            d.Frame(262, 14, 104, 78, Dim);
            for (int j = 0; j < 7; j++)
                for (int i = 0; i < 9; i++)
                {
                    float w = Mathf.Exp(-(Mathf.Pow(i - (6.5f - 2 * d.K(0, 4)), 2) * .9f + Mathf.Pow(j - 3, 2) * .16f)) + .06f * Mathf.Sin(i * 7 + j * 3 + d._all * 5);
                    d.Box(263 + i * 11.4f, 15 + j * 11, 11, 11, new Color("#1c0f45").Lerp(new Color("#ff5a1f"), Mathf.Clamp(w * 1.5f, 0, 1)).Lerp(Hot, Mathf.Clamp(w * 2 - 1.1f, 0, 1)));
                }
        }, 5),
        ["sonar"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(60);
            d.Line(P(230, 60), P(230, Floor), Dim, 1);
            d.Line(P(230, 60), P(300, 60), Fade(Dim, .5f), 1);
            float k = d.K(0, 1), b = d.K(1, 2);
            if (k < 1) d.Ring(eye, 134 * k, Data, -.3f, .3f, 2);
            else if (b < 1) d.Ring(P(230, eye.Y), 134 * b, Fade(Data, .7f), Mathf.Pi - .5f, Mathf.Pi + .5f, 2);
            else d.Text(P(eye.X - 26, 60), "1.9 m", Data, 14);
            if (d._t > 1) d.Frame(224, eye.Y - 6, 12, 12, Data);
        }, 3),
        ["rangefinder"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(14);
            float far = 170 + 180 * d.K(1.2f, 2.8f);
            d.Box(far, 24, 8, Floor - 24, Wall);
            d.Line(eye, P(far, eye.Y), Enemy, 1);
            d.Dot(P(far, eye.Y), Enemy, 5);
            d.Text(P(60, 60), $"{N((far - eye.X) / 8.2)} m", Data, 16);
        }, 4),
        ["microphone"] = (d =>
        {
            d.Ground();
            d.Box(180, 14, 8, Floor - 14, Wall);
            float x = 330 - 110 * d.K(0, 4);
            d.Thing(x, Fade(Enemy, .35f));
            float step = d._all * 1.4f % 1;
            d.Ring(P(x, Floor - 2), 190 * step, Fade(Data, .8f * (1 - step)), Mathf.Pi, Mathf.Tau);
            Vector2 eye = d.Robot(50);
            d.Ring(eye + P(-14, -4), 13, Dim);
            if (step > .55f) { d.Line(eye + P(-14, -4), eye + P(8, -4), Data, 3); d.Dot(eye + P(10, -4), Data, 6); }
        }, 4.4f),
        ["radar"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(30);
            d.Box(150, 14, 5, Floor - 14, Fade(Wall, .8f));
            bool moves = d._t < 1.8f || d._t > 3.4f;
            float x = 300 - 50 * d.K(0, 1.8f) - 45 * d.K(3.4f, 5);
            d.Waves(eye, 270, 1.5f, Fade(Data, .7f), .28f);
            d.Thing(x, Fade(Enemy, moves ? .6f : .2f), moves);
            if (moves) d.Frame(x - 14, Floor - 64, 28, 62, Data);
        }, 5),
        ["sounder"] = (d =>
        {
            Vector2 at = P(125, 60);
            float r = 230 * d.K(.2f, 1.6f);
            for (int i = 0; i < 110; i++)
            {
                Vector2 e = Ends(at, i * Mathf.Tau / 110);
                if ((e - at).Length() < r) d.Dot(e, Data, 2);
            }
            if (r < 230) d.Ring(at, r, Fade(Hot, .8f), w: 2);
            d.Above(at, Unit);
            // who heard it
            Vector2 who = P(310, 60) - P(70 * d.K(2, 4), 0);
            d.Dot(who, Fade(Enemy, d._t > 1.3f ? 1 : .25f), 9);
        }, 4.4f),
        ["magnetometer"] = (d =>
        {
            d.Ground();
            float x = 20 + 220 * d.K(0, 4);
            d.Box(200, Floor + 4, 50, 8, Enemy);
            for (int i = 1; i < 4; i++) d.Ring(P(225, Floor + 6), 26 * i, Fade(Enemy, .35f), Mathf.Pi, Mathf.Tau);
            Vector2 eye = d.Robot(x);
            float near = Mathf.Exp(-Mathf.Pow((x + 17 - 225) / 60, 2)), a = -Mathf.Pi / 2 + 1.9f * near + .06f * Mathf.Sin(d._all * 14) * near;
            Vector2 c = P(330, 44);
            d.Ring(c, 24, Dim);
            d.Line(c, c + Vector2.FromAngle(a) * 20, Enemy, 3);
            d.Line(c, c - Vector2.FromAngle(a) * 20, Data, 3);
            d.Bar(300, 78, 60, .12f + .85f * near, near > .5f ? Enemy : Unit);
        }, 4.6f),
        ["environment"] = (d =>
        {
            d.Ground();
            for (int i = 0; i < 26; i++)
            {
                float s = i * 1.7f;
                d.DrawCircle(P(230 + 58 * Mathf.Sin(s * 3 + d._all * .2f), Floor - 8 - 24 * Mathf.Abs(Mathf.Sin(s + d._all * .3f))), 9, new Color("#8fd14f") with { A = .10f });
            }
            float x = 20 + 150 * d.K(0, 2.6f);
            d.Robot(x);
            float k = d.K(1.9f, 4.4f);
            d.Bar(300, 24, 60, k, k > .6f ? Enemy : Unit);
            if (k > .6f && d._all % .5f < .3f) d.Text(P(300, 54), "CH4", Enemy, 16);
        }, 5),
        ["geiger"] = (d =>
        {
            d.Ground();
            Vector2 s = P(320, Floor - 12);
            d.Box(308, Floor - 24, 24, 24, Fade(new Color("#ffd400"), .5f));
            d.Frame(308, Floor - 24, 24, 24, new Color("#ffd400"));
            float x = 14 + 190 * d.K(0, 4);
            for (int i = 0; i < 16; i++)
            {
                float k = (d._all * .9f + i * .371f) % 1, a = Mathf.Pi + (i * .618f % 1) * Mathf.Pi;
                d.Dot(s + Vector2.FromAngle(a) * 170 * k, Fade(new Color("#ffd400"), .8f * (1 - k)), 2);
            }
            d.Robot(x);
            float rate = 1.5f + 22 * Mathf.Pow(d.K(0, 4), 2);
            for (int i = 0; i < 34; i++)
            {
                float when = d._all - i * .05f;
                bool click = Mathf.PosMod(Mathf.Sin(Mathf.Floor(when * 20) * 12.9898f) * 43758.5f, 1) < rate / 20;
                if (click && when > 0) d.Line(P(190 - i * 5, 40), P(190 - i * 5, 22), Unit, 2);
            }
            d.Line(P(20, 40), P(190, 40), Dim, 1);
        }, 4.6f),
        ["relay"] = (d =>
        {
            d.Ground();
            Vector2 mast = P(16, 40);
            d.Line(P(16, Floor), mast, Data, 2);
            d.Ring(mast, 5, Data);
            d.Box(196, 30, 10, Floor - 30, Wall);
            d.Box(196, Floor - 26, 10, 26, TerminalStyle.View);
            float x = 40 + 250 * d.K(0, 5);
            bool set = x > 130;
            Vector2 relay = P(140, Floor - 6);
            Vector2 eye = d.Robot(x);
            if (set)
            {
                d.Box(relay.X - 5, relay.Y - 2, 10, 8, Data);
                d.Line(relay, relay + P(0, -12), Data);
                d.Pulse(mast, relay + P(0, -12), Data);
                d.Pulse(relay + P(0, -12), eye + P(-14, 0), Data);
            }
            else d.Pulse(mast, eye + P(-14, 0), Data);
        }, 5.6f),
        ["fibre"] = (d => d.Spool(Data, false), 5),
        ["cable"] = (d => d.Spool(Unit, true), 5),
        ["wallfeet"] = (d =>
        {
            d.Ground();
            d.Box(300, 8, 14, Floor - 8, Wall);
            // along the floor, round the corner and up
            float s = 330 * d.K(0, 5), up = Mathf.Max(0, s - 238), bend = Mathf.Clamp((s - 206) / 64, 0, 1) * Mathf.Pi / 2;
            var at = P(30 + Mathf.Min(s, 238), Floor - 16 - up);
            Vector2 f = Vector2.FromAngle(-bend), n = Vector2.FromAngle(-bend - Mathf.Pi / 2);
            for (int i = 0; i < 3; i++)
                foreach (float half in new[] { 0, .5f })
                {
                    float swing = Mathf.PosMod(s / 26 + half + i * .5f, 1) - .5f;
                    Vector2 hip = at + f * (i - 1) * 13, foot = hip + f * ((i - 1) * 8 - swing * 12) - n * (half > 0 ? 16 : 14);
                    Vector2 knee = (hip + foot) / 2 + f * (i - 1) * 6 + n * 9;
                    d.Line(hip, knee, half > 0 ? Unit : Dim);
                    d.Line(knee, foot, half > 0 ? Unit : Dim);
                }
            d.DrawColoredPolygon(new[] { at - f * 20 - n * 4, at + f * 20 - n * 4, at + f * 20 + n * 5, at - f * 20 + n * 5 }, Unit);
            d.Battery(340, 60, 1 - .3f * d.K(0, 3) - .6f * d.K(3, 5));
        }, 5.6f),
        ["reconnector"] = (d =>
        {
            d.Ground();
            float k = d.K(.4f, 1.6f);
            d.Line(P(0, Floor - 3), P(170, Floor - 3), Dim, 3);
            d.Box(166, Floor - 9, 12, 9, Dim);
            float x = 260 - 62 * k;
            d.Line(P(x, Floor - 3), P(x + 170, Floor - 3), Dim, 3);
            d.Box(x - 14, Floor - 9, 14, 9, Unit);
            if (k >= 1) for (int i = 0; i < 9; i++) d.Dot(P(Mathf.PosMod(d._all * 130 + i * 44, 396) - 8, Floor - 3), Hot, 4);
            else if (k > .95f) d.Blast(P(184, Floor - 6), .5f, 14);
            d.Robot(320 - 8 * (1 - k), k >= 1 ? Unit : Dim, Floor - 4);
            d.Battery(330, 60, k >= 1 ? 1 : .1f);
        }, 4),
        ["arm"] = (d =>
        {
            d.Ground();
            d.Door(210, d.K(2.6f, 3.6f));
            Vector2 eye = d.Robot(130 + 90 * d.K(3.8f, 5));
            d.Reach(eye, _t => P(209, 74), .4f, 2.6f, 3.4f);
            if (d.In(1, 2.6f)) for (int i = 0; i < 3; i++) d.Line(P(207, 74) - Vector2.FromAngle(d._t * 4 + i * 2.1f) * 9, P(207, 74) + Vector2.FromAngle(d._t * 4 + i * 2.1f) * 9, Unit);
        }, 5.4f),
        ["wallradar"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(60);
            // a brick wall with a bar in it, a hollow behind and a locker in the hollow
            d.Box(190, 20, 16, Floor - 20, Wall);
            for (int i = 1; i < 6; i++) d.Line(P(190, 20 + i * 14.4f), P(206, 20 + i * 14.4f), TerminalStyle.Bg, 1);
            float k = d.K(.4f, 2);
            d.Cone(eye, 190 * k, .13f, Fade(Data, .18f));
            if (k > .6f) d.Dot(P(198, eye.Y), Hot, 6);
            if (k >= 1) d.Frame(236, Floor - 46, 24, 45, Data);
            if (d._t > 2.2f) { d.Line(P(190, 14), P(206, 14), Data, 2); d.Text(P(212, 24), "12 cm", Data, 16); }
        }, 4.6f),
        ["rig"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(110);
            d.Box(200, 50, 60, Floor - 50, Wall);
            // two screws out, the cover away, a part out
            float off = d.K(2.6f, 3.2f), part = d.K(3.8f, 4.8f);
            if (off >= 1) { d.Box(203, 56, 30, 40, new Color("#15130c")); if (part <= 0) d.Box(208, 66, 16, 14, Data); }
            if (off < 1) d.Box(197 - 12 * off, 56 + 46 * off * off, 5, 40, Dim);
            for (int i = 0; i < 2; i++)
            {
                float turn = d.K(.5f + i, 1.4f + i);
                if (turn < 1) d.Line(P(195 - 5 * turn, 62 + i * 28), P(199 - 5 * turn, 62 + i * 28), Hot, 4);
            }
            Vector2 item = P(214, 73).Lerp(P(122, Floor - 26), part);
            if (part > 0) d.Box(item.X - 8, item.Y - 7, 16, 14, Data);
            d.Reach(eye, t => t < 1.5f ? P(193, 62) : t < 2.6f ? P(193, 90) : t < 3.7f ? P(196, 76) : item, .2f, 4.8f, 5.4f);
        }, 5.8f),
        ["saw"] = (d =>
        {
            d.Ground();
            float fell = d.K(3.6f, 4.1f), cut = d.K(.8f, 3.2f);
            d.Box(210, 14, 14, 26, Wall);
            // the piece that is cut free topples away from the unit
            Vector2 foot = P(224, Floor);
            float lean = 1.5f * fell * fell;
            d.Line(foot - P(7, 0), foot - P(7, 0) + Vector2.FromAngle(-Mathf.Pi / 2 + lean) * 64, Wall, 14);
            Vector2 blade = P(206, 42 + 56 * cut);
            Vector2 eye = d.Robot(100 + 200 * d.K(4.6f, 6));
            if (cut < 1)
            {
                d.Reach(eye, _ => blade, .2f, 3.2f, 3.6f);
                d.Line(blade - P(14, 0), blade + P(14, 0), Hot, 5); // the bar, right through
                for (int i = 0; i < 6; i++) d.Dot(blade + P(-8 - (i * 13 + d._all * 160) % 34, 4 + (i * 7 + d._all * 90) % 22), Fade(Hot, .6f), 2);
                d.Waves(blade, 150, .5f, Fade(Enemy, .5f));
            }
        }, 6.4f),
        ["basket"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(110);
            float back = d.K(1.6f, 2.6f);
            Vector2 item = back <= 0 ? P(190, Floor - 6) : P(190, Floor - 6).Lerp(P(120, Floor - 26), back) - P(0, 26 * Mathf.Sin(Mathf.Pi * back));
            d.Frame(110, Floor - 31, 20, 13, Unit);
            d.Reach(eye, _ => item, .3f, 2.6f, 3.2f);
            d.Box(item.X - 6, item.Y - 5, 12, 9, Data);
            d.Box(112, Floor - 26, 7, 6, Fade(Data, .6f));
        }, 4),
        ["pack"] = (d =>
        {
            d.Ground();
            float x = 40 + 90 * d.K(0, 1.6f) + 110 * d.K(3.4f, 5);
            d.Robot(x, d.In(1.6f, 2.8f) ? Dim : Unit);
            float level = d._t < 1.6f ? .5f - .5f * d.K(0, 1.6f) : d._t < 2.8f ? 0 : 1 - .3f * d.K(3.4f, 5);
            d.Battery(x + 2, 44, level);
            float k = d.K(1.8f, 2.8f);
            if (k is > 0 and < 1) { d.Box(x + 8 - 40 * k, 58 + 34 * k, 14, 8, Dim); d.Box(x + 50 - 40 * k, 60 + 18 * k, 14, 8, new Color("#8fd14f")); }
        }, 5.2f),
        ["ammo"] = (d =>
        {
            d.Ground();
            d.Robot(120);
            int n = d._t < 1.5f ? 3 - (int)(d._t * 2.2f) : Mathf.Clamp((int)((d._t - 2.2f) * 4), 0, 5);
            for (int i = 0; i < 5; i++) { d.Frame(190 + i * 14, 50, 8, 16, Dim); if (i < n) d.Box(191 + i * 14, 51, 7, 15, Enemy); }
            if (d.In(1.6f, 3.4f)) d.Box(160 + 30 * d.K(1.6f, 2.2f), 70, 16, 10, Unit);
        }, 4.4f),
        ["utility"] = (d =>
        {
            d.Ground();
            float k = d.K(1, 3.4f);
            float x = 130 + 120 * d.K(3.8f, 5);
            d.Robot(x, Dim.Lerp(Unit, k));
            if (k < 1) for (int i = 0; i < 3; i++) if (i / 3f >= k) d.Line(P(x + 6 + i * 9, Floor - 18), P(x + 10 + i * 9, Floor - 6), Enemy, 2);
            if (k is > 0 and < 1 && d._all % .3f < .15f) for (int i = 0; i < 5; i++) d.Dot(P(x + 8 + 26 * k + 5 * Mathf.Sin(i * 9), Floor - 16 - 5 * i % 13), Hot, 2);
            d.Bar(130, 40, 70, .35f + .45f * k, Unit);
            d.Battery(210, 40, .1f + .35f * k);
        }, 5.2f),
        ["charge"] = (d =>
        {
            d.Ground();
            d.Door(230, d._t > 3 ? 1 : 0);
            float x = 180 - 130 * d.K(.7f, 2.4f) + 170 * d.K(4, 5.4f);
            if (d.In(.5f, 3)) { d.Box(218, Floor - 11, 11, 11, Enemy); if (d._all % .4f < .2f) d.Dot(P(223, Floor - 15), Hot, 4); d.Text(P(206, 34), $"{Mathf.CeilToInt(8 * (1 - d.K(.5f, 3)))} s", Enemy, 15); }
            d.Blast(P(226, Floor - 20), d.K(3, 3.8f), 54);
            d.Robot(x);
        }, 5.6f),
        ["strobe"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(60);
            bool hit = d._t > 1.8f;
            float x = 300 - 120 * d.K(0, 1.8f) + 60 * d.K(2.6f, 4.4f);
            if (d.In(1.8f, 2.05f)) d.Cone(eye, 190, .5f, Fade(Colors.White, .85f), .1f);
            d.Thing(x, hit ? Fade(Enemy, .7f) : Enemy, !d.In(1.8f, 2.6f), hit ? .35f * Mathf.Sin(d._all * 7) + .2f : -.15f);
            d.Bar(60, 58, 34, hit ? d.K(1.9f, 4.6f) : 1, Data);
        }, 4.8f),
        ["decoy"] = (d =>
        {
            d.Ground();
            float x = 130 - 110 * d.K(1, 3);
            if (d._t > .7f) { d.Box(150, Floor - 8, 12, 8, Data); d.Waves(P(156, Floor - 8), 90, 1.2f, Data, Mathf.Pi / 2, -Mathf.Pi / 2); }
            d.Robot(x);
            d.Thing(340 - 160 * d.K(1, 3.6f), null, d._t < 3.6f, d._t > 3.6f ? -.4f : 0);
        }, 5.4f),
        ["siren"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(40 + 40 * d.K(0, 5));
            d.Waves(eye + P(-14, -4), 170, .8f, Enemy, .9f);
            float x = 320 - 60 * d.K(0, 1.4f) + 70 * d.K(1.8f, 3.2f);
            d.Thing(x, null, true, d._t > 1.6f ? .35f : -.1f);
        }, 5),
        ["flashbang"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(30);
            float k = d.K(.4f, 1.6f);
            Vector2 at = eye.Lerp(P(210, Floor - 4), k) - P(0, 50 * Mathf.Sin(Mathf.Pi * k));
            if (d.In(.4f, 2)) d.Box(at.X - 3, at.Y - 5, 6, 10, Unit);
            bool hit = d._t > 2;
            d.Thing(280, hit ? Fade(Enemy, .7f) : Enemy, !hit, hit ? .4f * Mathf.Sin(d._all * 6) : -.1f);
            if (hit) d.DrawCircle(P(210, Floor - 6), 150 * d.K(2, 2.25f), Fade(Colors.White, .9f * (1 - d.K(2, 2.9f))));
        }, 4.6f),
        ["launcher"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(20 - (d.In(.5f, .7f) ? 4 : 0));
            float k = d.K(.5f, 1.4f);
            if (d.In(.5f, 1.4f)) d.Dot(eye.Lerp(P(270, Floor - 6), k) - P(0, 34 * Mathf.Sin(Mathf.Pi * k)), Hot, 6);
            for (int i = 0; i < 3; i++) if (d._t < 1.45f) d.Thing(240 + 38 * i, null, true, -.1f); else d.Down(236 + 44 * i);
            d.Blast(P(270, Floor - 6), d.K(1.4f, 2.4f), 62);
        }, 4.2f),
        ["shotgun"] = (d => d.Shoot(1), 3.6f),
        ["autoloader"] = (d => d.Shoot(3), 5.4f),
        ["turret"] = (d =>
        {
            d.Ground();
            d.Robot(170);
            var top = P(186, Floor - 26);
            bool left = d._t > 2.6f;
            float turn = d.K(2.3f, 2.8f), a = Mathf.Lerp(-.12f, -Mathf.Pi + .12f, turn);
            d.Box(top.X - 6, top.Y - 4, 12, 9, Unit);
            Vector2 m = top + Vector2.FromAngle(a) * 18;
            d.Line(top, m, Unit, 4);
            float r = 350 - 60 * d.K(0, 1.6f), l = 20 + 45 * d.K(1.2f, 3.6f);
            if (d._t < 2.1f) d.Thing(r, null, true, -.1f); else d.Down(r);
            if (d._t < 4.2f) d.Thing(l, null, true, .1f); else d.Down(l);
            if ((d.In(1, 2.1f) || d.In(3, 4.2f)) && d._all % .2f < .1f) { d.Dot(m, Hot, 8); d.Line(m, P(left ? l : r, Floor - 34), Fade(Hot, .6f), 1); }
        }, 5.2f),
        ["flamer"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(60);
            float k = d.K(.7f, 1.1f) * (1 - d.K(2.8f, 3.1f));
            if (k > 0) for (int i = 0; i < 46; i++)
            {
                float s = (i * .618f + d._all * 2.4f) % 1, w = 40 * s;
                d.DrawCircle(eye + P(140 * s * k, w * .55f * Mathf.Sin(i * 5.1f)), 3 + 9 * s, Hot.Lerp(Enemy, s) with { A = .55f * (1 - s * .7f) });
            }
            if (d._t < 2.4f) d.Thing(190 + 60 * (1 - d.K(0, .9f)), d._t > 1.1f ? Hot.Lerp(Enemy, .5f + .5f * Mathf.Sin(d._all * 20)) : Enemy, true, d._t > 1.1f ? .2f : -.1f); else d.Down(196);
        }, 4.4f),
        ["mine"] = (d =>
        {
            d.Ground();
            d.Robot(130 - 120 * d.K(.6f, 2));
            if (d._t < 3.1f) { d.Box(168, Floor - 12, 6, 12, Unit); d.Dot(P(171, Floor - 15), d._t > 1.8f ? Enemy : Dim, 3); }
            float x = 360 - 130 * d.K(1, 3);
            if (d._t < 3.1f) d.Thing(x, null, true, -.05f); else d.Down(232);
            float k = d.K(3, 3.5f);
            if (k is > 0 and < 1) { d.Cone(P(172, Floor - 8), 40 + 80 * k, .45f, Fade(Hot, .8f * (1 - k)), .3f); for (int i = 0; i < 16; i++) d.Dot(P(172, Floor - 8) + Vector2.FromAngle(-.7f + i * .055f) * 130 * k, Fade(Unit, 1 - k), 2); }
        }, 5),
        ["led"] = (d =>
        {
            d.Ground();
            Vector2 eye = d.Robot(40);
            bool on = d._t > 1.2f;
            d.Box(200, 60, 40, Floor - 60, on ? new Color("#9a8d6a") : Fade(Wall, .3f));
            if (on) d.Cone(eye, 200, .36f, Fade(Hot, .22f), .05f);
            if (d._t > 2.4f) d.Thing(360 - 40 * d.K(2.4f, 4), Fade(Enemy, .7f), true, -.1f);
        }, 4.4f),
        ["hop"] = (d =>
        {
            d.Ground();
            d.Box(180, Floor - 26, 34, 26, Wall);
            float k = d._t % 1.5f / 1.5f, n = Mathf.Floor(d._t / 1.5f), air = Mathf.Clamp((k - .35f) / .65f, 0, 1), x = 60 + 90 * (n + air), y = Floor - 24 - 62 * Mathf.Sin(Mathf.Pi * air), press = k < .35f ? 7 * Mathf.Sin(Mathf.Pi * k / .35f) : 0;
            d.Box(x - 11, y - 12 + press, 22, 12, Fade(Unit, .4f));
            d.Frame(x - 11, y - 12 + press, 22, 12, Unit);
            d.Line(P(x, y + press), P(x - 5, y + 12 + press / 2), Unit, 2);
            d.Line(P(x - 5, y + 12 + press / 2), P(x, y + 24), Unit, 2);
        }, 4.5f),
    };

    static ModuleDemo()
    {
        // the same thing under another name
        foreach (var (id, of) in new[]
        {
            ("relays", "relay"), ("spool", "fibre"), ("hands", "arm"), ("pack_s", "pack"), ("pack_m", "pack"), ("pack_l", "pack"), ("cells", "pack"), ("spare_shells", "ammo"), ("spare_belt", "ammo"), ("spare_grenades", "ammo"), ("spare_fuel", "ammo"),
            ("spare_mine", "mine"), ("spare_charge", "charge"), ("spare_decoy", "decoy"), ("spare_flashbang", "flashbang"),
        }) Scenes[id] = Scenes[of];
    }

    /// <summary>Data on its way from one to the other.</summary>
    private void Pulse(Vector2 a, Vector2 b, Color c)
    {
        Line(a, b, Fade(c, .35f), 1);
        for (int i = 0; i < 3; i++) Dot(a.Lerp(b, (_all * .9f + i / 3f) % 1), c, 3);
    }

    /// <summary>A line from the entry unrolls behind a unit, through a wall no radio gets through.</summary>
    private void Spool(Color c, bool power)
    {
        Ground();
        Box(6, Floor - 30, 14, 30, Fade(c, .5f));
        Frame(6, Floor - 30, 14, 30, c);
        foreach (int w in new[] { 130, 146, 162 }) { Box(w, 14, 10, Floor - 44, Wall); }
        float x = 40 + 260 * K(0, 4);
        Line(P(20, Floor - 3), P(x + 2, Floor - 3), Fade(c, .6f), power ? 3 : 1.5f);
        for (float s = _all * 120 % 26; s < x - 18; s += 26) Dot(P(20 + s, Floor - 3), power ? Hot : c, power ? 4 : 3);
        Robot(x);
        Ring(P(x + 2, Floor - 22), 7, c, w: 2);
        if (power) Battery(x + 4, 44, 1);
        else for (int i = 0; i < 4; i++) Box(x + 6 + i * 7, 58 - i * 4, 4, 6 + i * 4, c);
    }

    /// <summary>The manipulator stretches out to a place, works there and folds.</summary>
    private void Reach(Vector2 eye, Func<float, Vector2> to, float from, float until, float folded)
    {
        Vector2 foot = eye - P(8, -2), rest = foot + P(6, -12);
        float k = K(from, from + .6f) * (1 - K(until, folded));
        Vector2 hand = rest.Lerp(to(_t), k), d = hand - foot;
        float l = Mathf.Max(d.Length(), 1), h = Mathf.Sqrt(Mathf.Max(0, 44 * 44 - l * l / 4));
        Vector2 elbow = foot + d / 2 + P(d.Y, -d.X) / l * Mathf.Min(h, 30);
        Line(foot, elbow, Unit, 3);
        Line(elbow, hand, Unit, 2);
        Dot(hand, Unit, 6);
    }

    /// <summary>Shots with a wait between them; the last one is enough.</summary>
    private void Shoot(int shots)
    {
        Ground();
        float kick = 0;
        for (int i = 0; i < shots; i++) kick += 9 * K(1 + 1.2f * i, 1.1f + 1.2f * i) * (1 - K(1.2f + 1.2f * i, 1.9f + 1.2f * i));
        Vector2 eye = Robot(60 - kick);
        float end = 1 + 1.2f * (shots - 1), x = 330 - (shots > 1 ? 130 : 90) * K(0, end);
        Line(eye + P(-10, 4), eye + P(10, 4), Unit, 3);
        for (int i = 0; i < shots; i++)
        {
            float k = K(1 + 1.2f * i, 1.18f + 1.2f * i);
            if (k is > 0 and < 1) for (int j = 0; j < 5; j++) Line(eye + P(10, 4) + P((x - eye.X) * k * .7f, (j - 2) * 6 * k), eye + P(10, 4) + P((x - eye.X) * k, (j - 2) * 8 * k), Hot);
            if (k is > 0 and < .6f) DrawCircle(eye + P(14, 4), 9, Hot);
        }
        if (_t < end + .18f) Thing(x, null, true, -.1f); else Down(x + 10);
        for (int i = 0; i < (shots > 1 ? 5 : 1); i++) { Frame(16 + i * 12, 16, 7, 14, Dim); int used = 0; for (int s = 0; s < shots; s++) if (_t > 1 + 1.2f * s) used++; if (i >= used) Box(17 + i * 12, 17, 6, 13, Enemy); }
    }
}
