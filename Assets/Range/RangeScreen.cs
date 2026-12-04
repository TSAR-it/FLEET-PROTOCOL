using System.Globalization;
using System.Linq;
using FleetProtocol.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace FleetProtocol.Range
{
    [DisallowMultipleComponent]
    public sealed class RangeScreen : MonoBehaviour
    {
        private const int RangeTicks = 240;

        private RangeScenario scenario;
        private SkirmishScenario skirmish;
        private CombatObservation observation;
        private Label title;
        private Label ownStatus;
        private Button mode;
        private bool combat;
        private BattleSimulation Battle => combat ? skirmish.Battle : scenario.Battle;
        private bool Running =>
            combat ? skirmish.Outcome == BattleOutcome.InProgress : Battle.Tick < RangeTicks;
        private RangePlot plot;
        private ScrollView contactLog;
        private Label emptyLog;
        private Label elapsed;
        private Label status;
        private Label impacts;
        private Label collisions;
        private GameObject interfaceHost;
        private PanelSettings panelSettings;
        private double accumulator;
        private int impactCount;
        private int collisionCount;

        private void OnEnable()
        {
            panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            panelSettings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("FleetRangeTheme");

            interfaceHost = new GameObject("Range interface");
            interfaceHost.SetActive(false);
            interfaceHost.transform.SetParent(transform, false);
            var document = interfaceHost.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            interfaceHost.SetActive(true);

            BuildInterface(document.rootVisualElement);
            Restart();
        }

        private void OnDisable()
        {
            if (interfaceHost != null)
            {
                interfaceHost.SetActive(false);
                Destroy(interfaceHost);
            }
            if (panelSettings != null)
                Destroy(panelSettings);
        }

        private void Update()
        {
            if (!Running)
                return;

            accumulator += Time.unscaledDeltaTime;
            const double tickDuration = 1d / BattleSimulation.TicksPerSecond;
            bool advanced = false;
            while (accumulator >= tickDuration && Running)
            {
                accumulator -= tickDuration;
                if (combat)
                {
                    skirmish.Step();
                    UpdateObservation();
                }
                else
                    scenario.Step();

                foreach (BattleContact contact in Battle.Contacts)
                {
                    if (!combat || IsObservable(contact))
                        RegisterContact(contact);
                }
                advanced = true;
            }

            if (advanced)
                Refresh();
        }

        private void BuildInterface(VisualElement root)
        {
            root.AddToClassList("range-root");
            root.styleSheets.Add(Resources.Load<StyleSheet>("FleetRange"));
            var header = AddElement(root, "range-header");
            var titles = AddElement(header, "range-titles");
            AddLabel(titles, "range-brand", "FLEET PROTOCOL");
            title = AddLabel(titles, "range-title", "Испытательный полигон");
            var actions = AddElement(header, "range-actions");
            mode = new Button(() =>
            {
                combat = !combat;
                Restart();
            });
            mode.AddToClassList("range-restart");
            actions.Add(mode);
            var restart = new Button(Restart) { text = "Перезапустить" };
            restart.AddToClassList("range-restart");
            actions.Add(restart);

            var content = AddElement(root, "range-content");
            var field = AddElement(content, "range-field");
            var fieldHeader = AddElement(field, "range-field-header");
            AddLabel(fieldHeader, "range-section-title", "Тактическая карта");
            var legend = AddElement(fieldHeader, "range-legend");
            AddLabel(legend, "range-blue", "●  Синий флот");
            AddLabel(legend, "range-amber", "●  Янтарный флот");
            plot = new RangePlot();
            plot.AddToClassList("range-plot");
            field.Add(plot);
            var footer = AddElement(field, "range-field-footer");
            status = AddLabel(footer, "range-status", "");
            AddLabel(footer, "range-muted", "30 тиков/с");

            var report = AddElement(content, "range-report");
            AddLabel(report, "range-section-title", "Телеметрия");
            elapsed = AddMetric(report, "Время прогона");
            impacts = AddMetric(report, "Попадания");
            collisions = AddMetric(report, "Столкновения");
            ownStatus = AddLabel(report, "range-muted", "");
            AddLabel(report, "range-log-title", "Журнал контактов");
            contactLog = new ScrollView();
            contactLog.AddToClassList("range-log");
            report.Add(contactLog);
            emptyLog = AddLabel(contactLog, "range-muted", "Ожидание первого контакта…");

            root.RegisterCallback<GeometryChangedEvent>(evt =>
                root.EnableInClassList("range-compact", evt.newRect.width < 820)
            );
        }

        private void Restart()
        {
            if (combat)
                skirmish = new SkirmishScenario();
            else
                scenario = new RangeScenario();
            title.text = combat ? "Тактический бой" : "Испытательный полигон";
            mode.text = combat ? "Полигон P0" : "Бой P1";
            accumulator = 0;
            impactCount = 0;
            collisionCount = 0;
            contactLog.Clear();
            contactLog.Add(emptyLog);
            plot.Reset(Battle);
            UpdateObservation();
            Refresh();
        }

        private void Refresh()
        {
            int tick = Battle.Tick;
            elapsed.text =
                (tick / (double)BattleSimulation.TicksPerSecond).ToString(
                    "F2",
                    CultureInfo.InvariantCulture
                ) + " с";
            impacts.text = impactCount.ToString(CultureInfo.InvariantCulture);
            collisions.text = collisionCount.ToString(CultureInfo.InvariantCulture);
            status.text =
                combat
                    ? skirmish.Outcome switch
                    {
                        BattleOutcome.BlueVictory => "Победа синего флота",
                        BattleOutcome.AmberVictory => "Победа янтарного флота",
                        BattleOutcome.MutualLoss => "Оба флота покинули бой",
                        _ => "Бой идёт",
                    }
                : Running ? "Прогон идёт"
                : "Прогон завершён";
            ownStatus.style.display = combat ? DisplayStyle.Flex : DisplayStyle.None;
            if (combat)
            {
                ownStatus.text =
                    observation.OwnShips.Count == 0
                        ? "Свои корабли покинули бой"
                        : string.Join(
                            "\n",
                            observation.OwnShips.Select(ship =>
                                $"{plot.HullName(ship.Id)}  Остов {ship.Systems.Hull:F0} · Энергия {ship.Systems.Energy:F1} · БК {ship.Systems.Rounds}"
                            )
                        );
            }
            plot.MarkDirtyRepaint();
        }

        private void UpdateObservation()
        {
            observation = combat
                ? CombatObservation.ForFlagship(Battle, SkirmishScenario.Blue, 1)
                : null;
            plot.Observation = observation;
        }

        private bool IsObservable(BattleContact contact)
        {
            return skirmish.IsBlueShip(contact.TargetId)
                || (
                    contact.Kind == ContactKind.ShipCollision
                    && skirmish.IsBlueShip(contact.SourceId)
                )
                || (
                    observation.Observer != null
                    && System.Numerics.Vector2.DistanceSquared(
                        observation.Observer.Motion.Position,
                        contact.Position
                    ) <= 144
                );
        }

        private void RegisterContact(BattleContact contact)
        {
            bool isImpact = contact.Kind == ContactKind.ProjectileImpact;
            if (isImpact)
                impactCount++;
            else
                collisionCount++;

            emptyLog.RemoveFromHierarchy();
            var entry = AddElement(contactLog, "range-log-entry");
            float elapsedSeconds =
                (Battle.Tick - 1) * BattleSimulation.StepSeconds + contact.TimeInTick;
            string time = elapsedSeconds.ToString("F2", CultureInfo.InvariantCulture);
            string kind = isImpact ? "Попадание" : "Столкновение";
            AddLabel(entry, "range-log-time", time + " с");
            AddLabel(
                entry,
                "range-log-detail",
                combat ? kind : $"{kind}  {contact.SourceId:D2} → {contact.TargetId:D2}"
            );
            string energy = contact.Energy.ToString("F1", CultureInfo.InvariantCulture);
            AddLabel(entry, "range-muted", "Энергия контакта · " + energy);
            plot.ShowContact(contact);
        }

        private static Label AddMetric(VisualElement parent, string title)
        {
            VisualElement metric = AddElement(parent, "range-metric");
            AddLabel(metric, "range-muted", title);
            return AddLabel(metric, "range-metric-value", "");
        }

        private static VisualElement AddElement(VisualElement parent, string className)
        {
            var element = new VisualElement();
            element.AddToClassList(className);
            parent.Add(element);
            return element;
        }

        private static Label AddLabel(VisualElement parent, string className, string text)
        {
            var label = new Label(text);
            label.AddToClassList(className);
            parent.Add(label);
            return label;
        }
    }
}
