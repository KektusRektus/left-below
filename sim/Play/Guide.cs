using System.Collections.Generic;
using LeftBelow.Sim.Design;
using LeftBelow.Sim.Missions;

namespace LeftBelow.Sim.Play;

/// <summary>What a box of the tree is good for and how to work it, in the operator's words: shown when it is unlocked, and in
/// the tree at any time.</summary>
/// <param name="What">What it does.</param>
/// <param name="How">How to use it, with the keys.</param>
public sealed record Guide(string What, string How)
{
    public static Guide Of(Tech t) => All.TryGetValue(Key(t), out Guide? g) ? g : new Guide(t.Note, "");

    /// <summary>All steps of a thing share one text.</summary>
    public static string Key(Tech t) => t.Kind switch { TechKind.Upgrade or TechKind.Tuning => t.Of, TechKind.Slot => "team", TechKind.Firmware => "firmware", _ => t.Id };

    /// <summary>The jobs clients offer only to somebody who has this.</summary>
    public static IReadOnlyList<string> Opens(Tech t) => t.Id switch
    {
        PartCatalogue.Camera => new[] { "photographic evidence" },
        PartCatalogue.Laser or PartCatalogue.Lidar => new[] { "survey" },
        PartCatalogue.Arm => new[] { "recovery of a disabled unit", "flight recorder" },
        PartCatalogue.Shotgun or PartCatalogue.Autoloader or PartCatalogue.Flamer or PartCatalogue.Launcher or PartCatalogue.Turret or PartCatalogue.Mine => new[] { "clearing a level" },
        "geiger" or "environment" or "magnetometer" => new[] { "hazard logging on signal jobs" },
        _ => System.Array.Empty<string>(),
    };

    public static readonly IReadOnlyDictionary<string, Guide> All = new Dictionary<string, Guide>
    {
        ["hopper"] = new("A one-legged jumper. Clears steps and rubble that stop wheels. Carries 30 g.", "W A S D hops that way on the screen, a right click on the map sends it there. C turns it once around to fill in the map. Every landing is heard."),
        ["rover"] = new("Four wheels and room for equipment. Quick and quiet, with a long range.", "W A S D drives, Q and E turn, CTRL creeps. Steps over 3 cm stop it. N sends it back along its own track."),
        ["scout"] = new("A drone. Sees a whole level in minutes and lasts ten.", "H lands and takes off. I lets it explore by itself and come back. It can be heard everywhere. O docks it on a large unit, where it recharges."),
        ["tracks"] = new("Crosses rubble and wide gaps and does not mind recoil. Slow and loud.", "Drives like the rover. One small unit can ride on it: load it in the depot under BERTHS, O releases and docks."),
        ["walker"] = new("Four legs. Climbs steps, fits through narrow gaps, gallops down a clear corridor, gets up by itself.", "W walks, SHIFT runs and does not slow down for low things: faster, but it can fall. CTRL crawls. SPACE + W climbs a high obstacle, with SHIFT it leaps up. At an edge the same keys jump down. CTRL + SHIFT forces a step it refuses. G keeps one gait, H raises it."),
        ["biped"] = new("Two legs and a high viewpoint. The fastest of all when it sprints. Sees over furniture, fits through any door. Falls when pushed.", "W and S walk, A and D turn, SHIFT sprints, CTRL creeps. It cannot step sideways. Keep it away from anything that shoves."),
        ["heavy"] = new("A large quadruped. Survives a mine and carries more than anything else.", "Drives like the walker, SHIFT, CTRL and SPACE included. Two small units can ride on it: load them in the depot under BERTHS, O releases and docks. It does not fit through every gap."),
        ["hexapod"] = new("Six legs, always three on the floor. Very stable and strong, but wide and slow.", "W A S D walks, Q and E turn, CTRL creeps, H raises it. SPACE + W clambers over a high obstacle, with wall feet up any wall. One small unit can ride on it: load it in the depot under BERTHS, O releases and docks."),

        ["firmware"] = new("An update for the arms: they do this job by themselves, faster than by hand.", "First do it by hand often enough: R, manual arm, or a job marked \"by hand\". Then buy the update here. After that R does it alone."),
        [PartCatalogue.Camera] = new("Sends a still every few seconds and puts boxes round what it recognises.", "Runs by itself. PGUP and PGDN tilt it with the sensors and weapons, F10 enlarges the picture, F6 sets how often. Its light can be seen, and pictures cost data."),
        [PartCatalogue.Lidar] = new("Spins and maps 10 m all round, up and down as well. The map holds together better with one.", "Runs by itself. With an arm aboard it stands at the back, and the arm hides a part of its view. Settings under F6."),
        [PartCatalogue.Laser] = new("Sweeps a line of light over whatever stands ahead. Hundreds of points in a few seconds.", "Stand still, face the target, press Z. Z again stops it. Needs the camera to read the line."),
        ["thermal"] = new("A coarse picture of heat. Machines that run are warm, those that wait are not.", "Runs by itself, needs no light. The picture is in the INSTRUMENTS panel. F6 doubles its resolution."),
        ["sonar"] = new("Distance to the nearest thing ahead by sound. Also finds wires, roots and glass.", "Runs by itself. When it reads less than the dToF, something thin is in the way: stop and look."),
        ["rangefinder"] = new("One laser beam straight ahead, up to 40 m.", "Runs by itself. Turn slowly and read off how long a corridor is before going in."),
        ["wallradar"] = new("Looks into a wall: how thick it is, and whether there is a room behind.", "Runs by itself. Drive up to a wall, closer than 0.9 m, and look at it straight. ROOM BEHIND: a saw gets through there. ROCK BEHIND: look for another place. WEAK: bricks, cut much faster. It also says when something stands on the other side."),
        ["microphone"] = new("The only way to hear anything from down there. Also shows where footsteps come from.", "Stand still and wait: its own drive drowns everything. Blue lines on the map point to the sound."),
        ["radar"] = new("Shows what moves, through thin walls too.", "Stand still. Each target is drawn on the map with its speed. A single short echo may be nothing."),
        [PartCatalogue.Sounder] = new("One loud chirp and the whole room is on the map, through smoke and dust.", "8 sends the chirp, then it charges. Everything on the level hears it."),
        ["magnetometer"] = new("Strength of the magnetic field. High values turn the gyro and bend the map.", "Runs by itself, marks bad places in purple. Drive around them, or take relays as fixed points."),
        ["environment"] = new("Temperature, humidity, pressure and explosive gas.", "Runs by itself but reacts slowly, so approach slowly. Above 80 % no flash, no shot, no flame."),
        ["geiger"] = new("Radiation dose rate. Radiation puts grain in pictures and upsets electronics.", "Runs by itself, marks the dose in green. Counts rise well before it gets dangerous: turn back there."),

        [PartCatalogue.Relay] = new("Passes the radio on behind walls. Without signal a unit is on its own.", "X drops one where the unit stands. Best at a corner, before the signal is gone. A hopper lifts two, others have a rack. U at the entry restocks them, and those dropped stay in the bunker for next time."),
        ["relays"] = new("More relays in the rack of every larger unit.", "Two more per step. A hopper has no rack."),
        [PartCatalogue.Fibre] = new("A thread behind the unit: perfect link, no limit on data, and other units use it too.", "Unrolls by itself. Do not go round in circles, doors and machines cut it. 7 puts the end down or takes it again: an end on the floor is as good as the entry antenna. A ride down takes 8 m. It stays below, so every run needs a new one."),
        ["spool"] = new("Longer spools of fibre and of power cable.", "30 m more per step."),
        [PartCatalogue.Cable] = new("A power cable behind a heavy unit: the unit uses no battery, and others charge beside it.", "Unrolls by itself, Shift+7 puts the end down or takes it again. Units that fold within 1.5 m of the end charge 0.8 % a second, batteries in their baskets too. Only for tracks, the hexapod and the heavy unit. It stays below, so every run needs a new one."),
        ["wallfeet"] = new("Hooks and suction in every foot: a hexapod walks up walls and along them.", "Walk up to a wall, SPACE + W. On the wall W A S D and Q E work as on the floor, and it holds on when you let go. Power draw is about 2.6 times higher there. A hard blow tears it off."),
        ["reconnector"] = new("Connects a spool to the end of another one, also of one from an earlier run.", "Drive to the end on the floor, R, connect. If a line is already in the bunker, a new spool stays closed until it is connected. After a cut the rest on the spool is not lost."),
        [PartCatalogue.Arm] = new("Opens doors, picks up salvage, cuts trip wires, tows and rights other units.", "R lists everything in reach, B what is in the basket, the keys INS to PGDN choose. Stand facing the thing, half a metre away. What is in the basket is paid at the entry. Batteries, repairs and loading are done by hand at first: the unit holds out a tray, follow the brackets in the picture. The arm hides a part of what the lidar sees."),
        [PartCatalogue.Rig] = new("Takes machines apart for the parts inside. It has a gripper, a driver, a grinder and cutters, which also cut vines and chair legs.", "Park at a machine, R, manual control. Keys 1 to 4 or TAB change the tool, the mouse leads it, the wheel pushes it in, the left button starts it. The brackets in the picture show where. Make it safe first: pull the isolator, valve, brake or safety pin, then cut. Done by hand three times, it can learn to do it by itself: see firmware in the tech tree. It does not open doors."),
        [PartCatalogue.Saw] = new("Cuts a way through any wall that has a room behind it, and cuts up everything that stands about. Everything on the level hears it.", "Park half a metre before the wall, square to it, R, manual control. The wall scanner tells whether there is a room behind. Hold the left button and lead the saw along the red line: it runs out and presses by itself. When the chain catches on a bar, let go. Then 2, the shears, for the bars, and 3, the hammer, for the red crosses. The concrete falls apart. In a thick wall a second mesh is left at the back: drive into the opening and cut it. The shears also cut rebar traps, each bar twice, and vines. Everything that stands about can be cut the same way, wherever you like: the red line shows where the saw would go. Middle button turns it upright or level, CTRL + wheel tilts it. What nothing holds falls: wood goes to pieces, steel stays whole. The shears snip a chair or bed leg. Never saw into gas bottles or ammunition. Practised by hand, it can learn to do it by itself: see firmware in the tech tree."),
        ["basket"] = new("A bigger basket for every arm.", "0.8 kg more per step. Weight still slows the unit down."),
        ["pack_s"] = new("Spare batteries for a hopper or a scout, changed below.", "Pack them under BASKET, the unit needs an arm. Below, B opens the basket: choose the battery, then the unit beside it. The empty one goes into the basket."),
        ["pack_m"] = new("Spare batteries for a walker, a rover or a biped.", "B opens the basket. The unit can change its own battery too, standing still. Put empty ones down to make room, R picks them up again."),
        ["pack_l"] = new("Spare batteries for tracks, a hexapod or a heavy unit.", "0.6 kg each. One arm can keep a whole team running, and it wakes a unit whose battery is flat."),
        ["ammo"] = new("Ammunition for every weapon the depot has, in the basket of an arm.", "Pack it under BASKET. Below, B opens the basket: choose it, then the unit it is for. It shares the room with salvage."),
        ["hands"] = new("Every arm works faster.", "Doors, wires and salvage take a third less time per step."),
        [PartCatalogue.Utility] = new("Patches and a spare cell: one repair and recharge below.", "J repairs the unit itself, standing still. With an arm, R repairs others as well."),
        [PartCatalogue.Charge] = new("Blows doors, barricades and bricked-up doorways open.", "6 sets it down where the unit stands and there are 8 s to get behind a wall. Everything wakes up."),

        [PartCatalogue.Strobe] = new("A flash that stops what hunts by eye. For a few seconds.", "L fires it, within 4 m, facing the thing. Then 6 s to charge. Never in gas."),
        [PartCatalogue.Decoy] = new("Chirps for a minute and draws them away.", "1 drops it. It starts after 3 s. Leave in the other direction."),
        [PartCatalogue.Siren] = new("Keeps them at a distance as long as it sounds.", "4 switches it on and off. The whole level then knows where the unit is, and it drains the battery."),
        [PartCatalogue.Flashbang] = new("A strobe that is thrown.", "9 throws it ahead, it goes off after 1.6 s. Blinds everything that sees it."),
        [PartCatalogue.Launcher] = new("Three grenades, dangerous to everything.", "0 arms it, 0 again fires, where the unit faces. They need 1.2 m of flight to arm. Splinters hit your own units too."),
        [PartCatalogue.Shotgun] = new("One shell. At close range it is enough for most of them.", "K arms it, K again fires. Aim by turning the unit, PGUP and PGDN aim up and down. The recoil can topple light ones. Clearing jobs refill it at the entry."),
        [PartCatalogue.Autoloader] = new("Five shells in place of one.", "K arms it, K again fires, 1.6 s between shots. Heavier than the single one."),
        [PartCatalogue.Turret] = new("Aims and fires by itself at what comes within 6 m.", "5 switches it on. 24 rounds, about ten for a stalker. It draws power all the time it watches."),
        [PartCatalogue.Flamer] = new("One burst of fire, 2.6 m far. Little survives it.", "3 arms it, 3 again fires for 2.5 s. Never in gas."),
        [PartCatalogue.Mine] = new("Covers a corridor while the unit works elsewhere.", "2 sets it down facing where the unit faces, live after 4 s. It does not know its own side."),

        ["cells"] = new("More charge for one machine.", "Research opens the step, then fit it to a machine in the depot under TEAM. It stays with that machine, also when it is lost and recovered."),
        ["plating"] = new("A stronger hull for one machine.", "Research opens the step, then fit it to a machine in the depot under TEAM. Hits, falls and blasts take less off it."),
        ["drive"] = new("A faster drive for one machine.", "Research opens the step, then fit it to a machine in the depot under TEAM. Faster also means more power and longer stopping."),
        ["economy"] = new("A drive that takes less power, for one machine.", "Research opens the step, then fit it to a machine in the depot under TEAM. Worth most on heavy and slow ones."),
        ["quiet"] = new("Less noise from one machine.", "Research opens the step, then fit it to a machine in the depot under TEAM. Noise wakes the level: a quiet one gets further."),
        ["team"] = new("One more machine in every run.", "Add it in the depot under TEAM. Units pass the radio on for each other. TAB switches between them."),
    };
}

/// <summary>The depot's test lab: one empty bunker with breakers of every kind and a thing of every sort to work on, for trying the arms by hand. Nothing lives there and
/// nothing is won or lost.</summary>
public static class Lab
{
    public const int Seed = 118; // (a hall of 8 x 6.5 m close to the way in takes most of it)
    /// <summary>One on tracks for each arm there is, and one on legs with the saw.</summary>
    public static readonly PlaySetup Ground = new PlaySetup(Seed, Difficulty.Empty, DebrisLevel.Light, BunkerSize.Small)
    {
        Floors = 1, Target = 0, Return = true, Hazards = HazardLevel.None, Pits = PitLevel.None, Fauna = Fauna.Stalkers, Unrest = false, Haunted = false, Falls = false, Dressing = 0, Doors = 0, Salvage = 0, Kind = JobKind.Lab, Works = false,
    }.With(new[]
    {
        new Crew(UnitKind.Tracks, Pack.Of("camera", "microphone", "arm")), new Crew(UnitKind.Tracks, Pack.Of("camera", "saw")) { Name = "Tracked saw" },
        new Crew(UnitKind.Tracks, Pack.Of("camera", "microphone", "rig")) { Name = "Rig" }, new Crew(UnitKind.Heavy, Pack.Of("camera", "microphone", "saw", "wallradar")) { Name = "Saw" },
    });
}

/// <summary>The depot's training ground.</summary>
public static class Drill
{
    public const int Id = -1, Pay = 60;
    /// <summary>A small and nearly empty bunker, always the same one.</summary>
    public const int Seed = 23; // (its entrance hall has room for all of it)
    /// <summary>What the depot lends for it, whoever's units stand there: it does not fall over, sees all round, has a camera and hears.</summary>
    public static readonly Crew Loan = new(UnitKind.Tracks, Pack.Of("camera", "microphone")) { Name = "Trainer" };
    public static readonly Place Ground = new(Id, "Training site", Region.Depot + new Numerics.Vec2(-1.1, -1.4), new PlaySetup(Seed, Difficulty.Empty, DebrisLevel.Light, BunkerSize.Small)
    {
        Floors = 1, Target = 0, Return = true, Hazards = HazardLevel.None, Pits = PitLevel.None, Fauna = Fauna.Stalkers, Unrest = false, Haunted = false, Falls = false, Dressing = 0.5, Doors = 0, Salvage = 3, Kind = JobKind.Training,
    });
}
