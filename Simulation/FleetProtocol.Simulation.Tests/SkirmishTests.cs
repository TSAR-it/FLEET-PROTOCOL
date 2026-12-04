using System.Linq;
using System.Numerics;
using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class SkirmishTests
    {
        [Fact]
        public void ObserverDoesNotReceiveHiddenEnemiesOrTheirResources()
        {
            var battle = new BattleSimulation();
            battle.AddShip(
                1,
                0,
                2.4f,
                20,
                5,
                new MotionState(Vector2.Zero, Vector2.Zero),
                Systems()
            );
            battle.AddShip(
                2,
                1,
                2.4f,
                20,
                5,
                new MotionState(new Vector2(102, 0), Vector2.Zero),
                Systems()
            );
            battle.AddShip(
                3,
                1,
                2.4f,
                20,
                5,
                new MotionState(new Vector2(63, 1), Vector2.Zero),
                Systems()
            );
            battle.AddShip(
                4,
                1,
                2.4f,
                20,
                5,
                new MotionState(new Vector2(10, 0), Vector2.Zero),
                Systems()
            );

            var view = CombatObservation.ForFlagship(battle, 0, 1);
            Assert.Single(view.OwnShips);
            Assert.Collection(
                view.Enemies,
                blip =>
                {
                    Assert.Null(blip.Id);
                    Assert.Equal(VisualLevel.Bearing, blip.Level);
                    Assert.Equal(new Vector2(64, 0), blip.Position);
                },
                target => Assert.Equal(4, target.Id)
            );
            Assert.Empty(CombatObservation.ForFlagship(battle, 0, 99).Enemies);
        }

        [Fact]
        public void DepartureChargesOnlyInsideOwnWarpZoneWithOperationalDrive()
        {
            Vector2 zone = SkirmishScenario.WarpZone(SkirmishScenario.Blue);
            var battle = new BattleSimulation();
            var ship = battle.AddShip(
                1,
                0,
                2.4f,
                20,
                12,
                new MotionState(zone + new Vector2(6, 0), new Vector2(-6, 0)),
                Systems()
            );
            var departure = new WarpDeparture();
            for (int i = 0; i < 10; i++)
                Assert.False(departure.Advance(ship, zone, true));
            ship.Systems.Damage(ArmorZone.Stern, ship.Systems.ArmorCapacity);
            for (int i = 0; i < 30; i++)
            {
                battle.Step();
                Assert.False(departure.Advance(ship, zone, true));
            }
            Assert.True(
                Vector2.Distance(ship.Motion.Position, zone) < SkirmishScenario.WarpZoneRadius
            );
            ship.Systems.RepairArmor(ArmorZone.Stern, ship.Systems.ArmorCapacity);
            for (int i = 1; i < BattleSimulation.TicksPerSecond; i++)
                Assert.False(departure.Advance(ship, zone, true));
            Assert.True(departure.Advance(ship, zone, true));
        }

        [Fact]
        public void AuthoredSkirmishResolvesAndStopsAdvancing()
        {
            var scenario = new SkirmishScenario();
            for (int i = 0; i < 2400 && scenario.Outcome == BattleOutcome.InProgress; i++)
                scenario.Step();

            Assert.Equal(BattleOutcome.BlueVictory, scenario.Outcome);
            Assert.DoesNotContain(scenario.Battle.Ships, ship =>
                ship.Fleet == SkirmishScenario.Amber
            );
            int finalTick = scenario.Battle.Tick;
            scenario.Step();
            Assert.Equal(finalTick, scenario.Battle.Tick);
        }

        [Fact]
        public void BattleOpensIndependentPerspectivesOnlyAfterFlagshipDestruction()
        {
            var scenario = new SkirmishScenario();
            var opening = scenario.Observe(2);
            Assert.Equal(2, opening.Observer.Id);
            Assert.Equal(2, opening.AvailableObservers.Count);
            Assert.False(opening.IsSpectating);
            Assert.Equal(1, scenario.Observe(4).Observer.Id);
            Assert.Empty(opening.Enemies);
            Assert.Equal(2, opening.Radar.Count);
            Assert.All(opening.Radar, contact =>
            {
                Assert.Equal(0, contact.SampledTick);
                Assert.InRange(contact.Uncertainty, 1, 12);
            });

            bool amberDestructionReported = false;
            for (int i = 0; i < 2400 && !scenario.FlagshipDestroyed; i++)
            {
                scenario.Step();
                amberDestructionReported |= scenario
                    .Observe(1)
                    .Destructions.Any(ship => ship.ShipId == 3);
            }

            Assert.True(amberDestructionReported);
            Assert.True(scenario.FlagshipDestroyed);
            var global = scenario.Observe(null);
            Assert.True(global.IsGlobal);
            Assert.Equal(new[] { 2, 4 }, global.AvailableObservers.Select(ship => ship.Id));
            Assert.Equal(global.AvailableObservers.Count, global.OwnShips.Count);
            Assert.Contains(global.Destructions, ship => ship.ShipId == 1);

            var amber = scenario.Observe(4);
            Assert.True(amber.IsSpectating);
            Assert.False(amber.IsGlobal);
            Assert.Equal(4, amber.Observer.Id);
            Assert.All(amber.OwnShips, ship => Assert.Equal(SkirmishScenario.Amber, ship.Fleet));
            Assert.DoesNotContain(amber.Enemies, ship => ship.Id == 4);

            for (int i = 0; i < 2400 && scenario.Outcome == BattleOutcome.InProgress; i++)
                scenario.Step();

            Assert.True(scenario.Observe(4).IsGlobal);
            Assert.Equal(0, scenario.EvacuatedCount);
            Assert.Equal(BattleOutcome.BlueVictory, scenario.Outcome);
        }

        private static ShipSystems Systems() => new ShipSystems(40, 20, 2, 10, 2, 10, 10);
    }
}
