using System.Numerics;

namespace FleetProtocol.Simulation
{
    public sealed class Projectile
    {
        internal Projectile(
            int id,
            int sourceId,
            int sourceFleet,
            Vector2 position,
            Vector2 velocity,
            float radius,
            float mass,
            int expiresAt
        )
        {
            Id = id;
            SourceId = sourceId;
            SourceFleet = sourceFleet;
            Position = position;
            Velocity = velocity;
            Radius = radius;
            Mass = mass;
            ExpiresAt = expiresAt;
        }

        public int Id { get; }
        public int SourceId { get; }
        public int SourceFleet { get; }
        public Vector2 Position { get; internal set; }
        public Vector2 Velocity { get; internal set; }
        internal bool CanHitSource { get; set; }
        public float Radius { get; }
        public float Mass { get; }
        internal int ExpiresAt { get; }
    }
}
