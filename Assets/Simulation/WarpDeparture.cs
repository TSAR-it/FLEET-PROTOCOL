using System.Numerics;

namespace FleetProtocol.Simulation
{
    public sealed class WarpDeparture
    {
        public int ChargeTicks { get; private set; }

        public bool Advance(ShipBody ship, Vector2 zone, bool requestingDeparture)
        {
            float radius = SkirmishScenario.WarpZoneRadius;
            if (
                !requestingDeparture
                || ship.Systems.Destroyed
                || !ship.Systems.MainDriveAvailable
                || Vector2.DistanceSquared(ship.Motion.Position, zone) > radius * radius
            )
            {
                ChargeTicks = 0;
                return false;
            }

            return ++ChargeTicks >= BattleSimulation.TicksPerSecond;
        }
    }
}
