using System;
using System.Collections.Generic;
using System.Linq;
using FleetProtocol.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace FleetProtocol.Range
{
    internal sealed class FleetWorkshop : VisualElement
    {
        private const string TemplateKey = "fleet.templates.v1";

        [Serializable]
        private sealed class TemplateLibrary
        {
            public FleetTemplate[] entries = Array.Empty<FleetTemplate>();
        }

        private static readonly List<string> Lanes = new List<string>
        {
            "По умолчанию",
            "Левый фланг",
            "Центр",
            "Правый фланг",
        };
        private readonly Action save;
        private readonly Label summary;
        private readonly Label feedback;
        private readonly ScrollView left;
        private readonly ScrollView right;
        private readonly TemplateLibrary templates;
        private FleetTemplate selectedTemplate;
        private FleetTemplateQuote templateQuote;
        private string templateName = "";
        private Campaign campaign;
        private bool yard;
        private bool showTemplates;
        private int selected;

        public FleetWorkshop(Action save)
        {
            this.save = save;
            templates = LoadTemplates();
            AddToClassList("fleet-workspace");
            summary = CampaignScreen.LabelIn(this, "", "range-section-title");
            feedback = CampaignScreen.LabelIn(this, "", "fleet-feedback");
            var columns = new VisualElement();
            columns.AddToClassList("fleet-columns");
            Add(columns);
            left = new ScrollView();
            left.AddToClassList("fleet-column");
            columns.Add(left);
            right = new ScrollView();
            right.AddToClassList("fleet-column");
            columns.Add(right);
        }

        public void Open(Campaign data, bool showYard)
        {
            if (campaign != data)
                selected = 0;
            campaign = data;
            yard = showYard;
            showTemplates = false;
            selectedTemplate = null;
            templateQuote = null;
            feedback.text = "";
            Render();
        }

        private void Render()
        {
            var ships = campaign.Fleet;
            var ship = ships.FirstOrDefault(entry => entry.id == selected)
                ?? ships.FirstOrDefault(entry => entry.id == campaign.Flagship)
                ?? ships.FirstOrDefault();
            selected = ship?.id ?? 0;
            summary.text =
                $"{(yard ? "Верфь Лиора" : "Флот")}  ·  {campaign.Credits} кр.  ·  Вместимость {campaign.CommandUsed}/{campaign.CommandLimit}";
            left.Clear();
            right.Clear();

            if (yard)
                RenderMarket();
            else
                RenderRoster(ships);

            if (!yard)
            {
                ActionButton(right, showTemplates ? "Вернуться к кораблю" : "Шаблоны флота", () =>
                {
                    showTemplates = !showTemplates;
                    selectedTemplate = null;
                    templateQuote = null;
                    Render();
                });
                if (showTemplates)
                {
                    RenderTemplates();
                    return;
                }
            }

            if (ship != null)
                RenderShip(ships, ship);
            else
                CampaignScreen.LabelIn(
                    right,
                    "Купите корпус на верфи, чтобы сформировать флот.",
                    "campaign-copy"
                );
        }

        private void RenderTemplates()
        {
            var card = Card(right, "Шаблоны флота");
            var name = new TextField("Название") { maxLength = 48, value = templateName };
            name.RegisterValueChangedCallback(change => templateName = change.newValue);
            card.Add(name);
            ActionButton(card, "Сохранить шаблон", () =>
            {
                string title = templateName.Trim();
                if (title.Length == 0)
                    feedback.text = "Введите название шаблона.";
                else if (templates.entries.Any(entry => entry.name == title))
                    feedback.text = "Шаблон с этим названием уже существует.";
                else if (campaign.Flagship == 0)
                    feedback.text = "Назначьте флагман перед сохранением шаблона.";
                else
                {
                    templates.entries = templates
                        .entries.Append(campaign.CaptureFleetTemplate(title))
                        .ToArray();
                    SaveTemplates();
                    templateName = "";
                    feedback.text = "Шаблон сохранён для всех офлайн-кампаний.";
                    Render();
                }
            });
            foreach (FleetTemplate entry in templates.entries)
                ActionButton(card, $"Рассчитать · {entry.name}", () =>
                {
                    selectedTemplate = entry;
                    templateQuote = campaign.PreviewFleetTemplate(entry);
                    Render();
                });
            if (selectedTemplate == null)
                return;

            var order = Card(right, selectedTemplate.name);
            CampaignScreen.LabelIn(order, $"Стоимость · {templateQuote.Cost} кр.", "campaign-copy");
            foreach (var purchases in templateQuote.Purchases.GroupBy(purchase => purchase))
                CampaignScreen.LabelIn(
                    order,
                    $"{purchases.Key} · {purchases.Count()} шт.",
                    "campaign-copy"
                );
            if (templateQuote.Error.Length > 0)
                CampaignScreen.LabelIn(order, templateQuote.Error, "campaign-copy");
            ActionButton(
                order,
                "Подтвердить состав",
                () =>
                {
                    string error = campaign.ApplyFleetTemplate(
                        selectedTemplate,
                        templateQuote.Cost
                    );
                    selectedTemplate = null;
                    templateQuote = null;
                    if (error.Length == 0)
                        selected = campaign.Flagship;
                    Apply(error, "Состав по шаблону готов.");
                },
                templateQuote.Error.Length == 0
            );
            ActionButton(order, "Удалить шаблон", () =>
            {
                templates.entries = templates
                    .entries.Where(entry => entry != selectedTemplate)
                    .ToArray();
                selectedTemplate = null;
                templateQuote = null;
                SaveTemplates();
                Render();
            });
        }

        private void SaveTemplates()
        {
            PlayerPrefs.SetString(TemplateKey, JsonUtility.ToJson(templates));
            PlayerPrefs.Save();
        }

        private static TemplateLibrary LoadTemplates()
        {
            try
            {
                var library = JsonUtility.FromJson<TemplateLibrary>(
                    PlayerPrefs.GetString(TemplateKey)
                ) ?? new TemplateLibrary();
                library.entries = library.entries?.Where(entry => entry != null).ToArray()
                    ?? Array.Empty<FleetTemplate>();
                return library;
            }
            catch (ArgumentException)
            {
                return new TemplateLibrary();
            }
        }

        private void RenderMarket()
        {
            if (campaign.HasProduction)
            {
                var schedule = Card(left, "Производство");
                CampaignScreen.LabelIn(
                    schedule,
                    $"Партия {campaign.ProductionCycle + 1} · Следующий цикл через {campaign.ProductionMinutesRemaining} мин.",
                    "campaign-copy"
                );
                ActionButton(schedule, "Дождаться поставки", () =>
                    Apply(
                        campaign.WaitForProduction() ? "" : "Производство недоступно.",
                        "Партия поступила на склад."
                    )
                );
            }
            foreach (FleetHull model in campaign.ShipyardStock)
            {
                var card = Card(left, $"{model.name} · {model.shipClass}");
                string requirement =
                    campaign.Available(model) ? ""
                    : model.requiredRank == 1 ? " · Капитан II ранга"
                    : " · Капитан I ранга";
                CampaignScreen.LabelIn(
                    card,
                    $"{model.role} · {model.capacity} ед. вместимости{requirement}",
                    "campaign-copy"
                );
                int stock = campaign.ShipStock(model);
                int price = campaign.ShipPrice(model);
                if (campaign.HasProduction)
                    CampaignScreen.LabelIn(card, $"На верфи · {stock}", "campaign-copy");
                ActionButton(
                    card,
                    $"Купить · {price} кр.",
                    () =>
                    {
                        string error = campaign.BuyShip(model.id);
                        if (error.Length == 0)
                            selected = campaign.Fleet.Last().id;
                        Apply(error, "Корабль поступил в резерв.");
                    },
                    campaign.Available(model) && stock > 0 && campaign.Credits >= price
                );
            }
        }

        private void RenderRoster(IReadOnlyList<FleetShip> ships)
        {
            foreach (FleetShip ship in ships)
            {
                var hull = campaign.Model(ship.variant);
                var card = Card(left, $"{hull.name}  #{ship.id:0000}");
                string role =
                    ship.id == campaign.Flagship ? "Флагман"
                    : ship.deployed ? "В составе вылета"
                    : "Резерв";
                CampaignScreen.LabelIn(
                    card,
                    $"{role} · {hull.shipClass} · Остов {ship.hull}/{hull.hull}",
                    "campaign-copy"
                );
                ActionButton(card, "Управлять", () =>
                {
                    selected = ship.id;
                    feedback.text = "";
                    Render();
                });
            }
        }

        private void RenderShip(IReadOnlyList<FleetShip> ships, FleetShip ship)
        {
            var model = campaign.Model(ship.variant);
            if (yard)
            {
                var names = ships
                    .Select(entry => $"{campaign.Model(entry.variant).name} #{entry.id:0000}")
                    .ToList();
                var picker = new DropdownField(
                    "Корабль",
                    names,
                    ships.ToList().FindIndex(entry => entry.id == ship.id)
                );
                picker.RegisterValueChangedCallback(_ =>
                {
                    if (picker.index < 0)
                        return;
                    selected = ships[picker.index].id;
                    feedback.text = "";
                    Render();
                });
                right.Add(picker);
            }

            var details = Card(right, $"{model.name} · {model.id}");
            CampaignScreen.LabelIn(
                details,
                $"{model.shipClass} · {model.role} · {model.capacity} ед. вместимости",
                "campaign-copy"
            );
            CampaignScreen.LabelIn(
                details,
                $"Остов {ship.hull}/{model.hull} · Броня {ship.armor.Sum()}/{model.armor * 6} · Боезапас {ship.rounds}/{model.rounds}",
                "campaign-copy"
            );
            if (!yard)
            {
                ActionButton(
                    details,
                    ship.deployed ? "Отправить в резерв" : "Включить в вылет",
                    () => Apply(campaign.SetDeployed(ship.id, !ship.deployed))
                );
                if (ship.id != campaign.Flagship)
                    ActionButton(
                        details,
                        "Назначить флагманом",
                        () => Apply(campaign.SetFlagship(ship.id)),
                        ship.deployed
                    );
                var lane = new DropdownField("Позиция", Lanes, (int)ship.lane);
                lane.RegisterValueChangedCallback(_ =>
                    Apply(campaign.SetLane(ship.id, (DeploymentLane)lane.index))
                );
                details.Add(lane);
            }

            int repair = campaign.RepairPrice(ship);
            if (repair > 0)
                ActionButton(
                    details,
                    $"Ремонт · {repair} кр.",
                    () => Apply(campaign.RepairShip(ship.id), "Остов и броня восстановлены."),
                    campaign.Credits >= repair
                );
            if (ship.rounds < model.rounds)
                ActionButton(
                    details,
                    $"Боезапас · {model.supplyPrice} кр.",
                    () => Apply(campaign.Resupply(ship.id), "Боезапас пополнен."),
                    campaign.Credits >= model.supplyPrice
                );

            if (model.shield?.Available == true)
            {
                var defense = Card(right, "Энергетический щит");
                CampaignScreen.LabelIn(
                    defense,
                    ship.destroyedShield
                        ? "Генератор уничтожен"
                        : $"Заряд · {model.shield.capacity:F1} МДж",
                    "campaign-copy"
                );
                if (ship.destroyedShield)
                    ActionButton(
                        defense,
                        $"Заменить генератор · {model.shield.price} кр.",
                        () => Apply(campaign.ReplaceShield(ship.id), "Генератор заменён."),
                        campaign.Credits >= model.shield.price
                    );
            }

            if (ship.destroyedAntenna || ship.destroyedRadar)
            {
                var electronics = Card(right, "Связь и разведка");
                if (ship.destroyedAntenna)
                    AddSensorService(electronics, ship.id, "антенну", model.antenna, antenna: true);
                if (ship.destroyedRadar)
                    AddSensorService(electronics, ship.id, "радар", model.radar, antenna: false);
            }

            var fitting = Card(right, "Вооружение");
            CampaignScreen.LabelIn(
                fitting,
                $"Слот {model.refit.slotId} · {model.refit.rank} · {model.refit.kind}",
                "campaign-copy"
            );
            CampaignScreen.LabelIn(
                fitting,
                ship.destroyedWeapon
                    ? $"Уничтожено · {ship.weapon}"
                    : $"Установлено · {ship.weapon}",
                "campaign-copy"
            );
            foreach (ModuleOption module in model.refit.modules)
            {
                if (module.id == ship.weapon && !ship.destroyedWeapon)
                    continue;
                int stock = campaign.Modules(module.id);
                CampaignScreen.LabelIn(
                    fitting,
                    $"{module.name} · {module.id} · склад {stock}",
                    "campaign-copy"
                );
                if (stock > 0)
                    ActionButton(fitting, "Установить", () =>
                        Apply(campaign.EquipModule(ship.id, module.id), "Вооружение заменено.")
                    );
                if (module.market)
                {
                    int offered = campaign.ModuleStock(module);
                    int price = campaign.ModulePrice(module);
                    if (campaign.HasProduction)
                        CampaignScreen.LabelIn(fitting, $"На верфи · {offered}", "campaign-copy");
                    ActionButton(
                        fitting,
                        $"Купить модуль · {price} кр.",
                        () => Apply(campaign.BuyModule(ship.id, module.id), "Модуль на складе."),
                        offered > 0 && campaign.Credits >= price
                    );
                }
            }
        }

        private void AddSensorService(
            VisualElement card,
            int shipId,
            string name,
            FleetSensor part,
            bool antenna
        )
        {
            if (part?.Available != true)
                return;
            ActionButton(
                card,
                $"Заменить {name} · {part.price} кр.",
                () => Apply(campaign.ReplaceSensor(shipId, antenna), "Модуль заменён."),
                campaign.Credits >= part.price
            );
        }

        private void Apply(string error, string success = "")
        {
            if (error.Length == 0)
                save();
            feedback.text = error.Length > 0 ? error : success;
            Render();
        }

        internal static VisualElement Card(VisualElement parent, string title)
        {
            var card = new VisualElement();
            card.AddToClassList("fleet-card");
            CampaignScreen.LabelIn(card, title, "fleet-card-title");
            parent.Add(card);
            return card;
        }

        internal static Button ActionButton(
            VisualElement parent,
            string title,
            Action run,
            bool enabled = true
        )
        {
            var button = new Button(run) { text = title };
            button.AddToClassList("range-restart");
            button.AddToClassList("fleet-action");
            button.SetEnabled(enabled);
            parent.Add(button);
            return button;
        }
    }
}
