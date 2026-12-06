using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public sealed partial class SkirmishScenario
    {
        private ReinforcementSchedule reinforcements;
        private FleetCatalog reinforcementCatalog;
        private Dictionary<int, FleetShip> reserveShipPlans;
        private bool reinforcementShields;
        private bool reinforcementSensorDamage;
        private ReinforcementOrder[] replayReinforcements;
        private int nextRecordedRequest;
        private readonly List<ReinforcementOrder> reinforcementLog = new List<ReinforcementOrder>();
        private readonly HashSet<int> previouslyLost = new HashSet<int>();
        private IReadOnlyList<int> arriving = Array.Empty<int>();

        public bool CanRequestReinforcements =>
            reinforcements != null
            && !IsComplete
            && Battle.Ships.Any(ship => ship.Id == FlagshipId)
            && replayReinforcements == null;

        public IReadOnlyList<int> ReinforcementCandidates =>
            CanRequestReinforcements ? reinforcements.Available : Array.Empty<int>();

        public IReadOnlyList<int> ReinforcementsArriving => arriving;
        public int ReservedCapacity => reinforcements?.Reserved ?? 0;
        public int ReinforcementWave => ReinforcementSchedule.WaveAt(Battle.Tick);

        public string ReinforcementName(int id) =>
            reserveShipPlans != null && reserveShipPlans.TryGetValue(id, out var savedShip)
                ? reinforcementCatalog.Find(savedShip.variant).name
            : roster.TryGetValue(id, out var model) ? model.name
            : id.ToString();

        public int ScheduledReinforcementWave(int id) => reinforcements?.ScheduledWave(id) ?? 0;

        internal IReadOnlyList<ReinforcementOrder> ReinforcementLog => reinforcementLog;

        internal bool Participated(int id) =>
            crews.Any(crew => crew.Ship.Id == id && crew.Ship.Fleet == Blue);

        public ReinforcementResult RequestReinforcements(params int[] ids)
        {
            if (!CanRequestReinforcements)
                return ReinforcementResult.Closed;
            var result = reinforcements.Request(Battle.Tick, ids);
            if (result == ReinforcementResult.Accepted)
                reinforcementLog.Add(
                    new ReinforcementOrder { tick = Battle.Tick, ships = (int[])ids.Clone() }
                );
            return result;
        }

        internal void ConfigureReinforcements(
            FleetCatalog catalog,
            int limit,
            FleetShip[] initial,
            FleetShip[] reserves,
            bool shieldRules,
            ReinforcementOrder[] recorded = null,
            bool sensorDamageRules = false
        )
        {
            reinforcementCatalog = catalog;
            reinforcementShields = shieldRules;
            reinforcementSensorDamage = sensorDamageRules;
            reinforcements = new ReinforcementSchedule(limit);
            reserves ??= Array.Empty<FleetShip>();
            reserveShipPlans = reserves.ToDictionary(ship => ship.id);
            replayReinforcements = recorded;
            foreach (FleetShip ship in initial)
                reinforcements.Register(
                    ship.id,
                    catalog.Find(ship.variant).capacity,
                    initiallyDeployed: true
                );
            foreach (FleetShip ship in reserves)
                reinforcements.Register(
                    ship.id,
                    catalog.Find(ship.variant).capacity,
                    initiallyDeployed: false
                );
        }

        private void AdvanceReinforcements()
        {
            if (reinforcements == null)
                return;
            while (
                replayReinforcements != null
                && nextRecordedRequest < replayReinforcements.Length
                && replayReinforcements[nextRecordedRequest].tick == Battle.Tick
            )
            {
                reinforcements.Request(
                    Battle.Tick,
                    replayReinforcements[nextRecordedRequest].ships
                );
                nextRecordedRequest++;
            }

            arriving = reinforcements.Arrive(Battle.Tick);
            foreach (int id in arriving)
            {
                var returning = crews.FirstOrDefault(crew => crew.Ship.Id == id);
                if (returning == null)
                    AddFleet(
                        reinforcementCatalog,
                        new[] { reserveShipPlans[id] },
                        reinforcementShields,
                        arriving: true,
                        sensorDamageRules: reinforcementSensorDamage
                    );
                else
                {
                    Vector2 spawn = ReinforcementSpawn();
                    Battle.ReturnShip(returning.Ship, new MotionState(spawn, Vector2.Zero, 0));
                    returning.Evacuated = false;
                    returning.Withdrawing = false;
                    returning.Departure = new WarpDeparture();
                    returning.Ship.CommandFleet = id;
                    returning.UnderPlayerCommand = false;
                }
            }
        }

        private Vector2 ReinforcementSpawn()
        {
            Vector2 gate = WarpZone(Blue);
            for (int i = 0; ; i++)
            {
                Vector2 spawn = gate - new Vector2(i * 10, 0);
                if (
                    !Battle.Ships.Any(ship =>
                        Vector2.DistanceSquared(ship.Motion.Position, spawn) <= 64
                    )
                )
                    return spawn;
            }
        }

        private void RecordReinforcementLosses()
        {
            if (reinforcements == null)
                return;
            foreach (Combatant crew in crews)
            {
                if (crew.Ship.Fleet != Blue)
                    continue;
                if (crew.Evacuated)
                    reinforcements.Depart(crew.Ship.Id, Math.Max(0, Battle.Tick - 1), lost: false);
                else if (
                    (crew.Ship.Systems.Destroyed || crew.Surrendered)
                    && previouslyLost.Add(crew.Ship.Id)
                )
                    reinforcements.Depart(crew.Ship.Id, Math.Max(0, Battle.Tick - 1), lost: true);
            }
        }
    }
}
