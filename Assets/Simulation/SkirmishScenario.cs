using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public enum BattleOutcome
    {
        InProgress,
        BlueVictory,
        AmberVictory,
        MutualLoss,
    }

    public sealed class SkirmishScenario
    {
        public const int Blue = 0;
        public const int Amber = 1;
        public const float WarpZoneRadius = 5;
        private const float ArtillerySpeed = 46;
        private const float FireRange = 34;
        private const int FireInterval = 36;

        private readonly List<Combatant> crews = new List<Combatant>();

        public SkirmishScenario()
        {
            Battle = new BattleSimulation();
            AddCrew(1, Blue, -42, -8, 118, 12);
            AddCrew(2, Blue, -47, 8, 100, 10);
            AddCrew(3, Amber, 42, -8, 108, 2);
            AddCrew(4, Amber, 47, 8, 102, 2);
        }

        public BattleSimulation Battle { get; }
        public BattleOutcome Outcome { get; private set; }
        public int EvacuatedCount => crews.Count(crew => crew.Evacuated);

        public bool IsBlueShip(int id) =>
            crews.Any(crew => crew.Ship.Id == id && crew.Ship.Fleet == Blue);

        public static Vector2 WarpZone(int fleet) => new Vector2(fleet == Blue ? -52 : 52, 0);

        public void Step()
        {
            if (Outcome != BattleOutcome.InProgress)
                return;

            foreach (Combatant crew in crews)
            {
                if (crew.Active)
                    PrepareShip(crew);
            }

            Battle.Step();

            foreach (Combatant crew in crews)
            {
                if (crew.Active)
                    AdvanceEvacuation(crew);
            }

            bool blueActive = Battle.Ships.Any(ship => ship.Fleet == Blue);
            bool amberActive = Battle.Ships.Any(ship => ship.Fleet == Amber);
            if (!blueActive || !amberActive)
                Outcome =
                    blueActive ? BattleOutcome.BlueVictory
                    : amberActive ? BattleOutcome.AmberVictory
                    : BattleOutcome.MutualLoss;
        }

        private void AddCrew(int id, int fleet, float x, float y, float hull, int ammo)
        {
            var systems = new ShipSystems(hull, 23, ammo, 11, 12, 4, 8);
            float heading = fleet == Blue ? 0 : MathF.PI;
            var ship = Battle.AddShip(
                id,
                fleet,
                2.4f,
                85,
                10,
                new MotionState(new Vector2(x, y), Vector2.Zero, heading),
                systems
            );
            crews.Add(new Combatant(ship));
        }

        private void PrepareShip(Combatant crew)
        {
            ShipBody ship = crew.Ship;
            ShipSystems systems = ship.Systems;
            systems.BeginTick();

            bool canWithdraw = systems.MainDriveAvailable;
            crew.Withdrawing |= systems.Rounds == 0 || systems.Hull < systems.HullCapacity * 0.32f;
            ShipBody target = FindTarget(ship);
            Vector2 objective =
                crew.Withdrawing && canWithdraw ? WarpZone(ship.Fleet)
                : target != null ? target.Motion.Position
                : new Vector2(0, crew.Lane);
            Vector2 offset = objective - ship.Motion.Position;
            float distance = offset.Length();

            float desiredSpeed =
                crew.Withdrawing && canWithdraw
                    ? MathF.Min(7, distance)
                    : Math.Clamp((distance - (target == null ? 0 : 17)) * 0.65f, -2, 8);
            Vector2 direction = distance > 0.001f ? offset / distance : Vector2.Zero;
            Vector2 desiredVelocity = direction * desiredSpeed;
            Vector2 correction = (desiredVelocity - ship.Motion.Velocity) * 1.8f;
            var forward = new Vector2(
                MathF.Cos(ship.Motion.Heading),
                MathF.Sin(ship.Motion.Heading)
            );
            float axial = Vector2.Dot(correction, forward);
            float main = systems.MainDriveAvailable ? Math.Clamp(axial, 0, 3.5f) : 0;
            Vector2 maneuver = correction - forward * MathF.Max(0, axial);

            float aim =
                direction == Vector2.Zero
                    ? ship.Motion.Heading
                    : MathF.Atan2(direction.Y, direction.X);
            Vector2 firingDirection = Vector2.Zero;
            bool canAim =
                target != null
                && !crew.Withdrawing
                && distance <= FireRange
                && Interception.TryAim(
                    offset,
                    target.Motion.Velocity - ship.Motion.Velocity,
                    ArtillerySpeed,
                    out firingDirection
                );
            if (canAim)
                aim = MathF.Atan2(firingDirection.Y, firingDirection.X);
            float turn = MathF.IEEERemainder(aim - ship.Motion.Heading, 2 * MathF.PI);
            float angular = Math.Clamp(turn * 5 - ship.Motion.AngularVelocity * 4, -4, 4);

            bool maneuverPowered = systems.TryPower(3);
            bool mainPowered = main > 0 && systems.TryPower(5);
            Vector2 acceleration = mainPowered ? forward * main : Vector2.Zero;
            if (maneuverPowered && maneuver.LengthSquared() > 0)
                acceleration += Vector2.Normalize(maneuver) * MathF.Min(2.5f, maneuver.Length());
            Battle.SetThrust(ship, acceleration, maneuverPowered ? angular : 0);

            if (
                canAim
                && Battle.Tick >= crew.NextShot
                && MathF.Abs(turn) <= 0.25f
                && systems.TryFire(10)
            )
            {
                Battle.Launch(ship, firingDirection * ArtillerySpeed, 0.12f, 0.65f, 150);
                crew.NextShot = Battle.Tick + FireInterval;
            }
            systems.FinishTick();
        }

        private ShipBody FindTarget(ShipBody ship)
        {
            ShipBody nearest = null;
            float best = float.PositiveInfinity;
            foreach (ShipBody candidate in Battle.Ships)
            {
                float distance = Vector2.DistanceSquared(
                    ship.Motion.Position,
                    candidate.Motion.Position
                );
                if (
                    ship.Fleet != candidate.Fleet
                    && distance < best
                    && VisualContacts.Level(ship, candidate) >= VisualLevel.Identified
                )
                {
                    nearest = candidate;
                    best = distance;
                }
            }
            return nearest;
        }

        private void AdvanceEvacuation(Combatant crew)
        {
            ShipBody ship = crew.Ship;
            if (crew.Departure.Advance(ship, WarpZone(ship.Fleet), crew.Withdrawing))
            {
                crew.Evacuated = true;
                Battle.RemoveShip(ship);
            }
        }

        private sealed class Combatant
        {
            internal Combatant(ShipBody ship)
            {
                Ship = ship;
                Lane = ship.Motion.Position.Y;
            }

            internal ShipBody Ship { get; }
            internal float Lane { get; }
            internal int NextShot { get; set; }
            internal WarpDeparture Departure { get; } = new WarpDeparture();
            internal bool Withdrawing { get; set; }
            internal bool Evacuated { get; set; }
            internal bool Active => !Evacuated && !Ship.Systems.Destroyed;
        }
    }
}
