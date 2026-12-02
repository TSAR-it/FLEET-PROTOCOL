using System.Linq;
using System.Numerics;
using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class BattleSimulationTests
    {
        [Fact]
        public void ShotInheritsVelocityAndHitsFirstPhysicalBodyEvenOnSameFleet()
        {
            var battle = new BattleSimulation();
            ShipBody source = battle.AddShip(
                1,
                0,
                0.5f,
                20,
                10,
                new MotionState(new Vector2(-20, 0), new Vector2(10, 0))
            );
            battle.AddShip(2, 1, 0.5f, 20, 10, new MotionState(new Vector2(5, 0), Vector2.Zero));
            battle.AddShip(9, 0, 0.5f, 20, 10, new MotionState(Vector2.Zero, Vector2.Zero));
            Projectile projectile = battle.Launch(source, new Vector2(800, 0), 0.1f, 1, 30);

            battle.Step();

            Assert.Equal(new Vector2(810, 0), projectile.Velocity);
            BattleContact impact = Assert.Single(battle.Contacts);
            Assert.Equal(ContactKind.ProjectileImpact, impact.Kind);
            Assert.Equal(9, impact.TargetId);
            Assert.Empty(battle.Projectiles);
        }

        [Fact]
        public void SimultaneousImpactsUseTheLaunchOrderOnce()
        {
            var battle = new BattleSimulation();
            ShipBody first = battle.AddShip(
                1,
                0,
                0.5f,
                20,
                10,
                new MotionState(new Vector2(-5, 0), Vector2.Zero)
            );
            ShipBody second = battle.AddShip(
                2,
                0,
                0.5f,
                20,
                10,
                new MotionState(new Vector2(5, 0), Vector2.Zero)
            );
            battle.AddShip(3, 1, 0.5f, 20, 10, new MotionState(Vector2.Zero, Vector2.Zero));
            battle.Launch(second, new Vector2(-400, 0), 0.1f, 1, 1);
            battle.Launch(first, new Vector2(400, 0), 0.1f, 1, 1);

            battle.Step();

            Assert.Equal(new[] { 2, 1 }, battle.Contacts.Select(contact => contact.SourceId));
            Assert.Equal(battle.Contacts[0].TimeInTick, battle.Contacts[1].TimeInTick);
            Assert.Empty(battle.Projectiles);
            battle.Step();
            Assert.Empty(battle.Contacts);
        }

        [Fact]
        public void ShipsUseTheRemainderOfTheTickAfterCollision()
        {
            var battle = new BattleSimulation(1);
            ShipBody first = battle.AddShip(
                2,
                0,
                1,
                10,
                10,
                new MotionState(new Vector2(-2, 0), new Vector2(100, 0))
            );
            ShipBody second = battle.AddShip(
                1,
                1,
                1,
                10,
                10,
                new MotionState(new Vector2(2, 0), new Vector2(-100, 0))
            );

            battle.Step();

            BattleContact collision = Assert.Single(battle.Contacts);
            Assert.Equal(ContactKind.ShipCollision, collision.Kind);
            Assert.Equal(0.01f, collision.TimeInTick, 5);
            Assert.Equal(-100, first.Motion.Velocity.X);
            Assert.Equal(100, second.Motion.Velocity.X);
            Assert.InRange(first.Motion.Position.X, -3.34f, -3.33f);
            Assert.InRange(second.Motion.Position.X, 3.33f, 3.34f);
        }

        [Fact]
        public void AimingSolvesRelativeInterceptWithoutAHitRoll()
        {
            var target = new Vector2(40, 0);
            var relativeVelocity = new Vector2(0, 12);
            Assert.True(Interception.TryAim(target, relativeVelocity, 20, out Vector2 heading));
            Assert.Equal(new Vector2(0.8f, 0.6f), heading);
            Assert.False(Interception.TryAim(target, relativeVelocity, 10, out _));
            Assert.True(Interception.TryAim(target, new Vector2(-20, 0), 20, out Vector2 linear));
            Assert.Equal(Vector2.UnitX, linear);
        }

        [Fact]
        public void AuthoredRangeRepeatsTheSameContactsAndMotion()
        {
            var first = new RangeScenario();
            var second = new RangeScenario();
            int projectileHits = 0;
            int shipContacts = 0;

            for (int tick = 0; tick < 240; tick++)
            {
                first.Step();
                second.Step();

                Assert.Equal(first.Battle.Contacts.ToArray(), second.Battle.Contacts.ToArray());
                foreach (BattleContact contact in first.Battle.Contacts)
                {
                    if (contact.Kind == ContactKind.ProjectileImpact)
                        projectileHits++;
                    else
                        shipContacts++;
                }
                Assert.Equal(
                    first.Battle.Ships.Select(ship => ship.Motion),
                    second.Battle.Ships.Select(ship => ship.Motion)
                );
            }

            Assert.Equal(2, projectileHits);
            Assert.Equal(1, shipContacts);
        }
    }
}
