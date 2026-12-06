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

    public sealed partial class SkirmishScenario
    {
        public const int Blue = 0;
        public const int Amber = 1;
        public const float WarpZoneRadius = 5;
        private const float ArtillerySpeed = 46;
        private const float FireRange = 34;
        private const int FireInterval = 36;

        public const int BlueFlagshipId = 1;
        public const int ConvoyId = 7;
        public const int FirstLandingCraftId = 100;
        public const int FirstFleetShipId = 1000;

        private readonly CombatSensors sensors;
        private readonly bool radioRules;
        private readonly List<WarpSignal> warpSignals = new List<WarpSignal>();
        private readonly List<Combatant> crews = new List<Combatant>();

        private readonly DoctrineProgram commandProgram;
        private readonly FleetDoctrineControl command;
        private readonly PlanetaryLanding landing;
        private readonly ConvoyEscort convoy;
        private readonly BoardingRescue boarding;
        private readonly ShipBody relay;
        private static readonly DoctrineDecision RetreatCruiser = DoctrineProgram
            .Parse("entry retreat\nretreat: withdraw")
            .Evaluate(false, 100, 0);
        private readonly bool allowSurrender;
        private readonly Dictionary<int, FleetHull> roster = new Dictionary<int, FleetHull>();
        private readonly List<DoctrineTrace> decisions = new List<DoctrineTrace>();

        public SkirmishScenario(DoctrineProgram doctrine = null, WeaponFit weapon = null)
            : this(doctrine, weapon, null, Campaign.FlagshipCapacity, Campaign.EscortCapacity) { }

        internal SkirmishScenario(
            DoctrineProgram doctrine,
            CampaignOperation operation,
            FleetCatalog catalog,
            FleetShip[] ships,
            int flagshipId,
            string[] reserveDoctrines = null,
            DoctrineSwitch[] doctrineOrders = null,
            bool rescueRules = true,
            bool shieldRules = false,
            bool radioRules = false,
            bool commandEconomy = false,
            bool sensorDamageRules = false
        )
            : this(
                doctrine,
                null,
                operation,
                0,
                0,
                true,
                catalog,
                ships,
                flagshipId,
                reserveDoctrines,
                doctrineOrders,
                rescueRules,
                shieldRules,
                radioRules,
                commandEconomy,
                sensorDamageRules
            ) { }

        internal SkirmishScenario(
            DoctrineProgram doctrine,
            WeaponFit weapon,
            CampaignOperation operation,
            int flagship,
            int escort,
            bool configureObjectives = true,
            FleetCatalog catalog = null,
            FleetShip[] ships = null,
            int flagshipId = BlueFlagshipId,
            string[] reserveDoctrines = null,
            DoctrineSwitch[] doctrineOrders = null,
            bool rescueRules = true,
            bool shieldRules = false,
            bool radioRules = false,
            bool commandEconomy = false,
            bool sensorDamageRules = false
        )
        {
            this.radioRules = radioRules;
            sensors = new CombatSensors(retainHistory: radioRules);
            commandProgram = doctrine ?? DoctrineProgram.Assault;
            if (reserveDoctrines != null)
                command = new FleetDoctrineControl(
                    commandProgram,
                    reserveDoctrines,
                    doctrineOrders,
                    commandEconomy
                );
            FlagshipId = flagshipId;
            Battle = new BattleSimulation();
            allowSurrender = configureObjectives && operation != null;
            if (configureObjectives && operation?.Landing != null)
            {
                var plan = operation.Landing;
                if (ships != null && operation.RequiresLandingCarrier)
                    plan = plan.WithCarriers(
                        ships
                            .Where(ship => Campaign.IsCarrier(catalog, ship))
                            .Select(ship => ship.id)
                            .ToArray()
                    );
                landing = new PlanetaryLanding(plan);
            }
            Decisions = decisions.AsReadOnly();
            if (ships != null)
                AddFleet(catalog, ships, shieldRules, sensorDamageRules: sensorDamageRules);
            else
            {
                AddCrew(
                    BlueFlagshipId,
                    Blue,
                    -42,
                    -8,
                    Campaign.FlagshipCapacity,
                    12,
                    flagship,
                    weapon
                );
                if (escort > 0)
                    AddCrew(2, Blue, -47, 8, Campaign.EscortCapacity, 10, escort);
            }
            int rounds = operation?.EnemyRounds ?? 2;
            int formation = operation?.Formation ?? 0;
            bool rescue = configureObjectives && rescueRules && operation?.BoardingRescue == true;
            if (rescue)
            {
                AddCrew(3, Amber, -13, -8, 143, rounds, headingOverride: 0);
                roster.Add(
                    3,
                    new FleetHull
                    {
                        name = "Марк Аврелий",
                        model = "F-CR01",
                        shipClass = "Крейсер",
                    }
                );
                AddCrew(4, Amber, 32, 8, 102, rounds);
                var carrierIds =
                    ships == null
                        ? new[] { 2 }
                        : ships
                            .Where(ship => Campaign.IsCarrier(catalog, ship))
                            .Select(ship => ship.id);
                boarding = new BoardingRescue(
                    crews.First(crew => crew.Ship.Id == 3).Ship,
                    carrierIds
                );
            }
            else
            {
                AddCrew(3, Amber, 42, -8 - formation * 2, 108, rounds);
                AddCrew(4, Amber, 47, 8 + formation * 3, 102, rounds);
            }
            if (configureObjectives && operation?.EscortConvoy == true)
                convoy = new ConvoyEscort(Battle);
            if (configureObjectives && operation?.JointAssault == true)
            {
                relay = crews.First(crew => crew.Ship.Id == 3).Ship;
                relay.RadioRange = 62;
                AddCrew(8, Blue, -34, 20, 145, 8, playerControlled: false);
                roster.Add(8, new FleetHull { name = "Союзный флот · Корсар", model = "P-C10" });
                AddCrew(9, Amber, 44, -24, 110, rounds, playerControlled: false);
            }
            sensors.Sweep(Battle);
        }

        public bool HasDoctrineControl => command != null;
        public int ActiveDoctrine => command?.Active ?? 0;
        public int CommandPoints => command?.Points ?? 0;
        public IReadOnlyList<DoctrineSwitch> DoctrineOrders =>
            command?.Orders ?? Array.Empty<DoctrineSwitch>();

        public bool CanSwitchDoctrine(int slot) =>
            !IsComplete && command?.CanSwitch(Battle, FlagshipId, slot) == true;

        public bool SwitchDoctrine(int slot) =>
            !IsComplete && command?.Switch(Battle, FlagshipId, slot) == true;

        public int FlagshipId { get; }
        public IReadOnlyDictionary<int, FleetHull> Roster => roster;

        internal void UpdateCondition(FleetShip ship)
        {
            var crew = crews.First(candidate => candidate.Ship.Id == ship.id);
            var systems = crew.Ship.Systems;
            ship.hull = SurvivingHull(ship.id);
            ship.rounds = systems.Rounds;
            ship.destroyedWeapon = crew.WeaponDestroyed || systems.Armor(crew.WeaponZone) <= 0;
            ship.destroyedShield |= crew.Ship.Shield?.Destroyed == true;
            ship.destroyedAntenna |= crew.Ship.AntennaDestroyed;
            ship.destroyedRadar |= crew.Ship.RadarDestroyed;
            for (int i = 0; i < ship.armor.Length; i++)
                ship.armor[i] = (int)MathF.Ceiling(systems.Armor((ArmorZone)i));
        }

        public int SurvivingHull(int id)
        {
            var crew = crews.FirstOrDefault(candidate => candidate.Ship.Id == id);
            return crew == null || crew.Surrendered
                ? 0
                : (int)MathF.Ceiling(crew.Ship.Systems.Hull);
        }

        public BattleSimulation Battle { get; }
        public IReadOnlyList<DoctrineTrace> Decisions { get; }
        public BattleOutcome Outcome { get; private set; }
        public bool IsComplete { get; private set; }
        public bool ObjectiveMet { get; private set; }
        public bool HasRelayObjective => relay != null;
        public bool RelayDisabled =>
            relay != null && (relay.Systems.Destroyed || relay.Systems.Armor(ArmorZone.Bow) <= 0);

        public RescueStatus Rescue => boarding?.Status ?? RescueStatus.None;
        public bool CruiserSecured =>
            boarding?.Prize == true && Battle.Ships.Contains(boarding.Target);
        public ConvoyStatus Convoy => convoy?.Status ?? ConvoyStatus.None;
        public bool IsDefendingLanding => landing?.AttackingFleet == Amber;
        public IReadOnlyList<LandingSite> LandingSites =>
            landing?.Sites ?? Array.Empty<LandingSite>();
        public int? SurrenderedFleet { get; private set; }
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
                    FlagshipId,
                    requestedShipId,
                    sensors,
                    warpSignals
                );

        public CombatObservation ObserveReplay(int? requestedShipId) =>
            CombatObservation.Spectate(Battle, requestedShipId, sensors, warpSignals);

        public void Step()
        {
            if (IsComplete)
                return;

            AdvanceReinforcements();
            decisions.Clear();
            warpSignals.Clear();
            SurrenderedFleet = null;
            command?.BeginTick(Battle, FlagshipId);
            landing?.Prepare(Battle);
            convoy?.Prepare(Battle);
            foreach (Combatant crew in crews)
            {
                if (crew.Active && !IsPrize(crew.Ship))
                    PrepareShip(crew);
            }

            boarding?.Prepare(Battle, CanLaunchRescue);
            Battle.Step();
            boarding?.Resolve(
                Battle,
                crews.Any(crew =>
                    crew.Active
                    && crew.Ship.Fleet == Blue
                    && !IsPrize(crew.Ship)
                    && crew.Ship.Systems.Rounds > 0
                    && !crew.WeaponDestroyed
                    && !crew.Withdrawing
                ),
                CanLaunchRescue
            );
            landing?.Resolve(Battle);
            convoy?.Resolve(Battle);
            if (RelayDisabled)
                relay.RadioRange = 0;
            FlagshipDestroyed |= Battle.DestroyedShips.Any(ship => ship.Id == FlagshipId);

            foreach (Combatant crew in crews)
            {
                if (crew.Active && !IsPrize(crew.Ship))
                    AdvanceEvacuation(crew);
            }

            RecordReinforcementLosses();

            if (Battle.Tick % BattleSimulation.TicksPerSecond == 0)
                sensors.Sweep(Battle);

            if (Outcome == BattleOutcome.InProgress)
            {
                if (allowSurrender)
                    ResolveSurrender();

                bool blueActive = crews.Any(crew =>
                    crew.Active && crew.Ship.Fleet == Blue && !IsPrize(crew.Ship)
                );
                bool amberActive = crews.Any(crew => crew.Active && crew.Ship.Fleet == Amber);
                if (!blueActive || !amberActive)
                    Outcome =
                        blueActive ? BattleOutcome.BlueVictory
                        : amberActive ? BattleOutcome.AmberVictory
                        : BattleOutcome.MutualLoss;
            }

            IsComplete =
                Outcome != BattleOutcome.InProgress
                && (landing == null || !landing.HasPending(Battle))
                && convoy?.IsActive != true
                && boarding?.Finished != false;
            if (IsComplete)
            {
                reinforcements?.Close();
                ObjectiveMet =
                    boarding != null ? boarding.Status == RescueStatus.Rescued
                    : convoy != null ? convoy.Status == ConvoyStatus.Escaped
                    : IsDefendingLanding ? !landing.AllCaptured
                    : Outcome == BattleOutcome.BlueVictory
                        && (landing == null || landing.AllCaptured)
                        && (!HasRelayObjective || RelayDisabled);
            }
        }

        private bool IsPrize(ShipBody ship) => boarding?.Prize == true && ship == boarding.Target;

        private bool CanLaunchRescue(int id) =>
            crews.Any(crew => crew.Ship.Id == id && crew.Active && !crew.Withdrawing);

        private void AddFleet(
            FleetCatalog catalog,
            FleetShip[] ships,
            bool shieldRules,
            bool arriving = false,
            bool sensorDamageRules = false
        )
        {
            int[] occupied = new int[4];
            foreach (FleetShip ship in ships)
            {
                FleetHull model = catalog.Find(ship.variant);
                model.refit.TryFit(ship.weapon, out var weapon, out _);
                int lane = (int)ship.lane;
                int index = occupied[lane]++;
                float x = lane == 0 ? -42 - 8 * (index / 2) : -49 - 8 * (index / 2);
                float y =
                    lane == 0
                        ? -8 + 16 * (index % 2) + 2 * (index / 2)
                        : (lane - 2) * 22 + (index % 2 == 0 ? -4 : 4);
                if (lane == 0 && index % 2 == 1)
                    x -= 5;
                if (arriving)
                {
                    Vector2 spawn = ReinforcementSpawn();
                    x = spawn.X;
                    y = spawn.Y;
                }
                AddCrew(
                    ship.id,
                    Blue,
                    x,
                    y,
                    model.hull,
                    ship.rounds,
                    ship.hull,
                    weapon,
                    model,
                    ship,
                    playerControlled: !arriving
                );
                if (shieldRules && !ship.destroyedShield && model.shield?.Available == true)
                {
                    var body = crews[crews.Count - 1].Ship;
                    var spec = model.shield;
                    const float mjToGameEnergy = 10;
                    Battle.EquipShield(
                        body,
                        new ShieldGenerator(
                            body.Radius * spec.radius,
                            spec.capacity * mjToGameEnergy,
                            spec.recharge * mjToGameEnergy,
                            spec.overheat * BattleSimulation.TicksPerSecond,
                            (ArmorZone)spec.zone,
                            spec.power
                        )
                    );
                }
                if (sensorDamageRules)
                    crews[crews.Count - 1].Ship.InstallSensors(model, ship);
                roster.Add(ship.id, model);
            }
        }

        private void AddCrew(
            int id,
            int fleet,
            float x,
            float y,
            float hull,
            int ammo,
            int? startingHull = null,
            WeaponFit weapon = null,
            FleetHull model = null,
            FleetShip configuration = null,
            float? headingOverride = null,
            bool playerControlled = true
        )
        {
            var systems = new ShipSystems(hull, model?.armor ?? 23, ammo, 11, 12, 4, 8);
            if (configuration != null)
                systems.RestoreArmor(configuration.armor);
            if (startingHull.HasValue)
                systems.SetStartingHull(startingHull.Value);
            float heading = headingOverride ?? (fleet == Blue ? 0 : MathF.PI);
            var ship = Battle.AddShip(
                id,
                fleet,
                model?.radius ?? 2.4f,
                model?.mass ?? 85,
                10,
                new MotionState(new Vector2(x, y), Vector2.Zero, heading),
                systems
            );
            if (fleet == Blue && !playerControlled)
                ship.CommandFleet = id;
            bool flagship = id == FlagshipId || id == 3;
            ship.RadioRange = flagship ? 38 : 24;
            if (radioRules)
                ship.PassiveRange = flagship ? 64 : 48;
            ship.RadarRange = flagship ? 96 : 72;
            crews.Add(
                new Combatant(ship)
                {
                    Weapon = weapon,
                    UnderPlayerCommand = fleet == Blue && playerControlled,
                    WeaponZone = (ArmorZone)(model?.armorZone ?? 0),
                    WeaponDestroyed = configuration?.destroyedWeapon ?? false,
                }
            );
        }

        private void PrepareShip(Combatant crew)
        {
            ShipBody ship = crew.Ship;
            ShipSystems systems = ship.Systems;
            systems.BeginTick();

            bool canWithdraw = systems.MainDriveAvailable;
            ShipBody target = FindTarget(ship);
            if (crew.UnderPlayerCommand && command != null && command.Receivers.Contains(ship.Id))
                crew.DoctrineSlot = command.Active;
            var doctrine = crew.UnderPlayerCommand
                ? command?.Program(crew.DoctrineSlot) ?? commandProgram
                : DoctrineProgram.Assault;
            DoctrineDecision decision =
                ship == boarding?.Target
                    ? RetreatCruiser
                    : doctrine.Evaluate(
                        target != null,
                        systems.Hull * 100 / systems.HullCapacity,
                        systems.Rounds
                    );
            bool newDecision = crew.LastNode != decision.NodeId;
            if (crew.UnderPlayerCommand && newDecision)
                decisions.Add(new DoctrineTrace(Battle.Tick, ship.Id, decision));
            crew.LastNode = decision.NodeId;
            if (decision.Order == DoctrineOrder.RequestReinforcement)
            {
                bool authorized =
                    crew.UnderPlayerCommand
                    && (ship.Id == FlagshipId || command?.Receivers.Contains(ship.Id) == true);
                if (authorized && newDecision)
                    RequestReinforcements(decision.ReserveId);
                decision = crew.Navigation
                    ?? DoctrineProgram.Assault.Evaluate(
                        target != null,
                        systems.Hull * 100 / systems.HullCapacity,
                        systems.Rounds
                    );
            }
            else
                crew.Navigation = decision;
            crew.Withdrawing = decision.Order == DoctrineOrder.Withdraw;

            Vector2? rescueStaging = boarding?.StagingPoint(ship);
            Vector2? staging = landing?.StagingPoint(ship) ?? rescueStaging;
            bool delivering =
                staging.HasValue
                && (
                    (rescueStaging.HasValue || landing?.Prioritize == true)
                        ? !crew.Withdrawing
                        : Outcome != BattleOutcome.InProgress
                            || (target == null && !crew.Withdrawing)
                );
            if (delivering)
                crew.Withdrawing = false;

            bool engaging = decision.Order == DoctrineOrder.Engage;
            bool holding = decision.Order == DoctrineOrder.Hold;
            Vector2 objective =
                delivering ? staging.Value
                : crew.Withdrawing && (canWithdraw || ship == boarding?.Target)
                    ? WarpZone(ship.Fleet)
                : holding ? crew.StartPosition
                : target != null && (engaging || crew.Withdrawing) ? target.Motion.Position
                : new Vector2(0, crew.StartPosition.Y);
            Vector2 offset = objective - ship.Motion.Position;
            float distance = offset.Length();

            float desiredSpeed =
                delivering || (crew.Withdrawing && canWithdraw) || holding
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

            if (crew.Weapon != null && systems.Armor(crew.WeaponZone) == 0)
                crew.WeaponDestroyed = true;

            if (
                canAim
                && !crew.WeaponDestroyed
                && Battle.Tick >= crew.NextShot
                && MathF.Abs(turn) <= 0.25f
                && (
                    boarding == null
                    || ship.Fleet != Blue
                    || BoardingCorridorClear(ship, firingDirection, targetOffset.Length())
                )
                && systems.TryFire(crew.Weapon?.ShotPower ?? 10)
            )
            {
                Battle.Launch(ship, firingDirection * ArtillerySpeed, 0.12f, 0.65f, 150);
                crew.NextShot = Battle.Tick + FireInterval;
            }
            ship.Shield?.Recharge(Battle.Tick, systems);
            systems.FinishTick();
        }

        private bool BoardingCorridorClear(ShipBody ship, Vector2 direction, float targetDistance)
        {
            const float shotRadius = 0.12f;
            Vector2 start = ship.Motion.Position + direction * (ship.Radius + shotRadius);
            Vector2 velocity = ship.Motion.Velocity + direction * ArtillerySpeed;
            return !Battle.Ships.Any(craft =>
                craft.IsLandingCraft
                && craft.Fleet == ship.Fleet
                && VisualContacts.Level(ship, craft) >= VisualLevel.Identified
                && SweptCircle.TryContact(
                    start - craft.Motion.Position,
                    velocity - craft.Motion.Velocity,
                    craft.Radius + shotRadius,
                    targetDistance / ArtillerySpeed,
                    out _
                )
            );
        }

        private ShipBody FindTarget(ShipBody ship)
        {
            ShipBody nearest = null;
            float best = float.PositiveInfinity;
            bool intercept =
                (landing != null && ship.Fleet != landing.AttackingFleet)
                || (boarding != null && ship.Fleet == Amber);
            foreach (ShipBody candidate in Battle.Ships)
            {
                if (
                    ship.Fleet == candidate.Fleet
                    || (
                        ship.Fleet == Blue
                        && candidate == boarding?.Target
                        && boarding.SternOpen
                        && !boarding.Finished
                    )
                    || VisualContacts.Level(ship, candidate) < VisualLevel.Identified
                )
                    continue;

                float distance = Vector2.DistanceSquared(
                    ship.Motion.Position,
                    candidate.Motion.Position
                );
                bool priority = intercept && candidate.IsLandingCraft;
                bool currentPriority = intercept && nearest?.IsLandingCraft == true;
                if (
                    (priority && !currentPriority)
                    || (priority == currentPriority && distance < best)
                )
                {
                    nearest = candidate;
                    best = distance;
                }
            }
            return nearest;
        }

        private void ResolveSurrender()
        {
            for (int fleet = Blue; fleet <= Amber; fleet++)
            {
                if (!crews.Any(crew => crew.Active && crew.Ship.Fleet != fleet))
                    continue;

                var remaining = crews
                    .Where(crew => crew.Active && crew.Ship.Fleet == fleet && !IsPrize(crew.Ship))
                    .ToArray();
                if (
                    remaining.Length == 0
                    || remaining.Any(crew =>
                        !crew.Withdrawing
                        || crew.Ship.Systems.MainDriveAvailable
                        || (crew.Ship.Systems.Rounds > 0 && !crew.WeaponDestroyed)
                    )
                    || (landing?.AttackingFleet == fleet && landing.HasPending(Battle))
                    || (fleet == Blue && convoy?.IsActive == true)
                    || (
                        boarding?.Finished == false
                        && (fleet == Amber || boarding.Status != RescueStatus.Breach)
                    )
                )
                    continue;

                // Both prototype fleet policies accept a full surrender without demanding a payment.
                SurrenderedFleet = fleet;
                foreach (Combatant crew in remaining)
                {
                    crew.Surrendered = true;
                    Battle.RemoveShip(crew.Ship);
                }
                return;
            }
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
            internal int DoctrineSlot { get; set; }
            internal string LastNode { get; set; }
            internal DoctrineDecision? Navigation { get; set; }
            internal int NextShot { get; set; }
            internal WarpDeparture Departure { get; set; } = new WarpDeparture();
            internal bool Withdrawing { get; set; }
            internal bool UnderPlayerCommand { get; set; }
            internal WeaponFit Weapon { get; set; }
            internal ArmorZone WeaponZone { get; set; }
            internal bool WeaponDestroyed { get; set; }
            internal bool Evacuated { get; set; }
            internal bool Surrendered { get; set; }
            internal bool Active => !Evacuated && !Surrendered && !Ship.Systems.Destroyed;
        }
    }
}
