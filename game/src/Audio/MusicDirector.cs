using System.Collections.Generic;
using Godot;
using LeftBelow.Sim.Play;

namespace LeftBelow.Game.Audio;

/// <summary>
/// Plays the music (game/assets/audio/ost). In the menus one piece goes round. On a run <see cref="Soundtrack"/> chooses what comes and
/// when there is silence, and <see cref="Danger"/> says how bad it is: something that stalks or attacks puts its own piece in front, and
/// what may end the run starts one of the two fast ones, which are cut on their bars: a way in, a loop, a way out. The calm piece waits
/// and goes on where it was. Made by Main and handed to the screens (no global instance). docs/AUDIO.md.
/// </summary>
public partial class MusicDirector : Node
{
    public const string Folder = "res://assets/audio/ost/";

    /// <summary>One of the fast ones: a file with the way in and the loop twice (the second one goes round), and one with the way out,
    /// which begins <see cref="Lead"/> s before the bar.</summary>
    private sealed record Fast(string Name, int BarsIn);
    /// <summary>It strikes at once: one blow, two bars of holding on.</summary>
    private static readonly Fast BlackBass = new("black_bass", 2);
    /// <summary>It creeps in over four bars while the calm piece still plays.</summary>
    private static readonly Fast RedLight = new("red_light", 4);
    private const double Bar = 60.0 / 36, Lead = 0.1;
    private const int Loop = 16, Phrase = 4;
    /// <summary>The fast ones are in D; these are not, so they are gone before its bass comes.</summary>
    private static readonly HashSet<string> OtherKey = new() { "conveyor", "hands", "lower_level" };
    /// <summary>Where the pieces of the stalker and of the attack can begin [s]: in turn.</summary>
    private static readonly float[] StalkFrom = { 0, 195, 376 }, AttackFrom = { 0, 212, 401 };

    /// <summary>A player with a level that moves in a straight line; two that cross keep the loudness.</summary>
    private sealed class Voice
    {
        public required AudioStreamPlayer Player;
        public string? Piece;
        public double Level;
        private double _to, _speed;
        public bool Leaves => _to <= 0;

        public void To(double level, double seconds) => (_to, _speed) = (level, 1 / System.Math.Max(seconds, 0.001));

        public void Step(double dt, double share = 1)
        {
            Level = Mathf.MoveToward(Level, _to, _speed * dt);
            Player.VolumeLinear = (float)(System.Math.Sqrt(Level) * System.Math.Max(share, 0));
        }
    }

    private readonly Dictionary<string, AudioStream> _streams = new();
    private readonly HashSet<string> _asked = new(), _none = new();
    private readonly Dictionary<string, float> _left = new(); // where the calm pieces were left [s]
    private Voice[] _calm = null!, _fast = null!;
    private Voice _stalk = null!, _attack = null!;
    private int _onCalm, _onFast, _stalks, _attacks;
    private Soundtrack _track = null!;
    private Threat _threat;
    private Fast? _runs;
    private bool _out, _onRun, _paused;
    private double _was, _share = 1, _shareTo = 1, _shareSpeed = 1;
    private (string Piece, float From, bool Loop, double Fade)? _due;
    private string? _then;

    /// <summary>What is played, or waits under something worse (null: silence).</summary>
    public string? Track => _due?.Piece ?? (_calm[_onCalm].Leaves ? null : _calm[_onCalm].Piece);
    /// <summary>One of the fast ones is on.</summary>
    public bool Storms => _runs is not null && !_out;
    /// <summary>For checks: says every change; and takes it to be this bad, whatever is there.</summary>
    public bool Talks { get; set; }
    public Threat? Pretended { get; set; }

    public override void _Ready()
    {
        _calm = new[] { New(), New() };
        _fast = new[] { New(), New() };
        (_stalk, _attack) = (New(), New());
        foreach (Voice v in _calm) v.Player.Finished += () => OnFinished(v);
        var rng = new RandomNumberGenerator();
        rng.Randomize();
        _track = new Soundtrack((int)rng.Randi());
    }

    private Voice New()
    {
        var p = new AudioStreamPlayer { Bus = "Music", VolumeLinear = 0 };
        AddChild(p);
        return new Voice { Player = p };
    }

    // ---------------------------------------------------------------- what the screens ask for

    /// <summary>Crosses over to a piece (no change if it already plays). It goes round, or <paramref name="then"/> follows it.</summary>
    public void Play(string piece, double fade = 2, string? then = null)
    {
        (_onRun, _then) = (false, then);
        Settle();
        if (Track != piece) Start(piece, 0, then is null, fade);
    }

    /// <summary>A run begins, or its opening scene: the first piece, then what <see cref="Follow"/> leads to. Does nothing on a run.</summary>
    public void BeginRun(bool first = false)
    {
        if (_onRun) return;
        (_onRun, _then) = (true, null);
        _left.Clear();
        foreach (string s in new[] { FileOf(BlackBass, false), FileOf(BlackBass, true), FileOf(RedLight, false), FileOf(RedLight, true), Soundtrack.HeldBreath, Soundtrack.WrongHeart }) Ask(s);
        Take(_track.Begin(first));
    }

    /// <summary>What the run looks like; between two calls <paramref name="dt"/> s of it went by.</summary>
    public void Follow(double dt, Scene scene)
    {
        // (while something worse plays the calm one waits, and so does the choice of the next)
        if (_onRun && _threat == Threat.None && !Storms && _track.Step(dt, scene) is { } c) Take(c);
    }

    /// <summary>How bad it is.</summary>
    public void Threaten(Threat t)
    {
        t = Pretended ?? t;
        if (t == _threat) return;
        if (Talks) GD.Print($"music: {t}");
        _threat = t;
    }

    /// <summary>Everything fades out.</summary>
    public void FadeOut(double fade = 1.5)
    {
        (_onRun, _then, _due) = (false, null, null);
        Settle();
        foreach (Voice v in _calm) v.To(0, fade);
    }

    /// <summary>Esc: what belongs to the danger stops with the game, the calm piece goes on.</summary>
    public void SetPaused(bool paused)
    {
        _paused = paused;
        foreach (Voice v in new[] { _fast[0], _fast[1], _stalk, _attack }) v.Player.StreamPaused = paused;
    }

    /// <summary>The run is over: no danger any more.</summary>
    private void Settle()
    {
        SetPaused(false);
        _threat = Threat.None;
        (_runs, _out) = (null, false);
        foreach (Voice v in new[] { _fast[0], _fast[1], _stalk, _attack }) v.To(0, 0.6);
        // (what waited under it goes on from as loud as it is)
        double had = System.Math.Max(_share, 0);
        foreach (Voice v in _calm) v.Level *= had * had;
        (_share, _shareTo) = (1, 1);
    }

    // ---------------------------------------------------------------- the calm ones

    private void Take(Change c)
    {
        if (c.Piece is not { } p) { Leave(c.Fade); return; }
        Start(p, c.Resume && _left.TryGetValue(p, out float at) ? at : 0, false, c.Fade);
    }

    private void Start(string piece, float from, bool loop, double fade)
    {
        if (!Ask(piece)) return;
        _due = (piece, from, loop, fade);
        if (Talks) GD.Print($"music: {piece} from {from:F0} s");
        Begin();
    }

    /// <summary>What is due begins as soon as its file is read (that happens beside the game, so the picture does not stop).</summary>
    private void Begin()
    {
        if (_due is not { } d || Stream(d.Piece, false) is not AudioStreamOggVorbis s) return;
        _due = null;
        Leave(d.Fade);
        _onCalm = 1 - _onCalm;
        Voice v = _calm[_onCalm];
        s.Loop = d.Loop;
        (v.Piece, v.Level) = (d.Piece, 0);
        v.Player.Stream = s;
        v.Player.StreamPaused = false;
        v.Player.Play(d.From);
        v.To(1, d.Fade);
    }

    private void Leave(double fade)
    {
        Voice v = _calm[_onCalm];
        if (v.Piece is { } p && v.Player.Playing && !v.Leaves) _left[p] = v.Player.GetPlaybackPosition();
        v.To(0, fade);
    }

    private void OnFinished(Voice v)
    {
        if (v.Piece is { } p) _left.Remove(p);
        v.Piece = null;
        if (v != _calm[_onCalm] || v.Leaves) return;
        v.To(0, 0.1);
        if (_onRun) { _track.Ended(); if (Talks) GD.Print("music: the piece ended"); }
        else if (_then is { } next) Play(next, 1);
    }

    private void Share(double to, double seconds) => (_shareTo, _shareSpeed) = (to, 1 / System.Math.Max(seconds, 0.001));

    // ---------------------------------------------------------------- the dangerous ones

    private static string FileOf(Fast f, bool wayOut) => f.Name + (wayOut ? "_out" : "_run");

    private void Danger()
    {
        bool big = _threat >= Threat.Closing;
        if (_runs is { } f)
        {
            // (what is mixed next: the one that takes over is laid exactly on it)
            Voice v = _fast[_onFast];
            double at = v.Player.GetPlaybackPosition(), was = _was;
            _was = at;
            if (_out)
            {
                if (big && Reached(was, at, Lead, 1) is double) Strike();
                else if (!v.Player.Playing || v.Leaves) (_runs, _out) = (null, false);
            }
            else if (_threat == Threat.Storm && f == RedLight) { if (Reached(was, at, f.BarsIn * Bar, 1) is double) Strike(); }
            else if (!big && at > (f.BarsIn + Phrase - 1) * Bar && Reached(was, at, f.BarsIn * Bar - Lead, Phrase) is double over)
            {
                Swap(FileOf(f, true), over, 0.02);
                _out = true;
                // the calm one comes back after the first bar of it
                Share(1, 10);
                _share = -Bar / 10;
            }
            else if (!v.Player.Playing) { (_runs, _out) = (null, false); Share(1, 4); }
        }
        else if (big) Strike();

        bool still = _runs is null || _out;
        Tense(_stalk, Soundtrack.HeldBreath, still && _threat == Threat.Stalked, StalkFrom, ref _stalks, 4);
        Tense(_attack, Soundtrack.WrongHeart, still && _threat == Threat.Attacked, AttackFrom, ref _attacks, 1.2);
        if (still && _threat == Threat.None && _shareTo < 1) Share(1, 6);
    }

    /// <summary>The next of the lines that lie so many bars apart from <paramref name="from"/> on was passed between the two: how far it is
    /// behind [s] (null: it was not).</summary>
    private static double? Reached(double was, double at, double from, int bars)
    {
        double l = bars * Bar, k = System.Math.Floor((at - from) / l);
        if (at < was) return at - (from + k * l); // (it went round, and that is on a bar)
        return k >= 0 && k > System.Math.Floor((was - from) / l) ? at - (from + k * l) : null;
    }

    private void Strike()
    {
        _runs = _threat == Threat.Storm ? BlackBass : RedLight;
        _out = false;
        Swap(FileOf(_runs, false), 0, _runs == BlackBass ? 0.03 : 0.2);
        // the blow cuts the calm piece off; under the other one it goes away slowly
        Share(0, _runs == BlackBass ? 0.15 : Track is { } t && OtherKey.Contains(t) ? 1.6 * Bar : 4 * Bar);
    }

    private void Swap(string piece, double from, double fade)
    {
        _fast[_onFast].To(0, fade);
        if (Stream(piece, true) is not AudioStreamOggVorbis s) return;
        _onFast = 1 - _onFast;
        Voice v = _fast[_onFast];
        s.Loop = !piece.EndsWith("_out");
        s.LoopOffset = s.Loop ? (_runs!.BarsIn + Loop) * Bar : 0;
        (v.Piece, v.Level) = (piece, from > 0 ? 0 : 1); // (a blow has to be there with its first sample)
        v.Player.Stream = s;
        v.Player.VolumeLinear = (float)v.Level;
        v.Player.Play((float)from);
        v.To(1, fade);
        _was = from;
        if (Talks) GD.Print($"music: {piece} from {from:F3} s");
    }

    private void Tense(Voice v, string piece, bool on, float[] from, ref int times, double fade)
    {
        if (on && (v.Leaves || !v.Player.Playing))
        {
            if (!v.Player.Playing && Stream(piece, true) is AudioStreamOggVorbis s)
            {
                s.Loop = true;
                v.Player.Stream = s;
                v.Player.Play(from[times++ % from.Length]);
                if (Talks) GD.Print($"music: {piece}");
            }
            v.To(1, fade);
            Share(0, fade);
        }
        else if (!on && !v.Leaves) v.To(0, _threat > Threat.Attacked ? 0.4 : 4);
    }

    // ---------------------------------------------------------------- files

    private static string PathOf(string piece) => Folder + piece + ".ogg";

    /// <summary>Has a file read beside the game. False: there is none.</summary>
    private bool Ask(string piece)
    {
        if (_streams.ContainsKey(piece) || _asked.Contains(piece)) return true;
        if (_none.Contains(piece)) return false;
        if (!ResourceLoader.Exists(PathOf(piece))) { GD.Print($"music '{piece}' has no file yet"); _none.Add(piece); return false; }
        ResourceLoader.LoadThreadedRequest(PathOf(piece));
        _asked.Add(piece);
        return true;
    }

    /// <summary>The file, if it was read; or at once, however long that takes.</summary>
    private AudioStream? Stream(string piece, bool atOnce)
    {
        if (_streams.TryGetValue(piece, out AudioStream? there)) return there;
        if (!Ask(piece)) return null;
        if (!atOnce && ResourceLoader.LoadThreadedGetStatus(PathOf(piece)) == ResourceLoader.ThreadLoadStatus.InProgress) return null;
        _asked.Remove(piece);
        if (ResourceLoader.LoadThreadedGet(PathOf(piece)) is not AudioStream s) { GD.PushError($"music '{piece}' cannot be read"); _due = null; return null; }
        // (the long ones are some megabytes each: only the last few stay)
        if (_streams.Count > 12) foreach (string k in new List<string>(_streams.Keys)) if (k != Track && !k.EndsWith("_run") && !k.EndsWith("_out") && k is not (Soundtrack.HeldBreath or Soundtrack.WrongHeart)) _streams.Remove(k);
        return _streams[piece] = s;
    }

    public override void _Process(double delta)
    {
        Begin();
        if (!_paused) Danger();
        // (a slow picture must not make a jump of a fade)
        double dt = System.Math.Min(delta, 0.1);
        _share = Mathf.MoveToward(_share, _shareTo, _shareSpeed * dt);
        foreach (Voice v in _calm)
        {
            v.Step(dt, _share);
            v.Player.StreamPaused = _share <= 0;
            if (v.Level <= 0 && v.Leaves && v.Player.Playing && !v.Player.StreamPaused) v.Player.Stop();
        }
        if (_paused) return;
        foreach (Voice v in new[] { _fast[0], _fast[1], _stalk, _attack })
        {
            v.Step(dt);
            if (v.Level <= 0 && v.Leaves && v.Player.Playing) v.Player.Stop();
        }
    }
}
