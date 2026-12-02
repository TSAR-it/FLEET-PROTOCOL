using System.Globalization;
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
            if (scenario.Battle.Tick >= RangeTicks)
                return;

            accumulator += Time.unscaledDeltaTime;
            const double tickDuration = 1d / BattleSimulation.TicksPerSecond;
            bool advanced = false;
            while (accumulator >= tickDuration && scenario.Battle.Tick < RangeTicks)
            {
                accumulator -= tickDuration;
                scenario.Step();
                foreach (BattleContact contact in scenario.Battle.Contacts)
                    RegisterContact(contact);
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
            AddLabel(titles, "range-title", "Испытательный полигон");
            var restart = new Button(Restart) { text = "Перезапустить" };
            restart.AddToClassList("range-restart");
            header.Add(restart);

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
            scenario = new RangeScenario();
            accumulator = 0;
            impactCount = 0;
            collisionCount = 0;
            contactLog.Clear();
            contactLog.Add(emptyLog);
            plot.Reset(scenario.Battle);
            Refresh();
        }

        private void Refresh()
        {
            int tick = scenario.Battle.Tick;
            elapsed.text =
                (tick / (double)BattleSimulation.TicksPerSecond).ToString(
                    "F2",
                    CultureInfo.InvariantCulture
                ) + " с";
            impacts.text = impactCount.ToString(CultureInfo.InvariantCulture);
            collisions.text = collisionCount.ToString(CultureInfo.InvariantCulture);
            status.text = tick < RangeTicks ? "Прогон идёт" : "Прогон завершён";
            plot.MarkDirtyRepaint();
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
                (scenario.Battle.Tick - 1) * BattleSimulation.StepSeconds + contact.TimeInTick;
            string time = elapsedSeconds.ToString("F2", CultureInfo.InvariantCulture);
            string kind = isImpact ? "Попадание" : "Столкновение";
            AddLabel(entry, "range-log-time", time + " с");
            AddLabel(
                entry,
                "range-log-detail",
                $"{kind}  {contact.SourceId:D2} → {contact.TargetId:D2}"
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
