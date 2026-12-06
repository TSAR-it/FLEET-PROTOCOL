using System;
using System.Linq;
using FleetProtocol.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace FleetProtocol.Range
{
    internal sealed class CampaignScreen : VisualElement
    {
        private const string SaveKey = "fleet.campaign.v1";
        private const string ActiveSlotKey = "fleet.campaign.active";
        private const int SlotCount = 3;
        private readonly Action prepare;
        private readonly Action<CampaignReplay> replay;
        private readonly GalaxyPlot map;
        private readonly GalaxyMap galaxy;
        private readonly VisualElement panel;
        private readonly Label summary;
        private readonly DropdownField destinations;
        private readonly VisualElement mapBody;
        private readonly FleetWorkshop fleetWorkshop;
        private readonly DoctrineWorkshop doctrineWorkshop;
        private readonly ScrollView archive;
        private readonly ScrollView campaigns;
        private int activeSlot;
        public FleetCatalog Catalog { get; }
        private string selectedId;

        public CampaignScreen(Action prepare, Action<CampaignReplay> replay)
        {
            this.prepare = prepare;
            this.replay = replay;
            Catalog = JsonUtility.FromJson<FleetCatalog>(
                Resources.Load<TextAsset>("Campaign/fleet").text
            );
            activeSlot = Mathf.Clamp(PlayerPrefs.GetInt(ActiveSlotKey, 0), 0, SlotCount - 1);
            galaxy = JsonUtility.FromJson<GalaxyMap>(
                Resources.Load<TextAsset>("Campaign/galaxy").text
            );
            Data = new Campaign(LoadSave(activeSlot), Catalog, galaxy);
            AddToClassList("campaign-root");
            var tabs = new VisualElement();
            tabs.AddToClassList("fleet-toolbar");
            Add(tabs);
            FleetWorkshop.ActionButton(tabs, "Карта", ShowMap);
            FleetWorkshop.ActionButton(tabs, "Флот", () => ShowWorkshop(false));
            FleetWorkshop.ActionButton(tabs, "Верфь", () => ShowWorkshop(true));
            FleetWorkshop.ActionButton(tabs, "FPGraph", OpenDoctrine);
            FleetWorkshop.ActionButton(tabs, "Архив", OpenArchive);
            FleetWorkshop.ActionButton(tabs, "Кампании", OpenCampaigns);
            fleetWorkshop = new FleetWorkshop(Save);
            doctrineWorkshop = new DoctrineWorkshop(Save);
            mapBody = new VisualElement();
            mapBody.AddToClassList("campaign-body");
            Add(mapBody);
            Add(fleetWorkshop);
            Add(doctrineWorkshop);
            archive = new ScrollView();
            archive.AddToClassList("fleet-workspace");
            Add(archive);
            campaigns = new ScrollView();
            campaigns.AddToClassList("fleet-workspace");
            Add(campaigns);
            var body = mapBody;

            var mapPanel = new VisualElement();
            mapPanel.AddToClassList("campaign-map");
            body.Add(mapPanel);
            summary = LabelIn(mapPanel, "Пограничная дуга", "range-section-title");
            map = new GalaxyPlot(galaxy, Select, id => Data.Controls(id), id => Data.Owner(id));
            mapPanel.Add(map);
            destinations = new DropdownField(
                "Операция",
                Campaign.Operations.Select(operation => operation.Name).ToList(),
                0
            );
            destinations.RegisterValueChangedCallback(_ =>
            {
                if (destinations.index >= 0)
                    Select(Campaign.Operations[destinations.index].System);
            });
            mapPanel.Add(destinations);

            var scroll = new ScrollView();
            scroll.AddToClassList("campaign-report");
            body.Add(scroll);
            panel = scroll.contentContainer;
        }

        public Campaign Data { get; private set; }

        public void Open()
        {
            selectedId = Data.Current?.System
                ?? Campaign.Operations[Campaign.Operations.Count - 1].System;
            destinations.choices = Campaign
                .Operations.Select(
                    (operation, index) =>
                        index == Data.OperationIndex ? Data.Current.Name : operation.Name
                )
                .ToList();
            destinations.SetValueWithoutNotify(
                Data.Current?.Name ?? Campaign.Operations[Campaign.Operations.Count - 1].Name
            );
            ShowMap();
        }

        private void ShowMap()
        {
            ShowPage(mapBody);
            Refresh();
        }

        private void ShowWorkshop(bool yard)
        {
            ShowPage(fleetWorkshop);
            fleetWorkshop.Open(Data, yard);
        }

        public void OpenDoctrine()
        {
            ShowPage(doctrineWorkshop);
            doctrineWorkshop.Open(Data);
        }

        private void ShowPage(VisualElement page)
        {
            foreach (
                var section in new VisualElement[]
                {
                    mapBody,
                    fleetWorkshop,
                    doctrineWorkshop,
                    archive,
                    campaigns,
                }
            )
                section.style.display = section == page ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void OpenArchive()
        {
            ShowPage(archive);
            archive.Clear();
            LabelIn(archive, "Архив боёв", "range-section-title");
            var records = Data.Archive;
            if (records.Count == 0)
                LabelIn(archive, "Здесь появятся повторы завершённых операций.", "campaign-copy");
            foreach (var record in records)
            {
                var row = new VisualElement();
                row.AddToClassList("fleet-card");
                archive.Add(row);
                var operation = record.Details;
                LabelIn(row, operation.Name, "range-section-title");
                double seconds = record.ticks / (double)BattleSimulation.TicksPerSecond;
                string result = string.IsNullOrEmpty(record.result) ? "" : $" · {record.result}";
                LabelIn(row, $"{operation.System} · {seconds:F1} с{result}", "campaign-copy");
                FleetWorkshop.ActionButton(row, "Смотреть повтор", () => replay(record));
            }
        }

        public void Save()
        {
            PlayerPrefs.SetString(Key(activeSlot), JsonUtility.ToJson(Data.Snapshot()));
            PlayerPrefs.SetInt(ActiveSlotKey, activeSlot);
            PlayerPrefs.Save();
        }

        private void Select(string id)
        {
            selectedId = id;
            Refresh();
        }

        private void Refresh()
        {
            map.Selected = selectedId;
            map.Active = Data.Current?.System;
            map.MarkDirtyRepaint();
            summary.text = $"Пограничная дуга   ·   {map.Count} систем";
            destinations.style.display = Data.InOfflineGalaxy
                ? DisplayStyle.None
                : DisplayStyle.Flex;
            panel.Clear();

            LabelIn(panel, Data.Rank, "range-brand");
            LabelIn(
                panel,
                Data.InOfflineGalaxy
                    ? $"{Data.Credits} кр. · {Data.Faction} · Вылеты {Data.GalaxyTurn}"
                    : $"{Data.Credits} кр. · Операции {Data.OperationIndex}/{Campaign.Operations.Count}",
                "range-section-title"
            );
            var operation = Data.Current;
            if (operation != null)
            {
                if (selectedId != operation.System)
                    AddButton("К текущей операции", () => Select(operation.System));
                else
                    AddButton("Подготовить вылет", prepare, Data.CanLaunch);
                if (!Data.CanLaunch)
                    LabelIn(panel, Data.LaunchBlocker, "fleet-feedback");
            }

            var system = map.Find(selectedId);
            if (system != null)
            {
                LabelIn(panel, $"{system.name} · {system.id}", "campaign-heading");
                if (Data.Controls(system.id))
                    LabelIn(panel, "Под контролем флота", "range-status");
                if (Data.InOfflineGalaxy)
                {
                    string owner = Data.Owner(system.id) switch
                    {
                        "П" => "Пираты",
                        "К" => "КЖ",
                        "Р" => "Повстанцы",
                        "И" => "Местные власти",
                        _ => "Необитаемая территория",
                    };
                    LabelIn(panel, $"Контроль · {owner}", "range-status");
                    if (Data.RaidBlocked(system.id))
                        LabelIn(panel, "Экономика восстанавливается после набега", "campaign-copy");
                    var planned = Data.PlannedGalaxyOrder(system.id);
                    foreach (GalaxyOperation order in Data.GalaxyOrders(system.id))
                    {
                        string title = order switch
                        {
                            GalaxyOperation.Raid => "Подготовить набег",
                            GalaxyOperation.Liberate => "Запланировать освобождение",
                            _ => "Запланировать захват",
                        };
                        AddButton(
                            title,
                            () =>
                            {
                                if (Data.PlanGalaxySortie(system.id, order))
                                    Save();
                                Refresh();
                            },
                            order != planned
                        );
                    }
                    if (planned.HasValue)
                        AddButton("Снять план вылета", () =>
                        {
                            if (Data.CancelGalaxySortie())
                                Save();
                            Refresh();
                        });
                }
                LabelIn(
                    panel,
                    $"Сектор {system.sector_id} · Промышленность {system.industry_index} · Население {system.population_million} млн",
                    "campaign-copy"
                );
            }

            if (operation != null)
            {
                LabelIn(panel, operation.Name, "campaign-heading");
                LabelIn(panel, operation.Brief, "campaign-copy");
            }

            if (Data.LastReport.Length > 0)
                LabelIn(panel, Data.LastReport, "campaign-copy");
            if (Data.StoryDispatch.Length > 0)
                LabelIn(panel, Data.StoryDispatch, "campaign-copy");
            if (Data.LastReplay.Available)
                AddButton("Повтор последнего боя", () => replay(Data.LastReplay));

            if (operation == null && Data.Faction.Length == 0)
            {
                LabelIn(panel, "Осознание", "campaign-heading");
                LabelIn(
                    panel,
                    "Архивы ФЗИ, отчёты о налогах Лиора и признание Элизы подтверждают слова Адрианы. Выберите дальнейший путь флота.",
                    "campaign-copy"
                );
                foreach (string faction in Campaign.Factions)
                {
                    AddButton(faction, () =>
                    {
                        if (Data.DeclareFaction(faction))
                            Save();
                        Refresh();
                    });
                }
            }
            else if (operation == null && Data.InOfflineGalaxy)
                LabelIn(panel, "Выберите систему и доступную операцию.", "campaign-copy");
        }

        private void OpenCampaigns()
        {
            ShowPage(campaigns);
            campaigns.Clear();
            LabelIn(campaigns, "Офлайн-кампании", "range-section-title");
            for (int slot = 0; slot < SlotCount; slot++)
            {
                int selected = slot;
                CampaignSave saved = slot == activeSlot ? Data.Snapshot() : LoadSave(slot);
                var card = FleetWorkshop.Card(
                    campaigns,
                    slot == activeSlot ? $"Кампания {slot + 1} · открыта" : $"Кампания {slot + 1}"
                );
                if (saved == null)
                {
                    AddStarts(card, selected);
                    continue;
                }

                string start = saved.startedAtAwareness ? "Осознание" : "Начало";
                string progress = !string.IsNullOrEmpty(saved.faction)
                    ? saved.faction
                    : $"Операции {saved.operation}/{Campaign.Operations.Count}";
                LabelIn(card, $"{start} · {progress} · {saved.credits} кр.", "campaign-copy");
                if (slot != activeSlot)
                    FleetWorkshop.ActionButton(card, "Загрузить", () =>
                        OpenSlot(selected, new Campaign(saved, Catalog, galaxy))
                    );
                FleetWorkshop.ActionButton(card, "Начать заново", () => ConfirmReset(selected));
            }
        }

        private void ConfirmReset(int slot)
        {
            campaigns.Clear();
            var card = FleetWorkshop.Card(campaigns, $"Заменить кампанию {slot + 1}?");
            LabelIn(card, "Новый старт заменит прогресс и архив в этом слоте.", "campaign-copy");
            AddStarts(card, slot);
            FleetWorkshop.ActionButton(card, "Отмена", OpenCampaigns);
        }

        private void AddStarts(VisualElement parent, int slot)
        {
            FleetWorkshop.ActionButton(parent, "Начало", () =>
                OpenSlot(slot, new Campaign(catalog: Catalog, galaxy: galaxy))
            );
            FleetWorkshop.ActionButton(parent, "Осознание", () =>
                OpenSlot(slot, Campaign.StartAtAwareness(Catalog, galaxy))
            );
        }

        private void OpenSlot(int slot, Campaign campaign)
        {
            Save();
            activeSlot = slot;
            Data = campaign;
            Save();
            Open();
        }

        internal static Label LabelIn(VisualElement parent, string text, string className)
        {
            var label = new Label(text);
            label.AddToClassList(className);
            parent.Add(label);
            return label;
        }

        private void AddButton(string title, Action action, bool enabled = true)
        {
            var button = new Button(action) { text = title };
            button.AddToClassList("range-restart");
            button.AddToClassList("campaign-action");
            button.SetEnabled(enabled);
            panel.Add(button);
        }

        private static string Key(int slot) => slot == 0 ? SaveKey : $"{SaveKey}.{slot}";

        private static CampaignSave LoadSave(int slot)
        {
            string key = Key(slot);
            if (!PlayerPrefs.HasKey(key))
                return null;
            try
            {
                return JsonUtility.FromJson<CampaignSave>(PlayerPrefs.GetString(key));
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private sealed class GalaxyPlot : VisualElement
        {
            private readonly GalaxyMap data;
            private readonly Func<string, string> owner;
            private readonly Func<string, bool> controlled;
            private readonly Vector2 minimum;
            private readonly Vector2 extent;
            private static readonly Color RouteColor = new Color32(39, 67, 93, 255);
            private static readonly Color CurrentColor = new Color32(106, 223, 255, 255);

            public GalaxyPlot(
                GalaxyMap data,
                Action<string> select,
                Func<string, bool> controlled,
                Func<string, string> owner
            )
            {
                this.data = data;
                this.controlled = controlled;
                this.owner = owner;
                minimum = new Vector2(
                    data.systems.Min(star => star.x),
                    data.systems.Min(star => star.y)
                );
                extent =
                    new Vector2(data.systems.Max(star => star.x), data.systems.Max(star => star.y))
                    - minimum;
                AddToClassList("campaign-galaxy");
                generateVisualContent += Draw;
                RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button != 0)
                        return;
                    Vector2 point = evt.localPosition;
                    GalaxySystem nearest = null;
                    float distance = 144;
                    foreach (GalaxySystem star in data.systems)
                    {
                        float candidate = (Project(star) - point).sqrMagnitude;
                        if (candidate < distance)
                        {
                            nearest = star;
                            distance = candidate;
                        }
                    }
                    if (nearest != null)
                        select(nearest.id);
                });
            }

            public int Count => data.systems.Length;
            public string Selected { get; set; }
            public string Active { get; set; }

            public GalaxySystem Find(string id) => data.Find(id);

            private Vector2 Project(GalaxySystem star)
            {
                const float padding = 18f;
                var area = contentRect.size - Vector2.one * (padding * 2);
                return new Vector2(
                    padding + area.x * (star.x - minimum.x) / extent.x,
                    padding + area.y * (1 - (star.y - minimum.y) / extent.y)
                );
            }

            private void Draw(MeshGenerationContext context)
            {
                if (contentRect.width < 40 || contentRect.height < 40)
                    return;
                var painter = context.painter2D;
                painter.lineWidth = 0.65f;
                painter.strokeColor = RouteColor;
                painter.BeginPath();
                foreach (GalaxyRoute route in data.links)
                {
                    painter.MoveTo(Project(data.systems[route.a]));
                    painter.LineTo(Project(data.systems[route.b]));
                }
                painter.Stroke();
                foreach (GalaxySystem star in data.systems)
                {
                    Vector2 point = Project(star);
                    bool active = star.id == Active;
                    bool captured = controlled(star.id);
                    painter.fillColor =
                        active ? CurrentColor
                        : captured ? new Color32(145, 218, 187, 255)
                        : owner(star.id) switch
                        {
                            "П" => new Color32(170, 114, 94, 255),
                            "К" => new Color32(115, 163, 199, 255),
                            _ => new Color32(132, 151, 155, 255),
                        };
                    painter.BeginPath();
                    painter.Arc(
                        point,
                        active ? 4.1f
                            : captured ? 3f
                            : 1.65f,
                        0,
                        360
                    );
                    painter.Fill();
                    if (star.id == Selected || active)
                    {
                        painter.strokeColor = active ? CurrentColor : Color.white;
                        painter.BeginPath();
                        painter.Arc(point, star.id == Selected ? 9f : 6.5f, 0, 360);
                        painter.Stroke();
                    }
                }
            }
        }
    }
}
