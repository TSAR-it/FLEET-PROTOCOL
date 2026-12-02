using System.Numerics;

namespace FleetProtocol.Simulation
{
    public sealed class Projectile
    {
        internal Projectile(
            int id,
            int sourceId,
            Vector2 position,
            Vector2 velocity,
            float radius,
            float mass,
            int expiresAt
        )
        {
            Id = id;
            SourceId = sourceId;
            Position = position;
            Velocity = velocity;
            Radius = radius;
            Mass = mass;
            ExpiresAt = expiresAt;
        }

        public int Id { get; }
        public int SourceId { get; }
        public Vector2 Position { get; internal set; }
        public Vector2 Velocity { get; }
        public float Radius { get; }
        public float Mass { get; }
        internal int ExpiresAt { get; }
    }
}
