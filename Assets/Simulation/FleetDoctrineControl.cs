using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetProtocol.Simulation
{
    internal sealed class FleetDoctrineControl
    {
        private const int StartingPoints = 6;
        private const int MaximumPoints = 20;
        private const int SwitchCost = 2;
        private const int FreeWindow = 6 * BattleSimulation.TicksPerSecond;
        private const int ChargeInterval = 3 * BattleSimulation.TicksPerSecond;

        private readonly bool dynamicEconomy;
        private readonly DoctrineProgram[] programs;
        private readonly DoctrineSwitch[] playback;
        private readonly List<DoctrineSwitch> history = new List<DoctrineSwitch>();
        private bool freeAvailable = true;
        private int cursor;

        internal FleetDoctrineControl(
            DoctrineProgram primary,
            string[] reserveDoctrines,
            DoctrineSwitch[] playback,
            bool dynamicEconomy = false
        )
        {
            this.dynamicEconomy = dynamicEconomy;
            Points = dynamicEconomy ? 30 : StartingPoints;
            programs = new[] { primary }
                .Concat(reserveDoctrines.Select(DoctrineProgram.Parse))
                .ToArray();
            this.playback = playback ?? Array.Empty<DoctrineSwitch>();
            Orders = history.AsReadOnly();
        }

        internal int Active { get; private set; }
        internal int Points { get; private set; }
        internal IReadOnlyList<DoctrineSwitch> Orders { get; }
        internal HashSet<int> Receivers { get; private set; } = new HashSet<int>();

        internal bool CanSwitch(BattleSimulation battle, int flagshipId, int slot) =>
            slot >= 0
            && slot < programs.Length
            && slot != Active
            && battle.Ships.Any(ship => ship.Id == flagshipId)
            && (IsFree(battle.Tick) || Points >= Cost(battle, flagshipId));

        internal bool Switch(BattleSimulation battle, int flagshipId, int slot)
        {
            if (!CanSwitch(battle, flagshipId, slot))
                return false;
            if (IsFree(battle.Tick))
                freeAvailable = false;
            else
                Points -= Cost(battle, flagshipId);
            Active = slot;
            history.Add(new DoctrineSwitch { tick = battle.Tick, slot = slot });
            return true;
        }

        internal void BeginTick(BattleSimulation battle, int flagshipId)
        {
            while (cursor < playback.Length && playback[cursor].tick == battle.Tick)
                Switch(battle, flagshipId, playback[cursor++].slot);

            var flagship = battle.Ships.FirstOrDefault(ship => ship.Id == flagshipId);
            int interval = dynamicEconomy ? 4 * BattleSimulation.TicksPerSecond : ChargeInterval;
            if (flagship != null && battle.Tick > 0 && battle.Tick % interval == 0)
                Points = dynamicEconomy ? Points + 1 : Math.Min(MaximumPoints, Points + 1);

            if (history.Count > 0)
            {
                var fleet = battle
                    .Ships.Where(ship => ship.Fleet == SkirmishScenario.Blue)
                    .ToArray();
                Receivers = CombatSensors.Reachable(fleet, flagship, incoming: false);
            }
        }

        internal DoctrineProgram Program(int slot) => programs[slot];

        private int Cost(BattleSimulation battle, int flagshipId)
        {
            if (!dynamicEconomy)
                return SwitchCost;
            ShipBody flagship = battle.Ships.First(ship => ship.Id == flagshipId);
            int ships = battle.Ships.Count(ship =>
                ship.Fleet == flagship.Fleet
                && ship.CommandFleet == flagship.CommandFleet
                && !ship.IsLandingCraft
            );
            return (int)Math.Ceiling(10 + 2 * Math.Pow(ships, 0.75));
        }

        private bool IsFree(int tick) => freeAvailable && tick < FreeWindow;
    }
}
