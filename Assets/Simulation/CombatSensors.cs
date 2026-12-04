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

        internal void Sweep(BattleSimulation battle)
        {
            returns.Clear();
            foreach (ShipBody source in battle.Ships)
            {
                if (source.RadarRange <= 0)
                    continue;

                var contacts = new Dictionary<int, RadarContact>();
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
                    contacts.Add(
                        target.Id,
                        new RadarContact(
                            source.Id,
                            target.Motion.Position + offset,
                            uncertainty,
                            battle.Tick
                        )
                    );
                }
                returns.Add(source.Id, contacts);
            }
        }

        internal RadarContact[] Receive(
            IEnumerable<ShipBody> sources,
            HashSet<int> visuallyIdentified
        )
        {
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
                    ShipBody sender = incoming ? other : current;
                    if (
                        sender.RadioRange > 0
                        && Vector2.DistanceSquared(current.Motion.Position, other.Motion.Position)
                            <= sender.RadioRange * sender.RadioRange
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
        internal RadarContact(int sourceId, Vector2 position, float uncertainty, int sampledTick)
        {
            SourceId = sourceId;
            Position = position;
            Uncertainty = uncertainty;
            SampledTick = sampledTick;
        }

        public int SourceId { get; }
        public Vector2 Position { get; }
        public float Uncertainty { get; }
        public int SampledTick { get; }
    }
}
