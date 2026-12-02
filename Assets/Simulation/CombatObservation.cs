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
            VisibleShip[] enemies,
            VisibleProjectile[] visibleProjectiles
        )
        {
            Observer = observer;
            OwnShips = ownShips;
            Enemies = enemies;
            Projectiles = visibleProjectiles;
        }

        public ShipBody Observer { get; }
        public IReadOnlyList<ShipBody> OwnShips { get; }
        public IReadOnlyList<VisibleShip> Enemies { get; }
        public IReadOnlyList<VisibleProjectile> Projectiles { get; }

        public static CombatObservation ForFlagship(
            BattleSimulation battle,
            int fleet,
            int flagshipId
        )
        {
            var own = battle.Ships.Where(ship => ship.Fleet == fleet).ToArray();
            var observer = own.FirstOrDefault(ship => ship.Id == flagshipId);
            var visible = new List<VisibleShip>();
            if (observer != null)
            {
                foreach (var target in battle.Ships)
                {
                    if (target.Fleet == fleet)
                        continue;

                    var level = VisualContacts.Level(observer, target);
                    if (level >= VisualLevel.Identified)
                        visible.Add(
                            new VisibleShip(
                                target.Id,
                                target.Motion.Position,
                                target.Motion.Heading,
                                target.Radius,
                                level
                            )
                        );
                    else if (level == VisualLevel.Bearing)
                    {
                        Vector2 position = target.Motion.Position;
                        Vector2 estimate = new Vector2(
                            MathF.Round(position.X / 4) * 4,
                            MathF.Round(position.Y / 4) * 4
                        );
                        visible.Add(new VisibleShip(null, estimate, 0, 0, level));
                    }
                }
            }

            VisibleProjectile[] shots = battle
                .Projectiles.Where(shot =>
                    shot.SourceFleet == fleet
                    || (
                        observer != null
                        && Vector2.DistanceSquared(shot.Position, observer.Motion.Position) <= 144
                    )
                )
                .Select(shot => new VisibleProjectile(shot.Position, shot.Velocity))
                .ToArray();
            return new CombatObservation(observer, own, visible.ToArray(), shots);
        }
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
