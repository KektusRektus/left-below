using System;
using System.Threading.Tasks;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Sim.Sensors;

/// <summary>On-board features of one tile of the picture (what the ESP32 can afford to compute).</summary>
/// <param name="Index">Tile index (row * tiles across + column).</param>
/// <param name="Green">Green chromaticity minus 1/3 (grass is green, wood is brown).</param>
/// <param name="Texture">Fine texture (Laplacian) relative to brightness.</param>
/// <param name="Coherence">1 = parallel edges (slats), 0 = no direction.</param>
/// <param name="Brightness">Mean of R, G, B (0..1).</param>
public readonly record struct CameraTile(int Index, double Green, double Texture, double Coherence, double Brightness);

/// <summary>Where the ESP32's time goes for one still [s].</summary>
public readonly record struct CameraTiming(double Grab, double Features, double Jpeg, double Total);

/// <summary>One still. The full picture stays on the robot's microSD card; the base station gets the thumbnail and
/// the tile labels.</summary>
public sealed class CameraStill
{
    public required double Time { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>Full picture, 8-bit RGB, row 0 at the top.</summary>
    public required byte[] Image { get; init; }
    public const int ThumbWidth = 80, ThumbHeight = 60;
    /// <summary>80x60 thumbnail, 8-bit RGB (the base station gets it as a ~2.5 kB JPEG).</summary>
    public required byte[] Thumb { get; init; }
    public required int TilesX { get; init; }
    public required int TilesY { get; init; }
    /// <summary>Per tile: 1 vegetation, 0 not, -1 cannot say (too dark or unsure).</summary>
    public required sbyte[] Labels { get; init; }
    public required float[] Confidence { get; init; }
    /// <summary>Features of the tiles that had pixels.</summary>
    public required CameraTile[] Tiles { get; init; }
    /// <summary>Total gain (1 = 2 ms at unity analog gain), exposure [s] and analog gain.</summary>
    public required double Gain { get; init; }
    public required double Exposure { get; init; }
    public required double AnalogGain { get; init; }
    public required bool Led { get; init; }
    /// <summary>Motion blur during the exposure and rolling-shutter skew [px].</summary>
    public required double BlurPx { get; init; }
    public required double SkewPx { get; init; }
    public required int PixelsUsed { get; init; }
    public required CameraTiming Timing { get; init; }
    /// <summary>Taken at the top of a hop (else standing).</summary>
    public required bool AtApex { get; init; }
    /// <summary>Height of the body above the last foothold [m].</summary>
    public required double HeightAboveFoot { get; init; }
    /// <summary>What was recognised in it, the surest first.</summary>
    public Detection[] Detections { get; init; } = Array.Empty<Detection>();
    /// <summary>Size on the radio [bytes]: header, two bytes per tile and the thumbnail.</summary>
    public int Bytes => 16 + TilesX * TilesY * 2 + 2500;
}

/// <summary>
/// ESP32-CAM (OV2640): renders a still by ray casting every pixel with a rolling shutter (rows read out one after
/// another) and the exposure smearing motion, lit by ambient light and the LED (inverse square). Then auto exposure
/// (mean towards mid grey, the brightest tenth kept out of clipping), sensor noise, gamma and RGB565; then tile
/// features with a vegetation label, an 80x60 thumbnail and the ESP32's time budget. Owns its random stream.
/// Reference: <c>class Camera</c>.
/// </summary>
public sealed class CameraSensor
{
    private const int CreatureMaterial = 14;
    private const int WoodMaterial = 10;
    private const int FoliageMaterial = 11;

    private CameraParams _p;
    private readonly TofParams _mount;
    private readonly ITerrain _terrain;
    private readonly Rng _rng;
    private double? _exposure;
    private bool _drawn;
    private float[] _img = Array.Empty<float>();
    private double[] _light = Array.Empty<double>(), _jitter = Array.Empty<double>(), _draws = Array.Empty<double>();

    public CameraSensor(CameraParams p, TofParams mount, ITerrain terrain, Rng rng)
    {
        _p = p;
        _mount = mount;
        _terrain = terrain;
        _rng = rng;
    }

    /// <summary>Settings; the operator may change them between stills (the exposure state stays).</summary>
    public CameraParams Params { get => _p; set => _p = value; }
    public int Captures { get; private set; }
    /// <summary>Dose rate at the chip [µSv/h]: grain and white specks (from about 1 mSv/h).</summary>
    public double Radiation { get; set; }
    public CameraStill? Last { get; private set; }
    /// <summary>Exposure the next still starts from [s] (auto exposure state).</summary>
    public double Exposure => _exposure ?? 0.004;
    /// <summary>Simulated time when the ESP32 is free again and of the last still [s].</summary>
    public double BusyUntil { get; private set; }
    public double LastTime { get; private set; } = -9;

    /// <summary>The next still is due now (the strobe went off), whatever the period.</summary>
    public void Rush() => LastTime = -9;

    /// <summary>Something flashes: whatever it was working on is dropped, the shutter opens at once, blurred or not. The
    /// firmware watches a light sensor for that. At most every 0.4 s.</summary>
    public void Snap(double time)
    {
        if (time - _snapped < 0.4) return;
        _snapped = time;
        _shot = null;
        BusyUntil = time;
        LastTime = -9;
        Urgent = true;
    }

    private double _snapped = -9;
    /// <summary>The next still does not wait for a steady moment.</summary>
    public bool Urgent { get; private set; }

    /// <summary>The paint of the walls (null: bare concrete).</summary>
    public Levels.Decor? Decor { get; set; }

    /// <summary>Fire and flashes in the world at a moment; null: none.</summary>
    public Func<double, Fire?>? Fires { get; set; }
    /// <summary>What there is to recognise near the camera (the recogniser goes by the pixels that show it).</summary>
    public Func<Vec3, System.Collections.Generic.List<Target>>? Targets { get; set; }
    /// <summary>The recogniser's own random stream.</summary>
    public Rng? Recogniser { get; set; }
    private System.Collections.Generic.List<Target> _targets = new();
    private Recognised[] _found = Array.Empty<Recognised>();

    /// <summary>Called with the world point of every eighth pixel that sees a creature (reference: <c>sim.thingSeen</c>).</summary>
    public Action<Vec3>? CreatureSeen { get; set; }

    /// <summary>Expected motion blur of a still taken now [px] at angular rate <paramref name="gyroRate"/> [rad/s].</summary>
    public double ExpectedBlur(double gyroRate) => gyroRate * Exposure / (_p.HorizontalFov / _p.Width);

    /// <summary>One whole still at once.</summary>
    public CameraStill Capture(double time, TofPose truth, bool inFlight, double heightAboveFoot)
    {
        Begin(time, truth, inFlight, heightAboveFoot);
        return Continue(double.PositiveInfinity)!;
    }

    /// <summary>How long the rows of one still take to come in when it is taken with <see cref="Begin"/> and
    /// <see cref="Continue"/> [s]: shorter than the shortest grab with the LED.</summary>
    public const double RowsTime = 0.048;
    /// <summary>The same for the small moving picture: the sensor skips rows and runs at 30 a second.</summary>
    public const double LiveRowsTime = 0.033;
    private static double RowsOf(CameraParams p) => p.Resolution == CameraResolution.Live ? LiveRowsTime : RowsTime;
    private const int Slices = 8;

    private sealed record Shot(double Time, TofPose Truth, bool InFlight, double Height, CameraParams P, double Exposure, bool Led);
    private Shot? _shot;
    private int _rows;

    /// <summary>A still is being taken.</summary>
    public bool Shooting => _shot is not null;
    /// <summary>The camera works on a still.</summary>
    public bool Working(double time) => Shooting || (Last is not null && time < BusyUntil);
    /// <summary>The LED is on: while the picture is grabbed.</summary>
    public bool Lit(double time) => _shot is { } s ? s.Led : Last is { Led: true } l && time < LastTime + l.Timing.Grab;

    /// <summary>Starts a still from this pose, with these settings. Its rows come in over the next
    /// <see cref="RowsTime"/> (<see cref="Continue"/>): casting them all in one go would stop the game for a moment.</summary>
    /// <param name="with">Settings for this one only (null: <see cref="Params"/>).</param>
    public void Begin(double time, TofPose truth, bool inFlight, double heightAboveFoot, CameraParams? with = null)
    {
        CameraParams p = with ?? _p;
        _shot = new Shot(time, truth, inFlight, heightAboveFoot, p, _exposure ?? 0.004, p.Led == CameraLed.On || (p.Led == CameraLed.Auto && p.Ambient < 0.3));
        _rows = 0;
        Urgent = false;
        _targets = Targets?.Invoke(truth.Position) ?? new();
        _found = new Recognised[_targets.Count * p.Height];
        LastTime = time;
        BusyUntil = double.PositiveInfinity;
        int n = p.Width * p.Height;
        // (work arrays are kept: a picture's worth of them every time would only feed the garbage collector)
        if (_light.Length != n) { _img = new float[n * 3]; _light = new double[n]; _jitter = new double[n]; _draws = new double[n * 6]; }
        // Tens of thousands of rays: where they need no random numbers of their own, the rows go to all processor cores.
        // Random numbers are drawn beforehand in the same order, so the picture does not depend on how many there are.
        _drawn = _terrain.Batch() is not null;
        if (_drawn) for (int k = 0; k < n; k++) _jitter[k] = _rng.NextDouble();
    }

    /// <summary>Takes the rows due by <paramref name="time"/>; the finished still once all are in, else null.</summary>
    public CameraStill? Continue(double time)
    {
        if (_shot is not { } shot) return null;
        int h = shot.P.Height, slice = (int)Math.Min(Slices, Math.Floor((time - shot.Time) / RowsOf(shot.P) * Slices + 1e-6));
        int to = _drawn ? h * slice / Slices : h; // (with vegetation all at once: its rays draw from the same stream)
        if (to > _rows) { Expose(shot, _rows, to); _rows = to; }
        if (_rows < h) return null;
        _shot = null;
        return Develop(shot);
    }

    /// <summary>Casts the rows from <paramref name="y0"/> up to <paramref name="y1"/>.</summary>
    private void Expose(Shot shot, int y0, int y1)
    {
        CameraParams _p = shot.P;
        TofPose truth = shot.Truth;
        int w = _p.Width, h = _p.Height;
        Mat3 r = Mat3.FromQuat(truth.Attitude);
        double down = _mount.Depression - _p.Tilt, cd = Math.Cos(down), sd = Math.Sin(down);
        Vec3 o = truth.Position + r * _mount.Position;
        double th = Math.Tan(_p.HorizontalFov / 2), tv = th * h / w;
        double amb = _p.Ambient;
        double ledOn = shot.Led ? 1 : 0;
        float[] img = _img; // Float32Array in the reference: every stored value is rounded to float
        double[] light = _light, jitter = _jitter;
        // rolling shutter: rows are read out one after another; each pixel also integrates over the exposure (from
        // the previous auto-exposure state, as a real camera does), so motion smears and skews
        double te = shot.Exposure, ro = _p.Readout;
        Vec3 wb = truth.AngularVelocity, vw = truth.Velocity;
        IRayBatch? batch = _drawn ? _terrain.Batch() : null;
        Fire? fire = Fires?.Invoke(shot.Time + (_drawn ? RowsOf(_p) * y0 / h : 0));
        var targets = _targets;
        Recognised[] found = _found;
        void Row(int y, RayNotes? notes, System.Collections.Generic.List<Vec3>? seen)
        {
            for (int x = 0; x < w; x++)
            {
                double dt = ((y + 0.5) / h - 0.5) * ro + ((_drawn ? jitter[y * w + x] : _rng.NextDouble()) - 0.5) * te;
                Vec3 dc = new Vec3(1, -((x + 0.5) / w * 2 - 1) * th, -((y + 0.5) / h * 2 - 1) * tv).Normalized();
                Vec3 db = new(dc.X * cd + dc.Z * sd, dc.Y, -dc.X * sd + dc.Z * cd);
                db += Vec3.Cross(wb, db) * dt;
                Vec3 d = (r * db).Normalized(), os = o + vw * dt;
                int k = (y * w + x) * 3;
                double c0, c1, c2;
                if ((notes is null ? _terrain.RayAll(os, d, 9, _drawn ? null : _rng) : batch!.Cast(os, d, 9, notes)) is not { } hit)
                {
                    if (amb > 0.3) { c0 = 0.62 * amb; c1 = 0.72 * amb; c2 = 0.86 * amb; }
                    else c0 = c1 = c2 = 0;
                    if (fire is not null) (c0, c1, c2) = fire.Through(os, d, 9, new Vec3(c0, c1, c2), ledOn * _p.LedK);
                }
                else
                {
                    Vec3 hp = os + d * hit.T;
                    Vec3 col = hit.Paint > 0 ? Looks.Paints.Linear(hit.Paint) : Materials.All[hit.Material].Color;
                    if (Decor is { } paint && hit.Paint == 0 && hit.Material is Levels.Materials.Concrete or Levels.Materials.ConcreteFloor) col = paint.On(hp, hit.Normal, col, hit.Material == Levels.Materials.ConcreteFloor);
                    double a0 = col.X, a1 = col.Y, a2 = col.Z;
                    // surface texture: grass blades vary, wood has grain, stone and concrete are speckled
                    double nz = Hash3(Math.Floor(hp.X * 90), Math.Floor(hp.Y * 90), Math.Floor(hp.Z * 90));
                    bool glows = hit.Paint > 0 ? Looks.Paints.Glows(hit.Paint) : Materials.All[hit.Material].Glows;
                    if (glows) { }
                    else if (hit.Leaf)
                    {
                        double v = 0.6 + 0.8 * nz;
                        a0 = a0 * v * 0.9; a1 = a1 * v * 1.1; a2 = a2 * v * 0.8;
                    }
                    else if (hit.Material == WoodMaterial)
                    {
                        double g = 0.85 + 0.15 * Math.Sin((hp.X + hp.Y) * 140 + nz * 2);
                        a0 *= g; a1 *= g; a2 *= g;
                    }
                    else
                    {
                        a0 *= 0.85 + 0.3 * nz; a1 *= 0.85 + 0.3 * nz; a2 *= 0.85 + 0.3 * nz;
                    }
                    bool veiled = fire is { Clouds.Count: > 0 } && fire.Clear(os, hp) < 0.12;
                    if (hit.Material == CreatureMaterial && ((x + y) & 7) == 0 && !veiled) { if (seen is null) CreatureSeen?.Invoke(hp); else seen.Add(hp); }
                    double cosI = Math.Max(0, Math.Abs(Vec3.Dot(hit.Normal, d)));
                    // (what is not there: grey like dust, a little lighter than the dark behind it and no more)
                    bool nobody = hit.Movable != 0 && Movable.IndexOf(hit.Movable) == Movable.Nobody;
                    double far = nobody ? 0.65 + 0.05 * hit.T : hit.T;
                    if (nobody) (a0, a1, a2) = (0.10 + 0.25 * a0, 0.10 + 0.25 * a1, 0.105 + 0.25 * a2);
                    double e = amb * (0.55 + 0.45 * Math.Max(0, hit.Normal.Z)) + ledOn * _p.LedK * cosI / (far * far + 0.05);
                    if (glows) e = 1;
                    c0 = a0 * e; c1 = a1 * e; c2 = a2 * e;
                    if (glows) { if (fire is not null) (c0, c1, c2) = fire.Through(os, d, hit.T, new Vec3(c0, c1, c2), ledOn * _p.LedK); }
                    else if (fire is not null)
                    {
                        Vec3 lit = fire.On(hp, hit.Normal, (from, way, far) => batch is null ? _terrain.RayAll(from, way, far, null) : batch.Cast(from, way, far, notes!));
                        (c0, c1, c2) = fire.Through(os, d, hit.T, new Vec3(c0 + a0 * lit.X, c1 + a1 * lit.Y, c2 + a2 * lit.Z), ledOn * _p.LedK);
                    }
                    if (!veiled) for (int i = 0; i < targets.Count; i++) if (targets[i].Has(hp, hit)) { found[i * h + y].Add(x); break; }
                }
                img[k] = (float)c0; img[k + 1] = (float)c1; img[k + 2] = (float)c2;
                light[y * w + x] = (c0 + c1 + c2) / 3;
            }
        }
        if (batch is null) for (int y = y0; y < y1; y++) Row(y, null, null);
        else
        {
            var seen = new System.Collections.Generic.List<Vec3>[y1 - y0];
            Parallel.For(y0, y1, () => new RayNotes(), (y, _, notes) => { Row(y, notes, seen[y - y0] = new()); return notes; }, _ => { });
            foreach (var row in seen) foreach (Vec3 p in row) CreatureSeen?.Invoke(p);
        }
    }

    /// <summary>All rows are in: exposure for the next still, noise, gamma, features and the thumbnail.</summary>
    private CameraStill Develop(Shot shot)
    {
        CameraParams _p = shot.P;
        int w = _p.Width, h = _p.Height;
        float[] img = _img;
        double[] draws = _draws;
        double lum = 0;
        foreach (double l in _light) lum += l;

        // auto exposure: mean towards mid grey, but keep the brightest tenth out of clipping (LED right in front of a wall)
        lum /= w * h;
        var ls = new double[(img.Length + 20) / 21];
        int nls = 0;
        for (int k = 0; k < img.Length; k += 3 * 7) ls[nls++] = ((double)img[k] + img[k + 1] + img[k + 2]) / 3;
        Array.Sort(ls, 0, nls);
        double p90 = nls > 0 ? ls[(int)Math.Floor(nls * 0.9)] : 0;
        if (p90 == 0) p90 = 1e-4; // JS: `|| 1e-4`
        double gain = MathUtil.Clamp(Math.Min(0.18 / Math.Max(1e-4, lum), 0.85 / Math.Max(1e-4, p90)), 0.01, _p.MaxGain * _p.MaxExposure / 0.002);
        // split into exposure time (up to one frame) and analog gain; gain 1 = 2 ms at unity analog gain
        double teNew = MathUtil.Clamp(gain * 0.002, 0.0001, _p.MaxExposure), ga = Math.Max(1, gain * 0.002 / teNew);
        _exposure = teNew;
        double nsd = 0.004 + 0.004 * ga;
        if (Radiation > 1000)
        {
            // each particle lights a pixel or a short streak; the electronics hiss
            double hot = Math.Min(0.12, Radiation / 1.5e6);
            nsd += Math.Min(0.25, Radiation / 6e5);
            int hits = (int)(hot * w * h);
            for (int s = 0; s < hits; s++)
            {
                int x = (int)(_rng.NextDouble() * w), y = (int)(_rng.NextDouble() * h), len = 1 + (int)(_rng.NextDouble() * _rng.NextDouble() * 6);
                float v = (float)(2 / Math.Max(gain, 1e-3));
                for (int j = 0; j < len && x + j < w; j++) for (int ch = 0; ch < 3; ch++) img[(y * w + x + j) * 3 + ch] = v;
            }
        }
        // (the two uniform numbers of each normal one: Rng.NextGaussian, drawn in order)
        for (int k = 0; k < draws.Length; k++) do draws[k] = _rng.NextDouble(); while (draws[k] == 0);
        Parallel.For(0, h, y =>
        {
            for (int k = y * w * 3; k < (y + 1) * w * 3; k++)
            {
                double q = k % 3 == 1 ? 63 : 31;
                // sensor noise on the linear signal, then the sensor's gamma curve (~1/2.2), then RGB565
                double noise = Math.Sqrt(-2 * Math.Log(draws[2 * k])) * Math.Cos(2 * Math.PI * draws[2 * k + 1]);
                double lin = MathUtil.Clamp(img[k] * gain + noise * nsd, 0, 1);
                img[k] = (float)(MathUtil.JsRound(Math.Pow(lin, 1 / 2.2) * q) / q);
            }
        });

        bool live = _p.Resolution == CameraResolution.Live;
        Detection[] detections = Recognise(w, h, live ? shot.Time : null);

        // on-board features on a tile grid over the whole picture (20x15 by default)
        int gx = _p.TilesX, gy = (int)MathUtil.JsRound(_p.TilesX * 0.75);
        var labels = new sbyte[gx * gy];
        Array.Fill(labels, (sbyte)-1);
        var conf = new float[gx * gy];
        var tiles = new System.Collections.Generic.List<CameraTile>(gx * gy);
        int px = 0;
        for (int i = 0; i < gy; i++)
            for (int j = 0; j < gx; j++)
            {
                int x0 = (int)Math.Floor((double)j * w / gx), x1 = (int)Math.Floor((double)(j + 1) * w / gx);
                int y0 = (int)Math.Floor((double)i * h / gy), y1 = (int)Math.Floor((double)(i + 1) * h / gy);
                double sr = 0, sg = 0, sb = 0, lap = 0, jxx = 0, jyy = 0, jxy = 0;
                int n = 0;
                for (int y = Math.Max(1, y0); y < Math.Min(h - 1, y1); y++)
                    for (int x = Math.Max(1, x0); x < Math.Min(w - 1, x1); x++)
                    {
                        int k = (y * w + x) * 3;
                        sr += img[k]; sg += img[k + 1]; sb += img[k + 2]; n++;
                        double l0 = L(img, k), cl = L(img, k - 3), cr = L(img, k + 3), cu = L(img, k - w * 3), cdn = L(img, k + w * 3);
                        lap += Math.Abs(4 * l0 - cl - cr - cu - cdn);
                        double gxv = cr - cl, gyv = cdn - cu;
                        jxx += gxv * gxv; jyy += gyv * gyv; jxy += gxv * gyv;
                    }
                px += n;
                if (n == 0) continue;
                double mr = sr / n, mg = sg / n, mb = sb / n, ml = (mr + mg + mb) / 3;
                double green = mg / Math.Max(1e-3, mr + mg + mb) - 1.0 / 3;
                double tex = lap / n / Math.Max(0.05, ml * 3);
                double dj = jxx - jyy;
                double coh = Math.Sqrt(dj * dj + 4 * jxy * jxy) / Math.Max(1e-6, jxx + jyy);
                int ti = i * gx + j;
                tiles.Add(new CameraTile(ti, green, tex, coh, ml));
                if (ml < 0.12 || (ga >= _p.MaxGain * 0.98 && ml < 0.3)) continue; // too dark (or all noise) to say
                // logistic score fitted on simulated captures (grass vs everything else): after the gamma curve the
                // green chromaticity alone separates them; texture and straight parallel edges only nudge it
                double score = 180.6 * green - 2.46 * tex - 1.66 * coh - 4.84;
                labels[ti] = (sbyte)(score > 1 ? 1 : score < -1 ? 0 : -1);
                conf[ti] = (float)(MathUtil.Clamp(Math.Abs(score) / 3, 0, 1) * MathUtil.Clamp((ml - 0.12) / 0.25, 0.2, 1));
            }

        // thumbnail for the base station (80x60, box filtered)
        const int tw = CameraStill.ThumbWidth, thh = CameraStill.ThumbHeight;
        var thumb = new byte[tw * thh * 3];
        double fx = (double)w / tw, fy = (double)h / thh;
        for (int y = 0; y < thh; y++)
            for (int x = 0; x < tw; x++)
                for (int c = 0; c < 3; c++)
                {
                    double a = 0;
                    int m = 0;
                    for (int yy = (int)Math.Floor(y * fy); yy < (int)Math.Floor((y + 1) * fy); yy++)
                        for (int xx = (int)Math.Floor(x * fx); xx < (int)Math.Floor((x + 1) * fx); xx++)
                        {
                            a += img[(yy * w + xx) * 3 + c];
                            m++;
                        }
                    thumb[(y * tw + x) * 3 + c] = (byte)MathUtil.JsRound(a / m * 255);
                }

        // time on the ESP32 (estimates): grab with flash (2 frames to settle exposure), features, JPEG
        // (a moving picture has its exposure from the one before, and no features)
        double tGrab = live ? LiveRowsTime : (w > 200 ? 0.05 : 0.03) * (shot.Led ? 2 : 1.3) + teNew;
        double tFeat = (live ? 0 : px * _p.CyclesPerPixel / 240e6) + w * h * 2 / 40e6;
        double tJpeg = tw * thh * 150 / 240e6;
        double tTot = tGrab + tFeat + tJpeg;
        if (!live) Captures++;
        BusyUntil = shot.Time + tTot;
        double pxAngle = _p.HorizontalFov / w;
        var full = new byte[img.Length];
        for (int i = 0; i < full.Length; i++) full[i] = (byte)MathUtil.JsRound(MathUtil.Clamp(img[i], 0, 1) * 255);
        Last = new CameraStill
        {
            Time = shot.Time, Width = w, Height = h, Image = full, Thumb = thumb, TilesX = gx, TilesY = gy, Labels = labels,
            Confidence = conf, Tiles = tiles.ToArray(), Gain = gain, Exposure = teNew, AnalogGain = ga, Led = shot.Led,
            BlurPx = shot.Truth.AngularVelocity.Length * teNew / pxAngle, SkewPx = Math.Abs(shot.Truth.AngularVelocity.Z) * _p.Readout / pxAngle, PixelsUsed = px,
            Timing = new CameraTiming(tGrab, tFeat, tJpeg, tTot), AtApex = shot.InFlight, HeightAboveFoot = shot.Height, Detections = detections,
        };
        return Last;
    }

    /// <summary>Boxes around what shows. The bigger and the brighter it is, the surer; the less sure, the more often it takes
    /// one thing for another.</summary>
    /// <param name="live">When a moving picture was taken: what it made of a thing it keeps for a second, or the boxes would
    /// flicker (null: a still).</param>
    private Detection[] Recognise(int w, int h, double? live)
    {
        if (_targets.Count == 0 || Recogniser is not { } rng) return Array.Empty<Detection>();
        var all = new System.Collections.Generic.List<Detection>();
        for (int i = 0; i < _targets.Count; i++)
        {
            int n = 0, x0 = w, x1 = -1, y0 = h, y1 = -1;
            double light = 0;
            for (int y = 0; y < h; y++)
            {
                Recognised r = _found[i * h + y];
                if (r.Count == 0) continue;
                n += r.Count;
                (x0, x1, y0, y1) = (Math.Min(x0, r.First), Math.Max(x1, r.Last), Math.Min(y0, y), y);
                for (int x = r.First; x <= r.Last; x++) light += L(_img, (y * w + x) * 3) / 3 * r.Count / (r.Last - r.First + 1);
            }
            double size = n * (160.0 * 120) / (w * h);
            if (size < 8) continue;
            double sure = Math.Min(1, 0.30 + 0.12 * Math.Log2(size / 8)) * MathUtil.Clamp(0.45 + 2.2 * light / n, 0, 1);
            Vec3 at = _targets[i].Centre;
            int held = live is null ? -1 : _held.FindIndex(k => (k.At - at).Length < 0.5 && k.Truly == _targets[i].What);
            if (held >= 0 && live - _held[held].Since > HoldsFor) { _held.RemoveAt(held); held = -1; }
            var (noise, slip, other) = held >= 0 ? _held[held].Drawn : (rng.NextGaussian(), rng.NextDouble(), 1 + (int)(3 * rng.NextDouble()));
            if (live is { } now)
            {
                if (held >= 0) _held[held] = _held[held] with { At = at };
                else _held.Add((at, _targets[i].What, now, (noise, slip, other)));
                if (_held.Count > 32) _held.RemoveAt(0);
            }
            sure += 0.05 * noise;
            if (sure < 0.25) continue;
            sure = Math.Min(sure, 0.99);
            Sighting what = _targets[i].What;
            if (slip < 0.02 + 0.35 * (1 - sure) * (1 - sure)) what = (Sighting)(((int)what + other) % 4);
            all.Add(new Detection(what, (float)sure, (float)x0 / w, (float)y0 / h, (float)(x1 + 1) / w, (float)(y1 + 1) / h, what == Sighting.Work ? _targets[i].Of : (byte)0));
        }
        all.Sort((a, b) => b.Confidence.CompareTo(a.Confidence));
        if (all.Count > 8) all.RemoveRange(8, all.Count - 8);
        return all.ToArray();
    }

    private const double HoldsFor = 1;
    private readonly System.Collections.Generic.List<(Vec3 At, Sighting Truly, double Since, (double Noise, double Slip, int Other) Drawn)> _held = new();

    private static double L(float[] img, int k) => (double)img[k] + img[k + 1] + img[k + 2];

    /// <summary>Cheap 3D hash 0..1 for surface texture. Reference: <c>hash3</c>.</summary>
    private static double Hash3(double x, double y, double z)
    {
        double h = Math.Sin(x * 127.1 + y * 311.7 + z * 74.7) * 43758.5453;
        return h - Math.Floor(h);
    }
}
