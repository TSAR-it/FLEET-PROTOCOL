using System.Linq;
using System.Numerics;
using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class ShieldTests
    {
        [Fact]
        public void AShieldTakesTheKineticEnergyBeforeTheShotReachesArmor()
        {
            var battle = new BattleSimulation();
            var shooter = Ship(battle, 1, 0, -10, 0);
            var target = Ship(battle, 2, 1, 0, 0);
            var shield = Equip(battle, target, 100);
            var shot = battle.Launch(shooter, new Vector2(90, 0), 0.1f, 0.1f, 50);

            BattleContact impact = AdvanceToShield(battle);
            Assert.Equal(2, impact.TargetId);
            Assert.Equal(100, impact.Energy);
            Assert.Equal(0, shield.Charge);
            Assert.InRange(shot.Velocity.X, 77, 79);
            Assert.Equal(30, target.Systems.Armor(ArmorZone.Stern));

            for (int tick = 0; tick < 8; tick++)
                battle.Step();
            Assert.True(target.Systems.Armor(ArmorZone.Stern) < 30);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void OverlappingShieldsShareOnlyWithinOneDirectlyConnectedFleet(
            bool sameCommand,
            bool shared
        )
        {
            var battle = new BattleSimulation();
            var shooter = Ship(battle, 1, 0, -10, 0);
            var first = Ship(battle, 2, 1, 0, 0);
            var second = Ship(battle, 3, 1, 0, 4.4f);
            second.CommandFleet = sameCommand ? first.CommandFleet : 3;
            var firstShield = Equip(battle, first, 800);
            var secondShield = Equip(battle, second, 800);
            battle.Launch(shooter, new Vector2(90, 0), 0.1f, 0.1f, 50);
            AdvanceToShield(battle);
            Assert.Empty(battle.Projectiles);
            Assert.Equal(shared ? 597.5f : 395, firstShield.Charge);
            Assert.Equal(shared ? 597.5f : 800, secondShield.Charge);
        }

        [Fact]
        public void IonInterruptionKeepsTheChargeAndARepairedMountDoesNotRestoreTheGenerator()
        {
            var battle = new BattleSimulation();
            var ship = Ship(battle, 1, 0, 0, 0);
            var shield = Equip(battle, ship, 100);
            shield.IonDisable(2);
            Assert.False(shield.Active(0));
            Assert.Equal(100, shield.Charge);
            battle.Step();
            battle.Step();
            Assert.True(shield.Active(battle.Tick));

            ship.Systems.Damage(ArmorZone.PortAft, 30);
            battle.Step();
            ship.Systems.RepairArmor(ArmorZone.PortAft, 30);
            Assert.True(shield.Destroyed);
            Assert.False(shield.Active(battle.Tick));
        }

        private static BattleContact AdvanceToShield(BattleSimulation battle)
        {
            for (int tick = 0; tick < 8; tick++)
            {
                battle.Step();
                if (battle.Contacts.Any(contact => contact.Kind == ContactKind.ShieldImpact))
                    return battle.Contacts.Single(contact =>
                        contact.Kind == ContactKind.ShieldImpact
                    );
            }
            throw new System.InvalidOperationException("The projectile did not meet the shield.");
        }

        private static ShipBody Ship(BattleSimulation battle, int id, int fleet, float x, float y)
        {
            var ship = battle.AddShip(
                id,
                fleet,
                1,
                20,
                10,
                new MotionState(new Vector2(x, y), Vector2.Zero, 0),
                new ShipSystems(100, 30, 0, 5, 0, 0, 0)
            );
            ship.RadioRange = 20;
            return ship;
        }

        private static ShieldGenerator Equip(BattleSimulation battle, ShipBody ship, float capacity)
        {
            var shield = new ShieldGenerator(3.2f, capacity, 0, 5, ArmorZone.PortAft);
            battle.EquipShield(ship, shield);
            return shield;
        }
    }
}
