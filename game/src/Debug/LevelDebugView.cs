using System.Collections.Generic;
using System.Linq;
using Godot;
using LeftBelow.Sim.Levels;
using SimMaterials = LeftBelow.Sim.Levels.Materials;

namespace LeftBelow.Game.Debug;

/// <summary>
/// Debug "truth" view of a generated bunker: heightfield coloured by material, primitives as plain shapes,
/// spawn (green) and way in (red). Not what the player sees; the player only gets sensor data.
/// A hopper (<see cref="HopperDebugView"/>) is placed at the spawn.
/// Keys: R / Shift+R next / previous seed, C toggle ceiling, G hide the true level (see only the base station's map),
/// F follow the robot / free camera, H toggle this help.
/// </summary>
public partial class LevelDebugView : Node3D
{
    [Export] public int Seed = 7;
    /// <summary>The run's settings from the Play menu (size, debris, difficulty); the seed above wins.</summary>
    public LeftBelow.Sim.Play.PlaySetup Setup { get; set; } = LeftBelow.Sim.Play.PlaySetup.Default(7);
    /// <summary>Start with the true level hidden (only the base station's map) and without the help text.</summary>
    [Export] public bool OperatorView;

    /// <summary>What is drawn of one floor.</summary>
    private sealed class Storey
    {
        public required LeftBelow.Sim.Play.Site Site;
        public required Node3D Root;
        public readonly List<Node3D> Ceiling = new();
        /// <summary>The true geometry (heightfield and prims other than the ceiling).</summary>
        public readonly List<Node3D> Truth = new();
        /// <summary>Spawn / way-in markers: sized for the whole level, so hidden while the camera is at robot scale.</summary>
        public readonly List<Node3D> Markers = new();
        public readonly List<MeshInstance3D> Reach = new();
        /// <summary>Works and finds in detail, in place of the plain boxes that stand for them.</summary>
        public readonly SightsView Sights = new();
        /// <summary>Solids that move while the run goes on: doors, finds, barricades.</summary>
        public readonly List<(MeshInstance3D Node, Prim Prim)> Loose = new();
        /// <summary>Water that is live while the breakers are closed.</summary>
        public readonly List<Node3D> Live = new();
        public readonly TargetView Targets = new();
        /// <summary>The dead.</summary>
        public readonly List<RemainsView> Dead = new();
        /// <summary>Who was left here, with the label on the map (it goes when somebody takes them along).</summary>
        public readonly List<(LeftBelow.Sim.Play.TeamUnit Unit, Label3D Tag)> Left = new();
        /// <summary>Where a call sign says it is that is not one of ours.</summary>
        public Label3D? Stray;
        public double Accumulator;
        /// <summary>So many of the terrain's pieces have been drawn.</summary>
        public int Prims;
        /// <summary>The walls of the building, and which piece of the terrain each one is: a saw changes them.</summary>
        public readonly List<(int Index, MeshInstance3D Node, Prim Was)> Walls = new();
        /// <summary>What was drawn for each piece of the terrain, and how much of what was cut up since may move now.</summary>
        public MeshInstance3D?[] Nodes = System.Array.Empty<MeshInstance3D?>();
        /// <summary>What the walls are painted with (null: bare).</summary>
        public WallPaint? Paint;
        public int Uprooted;
        /// <summary>The one map of the floor, from every unit on it.</summary>
        public readonly SiteMapView Cloud = new(new LeftBelow.Base.SiteMap());
        /// <summary>Its closed places.</summary>
        public ZoneView Zones = null!;
        public AlignView Align = null!;
    }

    private const int MaxStepsPerFrame = 4000;

    /// <summary>The unit the operator drives now (replaced on a new seed, another unit, another floor).</summary>
    public HopperDebugView? Hopper => _hopper;
    /// <summary>How maps are put together, as the operator has it.</summary>
    public LeftBelow.Game.Terminal.MapMatching Matching { get; } = new();
    /// <summary>The view of a unit where it is now, if it has one.</summary>
    public HopperDebugView? Known(LeftBelow.Sim.Play.TeamUnit u) => _views.GetValueOrDefault((u.Index, u.Site.Floor));
    /// <summary>The run: floors, units, what was brought out.</summary>
    public LeftBelow.Sim.Play.Expedition Run => _run;
    /// <summary>Raised after a new level was built or the operator's view went to another unit or floor.</summary>
    public event System.Action? Rebuilt;
    /// <summary>Raised when a unit came to another floor.</summary>
    public event System.Action<LeftBelow.Sim.Play.TeamUnit>? Arrived;
    public bool TruthShown => _showTruth;
    /// <summary>The instructor still talks: nothing runs, and no key reaches a unit.</summary>
    public bool Held => _run.At(0).Mission.Held;
    /// <summary>Where the map is seen from [deg].</summary>
    public float MapYaw => _camera.TopDown ? 0 : _camera.YawDeg;
    /// <summary>The map is seen as a plan, straight from above (F11).</summary>
    public bool TopDown => _camera.TopDown;
    /// <summary>What is really there is drawn: for the truth view, or for the instructor's drone alone.</summary>
    private bool Filmed => _showTruth || _run.At(0).Mission.Escorted;
    private bool _filmed;
    private DirectionalLight3D _sun = null!;
    public bool Paused { get; set; }
    /// <summary>Simulated seconds per real second.</summary>
    public double TimeScale { get; set; } = 1.0;

    private LeftBelow.Sim.Play.Expedition _run = null!;
    private Node3D? _levelRoot;
    private readonly List<Storey> _storeys = new();
    private readonly Dictionary<(int Unit, int Floor), HopperDebugView> _views = new();
    private int _active;
    private double _checkDue;
    private bool _showCeiling;
    private bool _showTruth = true;
    private Label? _help;
    private OrbitCamera _camera = null!;
    private HopperDebugView? _hopper;
    private bool _follow = true;
    private readonly Dictionary<int, StandardMaterial3D> _materials = new();

    public override void _Ready()
    {
        AddChild(Runner);
        AddEnvironment();
        _camera = new OrbitCamera { Name = "OrbitCamera", Current = true };
        AddChild(_camera);
        _camera.Draws = DrawZone;
        _camera.Lines = DrawLine;
        var ui = new CanvasLayer();
        _help = new Label { Position = new Vector2(12, 10), AutoTranslateMode = AutoTranslateModeEnum.Disabled }; // (debugging stays English)
        _help.AddThemeColorOverride("font_color", Colors.White);
        _help.AddThemeColorOverride("font_outline_color", Colors.Black);
        _help.AddThemeConstantOverride("outline_size", 4);
        _showTruth = (!OperatorView || System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--truth") >= 0) && System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--demo-map") < 0;
        _help.Visible = !OperatorView;
        ui.AddChild(_help);
        AddChild(ui);
        Rebuild();
    }

    /// <summary>The simulation's own thread.</summary>
    public SimThread Runner { get; } = new();
    private double _owed, _ran;
    private LeftBelow.Sim.Missions.MissionResult _resultSeen;
    /// <summary>Time for the point cloud after each piece of simulation [ms].</summary>
    private const double CloudShare = 5;

    /// <summary>Steps the floors by <paramref name="delta"/> and works on their point clouds. On the <see cref="Runner"/>.</summary>
    private void Simulate(double delta)
    {
        if (delta > 0)
        {
            foreach (Storey f in _storeys)
            {
                if (!f.Site.Peopled) continue; // nobody there: it stands still
                f.Accumulator += delta;
                int steps = 0;
                while (f.Accumulator >= LeftBelow.Sim.World.Dt && steps < MaxStepsPerFrame)
                {
                    f.Site.World.Step();
                    f.Accumulator -= LeftBelow.Sim.World.Dt;
                    steps++;
                }
                if (steps == MaxStepsPerFrame) f.Accumulator = 0; // too slow: drop time rather than spiral
            }
            _checkDue -= delta;
            if (_checkDue <= 0)
            {
                _checkDue = 0.5;
                _run.Check(Evidence);
            }
        }
        foreach (Storey f in _storeys) f.Cloud.Work(CloudShare);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Runner.Busy || Runner.Waiting) { _owed += delta; return; } // (what is shown stays as it is; the time is made up for)
        delta += _owed;
        _owed = 0;
        bool still = Paused || Held;
        if (Filmed != _filmed) ApplyTruthVisibility();
        if (_hopper is not null && StoreyOf(_hopper.Site).Cloud.Map.FloorZ is double low) _camera.Floor = (float)low;
        if (!still)
        {
            foreach (HopperDebugView v in _views.Values) if (v.Present) v.StepAutonomy(_ran);
            var moved = _run.Step();
            foreach (var u in _run.Team) if (u.Carrier is null && !u.Out) ViewOf(u); // (thrown off a wreck on a floor it had not been on)
            if (moved is not null)
            {
                ViewOf(moved);
                if (moved.Index == _active || _run.Towed(moved)?.Index == _active) Activate(_active);
                Arrived?.Invoke(moved);
            }
            if (_run.Result != _resultSeen) Paused = true;
            _resultSeen = _run.Result;
        }
        foreach (HopperDebugView v in _views.Values) if (v.Afoot) v.ReadKeyboard();
        _ran = still ? 0 : delta * TimeScale;
        double ahead = _ran;
        Runner.Next(() => Simulate(ahead));
        if (_hopper is { Station.LastFrame: { } seen }) CloudOf(_hopper.Site).Centre = seen.Position;
        foreach (HopperDebugView v in _views.Values)
        {
            v.Station.Away = !v.Afoot;
            v.Tune(Matching.Now);
            if (v.Present || v.IsVisibleInTree()) using (Perf.Of("units")) v.UpdateVisuals();
        }
        foreach (Storey f in _storeys)
            foreach (var (unit, tag) in f.Left) tag.Visible &= !unit.Out && unit.Robot.Limp?.By is null;
        foreach (Storey f in _storeys) ShowStray(f);
        // what an arm has put down since, what came down from the ceiling
        foreach (Storey f in _storeys)
        {
            // (what a saw got at falls apart)
            for (; f.Uprooted < f.Site.World.Uprooted.Count; f.Uprooted++)
                if (f.Site.World.Uprooted[f.Uprooted] is var up && up < f.Nodes.Length && f.Nodes[up] is { } node) f.Loose.Add((node, f.Site.Level.Terrain.Prims[up]));
            if (f.Prims < f.Site.Level.Terrain.Prims.Count) Recut(f);
            for (; f.Prims < f.Site.Level.Terrain.Prims.Count; f.Prims++)
            {
                Prim p = f.Site.Level.Terrain.Prims[f.Prims];
                if (p.Kind is not ("salvage" or "rubble" or "rebar" or "liana" or "wall" or LeftBelow.Sim.Levels.Prim.Cut) || BuildPrim(p) is not { } put) continue;
                if (p.Kind == "wall" && f.Paint is { } paint) put.MaterialOverride = paint.Wall;
                f.Root.AddChild(TrueLayer.Put(put));
                if (p.Drawn) put.Layers = 0;
                f.Loose.Add((put, p));
                f.Truth.Add(put);
            }
        }
        foreach (Storey f in _storeys)
            if (f.Root.Visible) f.Targets.Show(_run.Told(f.Site), _run.NotesSeen(f.Site), _hopper is { Station.LastFrame: { } here } h && ReferenceEquals(h.Site, f.Site) ? here.Position : null, delta);
        if (!Filmed) return;
        foreach (Storey f in _storeys)
            if (f.Root.Visible) foreach (var (node, prim) in f.Loose)
            {
                node.Position = SimConvert.ToGodot(prim.Center);
                // (the levers of the breakers turn, and what is cut off falls on its side)
                if (prim.Turns || prim.Type is not PrimType.Leaf)
                    node.Basis = prim.Type is PrimType.Box or PrimType.Chunk ? SimConvert.ToGodot(prim.Rotation) : new Basis(new Quaternion(Vector3.Up, SimConvert.ToGodot(prim.Axis).Normalized()));
            }
        foreach (Storey f in _storeys) foreach (Node3D n in f.Live) n.Visible = f.Site.Mains;
        foreach (Storey f in _storeys)
            if (f.Root.Visible)
            {
                foreach (RemainsView r in f.Dead) r.Refresh();
                f.Sights.Show(f.Site.World.Sights());
            }
    }

    /// <summary>What a saw left of a wall takes the place of the whole of it.</summary>
    private void Recut(Storey f)
    {
        for (int i = 0; i < f.Walls.Count; i++)
        {
            var (index, node, was) = f.Walls[i];
            Prim now = f.Site.Level.Terrain.Prims[index];
            if (ReferenceEquals(now, was) || BuildPrim(now) is not { } put) continue;
            if (f.Paint is { } paint) put.MaterialOverride = paint.Wall;
            f.Paint?.Cut(was);
            f.Root.AddChild(TrueLayer.Put(put));
            put.Visible = node.Visible;
            f.Truth.Remove(node);
            f.Truth.Add(put);
            node.QueueFree();
            f.Walls[i] = (index, put, now);
        }
    }

    private void ShowStray(Storey f)
    {
        (LeftBelow.Sim.Protocol.StrayPacket Call, double At)? last = null;
        foreach (HopperDebugView v in On(f.Site)) if (v.Station.Stray is { } s && (last is null || s.At > last.Value.At)) last = s;
        double age = last is { } l ? f.Site.World.Time - l.At : 99;
        if (age > 12) { if (f.Stray is not null) f.Stray.Visible = false; return; }
        if (f.Stray is null)
            f.Root.AddChild(f.Stray = new Label3D { FontSize = 38, PixelSize = 0.004f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, OutlineSize = 8 });
        var call = last!.Value.Call;
        f.Stray.Visible = true;
        f.Stray.Text = Terminal.Glitch.Scramble($"UNKNOWN\n{call.Rssi:F0} DBM", f.Site.World.Time, 0.22);
        // (where it says it is, and for a moment somewhere else)
        int beat = (int)(f.Site.World.Time * 11);
        f.Stray.Position = SimConvert.ToGodot(call.At) + (beat % 7 == 3 ? new Vector3((beat * 13 % 9 - 4) * 0.12f, 0, (beat * 29 % 9 - 4) * 0.12f) : Vector3.Zero);
        f.Stray.Modulate = HopperDebugView.UnitColour with { A = (float)(age < 3 ? 1 : 1 - (age - 3) / 9) };
    }

    /// <summary>The views of the units that are or were on a floor.</summary>
    public IEnumerable<HopperDebugView> On(LeftBelow.Sim.Play.Site site)
    {
        foreach (HopperDebugView v in _views.Values) if (ReferenceEquals(v.Site, site)) yield return v;
    }

    /// <summary>What the base station has of a floor, from every unit that was on it.</summary>
    private LeftBelow.Sim.Missions.MissionEvidence Evidence(LeftBelow.Sim.Play.Site site)
    {
        var on = new List<HopperDebugView>();
        foreach (HopperDebugView v in _views.Values) if (ReferenceEquals(v.Site, site)) on.Add(v);
        // (asked from the other thread too: nothing is built here)
        var floor = new HashSet<long>();
        foreach (Storey f in _storeys) if (ReferenceEquals(f.Site, site)) floor = f.Cloud.Map.FloorSquares();
        return new(floor.Count * 0.25 * 0.25, (a, b) => { int n = 0; foreach (HopperDebugView v in on) n += v.Station.Laser.CountIn(a, b); return n; },
            (a, b) => { int n = 0; foreach (HopperDebugView v in on) n += v.Station.CellsIn(a, b); return n; })
        { Creatures = on.Sum(v => v.Station.Photos.Count(p => p.Packet.Detections.Any(d => d.What == LeftBelow.Sim.Protocol.Sighting.Hostile && d.Confidence >= LeftBelow.Sim.Missions.Mission.Certain))),
            FloorIn = (a, b) => LeftBelow.Base.SiteMap.AreaIn(floor, a, b),
            Erased = on.Sum(v => v.Station.Erasures),
            Looked = _camera.Tried,
            Sent = on.Sum(v => v.RoutesDone),
            Signal = on.Max(v => v.Station.Instruments.Strongest),
            Readings = k => on.Sum(v => v.Station.Instruments.CountOf(k switch
            {
                LeftBelow.Sim.Levels.HazardKind.Radiation => LeftBelow.Base.MarkKind.Dose, LeftBelow.Sim.Levels.HazardKind.Gas => LeftBelow.Base.MarkKind.Gas, _ => LeftBelow.Base.MarkKind.Magnetic,
            })),
        };
    }

    /// <summary>The same bunker from the start (T).</summary>
    public void Restart()
    {
        if (Once) { if (_hopper is not null) _hopper.CommandReport = "No retries on contract"; return; }
        Rebuild();
    }

    /// <summary>A run of the career: it cannot be started again.</summary>
    public bool Once { get; set; }

    /// <summary>Floor on the base station's map of a level, what was there before included [m²].</summary>
    public double Mapped(LeftBelow.Sim.Play.Site site) => Evidence(site).MappedFloorArea;

    /// <summary>The file with the map of a floor from earlier runs (null: there are none).</summary>
    public System.Func<int, string>? Survey { get; set; }

    /// <summary>Writes the maps of the floors that were visited, for the next time.</summary>
    public void KeepSurveys(System.Func<int, string> file)
    {
        Runner.Settle();
        foreach (Storey f in _storeys)
        {
            byte[] all = f.Cloud.Map.Save();
            if (all.Length == 0) continue;
            string path = file(f.Site.Floor);
            DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(path.GetBaseDir()));
            using FileAccess? to = FileAccess.Open(path, FileAccess.ModeFlags.Write);
            if (to is null) GD.PushWarning($"map not saved: {FileAccess.GetOpenError()}");
            else to.StoreBuffer(all);
        }
    }

    /// <summary>What the operator remembers of a floor: its map, the relays, who was left there.</summary>
    private void Remember(Storey f)
    {
        if (Setup.Before is not { } was) return;
        if (Survey?.Invoke(f.Site.Floor) is { } path && FileAccess.FileExists(path) && !f.Cloud.Map.Recall(FileAccess.GetFileAsBytes(path))) GD.PushWarning($"no map in {path}");
        if (was.On(f.Site.Floor) is { } left)
            foreach (var r in left.Relays)
            {
                Node3D mark = PartLook.OnMap(LeftBelow.Sim.Design.PartCatalogue.Relay, new Color("#5f86a0"), 0);
                mark.Position = SimConvert.ToGodot(new LeftBelow.Sim.Numerics.Vec2(r.X, r.Y), r.Z - 0.06);
                f.Root.AddChild(mark);
            }
        foreach (var u in _run.Wrecks)
        {
            if (u.Was is not { } w || !ReferenceEquals(u.Site, f.Site)) continue;
            var tag = new Label3D
            {
                Text = w.Foreign ? "UNKNOWN UNIT" : $"{w.Unit.Called.ToUpperInvariant()} LAST CONTACT", FontSize = 34, PixelSize = 0.004f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FixedSize = false,
                Modulate = new Color("#ff5823"), OutlineSize = 8, Position = SimConvert.ToGodot(new LeftBelow.Sim.Numerics.Vec2(w.X, w.Y), 0.35),
            };
            f.Root.AddChild(tag);
            f.Left.Add((u, tag));
        }
    }

    /// <summary>Tab: the operator takes the other unit.</summary>
    public void NextUnit()
    {
        for (int k = 1; k < _run.Team.Count; k++)
        {
            int i = (_active + k) % _run.Team.Count;
            if (_run.Team[i].Out || _run.Team[i].Carrier is not null) continue;
            Activate(i);
            return;
        }
    }

    /// <summary>One unit onto another, or down again; the operator stays with the one that drives.</summary>
    public string Dock(LeftBelow.Sim.Play.TeamUnit u)
    {
        var before = _run.Aboard(u);
        string said = _run.Dock(u);
        foreach (var s in before) if (s.Carrier is null) ViewOf(s).SetDown();
        if (_run.Team[_active].Carrier is { } on) Activate(on.Index);
        return said;
    }

    private Storey StoreyOf(LeftBelow.Sim.Play.Site site)
    {
        foreach (Storey f in _storeys) if (ReferenceEquals(f.Site, site)) return f;
        return BuildStorey(site);
    }

    /// <summary>The map of a floor.</summary>
    public SiteMapView CloudOf(LeftBelow.Sim.Play.Site site) => StoreyOf(site).Cloud;

    /// <param name="on">Its view of another floor than the one it is on (null: of that one).</param>
    private HopperDebugView ViewOf(LeftBelow.Sim.Play.TeamUnit u, LeftBelow.Sim.Play.Site? on = null)
    {
        LeftBelow.Sim.Play.Site site = on ?? u.Site;
        if (_views.TryGetValue((u.Index, site.Floor), out HopperDebugView? v)) return v;
        Storey f = StoreyOf(site);
        bool first = true;
        foreach (HopperDebugView o in _views.Values) first &= !ReferenceEquals(o.Site, site);
        v = new HopperDebugView(this, u, site, _camera, first) { HudVisible = false };
        f.Root.AddChild(v);
        _views[(u.Index, site.Floor)] = v;
        return v;
    }

    /// <summary>Shows the floor unit <paramref name="i"/> is on and gives it the keys.</summary>
    /// <summary>The operator takes this unit, if it can still be driven.</summary>
    public void Select(int i)
    {
        if (i != _active && i >= 0 && i < _run.Team.Count && !_run.Team[i].Out && _run.Team[i].Carrier is null) Activate(i);
    }

    private void Activate(int i)
    {
        _active = i;
        _hopper = ViewOf(_run.Team[i]);
        foreach (Storey f in _storeys) f.Root.Visible = ReferenceEquals(f.Site, _hopper.Site);
        ApplyTruthVisibility();
        ApplyCameraMode();
        UpdateHelp();
        Rebuilt?.Invoke();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Key.R or Key.C or Key.G when OperatorView:
                break; // the terminal has its own keys (debug panel: seed, truth)
            case Key.R:
                NextSeed(key.ShiftPressed ? -1 : 1);
                break;
            case Key.C:
                _showCeiling = !_showCeiling;
                ApplyTruthVisibility();
                UpdateHelp();
                break;
            case Key.G:
                _showTruth = !_showTruth;
                ApplyTruthVisibility();
                ApplyCameraMode();
                UpdateHelp();
                break;
            case Key.F11:
                SetTopDown(!_camera.TopDown);
                if (_hopper is not null) _hopper.CommandReport = _camera.TopDown ? "Top view. SHIFT + drag: no-go zone. CTRL + drag: align map" : "Free view";
                GetViewport().SetInputAsHandled();
                break;
            case Key.Tab:
                NextUnit();
                GetViewport().SetInputAsHandled();
                break;
            case Key.F when OperatorView && !key.ShiftPressed: return; // (the unit's: the team follows)
            case Key.F when OperatorView:
                // stays still, turns with the unit, moves freely
                if (_follow && !_camera.Turns) _camera.Turns = true;
                else (_camera.Turns, _follow) = (false, !_follow);
                ApplyCameraMode();
                if (_hopper is not null) _hopper.CommandReport = !_follow ? "Map is free. Move it: WASD" : _camera.Turns ? "Map turns with the unit" : "Map goes along with the unit";
                break;
            case Key.F:
                _follow = !_follow;
                ApplyCameraMode();
                UpdateHelp();
                break;
            case Key.H:
                if (_help != null) _help.Visible = !_help.Visible;
                break;
        }
    }

    /// <summary>The map as a plan: from straight above, without perspective and without the ceiling.</summary>
    public void SetTopDown(bool on)
    {
        _camera.TopDown = on;
        foreach (Storey f in _storeys) f.Zones.Drawn = null;
        DropLine();
    }

    /// <summary>The operator puts a crooked piece of map right (Ctrl and drag, twice): a line along something that lies wrong, then one
    /// where that belongs. What moves goes with the second line while it is drawn.</summary>
    private (Storey On, LeftBelow.Base.BaseStation Of, string Unit, LeftBelow.Sim.Numerics.Vec2 From, LeftBelow.Sim.Numerics.Vec2 To)? _wrong;

    private void DropLine()
    {
        _wrong = null;
        foreach (Storey f in _storeys) f.Align.Clear();
    }

    private void DrawLine(Vector2 from, Vector2 to, bool done)
    {
        if (_hopper is null) return;
        Storey f = StoreyOf(_hopper.Site);
        LeftBelow.Sim.Numerics.Vec2 At(Vector2 p) { var g = SimConvert.ToSim(_camera.ProjectRayOrigin(p)); return new(g.X, g.Y); }
        var (a, b) = (At(from), At(to));
        if (_wrong is { } old && !ReferenceEquals(old.On, f)) DropLine();
        if (!done)
        {
            if (_wrong is { } w) f.Align.Second(a, b, (b - a).Length < 0.2 ? null : LeftBelow.Base.SiteMap.Drawn(w.From, w.To, a, b));
            else f.Align.First(a, b, null);
            return;
        }
        if ((to - from).Length() < 6 || (b - a).Length < 0.2)
        {
            _hopper.CommandReport = _wrong is null ? "Line too short" : "Alignment cancelled";
            DropLine();
            return;
        }
        if (_wrong is not { } wrong)
        {
            if (f.Cloud.Map.Under(a, b, _hopper.Station) is not { } under)
            {
                f.Align.Clear();
                _hopper.CommandReport = "Nothing mapped along that line";
                return;
            }
            string unit = "";
            foreach (HopperDebugView v in _views.Values) if (ReferenceEquals(v.Station, under.Station)) unit = v.Member.Name ?? v.Member.Kind.Code;
            _wrong = (f, under.Station, unit, a, b);
            f.Align.First(a, b, under.Points);
            _hopper.CommandReport = $"{unit}: line 1 set. CTRL + drag where it belongs, same direction";
            return;
        }
        LeftBelow.Base.HandMove? put = f.Cloud.Map.Align(wrong.Of, wrong.From, wrong.To, a, b);
        DropLine();
        foreach (HopperDebugView v in _views.Values) v.CommandReport = null; // (this says it better)
        _hopper.CommandReport = put is null ? "Nothing mapped along that line"
            : $"{wrong.Unit}: map {(put.Fitted ? "aligned and fitted" : "moved as drawn, no match")}, {Mathf.Abs(Mathf.RadToDeg(put.Move.Turn)):F0}°. Undo: CTRL + Z";
    }

    /// <summary>Ctrl + Z on the plan: the last alignment by hand is taken back, or the first line.</summary>
    public string UndoLine()
    {
        if (_hopper is null) return "";
        if (_wrong is not null) { DropLine(); return "Alignment cancelled"; }
        return StoreyOf(_hopper.Site).Cloud.Map.TakeBack() ? "Alignment undone" : "Nothing to undo";
    }

    /// <summary>The operator closes a place on the plan (Shift and drag), or opens it again (Shift and click).</summary>
    private void DrawZone(Vector2 from, Vector2 to, bool done)
    {
        if (_hopper is null) return;
        Storey f = StoreyOf(_hopper.Site);
        LeftBelow.Sim.Numerics.Vec2 At(Vector2 p) { var g = SimConvert.ToSim(_camera.ProjectRayOrigin(p)); return new(g.X, g.Y); }
        var (a, b) = (At(from), At(to));
        if (!done) { f.Zones.Drawn = LeftBelow.Base.Exploration.NoGoZone.Between(a, b); return; }
        f.Zones.Drawn = null;
        if ((to - from).Length() < 6) _hopper.CommandReport = f.Cloud.Map.Allow(b) ? "No-go zone removed" : "No zone there. SHIFT + drag draws one";
        else if (f.Cloud.Map.Forbid(a, b) is { } z) _hopper.CommandReport = $"No-go zone {z.Size.X:F1} × {z.Size.Y:F1} m. Remove: SHIFT + click";
        else _hopper.CommandReport = "Too small for a zone";
    }

    /// <summary>Generates another bunker (R / Shift+R).</summary>
    public void NextSeed(int step)
    {
        if (Once) return;
        Seed += step;
        Rebuild();
    }

    private void Rebuild()
    {
        Runner.Settle();
        (_owed, _ran, _resultSeen) = (0, 0, LeftBelow.Sim.Missions.MissionResult.Running);
        _levelRoot?.QueueFree();
        _storeys.Clear();
        _views.Clear();
        _levelRoot = new Node3D { Name = "Level" };
        AddChild(_levelRoot);
        Paused = false;
        _checkDue = 0;

        ulong t0 = Time.GetTicksUsec();
        ResumedRun? resumed = Resumed;
        Resumed = null;
        _run = resumed?.Run ?? new LeftBelow.Sim.Play.Expedition(Setup with { Seed = Seed });
        ulong t1 = Time.GetTicksUsec();
        BunkerLevel level = _run.At(0).Level;
        if (resumed is null) foreach (var u in _run.Team) ViewOf(u);
        GD.Print($"Bunker seed {Seed}: {_run.Floors} floor(s), {level.Terrain.Prims.Count} prims, {level.Rooms.Count} rooms, {level.Puddles.Count} puddles, way in ({level.Spawn.X:F1}, {level.Spawn.Y:F1}), generated in {(t1 - t0) / 1000.0:F1} ms, doors: " +
                 string.Join("  ", System.Linq.Enumerable.Select(level.Doors, d => $"{d.Lock} ({d.At.X:F1}, {d.At.Y:F1})")) + (level.Lift is { } lift ? $", lift ({lift.X:F1}, {lift.Y:F1})" : ""));
        if (resumed is null) Activate(0);
        else Show(resumed);
    }

    /// <summary>The true level of a floor as meshes.</summary>
    private Storey BuildStorey(LeftBelow.Sim.Play.Site site)
    {
        BunkerLevel level = site.Level;
        var f = new Storey { Site = site, Root = new Node3D { Name = "Floor" + site.Floor } };
        _storeys.Add(f);
        _levelRoot!.AddChild(f.Root);
        f.Root.AddChild(f.Cloud);
        f.Cloud.Runner = Runner;
        f.Root.AddChild(f.Zones = new ZoneView(f.Cloud.Map));
        f.Root.AddChild(f.Align = new AlignView());
        f.Root.AddChild(new LinesView(site.World) { Runner = Runner });
        Remember(f);

        MeshInstance3D field = BuildHeightfield(level.Terrain);
        f.Root.AddChild(TrueLayer.Put(field));
        f.Truth.Add(field);
        if (level.Terrain.Decor is { } decor)
        {
            f.Paint = new WallPaint(level.Terrain, decor);
            field.MaterialOverride = f.Paint.Floor;
            foreach (MeshInstance3D picture in f.Paint.Pictures)
            {
                f.Root.AddChild(TrueLayer.Put(picture));
                f.Truth.Add(picture);
            }
        }
        f.Prims = level.Terrain.Prims.Count;
        f.Nodes = new MeshInstance3D?[f.Prims];
        for (int i = 0; i < level.Terrain.Prims.Count; i++)
        {
            Prim p = level.Terrain.Prims[i];
            MeshInstance3D? mi = BuildPrim(p);
            if (mi == null) continue;
            f.Root.AddChild(TrueLayer.Put(mi));
            if (p.Drawn) mi.Layers = 0;
            f.Nodes[i] = mi;
            if (p.Kind == "wall") f.Walls.Add((i, mi, p));
            if (p.Kind == "wall" && f.Paint is { } paint) mi.MaterialOverride = paint.Wall;
            if (p.Kind is "door" or "salvage" or "barricade" or "prop" or "breaker" or "duct" or "rebar" or "liana") f.Loose.Add((mi, p));
            if (p.Kind == "ceiling") f.Ceiling.Add(mi);
            else f.Truth.Add(mi);
        }
        foreach (Remains r in site.World.Remains)
        {
            var body = RemainsView.Build(r);
            f.Root.AddChild(body);
            TrueLayer.Put(body);
            f.Truth.Add(body);
            f.Dead.Add(body);
        }
        foreach (Hazard h in level.Hazards)
        {
            if (ZoneColour(h.Kind) is not { } zone) continue;
            var ball = new MeshInstance3D
            {
                Name = h.Kind.ToString(),
                Mesh = new CylinderMesh { TopRadius = (float)System.Math.Min(h.Radius, 2.5), BottomRadius = (float)System.Math.Min(h.Radius, 2.5), Height = 0.02f },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = zone, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = SimConvert.ToGodot(new LeftBelow.Sim.Numerics.Vec2(h.At.X, h.At.Y), 0.03),
            };
            f.Root.AddChild(TrueLayer.Put(ball));
            f.Truth.Add(ball);
            f.Reach.Add(ball);
            if (h.Kind == HazardKind.LiveWater) f.Live.Add(ball);
        }
        f.Root.AddChild(f.Targets);
        f.Root.AddChild(f.Sights);
        double tall = new LeftBelow.Sim.Radio.LinkParams().BaseAntennaHeight;
        f.Targets.Mast(new LeftBelow.Sim.Numerics.Vec3(level.Base.X, level.Base.Y, tall), site.Floor == 0 ? "ANT" : "SHAFT");
        AddMarker(f, level.Terrain, level.Spawn, new Color(0.2f, 1f, 0.3f), "spawn");
        AddMarker(f, level.Terrain, level.Base, new Color(1f, 0.25f, 0.2f), "way in");
        if (level.Lift is { } lift) AddMarker(f, level.Terrain, lift, new Color(1f, 0.7f, 0.1f), "lift");
        return f;
    }

    /// <summary>Truth view: how far a place that cannot be seen reaches (null: it has a shape of its own).</summary>
    private static Color? ZoneColour(HazardKind k) => k switch
    {
        HazardKind.Radiation => new Color(0.5f, 1f, 0.2f, 0.18f),
        HazardKind.Gas => new Color(1f, 0.8f, 0.1f, 0.18f),
        HazardKind.RadioShadow => new Color(0.4f, 0.4f, 1f, 0.18f),
        HazardKind.Magnetic => new Color(0.9f, 0.3f, 1f, 0.18f),
        HazardKind.Voices => new Color(1f, 1f, 1f, 0.10f),
        HazardKind.Smoke => new Color(0.6f, 0.6f, 0.6f, 0.30f),
        HazardKind.Steam => new Color(0.8f, 0.95f, 1f, 0.22f),
        HazardKind.LiveWater => new Color(0.2f, 0.7f, 1f, 0.22f),
        _ => null,
    };

    /// <summary>Shows or hides the true level and robot (the operator sees only the base station's map).</summary>
    public void SetTruth(bool shown)
    {
        _showTruth = shown;
        ApplyTruthVisibility();
        ApplyCameraMode();
        UpdateHelp();
    }

    /// <summary>For <see cref="Film"/>: everything as it is, ceiling and all, without the sun and without a word on the screen.</summary>
    /// <param name="map">The map instead: raster [m], width of a dot [pixels], what is higher over the floor than this is left out [m].</param>
    public void Filming(float ambient, (double Raster, float Dot, float Cut)? map = null)
    {
        if (_help is not null) _help.Visible = false;
        if (map is { } m0)
        {
            SetTruth(false);
            foreach (Storey f in _storeys)
            {
                (f.Cloud.Raster, f.Cloud.Dot, f.Cloud.FineNear, f.Cloud.Budget, f.Cloud.Cut, f.Cloud.OldBright, f.Cloud.Colours) = (m0.Raster, m0.Dot, false, 0, m0.Cut, true, BaseMapView.Palette.Workspace);
                f.Targets.Visible = f.Zones.Visible = false;
                foreach (Node3D m in f.Markers) m.QueueFree();
                f.Markers.Clear();
            }
            foreach (HopperDebugView v in _views.Values) v.PathOff = true;
            return;
        }
        _showCeiling = true;
        SetTruth(true);
        _sun.Visible = false;
        if (_environment is not null) (_environment.AmbientLightEnergy, _environment.BackgroundColor) = (ambient, Colors.Black);
        foreach (Storey f in _storeys)
        {
            foreach (Node3D m in f.Markers) m.QueueFree();
            f.Markers.Clear();
            foreach (MeshInstance3D m in f.Reach) m.Layers = 0;
            f.Cloud.Visible = f.Targets.Visible = f.Zones.Visible = false;
        }
        foreach (HopperDebugView v in _views.Values) v.HudVisible = false;
    }

    /// <summary>For a <see cref="FilmCast"/>: the plan, so many metres from top to bottom, about this place.</summary>
    public void ShowPlan(float span, LeftBelow.Sim.Numerics.Vec2 at)
    {
        (_follow, _camera.Span) = (false, span);
        ApplyCameraMode();
        foreach (Storey f in _storeys)
        {
            foreach (Node3D m in f.Markers) m.QueueFree();
            f.Markers.Clear();
            (f.Cloud.Raster, f.Cloud.Dot, f.Cloud.Budget) = (0.05, 1, 0);
        }
        foreach (HopperDebugView v in _views.Values) v.PathFaint = 0.9f;
        _camera.Target = SimConvert.ToGodot(at, 0);
        if (!_camera.TopDown) SetTopDown(true);
        else _camera.UpdateTransform();
    }

    /// <summary>Writes the map of the floor that is shown to a file, and takes one from there.</summary>
    public void KeepMap(string file) { if (_hopper is not null) System.IO.File.WriteAllBytes(file, CloudOf(_hopper.Site).Map.Save()); }
    public void RecallMap(string file) { if (_hopper is not null && !CloudOf(_hopper.Site).Map.Recall(System.IO.File.ReadAllBytes(file))) GD.PushWarning($"no map in {file}"); }

    /// <summary>Background of the 3D view.</summary>
    public Color Background
    {
        set { if (_environment != null) _environment.BackgroundColor = value; }
    }
    private Godot.Environment? _environment;

    private void ApplyTruthVisibility()
    {
        _filmed = Filmed;
        _camera.CullMask = _showTruth ? TrueLayer.All : TrueLayer.All & ~TrueLayer.Bit;
        // (a camera sees only the lights of its layers: the drone has a lamp of its own. What it films throws no shadow on the map)
        _sun.ShadowEnabled = _showTruth;
        foreach (Storey f in _storeys)
        {
            foreach (Node3D n in f.Truth) n.Visible = _filmed;
            foreach (Node3D n in f.Ceiling) n.Visible = _showTruth ? _showCeiling : _filmed;
        }
        foreach (HopperDebugView v in _views.Values)
        {
            v.TruthShown = _showTruth && v.Present;
            v.Filmed = _filmed && v.Present;
            v.SharedShown = _filmed;
            v.HudVisible = !OperatorView && ReferenceEquals(v, _hopper);
        }
    }

    private void ApplyCameraMode()
    {
        _camera.Follow = !_follow ? null : _showTruth ? _hopper?.Body : _hopper?.MapRobot ?? _hopper?.Body;
        foreach (Storey f in _storeys) foreach (Node3D m in f.Markers) m.Visible = !_follow;
        foreach (HopperDebugView v in _views.Values) v.Controlled = _follow && ReferenceEquals(v, _hopper);
        // `godot -- --look=x,y,distance,pitch,yaw`: a fixed look at the true level (screenshots); a negative pitch looks down
        foreach (string a in OS.GetCmdlineUserArgs())
            if (a.StartsWith("--look="))
            {
                string[] v = a["--look=".Length..].Split(',');
                float F(int i) => float.Parse(v[i], System.Globalization.CultureInfo.InvariantCulture);
                if (v[0] == "unit") _camera.Follow = _hopper?.Body; // --look=unit,0,distance,pitch,yaw: along with the unit
                else
                {
                    _camera.Follow = null;
                    _camera.Target = SimConvert.ToGodot(new LeftBelow.Sim.Numerics.Vec2(F(0), F(1)), 0.6);
                }
                (_camera.Distance, _camera.PitchDeg, _camera.YawDeg) = (F(2), F(3), F(4));
                _camera.UpdateTransform();
                return;
            }
        if (_follow)
        {
            bool demoMap = OperatorView || System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--demo-map") >= 0;
            _camera.Distance = demoMap ? 3.5f : 0.7f;
            _camera.PitchDeg = demoMap ? -55f : -25f;
        }
        else
        {
            _camera.Distance = 18f;
            _camera.PitchDeg = -60f;
        }
    }

    private void UpdateHelp()
    {
        if (_help == null) return;
        _help.Text = $"Bunker seed {Seed}   (truth debug view)\n" +
                     "R / Shift+R: next / previous seed    C: ceiling " + (_showCeiling ? "on" : "off") +
                     "    G: true level and robot " + (_showTruth ? "shown" : "hidden (operator view)") +
                     "    F: camera " + (_follow ? "follows robot" : "free") + "    H: hide help\n" +
                     "Left drag: orbit    Wheel: zoom" + (_follow ? "" : "    WASD: move    Q/E: down/up") + "\n" +
                     (_follow
                         ? (Setup.Unit.Walker
                               ? "Walker: W/S forward/back   A/D sideways   Q/E: turn   Shift: run   Ctrl: crawl   G: gait (auto/crawl/trot)   H: sit up   Space+W: climb, with Shift leap   T: reset\n" +
                                 "P: pause   M: slow motion   V: dToF points (placed with the robot's own Kalman estimate)\n"
                               : "Robot: WASD/arrows hop (the way it faces)   Space: hop in place   Q/E: turn   Shift: full stride   Ctrl: gentle   T: reset   P: pause   M: slow motion\n" +
                                 "Right click on the floor: hop there (any movement key takes over)   V: dToF points (placed with the robot's own estimate)\n") +
                           "B: base station map (points / surface / both / off): built only from radio packets, drift corrected by scan matching"
                         : "Robot keys work only while the camera follows it (F)");
    }

    private StandardMaterial3D MaterialFor(int index)
    {
        if (!_materials.TryGetValue(index, out var mat))
        {
            mat = new StandardMaterial3D { AlbedoColor = SimConvert.ToColor(SimMaterials.All[index].Color), Roughness = 0.9f };
            if (index == SimMaterials.Concrete) Surfaces.Lay(mat, Surfaces.Wall);
            else if (index == SimMaterials.ConcreteFloor) Surfaces.Lay(mat, Surfaces.Floor);
            if (SimMaterials.All[index].Glows) mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            _materials[index] = mat;
        }
        return mat;
    }

    private MeshInstance3D? BuildPrim(Prim p)
    {
        if (p.Clear) return null;
        Mesh mesh;
        Basis basis;
        switch (p.Type)
        {
            case PrimType.Box:
                mesh = new BoxMesh
                {
                    // Godot box axes: X = sim x, Y = sim z, Z = sim y (the sign does not matter for a size).
                    Size = new Vector3((float)p.HalfExtents.X * 2, (float)p.HalfExtents.Z * 2, (float)p.HalfExtents.Y * 2),
                };
                basis = SimConvert.ToGodot(p.Rotation);
                break;
            case PrimType.Cylinder:
            case PrimType.Ring: // drawn solid in the debug view
                mesh = new CylinderMesh
                {
                    TopRadius = (float)p.Radius, BottomRadius = (float)p.Radius, Height = (float)p.HalfLength * 2,
                    RadialSegments = 20, Rings = 1,
                };
                // CylinderMesh runs along local Y: rotate Y onto the prim's axis.
                basis = new Basis(new Quaternion(Vector3.Up, SimConvert.ToGodot(p.Axis).Normalized()));
                break;
            case PrimType.Leaf:
                mesh = new SphereMesh { Radius = (float)p.Radius, Height = (float)p.Radius * 2 };
                basis = Basis.Identity;
                break;
            case PrimType.Chunk:
                mesh = ChunkMesh(p);
                basis = SimConvert.ToGodot(p.Rotation);
                break;
            default:
                return null;
        }
        return new MeshInstance3D
        {
            Name = p.Kind,
            Mesh = mesh,
            MaterialOverride = MaterialFor(p.Material),
            Transform = new Transform3D(basis, SimConvert.ToGodot(p.Center)),
        };
    }

    /// <summary>A broken lump: each of its faces as a fan of the corners that lie on it.</summary>
    internal static ArrayMesh ChunkMesh(Prim p)
    {
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        foreach (var (n, d) in p.MadeFaces)
        {
            var on = new List<LeftBelow.Sim.Numerics.Vec3>();
            foreach (var c in p.MadeCorners) if (System.Math.Abs(LeftBelow.Sim.Numerics.Vec3.Dot(n, c) - d) < 1e-5) on.Add(c);
            if (on.Count < 3) continue;
            var mid = LeftBelow.Sim.Numerics.Vec3.Zero;
            foreach (var c in on) mid += c * (1.0 / on.Count);
            LeftBelow.Sim.Numerics.Vec3 u = (on[0] - mid).Normalized(), v = LeftBelow.Sim.Numerics.Vec3.Cross(n, u);
            double Angle(LeftBelow.Sim.Numerics.Vec3 c) => System.Math.Atan2(LeftBelow.Sim.Numerics.Vec3.Dot(c - mid, v), LeftBelow.Sim.Numerics.Vec3.Dot(c - mid, u));
            on.Sort((a, b) => Angle(a).CompareTo(Angle(b)));
            for (int i = 1; i + 1 < on.Count; i++)
                foreach (var c in new[] { on[0], on[i + 1], on[i] }) // clockwise from outside
                {
                    verts.Add(SimConvert.ToGodot(c));
                    normals.Add(SimConvert.ToGodot(n));
                }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        var mesh = new ArrayMesh();
        if (verts.Count > 0) mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private MeshInstance3D BuildHeightfield(Terrain t)
    {
        int n = t.N;
        var verts = new Vector3[n * n];
        var normals = new Vector3[n * n];
        var colors = new Color[n * n];
        for (int iy = 0; iy < n; iy++)
            for (int ix = 0; ix < n; ix++)
            {
                int k = t.Index(ix, iy);
                double x = t.Origin + ix * t.Resolution, y = t.Origin + iy * t.Resolution;
                verts[k] = new Vector3((float)x, t.Heights[k], (float)-y);
                normals[k] = SimConvert.ToGodot(t.Normal(x, y));
                colors[k] = SimConvert.ToColor(SimMaterials.All[t.Materials[k]].Color);
            }
        var indices = new int[(n - 1) * (n - 1) * 6];
        int w = 0;
        for (int iy = 0; iy < n - 1; iy++)
            for (int ix = 0; ix < n - 1; ix++)
            {
                int k = iy * n + ix;
                // Godot treats clockwise triangles (seen from the front) as front faces.
                indices[w++] = k; indices[w++] = k + n; indices[w++] = k + 1;
                indices[w++] = k + 1; indices[w++] = k + n; indices[w++] = k + n + 1;
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        var ground = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.95f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        Surfaces.Lay(ground, Surfaces.Floor);
        return new MeshInstance3D { Name = "Heightfield", Mesh = mesh, MaterialOverride = ground };
    }

    private static void AddMarker(Storey f, Terrain t, LeftBelow.Sim.Numerics.Vec2 at, Color color, string text)
    {
        double floor = t.Height(at.X, at.Y);
        var marker = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.08f, Height = 0.16f },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = color, EmissionEnabled = true, Emission = color },
            Position = SimConvert.ToGodot(at, floor + 0.08),
        };
        f.Root.AddChild(marker);
        var label = new Label3D
        {
            Text = text, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = color, FontSize = 64, PixelSize = 0.008f, OutlineSize = 12,
            Position = SimConvert.ToGodot(at, floor + 0.35), NoDepthTest = true,
        };
        f.Root.AddChild(label);
        f.Markers.Add(marker);
        f.Markers.Add(label);
    }

    private void AddEnvironment()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.05f, 0.05f, 0.07f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.55f, 0.55f, 0.6f),
            AmbientLightEnergy = 0.6f,
        };
        _environment = env;
        AddChild(new WorldEnvironment { Environment = env });
        AddChild(_sun = new DirectionalLight3D
        {
            ShadowEnabled = true,
            RotationDegrees = new Vector3(-60, 35, 0),
            LightEnergy = 1.1f,
        });
    }
}
