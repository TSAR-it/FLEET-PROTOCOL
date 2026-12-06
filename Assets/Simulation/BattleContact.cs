using System.Numerics;

namespace FleetProtocol.Simulation
{
    public enum ContactKind
    {
        ShipCollision,
        ProjectileImpact,
        ShieldImpact,
    }

    public readonly struct BattleContact
    {
        internal BattleContact(
            ContactKind kind,
            int sourceId,
            int targetId,
            float timeInTick,
            Vector2 position,
            float energy
        )
        {
            Kind = kind;
            SourceId = sourceId;
            TargetId = targetId;
            TimeInTick = timeInTick;
            Position = position;
            Energy = energy;
        }

        public ContactKind Kind { get; }
        public int SourceId { get; }
        public int TargetId { get; }
        public float TimeInTick { get; }
        public Vector2 Position { get; }
        public float Energy { get; }
    }
}
