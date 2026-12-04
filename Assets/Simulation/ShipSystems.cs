using System;
using System.Numerics;

namespace FleetProtocol.Simulation
{
    public enum ArmorZone
    {
        Bow,
        PortForward,
        PortAft,
        Stern,
        StarboardAft,
        StarboardForward,
    }

    public sealed class ShipSystems
    {
        private readonly float[] armor = new float[6];
        private readonly float reactorPower;
        private readonly float chargeLimit;
        private readonly float dischargeLimit;
        private readonly float batteryCapacity;
        private float powerUsed;

        public ShipSystems(
            float hull,
            float armorPerZone,
            int rounds,
            float reactorPower,
            float batteryCapacity,
            float chargeLimit,
            float dischargeLimit
        )
        {
            Hull = HullCapacity = hull;
            ArmorCapacity = armorPerZone;
            for (int i = 0; i < armor.Length; i++)
                armor[i] = armorPerZone;
            Rounds = rounds;
            this.reactorPower = reactorPower;
            this.batteryCapacity = batteryCapacity;
            this.chargeLimit = chargeLimit;
            this.dischargeLimit = dischargeLimit;
            Energy = batteryCapacity;
            MainDriveAvailable = true;
        }

        public float Hull { get; private set; }
        public float HullCapacity { get; }
        public float ArmorCapacity { get; }
        public int Rounds { get; private set; }
        public float Energy { get; private set; }
        public bool MainDriveAvailable { get; private set; }
        public bool Destroyed => Hull <= 0;

        internal void SetStartingHull(int hull) => Hull = Math.Clamp(hull, 1, HullCapacity);

        internal void RestoreArmor(int[] sectors)
        {
            for (int i = 0; i < armor.Length; i++)
                armor[i] = Math.Clamp(sectors[i], 0, ArmorCapacity);
            MainDriveAvailable = armor[(int)ArmorZone.Stern] > 0;
        }

        public float Armor(ArmorZone zone) => armor[(int)zone];

        public void BeginTick() => powerUsed = 0;

        public bool TryFire(float power)
        {
            if (Rounds == 0 || !TryPower(power))
                return false;
            Rounds--;
            return true;
        }

        public bool TryPower(float power)
        {
            float available =
                reactorPower + MathF.Min(dischargeLimit, Energy / BattleSimulation.StepSeconds);
            if (Destroyed || power > available - powerUsed)
                return false;
            powerUsed += power;
            return true;
        }

        public void FinishTick()
        {
            float surplus = reactorPower - powerUsed;
            float net = MathF.Min(chargeLimit, surplus);
            Energy = Math.Clamp(Energy + net * BattleSimulation.StepSeconds, 0, batteryCapacity);
        }

        public void Damage(ArmorZone zone, float damage)
        {
            int index = (int)zone;
            float absorbed = MathF.Min(armor[index], damage);
            armor[index] -= absorbed;
            Hull = MathF.Max(0, Hull - (damage - absorbed));
            if (zone == ArmorZone.Stern && armor[index] == 0)
                MainDriveAvailable = false;
        }

        public void RepairArmor(ArmorZone zone, float amount)
        {
            if (Destroyed)
                return;
            int index = (int)zone;
            armor[index] = MathF.Min(ArmorCapacity, armor[index] + amount);
            if (zone == ArmorZone.Stern && armor[index] == ArmorCapacity)
                MainDriveAvailable = true;
        }

        public static ArmorZone LocateArmor(float heading, Vector2 towardContact)
        {
            float sectorWidth = MathF.PI / 3;
            float angle =
                (MathF.Atan2(towardContact.Y, towardContact.X) - heading) % (2 * MathF.PI);
            if (angle < 0)
                angle += 2 * MathF.PI;
            return (ArmorZone)((int)MathF.Floor(angle / sectorWidth + 0.5f) % 6);
        }
    }
}
