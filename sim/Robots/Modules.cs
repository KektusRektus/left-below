using LeftBelow.Sim.Robots.Payloads;
using LeftBelow.Sim.Sensors;

namespace LeftBelow.Sim.Robots;

/// <summary>The LED next to the camera lens, as its own module: when it lights and how bright.</summary>
public sealed record LedParams
{
    public CameraLed Mode { get; init; } = CameraLed.Auto;
    /// <summary>Irradiance of a surface 1 m away, facing it (scene units, 1 = daylight). Power and how far a creature
    /// sees it scale with it.</summary>
    public double Brightness { get; init; } = Default;
    public const double Default = 0.9;

    /// <summary>Power while lit, for an LED that draws <paramref name="nominal"/> [W] at the default brightness.</summary>
    public double Power(double nominal) => nominal * (Brightness / Default);
    /// <summary>How far a creature notices the flash of a still [m].</summary>
    public double SeenRange => 10 * System.Math.Sqrt(Brightness / Default);

    public static LedParams Of(CameraParams c) => new() { Mode = c.Led, Brightness = c.LedK };
    public CameraParams Into(CameraParams c) => c with { Led = Mode, LedK = Brightness };
}

/// <summary>The hopper's drive (its leg and props' firmware): gait, spins, the go-to assist's habits.</summary>
public sealed record HopDrive
{
    public Gait Gait { get; init; } = Gait.Chain;
    public double ScanSpin { get; init; }
    public double ScanRate { get; init; }
    public bool AssistFacesTarget { get; init; }
    public bool AdaptiveLean { get; init; } = true;
}

/// <summary>
/// The operator's settings of every module a unit carries, one record per module; null = that module is not fitted.
/// The terminal stages them per module and uploads one module at a time (a command over the radio each); the unit
/// applies what arrives with <see cref="IRobot.Configure"/>. The camera's LED is its own module (it sits on the camera
/// board, so the camera sensor reads it from there).
/// </summary>
public sealed record ModuleSettings
{
    public HopDrive? Hop { get; init; }
    public TofParams? Tof { get; init; }
    public CameraParams? Camera { get; init; }
    public LedParams? Led { get; init; }
    /// <summary>How far up a unit without a camera looks and aims [rad]. With one it is the camera's (<see cref="CameraParams.Tilt"/>),
    /// and this is null.</summary>
    public double? Tilt { get; init; }
    public LaserParams? Laser { get; init; }
    public LidarParams? Lidar { get; init; }
    public InstrumentSetting? Sonar { get; init; }
    public InstrumentSetting? Rangefinder { get; init; }
    public InstrumentSetting? Radar { get; init; }
    public InstrumentSetting? Microphone { get; init; }
    public InstrumentSetting? Geiger { get; init; }
    public InstrumentSetting? Environment { get; init; }
    public InstrumentSetting? Thermal { get; init; }
    public InstrumentSetting? Magnetometer { get; init; }
    public TurretParams? Turret { get; init; }
    public SirenParams? Siren { get; init; }
    public SounderParams? Sounder { get; init; }

    /// <summary>The setting of one small instrument (null: not fitted).</summary>
    public InstrumentSetting? Of(InstrumentKind k) => k switch
    {
        InstrumentKind.Sonar => Sonar, InstrumentKind.Rangefinder => Rangefinder, InstrumentKind.Radar => Radar, InstrumentKind.Microphone => Microphone,
        InstrumentKind.Geiger => Geiger, InstrumentKind.Environment => Environment, InstrumentKind.Thermal => Thermal, _ => Magnetometer,
    };

    public ModuleSettings With(InstrumentKind k, InstrumentSetting? s) => k switch
    {
        InstrumentKind.Sonar => this with { Sonar = s }, InstrumentKind.Rangefinder => this with { Rangefinder = s }, InstrumentKind.Radar => this with { Radar = s },
        InstrumentKind.Microphone => this with { Microphone = s }, InstrumentKind.Geiger => this with { Geiger = s }, InstrumentKind.Environment => this with { Environment = s },
        InstrumentKind.Thermal => this with { Thermal = s }, _ => this with { Magnetometer = s },
    };
}
