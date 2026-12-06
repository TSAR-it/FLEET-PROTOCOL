using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public enum RescueStatus
    {
        None,
        Breach,
        Approach,
        Boarding,
        Extraction,
        Rescued,
        Failed,
    }

    internal sealed class BoardingRescue
    {
        private const float LaunchRange = 24;
        private const float FlightSpeed = 14;
        private const float DockingTolerance = 0.6f;
        private const float DockingSpeed = 1.4f;
        private const float EntryRate = 12;
        private const float Protection = 1.5f;
        private const int SortiesPerCarrier = 2;
        private readonly Dictionary<int, int> hangars;
        private readonly List<Flight> flights = new List<Flight>();
        private readonly ShipBody target;
        private Flight extraction;
        private int nextId = 200;
        private float garrison = 9;
        private float crew = 8;
        private float defendersAboard = 4;
        private float attackers;

        internal BoardingRescue(ShipBody target, IEnumerable<int> carriers)
        {
            this.target = target;
            hangars = carriers.ToDictionary(id => id, _ => SortiesPerCarrier);
        }

        internal RescueStatus Status { get; private set; } = RescueStatus.Breach;
        internal ShipBody Target => target;
        internal bool SternOpen => target.Systems.Armor(ArmorZone.Stern) <= 0;
        internal bool Prize { get; private set; }
        internal bool Finished => Status == RescueStatus.Rescued || Status == RescueStatus.Failed;
        internal Vector2 Stern => target.Motion.Position - Forward(target) * (target.Radius + 1.1f);

        internal Vector2? StagingPoint(ShipBody ship)
        {
            if (
                Finished
                || Prize
                || !SternOpen
                || !hangars.TryGetValue(ship.Id, out int sorties)
                || sorties == 0
            )
                return null;
            return Stern - Forward(target) * 8;
        }

        internal void Prepare(BattleSimulation battle, Func<int, bool> canLaunch)
        {
            if (Finished)
                return;
            if (extraction != null)
            {
                Guide(battle, extraction, extraction.Carrier, Stern, returning: true);
                return;
            }
            if (SternOpen)
            {
                foreach (ShipBody carrier in battle.Ships.ToArray())
                {
                    if (
                        !hangars.TryGetValue(carrier.Id, out int available)
                        || available == 0
                        || !canLaunch(carrier.Id)
                        || carrier.Systems.Armor(ArmorZone.Bow) <= 0
                        || Vector2.DistanceSquared(carrier.Motion.Position, Stern)
                            > LaunchRange * LaunchRange
                        || flights.Any(flight => flight.Carrier == carrier && !flight.Docked)
                    )
                        continue;

                    var craft = Launch(battle, carrier, Stern);
                    flights.Add(new Flight(craft, carrier));
                    hangars[carrier.Id]--;
                }
            }

            foreach (Flight flight in flights)
                if (!flight.Docked)
                    Guide(battle, flight, target, Stern, returning: false);
        }

        internal void Resolve(BattleSimulation battle, bool canBreach, Func<int, bool> canLaunch)
        {
            if (Finished)
                return;
            if (extraction != null)
            {
                ResolveExtraction(battle);
                return;
            }

            if (!battle.Ships.Contains(target))
            {
                End(battle, RescueStatus.Failed);
                return;
            }
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                Flight flight = flights[i];
                if (flight.Docked)
                    continue;
                if (flight.Craft.Systems.Destroyed || flight.Energy <= 0)
                {
                    battle.RemoveShip(flight.Craft);
                    flights.RemoveAt(i);
                    continue;
                }
                if (SternOpen && AtDock(flight.Craft, target, Stern))
                {
                    battle.RemoveShip(flight.Craft);
                    flight.Docked = true;
                }
            }

            int entries = flights.Count(flight => flight.Docked);
            if (entries > 0)
            {
                Status = RescueStatus.Boarding;
                foreach (Flight flight in flights.Where(flight => flight.Docked))
                {
                    float entering = MathF.Min(
                        flight.Troops,
                        EntryRate * BattleSimulation.StepSeconds
                    );
                    flight.Troops -= entering;
                    attackers += entering;
                }
                ResolveInternalCombat(entries);
                if (crew <= 0 && garrison <= 0 && defendersAboard <= 0 && attackers >= 1)
                {
                    Prize = true;
                    target.Fleet = SkirmishScenario.Blue;
                    target.RadioRange = target.RadarRange = 0;
                    battle.SetThrust(target, Vector2.Zero);

                    var receiver = flights
                        .Where(flight => flight.Docked && battle.Ships.Contains(flight.Carrier))
                        .Select(flight => flight.Carrier)
                        .OrderBy(carrier => Vector2.DistanceSquared(carrier.Motion.Position, Stern))
                        .FirstOrDefault();
                    if (receiver == null)
                    {
                        End(battle, RescueStatus.Failed);
                        return;
                    }
                    var craft = Launch(battle, target, receiver.Motion.Position);
                    extraction = new Flight(craft, receiver);
                    foreach (Flight flight in flights)
                        battle.RemoveShip(flight.Craft);
                    flights.Clear();
                    Status = RescueStatus.Extraction;
                    return;
                }
                if (attackers < 0.001f)
                    flights.RemoveAll(flight => flight.Docked && flight.Troops < 0.001f);
            }

            if (flights.Count == 0)
            {
                bool hasSorties = battle.Ships.Any(ship =>
                    hangars.TryGetValue(ship.Id, out int count)
                    && count > 0
                    && canLaunch(ship.Id)
                    && ship.Systems.Armor(ArmorZone.Bow) > 0
                    && (
                        ship.Systems.MainDriveAvailable
                        || Vector2.DistanceSquared(ship.Motion.Position, Stern)
                            <= LaunchRange * LaunchRange
                    )
                );
                if (!hasSorties || (!SternOpen && !canBreach))
                {
                    End(battle, RescueStatus.Failed);
                    return;
                }
            }
            if (entries == 0)
                Status = SternOpen ? RescueStatus.Approach : RescueStatus.Breach;
        }

        private void ResolveInternalCombat(int sites)
        {
            float defenders = garrison + defendersAboard;
            bool crewDefending = defenders <= 0;
            if (crewDefending)
                defenders = crew;
            float effectiveProtection = 1 + (Protection - 1) / MathF.Sqrt(sites);
            float scale = 0.72f * BattleSimulation.StepSeconds;
            float attackingLoss = defenders * effectiveProtection * scale;
            float defendingLoss = MathF.Min(defenders, attackers / effectiveProtection * scale);
            attackers = MathF.Max(0, attackers - attackingLoss);
            if (crewDefending)
                crew -= defendingLoss;
            else if (defenders > 0)
            {
                garrison = MathF.Max(0, garrison - defendingLoss * (garrison / defenders));
                defendersAboard = MathF.Max(
                    0,
                    defendersAboard - defendingLoss * (defendersAboard / defenders)
                );
                if (garrison + defendersAboard < 0.001f)
                    garrison = defendersAboard = 0;
            }
        }

        private void ResolveExtraction(BattleSimulation battle)
        {
            if (
                !battle.Ships.Contains(extraction.Craft)
                || !battle.Ships.Contains(extraction.Carrier)
                || extraction.Energy <= 0
            )
            {
                End(battle, RescueStatus.Failed);
                return;
            }

            if (AtDock(extraction.Craft, extraction.Carrier, ReceiverPort(extraction)))
                End(battle, RescueStatus.Rescued);
        }

        private ShipBody Launch(BattleSimulation battle, ShipBody carrier, Vector2 destination)
        {
            Vector2 course = Direction(destination - carrier.Motion.Position, Forward(carrier));
            Vector2 position = carrier.Motion.Position + course * (carrier.Radius + 1.1f);
            var craft = battle.AddShip(
                nextId++,
                SkirmishScenario.Blue,
                0.65f,
                7,
                FlightSpeed,
                new MotionState(
                    position,
                    carrier.Motion.Velocity + course * 2,
                    MathF.Atan2(course.Y, course.X)
                ),
                new ShipSystems(12, 1, 0, 0, 0, 0, 0)
            );
            craft.IsLandingCraft = true;
            return craft;
        }

        private static void Guide(
            BattleSimulation battle,
            Flight flight,
            ShipBody destination,
            Vector2 dock,
            bool returning
        )
        {
            if (returning)
                dock = ReceiverPort(flight);

            Vector2 offset = flight.Craft.Motion.Position - destination.Motion.Position;
            Vector2 portDirection = Direction(dock - destination.Motion.Position, Vector2.UnitX);
            Vector2 approach = dock + portDirection * 3;
            float distance = (flight.Craft.Motion.Position - dock).Length();
            Vector2 goal =
                Vector2.Dot(Direction(offset, portDirection), portDirection) > 0.92f
                    ? dock
                    : approach + Direction(offset, portDirection) * 3;
            Vector2 desired =
                destination.Motion.Velocity
                + Vector2.Clamp(
                    (goal - flight.Craft.Motion.Position) * (distance < 3 ? 2 : 3),
                    new Vector2(-FlightSpeed),
                    new Vector2(FlightSpeed)
                );
            battle.SetThrust(flight.Craft, (desired - flight.Craft.Motion.Velocity) * 4);
            flight.Energy -= BattleSimulation.StepSeconds;
        }

        private static Vector2 ReceiverPort(Flight flight)
        {
            return flight.Carrier.Motion.Position
                + flight.RecoveryDirection * (flight.Carrier.Radius + 1.1f);
        }

        private static bool AtDock(ShipBody craft, ShipBody ship, Vector2 dock) =>
            Vector2.DistanceSquared(craft.Motion.Position, dock)
                <= DockingTolerance * DockingTolerance
            && Vector2.DistanceSquared(craft.Motion.Velocity, ship.Motion.Velocity)
                <= DockingSpeed * DockingSpeed;

        private static Vector2 Forward(ShipBody ship) =>
            new Vector2(MathF.Cos(ship.Motion.Heading), MathF.Sin(ship.Motion.Heading));

        private static Vector2 Direction(Vector2 offset, Vector2 fallback) =>
            offset.LengthSquared() > 0.0001f ? Vector2.Normalize(offset) : fallback;

        private void End(BattleSimulation battle, RescueStatus status)
        {
            Status = status;
            foreach (Flight flight in flights)
                battle.RemoveShip(flight.Craft);
            if (extraction != null)
                battle.RemoveShip(extraction.Craft);
            flights.Clear();
        }

        private sealed class Flight
        {
            internal Flight(ShipBody craft, ShipBody carrier)
            {
                Craft = craft;
                Carrier = carrier;
                RecoveryDirection = Direction(
                    craft.Motion.Position - carrier.Motion.Position,
                    Vector2.UnitX
                );
            }

            internal ShipBody Craft { get; }
            internal ShipBody Carrier { get; }
            internal Vector2 RecoveryDirection { get; }
            internal bool Docked { get; set; }
            internal float Energy { get; set; } = 14;
            internal float Troops { get; set; } = 32;
        }
    }
}
