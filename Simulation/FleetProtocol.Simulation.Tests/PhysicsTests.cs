using System;
using System.Numerics;
using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class PhysicsTests
    {
        [Fact]
        public void CoastingPreservesVelocityIndependentOfHeading()
        {
            var initial = new MotionState(Vector2.Zero, new Vector2(8, 3), MathF.PI / 2, 1);
            MotionState next = initial.Accelerate(Vector2.Zero, 0, 4, 0.5f).Advance(0.5f);

            Assert.Equal(initial.Velocity, next.Velocity);
            Assert.Equal(new Vector2(4, 1.5f), next.Position);
            Assert.Equal(initial.Heading + 0.5f, next.Heading, 6);
        }

        [Fact]
        public void DiagonalVelocityDoesNotRoundDownWhileCoastingOverTheLimit()
        {
            var initial = new MotionState(Vector2.Zero, Vector2.One);
            MotionState next = initial.Accelerate(Vector2.Zero, 0, 1, 1);

            Assert.Equal(Vector2.One, next.Velocity);
        }

        [Fact]
        public void IntegrationUsesUpdatedLinearAndAngularVelocity()
        {
            var initial = new MotionState(Vector2.Zero, Vector2.Zero);
            MotionState next = initial.Accelerate(new Vector2(4, 2), 8, 20, 0.25f).Advance(0.25f);

            Assert.Equal(new Vector2(1, 0.5f), next.Velocity);
            Assert.Equal(new Vector2(0.25f, 0.125f), next.Position);
            Assert.Equal(0.5f, next.Heading);
            Assert.Equal(2, next.AngularVelocity);
        }

        [Fact]
        public void ThrustDoesNotIncreaseSpeedPastLimitOrRemoveExcessInertia()
        {
            var initial = new MotionState(Vector2.Zero, new Vector2(3, 0));
            Assert.Equal(
                new Vector2(4, 0),
                initial.Accelerate(new Vector2(10, 0), 0, 4, 1).Velocity
            );

            var overspeed = new MotionState(Vector2.Zero, new Vector2(8, 0));
            Assert.Equal(
                overspeed.Velocity,
                overspeed.Accelerate(new Vector2(10, 0), 0, 4, 1).Velocity
            );
            Assert.Equal(
                new Vector2(6, 0),
                overspeed.Accelerate(new Vector2(-2, 0), 0, 4, 1).Velocity
            );
        }

        [Fact]
        public void ContactsFastMovingTargetEvenWhenEndpointsMiss()
        {
            var position = new Vector2(-10, 0);
            var relativeVelocity = new Vector2(975, 0);
            Assert.True(
                SweptCircle.TryContact(position, relativeVelocity, 0.25f, 1f / 30, out float time)
            );
            Assert.Equal(0.01f, time, 6);
        }

        [Fact]
        public void SeparatingTangencyAndNearMissDoNotCount()
        {
            Assert.False(SweptCircle.TryContact(Vector2.UnitX, Vector2.UnitX, 1, 1, out _));
            Assert.False(
                SweptCircle.TryContact(new Vector2(-2, 1.01f), new Vector2(4, 0), 1, 1, out _)
            );
        }

        [Fact]
        public void ContactAtIntervalEndIsIncluded()
        {
            Assert.True(
                SweptCircle.TryContact(new Vector2(-2, 1), Vector2.UnitX, 1, 2, out float time)
            );
            Assert.Equal(2, time);
        }

        [Fact]
        public void CollisionPreservesMomentumAndAccountsForEnergyLost()
        {
            var first = new Vector2(-4, 1);
            var second = new Vector2(2, -3);
            Vector2 momentum = first * 2 + second * 3;
            float energy = first.LengthSquared() + 1.5f * second.LengthSquared();

            float dissipated = CollisionImpulse.Resolve(
                ref first,
                2,
                ref second,
                3,
                Vector2.UnitX,
                0.4f
            );

            Assert.True(Vector2.Distance(momentum, first * 2 + second * 3) < 0.00001f);
            Assert.Equal(
                energy - first.LengthSquared() - 1.5f * second.LengthSquared(),
                dissipated,
                4
            );
            Assert.Equal(1, first.Y);
            Assert.Equal(-3, second.Y);
        }
    }
}
