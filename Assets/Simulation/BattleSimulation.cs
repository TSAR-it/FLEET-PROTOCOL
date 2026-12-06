using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public sealed class BattleSimulation
    {
        public const int TicksPerSecond = 30;
        public const float StepSeconds = 1f / TicksPerSecond;

        private readonly HashSet<int> shipIds = new HashSet<int>();
        private readonly List<ShipBody> ships = new List<ShipBody>();
        private readonly List<Projectile> projectiles = new List<Projectile>();
        private readonly List<BattleContact> contacts = new List<BattleContact>();
        private readonly List<ShipBody> destroyedShips = new List<ShipBody>();
        private readonly float restitution;
        private int nextProjectileId = 1;

        public BattleSimulation(float restitution = 0.65f)
        {
            if (!(restitution >= 0 && restitution <= 1))
                throw new ArgumentOutOfRangeException(nameof(restitution));

            this.restitution = restitution;
            Ships = ships.AsReadOnly();
            Projectiles = projectiles.AsReadOnly();
            Contacts = contacts.AsReadOnly();
        }

        public int Tick { get; private set; }

        public void EquipShield(ShipBody ship, ShieldGenerator shield)
        {
            RequireShip(ship);
            if (ship.Systems == null || shield == null || shield.Radius <= ship.Radius)
                throw new ArgumentException(
                    "A shield requires intact ship systems and must extend beyond the hull.",
                    nameof(shield)
                );
            if (ship.Shield != null || ships.Any(body => ReferenceEquals(body.Shield, shield)))
                throw new InvalidOperationException(
                    "The generator and mounting ship must belong to a single installation."
                );
            ship.Shield = shield;
            shield.CheckMount(ship.Systems);
        }

        public IReadOnlyList<ShipBody> Ships { get; }
        public IReadOnlyList<Projectile> Projectiles { get; }
        public IReadOnlyList<BattleContact> Contacts { get; }
        internal IReadOnlyList<ShipBody> DestroyedShips => destroyedShips;

        public ShipBody AddShip(
            int id,
            int fleet,
            float radius,
            float mass,
            float speedLimit,
            MotionState motion,
            ShipSystems systems = null
        )
        {
            if (id <= 0 || shipIds.Contains(id))
                throw new ArgumentException("Ship IDs must be positive and unique.", nameof(id));

            RequirePositive(radius, nameof(radius));
            RequirePositive(mass, nameof(mass));
            RequirePositive(speedLimit, nameof(speedLimit));
            RequireFinite(motion.Position, nameof(motion));
            RequireFinite(motion.Velocity, nameof(motion));
            if (!float.IsFinite(motion.Heading) || !float.IsFinite(motion.AngularVelocity))
                throw new ArgumentOutOfRangeException(nameof(motion));

            var body = new ShipBody(id, fleet, radius, mass, speedLimit, motion);
            body.Systems = systems;
            shipIds.Add(id);
            ships.Add(body);
            ships.Sort((first, second) => first.Id.CompareTo(second.Id));
            return body;
        }

        internal void RemoveShip(ShipBody ship)
        {
            ships.Remove(ship);
        }

        internal void ReturnShip(ShipBody ship, MotionState motion)
        {
            if (!shipIds.Contains(ship.Id) || ships.Contains(ship) || ship.Systems.Destroyed)
                throw new InvalidOperationException("The ship cannot be deployed again.");
            ship.Motion = motion;
            ship.Thrust = Vector2.Zero;
            ship.AngularThrust = 0;
            ships.Add(ship);
            ships.Sort((first, second) => first.Id.CompareTo(second.Id));
        }

        public void SetThrust(ShipBody ship, Vector2 acceleration, float angularAcceleration = 0)
        {
            RequireShip(ship);
            RequireFinite(acceleration, nameof(acceleration));
            if (!float.IsFinite(angularAcceleration))
                throw new ArgumentOutOfRangeException(nameof(angularAcceleration));

            ship.Thrust = acceleration;
            ship.AngularThrust = angularAcceleration;
        }

        public Projectile Launch(
            ShipBody source,
            Vector2 muzzleVelocity,
            float radius,
            float mass,
            int lifetimeTicks
        )
        {
            RequireShip(source);
            RequireFinite(muzzleVelocity, nameof(muzzleVelocity));
            RequirePositive(muzzleVelocity.Length(), nameof(muzzleVelocity));
            RequirePositive(radius, nameof(radius));
            RequirePositive(mass, nameof(mass));
            if (lifetimeTicks <= 0)
                throw new ArgumentOutOfRangeException(nameof(lifetimeTicks));

            Vector2 start =
                source.Motion.Position
                + Vector2.Normalize(muzzleVelocity) * (source.Radius + radius);
            var shot = new Projectile(
                nextProjectileId,
                source.Id,
                source.Fleet,
                start,
                source.Motion.Velocity + muzzleVelocity,
                radius,
                mass,
                checked(Tick + lifetimeTicks)
            );
            projectiles.Add(shot);
            nextProjectileId++;
            return shot;
        }

        public void Step()
        {
            contacts.Clear();
            destroyedShips.Clear();
            foreach (ShipBody ship in ships)
            {
                ship.Shield?.CheckMount(ship.Systems);
                ship.CheckSensorMounts();
                ship.Motion = ship.Motion.Accelerate(
                    ship.Thrust,
                    ship.AngularThrust,
                    ship.SpeedLimit,
                    StepSeconds
                );
            }

            float remaining = StepSeconds;
            int iterations = 0;
            int contactLimit = Math.Max(64, ships.Count * ships.Count * 4 + projectiles.Count);
            while (FindContact(remaining, out Candidate contact))
            {
                if (++iterations > contactLimit)
                    throw new InvalidOperationException(
                        "The contact solver did not converge within this tick."
                    );

                Advance(contact.Time);
                remaining -= contact.Time;
                float timeInTick = StepSeconds - remaining;

                if (contact.Projectile == null)
                    ResolveCollision(contact.FirstShip, contact.Target, timeInTick);
                else if (contact.Shield)
                    ResolveShieldImpact(contact.Projectile, contact.Target, timeInTick);
                else
                    ResolveImpact(contact.Projectile, contact.Target, timeInTick);
            }

            Advance(remaining);
            Tick++;
            projectiles.RemoveAll(projectile => projectile.ExpiresAt <= Tick);
        }

        private bool FindContact(float remaining, out Candidate contact)
        {
            contact = default;
            float earliest = float.PositiveInfinity;

            // Ship pairs precede projectile impacts at exact ties. Both collections use stable ID order.
            for (int i = 0; i < ships.Count; i++)
            for (int j = i + 1; j < ships.Count; j++)
            {
                ShipBody first = ships[i];
                ShipBody second = ships[j];
                if (
                    SweptCircle.TryContact(
                        first.Motion.Position - second.Motion.Position,
                        first.Motion.Velocity - second.Motion.Velocity,
                        first.Radius + second.Radius,
                        remaining,
                        out float time
                    )
                    && time < earliest
                )
                {
                    earliest = time;
                    contact = new Candidate(first, second, null, time);
                }
            }

            foreach (Projectile projectile in projectiles)
            foreach (ShipBody ship in ships)
            {
                if (
                    (ship.Id != projectile.SourceId || projectile.CanHitSource)
                    && SweptCircle.TryContact(
                        projectile.Position - ship.Motion.Position,
                        projectile.Velocity - ship.Motion.Velocity,
                        projectile.Radius + ship.Radius,
                        remaining,
                        out float time
                    )
                    && time < earliest
                )
                {
                    earliest = time;
                    contact = new Candidate(null, ship, projectile, time);
                }
            }

            ShieldFields fields = null;
            foreach (ShipBody ship in ships)
            {
                if (ship.Shield?.Active(Tick) != true)
                    continue;
                fields ??= new ShieldFields(ships);
                foreach (Projectile projectile in projectiles)
                {
                    if (
                        !ShieldFields.Inside(ship, projectile, 0, 0.0001f)
                        && SweptCircle.TryContact(
                            projectile.Position - ship.Motion.Position,
                            projectile.Velocity - ship.Motion.Velocity,
                            ship.Shield.Radius + projectile.Radius,
                            remaining,
                            out float time
                        )
                        && time < earliest
                        && fields.IsOuterEntry(ship, projectile, time, Tick)
                    )
                    {
                        earliest = time;
                        contact = new Candidate(null, ship, projectile, time, shield: true);
                    }
                }
            }

            return contact.Target != null;
        }

        private void Advance(float time)
        {
            foreach (ShipBody ship in ships)
                ship.Motion = ship.Motion.Advance(time);
            foreach (Projectile projectile in projectiles)
                projectile.Position += projectile.Velocity * time;
        }

        private void ResolveCollision(ShipBody first, ShipBody second, float time)
        {
            Vector2 firstVelocity = first.Motion.Velocity;
            Vector2 secondVelocity = second.Motion.Velocity;
            Vector2 offset = first.Motion.Position - second.Motion.Position;
            float distance = offset.Length();
            Vector2 relativeVelocity = firstVelocity - secondVelocity;
            Vector2 normal = distance > 0 ? offset / distance : Vector2.UnitX;
            if (distance == 0 && relativeVelocity != Vector2.Zero)
                normal = -Vector2.Normalize(relativeVelocity);

            Vector2 contactPoint = second.Motion.Position + normal * second.Radius;
            float lost = CollisionImpulse.Resolve(
                ref firstVelocity,
                first.Mass,
                ref secondVelocity,
                second.Mass,
                normal,
                restitution
            );
            // Separate by a small contact slop to avoid resolving roundoff overlap at the same time.
            float separation = MathF.Max(0, first.Radius + second.Radius + 0.0001f - distance);
            float firstShare = second.Mass / (first.Mass + second.Mass);
            first.Motion = first.Motion.WithTranslation(
                first.Motion.Position + normal * (separation * firstShare),
                firstVelocity
            );
            second.Motion = second.Motion.WithTranslation(
                second.Motion.Position - normal * (separation * (1 - firstShare)),
                secondVelocity
            );
            ApplyDamage(first, -normal, lost * 0.004f);
            ApplyDamage(second, normal, lost * 0.004f);
            contacts.Add(
                new BattleContact(
                    ContactKind.ShipCollision,
                    first.Id,
                    second.Id,
                    time,
                    contactPoint,
                    lost
                )
            );
        }

        private void ResolveShieldImpact(Projectile projectile, ShipBody surface, float time)
        {
            var relative = projectile.Velocity - surface.Motion.Velocity;
            float energy = projectile.Mass * relative.LengthSquared() * 0.5f;
            if (energy <= 0)
                return;

            var fields = new ShieldFields(ships);
            float absorbed = fields.Absorb(surface, projectile, energy, Tick);
            contacts.Add(
                new BattleContact(
                    ContactKind.ShieldImpact,
                    projectile.SourceId,
                    surface.Id,
                    time,
                    projectile.Position,
                    absorbed
                )
            );
            if (absorbed >= energy)
                projectiles.Remove(projectile);
            else
                projectile.Velocity =
                    surface.Motion.Velocity
                    + relative * MathF.Sqrt(MathF.Max(0, 1 - absorbed / energy));
        }

        private void ResolveImpact(Projectile projectile, ShipBody ship, float time)
        {
            Vector2 relativeVelocity = projectile.Velocity - ship.Motion.Velocity;
            float reducedMass = projectile.Mass / (1 + projectile.Mass / ship.Mass);
            float energy = 0.5f * reducedMass * relativeVelocity.LengthSquared();
            Vector2 outward = projectile.Position - ship.Motion.Position;
            if (outward.LengthSquared() == 0)
                outward = -relativeVelocity;
            bool ricochet = false;
            if (outward.LengthSquared() > 0 && relativeVelocity.LengthSquared() > 0)
            {
                float alignment = Vector2.Dot(
                    Vector2.Normalize(outward),
                    -Vector2.Normalize(relativeVelocity)
                );
                if (ship.Systems != null && alignment >= 0 && alignment < 0.18f)
                {
                    Vector2 normal = Vector2.Normalize(outward);
                    projectile.Velocity =
                        ship.Motion.Velocity + Vector2.Reflect(relativeVelocity, normal) * 0.6f;
                    projectile.Position =
                        ship.Motion.Position + normal * (ship.Radius + projectile.Radius + 0.0001f);
                    projectile.CanHitSource = true;
                    ricochet = true;
                }
                else
                    ApplyDamage(ship, outward, energy * 0.04f);
            }
            contacts.Add(
                new BattleContact(
                    ContactKind.ProjectileImpact,
                    projectile.SourceId,
                    ship.Id,
                    time,
                    projectile.Position,
                    energy
                )
            );
            if (!ricochet)
                projectiles.Remove(projectile);
        }

        private void ApplyDamage(ShipBody ship, Vector2 outward, float damage)
        {
            if (ship.Systems == null || damage <= 0)
                return;
            ship.Systems.Damage(ShipSystems.LocateArmor(ship.Motion.Heading, outward), damage);
            ship.Shield?.CheckMount(ship.Systems);
            ship.CheckSensorMounts();
            if (ship.Systems.Destroyed)
            {
                destroyedShips.Add(ship);
                RemoveShip(ship);
            }
        }

        private void RequireShip(ShipBody ship)
        {
            if (!ships.Contains(ship))
                throw new ArgumentException("Ship is outside this simulation.", nameof(ship));
        }

        private static void RequireFinite(Vector2 value, string name)
        {
            if (!float.IsFinite(value.X) || !float.IsFinite(value.Y))
                throw new ArgumentOutOfRangeException(name);
        }

        private static void RequirePositive(float value, string name)
        {
            if (!(value > 0) || !float.IsFinite(value))
                throw new ArgumentOutOfRangeException(name);
        }

        private readonly struct Candidate
        {
            public Candidate(
                ShipBody firstShip,
                ShipBody target,
                Projectile projectile,
                float time,
                bool shield = false
            )
            {
                FirstShip = firstShip;
                Target = target;
                Projectile = projectile;
                Time = time;
                Shield = shield;
            }

            public bool Shield { get; }
            public ShipBody FirstShip { get; }
            public ShipBody Target { get; }
            public Projectile Projectile { get; }
            public float Time { get; }
        }
    }
}
