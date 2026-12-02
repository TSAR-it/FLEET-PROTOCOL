using System;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public static class SweptCircle
    {
        /// <summary>
        /// Finds the first contact in seconds between two circles moving linearly over the interval.
        /// Starting overlap is reported immediately. Starting tangency requires inward motion.
        /// </summary>
        public static bool TryContact(
            Vector2 relativePosition,
            Vector2 relativeVelocity,
            float radiusSum,
            float interval,
            out float contactTime
        )
        {
            contactTime = 0;
            double radius = radiusSum;
            double distance = Dot(relativePosition, relativePosition) - radius * radius;
            double approach = Dot(relativePosition, relativeVelocity);
            if (distance < 0)
                return true;
            if (approach >= 0)
                return false;
            if (distance == 0)
                return true;

            double speedSquared = Dot(relativeVelocity, relativeVelocity);
            double discriminant = approach * approach - speedSquared * distance;
            if (discriminant < 0)
                return false;

            // Equivalent to the smaller quadratic root without subtracting nearly equal values.
            double time = distance / (-approach + Math.Sqrt(discriminant));
            if (time > interval)
                return false;

            contactTime = (float)time;
            return true;
        }

        private static double Dot(Vector2 left, Vector2 right)
        {
            return (double)left.X * right.X + (double)left.Y * right.Y;
        }
    }
}
