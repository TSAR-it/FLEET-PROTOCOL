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
            CommandFleet = fleet;
            Radius = radius;
            Mass = mass;
            SpeedLimit = speedLimit;
            Motion = motion;
        }

        public int Id { get; }
        public int Fleet { get; internal set; }
        public int CommandFleet { get; set; }
        public ShieldGenerator Shield { get; internal set; }
        public float Radius { get; }
        public float Mass { get; }
        public float SpeedLimit { get; }
        public MotionState Motion { get; internal set; }
        public bool IsLandingCraft { get; internal set; }
        public bool RadioSilent { get; set; }
        public bool RadioReceiverEnabled { get; set; } = true;
        public float RadioBearing { get; set; }
        public float RadioArc { get; set; } = 2 * System.MathF.PI;
        public float PassiveRange { get; set; }
        public float RadioRange { get; set; }
        public float RadarRange { get; set; }
        public ShipSystems Systems { get; internal set; }
        internal Vector2 Thrust { get; set; }
        internal float AngularThrust { get; set; }
    }
}
