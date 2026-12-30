using LeftBelow.Sim.Numerics;

namespace LeftBelow.Sim.Sensors;

/// <summary>OV2640 output size: QQVGA 160x120 (fast) or QVGA 320x240.</summary>
public enum CameraResolution
{
    Qqvga, Qvga,
    /// <summary>The small moving picture from the arm.</summary>
    Video,
    /// <summary>The moving picture while a walker goes: few pixels, many pictures.</summary>
    Live,
}

/// <summary>The white LED next to the lens: always, never, or only when it is dark.</summary>
public enum CameraLed { Auto, On, Off }

/// <summary>When the ESP32 takes a still: at the top of a hop, only while standing, or both.</summary>
public enum CameraWhen { Both, Apex, Stance }

/// <summary>
/// ESP32-CAM (OV2640) setup. It sits with the dToF and looks the same way (<see cref="TofParams.Position"/> and
/// <see cref="TofParams.Depression"/>), unless it is tilted (<see cref="Tilt"/>). Reference: <c>camMode, camRes, camHfov, camLed, camLedK, camMaxGain,
/// camPeriod, camGX, camWhen, camMaxExp, camReadout, camMaxBlur, camSpinPause, camCycPx</c>.
/// </summary>
public sealed record CameraParams
{
    public CameraResolution Resolution { get; init; } = CameraResolution.Qqvga;
    /// <summary>Horizontal field of view [rad].</summary>
    public double HorizontalFov { get; init; } = 62 * MathUtil.Deg;
    /// <summary>A little servo turns the camera and its LED up (+) or down (-) from where the dToF looks [rad]. Only the
    /// camera: the dToF stays, and for a laser sweep the camera is level with it again. Not in the reference (there 0).</summary>
    public double Tilt { get; init; }
    public const double MaxTilt = 60 * MathUtil.Deg;
    public CameraLed Led { get; init; } = CameraLed.Auto;
    /// <summary>LED brightness: irradiance of a surface 1 m away, facing it (scene units, 1 = daylight).</summary>
    public double LedK { get; init; } = 0.9;
    /// <summary>Highest analog gain.</summary>
    public double MaxGain { get; init; } = 16;
    /// <summary>Time between stills [s].</summary>
    public double Period { get; init; } = 1.0;
    /// <summary>While a walker is on the move and somebody watches: this many small pictures a second in place of the stills
    /// (0: stills only). On a link that carries less there are fewer of them. Not in the reference.</summary>
    public double Live { get; init; } = 20;
    /// <summary>Feature tiles across the picture (rows: 3/4 of that).</summary>
    public int TilesX { get; init; } = 20;
    public CameraWhen When { get; init; } = CameraWhen.Both;
    /// <summary>Longest exposure [s].</summary>
    public double MaxExposure { get; init; } = 0.03;
    /// <summary>Rolling shutter: time to read out all rows [s].</summary>
    public double Readout { get; init; } = 0.03;
    /// <summary>A still is skipped while the expected motion blur is above this [px].</summary>
    public double MaxBlur { get; init; } = 2.5;
    /// <summary>The scan spin pauses near the apex when a still is due.</summary>
    public bool SpinPause { get; init; } = true;
    /// <summary>ESP32 cycles per pixel for the on-board tile features.</summary>
    public double CyclesPerPixel { get; init; } = 60;
    /// <summary>Ambient light 0..1 (0 = a dark bunker, only the LED lights the scene; 1 = sun). Reference:
    /// <c>ambientOf(P, ter)</c>, which is 0 in the bunker.</summary>
    public double Ambient { get; init; } = 0;

    public int Width => Resolution switch { CameraResolution.Qvga => 320, CameraResolution.Video => 128, CameraResolution.Live => 80, _ => 160 };
    public int Height => Resolution switch { CameraResolution.Qvga => 240, CameraResolution.Video => 96, CameraResolution.Live => 60, _ => 120 };
}
