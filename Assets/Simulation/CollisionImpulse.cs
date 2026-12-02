using System;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public static class CollisionImpulse
    {
        /// <summary>
        /// Resolves normal impulse for a unit normal pointing from the second body to the first.
        /// Returns the kinetic energy dissipated at the contact.
        /// </summary>
        public static float Resolve(
            ref Vector2 firstVelocity,
            float firstMass,
            ref Vector2 secondVelocity,
            float secondMass,
            Vector2 normal,
            float restitution
        )
        {
            float normalSpeed = Vector2.Dot(firstVelocity - secondVelocity, normal);
            if (normalSpeed >= 0)
                return 0;

            float inverseMass = 1 / firstMass + 1 / secondMass;
            float impulse = -(1 + restitution) * normalSpeed / inverseMass;
            firstVelocity += normal * (impulse / firstMass);
            secondVelocity -= normal * (impulse / secondMass);

            return 0.5f * (1 - restitution * restitution) * normalSpeed * normalSpeed / inverseMass;
        }
    }
}
