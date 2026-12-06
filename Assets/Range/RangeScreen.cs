using System;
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
        private const string GlobalView = "Всё поле боя";

        private RangeScenario scenario;
        private SkirmishScenario skirmish;
        private CombatObservation observation;
        private Label title;
        private Label ownStatus;
        private Label sensorStatus;
        private Button resetCamera;
        private Label shieldStatus;
        private DropdownField observerPicker;
        private int? requestedObserverId;
        private Label radarLegend;
        private Button home;
        private bool confirmExit;
        private Button mode;
        private CampaignScreen campaign;
        private bool onGalaxy;
        private bool campaignOperation;
        private bool training;
        private bool trainingPaused;
        private int trainingSpeed;
        private VisualElement trainingControls;
        private Button trainingPlay;
        private Button trainingStep;
        private Button trainingRate;
        private string operationName;
        private bool replaying;
        private bool replayPaused;
        private CampaignReplay openReplay;
        private int seekTick = -1;
        private VisualElement replayControls;
        private SliderInt timeline;
        private Button replayPlay;
        private Button restart;
        private Button configure;
        private VisualElement content;
        private BattlePreparation preparation;
        private DoctrineProgram doctrine;
        private WeaponFit weapon;
        private bool preparing;
        private bool combat;
        private BattleSimulation Battle => combat ? skirmish.Battle : scenario.Battle;
        private bool Running => combat ? !skirmish.IsComplete : Battle.Tick < RangeTicks;
        private RangePlot plot;
        private ScrollView contactLog;
        private Label emptyLog;
        private Label elapsed;
        private Label status;
        private Label objectiveStatus;
        private VisualElement commandToolbar;
        private VisualElement reserveToolbar;
        private Label reserveStatus;
        private DropdownField reservePicker;
        private Button reserveRequest;
        private int[] reserveIds = Array.Empty<int>();
        private Label commandPoints;
        private readonly Button[] doctrineSwitch = new Button[Campaign.DoctrineSlots];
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
            ShowGalaxy();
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
            if (preparing || onGalaxy)
                return;
            if (replaying && seekTick >= 0)
            {
                AdvanceReplaySeek();
                return;
            }
            if (!Running || (replaying && replayPaused) || (training && trainingPaused))
            {
                if (plot.AnimatingEffects)
                    plot.MarkDirtyRepaint();
                return;
            }

            accumulator += Time.unscaledDeltaTime * (training ? trainingSpeed : 1);
            const double tickDuration = 1d / BattleSimulation.TicksPerSecond;
            if (training)
                accumulator = Math.Min(accumulator, 8 * tickDuration);
            bool advanced = false;
            while (accumulator >= tickDuration && Running)
            {
                accumulator -= tickDuration;
                AdvanceTick();
                advanced = true;
            }

            if (advanced)
            {
                if (campaignOperation && !Running && campaign.Data.Settle(skirmish))
                    campaign.Save();
                Refresh();
            }
        }

        private void AdvanceTick()
        {
            if (combat)
            {
                var previous = observation;
                skirmish.Step();
                UpdateObservation();
                RegisterSensorEvents(previous);
                foreach (int id in skirmish.ReinforcementsArriving)
                    RegisterEvent(
                        $"Волна {skirmish.ReinforcementWave} · {skirmish.ReinforcementName(id)} прибыл"
                    );
                foreach (DoctrineTrace trace in skirmish.Decisions)
                    if (
                        (
                            !observation.IsSpectating
                            || observation.Observer?.Fleet == SkirmishScenario.Blue
                        ) && observation.OwnShips.Any(ship => ship.Id == trace.ShipId)
                    )
                        RegisterDecision(trace);
            }
            else
                scenario.Step();

            foreach (BattleContact contact in Battle.Contacts)
                if (!combat || IsObservable(contact))
                    RegisterContact(contact);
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
            home = new Button(ReturnToGalaxy);
            home.AddToClassList("range-restart");
            actions.Add(home);
            mode = new Button(() =>
            {
                if (onGalaxy)
                {
                    training = campaign.Data.CanTrain;
                    combat = training;
                    Restart();
                    return;
                }
                if (training)
                {
                    training = false;
                    combat = false;
                    Restart();
                    return;
                }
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
            radarLegend = AddLabel(legend, "range-radar", "◇  Радар");
            objectiveStatus = AddLabel(field, "range-objective", "");
            commandToolbar = AddElement(field, "range-command-controls");
            commandPoints = AddLabel(commandToolbar, "range-muted", "");
            for (int i = 0; i < doctrineSwitch.Length; i++)
            {
                int slot = i;
                var button = new Button(() =>
                {
                    if (skirmish.SwitchDoctrine(slot))
                    {
                        RegisterEvent("Смена доктрины · " + DoctrineWorkshop.SlotNames[slot]);
                        Refresh();
                    }
                })
                {
                    text = DoctrineWorkshop.SlotNames[slot],
                };
                button.AddToClassList("range-restart");
                doctrineSwitch[slot] = button;
                commandToolbar.Add(button);
            }
            reserveToolbar = AddElement(field, "range-command-controls");
            reserveStatus = AddLabel(reserveToolbar, "range-muted", "");
            reservePicker = new DropdownField { tooltip = "Корабль резерва" };
            reserveToolbar.Add(reservePicker);
            reserveRequest = FleetWorkshop.ActionButton(
                reserveToolbar,
                "Подкрепление",
                RequestReserve
            );
            plot = new RangePlot();
            plot.AddToClassList("range-plot");
            field.Add(plot);
            var footer = AddElement(field, "range-field-footer");
            status = AddLabel(footer, "range-status", "");
            resetCamera = FleetWorkshop.ActionButton(footer, "Сброс камеры", () =>
                plot.CentreCamera()
            );
            AddLabel(footer, "range-muted", "30 тиков/с");

            var report = AddElement(content, "range-report");
            AddLabel(report, "range-section-title", "Телеметрия");
            elapsed = AddMetric(report, "Время прогона");
            impacts = AddMetric(report, "Попадания");
            collisions = AddMetric(report, "Столкновения");
            observerPicker = new DropdownField { tooltip = "Корабль наблюдения" };
            observerPicker.AddToClassList("range-observer");
            observerPicker.RegisterValueChangedCallback(_ =>
            {
                int index = observerPicker.index;
                if (!combat || index < 0)
                    return;
                if (observation.IsSpectating)
                {
                    requestedObserverId =
                        index == 0 ? (int?)null : observation.AvailableObservers[index - 1].Id;
                    ResetPerspectiveHistory();
                }
                else
                    requestedObserverId = observation.AvailableObservers[index].Id;
                UpdateObservation();
                Refresh();
            });
            report.Add(observerPicker);
            sensorStatus = AddLabel(report, "range-muted", "");
            sensorStatus.AddToClassList("range-sensor-status");
            shieldStatus = AddLabel(report, "range-muted", "");
            ownStatus = AddLabel(report, "range-muted", "");
            AddLabel(report, "range-log-title", "Журнал боя");
            contactLog = new ScrollView();
            contactLog.AddToClassList("range-log");
            report.Add(contactLog);
            emptyLog = AddLabel(contactLog, "range-muted", "Ожидание первого контакта…");

            replayControls = AddElement(root, "campaign-replay");
            replayPlay = new Button(() =>
            {
                if (!Running)
                    RequestSeek(0);
                replayPaused = !replayPaused;
                Refresh();
            });
            replayPlay.AddToClassList("range-restart");
            replayControls.Add(replayPlay);
            timeline = new SliderInt();
            timeline.AddToClassList("campaign-timeline");
            timeline.RegisterValueChangedCallback(evt => RequestSeek(evt.newValue));
            replayControls.Add(timeline);

            trainingControls = AddElement(root, "campaign-replay");
            trainingPlay = FleetWorkshop.ActionButton(trainingControls, "Старт", () =>
            {
                trainingPaused = !trainingPaused;
                Refresh();
            });
            trainingStep = FleetWorkshop.ActionButton(trainingControls, "Один тик", () =>
            {
                AdvanceTick();
                Refresh();
            });
            trainingRate = FleetWorkshop.ActionButton(trainingControls, "Скорость ×1", () =>
            {
                trainingSpeed = trainingSpeed == 4 ? 1 : trainingSpeed * 2;
                Refresh();
            });

            preparation = new BattlePreparation(plot.Refit, StartBattle, () =>
            {
                ShowGalaxy();
                campaign.OpenDoctrine();
            });
            root.Add(preparation);
            campaign = new CampaignScreen(
                () =>
                {
                    campaignOperation = true;
                    operationName = campaign.Data.Current.Name;
                    combat = true;
                    ShowPreparation();
                },
                ShowReplay
            );
            root.Add(campaign);
            root.RegisterCallback<GeometryChangedEvent>(evt =>
                root.EnableInClassList("range-compact", evt.newRect.width < 820)
            );
        }

        private void ReturnToGalaxy()
        {
            if (campaignOperation && !preparing && Running && !confirmExit)
            {
                confirmExit = true;
                home.text = "Прервать вылет?";
                return;
            }
            if (campaignOperation && !preparing && Running)
                campaign.Data.Cancel(skirmish);
            ShowGalaxy();
        }

        private void ShowGalaxy()
        {
            onGalaxy = true;
            confirmExit = false;
            replaying = false;
            openReplay = default;
            training = false;
            trainingControls.style.display = DisplayStyle.None;
            seekTick = -1;
            replayControls.style.display = DisplayStyle.None;
            preparing = false;
            campaignOperation = false;
            title.text = "Кампания";
            home.style.display = DisplayStyle.None;
            configure.style.display = DisplayStyle.None;
            restart.style.display = DisplayStyle.None;
            content.style.display = DisplayStyle.None;
            preparation.style.display = DisplayStyle.None;
            mode.style.display = DisplayStyle.Flex;
            mode.text = "Полигон";
            campaign.style.display = DisplayStyle.Flex;
            campaign.Open();
        }

        private void ShowReplay(CampaignReplay replay)
        {
            var simulation = replay.Open(plot.Refit, campaign.Catalog);
            if (simulation == null)
                return;

            openReplay = replay;
            onGalaxy = false;
            preparing = false;
            campaignOperation = false;
            replaying = true;
            replayPaused = true;
            combat = true;
            requestedObserverId = null;
            seekTick = -1;
            accumulator = 0;
            skirmish = simulation;
            title.text = "Повтор · " + replay.Details.Name;
            campaign.style.display = DisplayStyle.None;
            preparation.style.display = DisplayStyle.None;
            mode.style.display = DisplayStyle.None;
            restart.style.display = DisplayStyle.None;
            content.style.display = DisplayStyle.Flex;
            home.style.display = DisplayStyle.Flex;
            home.text = "Карта";
            replayControls.style.display = DisplayStyle.Flex;
            timeline.highValue = replay.ticks;
            ResetPerspectiveHistory();
            plot.Reset(Battle, combat ? skirmish.Roster : null);
            UpdateObservation();
            Refresh();
        }

        private void RequestSeek(int tick)
        {
            replayPaused = true;
            seekTick = tick;
            accumulator = 0;
            ResetPerspectiveHistory();
            if (tick >= Battle.Tick)
                return;
            skirmish = openReplay.Open(plot.Refit, campaign.Catalog);
            plot.Reset(Battle, combat ? skirmish.Roster : null, resetCamera: false);
        }

        private void AdvanceReplaySeek()
        {
            const int tickBudget = 240;
            for (int step = 0; step < tickBudget && Battle.Tick < seekTick && Running; step++)
                skirmish.Step();
            UpdateObservation();
            if (Battle.Tick >= seekTick || !Running)
                seekTick = -1;
            Refresh();
        }

        private void ShowPreparation()
        {
            onGalaxy = false;
            preparing = true;
            preparation.SetCampaign(campaignOperation ? campaign.Data : null);
            campaign.style.display = DisplayStyle.None;
            home.SetEnabled(true);
            home.style.display = DisplayStyle.Flex;
            home.text = "Карта";
            mode.style.display = campaignOperation ? DisplayStyle.None : DisplayStyle.Flex;
            title.text = campaignOperation ? operationName : "Подготовка к операции";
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
            onGalaxy = false;
            preparing = false;
            campaign.style.display = DisplayStyle.None;
            preparation.style.display = DisplayStyle.None;
            content.style.display = DisplayStyle.Flex;
            home.style.display = DisplayStyle.Flex;
            home.text = "Карта";
            mode.style.display = campaignOperation ? DisplayStyle.None : DisplayStyle.Flex;
            restart.style.display = campaignOperation ? DisplayStyle.None : DisplayStyle.Flex;
            if (combat)
                skirmish =
                    campaignOperation ? campaign.Data.LaunchFleet()
                    : training ? campaign.Data.OpenTraining()
                    : new SkirmishScenario(doctrine, weapon);
            else
                scenario = new RangeScenario();
            title.text =
                campaignOperation ? operationName
                : training ? "Полигон флота"
                : combat ? "Тактический бой"
                : "Испытательный полигон";
            mode.text =
                training ? "Диагностика P0"
                : combat ? "Полигон P0"
                : "Бой P1";
            trainingSpeed = 1;
            trainingPaused = true;
            trainingControls.style.display = training ? DisplayStyle.Flex : DisplayStyle.None;
            requestedObserverId = combat ? skirmish.FlagshipId : (int?)null;
            accumulator = 0;
            impactCount = 0;
            collisionCount = 0;
            contactLog.Clear();
            contactLog.Add(emptyLog);
            plot.Reset(Battle, combat ? skirmish.Roster : null);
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
            bool showLanding = combat && skirmish.LandingSites.Count > 0;
            ConvoyStatus convoy = combat ? skirmish.Convoy : ConvoyStatus.None;
            RescueStatus rescue = combat ? skirmish.Rescue : RescueStatus.None;
            objectiveStatus.style.display =
                showLanding
                || convoy != ConvoyStatus.None
                || rescue != RescueStatus.None
                || (combat && skirmish.HasRelayObjective)
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            if (rescue != RescueStatus.None)
            {
                objectiveStatus.text = rescue switch
                {
                    RescueStatus.Breach => "Спасение Элизы · выведите из строя корму крейсера",
                    RescueStatus.Approach => "Десантный аппарат идёт на стыковку",
                    RescueStatus.Boarding => "Абордаж · бой внутри крейсера",
                    RescueStatus.Extraction => "Элиза на борту аппарата · прикройте эвакуацию",
                    RescueStatus.Rescued => "Элиза эвакуирована · задача выполнена",
                    _ => "Спасение сорвано",
                };
            }
            else if (convoy != ConvoyStatus.None)
            {
                objectiveStatus.text = convoy switch
                {
                    ConvoyStatus.Charging => "Конвой · набор заряда в варп-зоне",
                    ConvoyStatus.Escaped => "Конвой эвакуирован · задача выполнена",
                    ConvoyStatus.Destroyed => "Конвой уничтожен · задача сорвана",
                    ConvoyStatus.Disabled => "Конвой обездвижен · задача сорвана",
                    _ => "Конвой движется к синей варп-зоне",
                };
            }
            else if (showLanding)
            {
                int captured = skirmish.LandingSites.Count(site => site.Captured);
                string task = skirmish.IsDefendingLanding ? "Оборона объектов" : "Высадка";
                objectiveStatus.text = skirmish.IsComplete
                    ? skirmish.ObjectiveMet
                        ? "Стратегическая цель выполнена"
                        : "Стратегическая цель сорвана"
                    : $"{task} · Захвачено {captured}/{skirmish.LandingSites.Count}";
            }
            if (combat && skirmish.HasRelayObjective)
                objectiveStatus.text = skirmish.RelayDisabled
                    ? "Ретранслятор Кассиопеи выведен из строя"
                    : "Кассиопея · подавите ретранслятор и оборону";
            bool showCommand = combat && skirmish.HasDoctrineControl;
            commandToolbar.style.display = showCommand ? DisplayStyle.Flex : DisplayStyle.None;
            if (showCommand)
            {
                commandPoints.text = $"CP {skirmish.CommandPoints}";
                for (int i = 0; i < doctrineSwitch.Length; i++)
                {
                    doctrineSwitch[i]
                        .EnableInClassList("range-doctrine-active", i == skirmish.ActiveDoctrine);
                    doctrineSwitch[i].SetEnabled(!replaying && skirmish.CanSwitchDoctrine(i));
                }
            }
            RefreshReserves();
            ownStatus.style.display = combat ? DisplayStyle.Flex : DisplayStyle.None;
            radarLegend.style.display =
                combat && !observation.IsGlobal ? DisplayStyle.Flex : DisplayStyle.None;
            observerPicker.style.display = combat ? DisplayStyle.Flex : DisplayStyle.None;
            sensorStatus.style.display = combat ? DisplayStyle.Flex : DisplayStyle.None;
            resetCamera.style.display = combat ? DisplayStyle.Flex : DisplayStyle.None;
            var shield = combat ? observation.Observer?.Shield : null;
            shieldStatus.style.display = shield == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (shield != null)
                shieldStatus.text = shield.Destroyed
                    ? "Генератор щита уничтожен"
                    : $"Щит · {shield.Charge * 100 / shield.Capacity:F0}%";
            if (combat)
            {
                var choices = observation
                    .AvailableObservers.Select(ship => plot.HullName(ship.Id))
                    .ToList();
                if (observation.IsSpectating)
                    choices.Insert(0, GlobalView);
                if (!observerPicker.choices.SequenceEqual(choices))
                    observerPicker.choices = choices;
                var observer = observation.Observer;
                observerPicker.SetEnabled(choices.Count > 1);
                observerPicker.SetValueWithoutNotify(
                    observation.IsGlobal ? GlobalView
                    : observer == null ? "Нет связи"
                    : plot.HullName(observer.Id)
                );
                sensorStatus.text =
                    observation.IsGlobal ? "Наблюдатель · всё поле боя"
                    : observer == null ? "Флагман покинул бой. Телеметрия прервана."
                    : observer.AntennaDestroyed ? "Антенна уничтожена · обзор с борта"
                    : observer.RadarDestroyed
                        ? $"Радар уничтожен · Радиосекторы · {observation.Radio.Count}"
                    : $"Радар · {observation.Radar.Count} · Радиосекторы · {observation.Radio.Count}";
                ownStatus.text = observation.IsGlobal
                    ? ""
                    : string.Join(
                        "\n",
                        observation
                            .OwnShips.Where(ship => !ship.IsLandingCraft)
                            .Select(ship =>
                                $"{plot.HullName(ship.Id)}  Остов {ship.Systems.Hull:F0} · Энергия {ship.Systems.Energy:F1} · БК {ship.Systems.Rounds}"
                            )
                    );
                int opticalAllies = observation.OpticalAllies.Count(ship => ship.Id.HasValue);
                if (opticalAllies > 0)
                    sensorStatus.text += $" · Визуально своих: {opticalAllies}";
            }
            if (campaignOperation && !preparing && !confirmExit)
                home.text = Running ? "Прервать вылет" : "Итоги операции";
            else if (campaignOperation && !Running)
                home.text = "Итоги операции";
            configure.style.display =
                combat && !campaignOperation && !training && !replaying && !Running
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            if (replaying)
            {
                timeline.SetValueWithoutNotify(Battle.Tick);
                replayPlay.text = replayPaused || !Running ? "Смотреть" : "Пауза";
            }
            if (training)
            {
                trainingPlay.text = trainingPaused ? "Старт" : "Пауза";
                trainingPlay.SetEnabled(Running);
                trainingStep.SetEnabled(Running && trainingPaused);
                trainingRate.text = $"Скорость ×{trainingSpeed}";
            }
            plot.MarkDirtyRepaint();
        }

        private void RefreshReserves()
        {
            bool available = campaignOperation && skirmish.CanRequestReinforcements;
            var ids = available ? skirmish.ReinforcementCandidates.ToArray() : Array.Empty<int>();
            reserveToolbar.style.display =
                available && (ids.Length > 0 || skirmish.ReservedCapacity > 0)
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            if (!reserveIds.SequenceEqual(ids))
            {
                reserveIds = ids;
                reservePicker.choices = ids.Select(id =>
                        $"{skirmish.ReinforcementName(id)} #{id:0000}"
                    )
                    .ToList();
                if (ids.Length > 0)
                    reservePicker.index = 0;
            }
            if (available)
                reserveStatus.text =
                    $"Волна {skirmish.ReinforcementWave} · Резерв {skirmish.ReservedCapacity}";
            reservePicker.SetEnabled(available && ids.Length > 0);
            reserveRequest.SetEnabled(available && ids.Length > 0);
        }

        private void RequestReserve()
        {
            int index = reservePicker.index;
            if (index < 0 || index >= reserveIds.Length)
                return;
            int id = reserveIds[index];
            var result = skirmish.RequestReinforcements(id);
            if (result == ReinforcementResult.Accepted)
                RegisterEvent(
                    $"{skirmish.ReinforcementName(id)} зарегистрирован · волна {skirmish.ScheduledReinforcementWave(id)}"
                );
            else if (result == ReinforcementResult.CapacityExceeded)
                RegisterEvent("Подкрепление · не хватает командной вместимости");
            else
                RegisterEvent("Подкрепление недоступно");
            Refresh();
        }

        private void UpdateObservation()
        {
            if (combat && skirmish.FlagshipDestroyed && observation?.IsSpectating != true)
                requestedObserverId = null;
            observation =
                replaying ? skirmish.ObserveReplay(requestedObserverId)
                : combat ? skirmish.Observe(requestedObserverId)
                : null;
            requestedObserverId = observation?.Observer?.Id;
            var previousView = plot.Observation;
            if (
                previousView != null
                && observation != null
                && (
                    previousView.IsGlobal != observation.IsGlobal
                    || previousView.Observer?.Id != observation.Observer?.Id
                )
            )
                plot.CentreCamera(observation.Observer?.Motion.Position ?? default);
            plot.Observation = observation;
            plot.LandingSites = combat ? skirmish.LandingSites : System.Array.Empty<LandingSite>();
            plot.DefendingSites = combat && skirmish.IsDefendingLanding;
        }

        private void RegisterSensorEvents(CombatObservation previous)
        {
            if (skirmish.SurrenderedFleet.HasValue)
                RegisterEvent(
                    skirmish.SurrenderedFleet == SkirmishScenario.Blue
                        ? "Синий флот капитулировал"
                        : "Янтарный флот капитулировал"
                );
            if (observation.IsSpectating && !previous.IsSpectating)
                RegisterEvent("Флагман уничтожен. Доступен обзор всего поля боя.");
            else if (observation.IsGlobal && !previous.IsGlobal)
            {
                ResetPerspectiveHistory();
                RegisterEvent("Корабль выбыл. Обзор всего поля боя.");
            }
            else if (
                !observation.IsSpectating
                && previous.Observer != null
                && observation.Observer?.Id != previous.Observer.Id
            )
                RegisterEvent(
                    observation.Observer == null
                        ? "Флагман покинул бой. Телеметрия прервана."
                        : "Связь потеряна. Наблюдение с флагмана."
                );

            foreach (ObservedDestruction destruction in observation.Destructions)
            {
                RegisterEvent($"{plot.HullName(destruction.ShipId)} · уничтожен");
                plot.ShowExit(destruction.Position, destroyed: true);
            }

            foreach (ObservedWarp warp in observation.Warp)
            {
                if (!warp.Departed)
                    continue;
                string name = warp.ShipId.HasValue ? plot.HullName(warp.ShipId.Value) : "Контакт";
                RegisterEvent($"{name} · ушёл в варп");
                plot.ShowExit(warp.Position, destroyed: false);
            }
        }

        private void ResetPerspectiveHistory()
        {
            contactLog.Clear();
            contactLog.Add(emptyLog);
            impactCount = 0;
            collisionCount = 0;
            plot.ClearEffects();
        }

        private void RegisterEvent(string detail)
        {
            var entry = AddLogEntry();
            string time = (Battle.Tick * BattleSimulation.StepSeconds).ToString(
                "F2",
                CultureInfo.InvariantCulture
            );
            AddLabel(entry, "range-log-time", time + " с");
            AddLabel(entry, "range-log-detail", detail);
            contactLog.ScrollTo(entry);
        }

        private bool IsObservable(BattleContact contact)
        {
            return observation.IsGlobal
                || CanIdentify(contact.TargetId)
                || (contact.Kind == ContactKind.ShipCollision && CanIdentify(contact.SourceId))
                || (
                    observation.Observer != null
                    && System.Numerics.Vector2.DistanceSquared(
                        observation.Observer.Motion.Position,
                        contact.Position
                    ) <= 144
                );
        }

        private bool CanIdentify(int id) =>
            observation.IsGlobal
            || observation.OwnShips.Any(ship => ship.Id == id)
            || observation.Enemies.Any(ship => ship.Id == id)
            || observation.Destructions.Any(ship => ship.ShipId == id);

        private void RegisterContact(BattleContact contact)
        {
            bool isImpact = contact.Kind == ContactKind.ProjectileImpact;
            if (isImpact)
                impactCount++;
            else if (contact.Kind == ContactKind.ShipCollision)
                collisionCount++;

            var entry = AddLogEntry();
            float elapsedSeconds =
                (Battle.Tick - 1) * BattleSimulation.StepSeconds + contact.TimeInTick;
            string time = elapsedSeconds.ToString("F2", CultureInfo.InvariantCulture);
            string kind = contact.Kind switch
            {
                ContactKind.ProjectileImpact => "Попадание",
                ContactKind.ShieldImpact => "Щит поглотил энергию",
                _ => "Столкновение",
            };
            AddLabel(entry, "range-log-time", time + " с");
            AddLabel(
                entry,
                "range-log-detail",
                combat
                    ? CanIdentify(contact.TargetId)
                        ? $"{kind} · {plot.HullName(contact.TargetId)}"
                        : kind
                    : $"{kind}  {contact.SourceId:D2} → {contact.TargetId:D2}"
            );
            string energy = contact.Energy.ToString("F1", CultureInfo.InvariantCulture);
            AddLabel(entry, "range-muted", "Энергия контакта · " + energy);
            plot.ShowContact(contact);
            contactLog.ScrollTo(entry);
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
                DoctrineOrder.RequestReinforcement => "Запрос резерва",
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
