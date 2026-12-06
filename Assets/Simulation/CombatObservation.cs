using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public sealed class CombatObservation
    {
        private CombatObservation(
            ShipBody observer,
            bool spectating,
            ShipBody[] ownShips,
            ShipBody[] availableObservers,
            VisibleShip[] enemies,
            VisibleShip[] opticalAllies,
            VisibleProjectile[] visibleProjectiles,
            RadarContact[] radar,
            RadioSector[] radio,
            ObservedWarp[] warp,
            ObservedDestruction[] destructions
        )
        {
            Observer = observer;
            IsSpectating = spectating;
            OwnShips = ownShips;
            AvailableObservers = availableObservers;
            Enemies = enemies;
            OpticalAllies = opticalAllies;
            Projectiles = visibleProjectiles;
            Radar = radar;
            Radio = radio;
            Warp = warp;
            Destructions = destructions;
        }

        public ShipBody Observer { get; }
        public bool IsSpectating { get; }
        public bool IsGlobal => IsSpectating && Observer == null;
        public IReadOnlyList<ShipBody> OwnShips { get; }
        public IReadOnlyList<ShipBody> AvailableObservers { get; }
        public IReadOnlyList<VisibleShip> Enemies { get; }
        public IReadOnlyList<VisibleShip> OpticalAllies { get; }
        public IReadOnlyList<VisibleProjectile> Projectiles { get; }
        public IReadOnlyList<RadarContact> Radar { get; }
        public IReadOnlyList<RadioSector> Radio { get; }
        public IReadOnlyList<ObservedWarp> Warp { get; }
        public IReadOnlyList<ObservedDestruction> Destructions { get; }

        public static CombatObservation ForFlagship(
            BattleSimulation battle,
            int fleet,
            int flagshipId
        ) => Create(battle, fleet, flagshipId, flagshipId, null, Array.Empty<WarpSignal>());

        internal static CombatObservation Create(
            BattleSimulation battle,
            int fleet,
            int flagshipId,
            int? requestedId,
            CombatSensors sensors,
            IReadOnlyList<WarpSignal> warpSignals
        )
        {
            var fleetShips = battle.Ships.Where(ship => ship.Fleet == fleet).ToArray();
            var flagship = fleetShips.FirstOrDefault(ship => ship.Id == flagshipId);
            var outgoing = CombatSensors.Reachable(fleetShips, flagship, incoming: false);
            var incoming = CombatSensors.Reachable(fleetShips, flagship, incoming: true);
            var available = fleetShips
                .Where(ship =>
                    !ship.IsLandingCraft && outgoing.Contains(ship.Id) && incoming.Contains(ship.Id)
                )
                .ToArray();
            var observer = available.FirstOrDefault(ship => ship.Id == requestedId) ?? flagship;
            return View(battle, observer, available, sensors, warpSignals, spectating: false);
        }

        internal static CombatObservation Spectate(
            BattleSimulation battle,
            int? requestedId,
            CombatSensors sensors,
            IReadOnlyList<WarpSignal> warpSignals
        )
        {
            var available = battle.Ships.Where(ship => !ship.IsLandingCraft).ToArray();
            var observer = available.FirstOrDefault(ship => ship.Id == requestedId);
            return View(battle, observer, available, sensors, warpSignals, spectating: true);
        }

        private static CombatObservation View(
            BattleSimulation battle,
            ShipBody observer,
            ShipBody[] available,
            CombatSensors sensors,
            IReadOnlyList<WarpSignal> warpSignals,
            bool spectating
        )
        {
            bool global = spectating && observer == null;
            var fleetShips = battle.Ships.Where(ship => ship.Fleet == observer?.Fleet).ToArray();
            var relays = CombatSensors.Reachable(fleetShips, observer, incoming: true);
            var own = global
                ? battle.Ships.ToArray()
                : fleetShips
                    .Where(ship =>
                        relays.Contains(ship.Id)
                        || (
                            ship.IsLandingCraft
                            && observer != null
                            && VisualContacts.Level(observer, ship) >= VisualLevel.Identified
                        )
                    )
                    .ToArray();

            var visible = new List<VisibleShip>();
            var opticalAllies = new List<VisibleShip>();
            var identified = new HashSet<int>();
            var warp = new List<ObservedWarp>();
            if (observer != null)
            {
                foreach (var target in battle.Ships)
                {
                    bool ally = target.Fleet == observer.Fleet;
                    if (ally && (relays.Contains(target.Id) || target.IsLandingCraft))
                        continue;

                    var level = VisualContacts.Level(observer, target);
                    var contacts = ally ? opticalAllies : visible;
                    if (level >= VisualLevel.Identified)
                    {
                        identified.Add(target.Id);
                        contacts.Add(
                            new VisibleShip(
                                target.Id,
                                target.Motion.Position,
                                target.Motion.Heading,
                                target.Radius,
                                level,
                                target.IsLandingCraft
                            )
                        );
                    }
                    else if (level == VisualLevel.Bearing)
                        contacts.Add(new VisibleShip(null, BearingEstimate(target), 0, 0, level));
                }
            }

            foreach (WarpSignal signal in warpSignals)
            {
                ShipBody ship = signal.Ship;
                VisualLevel level =
                    observer == null ? VisualLevel.Hidden : VisualContacts.Level(observer, ship);
                bool identifiedShip =
                    global || level >= VisualLevel.Identified || relays.Contains(ship.Id);
                if (level >= VisualLevel.Bearing || identifiedShip)
                {
                    if (signal.Departed && identifiedShip)
                        identified.Add(ship.Id);
                    warp.Add(
                        new ObservedWarp(
                            identifiedShip ? ship.Id : (int?)null,
                            identifiedShip ? ship.Motion.Position : BearingEstimate(ship),
                            signal.ChargeTicks / (float)BattleSimulation.TicksPerSecond,
                            signal.Departed
                        )
                    );
                }
            }

            var destructions = new List<ObservedDestruction>();
            foreach (ShipBody ship in battle.DestroyedShips)
            {
                if (
                    global
                    || (
                        observer != null
                        && VisualContacts.Level(observer, ship) >= VisualLevel.Identified
                    )
                )
                {
                    identified.Add(ship.Id);
                    destructions.Add(new ObservedDestruction(ship.Id, ship.Motion.Position));
                }
            }

            VisibleProjectile[] shots = battle
                .Projectiles.Where(shot =>
                    global
                    || relays.Contains(shot.SourceId)
                    || (
                        observer != null
                        && Vector2.DistanceSquared(shot.Position, observer.Motion.Position) <= 144
                    )
                )
                .Select(shot => new VisibleProjectile(shot.Position, shot.Velocity))
                .ToArray();
            var radar =
                observer != null && sensors != null
                    ? sensors.Receive(own, identified, observer, battle.Tick)
                    : Array.Empty<RadarContact>();
            return new CombatObservation(
                observer,
                spectating,
                own,
                available,
                visible.ToArray(),
                opticalAllies.ToArray(),
                shots,
                radar,
                observer != null && sensors != null
                    ? sensors.Radio(observer, identified)
                    : Array.Empty<RadioSector>(),
                warp.ToArray(),
                destructions.ToArray()
            );
        }

        private static Vector2 BearingEstimate(ShipBody ship)
        {
            Vector2 position = ship.Motion.Position;
            return new Vector2(MathF.Round(position.X / 4) * 4, MathF.Round(position.Y / 4) * 4);
        }
    }

    public readonly struct ObservedDestruction
    {
        internal ObservedDestruction(int shipId, Vector2 position)
        {
            ShipId = shipId;
            Position = position;
        }

        public int ShipId { get; }
        public Vector2 Position { get; }
    }

    public readonly struct ObservedWarp
    {
        internal ObservedWarp(int? shipId, Vector2 position, float charge, bool departed)
        {
            ShipId = shipId;
            Position = position;
            Charge = charge;
            Departed = departed;
        }

        public int? ShipId { get; }
        public Vector2 Position { get; }
        public float Charge { get; }
        public bool Departed { get; }
    }

    public readonly struct VisibleProjectile
    {
        internal VisibleProjectile(Vector2 position, Vector2 velocity)
        {
            Position = position;
            Velocity = velocity;
        }

        public Vector2 Position { get; }
        public Vector2 Velocity { get; }
    }

    public readonly struct VisibleShip
    {
        internal VisibleShip(
            int? id,
            Vector2 position,
            float heading,
            float radius,
            VisualLevel level,
            bool isLandingCraft = false
        )
        {
            Id = id;
            Position = position;
            Heading = heading;
            Radius = radius;
            Level = level;
            IsLandingCraft = isLandingCraft;
        }

        public int? Id { get; }
        public Vector2 Position { get; }
        public float Heading { get; }
        public float Radius { get; }
        public VisualLevel Level { get; }
        public bool IsLandingCraft { get; }
    }
}
