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
            ShipBody[] ownShips,
            ShipBody[] availableObservers,
            VisibleShip[] enemies,
            VisibleProjectile[] visibleProjectiles,
            RadarContact[] radar,
            ObservedWarp[] warp,
            ObservedDestruction[] destructions
        )
        {
            Observer = observer;
            OwnShips = ownShips;
            AvailableObservers = availableObservers;
            Enemies = enemies;
            Projectiles = visibleProjectiles;
            Radar = radar;
            Warp = warp;
            Destructions = destructions;
        }

        public ShipBody Observer { get; }
        public IReadOnlyList<ShipBody> OwnShips { get; }
        public IReadOnlyList<ShipBody> AvailableObservers { get; }
        public IReadOnlyList<VisibleShip> Enemies { get; }
        public IReadOnlyList<VisibleProjectile> Projectiles { get; }
        public IReadOnlyList<RadarContact> Radar { get; }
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
            int requestedId,
            CombatSensors sensors,
            IReadOnlyList<WarpSignal> warpSignals
        )
        {
            var fleetShips = battle.Ships.Where(ship => ship.Fleet == fleet).ToArray();
            var flagship = fleetShips.FirstOrDefault(ship => ship.Id == flagshipId);
            var outgoing = CombatSensors.Reachable(fleetShips, flagship, incoming: false);
            var incoming = CombatSensors.Reachable(fleetShips, flagship, incoming: true);
            var available = fleetShips
                .Where(ship => outgoing.Contains(ship.Id) && incoming.Contains(ship.Id))
                .ToArray();
            var observer = available.FirstOrDefault(ship => ship.Id == requestedId) ?? flagship;
            var relays = CombatSensors.Reachable(fleetShips, observer, incoming: true);
            var own = fleetShips.Where(ship => relays.Contains(ship.Id)).ToArray();

            var visible = new List<VisibleShip>();
            var identified = new HashSet<int>();
            var warp = new List<ObservedWarp>();
            if (observer != null)
            {
                foreach (var target in battle.Ships)
                {
                    if (target.Fleet == fleet)
                        continue;

                    var level = VisualContacts.Level(observer, target);
                    if (level >= VisualLevel.Identified)
                    {
                        identified.Add(target.Id);
                        visible.Add(
                            new VisibleShip(
                                target.Id,
                                target.Motion.Position,
                                target.Motion.Heading,
                                target.Radius,
                                level
                            )
                        );
                    }
                    else if (level == VisualLevel.Bearing)
                        visible.Add(new VisibleShip(null, BearingEstimate(target), 0, 0, level));
                }

                foreach (WarpSignal signal in warpSignals)
                {
                    ShipBody ship = signal.Ship;
                    VisualLevel level = VisualContacts.Level(observer, ship);
                    bool friendly = ship.Fleet == fleet;
                    bool identifiedShip =
                        level >= VisualLevel.Identified || (friendly && relays.Contains(ship.Id));
                    if (level >= VisualLevel.Bearing || identifiedShip)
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
            // A flagship can report a visible hit up to the tick it is lost.
            var witness = observer
                ?? battle.DestroyedShips.FirstOrDefault(ship =>
                    ship.Fleet == fleet && ship.Id == flagshipId
                );
            if (witness != null)
            {
                foreach (ShipBody ship in battle.DestroyedShips)
                {
                    VisualLevel level = VisualContacts.Level(witness, ship);
                    if (level >= VisualLevel.Identified)
                    {
                        identified.Add(ship.Id);
                        destructions.Add(new ObservedDestruction(ship.Id, ship.Motion.Position));
                    }
                }
            }

            VisibleProjectile[] shots = battle
                .Projectiles.Where(shot =>
                    (shot.SourceFleet == fleet && relays.Contains(shot.SourceId))
                    || (
                        observer != null
                        && Vector2.DistanceSquared(shot.Position, observer.Motion.Position) <= 144
                    )
                )
                .Select(shot => new VisibleProjectile(shot.Position, shot.Velocity))
                .ToArray();
            var radar = sensors?.Receive(own, identified) ?? Array.Empty<RadarContact>();
            return new CombatObservation(
                observer,
                own,
                available,
                visible.ToArray(),
                shots,
                radar,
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
            VisualLevel level
        )
        {
            Id = id;
            Position = position;
            Heading = heading;
            Radius = radius;
            Level = level;
        }

        public int? Id { get; }
        public Vector2 Position { get; }
        public float Heading { get; }
        public float Radius { get; }
        public VisualLevel Level { get; }
    }
}
