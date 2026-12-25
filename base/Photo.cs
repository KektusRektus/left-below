using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Protocol;

namespace LeftBelow.Base;

/// <summary>A camera still at the base station: the packet, where the map says it was taken, and when it arrived.</summary>
public sealed record Photo(CameraPacket Packet, Vec3 Position, Quat Attitude, double ReceivedAt);
