using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetProtocol.Simulation
{
    [Serializable]
    public sealed class FleetTemplate
    {
        public string name;
        public FleetTemplateShip[] ships;
        public DoctrineProfile[] doctrines;
    }

    [Serializable]
    public sealed class FleetTemplateShip
    {
        public string variant;
        public string weapon;
        public int rounds;
        public DeploymentLane lane;
        public bool deployed;
        public bool flagship;
    }

    public sealed class FleetTemplateQuote
    {
        internal FleetTemplateQuote(
            string error,
            int cost = 0,
            IReadOnlyList<string> purchases = null
        )
        {
            Error = error;
            Cost = cost;
            Purchases = purchases ?? Array.Empty<string>();
        }

        public string Error { get; }
        public int Cost { get; }
        public IReadOnlyList<string> Purchases { get; }
    }

    public sealed partial class Campaign
    {
        public FleetTemplate CaptureFleetTemplate(string name) =>
            new FleetTemplate
            {
                name = name,
                ships = state
                    .fleet.Select(ship => new FleetTemplateShip
                    {
                        variant = ship.variant,
                        weapon = ship.weapon,
                        rounds = ship.rounds,
                        lane = ship.lane,
                        deployed = ship.deployed,
                        flagship = ship.id == Flagship,
                    })
                    .ToArray(),
                doctrines = Enumerable
                    .Range(0, DoctrineSlots)
                    .Select(slot => new DoctrineProfile
                    {
                        source = DoctrineAt(slot),
                        positions = PositionsAt(slot).ToArray(),
                    })
                    .ToArray(),
            };

        public FleetTemplateQuote PreviewFleetTemplate(FleetTemplate template) =>
            StageFleetTemplate(template, out _);

        public string ApplyFleetTemplate(FleetTemplate template, int approvedCost)
        {
            var quote = StageFleetTemplate(template, out Campaign staged);
            if (quote.Error.Length != 0)
                return quote.Error;
            if (approvedCost != quote.Cost)
                return "Цена изменилась. Рассчитайте заказ заново.";

            state = staged.state;
            return "";
        }

        private FleetTemplateQuote StageFleetTemplate(FleetTemplate template, out Campaign staged)
        {
            staged = null;
            if (catalog == null || active != null)
                return new FleetTemplateQuote("Шаблоны доступны между вылетами.");
            if (
                template?.ships == null
                || template.doctrines?.Length != DoctrineSlots
                || template.doctrines.Any(profile =>
                    profile == null || profile.positions?.Any(position => position == null) == true
                )
                || template.ships.Any(ship => ship == null || Model(ship.variant) == null)
                || template.ships.Count(ship => ship.flagship) != 1
                || template.ships.Any(ship => ship.flagship && !ship.deployed)
            )
                return new FleetTemplateQuote(
                    "Шаблон повреждён или использует неизвестные корпуса."
                );

            if (
                template
                    .ships.Where(ship => ship.deployed)
                    .Sum(ship => (long)Model(ship.variant).capacity) > CommandLimit
            )
                return new FleetTemplateQuote(
                    "Вместимость шаблона превышает допуск вашего звания."
                );

            try
            {
                foreach (var profile in template.doctrines)
                    DoctrineProgram.Parse(profile?.source);
            }
            catch (FormatException error)
            {
                return new FleetTemplateQuote(error.Message);
            }

            var draft = (Campaign)MemberwiseClone();
            draft.state = Copy(state);
            draft.state.credits = int.MaxValue;
            foreach (var ship in draft.state.fleet)
                ship.deployed = false;
            draft.state.fleetFlagship = 0;

            var purchases = new List<string>();
            var chosen = new HashSet<int>();
            var entries = template.ships.OrderByDescending(ship => ship.deployed).ToArray();
            var ships = new FleetShip[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                ships[i] = draft
                    .state.fleet.Where(ship =>
                        ship.variant == entry.variant
                        && ship.weapon == entry.weapon
                        && !ship.destroyedWeapon
                        && !chosen.Contains(ship.id)
                    )
                    .OrderByDescending(ship => ship.rounds)
                    .ThenBy(ship => ship.id)
                    .FirstOrDefault();
                if (ships[i] != null)
                    chosen.Add(ships[i].id);
            }

            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                var hull = Model(entry.variant);
                if (
                    entry.rounds < 0
                    || entry.rounds > hull.rounds
                    || entry.lane < DeploymentLane.Default
                    || entry.lane > DeploymentLane.Right
                    || (
                        !string.IsNullOrEmpty(entry.weapon)
                        && (hull.refit == null || !hull.refit.TryFit(entry.weapon, out _, out _))
                    )
                )
                    return new FleetTemplateQuote($"{hull.name}: несовместимая конфигурация.");

                var ship = ships[i]
                    ?? draft.state.fleet.FirstOrDefault(ship =>
                        ship.variant == entry.variant && !chosen.Contains(ship.id)
                    );
                if (ship == null)
                {
                    string error = draft.BuyShip(entry.variant);
                    if (error.Length != 0)
                        return new FleetTemplateQuote($"{hull.name}: {error}");
                    ship = draft.state.fleet.Last();
                    purchases.Add(hull.name);
                }

                string problem = draft.ConfigureTemplateShip(ship, entry, purchases);
                if (problem.Length != 0)
                    return new FleetTemplateQuote($"{hull.name}: {problem}");
                chosen.Add(ship.id);
            }

            var profiles = template.doctrines.Select(profile => profile.Copy()).ToArray();
            draft.state.doctrine = profiles[0].source;
            draft.state.graphPositions = profiles[0].positions;
            draft.state.reserves = profiles.Skip(1).ToArray();
            int cost = int.MaxValue - draft.state.credits;
            if (cost > Credits)
                return new FleetTemplateQuote(
                    "Недостаточно кредитов на весь заказ.",
                    cost,
                    purchases
                );

            draft.state.credits = Credits - cost;
            staged = draft;
            return new FleetTemplateQuote("", cost, purchases);
        }

        private string ConfigureTemplateShip(
            FleetShip ship,
            FleetTemplateShip entry,
            List<string> purchases
        )
        {
            if (
                (!string.IsNullOrEmpty(entry.weapon) && ship.weapon != entry.weapon)
                || ship.destroyedWeapon
            )
            {
                if (Modules(entry.weapon) == 0)
                {
                    string error = BuyModule(ship.id, entry.weapon);
                    if (error.Length != 0)
                        return error;
                    purchases.Add(
                        Model(ship.variant)
                            .refit.modules.First(module => module.id == entry.weapon)
                            .name
                    );
                }
                string issue = EquipModule(ship.id, entry.weapon);
                if (issue.Length != 0)
                    return issue;
            }
            if (ship.rounds < entry.rounds)
            {
                string error = Resupply(ship.id);
                if (error.Length != 0)
                    return error;
                purchases.Add($"Боезапас · {Model(ship.variant).name}");
            }

            ship.lane = entry.lane;
            ship.deployed = entry.deployed;
            if (entry.flagship)
                state.fleetFlagship = ship.id;
            return "";
        }
    }
}
