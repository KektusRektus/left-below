using System;
using System.Collections.Generic;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using LeftBelow.Sim.Robots.Locomotion;
using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Robots.Walkers;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim.Design;

/// <summary>Something wrong with a design. A blocking one keeps the unit from being sent in.</summary>
/// <param name="Feature">The step it is about; 0: the whole unit.</param>
public sealed record DesignProblem(int Feature, string Text, bool Blocking);

/// <summary>A catalogue part where it sits [m].</summary>
public sealed record PlacedPart(int Feature, CataloguePart Part, Vec3 At, double Tilt);

/// <summary>What a design comes to: its shapes, weight and balance, how long it lasts, what is wrong with it, and the
/// unit the simulation runs.</summary>
public sealed record BuiltRobot
{
    public required RobotDesign Design { get; init; }
    public UndercarriageType? Type { get; init; }
    /// <summary>Undercarriage with the whole weight on it (null: none yet).</summary>
    public ChassisParams? Chassis { get; init; }
    public IReadOnlyList<Solid> Solids { get; init; } = Array.Empty<Solid>();
    public IReadOnlyList<PlacedPart> Parts { get; init; } = Array.Empty<PlacedPart>();
    public IReadOnlyList<DesignProblem> Problems { get; init; } = Array.Empty<DesignProblem>();
    public double Mass { get; init; }
    public double FrameMass { get; init; }
    public double StructureMass { get; init; }
    public double PartsMass { get; init; }
    public Vec3 CentreOfMass { get; init; }
    /// <summary>Over what the undercarriage weighs with its standard outfit, and what it takes on top of that [kg].</summary>
    public double Load { get; init; }
    public double Payload { get; init; }
    public double CapacityAh { get; init; }
    /// <summary>Power standing still and moving all the time [W].</summary>
    public double PowerIdle { get; init; }
    public double PowerMoving { get; init; }
    /// <summary>On half driving, half standing [min].</summary>
    public double Endurance { get; init; }
    /// <summary>It tips over sideways and forward beyond these angles [rad].</summary>
    public double TipSide { get; init; }
    public double TipForward { get; init; }
    public WalkerParams? Unit { get; init; }
    /// <summary>Where the simulation's body frame has its origin in the design: the middle of mass, on four legs the
    /// middle of the body.</summary>
    public Vec3 BodyOrigin => Type?.Kind is UndercarriageKind.Quadruped or UndercarriageKind.Heavy ? Vec3.Zero : CentreOfMass;
    public int Relays { get; init; }
    public bool Lidar { get; init; }

    public bool Ready
    {
        get
        {
            foreach (DesignProblem p in Problems) if (p.Blocking) return false;
            return Unit is not null;
        }
    }

    /// <summary>For the menu and the mission; null while something blocks it.</summary>
    public UnitKind? Kind => Ready
        ? new UnitKind(Design.Name, "C-01", Unit, Relays, Lidar, $"{Type!.Name.ToLowerInvariant()}, {Mass:F2} kg, about {Endurance:F0} min") { AsBuilt = true }
        : null;
}

/// <summary>Runs a design's timeline from the start and works out what it comes to. Pure: same design, same result.</summary>
public static class DesignBuilder
{
    private const double Mm = 1e-3, Wh = 3.7;

    /// <param name="upTo">Only the first so many steps (the timeline's marker); null: all.</param>
    public static BuiltRobot Build(RobotDesign d, int? upTo = null)
    {
        var problems = new List<DesignProblem>();
        var ex = new Expressions(d.Parameters);
        foreach (DesignParameter p in d.Parameters)
            if (!ex.TryEvaluate(p.Expression, out _, out string e)) problems.Add(new(0, $"parameter {p.Name}: {e}", true));

        var solids = new List<Solid>();
        var parts = new List<PlacedPart>();
        UndercarriageFeature? under = null;
        double[] dims = new double[4];
        int n = Math.Min(upTo ?? d.Timeline.Count, d.Timeline.Count);
        for (int i = 0; i < n; i++)
        {
            Feature f = d.Timeline[i];
            if (f.Suppressed) continue;
            bool ok = true;
            double Eval(string s, string what)
            {
                if (ex.TryEvaluate(s, out double v, out string e)) return v;
                problems.Add(new(f.Id, $"{f.Name}: {what}: {e}", true));
                ok = false;
                return 0;
            }
            switch (f)
            {
                case UndercarriageFeature u:
                {
                    if (under is not null) { problems.Add(new(f.Id, $"{f.Name}: the unit already has an undercarriage", true)); break; }
                    var dim = new[] { Eval(u.Length, "length") * Mm, Eval(u.Width, "width") * Mm, Eval(u.Height, "height") * Mm, Eval(u.Size, "size") * Mm };
                    if (!ok) break;
                    under = u;
                    UndercarriageType t = UndercarriageType.Of(u.Kind);
                    var ranges = new[] { ("length", t.Length), ("width", t.Width), ("height", t.Height), (t.SizeName.ToLowerInvariant(), t.Size) };
                    for (int k = 0; k < 4; k++)
                    {
                        var (name, r) = ranges[k];
                        if (!r.Holds(dim[k])) problems.Add(new(f.Id, $"{f.Name}: {name} {dim[k] / Mm:0.#} mm is outside {r.Low / Mm:0.#} to {r.High / Mm:0.#} mm", true));
                        dims[k] = MathUtil.Clamp(dim[k], r.Low, r.High);
                    }
                    if (u.Kind == UndercarriageKind.Rotors && dims[3] > Math.Min(dims[0], dims[1]) / 2 - 0.006)
                        problems.Add(new(f.Id, $"{f.Name}: the rotors touch each other", true));
                    break;
                }
                case ExtrudeFeature x:
                {
                    double off = Eval(x.Offset, "plane") * Mm, dist = Eval(x.Distance, "distance") * Mm, w = Eval(x.Width, "width") * Mm;
                    double h = x.Profile == ProfileKind.Rectangle ? Eval(x.Height, "height") * Mm : 0, c = x.Profile == ProfileKind.Rectangle ? Eval(x.Corner, "corner") * Mm : 0;
                    double cu = Eval(x.U, "position") * Mm, cv = Eval(x.V, "position") * Mm, wall = Eval(x.Wall, "wall") * Mm;
                    if (!ok) break;
                    var pts = new Vec2[x.Points.Count / 2];
                    for (int k = 0; k < pts.Length; k++) pts[k] = new Vec2(x.Points[2 * k] * Mm, x.Points[2 * k + 1] * Mm);
                    if (Math.Abs(dist) < 1e-5) { problems.Add(new(f.Id, $"{f.Name}: the distance is zero", true)); break; }
                    if (x.Profile != ProfileKind.Polygon && (w <= 0 || (x.Profile == ProfileKind.Rectangle && h <= 0))) { problems.Add(new(f.Id, $"{f.Name}: the profile has no size", true)); break; }
                    if (x.Profile == ProfileKind.Polygon && pts.Length < 3) { problems.Add(new(f.Id, $"{f.Name}: a polygon needs three corners", true)); break; }
                    if (wall < 0 || c < 0) { problems.Add(new(f.Id, $"{f.Name}: wall and corner cannot be negative", true)); break; }
                    solids.Add(new Solid
                    {
                        Feature = f.Id, Plane = x.Plane, Profile = x.Profile, Centre = new Vec2(cu, cv), Corner = c, Points = pts, Wall = x.Operation == BodyOperation.Cut ? 0 : wall,
                        Half = x.Profile == ProfileKind.Circle ? new Vec2(w / 2, w / 2) : new Vec2(w / 2, h / 2),
                        From = Math.Min(off, off + dist), To = Math.Max(off, off + dist), Operation = x.Operation, Material = x.Material,
                    });
                    break;
                }
                case ComponentFeature c:
                {
                    if (PartCatalogue.Find(c.Part) is not { } part) { problems.Add(new(f.Id, $"{f.Name}: no part is called {c.Part}", true)); break; }
                    var at = new Vec3(Eval(c.X, "x") * Mm, Eval(c.Y, "y") * Mm, Eval(c.Z, "z") * Mm);
                    double tilt = Eval(c.Tilt, "tilt");
                    if (ok) parts.Add(new PlacedPart(f.Id, part, at, tilt * MathUtil.Deg));
                    break;
                }
                case MirrorFeature m:
                {
                    var (s, p) = Made(m.Of, solids, parts);
                    if (s.Count + p.Count == 0) problems.Add(new(f.Id, $"{f.Name}: there is nothing to mirror", false));
                    foreach (Solid q in s) solids.Add(q.Mirrored(m.Axis) with { Feature = f.Id });
                    foreach (PlacedPart q in p) parts.Add(q with { Feature = f.Id, At = m.Axis == MirrorAxis.LeftRight ? new Vec3(q.At.X, -q.At.Y, q.At.Z) : new Vec3(-q.At.X, q.At.Y, q.At.Z) });
                    break;
                }
                case PatternFeature m:
                {
                    double count = Eval(m.Count, "count");
                    var step = new Vec3(Eval(m.StepX, "step x") * Mm, Eval(m.StepY, "step y") * Mm, Eval(m.StepZ, "step z") * Mm);
                    if (!ok) break;
                    if (count is < 1 or > 40) { problems.Add(new(f.Id, $"{f.Name}: the count must be 1 to 40", true)); break; }
                    var (s, p) = Made(m.Of, solids, parts);
                    if (s.Count + p.Count == 0) problems.Add(new(f.Id, $"{f.Name}: there is nothing to repeat", false));
                    for (int k = 1; k < (int)Math.Round(count); k++)
                    {
                        foreach (Solid q in s) solids.Add(q.Moved(step * k) with { Feature = f.Id });
                        foreach (PlacedPart q in p) parts.Add(q with { Feature = f.Id, At = q.At + step * k });
                    }
                    break;
                }
            }
        }
        return Assemble(d, under, dims, solids, parts, problems);
    }

    private static (List<Solid>, List<PlacedPart>) Made(int feature, List<Solid> solids, List<PlacedPart> parts) =>
        (solids.FindAll(s => s.Feature == feature), parts.FindAll(p => p.Feature == feature));

    private static BuiltRobot Assemble(RobotDesign d, UndercarriageFeature? under, double[] dims, List<Solid> solids, List<PlacedPart> parts, List<DesignProblem> problems)
    {
        var (structure, middle) = SolidMass.Measure(solids);
        double partsMass = 0, capacity = 0, electronics = 0;
        Vec3 moment = middle * structure;
        foreach (PlacedPart p in parts)
        {
            partsMass += p.Part.Mass;
            moment += p.At * p.Part.Mass;
            capacity += p.Part.CapacityAh;
            electronics += p.Part.Power;
        }
        var built = new BuiltRobot { Design = d, Solids = solids, Parts = parts, Problems = problems, StructureMass = structure, PartsMass = partsMass, CapacityAh = capacity };
        if (under is null)
        {
            problems.Add(new(0, "no undercarriage: it cannot move", true));
            double m0 = structure + partsMass;
            return built with { Mass = m0, CentreOfMass = m0 > 0 ? moment * (1 / m0) : Vec3.Zero };
        }

        UndercarriageType type = UndercarriageType.Of(under.Kind);
        double frame = type.MassAt(dims[0], dims[1], dims[2], dims[3]), mass = frame + structure + partsMass;
        Vec3 com = moment * (1 / mass);
        ChassisParams chassis = type.Build(dims[0], dims[1], dims[2], dims[3], mass, com);
        double label = capacity;
        capacity *= chassis.CellsLeft;
        built = built with { CapacityAh = capacity };
        // the standard outfit is part of the standard weight; the frame may have grown
        double load = mass - frame - (type.Standard.BodyMass - type.FrameMass), payload = chassis.Payload;
        if (load > payload + 1e-6) problems.Add(new(0, $"{(load - payload) * 1000:F0} g more than it carries", true));
        else if (load > 0.85 * payload) problems.Add(new(0, "close to the most it carries", false));

        PlacedPart? head = null, lidar = null, gun = null;
        int decoys = 0, mines = 0, relays = 0, charges = 0;
        ArmParams? arm = null;
        FibreParams? fibre = null;
        CableParams? cable = null;
        int flash = 0;
        LauncherParams? launcher = null;
        SounderParams? sounder = null;
        UtilityParams? utility = null;
        SirenParams? siren = null;
        FlamerParams? flamer = null;
        TurretParams? turret = null;
        var instruments = new List<InstrumentKind>();
        var eyes = new List<Vec3>();
        foreach (CataloguePart c in PartCatalogue.All)
        {
            var mounted = parts.FindAll(p => p.Part == c);
            if (mounted.Count > c.Most) problems.Add(new(mounted[^1].Feature, $"{mounted.Count} × {c.Name}: at most {c.Most}", true));
            if (mounted.Count == 0) continue;
            PlacedPart first = mounted[0];
            if (c.Instrument is { } kind) { instruments.Add(kind); eyes.Add(first.At - com); }
            switch (c.Id)
            {
                case PartCatalogue.Head: head = first; break;
                case PartCatalogue.Lidar: lidar = first; break;
                case PartCatalogue.Shotgun or PartCatalogue.Autoloader:
                    if (gun is not null) problems.Add(new(first.Feature, "two guns: only one fits the fire control", true));
                    gun = first;
                    break;
                case PartCatalogue.Decoy: decoys = mounted.Count; break;
                case PartCatalogue.Mine: mines = mounted.Count; break;
                case PartCatalogue.Fibre: fibre = new(); break;
                case PartCatalogue.Cable: cable = new(); break;
                case PartCatalogue.Charge: charges = mounted.Count; break;
                case PartCatalogue.Arm or PartCatalogue.Rig or PartCatalogue.Saw:
                    if (arm is not null) problems.Add(new(first.Feature, "two arms: only one fits the controller", true));
                    arm = ArmParams.Of(first.Part.Id);
                    break;
                case PartCatalogue.Relay: relays = mounted.Count; break;
                case PartCatalogue.Siren: siren = new(); break;
                case PartCatalogue.Flashbang: flash = mounted.Count; break;
                case PartCatalogue.Launcher: launcher = new(); break;
                case PartCatalogue.Sounder: sounder = new(); break;
                case PartCatalogue.Utility: utility = new(); break;
                case PartCatalogue.Flamer: flamer = new(); break;
                case PartCatalogue.Turret: turret = new(); break;
            }
        }
        if (head is null) problems.Add(new(0, "no sensor head: nobody could steer it", true));
        if (capacity <= 0) problems.Add(new(0, "no battery", true));

        // balance
        double down = chassis.RideHeight + com.Z, side = 0, ahead = 0;
        switch (chassis)
        {
            case RoverParams r:
                side = r.HalfTrack;
                foreach (Wheel w in r.Wheels) if (w.Position.Z - w.Radius < -r.RideHeight + 0.004) ahead = Math.Max(ahead, w.Position.X);
                break;
            case QuadrupedParams q: side = q.Hip.Y + q.Splay; ahead = q.Hip.X; break;
            case HeavyParams h: side = (h.Small.Hip.Y + h.Small.Splay) * h.Scale; ahead = h.Small.Hip.X * h.Scale; break;
            case StepperParams s:
                foreach (StepLeg l in s.Legs) { side = Math.Max(side, l.Home.Y + s.Sole.Y); ahead = Math.Max(ahead, l.Home.X + s.Sole.X); }
                break;
            case ScoutParams: side = ahead = dims[0] / 2; break;
        }
        double tipSide = Math.Atan2(side - Math.Abs(com.Y), down), tipAhead = Math.Atan2(ahead - Math.Abs(com.X), down);
        // legs and rotors are balanced by firmware that expects the weight near the middle
        double slack = under.Kind switch { UndercarriageKind.Quadruped => 0.015, UndercarriageKind.Heavy => 0.024, UndercarriageKind.Biped => 0.010, UndercarriageKind.Rotors => 0.006, UndercarriageKind.Hexapod => 0.04, _ => 1 };
        double off = MathUtil.Hypot(com.X, com.Y);
        if (off > slack) problems.Add(new(0, $"the weight is {off * 1000:F0} mm off the middle; this undercarriage balances {slack * 1000:F0} mm", true));
        else if (off > 0.6 * slack) problems.Add(new(0, $"the weight is {off * 1000:F0} mm off the middle", false));
        if (tipSide <= 0 || tipAhead <= 0) problems.Add(new(0, "the weight is outside the undercarriage: it falls over", true));
        else if (Math.Min(tipSide, tipAhead) < 20 * MathUtil.Deg && under.Kind is UndercarriageKind.Wheels or UndercarriageKind.Tracks)
            problems.Add(new(0, $"top heavy: tips over at {Math.Min(tipSide, tipAhead) / MathUtil.Deg:F0}°", false));

        // things in the way
        foreach (PlacedPart p in parts)
        {
            if (p.Part.Id != PartCatalogue.Head && p.Part.Id != PartCatalogue.Lidar && p.Part.Instrument is not (InstrumentKind.Sonar or InstrumentKind.Rangefinder or InstrumentKind.Thermal)) continue;
            if (Blocked(p, solids, dims, under.Kind)) problems.Add(new(p.Feature, $"{p.Part.Name}: looks into the unit itself", p.Part.Id == PartCatalogue.Head));
        }
        foreach (Solid s in solids)
        {
            if (s.Operation != BodyOperation.Join) continue;
            if (s.Bounds().Low.Z < -chassis.RideHeight + 0.004) { problems.Add(new(s.Feature, "a body reaches the floor", true)); break; }
        }

        double idle = electronics + chassis.PowerHold, moving = idle + chassis.PowerMove;
        built = built with
        {
            Type = type, Chassis = chassis, Mass = mass, FrameMass = frame, CentreOfMass = com, Load = load, Payload = payload, PowerIdle = idle, PowerMoving = moving,
            Endurance = capacity * Wh / (0.5 * (idle + moving)) * 60, TipSide = tipSide, TipForward = tipAhead, Relays = relays, Lidar = lidar is not null,
        };
        if (head is null || capacity <= 0) return built;

        Vec3 origin = under.Kind is UndercarriageKind.Quadruped or UndercarriageKind.Heavy ? Vec3.Zero : com; // the walker's body frame stays in its middle
        chassis = chassis with { Fittings = Fittings(solids, parts, origin) };
        ShotgunParams? weapon = gun is null ? null
            : (gun.Part.Id == PartCatalogue.Autoloader ? ShotgunParams.Autoloader : new ShotgunParams()) with { Muzzle = gun.At - origin + new Vec3(gun.Part.Size.X / 2, 0, 0) };
        for (int i = 0; i < eyes.Count; i++) eyes[i] += com - origin;
        var unit = new WalkerParams
        {
            Drive = chassis is QuadrupedParams ? null : chassis,
            CapacityAh = capacity,
            InternalResistance = 0.075 / Math.Max(0.3, label),
            Tof = new TofParams { Position = head.At - origin + new Vec3(head.Part.Size.X / 2, 0, 0), Depression = head.Tilt },
            Lidar = new LidarParams { Position = lidar is null ? new Vec3(0, 0, 0.1) : lidar.At - origin },
            Shotgun = weapon,
            Loaded = Math.Max(0, load),
            Loadout = new Loadout { Instruments = instruments, Mounts = eyes, Decoys = decoys, Mines = mines, Charges = charges, Arm = arm, Fibre = fibre, Cable = cable, Flashbangs = flash, Launcher = launcher, Sounder = sounder, Utility = utility, Siren = siren, Flamer = flamer, Turret = turret },
        };
        if (chassis is QuadrupedParams quad) unit = unit with { Body = quad };
        return built with { Chassis = chassis, Unit = unit };
    }

    /// <summary>Whether the first 25 cm in front of a sensor (all round for the lidar) run through the unit's own bodies.</summary>
    private static bool Blocked(PlacedPart p, List<Solid> solids, double[] dims, UndercarriageKind kind)
    {
        bool Solid(Vec3 x)
        {
            if (kind != UndercarriageKind.Rotors && Math.Abs(x.X) < dims[0] / 2 - 0.002 && Math.Abs(x.Y) < dims[1] / 2 - 0.002 && Math.Abs(x.Z) < dims[2] / 2 - 0.002) return true;
            bool inside = false;
            foreach (Solid s in solids) if (s.Contains(x)) inside = s.Operation == BodyOperation.Join;
            return inside;
        }
        bool Ray(double az, double el)
        {
            var d = new Vec3(Math.Cos(el) * Math.Cos(az), Math.Cos(el) * Math.Sin(az), Math.Sin(el));
            for (double t = p.Part.Size.X / 2 + 0.003; t < 0.25; t += 0.003) if (Solid(p.At + d * t)) return true;
            return false;
        }
        if (p.Part.Id != PartCatalogue.Lidar) return Ray(0, -p.Tilt * (p.Part.Id == PartCatalogue.Head ? 1 : 0));
        int hit = 0;
        for (int i = 0; i < 24; i++) if (Ray(2 * Math.PI * i / 24, 0)) hit++;
        return hit > 6;
    }

    /// <summary>What is bolted on, as simple shapes for drawing and for bumping into things.</summary>
    private static List<BodyPart> Fittings(List<Solid> solids, List<PlacedPart> parts, Vec3 origin)
    {
        var l = new List<BodyPart>();
        foreach (Solid s in solids)
        {
            if (s.Operation != BodyOperation.Join) continue;
            if (s.Profile == ProfileKind.Circle)
                l.Add(BodyPart.Rod(Solid.Place(s.Plane, s.Centre.X, s.Centre.Y, s.From) - origin, Solid.Place(s.Plane, s.Centre.X, s.Centre.Y, s.To) - origin, s.Half.X));
            else
            {
                var (a, b) = s.Bounds();
                l.Add(BodyPart.Box((a + b) * 0.5 - origin, b - a));
            }
        }
        foreach (PlacedPart p in parts) l.Add(BodyPart.Box(p.At - origin, p.Part.Size) with { Of = p.Part.Id });
        return l;
    }
}
