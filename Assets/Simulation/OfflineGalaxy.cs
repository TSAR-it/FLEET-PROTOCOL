using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetProtocol.Simulation
{
    [Serializable]
    public sealed class GalaxyMap
    {
        public GalaxySystem[] systems = Array.Empty<GalaxySystem>();
        public GalaxyRoute[] links = Array.Empty<GalaxyRoute>();

        public GalaxySystem Find(string id) => Array.Find(systems, system => system.id == id);
    }

    [Serializable]
    public sealed class GalaxySystem
    {
        public string id;
        public string name;
        public string sector_id;
        public string owner;
        public float x;
        public float y;
        public int population_million;
        public int industry_index;
        public bool base_rebel_territory;
        public GalaxySite[] sites = Array.Empty<GalaxySite>();
    }

    [Serializable]
    public struct GalaxySite
    {
        public string name;
        public int garrison;
    }

    [Serializable]
    public struct GalaxyRoute
    {
        public int a;
        public int b;
    }

    public enum GalaxyOperation
    {
        Capture,
        Raid,
        Liberate,
    }

    [Serializable]
    public sealed class GalaxySortie
    {
        public string system;
        public string name;
        public GalaxyOperation kind;
        public string victor;
        public int reward;
        public int enemyRounds;
        public GalaxySite[] sites;

        internal GalaxySortie Copy() =>
            new GalaxySortie
            {
                system = system,
                name = name,
                kind = kind,
                victor = victor,
                reward = reward,
                enemyRounds = enemyRounds,
                sites = (GalaxySite[])sites.Clone(),
            };

        internal CampaignOperation ToOperation()
        {
            var landings = sites
                .Select(
                    (site, index) =>
                        new LandingTarget(
                            site.name,
                            16 + 4 * (index % 2),
                            14 * (index - (sites.Length - 1) / 2f),
                            Math.Clamp((site.garrison + 7) / 8, 3, 24)
                        )
                )
                .ToArray();
            string title = kind switch
            {
                GalaxyOperation.Raid => "Набег",
                GalaxyOperation.Liberate => "Освобождение",
                _ => "Захват системы",
            };
            string briefing =
                landings.Length > 0
                    ? "Устраните вражеский флот и высадите десант на всех населённых объектах."
                    : "Устраните вражеский флот в системе.";
            if (kind == GalaxyOperation.Raid)
                briefing =
                    "Налёт на орбитальную инфраструктуру. Добыча зависит от текущего богатства системы.";
            return new CampaignOperation(
                system,
                $"{title} · {name}",
                briefing,
                enemyRounds,
                1,
                reward,
                landings.Length == 0 ? null : new LandingPlan(2, SkirmishScenario.Blue, landings)
            );
        }
    }

    [Serializable]
    public sealed class Territory
    {
        public string system;
        public string owner;
        public bool personal;
        public int raidTurn;
        public int wealth;
        public int defenseFund;

        internal Territory Copy() => (Territory)MemberwiseClone();
    }

    public sealed partial class Campaign
    {
        private readonly GalaxyMap galaxy;
        private CampaignOperation preparedGalaxyOperation;

        public bool InOfflineGalaxy =>
            galaxy != null && catalog != null && state.faction.Length > 0;
        public int GalaxyTurn => state.galaxyTurn;

        public bool RaidBlocked(string id) => RaidWealth(id) < 80;

        public string Owner(string id) => TerritoryOf(id)?.owner ?? galaxy?.Find(id)?.owner;

        public bool PersonallyControls(string id) => TerritoryOf(id)?.personal == true;

        public IReadOnlyList<GalaxyOperation> GalaxyOrders(string id)
        {
            var system = galaxy?.Find(id);
            if (!InOfflineGalaxy || active != null || system == null)
                return Array.Empty<GalaxyOperation>();

            string owner = Owner(id);
            string faction = FactionCode;
            var options = new List<GalaxyOperation>();
            if (faction == "П" && faction != owner && owner != "Н" && !RaidBlocked(id))
                options.Add(GalaxyOperation.Raid);

            if (faction == "Ф")
            {
                if (owner == "П" || (owner == "К" && system.base_rebel_territory))
                    options.Add(GalaxyOperation.Liberate);
            }
            else if (faction == "К" && owner == "П")
                options.Add(GalaxyOperation.Liberate);
            else if (
                owner == "Н"
                || (faction == "Р" && owner == "К" && system.base_rebel_territory)
                || (faction == "К" && owner == "Р")
                || (faction == "П" && !PersonallyControls(id) && !RaidBlocked(id))
            )
                options.Add(GalaxyOperation.Capture);
            return options;
        }

        public GalaxyOperation? PlannedGalaxyOrder(string id) =>
            state.galaxySortie?.system == id ? (GalaxyOperation?)state.galaxySortie.kind : null;

        public bool CancelGalaxySortie()
        {
            if (active != null || state.galaxySortie == null)
                return false;
            state.galaxySortie = null;
            preparedGalaxyOperation = null;
            return true;
        }

        public bool PlanGalaxySortie(string id, GalaxyOperation kind)
        {
            if (!GalaxyOrders(id).Contains(kind))
                return false;
            var system = galaxy.Find(id);
            string owner = Owner(id);
            string victor = FactionCode;
            if (victor == "Ф")
                victor = system.base_rebel_territory ? "Р" : "И";
            int reward = kind switch
            {
                GalaxyOperation.Raid => (60 + system.industry_index * 10) * RaidWealth(id) / 100,
                GalaxyOperation.Liberate => 90 + system.industry_index * 6,
                _ => 0,
            };
            state.galaxySortie = new GalaxySortie
            {
                system = id,
                name = system.name,
                kind = kind,
                victor = victor,
                reward = reward,
                enemyRounds = owner == "Н" ? 1 : Math.Clamp(1 + system.industry_index / 5, 2, 5),
                sites =
                    kind == GalaxyOperation.Raid
                        ? Array.Empty<GalaxySite>()
                        : (GalaxySite[])system.sites.Clone(),
            };
            preparedGalaxyOperation = state.galaxySortie.ToOperation();
            return true;
        }

        private string FactionCode =>
            state.faction switch
            {
                "Пираты" => "П",
                "КЖ" => "К",
                "ФЗИ" => "Ф",
                "Повстанцы" => "Р",
                _ => "",
            };

        private Territory TerritoryOf(string id) =>
            Array.Find(state.territories, item => item.system == id);

        private Territory RecordTerritory(string id)
        {
            var existing = TerritoryOf(id);
            if (existing != null)
                return existing;
            var item = new Territory
            {
                system = id,
                owner = galaxy.Find(id).owner,
                wealth = 100,
            };
            state.territories = state.territories.Append(item).ToArray();
            return item;
        }

        private int RaidWealth(string id)
        {
            var system = galaxy?.Find(id);
            var entry = TerritoryOf(id);
            if (entry == null || system == null)
                return 100;
            return Math.Min(
                100,
                entry.wealth + (state.galaxyTurn - entry.raidTurn) * (8 + system.industry_index)
            );
        }

        private void InheritStoryControl()
        {
            if (galaxy == null)
                return;
            foreach (string id in state.controlledSystems)
            {
                var system = galaxy.Find(id);
                if (system == null)
                    continue;
                var entry = RecordTerritory(id);
                entry.owner =
                    FactionCode == "Ф" ? (system.base_rebel_territory ? "Р" : "И") : FactionCode;
                entry.personal = FactionCode == "П";
            }
        }

        private string ConcludeGalaxySortie(bool victory)
        {
            state.galaxyTurn++;
            var sortie = state.galaxySortie;
            int taxIncome = 0;
            foreach (Territory holding in state.territories.Where(entry => entry.personal))
            {
                int tax =
                    galaxy.Find(holding.system).industry_index * RaidWealth(holding.system) / 100;
                int fund = tax / 5;
                holding.defenseFund = Math.Min(999999, holding.defenseFund + fund);
                taxIncome += (tax - fund) / 2;
            }
            state.credits = Math.Min(999999, state.credits + taxIncome);
            if (victory)
            {
                Territory territory = RecordTerritory(sortie.system);
                if (sortie.kind == GalaxyOperation.Raid)
                {
                    territory.raidTurn = state.galaxyTurn;
                    territory.wealth = 25;
                }
                else
                {
                    territory.owner = sortie.victor;
                    territory.personal = FactionCode == "П";
                }
            }
            state.galaxySortie = null;
            preparedGalaxyOperation = null;
            return taxIncome > 0 ? $" · налоги +{taxIncome} кр." : "";
        }
    }
}
