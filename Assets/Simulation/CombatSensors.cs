using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    internal sealed class CombatSensors
    {
        private readonly Dictionary<int, Dictionary<int, RadarContact>> returns =
            new Dictionary<int, Dictionary<int, RadarContact>>();

        private const int RadarRetentionTicks = 8 * BattleSimulation.TicksPerSecond;
        private const int PassiveRetentionTicks = 3 * BattleSimulation.TicksPerSecond;
        private readonly bool retainHistory;
        private readonly Dictionary<int, Dictionary<int, RadarContact>> inboxes =
            new Dictionary<int, Dictionary<int, RadarContact>>();
        private readonly Dictionary<
            int,
            Dictionary<(int source, int emitter), RadioSector>
        > passiveInboxes =
            new Dictionary<int, Dictionary<(int source, int emitter), RadioSector>>();

        internal CombatSensors(bool retainHistory = false)
        {
            this.retainHistory = retainHistory;
        }

        internal void Sweep(BattleSimulation battle)
        {
            if (!retainHistory)
                returns.Clear();
            var passive = new Dictionary<int, Dictionary<(int source, int emitter), RadioSector>>();
            foreach (ShipBody source in battle.Ships)
            {
                if (!returns.TryGetValue(source.Id, out var contacts))
                    returns.Add(source.Id, contacts = new Dictionary<int, RadarContact>());
                Forget(contacts, pair =>
                    battle.Tick - pair.Value.SampledTick > RadarRetentionTicks
                );
                if (retainHistory && source.PassiveRange > 0)
                    SampleRadio(battle, source, passive);
                if (source.RadarRange <= 0)
                    continue;
                foreach (ShipBody target in battle.Ships)
                {
                    if (target.Fleet == source.Fleet)
                        continue;

                    float distance = Vector2.Distance(
                        source.Motion.Position,
                        target.Motion.Position
                    );
                    if (distance > source.RadarRange)
                        continue;

                    float uncertainty = Math.Clamp(0.75f + 0.001f * distance * distance, 1, 12);
                    uint seed = Mix((uint)source.Id) ^ Mix((uint)target.Id + 0x9e3779b9u);
                    seed = Mix(seed ^ (uint)battle.Tick);
                    float radius = uncertainty * MathF.Sqrt(Unit(seed));
                    float angle = 2 * MathF.PI * Unit(Mix(seed ^ 0x85ebca6bu));
                    var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
                    Vector2 measured = target.Motion.Position + offset;
                    Vector2 velocity = Vector2.Zero;
                    if (
                        contacts.TryGetValue(target.Id, out var last)
                        && last.SampledTick < battle.Tick
                    )
                    {
                        float elapsed =
                            (battle.Tick - last.SampledTick) * BattleSimulation.StepSeconds;
                        velocity = (measured - last.Position) / elapsed;
                        if (velocity.LengthSquared() > 225)
                            velocity = Vector2.Normalize(velocity) * 15;
                    }
                    contacts[target.Id] = new RadarContact(
                        source.Id,
                        measured,
                        uncertainty,
                        battle.Tick,
                        velocity
                    );
                }
            }

            if (!retainHistory)
                return;
            var live = new HashSet<int>(battle.Ships.Select(ship => ship.Id));
            Forget(returns, pair => !live.Contains(pair.Key));
            Forget(inboxes, pair => !live.Contains(pair.Key));
            Forget(passiveInboxes, pair => !live.Contains(pair.Key));
            foreach (ShipBody target in battle.Ships)
            {
                if (!inboxes.TryGetValue(target.Id, out var observations))
                    inboxes.Add(target.Id, observations = new Dictionary<int, RadarContact>());
                if (!passiveInboxes.TryGetValue(target.Id, out var radio))
                    passiveInboxes.Add(
                        target.Id,
                        radio = new Dictionary<(int source, int emitter), RadioSector>()
                    );

                Forget(observations, pair =>
                    battle.Tick - pair.Value.SampledTick > RadarRetentionTicks
                );
                Forget(radio, pair => battle.Tick - pair.Value.SampledTick > PassiveRetentionTicks);
                var faction = battle.Ships.Where(ship => ship.Fleet == target.Fleet).ToArray();
                var sources = Reachable(faction, target, incoming: true);
                foreach (int source in sources)
                {
                    if (returns.TryGetValue(source, out var echoes))
                        foreach (var echo in echoes)
                            KeepBest(observations, echo);
                    if (passive.TryGetValue(source, out var signals))
                        foreach (var signal in signals)
                            radio[signal.Key] = signal.Value;
                }
            }
        }

        private static void SampleRadio(
            BattleSimulation battle,
            ShipBody source,
            Dictionary<int, Dictionary<(int source, int emitter), RadioSector>> passive
        )
        {
            var signals = new Dictionary<(int source, int emitter), RadioSector>();
            foreach (ShipBody emitter in battle.Ships)
            {
                if (source.Fleet == emitter.Fleet)
                    continue;

                Vector2 offset = emitter.Motion.Position - source.Motion.Position;
                float radio =
                    emitter.RadioSilent || !InBeam(emitter, -offset) ? 0 : emitter.RadioRange;
                float radar = emitter.RadarRange;
                float limit = MathF.Min(
                    source.PassiveRange,
                    MathF.Max(radio * 1.4f, radar * 1.15f)
                );
                if (limit <= 0 || offset.LengthSquared() > limit * limit)
                    continue;

                float bearing = MathF.Atan2(offset.Y, offset.X);
                uint random = Mix((uint)source.Id ^ Mix((uint)emitter.Id) ^ (uint)battle.Tick);
                float left = 0.1f + Unit(random) * 0.24f;
                float right = 0.15f + Unit(Mix(random ^ 0x85ebca6bu)) * 0.26f;
                signals[(source.Id, emitter.Id)] = new RadioSector(
                    source.Id,
                    source.Motion.Position,
                    bearing - left,
                    bearing + right,
                    limit,
                    battle.Tick
                );
            }
            passive[source.Id] = signals;
        }

        private static void Forget<TKey, TValue>(
            Dictionary<TKey, TValue> records,
            Func<KeyValuePair<TKey, TValue>, bool> expired
        )
        {
            foreach (var key in records.Where(expired).Select(pair => pair.Key).ToArray())
                records.Remove(key);
        }

        private static void KeepBest(
            Dictionary<int, RadarContact> received,
            KeyValuePair<int, RadarContact> pair
        )
        {
            if (
                !received.TryGetValue(pair.Key, out var best)
                || pair.Value.SampledTick > best.SampledTick
                || (
                    pair.Value.SampledTick == best.SampledTick
                    && pair.Value.Uncertainty < best.Uncertainty
                )
            )
                received[pair.Key] = pair.Value;
        }

        internal RadarContact[] Receive(
            IEnumerable<ShipBody> sources,
            HashSet<int> visuallyIdentified,
            ShipBody observer,
            int tick
        )
        {
            if (retainHistory && inboxes.TryGetValue(observer.Id, out var memory))
                return memory
                    .Where(pair => !visuallyIdentified.Contains(pair.Key))
                    .Select(pair => pair.Value.EstimateAt(tick))
                    .ToArray();

            var received = new Dictionary<int, RadarContact>();
            foreach (ShipBody source in sources)
            {
                if (!returns.TryGetValue(source.Id, out var contacts))
                    continue;

                foreach (var pair in contacts)
                {
                    if (visuallyIdentified.Contains(pair.Key))
                        continue;
                    if (
                        !received.TryGetValue(pair.Key, out var best)
                        || pair.Value.Uncertainty < best.Uncertainty
                    )
                        received[pair.Key] = pair.Value;
                }
            }

            return received.Values.ToArray();
        }

        internal RadioSector[] Radio(ShipBody observer, HashSet<int> visuallyIdentified)
        {
            return retainHistory && passiveInboxes.TryGetValue(observer.Id, out var sectors)
                ? sectors
                    .Where(sector => !visuallyIdentified.Contains(sector.Key.emitter))
                    .Select(sector => sector.Value)
                    .ToArray()
                : Array.Empty<RadioSector>();
        }

        internal static bool CanTransmit(ShipBody sender, ShipBody receiver, float time = 0)
        {
            Vector2 offset =
                receiver.Motion.Position
                - sender.Motion.Position
                + (receiver.Motion.Velocity - sender.Motion.Velocity) * time;
            return sender.Fleet == receiver.Fleet
                && !sender.RadioSilent
                && sender.RadioRange > 0
                && receiver.RadioReceiverEnabled
                && offset.LengthSquared() <= sender.RadioRange * sender.RadioRange
                && InBeam(sender, offset);
        }

        private static bool InBeam(ShipBody sender, Vector2 offset) =>
            sender.RadioArc >= 2 * MathF.PI
            || MathF.Abs(
                MathF.IEEERemainder(
                    MathF.Atan2(offset.Y, offset.X) - sender.RadioBearing,
                    2 * MathF.PI
                )
            )
                <= sender.RadioArc / 2;

        internal static HashSet<int> Reachable(ShipBody[] ships, ShipBody origin, bool incoming)
        {
            var found = new HashSet<int>();
            if (origin == null)
                return found;

            var pending = new Queue<ShipBody>();
            found.Add(origin.Id);
            pending.Enqueue(origin);
            while (pending.TryDequeue(out var current))
            {
                foreach (ShipBody other in ships)
                {
                    if (
                        CanTransmit(incoming ? other : current, incoming ? current : other)
                        && found.Add(other.Id)
                    )
                        pending.Enqueue(other);
                }
            }
            return found;
        }

        private static float Unit(uint value) => (value >> 8) * (1f / 16777216f);

        private static uint Mix(uint value)
        {
            unchecked
            {
                value ^= value >> 16;
                value *= 0x7feb352du;
                value ^= value >> 15;
                value *= 0x846ca68bu;
                return value ^ (value >> 16);
            }
        }
    }

    public readonly struct RadarContact
    {
        internal RadarContact(
            int sourceId,
            Vector2 position,
            float uncertainty,
            int sampledTick,
            Vector2 velocity = default
        )
        {
            SourceId = sourceId;
            Position = position;
            Uncertainty = uncertainty;
            SampledTick = sampledTick;
            Velocity = velocity;
        }

        internal RadarContact EstimateAt(int tick)
        {
            float age = (tick - SampledTick) * BattleSimulation.StepSeconds;
            return new RadarContact(
                SourceId,
                Position + Velocity * age,
                Uncertainty + age * 1.4f,
                SampledTick,
                Velocity
            );
        }

        public Vector2 Velocity { get; }
        public int SourceId { get; }
        public Vector2 Position { get; }
        public float Uncertainty { get; }
        public int SampledTick { get; }
    }

    public readonly struct RadioSector
    {
        internal RadioSector(
            int receiverId,
            Vector2 origin,
            float left,
            float right,
            float outerRadius,
            int sampledTick
        )
        {
            ReceiverId = receiverId;
            Origin = origin;
            Left = left;
            Right = right;
            OuterRadius = outerRadius;
            SampledTick = sampledTick;
        }

        public int ReceiverId { get; }
        public Vector2 Origin { get; }
        public float Left { get; }
        public float Right { get; }
        public float OuterRadius { get; }
        public int SampledTick { get; }
    }
}
