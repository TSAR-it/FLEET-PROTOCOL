using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    internal readonly struct WarpSignal
    {
        internal WarpSignal(ShipBody ship, int chargeTicks, bool departed)
        {
            Ship = ship;
            ChargeTicks = chargeTicks;
            Departed = departed;
        }

        internal ShipBody Ship { get; }
        internal int ChargeTicks { get; }
        internal bool Departed { get; }
    }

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

        public const int BlueFlagshipId = 1;

        private readonly CombatSensors sensors = new CombatSensors();
        private readonly List<WarpSignal> warpSignals = new List<WarpSignal>();
        private readonly List<Combatant> crews = new List<Combatant>();

        private readonly DoctrineProgram commandProgram;
        private readonly WeaponFit flagshipWeapon;
        private readonly List<DoctrineTrace> decisions = new List<DoctrineTrace>();

        public SkirmishScenario(DoctrineProgram doctrine = null, WeaponFit weapon = null)
            : this(doctrine, weapon, null, Campaign.FlagshipCapacity, Campaign.EscortCapacity) { }

        internal SkirmishScenario(
            DoctrineProgram doctrine,
            WeaponFit weapon,
            CampaignOperation operation,
            int flagship,
            int escort
        )
        {
            commandProgram = doctrine ?? DoctrineProgram.Assault;
            flagshipWeapon = weapon;
            Battle = new BattleSimulation();
            Decisions = decisions.AsReadOnly();
            AddCrew(BlueFlagshipId, Blue, -42, -8, Campaign.FlagshipCapacity, 12, flagship);
            if (escort > 0)
                AddCrew(2, Blue, -47, 8, Campaign.EscortCapacity, 10, escort);
            int rounds = operation?.EnemyRounds ?? 2;
            int formation = operation?.Formation ?? 0;
            AddCrew(3, Amber, 42, -8 - formation * 2, 108, rounds);
            AddCrew(4, Amber, 47, 8 + formation * 3, 102, rounds);
            sensors.Sweep(Battle);
        }

        public int SurvivingHull(int id)
        {
            var crew = crews.FirstOrDefault(candidate => candidate.Ship.Id == id);
            return crew == null ? 0 : (int)MathF.Ceiling(crew.Ship.Systems.Hull);
        }

        public BattleSimulation Battle { get; }
        public IReadOnlyList<DoctrineTrace> Decisions { get; }
        public BattleOutcome Outcome { get; private set; }
        public bool FlagshipDestroyed { get; private set; }
        public int EvacuatedCount => crews.Count(crew => crew.Evacuated);

        public bool IsBlueShip(int id) =>
            crews.Any(crew => crew.Ship.Id == id && crew.Ship.Fleet == Blue);

        public static Vector2 WarpZone(int fleet) => new Vector2(fleet == Blue ? -52 : 52, 0);

        public CombatObservation Observe(int? requestedShipId) =>
            FlagshipDestroyed
                ? CombatObservation.Spectate(Battle, requestedShipId, sensors, warpSignals)
                : CombatObservation.Create(
                    Battle,
                    Blue,
                    BlueFlagshipId,
                    requestedShipId,
                    sensors,
                    warpSignals
                );

        public CombatObservation ObserveReplay(int? requestedShipId) =>
            CombatObservation.Spectate(Battle, requestedShipId, sensors, warpSignals);

        public void Step()
        {
            if (Outcome != BattleOutcome.InProgress)
                return;

            decisions.Clear();
            warpSignals.Clear();
            foreach (Combatant crew in crews)
            {
                if (crew.Active)
                    PrepareShip(crew);
            }

            Battle.Step();
            FlagshipDestroyed |= Battle.DestroyedShips.Any(ship => ship.Id == BlueFlagshipId);

            foreach (Combatant crew in crews)
            {
                if (crew.Active)
                    AdvanceEvacuation(crew);
            }

            if (Battle.Tick % BattleSimulation.TicksPerSecond == 0)
                sensors.Sweep(Battle);

            bool blueActive = Battle.Ships.Any(ship => ship.Fleet == Blue);
            bool amberActive = Battle.Ships.Any(ship => ship.Fleet == Amber);
            if (!blueActive || !amberActive)
                Outcome =
                    blueActive ? BattleOutcome.BlueVictory
                    : amberActive ? BattleOutcome.AmberVictory
                    : BattleOutcome.MutualLoss;
        }

        private void AddCrew(
            int id,
            int fleet,
            float x,
            float y,
            float hull,
            int ammo,
            int? startingHull = null
        )
        {
            var systems = new ShipSystems(hull, 23, ammo, 11, 12, 4, 8);
            if (startingHull.HasValue)
                systems.SetStartingHull(startingHull.Value);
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
            bool flagship = id == BlueFlagshipId || id == 3;
            ship.RadioRange = flagship ? 38 : 24;
            ship.RadarRange = flagship ? 96 : 72;
            crews.Add(new Combatant(ship));
        }

        private void PrepareShip(Combatant crew)
        {
            ShipBody ship = crew.Ship;
            ShipSystems systems = ship.Systems;
            systems.BeginTick();

            bool canWithdraw = systems.MainDriveAvailable;
            ShipBody target = FindTarget(ship);
            var doctrine = ship.Fleet == Blue ? commandProgram : DoctrineProgram.Assault;
            DoctrineDecision decision = doctrine.Evaluate(
                target != null,
                systems.Hull * 100 / systems.HullCapacity,
                systems.Rounds
            );
            if (ship.Fleet == Blue && crew.LastNode != decision.NodeId)
                decisions.Add(new DoctrineTrace(Battle.Tick, ship.Id, decision));
            crew.LastNode = decision.NodeId;
            crew.Withdrawing = decision.Order == DoctrineOrder.Withdraw;

            bool engaging = decision.Order == DoctrineOrder.Engage;
            bool holding = decision.Order == DoctrineOrder.Hold;
            Vector2 objective =
                crew.Withdrawing && canWithdraw ? WarpZone(ship.Fleet)
                : holding ? crew.StartPosition
                : target != null && (engaging || crew.Withdrawing) ? target.Motion.Position
                : new Vector2(0, crew.StartPosition.Y);
            Vector2 offset = objective - ship.Motion.Position;
            float distance = offset.Length();

            float desiredSpeed =
                (crew.Withdrawing && canWithdraw) || holding
                    ? MathF.Min(7, distance)
                    : Math.Clamp(
                        (
                            distance
                            - (
                                target == null ? 0
                                : engaging ? decision.Distance
                                : 17
                            )
                        ) * 0.65f,
                        -2,
                        8
                    );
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
            Vector2 targetOffset =
                target != null ? target.Motion.Position - ship.Motion.Position : Vector2.Zero;
            bool canAim =
                target != null
                && (engaging || holding)
                && targetOffset.LengthSquared() <= FireRange * FireRange
                && Interception.TryAim(
                    targetOffset,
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

            bool usesRefit = ship.Id == BlueFlagshipId && flagshipWeapon != null;
            if (usesRefit && systems.Armor(ArmorZone.Bow) == 0)
                crew.WeaponDestroyed = true;

            if (
                canAim
                && !crew.WeaponDestroyed
                && Battle.Tick >= crew.NextShot
                && MathF.Abs(turn) <= 0.25f
                && systems.TryFire(usesRefit ? flagshipWeapon.ShotPower : 10)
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
            bool departed = crew.Departure.Advance(ship, WarpZone(ship.Fleet), crew.Withdrawing);
            if (crew.Departure.ChargeTicks > 0)
                warpSignals.Add(new WarpSignal(ship, crew.Departure.ChargeTicks, departed));
            if (departed)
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
                StartPosition = ship.Motion.Position;
            }

            internal ShipBody Ship { get; }
            internal Vector2 StartPosition { get; }
            internal string LastNode { get; set; }
            internal int NextShot { get; set; }
            internal WarpDeparture Departure { get; } = new WarpDeparture();
            internal bool Withdrawing { get; set; }
            internal bool WeaponDestroyed { get; set; }
            internal bool Evacuated { get; set; }
            internal bool Active => !Evacuated && !Ship.Systems.Destroyed;
        }
    }
}
