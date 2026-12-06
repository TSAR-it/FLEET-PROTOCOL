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
        private readonly Action prepare;
        private readonly Action<CampaignReplay> replay;
        private readonly GalaxyPlot map;
        private readonly VisualElement panel;
        private readonly Label summary;
        private readonly DropdownField destinations;
        private readonly VisualElement mapBody;
        private readonly FleetWorkshop fleetWorkshop;
        private readonly DoctrineWorkshop doctrineWorkshop;
        private readonly ScrollView archive;
        public FleetCatalog Catalog { get; }
        private string selectedId;

        public CampaignScreen(Action prepare, Action<CampaignReplay> replay)
        {
            this.prepare = prepare;
            this.replay = replay;
            Catalog = JsonUtility.FromJson<FleetCatalog>(
                Resources.Load<TextAsset>("Campaign/fleet").text
            );
            Data = new Campaign(LoadSave(), Catalog);
            AddToClassList("campaign-root");
            var tabs = new VisualElement();
            tabs.AddToClassList("fleet-toolbar");
            Add(tabs);
            FleetWorkshop.ActionButton(tabs, "Карта", ShowMap);
            FleetWorkshop.ActionButton(tabs, "Флот", () => ShowWorkshop(false));
            FleetWorkshop.ActionButton(tabs, "Верфь", () => ShowWorkshop(true));
            FleetWorkshop.ActionButton(tabs, "FPGraph", OpenDoctrine);
            FleetWorkshop.ActionButton(tabs, "Архив", OpenArchive);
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
            var body = mapBody;

            var mapPanel = new VisualElement();
            mapPanel.AddToClassList("campaign-map");
            body.Add(mapPanel);
            summary = LabelIn(mapPanel, "Пограничная дуга", "range-section-title");
            var galaxy = JsonUtility.FromJson<Galaxy>(
                Resources.Load<TextAsset>("Campaign/galaxy").text
            );
            map = new GalaxyPlot(galaxy, Select, id => Data.Controls(id));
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
            PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(Data.Snapshot()));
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
            panel.Clear();

            LabelIn(panel, Data.Rank, "range-brand");
            LabelIn(
                panel,
                $"{Data.Credits} кр.  ·  Операции {Data.OperationIndex}/{Campaign.Operations.Count}",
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
            else if (operation == null)
            {
                LabelIn(panel, "Кампания завершена", "campaign-heading");
                LabelIn(
                    panel,
                    $"Флот продолжит службу за сторону «{Data.Faction}». Итоги кампании сохранены.",
                    "campaign-copy"
                );
                AddButton("Новая кампания", ConfirmReset);
            }
        }

        private void ConfirmReset()
        {
            panel.Clear();
            LabelIn(panel, "Начать кампанию заново?", "campaign-heading");
            LabelIn(panel, "Прогресс кампании будет сброшен.", "campaign-copy");
            AddButton("Продолжить текущую", Refresh);
            AddButton("Начать заново", () =>
            {
                Data = new Campaign(catalog: Catalog);
                Save();
                Open();
            });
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

        private static CampaignSave LoadSave()
        {
            if (!PlayerPrefs.HasKey(SaveKey))
                return null;
            try
            {
                return JsonUtility.FromJson<CampaignSave>(PlayerPrefs.GetString(SaveKey));
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        [Serializable]
        private sealed class Galaxy
        {
            public Star[] systems = Array.Empty<Star>();
            public Route[] links = Array.Empty<Route>();
        }

        [Serializable]
        private sealed class Star
        {
            public string id = "";
            public string name = "";
            public string sector_id = "";
            public string owner = "";
            public float x = 0;
            public float y = 0;
            public int population_million = 0;
            public int industry_index = 0;
        }

        [Serializable]
        private sealed class Route
        {
            public int a = 0;
            public int b = 0;
        }

        private sealed class GalaxyPlot : VisualElement
        {
            private readonly Galaxy data;
            private readonly Func<string, bool> controlled;
            private readonly Vector2 minimum;
            private readonly Vector2 extent;
            private static readonly Color RouteColor = new Color32(39, 67, 93, 255);
            private static readonly Color CurrentColor = new Color32(106, 223, 255, 255);

            public GalaxyPlot(Galaxy data, Action<string> select, Func<string, bool> controlled)
            {
                this.data = data;
                this.controlled = controlled;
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
                    Star nearest = null;
                    float distance = 144;
                    foreach (Star star in data.systems)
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

            public Star Find(string id) => Array.Find(data.systems, star => star.id == id);

            private Vector2 Project(Star star)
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
                foreach (Route route in data.links)
                {
                    painter.MoveTo(Project(data.systems[route.a]));
                    painter.LineTo(Project(data.systems[route.b]));
                }
                painter.Stroke();
                foreach (Star star in data.systems)
                {
                    Vector2 point = Project(star);
                    bool active = star.id == Active;
                    bool captured = controlled(star.id);
                    painter.fillColor =
                        active ? CurrentColor
                        : captured ? new Color32(145, 218, 187, 255)
                        : star.owner switch
                        {
                            "П" => new Color32(170, 114, 94, 255),
                            "КЖ" => new Color32(115, 163, 199, 255),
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
