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
        private Button restart;
        private Button configure;
        private VisualElement content;
        private BattlePreparation preparation;
        private DoctrineProgram doctrine;
        private WeaponFit weapon;
        private bool preparing;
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
            if (preparing || !Running)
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
                    foreach (DoctrineTrace trace in skirmish.Decisions)
                        RegisterDecision(trace);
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
                if (combat)
                    ShowPreparation();
                else
                    Restart();
            });
            mode.AddToClassList("range-restart");
            actions.Add(mode);
            configure = new Button(ShowPreparation) { text = "Подготовка" };
            configure.AddToClassList("range-restart");
            actions.Add(configure);
            restart = new Button(Restart) { text = "Перезапустить" };
            restart.AddToClassList("range-restart");
            actions.Add(restart);

            content = AddElement(root, "range-content");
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
            AddLabel(report, "range-log-title", "Журнал боя");
            contactLog = new ScrollView();
            contactLog.AddToClassList("range-log");
            report.Add(contactLog);
            emptyLog = AddLabel(contactLog, "range-muted", "Ожидание первого контакта…");

            preparation = new BattlePreparation(plot.Refit, StartBattle);
            root.Add(preparation);
            root.RegisterCallback<GeometryChangedEvent>(evt =>
                root.EnableInClassList("range-compact", evt.newRect.width < 820)
            );
        }

        private void ShowPreparation()
        {
            preparing = true;
            title.text = "Подготовка к операции";
            mode.text = "Полигон P0";
            configure.style.display = DisplayStyle.None;
            restart.style.display = DisplayStyle.None;
            content.style.display = DisplayStyle.None;
            preparation.style.display = DisplayStyle.Flex;
        }

        private void StartBattle(DoctrineProgram program, WeaponFit fit)
        {
            doctrine = program;
            weapon = fit;
            Restart();
        }

        private void Restart()
        {
            preparing = false;
            preparation.style.display = DisplayStyle.None;
            content.style.display = DisplayStyle.Flex;
            restart.style.display = DisplayStyle.Flex;
            if (combat)
                skirmish = new SkirmishScenario(doctrine, weapon);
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
            configure.style.display = combat && !Running ? DisplayStyle.Flex : DisplayStyle.None;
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

            var entry = AddLogEntry();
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

        private void RegisterDecision(DoctrineTrace trace)
        {
            var entry = AddLogEntry();
            string time = (trace.Tick / (double)BattleSimulation.TicksPerSecond).ToString(
                "F2",
                CultureInfo.InvariantCulture
            );
            AddLabel(entry, "range-log-time", time + " с");
            string order = trace.Decision.Order switch
            {
                DoctrineOrder.Advance => "Сближение",
                DoctrineOrder.Engage => "Атака",
                DoctrineOrder.Hold => "Удержание позиции",
                _ => "Отход",
            };
            AddLabel(entry, "range-log-detail", $"{plot.HullName(trace.ShipId)} · {order}");
            AddLabel(entry, "range-muted", "Узел " + trace.Decision.NodeId);
        }

        private VisualElement AddLogEntry()
        {
            emptyLog.RemoveFromHierarchy();
            if (contactLog.contentContainer.childCount >= 100)
                contactLog.contentContainer.RemoveAt(0);
            return AddElement(contactLog, "range-log-entry");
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
