using System;
using System.Collections.Generic;

namespace FleetProtocol.Simulation
{
    [Serializable]
    public sealed class FlagshipRefit
    {
        public string slotId = "";
        public string rank = "";
        public string kind = "";
        public string placement = "";
        public string mount = "";
        public string defaultModuleId = "";
        public ModuleOption[] modules = Array.Empty<ModuleOption>();

        public bool TryFit(string moduleId, out WeaponFit fit, out string error)
        {
            fit = null;
            var selected = Array.Find(modules, module => module.id == moduleId);
            var baseline = Array.Find(modules, module => module.id == defaultModuleId);
            if (selected == null)
                error = "Обязательный слот должен быть заполнен модулем из запаса.";
            else if (selected.rank != rank)
                error = "Технический ранг модуля не совпадает с рангом слота.";
            else if (
                selected.kind != kind
                || selected.placement != placement
                || selected.mount != mount
            )
                error = "Модуль несовместим с назначением, размещением или креплением слота.";
            else if (
                baseline == null
                || !(baseline.energy > 0)
                || !(selected.energy > 0)
                || string.IsNullOrEmpty(selected.ammo)
            )
                error = "В каталоге отсутствуют данные об энергии выстрела или боеприпасе.";
            else
            {
                // P1 uses normalized energy units. The relative costs come from the catalog.
                fit = new WeaponFit(
                    selected.id,
                    selected.ammo,
                    10 * selected.energy / baseline.energy
                );
                error = "";
                return true;
            }
            return false;
        }

        public IEnumerable<string> AvailableModules()
        {
            foreach (var module in modules)
                yield return module.id;
        }
    }

    [Serializable]
    public sealed class ModuleOption
    {
        public string id = "";
        public string name = "";
        public string rank = "";
        public string kind = "";
        public string placement = "";
        public string mount = "";
        public string ammo = "";
        public float energy = 0;
        public int price;
        public int productionCost;
        public bool market;
    }

    public sealed class WeaponFit
    {
        internal WeaponFit(string moduleId, string ammoId, float shotPower)
        {
            ModuleId = moduleId;
            AmmoId = ammoId;
            ShotPower = shotPower;
        }

        public string ModuleId { get; }
        public string AmmoId { get; }
        public float ShotPower { get; }
    }
}
