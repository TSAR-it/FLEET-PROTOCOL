using System;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public enum VisualLevel
    {
        Hidden,
        Bearing,
        Identified,
        Detailed,
    }

    public static class VisualContacts
    {
        public static VisualLevel Level(ShipBody observer, ShipBody target)
        {
            float distance = Vector2.Distance(observer.Motion.Position, target.Motion.Position);
            float angularSize = 2 * MathF.Atan2(target.Radius, distance);
            if (angularSize >= 0.30f)
                return VisualLevel.Detailed;
            if (angularSize >= 0.095f)
                return VisualLevel.Identified;
            if (angularSize >= 0.06f)
                return VisualLevel.Bearing;
            return VisualLevel.Hidden;
        }
    }
}
