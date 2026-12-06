using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    internal sealed class LandingPlan
    {
        internal LandingPlan(int carrierId, int fleet, params LandingTarget[] targets)
            : this(new[] { carrierId }, fleet, false, targets) { }

        internal LandingPlan(
            int carrierId,
            int fleet,
            bool prioritize,
            params LandingTarget[] targets
        )
            : this(new[] { carrierId }, fleet, prioritize, targets) { }

        private LandingPlan(int[] carrierIds, int fleet, bool prioritize, LandingTarget[] targets)
        {
            CarrierIds = carrierIds;
            Fleet = fleet;
            Targets = targets;
            Prioritize = prioritize;
        }

        internal LandingPlan WithCarriers(int[] ids) =>
            new LandingPlan(ids, Fleet, Prioritize, Targets);

        internal bool Prioritize { get; }
        internal int[] CarrierIds { get; }
        internal int Fleet { get; }
        internal LandingTarget[] Targets { get; }
    }

    internal readonly struct LandingTarget
    {
        internal LandingTarget(string name, float x, float y, int garrison)
        {
            Name = name;
            Position = new Vector2(x, y);
            Garrison = garrison;
        }

        internal string Name { get; }
        internal Vector2 Position { get; }
        internal int Garrison { get; }
    }

    public sealed class LandingSite
    {
        private readonly int maxDispatches;

        internal LandingSite(LandingTarget target, int maxDispatches)
        {
            this.maxDispatches = maxDispatches;
            Name = target.Name;
            Position = target.Position;
            Garrison = target.Garrison;
        }

        public string Name { get; }
        public Vector2 Position { get; }
        public bool Contested => Troops > 0 && Garrison > 0 && !Captured;
        public bool Captured { get; private set; }

        internal float Garrison { get; private set; }
        internal float Troops { get; private set; }
        internal int Dispatches { get; set; }
        internal bool CanReceive => !Captured && Dispatches < maxDispatches;

        internal void Land(int troops) => Troops += troops;

        internal void Resolve()
        {
            if (Captured || Troops <= 0)
                return;
            const float coefficient = 0.32f * BattleSimulation.StepSeconds;
            const float defenderAdvantage = 1.25f;
            float attackingLoss = Garrison * defenderAdvantage * coefficient;
            float defendingLoss = Troops / defenderAdvantage * coefficient;
            Garrison = MathF.Max(0, Garrison - defendingLoss);
            Troops = MathF.Max(0, Troops - attackingLoss);
            Captured = Garrison == 0 && Troops >= 3;
        }
    }

    internal sealed class PlanetaryLanding
    {
        internal const int CraftPerSite = 2;
        private const float LaunchRange = 34;
        private const float LandingRadius = 2f;
        private const float FlightSpeed = 11;
        private const int Payload = 18;

        private readonly LandingPlan plan;
        private readonly List<Flight> flights = new List<Flight>();
        private int nextCraftId = SkirmishScenario.FirstLandingCraftId;
        private int nextLaunchTick;

        internal PlanetaryLanding(LandingPlan plan)
        {
            this.plan = plan;
            Sites = Array.AsReadOnly(
                plan.Targets.Select(target => new LandingSite(
                        target,
                        plan.Prioritize ? 4 : CraftPerSite
                    ))
                    .ToArray()
            );
        }

        internal IReadOnlyList<LandingSite> Sites { get; }
        internal bool AllCaptured => Sites.All(site => site.Captured);
        internal int AttackingFleet => plan.Fleet;
        internal bool Prioritize => plan.Prioritize;

        internal Vector2? StagingPoint(ShipBody ship)
        {
            if (!plan.CarrierIds.Contains(ship.Id))
                return null;
            return FindSite(ship, requireRange: false)?.Position;
        }

        internal bool HasPending(BattleSimulation battle)
        {
            if (flights.Count > 0 || Sites.Any(site => site.Contested))
                return true;
            return battle.Ships.Any(carrier =>
                plan.CarrierIds.Contains(carrier.Id)
                && FindSite(carrier, requireRange: !carrier.Systems.MainDriveAvailable) != null
            );
        }

        internal void Prepare(BattleSimulation battle)
        {
            if (battle.Tick >= nextLaunchTick)
            {
                foreach (int carrierId in plan.CarrierIds)
                {
                    var carrier = battle.Ships.FirstOrDefault(ship => ship.Id == carrierId);
                    if (carrier == null)
                        continue;
                    var site = FindSite(carrier, requireRange: true);
                    if (site == null)
                        continue;
                    Launch(battle, carrier, site);
                    break;
                }
            }

            foreach (Flight flight in flights)
            {
                Vector2 offset = flight.Site.Position - flight.Craft.Motion.Position;
                float distance = offset.Length();
                Vector2 desired =
                    distance > 0.001f
                        ? offset / distance * MathF.Min(FlightSpeed, distance * 3)
                        : Vector2.Zero;
                battle.SetThrust(flight.Craft, (desired - flight.Craft.Motion.Velocity) * 4);
            }
        }

        internal void Resolve(BattleSimulation battle)
        {
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                var flight = flights[i];
                if (flight.Craft.Systems.Destroyed)
                {
                    flights.RemoveAt(i);
                    continue;
                }

                bool arrived =
                    Vector2.DistanceSquared(flight.Craft.Motion.Position, flight.Site.Position)
                    <= LandingRadius * LandingRadius;
                if (arrived && !flight.Site.Captured)
                    flight.Site.Land(Payload);
                if (arrived || battle.Tick >= flight.ExpiryTick)
                {
                    battle.RemoveShip(flight.Craft);
                    flights.RemoveAt(i);
                }
            }

            foreach (LandingSite site in Sites)
                site.Resolve();
        }

        private LandingSite FindSite(ShipBody carrier, bool requireRange)
        {
            return Sites.FirstOrDefault(site =>
                site.CanReceive
                && !site.Contested
                && (
                    !requireRange
                    || Vector2.DistanceSquared(carrier.Motion.Position, site.Position)
                        <= LaunchRange * LaunchRange
                )
                && !flights.Any(flight => flight.Site == site)
            );
        }

        private void Launch(BattleSimulation battle, ShipBody carrier, LandingSite site)
        {
            Vector2 offset = site.Position - carrier.Motion.Position;
            Vector2 course =
                offset.LengthSquared() > 0.001f ? Vector2.Normalize(offset) : Vector2.UnitX;
            Vector2 position = carrier.Motion.Position + course * (carrier.Radius + 0.95f);
            var craft = battle.AddShip(
                nextCraftId++,
                plan.Fleet,
                0.7f,
                7,
                FlightSpeed,
                new MotionState(position, course * 5, MathF.Atan2(course.Y, course.X)),
                new ShipSystems(12, 1, 0, 0, 0, 0, 0)
            );
            craft.IsLandingCraft = true;
            flights.Add(
                new Flight(craft, site, battle.Tick + 10 * BattleSimulation.TicksPerSecond)
            );
            site.Dispatches++;
            nextLaunchTick = battle.Tick + BattleSimulation.TicksPerSecond / 2;
        }

        private readonly struct Flight
        {
            internal Flight(ShipBody craft, LandingSite site, int expiryTick)
            {
                Craft = craft;
                Site = site;
                ExpiryTick = expiryTick;
            }

            internal ShipBody Craft { get; }
            internal LandingSite Site { get; }
            internal int ExpiryTick { get; }
        }
    }
}
