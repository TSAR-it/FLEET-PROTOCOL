using System;
using System.Numerics;
using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class CombatSystemsTests
    {
        [Theory]
        [InlineData(0, ArmorZone.Bow)]
        [InlineData(60, ArmorZone.PortForward)]
        [InlineData(120, ArmorZone.PortAft)]
        [InlineData(180, ArmorZone.Stern)]
        [InlineData(240, ArmorZone.StarboardAft)]
        [InlineData(300, ArmorZone.StarboardForward)]
        public void ContactZoneIsRelativeToHeading(int degrees, ArmorZone zone)
        {
            const float heading = 0.8f;
            float direction = heading + degrees * MathF.PI / 180;
            Assert.Equal(
                zone,
                ShipSystems.LocateArmor(
                    heading,
                    new Vector2(MathF.Cos(direction), MathF.Sin(direction))
                )
            );
        }

        [Fact]
        public void OverflowDamagesHullAndDriveNeedsFullSternRepair()
        {
            var systems = Create();
            systems.Damage(ArmorZone.Stern, 25);
            Assert.Equal(0, systems.Armor(ArmorZone.Stern));
            Assert.Equal(35, systems.Hull);
            Assert.False(systems.MainDriveAvailable);
            systems.RepairArmor(ArmorZone.Stern, 19.8f);
            Assert.False(systems.MainDriveAvailable);
            systems.RepairArmor(ArmorZone.Stern, 1);
            Assert.True(systems.MainDriveAvailable);
            Assert.Equal(35, systems.Hull);
        }

        [Fact]
        public void BatteryAndReactorCannotBeSpentTwice()
        {
            var systems = Create();
            systems.BeginTick();
            Assert.True(systems.TryPower(10));
            Assert.True(systems.TryFire(4));
            Assert.False(systems.TryFire(7));
            systems.FinishTick();
            Assert.Equal(2 - 4 * BattleSimulation.StepSeconds, systems.Energy, 5);
            Assert.Equal(1, systems.Rounds);

            systems.BeginTick();
            systems.FinishTick();
            Assert.Equal(2, systems.Energy, 5);
        }

        [Fact]
        public void AShipDestroyedByContinuousImpactLeavesTheBattle()
        {
            var battle = new BattleSimulation();
            var gun = battle.AddShip(
                1,
                0,
                0.5f,
                20,
                5,
                new MotionState(new Vector2(-4, 0), Vector2.Zero)
            );
            var target = battle.AddShip(
                2,
                1,
                0.5f,
                20,
                5,
                new MotionState(Vector2.Zero, Vector2.Zero),
                Create()
            );
            battle.Launch(gun, new Vector2(180, 0), 0.1f, 2, 2);
            battle.Step();

            Assert.True(target.Systems.Destroyed);
            Assert.Single(battle.Ships);
            Assert.Single(battle.Contacts);
        }

        private static ShipSystems Create() => new ShipSystems(40, 20, 2, 10, 2, 10, 10);
    }
}
