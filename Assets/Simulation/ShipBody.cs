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
        private ArmorZone? antennaMount;
        private ArmorZone? radarMount;
        public bool AntennaDestroyed { get; private set; }
        public bool RadarDestroyed { get; private set; }

        internal void InstallSensors(FleetHull hull, FleetShip configuration)
        {
            if (hull.antenna?.Available == true)
                antennaMount = (ArmorZone)hull.antenna.zone;
            if (hull.radar?.Available == true)
                radarMount = (ArmorZone)hull.radar.zone;
            AntennaDestroyed = configuration.destroyedAntenna;
            RadarDestroyed = configuration.destroyedRadar;
            if (!radarMount.HasValue)
                RadarRange = 0;
            CheckSensorMounts();
        }

        internal void CheckSensorMounts()
        {
            AntennaDestroyed |= antennaMount.HasValue && Systems.Armor(antennaMount.Value) <= 0;
            RadarDestroyed |= radarMount.HasValue && Systems.Armor(radarMount.Value) <= 0;
            if (AntennaDestroyed)
            {
                RadioRange = 0;
                RadioReceiverEnabled = false;
                PassiveRange = 0;
            }
            if (RadarDestroyed)
                RadarRange = 0;
        }

        internal Vector2 Thrust { get; set; }
        internal float AngularThrust { get; set; }
    }
}
