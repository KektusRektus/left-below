using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Robots;

/// <summary>
/// What the world, the creatures, the mission and the operator's terminal need from any unit (hopper, walker): its
/// true state (truth side), its sensors and radio, its power, the strobe, and the base station's pose correction.
/// </summary>
public interface IRobot
{
    Vec3 Position { get; }
    Vec3 Velocity { get; }
    Quat Attitude { get; }
    bool Fallen { get; }
    /// <summary>Down a rebar pit.</summary>
    bool Trapped { get; }
    /// <summary>Powered and running (false: battery flat or broken).</summary>
    bool Armed { get; }
    Battery Battery { get; }
    PowerBreakdown Power { get; }

    Radio.RadioLink? Radio { get; }
    Sensors.TofSensor? Tof { get; }
    Sensors.CameraSensor? Camera { get; }

    /// <summary>How far up its head, its instruments and the weapons on its hull look (<see cref="Payloads.Gimbal"/>) [rad].</summary>
    double Tilt { get; }

    /// <summary>When the strobe's capacitor is charged again [s].</summary>
    double StrobeReadyAt { get; set; }
    int StrobeFlashes { get; set; }
    double StrobeRange { get; }
    double StrobeRecharge { get; }

    /// <summary>Loud moments a creature can hear (a hopper's lift-offs, a walker's footfalls); counts up.</summary>
    int Noises { get; }

    /// <summary>Something hit it: velocity change [m/s] and spin change [rad/s].</summary>
    void Kick(Vec3 dv, Vec3 dw);
    /// <summary>1 = whole, 0 = destroyed.</summary>
    double Integrity { get; }
    /// <summary>Damage: takes <paramref name="share"/> of a whole unit; at 0 it is dead until another unit repairs it.</summary>
    void Hurt(double share);
    /// <summary>Makes <paramref name="share"/> of a whole unit good again.</summary>
    internal void Mend(double share);
    /// <summary>It is carried: its body is where the carrier takes it.</summary>
    internal void Place(Vec3 position, Quat attitude);
    /// <summary>Set down on the floor and started again: damage and battery stay, its odometry starts from where the
    /// carrier believes this is.</summary>
    /// <param name="below">It stands on what is under this height, not on the duct above it.</param>
    internal void PutDown(Vec2 at, double yaw, Vec3 believed, double believedYaw, double? below = null);
    /// <summary>Its body, its odometry and all it has on it, for a save.</summary>
    internal Play.BodyState Save();
    /// <summary>As it was when it was saved. Its body is there already (<see cref="PutDown"/> or <see cref="GoLimp"/>).</summary>
    internal void Load(Play.BodyState s);
    /// <summary>Its body while it is towed or lies there as a wreck that was (null: it moves by itself).</summary>
    Locomotion.LimpBody? Limp { get; }
    /// <summary>It goes limp where it is.</summary>
    internal Locomotion.LimpBody GoLimp(System.Func<double, double, double> floor);
    /// <summary>Takes its pose from <see cref="Limp"/>.</summary>
    internal void FollowLimp();
    /// <summary>In the air (a hop, a flying drone).</summary>
    bool Airborne { get; }
    /// <summary>Something got into its rotors: they stop for a moment (nothing on a unit without rotors).</summary>
    void Foul(double seconds);
    /// <summary>A line from <paramref name="a"/> to <paramref name="b"/> (a wire) comes within <paramref name="margin"/> of its body or legs.</summary>
    bool Touches(Vec3 a, Vec3 b, double margin);
    /// <summary>What turns its gyro here [rad/s].</summary>
    double GyroDisturbance { set; }

    /// <summary>Times its odometry restarted (packets carry it).</summary>
    int ResetCount { get; }
    /// <summary>The base station's correction its pose estimate holds (packets carry it).</summary>
    Protocol.MapCorrection? AppliedCorrection { get; }
    int CorrectionsApplied { get; }
    /// <summary>The base station's correction arrived over the radio.</summary>
    void ReceiveCorrection(Protocol.MapCorrection c);

    /// <summary>The settings of its modules as they are on the unit now (null: not fitted).</summary>
    ModuleSettings Modules { get; }
    /// <summary>New module settings arrived over the radio (modules it does not carry are ignored).</summary>
    void Configure(ModuleSettings m);
    /// <summary>Settings changes applied so far.</summary>
    int ConfigsApplied { get; }
}
