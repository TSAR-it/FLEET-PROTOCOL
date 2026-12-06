using System.Numerics;

namespace FleetProtocol.Simulation
{
    public sealed class ShipBody
    {
        internal ShipBody(
            int id,
            int fleet,
            float radius,
            float mass,
            float speedLimit,
            MotionState motion
        )
        {
            Id = id;
            Fleet = fleet;
            Radius = radius;
            Mass = mass;
            SpeedLimit = speedLimit;
            Motion = motion;
        }

        public int Id { get; }
        public int Fleet { get; internal set; }
        public float Radius { get; }
        public float Mass { get; }
        public float SpeedLimit { get; }
        public MotionState Motion { get; internal set; }
        public bool IsLandingCraft { get; internal set; }
        public float RadioRange { get; internal set; }
        public float RadarRange { get; internal set; }
        public ShipSystems Systems { get; internal set; }
        internal Vector2 Thrust { get; set; }
        internal float AngularThrust { get; set; }
    }
}
