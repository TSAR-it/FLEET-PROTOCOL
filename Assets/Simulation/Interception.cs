using System;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public static class Interception
    {
        public static bool TryAim(
            Vector2 relativePosition,
            Vector2 relativeVelocity,
            float muzzleSpeed,
            out Vector2 direction
        )
        {
            direction = Vector2.Zero;
            double a =
                Vector2.Dot(relativeVelocity, relativeVelocity) - (double)muzzleSpeed * muzzleSpeed;
            double b = 2 * Vector2.Dot(relativePosition, relativeVelocity);
            double c = Vector2.Dot(relativePosition, relativePosition);
            double time;

            if (a == 0)
            {
                if (b >= 0)
                    return false;
                time = -c / b;
            }
            else
            {
                double discriminant = b * b - 4 * a * c;
                if (discriminant < 0)
                    return false;

                double offset = Math.Sqrt(discriminant);
                double q = -0.5 * (b + (b >= 0 ? offset : -offset));
                double first = q / a;
                double second = q == 0 ? 0 : c / q;
                time = first > 0 && (second <= 0 || first < second) ? first : second;
            }

            if (!(time > 0))
                return false;

            Vector2 intercept = relativePosition + relativeVelocity * (float)time;
            if (intercept == Vector2.Zero)
                return false;

            direction = Vector2.Normalize(intercept);
            return true;
        }
    }
}
