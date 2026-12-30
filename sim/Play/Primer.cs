using System.Collections.Generic;
using LeftBelow.Sim.Design;

namespace LeftBelow.Sim.Play;

/// <summary>A thing explained to somebody who has never heard of it: what it is and how it works in a sentence or two, and the one
/// thing it is good at and the one it is not. Shown when the mouse rests on it. (How it is worked, with keys: <see cref="Guide"/>.)</summary>
public sealed record Primer(string What, string Good, string Bad)
{
    /// <summary>What every unit has and nobody has to unlock.</summary>
    public const string Tof = "tof", Lidar = "lidar", Lamp = "led", Leg = "hop", Matching = "matching";

    /// <summary>By the id of a box (all steps of one thing share a text), or one of the above.</summary>
    public static Primer? Find(string id) => All.TryGetValue(id, out Primer? p) ? p : null;
    public static Primer? Of(Tech t) => Find(Guide.Key(t));

    public static readonly IReadOnlyDictionary<string, Primer> All = new Dictionary<string, Primer>
    {
        [Tof] = new("Sends out invisible light and times how long it takes to come back. That gives the distance to 64 spots at once: a very coarse 3D picture.", "Works in the dark, light, little data", "4 m ahead only, no colours, misses wires and glass"),
        [Lidar] = new("A spinning laser that times its own echo. It measures the walls all around, hundreds of times a second.", "Draws the map by itself, 10 m in every direction", "Heavy, halves the battery time, an arm blocks its view"),
        [Lamp] = new("A lamp for the camera.", "Without it pictures are black", "It can be seen from far away"),
        [Matching] = new("Units always err a little about where they are. The base lays what one sees now over the finished map, like the next piece of a panorama. That shows where it really is.", "Mends the map while you drive, for all units at once", "Bare corridors and rooms that look alike can fool it"),
        [Leg] = new("A motor winds up a spring in the leg, then lets it go.", "Jumps over what stops wheels", "Every landing is heard"),

        ["hopper"] = new("One leg with a spring, like a pogo stick. Small propellers keep it upright.", "Cheap, jumps over rubble", "Loud, carries 30 g, sees only ahead"),
        ["rover"] = new("A small car with a flat back for equipment.", "Fast, quiet, carries half a kilo", "A step of 3 cm stops it"),
        ["scout"] = new("A small helicopter with four propellers.", "Sees a whole level quickly, does not care about the floor", "Ten minutes of battery, loud, carries nearly nothing"),
        ["tracks"] = new("A small tank.", "Crosses rubble, a steady base for weapons", "Slow and loud"),
        ["walker"] = new("A robot dog.", "Steps, narrow gaps, gets up by itself", "Wheels are cheaper and carry more"),
        ["biped"] = new("Walks on two legs, like a person.", "Outruns everything, looks over furniture", "Falls when somebody pushes it"),
        ["heavy"] = new("A big robot dog that carries other robots on its back.", "Takes the most and lasts the longest", "Expensive, does not fit everywhere"),
        ["hexapod"] = new("Walks like an insect: three of its six legs are always on the floor.", "Very steady and strong", "Wide and slow"),

        ["firmware"] = new("The arm remembers how the operator moved it, and repeats that.", "Quicker than by hand, hands free for other units", "Only after practice by hand, one kind of thing at a time"),

        [PartCatalogue.Camera] = new("An ordinary small camera. Software puts boxes around what it recognises.", "The only one that shows what a thing is", "Needs light, and pictures fill the radio channel"),
        [PartCatalogue.Laser] = new("Draws a line of light on things. The camera sees how the line bends, and that gives the shape.", "Very fine detail up close", "2 m at most, and the unit has to stand still"),
        ["thermal"] = new("A camera that sees heat instead of light.", "No light needed, running machines stand out", "Very coarse, and cold things stay hidden"),
        ["sonar"] = new("Clicks and listens for the echo, like a bat.", "Finds wires and glass that light misses", "One number only, slanted walls deceive it"),
        ["rangefinder"] = new("One laser dot, and a stopwatch for the light.", "Measures up to 40 m", "Only the one spot it points at"),
        ["wallradar"] = new("Like an ultrasound at the doctor's, but for walls.", "Knows where a wall can be cut open and where it cannot", "Only from close by, one spot at a time"),
        ["microphone"] = new("Several ears. From the difference between them it knows where a sound comes from.", "Sound from the bunker, trouble is heard before it is seen", "Deaf while its own unit moves"),
        ["radar"] = new("Radio waves that notice only what moves.", "Sees through thin walls and in the dark", "Blind to what stands still, sometimes sees ghosts"),
        [PartCatalogue.Sounder] = new("One loud chirp, and the echoes draw the room.", "A whole room at once, through smoke too", "Everybody hears it"),
        ["magnetometer"] = new("A compass that also says how strong the magnet is.", "Weighs nothing, warns where the map would bend", "Does not say what causes it"),
        ["environment"] = new("A nose and a thermometer: gas, damp, heat.", "Warns before gas explodes", "Slow, its numbers are a few seconds old"),
        ["geiger"] = new("Clicks once for every bit of radiation that hits it.", "Warns well before it gets dangerous", "Fills a hopper's whole load"),

        [PartCatalogue.Relay] = new("A small radio that repeats what it hears, like somebody in the middle passing messages on.", "Signal behind walls, and it stays there for next time", "There are few, and each works only where it was dropped"),
        ["relays"] = new("More relays in the rack of larger units.", "Deeper levels stay in reach", "Does nothing for a hopper"),
        [PartCatalogue.Fibre] = new("A glass thread from the entry to the unit. Data runs through it as light.", "Perfect link behind any wall", "Doors and machines cut it, every run needs a new one"),
        ["spool"] = new("More on every spool, thread or cable.", "Reaches further", "Can be cut like the short one"),
        [PartCatalogue.Cable] = new("An extension lead from the entry. At its end is a wireless charger, like the one for a phone.", "No battery used, and a place to charge deep inside", "Only the biggest pull it, every run needs a new one"),
        ["wallfeet"] = new("Sticky feet, like a gecko.", "Goes where nothing else gets", "Hanging on a wall drains the battery"),
        ["reconnector"] = new("A plug that joins one extension lead to another.", "Lines grow from run to run, as deep as you like", "The most expensive thing in the depot"),
        [PartCatalogue.Arm] = new("A small robot arm with a gripper, and a basket for what it finds.", "Doors, finds, towing, repairs", "Reaches half a metre, and works slowly"),
        [PartCatalogue.Rig] = new("A strong arm with a whole toolbox at its end.", "Valuable parts out of machines, also of those you stopped", "Heavy, noisy, and no good for doors"),
        [PartCatalogue.Saw] = new("A builder's chain saw for concrete on an arm, with bolt cutters and a jackhammer on the same head.", "Makes its own way through walls, cuts up anything", "Very loud. Fills up a tracked unit and drains its battery"),
        ["basket"] = new("Room for more finds.", "More pay from one trip", "A full basket slows the unit down"),
        ["pack_s"] = new("A small charged battery to change for an empty one.", "A hopper runs again on the spot", "Fits only the smallest units"),
        ["pack_m"] = new("A charged battery to change for an empty one, like in a cordless drill.", "The unit runs as long again without going back", "Takes room in the basket that finds would need"),
        ["pack_l"] = new("The biggest battery, for the biggest units.", "Heavy units stay below much longer", "Four of them and the basket is full"),
        ["ammo"] = new("Boxes of ammunition to take along.", "Weapons are loaded below, without going back", "Only an arm can load them, and it takes seconds"),
        ["hands"] = new("Stronger motors in the arm.", "Less time standing still", "It reaches no further"),
        [PartCatalogue.Utility] = new("Patches, tape and a spare battery.", "Saves a unit that would be lost", "Once in a run"),
        [PartCatalogue.Charge] = new("Explosives with a timer.", "Opens what no arm opens", "8 seconds to get away, and everything wakes up"),

        [PartCatalogue.Strobe] = new("A camera flash, only much stronger. It blinds what hunts by eye.", "Gains a few seconds, again and again", "4 m, then it charges. Sets off gas"),
        [PartCatalogue.Decoy] = new("A beeping box that is left behind.", "Draws them away for a minute", "Single use, and they may come past you"),
        [PartCatalogue.Siren] = new("An alarm so loud that they keep away.", "Works as long as it sounds", "The whole level knows where the unit is"),
        [PartCatalogue.Flashbang] = new("A grenade that only blinds.", "Works from a distance", "Single use, and only on what looks that way"),
        [PartCatalogue.Launcher] = new("Throws grenades ahead.", "Stops a whole group", "Three of them, splinters hit your own units too"),
        [PartCatalogue.Shotgun] = new("One cartridge full of pellets.", "Up close it is enough for most of them", "One shot, strong recoil, turns only with the unit"),
        [PartCatalogue.Autoloader] = new("The same gun with a magazine of five.", "A second try", "Heavier, still turns only with the unit"),
        [PartCatalogue.Turret] = new("A small gun that finds its targets and aims by itself.", "Guards while you do something else", "Reaches 6 m, 24 rounds, draws power all the time"),
        [PartCatalogue.Flamer] = new("A small tank and a jet of burning fuel.", "Little survives it", "2.6 m, one burst, explodes in gas"),
        [PartCatalogue.Mine] = new("A trap that fires ahead when something walks by.", "Guards a corridor without you", "Does not know who is a friend"),

        ["cells"] = new("A bigger battery for one machine.", "More time below", "Paid for each machine"),
        ["plating"] = new("A thicker shell for one machine.", "Survives more hits", "Paid for each machine"),
        ["drive"] = new("Stronger motors for one machine.", "Faster, also when running away", "Draws more power"),
        ["economy"] = new("Motors that waste less, for one machine.", "The same work from less battery", "Paid for each machine"),
        ["quiet"] = new("Rubber and finer gears for one machine.", "They hear it later", "Paid for each machine"),
        ["team"] = new("One more machine in the same run.", "They pass on each other's signal and can rescue each other", "You steer one at a time"),
    };
}
