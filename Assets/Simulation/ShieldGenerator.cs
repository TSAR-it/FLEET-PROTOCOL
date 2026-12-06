using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public sealed class ShieldGenerator
    {
        private readonly float recharge;
        private readonly float rechargePower;
        private readonly int overheatTicks;
        private int overheatedUntil;
        private int disabledUntil;

        public ShieldGenerator(
            float radius,
            float capacity,
            float recharge,
            int overheatTicks,
            ArmorZone mount,
            float? rechargePower = null
        )
        {
            if (!(radius > 0) || !float.IsFinite(radius))
                throw new ArgumentOutOfRangeException(nameof(radius));
            if (!(capacity > 0) || !float.IsFinite(capacity))
                throw new ArgumentOutOfRangeException(nameof(capacity));
            if (!(recharge >= 0) || !float.IsFinite(recharge))
                throw new ArgumentOutOfRangeException(nameof(recharge));
            if (overheatTicks < 1)
                throw new ArgumentOutOfRangeException(nameof(overheatTicks));

            Radius = radius;
            Charge = Capacity = capacity;
            Mount = mount;
            this.recharge = recharge;
            this.rechargePower = rechargePower ?? recharge;
            if (!(this.rechargePower >= 0) || !float.IsFinite(this.rechargePower))
                throw new ArgumentOutOfRangeException(nameof(rechargePower));
            this.overheatTicks = overheatTicks;
        }

        public float Radius { get; }
        public float Capacity { get; }
        public float Charge { get; private set; }
        public ArmorZone Mount { get; }
        public bool Enabled { get; set; } = true;
        public bool MergeAllowed { get; set; } = true;
        public bool Destroyed { get; private set; }

        public bool Active(int tick) => Enabled && Operational(tick) && Charge > 0;

        public void IonDisable(int untilTick) => disabledUntil = Math.Max(disabledUntil, untilTick);

        internal void CheckMount(ShipSystems systems)
        {
            if (systems.Destroyed || systems.Armor(Mount) <= 0)
                Destroyed = true;
        }

        internal void Recharge(int tick, ShipSystems systems)
        {
            CheckMount(systems);
            if (Operational(tick) && Charge < Capacity && systems.TryPower(rechargePower))
                Charge = MathF.Min(Capacity, Charge + recharge * BattleSimulation.StepSeconds);
        }

        internal float Efficiency
        {
            get
            {
                float normalized = MathF.Min(1, Charge / (Capacity * 0.4f));
                return normalized * (2 - normalized);
            }
        }

        internal float Drain(float amount, int tick)
        {
            float absorbed = MathF.Min(Charge, amount);
            Charge -= absorbed;
            if (Charge <= 0)
                overheatedUntil = checked(tick + overheatTicks);
            return absorbed;
        }

        private bool Operational(int tick) =>
            !Destroyed && tick >= overheatedUntil && tick >= disabledUntil;
    }

    internal sealed class ShieldFields
    {
        private readonly IReadOnlyList<ShipBody> ships;

        internal ShieldFields(IReadOnlyList<ShipBody> ships)
        {
            this.ships = ships;
        }

        internal IReadOnlyList<ShipBody> Component(ShipBody first, float time, int tick)
        {
            var field = new List<ShipBody> { first };
            if (!first.Shield.MergeAllowed)
                return field;

            for (int i = 0; i < field.Count; i++)
            {
                ShipBody current = field[i];
                foreach (ShipBody candidate in ships)
                    if (
                        candidate.Fleet == first.Fleet
                        && candidate.CommandFleet == first.CommandFleet
                        && candidate.Shield?.MergeAllowed == true
                        && candidate.Shield.Active(tick)
                        && CombatSensors.CanTransmit(current, candidate, time)
                        && CombatSensors.CanTransmit(candidate, current, time)
                        && !field.Contains(candidate)
                        && Touching(current, candidate, time)
                    )
                        field.Add(candidate);
            }

            return field;
        }

        private static bool Touching(ShipBody first, ShipBody second, float time)
        {
            float reach = MathF.Min(first.RadioRange, second.RadioRange);
            float threshold = MathF.Min(reach, first.Shield.Radius + second.Shield.Radius);
            Vector2 difference =
                first.Motion.Position
                - second.Motion.Position
                + (first.Motion.Velocity - second.Motion.Velocity) * time;
            return difference.LengthSquared() <= threshold * threshold;
        }

        internal bool IsOuterEntry(ShipBody surface, Projectile shot, float time, int tick)
        {
            return !Component(surface, time, tick)
                .Any(member => member != surface && Inside(member, shot, time, -0.0001f));
        }

        internal static bool Inside(
            ShipBody shield,
            Projectile projectile,
            float time,
            float tolerance
        )
        {
            Vector2 offset =
                projectile.Position
                - shield.Motion.Position
                + (projectile.Velocity - shield.Motion.Velocity) * time;
            float radius = shield.Shield.Radius + projectile.Radius + tolerance;
            return offset.LengthSquared() < radius * radius;
        }

        internal float Absorb(ShipBody surface, Projectile shot, float incoming, int tick)
        {
            float remaining = incoming * surface.Shield.Efficiency;
            float absorbed = 0;
            var original = Component(surface, 0, tick);
            var active = original;
            while (remaining > 0.001f && active.Count > 0)
            {
                float share = remaining / active.Count;
                float distributed = 0;
                foreach (ShipBody member in active)
                    distributed += member.Shield.Drain(share, tick);
                absorbed += distributed;
                remaining -= distributed;
                if (remaining <= 0.001f)
                    break;

                // Only a surviving part that covers the point of impact can take the remainder.
                ShipBody touching = original.FirstOrDefault(member =>
                    member.Shield.Active(tick) && Inside(member, shot, 0, 0.0001f)
                );
                if (touching == null)
                    break;
                active = Component(touching, 0, tick);
            }
            return MathF.Min(incoming, absorbed);
        }
    }
}
