using System;
using System.Collections.Generic;
using LeftBelow.Sim.Levels;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;

// What a unit writes into a save and takes back from it (docs: see RunState).
namespace LeftBelow.Sim.Radio
{
    public sealed partial class RadioLink
    {
        internal RadioState Save() => new(Number, Relays.ToArray(), RelaysLeft, Down ? DownUntil : 0, Falls);

        /// <param name="now">The floor's clock: the unit was not out of range meanwhile.</param>
        internal void Restore(RadioState s, double now)
        {
            Relays.Clear();
            Relays.AddRange(s.Relays);
            Stock(s.Left);
            RelayVersion++;
            (Down, DownUntil, Falls) = (s.DownUntil > now, s.DownUntil, s.Falls);
            LastAckTime = now;
        }
    }
}

namespace LeftBelow.Sim.Robots
{
    public sealed partial class Hopper
    {
        BodyState IRobot.Save() => new()
        {
            At = Position, Attitude = Attitude, Believed = Firmware.Estimator.Position, BelievedYaw = Firmware.Estimator.Attitude.Yaw, Correction = AppliedCorrection, Resets = ResetCount,
            Fallen = Fallen || !World.CanRun(this), Limp = Limp is not null || !World.CanRun(this), Folds = Limp is { Folds: true }, Asleep = Limp is { Asleep: true }, Charge = Battery.Soc, Integrity = Integrity, Armed = Armed, Broken = Broken, Modules = Modules,
            StrobeReadyAt = StrobeReadyAt, Radio = Radio?.Save(),
        };

        void IRobot.Load(BodyState s)
        {
            // (one that lies was not put down: it has yet to be told where it believes it is)
            if (Limp is not null)
            {
                Firmware = new Firmware.HopperFirmware(_p, Props, this, new Firmware.Estimator(_p, s.Believed, Quat.FromAxisAngle(Vec3.UnitZ, s.BelievedYaw), Imu.CalibrateGyro()));
                Firmware.Reset();
            }
            (ResetCount, AppliedCorrection, Integrity, StrobeReadyAt) = (s.Resets, s.Correction, s.Integrity, s.StrobeReadyAt);
            Battery.Set(s.Charge);
            if (s.Modules is { } m) Configure(m);
            if (s.Broken) Break(); else if (!s.Armed) Armed = false;
            if (s.Folds) Limp?.Fold();
            if (s.Asleep && Limp is { } l) l.Asleep = true;
        }
    }
}

namespace LeftBelow.Sim.Robots.Locomotion
{
    public sealed partial class Scout
    {
        /// <summary>In the air at once, where it is said to be.</summary>
        internal void Hover(Vec3 at, double yaw)
        {
            Place(at, Quat.FromAxisAngle(Vec3.UnitZ, yaw));
            _landed = false;
            _spool = 1;
            _hold = new Vec2(at.X, at.Y);
            _floor = GroundBelow(at.X, at.Y, at.Z) ?? at.Z - _p.RideHeight;
            _yaw = yaw;
        }
    }
}

namespace LeftBelow.Sim.Robots.Walkers
{
    public sealed partial class WalkerRobot
    {
        BodyState IRobot.Save()
        {
            var basket = new List<string>();
            foreach (SalvageKind k in Basket) basket.Add(k.Name);
            var spares = new List<SpareState>();
            foreach (Payloads.Spare k in Spares) spares.Add(new SpareState(k.Kind.Id, k.Left));
            var spools = new List<SpoolState>();
            foreach (Payloads.Line? l in new[] { Fibre, Cable }) if (l is not null) spools.Add(new SpoolState(l.Kind, l.Id, l.Left));
            return new BodyState
            {
                At = Position, Attitude = Attitude, Believed = Estimator.Position, BelievedYaw = Estimator.Attitude.Yaw, Wander = Estimator.Wander, Correction = AppliedCorrection, Resets = ResetCount,
                Fallen = Fallen || !World.CanRun(this), Limp = Limp is not null || !World.CanRun(this), Folds = Limp is { Folds: true }, Asleep = Limp is { Asleep: true }, Aloft = Airborne && World.CanRun(this), Sits = Input.SitUp, Raised = Limp is null ? Drive.Raised : 0,
                Charge = Battery.Soc, Integrity = Integrity, Armed = Armed, Modules = Modules, StrobeReadyAt = StrobeReadyAt,
                Decoys = DecoysLeft, Mines = MinesLeft, Charges = ChargesLeft, Flashbangs = FlashbangsLeft, Grenades = GrenadesLeft, Shells = Gun?.Shells ?? 0, Rounds = Turret?.Rounds ?? 0,
                FlamerSpent = FlamerSpent, UtilitySpent = UtilitySpent, TurretOn = Turret is { On: true }, SirenOn = SirenOn, LauncherReadyAt = LauncherReadyAt, SounderReadyAt = SounderReadyAt,
                Basket = basket, Spares = spares, Spools = spools, Radio = Radio?.Save(),
                Track = Pilot is { } way ? new List<Vec2>(way.Track) : Array.Empty<Vec2>(),
            };
        }

        void IRobot.Load(BodyState s)
        {
            Estimator.Reset(s.Believed, Quat.FromAxisAngle(Vec3.UnitZ, s.BelievedYaw), Estimator.GyroBias);
            Estimator.Recall(s.Wander);
            _attPrev = Estimator.Attitude;
            if (Limp is null) Drive.Raised = s.Raised;
            if (s.Aloft && Limp is null) (Drive as Locomotion.Scout)?.Hover(s.At, s.Attitude.Yaw);
            (ResetCount, AppliedCorrection, Integrity, Armed, StrobeReadyAt) = (s.Resets, s.Correction, s.Integrity, s.Armed, s.StrobeReadyAt);
            Battery.Set(s.Charge);
            if (s.Modules is { } m) Configure(m);
            (DecoysLeft, MinesLeft, ChargesLeft, FlashbangsLeft, GrenadesLeft) = (s.Decoys, s.Mines, s.Charges, s.Flashbangs, s.Grenades);
            (FlamerSpent, UtilitySpent, SirenOn, LauncherReadyAt, SounderReadyAt) = (s.FlamerSpent, s.UtilitySpent, s.SirenOn, s.LauncherReadyAt, s.SounderReadyAt);
            if (Gun is { } g) g.Shells = s.Shells;
            if (Turret is { } t) (t.Rounds, t.On) = (s.Rounds, s.TurretOn);
            Basket.Clear();
            foreach (string name in s.Basket) if (SalvageKind.Named(name) is { } k) Basket.Add(k);
            Spares.Clear();
            foreach (SpareState q in s.Spares) if (Payloads.SpareKind.Find(q.Id) is { } k) Spares.Add(new Payloads.Spare { Kind = k, Left = q.Left });
            if (s.Folds) Limp?.Fold();
            if (s.Asleep && Limp is { } l) l.Asleep = true;
            Pilot?.Retrace(s.Track);
        }
    }
}
