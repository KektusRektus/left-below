using System.Collections.Generic;
using Godot;

namespace LeftBelow.Game.Audio;

/// <summary>
/// Plays named sound cues. A cue <c>hop_land</c> is the file <c>hop_land.wav</c> (or .ogg / .mp3) in one of the
/// folders under <c>res://assets/audio/</c> (robot, terminal, world, ui); numbered variants <c>hop_land_01.wav</c>,
/// <c>hop_land_02.wav</c>... are picked at random. A cue whose file does not exist yet is silently skipped (printed
/// once), so the game can call cues before the sounds are made. Which bus a cue goes to (volume groups: Music, Ambience, Sfx, Ui) is in <see cref="Cues"/>.
/// One bank is made by Main and handed to the scenes that need it (no global instance).
/// See docs/AUDIO.md for the cue list and how to add a sound.
/// </summary>
public partial class SoundBank : Node
{
    /// <summary>Every cue the game calls, with its bus and a short note for whoever makes the sound.</summary>
    public static readonly (string Cue, string Bus, string Note)[] Cues =
    {
        ("ui_move", "Ui", "menu: an option changes (short relay click)"),
        ("ui_confirm", "Ui", "menu: deploy pressed (heavier switch)"),
        ("rain_loop", "Ambience", "intro: steady rain outside the APC (seamless loop)"),
        ("wind_loop", "Ambience", "intro: low wind over the field (seamless loop)"),
        ("engine_idle_loop", "Ambience", "intro: the APC's diesel idling (seamless loop)"),
        ("hatch_open", "Sfx", "intro: the roof hatch is pushed open"),
        ("hatch_close", "Sfx", "intro: the hatch slams shut, rain goes muffled"),
        ("hop_land", "Sfx", "intro: the robot lands a hop (3D, at the robot)"),
        ("door_creak", "Sfx", "intro: the wrecked bunker door moves as the robot passes"),
        ("screen_on", "Sfx", "intro: the operator's screen hums up"),
        ("ui_deny", "Ui", "a command that cannot be done"),
        ("thunder", "Ambience", "intro: thunder somewhere"),
        ("drive_wheels_loop", "Sfx", "rover: motors (loop, pitch and level follow the speed)"),
        ("drive_tracks_loop", "Sfx", "tracks: motors and links (loop)"),
        ("drive_walker_loop", "Sfx", "walker: crawl (loop; the footfalls are apart)"),
        ("drive_trot_loop", "Sfx", "walker: trot (loop)"),
        ("drive_hexapod_loop", "Sfx", "hexapod: walks (loop)"),
        ("drive_biped_loop", "Sfx", "biped: walks (loop)"),
        ("drive_heavy_loop", "Sfx", "heavy walker: walks (loop)"),
        ("drive_get_up_loop", "Sfx", "a legged unit tries to get up (loop)"),
        ("drive_rotors_loop", "Sfx", "scout: rotors (loop)"),
        ("ratchet_loop", "Sfx", "hopper: winds its spring (loop)"),
        ("lidar_loop", "Sfx", "the lidar spins (loop)"),
        ("step", "Sfx", "the walker puts a foot down"),
        ("step_hexapod", "Sfx", "the hexapod does"),
        ("step_biped", "Sfx", "the biped does"),
        ("step_heavy", "Sfx", "a heavy unit puts a foot down"),
        ("hop_jump", "Sfx", "the hopper jumps"),
        ("fall", "Sfx", "the unit falls over"),
        ("hit", "Sfx", "a creature hits the unit"),
        ("servo_strain", "Sfx", "the unit gets up"),
        ("relay_deploy", "Sfx", "a relay is put down: latch, spring, the mast goes up"),
        ("mine_armed", "Sfx", "a mine set down goes live"),
        ("blast", "Sfx", "an explosion near the unit"),
        ("blast_far", "Sfx", "an explosion elsewhere in the bunker"),
        ("shot", "Sfx", "the shotgun"),
        ("gun_reload", "Sfx", "the shotgun's autoloader: bolt back, case out, next shell, bolt home"),
        ("launcher_reload", "Sfx", "the grenade launcher turns to the next one"),
        ("turret_feed", "Sfx", "the turret's belt moves on, after each round"),
        ("turret_deploy", "Sfx", "the turret unfolds"),
        ("turret_stow", "Sfx", "the turret folds away"),
        ("gun_arm", "Sfx", "a weapon is armed (first press)"),
        ("gun_empty", "Sfx", "a weapon with nothing in it"),
        ("flame_ignite", "Sfx", "the flamethrower's valve and spark"),
        ("switch", "Sfx", "a heavy switch (the siren)"),
        ("decoy_deploy", "Sfx", "a decoy is put down"),
        ("mine_deploy", "Sfx", "a mine is set up"),
        ("charge_set", "Sfx", "a breaching charge is set"),
        ("fibre_release", "Sfx", "the fibre spool lets go"),
        ("patch_start", "Sfx", "the unit starts to repair itself"),
        ("posture", "Sfx", "sit up, stand, land, another gait"),
        ("arm_unfold", "Sfx", "the manipulator unfolds"),
        ("dock_lock", "Sfx", "a small unit is clamped on the carrier"),
        ("dock_release", "Sfx", "a small unit is let go"),
        ("deploy", "Sfx", "start: the ramp comes down, the unit is let out"),
        ("deploy_heavy", "Sfx", "start: the same for a heavy unit"),
        ("deploy_scout", "Sfx", "start: the scout's case opens"),
        ("deploy_hopper", "Sfx", "start: the hopper is wound and set down"),
        ("turret_shot", "Sfx", "the turret fires"),
        ("turret_loop", "Sfx", "the turret watches (loop)"),
        ("flame_loop", "Sfx", "the flamethrower burns (loop)"),
        ("siren_loop", "Sfx", "the siren (loop)"),
        ("chirp", "Sfx", "the sounder chirps"),
        ("launch", "Sfx", "the grenade launcher fires"),
        ("throw", "Sfx", "the unit throws a flashbang"),
        ("breach", "Sfx", "a breaching charge goes off"),
        ("flashbang", "Sfx", "a flashbang goes off"),
        ("clank", "Sfx", "a grenade bounces"),
        ("decoy_chirp", "Sfx", "a decoy calls"),
        ("strobe_fire", "Sfx", "the strobe fires and recharges"),
        ("tripwire", "Sfx", "a tripwire is pulled"),
        ("arm_loop", "Sfx", "the manipulator works (loop)"),
        ("driver_loop", "Sfx", "the dismantling arm's driver turns (loop, pitch follows the speed)"),
        ("grinder_loop", "Sfx", "its cutting disc runs (loop)"),
        ("grinder_cut_loop", "Sfx", "the disc cuts steel (loop, level follows how much)"),
        ("saw_loop", "Sfx", "the concrete saw's chain runs (loop)"),
        ("saw_cut_loop", "Sfx", "the chain cuts a wall (loop)"),
        ("saw_jam", "Sfx", "the chain catches on a reinforcing bar"),
        ("hammer_loop", "Sfx", "the hammer on concrete (loop)"),
        ("concrete_cracks", "Sfx", "a crack runs through the block under the hammer"),
        ("mesh_falls", "Sfx", "the rear mesh of a wall goes over"),
        ("screw_out", "Sfx", "a screw is out and falls"),
        ("cut_through", "Sfx", "a weld or a seam is cut through"),
        ("motor_trip", "Sfx", "a tool got too hot and switched itself off"),
        ("shears_close", "Sfx", "the shears close on a bar"),
        ("bar_cut", "Sfx", "a reinforcing bar is cut"),
        ("cable_tear", "Sfx", "a cable is torn out"),
        ("part_out", "Sfx", "a part comes out of its seat"),
        ("fuse_in", "Sfx", "a fuse goes into its clips"),
        ("isolator", "Sfx", "a machine's isolator is pulled"),
        ("drawer", "Sfx", "a drawer of a filing cabinet runs out"),
        ("clatter", "Sfx", "a cover or a loose part lands on the floor"),
        ("wall_gives", "Sfx", "the block in a bricked-up doorway comes loose"),
        ("wall_falls", "Sfx", "it falls over"),
        ("locker_falls", "Sfx", "what stood behind it falls over"),
        ("door_power", "Sfx", "a door gets its current back"),
        ("pickup", "Sfx", "something lands in the basket"),
        ("paper", "Sfx", "a sheet of paper is turned"),
        ("snip", "Sfx", "a trip wire is cut"),
        ("charge_beep", "Sfx", "a breaching charge counts down"),
        ("lift", "Sfx", "the freight lift starts and stops"),
        ("door_wheel", "Sfx", "the arm turns a door's wheel"),
        ("door_open", "Sfx", "bolts back, a steel door swings open"),
        ("door_close", "Sfx", "a steel door swings shut, bolts home"),
        ("collapse", "Sfx", "a door or barricade comes down"),
        ("ceiling_crack", "Sfx", "the ceiling gives a warning: ticks, sand"),
        ("ceiling_fall", "Sfx", "a piece of the ceiling lands, the bunker answers"),
        ("duct_fall", "Sfx", "a length of air duct comes down"),
        ("stinger_attack", "Music", "for the operator: something attacks (rare: Stingers)"),
        ("stinger_sight", "Music", "for the operator: a picture has something in it that should not be there"),
        ("stinger_low", "Music", "for the operator: the first of the dead, a call nobody made"),
        ("bunker_loop", "Ambience", "the bunker's air (loop)"),
        ("vent_loop", "Ambience", "a draught that moans (loop)"),
        ("water_loop", "Ambience", "leaking water, near puddles (loop)"),
        ("gas_loop", "Ambience", "leaking gas, in it (loop)"),
        ("anomaly_loop", "Ambience", "near a magnetic or radio anomaly (loop)"),
        ("drip", "Ambience", "a drop, now and then"),
        ("groan", "Ambience", "steel under load, now and then"),
        ("pipe_knock", "Ambience", "something knocks on a pipe, rarely"),
        ("thud_far", "Ambience", "a thud a few rooms away, rarely"),
        ("rubble", "Ambience", "crumbs of concrete, now and then"),
        ("whisper", "Sfx", "the place where voices are heard"),
        ("thing_step", "Sfx", "a stalker walks"),
        ("thing_idle", "Sfx", "a stalker is close: its fan"),
        ("thing_spool", "Sfx", "a stalker starts to follow the unit"),
        ("thing_charge", "Sfx", "a stalker attacks"),
        ("thing_dies", "Sfx", "a machine goes down"),
        ("loader_step", "Sfx", "a loader walks"),
        ("loader_horn", "Sfx", "a loader's buzzer and beeper"),
        ("ticks_loop", "Sfx", "ticks (loop)"),
        ("ticks_dies", "Sfx", "a tick goes"),
        ("vent_rattle", "Sfx", "something goes through the ventilation"),
        ("rigger_step", "Sfx", "a few clamps on the ceiling"),
        ("rigger_run", "Sfx", "a rigger runs"),
        ("rigger_ratchet", "Sfx", "a rigger's drum: it hangs near, or was seen"),
        ("rigger_dies", "Sfx", "a rigger goes down"),
        ("rigger_drop", "Sfx", "a rigger lets itself fall"),
        ("sentry_challenge", "Sfx", "a sentry asks who is there"),
        ("sentry_shot", "Sfx", "a sentry fires a round"),
        ("sentry_turn", "Sfx", "a sentry's head turns"),
        ("sentry_dies", "Sfx", "a sentry goes down"),
        ("steam", "Sfx", "a split pipe blows off"),
        ("zap", "Sfx", "a shock from live water"),
        ("smoulder_loop", "Ambience", "smouldering cable, in the smoke (loop)"),
        ("bones", "Sfx", "a body is moved"),
        ("terminal_loop", "Ui", "the terminal hums (loop)"),
        ("static_loop", "Ui", "the link gets bad (loop)"),
        ("link_lost", "Ui", "no link"),
        ("link_back", "Ui", "link restored"),
        ("alarm_link", "Ui", "the link gets weak, or is gone"),
        ("alarm_sentry", "Ui", "a sentry waits for an answer"),
        ("alarm_battery", "Ui", "battery under a quarter"),
        ("alarm_battery_critical", "Ui", "battery under a tenth"),
        ("alarm_damage", "Ui", "the unit is hit"),
        ("alarm_damage_critical", "Ui", "the unit is nearly gone"),
        ("alarm_unit_lost", "Ui", "the unit is destroyed"),
        ("alarm_fallen", "Ui", "the unit is down"),
        ("alarm_trapped", "Ui", "the unit is caught"),
        ("alarm_gas", "Ui", "gas"),
        ("alarm_gas_critical", "Ui", "enough gas to blow up"),
        ("alarm_radiation", "Ui", "radiation"),
        ("alarm_radiation_critical", "Ui", "too much of it"),
        ("alarm_magnetic", "Ui", "the heading cannot be trusted"),
        ("alarm_contact", "Ui", "the radar sees something move"),
        ("alarm_contact_close", "Ui", "it is close"),
        ("still_in", "Ui", "a still has arrived"),
        ("geiger", "Ui", "one count"),
        ("signal_beep", "Ui", "a transmitter that is looked for: quicker the stronger it is"),
        ("glitch", "Ui", "radiation upsets the unit"),
    };

    private static readonly string[] Extensions = { ".wav", ".ogg", ".mp3" };
    private static readonly string[] Folders = { "robot/", "terminal/", "world/", "ui/", "" };
    private readonly Dictionary<string, List<AudioStream>> _streams = new();
    private readonly RandomNumberGenerator _pick = new() { Seed = 1 };
    private readonly Dictionary<string, Node> _loops = new();

    /// <summary>Cues that are left out (a film: <c>mute groan thud_far</c>).</summary>
    public HashSet<string> Muted { get; } = new();

    /// <summary>The audio file of <paramref name="cue"/> (a random variant if there are several), or null if nobody
    /// made it yet.</summary>
    public AudioStream? Stream(string cue)
    {
        if (Muted.Contains(cue)) return null;
        if (!_streams.TryGetValue(cue, out List<AudioStream>? found))
        {
            found = new List<AudioStream>();
            if (Find(cue) is { } single) found.Add(single);
            for (int i = 1; i <= 12; i++)
                if (Find($"{cue}_{i:D2}") is { } v) found.Add(v);
            if (found.Count == 0) GD.Print($"sound cue '{cue}' has no file yet (res://assets/audio/<folder>/{cue}.wav)");
            _streams[cue] = found;
        }
        return found.Count == 0 ? null : found[_pick.RandiRange(0, found.Count - 1)];
    }

    private static AudioStream? Find(string name)
    {
        foreach (string folder in Folders)
            foreach (string ext in Extensions)
            {
                string path = "res://assets/audio/" + folder + name + ext;
                if (!ResourceLoader.Exists(path)) continue;
                var s = GD.Load<AudioStream>(path);
                if (s is AudioStreamOggVorbis ogg && name.EndsWith("_loop")) ogg.Loop = true; // no import setting to forget
                return s;
            }
        return null;
    }

    public static string BusOf(string cue)
    {
        foreach (var c in Cues) if (c.Cue == cue) return c.Bus;
        return "Sfx";
    }

    /// <summary>Plays a cue once: flat (UI, inside the head) or at a point in a 3D scene under <paramref name="parent"/>.</summary>
    public void Play(string cue, float volumeDb = 0, Node3D? parent = null, Vector3? at = null)
    {
        if (Stream(cue) is not { } s) return;
        if (parent is not null)
        {
            var p3 = new AudioStreamPlayer3D { Stream = s, Bus = BusOf(cue), VolumeDb = volumeDb, Position = at ?? Vector3.Zero };
            parent.AddChild(p3);
            p3.Finished += p3.QueueFree;
            p3.Play();
            return;
        }
        var p = new AudioStreamPlayer { Stream = s, Bus = BusOf(cue), VolumeDb = volumeDb };
        AddChild(p);
        p.Finished += p.QueueFree;
        p.Play();
    }

    /// <summary>Starts a looping cue (ambience) unless it already runs. Make the file loop on import (Loop on in
    /// the Import dock).</summary>
    public void StartLoop(string cue, float volumeDb = 0)
    {
        if (_loops.ContainsKey(cue) || Stream(cue) is not { } s) return;
        var p = new AudioStreamPlayer { Stream = s, Bus = BusOf(cue), VolumeDb = volumeDb };
        AddChild(p);
        p.Play();
        _loops[cue] = p;
    }

    /// <summary>Changes a running loop's volume over <paramref name="seconds"/> (e.g. rain muffled when the hatch shuts).</summary>
    public void FadeLoop(string cue, float volumeDb, double seconds)
    {
        if (_loops.TryGetValue(cue, out Node? n) && n is AudioStreamPlayer p)
            CreateTween().TweenProperty(p, "volume_db", volumeDb, seconds);
    }

    public void StopLoop(string cue)
    {
        if (!_loops.Remove(cue, out Node? n)) return;
        n.QueueFree();
    }

    public void StopAllLoops()
    {
        foreach (Node n in _loops.Values) n.QueueFree();
        _loops.Clear();
    }
}
