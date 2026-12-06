using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetProtocol.Simulation
{
    public enum ReinforcementResult
    {
        Accepted,
        NoShips,
        Unavailable,
        AlreadyReserved,
        CapacityExceeded,
        Closed,
    }

    [Serializable]
    public struct ReinforcementOrder
    {
        public int tick;
        public int[] ships;

        internal ReinforcementOrder Copy() =>
            new ReinforcementOrder { tick = tick, ships = (int[])ships.Clone() };
    }

    public sealed class ReinforcementSchedule
    {
        public const int TicksPerWave = 300 * BattleSimulation.TicksPerSecond;
        private readonly int limit;
        private readonly SortedDictionary<int, Registration> registered =
            new SortedDictionary<int, Registration>();
        private bool closed;

        public ReinforcementSchedule(int limit)
        {
            if (limit <= 0)
                throw new ArgumentOutOfRangeException(nameof(limit));
            this.limit = limit;
        }

        public int Used =>
            registered
                .Values.Where(ship => ship.Active || ship.PendingWave > 0)
                .Sum(ship => ship.Cost);
        public int Reserved =>
            registered.Values.Where(ship => ship.PendingWave > 0).Sum(ship => ship.Cost);
        public IReadOnlyList<int> Available =>
            registered.Where(entry => entry.Value.Available).Select(entry => entry.Key).ToArray();

        public static int WaveAt(int tick) => tick / TicksPerWave + 1;

        public void Register(int shipId, int cost, bool initiallyDeployed)
        {
            if (shipId <= 0 || cost <= 0)
                throw new ArgumentOutOfRangeException(nameof(shipId));
            if (initiallyDeployed && cost > limit - Used)
                throw new InvalidOperationException("The initial fleet exceeds its capacity.");
            registered.Add(shipId, new Registration(cost) { Active = initiallyDeployed });
        }

        public ReinforcementResult Request(int tick, IEnumerable<int> ids)
        {
            if (closed)
                return ReinforcementResult.Closed;
            int[] ships = ids.Distinct().OrderBy(id => id).ToArray();
            if (ships.Length == 0)
                return ReinforcementResult.NoShips;
            int earliest = WaveAt(tick) + 1;
            var requested = new List<Registration>(ships.Length);
            foreach (int id in ships)
            {
                if (!registered.TryGetValue(id, out var item) || item.Active || item.Lost)
                    return ReinforcementResult.Unavailable;
                if (item.PendingWave > 0)
                    return ReinforcementResult.AlreadyReserved;
                earliest = Math.Max(earliest, item.ReturnWave);
                requested.Add(item);
            }
            if (requested.Sum(ship => ship.Cost) > limit - Used)
                return ReinforcementResult.CapacityExceeded;

            foreach (Registration item in requested)
                item.PendingWave = earliest;
            return ReinforcementResult.Accepted;
        }

        public int ScheduledWave(int id) =>
            registered.TryGetValue(id, out var ship) ? ship.PendingWave : 0;

        public IReadOnlyList<int> Arrive(int tick)
        {
            if (closed)
                return Array.Empty<int>();
            var arrivals = new List<int>();
            int wave = WaveAt(tick);
            foreach (var entry in registered)
            {
                Registration item = entry.Value;
                if (item.PendingWave > 0 && item.PendingWave <= wave)
                {
                    item.PendingWave = 0;
                    item.Active = true;
                    arrivals.Add(entry.Key);
                }
            }
            return arrivals;
        }

        public void Depart(int id, int tick, bool lost)
        {
            if (!registered.TryGetValue(id, out var item) || !item.Active)
                return;
            item.Active = false;
            item.Lost = lost;
            if (!lost)
                item.ReturnWave = WaveAt(tick) + 2;
        }

        public void Close()
        {
            closed = true;
            foreach (Registration item in registered.Values)
                item.PendingWave = 0;
        }

        private sealed class Registration
        {
            internal Registration(int cost)
            {
                Cost = cost;
            }

            internal int Cost { get; }
            internal bool Active { get; set; }
            internal bool Lost { get; set; }
            internal int PendingWave { get; set; }
            internal int ReturnWave { get; set; }
            internal bool Available => !Active && !Lost && PendingWave == 0;
        }
    }
}
