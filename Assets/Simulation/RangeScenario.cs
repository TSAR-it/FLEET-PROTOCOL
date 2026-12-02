using System;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public sealed class RangeScenario
    {
        private readonly ShipBody blueGunner;
        private readonly ShipBody amberGunner;

        public RangeScenario()
        {
            Battle = new BattleSimulation();
            Battle.AddShip(
                1,
                0,
                3f,
                130,
                10,
                new MotionState(new Vector2(-32, 13), new Vector2(8, 0), 0.15f, 0.12f)
            );
            Battle.AddShip(
                2,
                1,
                2.4f,
                80,
                10,
                new MotionState(new Vector2(32, 13), new Vector2(-8, 0), MathF.PI - 0.15f, -0.15f)
            );
            blueGunner = Battle.AddShip(
                3,
                0,
                2.3f,
                65,
                6,
                new MotionState(new Vector2(-41, -21), new Vector2(3, 1), 0.22f)
            );
            amberGunner = Battle.AddShip(
                4,
                1,
                2.8f,
                100,
                6,
                new MotionState(new Vector2(41, -15), new Vector2(-3, -1), -MathF.PI + 0.22f)
            );
            Battle.SetThrust(blueGunner, new Vector2(1.3f, 0));
            Battle.SetThrust(amberGunner, new Vector2(-1.3f, 0));
        }

        public BattleSimulation Battle { get; }

        public void Step()
        {
            if (Battle.Tick == 30)
            {
                Battle.SetThrust(blueGunner, Vector2.Zero);
                Battle.SetThrust(amberGunner, Vector2.Zero);
                Fire(blueGunner, amberGunner);
            }

            if (Battle.Tick == 53)
                Fire(amberGunner, blueGunner);

            Battle.Step();
        }

        private void Fire(ShipBody source, ShipBody target)
        {
            const float muzzleSpeed = 46;
            // P0 uses scripted observations in an instrumented range. Battle sensors are a separate layer.
            Vector2 relativePosition = target.Motion.Position - source.Motion.Position;
            Vector2 relativeVelocity = target.Motion.Velocity - source.Motion.Velocity;
            if (
                Interception.TryAim(
                    relativePosition,
                    relativeVelocity,
                    muzzleSpeed,
                    out Vector2 heading
                )
            )
                Battle.Launch(source, heading * muzzleSpeed, 0.12f, 0.4f, 180);
        }
    }
}
