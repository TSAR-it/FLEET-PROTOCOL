using System;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public readonly struct MotionState
    {
        public MotionState(
            Vector2 position,
            Vector2 velocity,
            float heading = 0,
            float angularVelocity = 0
        )
        {
            Position = position;
            Velocity = velocity;
            Heading = WrapAngle(heading);
            AngularVelocity = angularVelocity;
        }

        public Vector2 Position { get; }
        public Vector2 Velocity { get; }
        public float Heading { get; }
        public float AngularVelocity { get; }

        public MotionState Accelerate(
            Vector2 acceleration,
            float angularAcceleration,
            float speedLimit,
            float step
        )
        {
            // Thrust can use existing momentum but cannot raise its magnitude above the limit.
            // Retain speed received from an impact when it already exceeds the engine limit.
            float allowedSpeedSquared = MathF.Max(
                speedLimit * speedLimit,
                Velocity.LengthSquared()
            );
            Vector2 velocity = Velocity + acceleration * step;
            float candidateSpeedSquared = velocity.LengthSquared();
            if (candidateSpeedSquared > allowedSpeedSquared)
                velocity *= MathF.Sqrt(allowedSpeedSquared / candidateSpeedSquared);

            return new MotionState(
                Position,
                velocity,
                Heading,
                AngularVelocity + angularAcceleration * step
            );
        }

        public MotionState Advance(float step)
        {
            return new MotionState(
                Position + Velocity * step,
                Velocity,
                Heading + AngularVelocity * step,
                AngularVelocity
            );
        }

        public MotionState WithTranslation(Vector2 position, Vector2 velocity)
        {
            return new MotionState(position, velocity, Heading, AngularVelocity);
        }

        private static float WrapAngle(float angle)
        {
            const float revolution = 2 * MathF.PI;
            angle %= revolution;
            if (angle >= MathF.PI)
                return angle - revolution;
            if (angle < -MathF.PI)
                return angle + revolution;
            return angle;
        }
    }
}
