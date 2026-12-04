using System;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public enum ConvoyStatus
    {
        None,
        InTransit,
        Charging,
        Escaped,
        Destroyed,
        Disabled,
    }

    internal sealed class ConvoyEscort
    {
        private readonly ShipBody transport;
        private readonly WarpDeparture departure = new WarpDeparture();

        internal ConvoyEscort(BattleSimulation battle)
        {
            transport = battle.AddShip(
                SkirmishScenario.ConvoyId,
                SkirmishScenario.Blue,
                1.65f,
                52,
                8,
                new MotionState(new Vector2(1, -22), new Vector2(-4, 0), MathF.PI),
                new ShipSystems(67, 16, 0, 0, 0, 0, 0)
            );
            transport.RadioRange = 18;
        }

        internal ConvoyStatus Status { get; private set; } = ConvoyStatus.InTransit;
        internal bool IsActive =>
            Status == ConvoyStatus.InTransit || Status == ConvoyStatus.Charging;

        internal void Prepare(BattleSimulation battle)
        {
            if (!IsActive)
                return;
            Vector2 offset =
                SkirmishScenario.WarpZone(SkirmishScenario.Blue) - transport.Motion.Position;
            float distance = offset.Length();
            Vector2 velocity =
                distance > 0.001f && transport.Systems.MainDriveAvailable
                    ? offset / distance * MathF.Min(7.5f, distance * 1.6f)
                    : Vector2.Zero;
            battle.SetThrust(transport, (velocity - transport.Motion.Velocity) * 2.2f);
        }

        internal void Resolve(BattleSimulation battle)
        {
            if (Status == ConvoyStatus.Escaped)
                return;
            if (transport.Systems.Destroyed)
                Status = ConvoyStatus.Destroyed;
            else if (!transport.Systems.MainDriveAvailable)
                Status = ConvoyStatus.Disabled;
            else if (
                departure.Advance(transport, SkirmishScenario.WarpZone(SkirmishScenario.Blue), true)
            )
            {
                Status = ConvoyStatus.Escaped;
                battle.RemoveShip(transport);
            }
            else
                Status = departure.ChargeTicks > 0 ? ConvoyStatus.Charging : ConvoyStatus.InTransit;
        }
    }
}
