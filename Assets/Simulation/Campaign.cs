using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetProtocol.Simulation
{
    public sealed class CampaignOperation
    {
        internal CampaignOperation(
            string system,
            string name,
            string brief,
            int enemyRounds,
            int formation,
            int reward,
            LandingPlan landing = null,
            string controlTarget = null,
            bool escortConvoy = false,
            bool boardingRescue = false,
            bool jointAssault = false
        )
        {
            System = system;
            Name = name;
            Brief = brief;
            EnemyRounds = enemyRounds;
            Formation = formation;
            Reward = reward;
            Landing = landing;
            ControlTarget = controlTarget;
            EscortConvoy = escortConvoy;
            BoardingRescue = boardingRescue;
            JointAssault = jointAssault;
        }

        internal CampaignOperation WithLanding(string brief, LandingPlan landing, bool captures) =>
            new CampaignOperation(
                System,
                Name,
                brief,
                EnemyRounds,
                Formation,
                Reward,
                landing,
                captures ? System : ControlTarget
            );

        internal CampaignOperation WithJointAssault() =>
            new CampaignOperation(
                System,
                Name,
                "Соединитесь с союзным флотом. Выведите из строя вражеский ретранслятор и разгромите оборону Кассиопеи.",
                EnemyRounds,
                Formation,
                Reward,
                jointAssault: true
            );

        public string System { get; }
        public string Name { get; }
        public string Brief { get; }
        public int Reward { get; }
        public string ControlTarget { get; }
        internal bool EscortConvoy { get; }
        public bool RequiresLandingCarrier =>
            BoardingRescue || Landing?.Fleet == SkirmishScenario.Blue;
        internal bool BoardingRescue { get; }
        internal bool JointAssault { get; }
        internal LandingPlan Landing { get; }
        internal int EnemyRounds { get; }
        internal int Formation { get; }
    }

    [Serializable]
    public sealed class CampaignSave
    {
        public int version = 1;
        public int operation;
        public bool alternativeRescue;
        public bool startedAtAwareness;
        public int credits = 160;
        public int flagship = 118;
        public int escort = 100;
        public string faction = "";
        public string report = "";
        public CampaignReplay lastReplay;
        public CampaignReplay[] archive;
        public FleetShip[] fleet;
        public int fleetFlagship;
        public int nextShipId;
        public string[] modules;
        public FleetAmmo[] ammo;
        public string doctrine;
        public DoctrinePosition[] graphPositions;
        public DoctrineProfile[] reserves;
        public string[] controlledSystems = Array.Empty<string>();
        public int galaxyTurn;
        public int productionCycle;
        public int productionMinutes;
        public ShipyardStockEntry[] yardStock;
        public GalaxySortie galaxySortie;
        public Territory[] territories = Array.Empty<Territory>();
    }

    [Serializable]
    public struct CampaignReplay
    {
        public int version;
        public int operation;
        public int flagship;
        public int escort;
        public int ticks;
        public string doctrine;
        public string module;
        public FleetShip[] ships;
        public int fleetFlagship;
        public string[] reserveDoctrines;
        public DoctrineSwitch[] doctrineOrders;
        public string result;
        public bool rescueRules;
        public bool expandedStory;
        public bool shieldRules;
        public bool radioRules;
        public bool commandEconomy;
        public bool sensorDamageRules;
        public int reinforcementLimit;
        public FleetShip[] reserves;
        public ReinforcementOrder[] reinforcementOrders;
        public bool alternativeRescue;
        public GalaxySortie galaxySortie;

        public CampaignOperation Details =>
            galaxySortie?.ToOperation()
            ?? Campaign.ResolveOperation(operation, alternativeRescue, expandedStory);

        public bool Available =>
            ticks > 0
            && operation >= 0
            && (
                operation < Campaign.Operations.Count
                || galaxySortie != null && operation == Campaign.Operations.Count
            )
            && (
                version == 3
                    ? HasFlagship(ships, fleetFlagship)
                    : (version == 1 || version == 2)
                        && flagship > 0
                        && flagship <= Campaign.FlagshipCapacity
                        && escort >= 0
                        && escort <= Campaign.EscortCapacity
            );

        private static bool HasFlagship(FleetShip[] fleet, int id) =>
            fleet != null && fleet.Any(ship => ship.id == id);

        public SkirmishScenario Open(FlagshipRefit refit, FleetCatalog catalog = null)
        {
            if (!Available)
                return null;
            if (version == 3)
            {
                if (catalog == null || ships.Any(ship => catalog.Find(ship.variant) == null))
                    return null;
                try
                {
                    var battle = new SkirmishScenario(
                        DoctrineProgram.Parse(doctrine),
                        Details,
                        catalog,
                        ships,
                        fleetFlagship,
                        reserveDoctrines,
                        doctrineOrders,
                        rescueRules,
                        shieldRules,
                        radioRules,
                        commandEconomy,
                        sensorDamageRules
                    );

                    if (reinforcementLimit > 0)
                        battle.ConfigureReinforcements(
                            catalog,
                            reinforcementLimit,
                            ships,
                            reserves,
                            shieldRules,
                            reinforcementOrders ?? Array.Empty<ReinforcementOrder>(),
                            sensorDamageRules
                        );
                    return battle;
                }
                catch (FormatException)
                {
                    return null;
                }
            }

            WeaponFit weapon = null;
            if (
                !string.IsNullOrEmpty(module)
                && (refit == null || !refit.TryFit(module, out weapon, out _))
            )
                return null;
            try
            {
                return new SkirmishScenario(
                    DoctrineProgram.Parse(doctrine),
                    weapon,
                    Details,
                    flagship,
                    escort,
                    configureObjectives: version >= 2,
                    rescueRules: rescueRules
                );
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }

    public sealed partial class Campaign
    {
        private const int ArchiveCapacity = 24;
        private const int GardenOperationIndex = 3;
        private const int CruiserCompensation = 60;
        private static readonly CampaignOperation GardenExtraction = new CampaignOperation(
            "B3-01",
            "Спасение в Гардене",
            "Группа спасения вывезла Элизу с крейсера. Прикройте её транспорт до синей варп-зоны.",
            2,
            1,
            200,
            escortConvoy: true
        );
        public const int FlagshipCapacity = 118;
        public const int EscortCapacity = 100;
        public const int FlagshipReplacement = 95;
        public const int EscortReplacement = 60;
        public static IReadOnlyList<string> Factions { get; } =
            Array.AsReadOnly(new[] { "Пираты", "КЖ", "ФЗИ", "Повстанцы" });

        public static IReadOnlyList<CampaignOperation> Operations { get; } =
            Array.AsReadOnly(
                new[]
                {
                    new CampaignOperation(
                        "A3-01",
                        "Наследство",
                        "Получите корабли Марека и проверьте доктрину в учебной операции у Лиора.",
                        1,
                        0,
                        170
                    ),
                    new CampaignOperation(
                        "A3-01",
                        "Освобождение дома",
                        "Марек просит прорвать фланг сил, удерживающих Лиор.",
                        2,
                        0,
                        180
                    ),
                    new CampaignOperation(
                        "A2-01",
                        "Щит окраины",
                        "Защитите Киль-Прайм и орбитальную станцию. Перехватите десант ФЗИ до того, как он захватит оба объекта.",
                        2,
                        1,
                        190,
                        new LandingPlan(
                            4,
                            SkirmishScenario.Amber,
                            new LandingTarget("Киль-Прайм", -25, -12, 15),
                            new LandingTarget("Киль / Орбитальная станция", -28, 15, 6)
                        )
                    ),
                    new CampaignOperation(
                        "B3-01",
                        "Трофейный сигнал",
                        "Отключите корму крейсера ФЗИ. Десантный носитель доставит группу через брешь. Прикройте возвращение аппарата с Элизой.",
                        2,
                        2,
                        200,
                        boardingRescue: true
                    ),
                    new CampaignOperation(
                        "C3-01",
                        "Сомнительный союз",
                        "Сопроводите союзный транспорт до синей варп-зоны у границы повстанцев. Успех фиксируется после выхода транспорта.",
                        2,
                        1,
                        210,
                        escortConvoy: true
                    ),
                    new CampaignOperation(
                        "B2-01",
                        "Ворота",
                        "Отразите контрудар ФЗИ у Форпоста и восстановите силы.",
                        2,
                        2,
                        220
                    ),
                    new CampaignOperation(
                        "C2-01",
                        "Переход",
                        "Откройте маршрут через Корон. Устраните оборону необитаемого Зенита, чтобы взять систему.",
                        2,
                        0,
                        230,
                        controlTarget: "C1-01"
                    ),
                    new CampaignOperation(
                        "D2-01",
                        "Первая богатая земля",
                        "У Террасы Адриана выходит на связь. Выиграйте бой и высадите десант на обе населённые планеты и станцию.",
                        2,
                        1,
                        240,
                        new LandingPlan(
                            2,
                            SkirmishScenario.Blue,
                            new LandingTarget("Терраса-Прайм", 19, -15, 11),
                            new LandingTarget("Терраса III", 21, 14, 7),
                            new LandingTarget("Терраса / Орбитальная станция", 26, 0, 4)
                        ),
                        controlTarget: "D2-01"
                    ),
                    new CampaignOperation(
                        "D1-01",
                        "Неверный приказ",
                        "Прикройте подход к Полюсу. Адриана пытается передать документы.",
                        2,
                        2,
                        250
                    ),
                    new CampaignOperation(
                        "E1-01",
                        "Линия огня",
                        "Сорвите контрнаступление у Лантана. Элиза перехватывает ещё одно сообщение.",
                        2,
                        1,
                        260
                    ),
                    new CampaignOperation(
                        "E2-01",
                        "Большой марш",
                        "Откройте путь через Кассиопею. Командование требует сохранить промышленность.",
                        2,
                        2,
                        270
                    ),
                    new CampaignOperation(
                        "F2-01",
                        "Последняя столица",
                        "Пройдите оборону Аурелии и решите, кому передать доказательства.",
                        2,
                        2,
                        300
                    ),
                }
            );

        private static readonly IReadOnlyDictionary<
            int,
            CampaignOperation
        > ExpandedStoryOperations = new Dictionary<int, CampaignOperation>
        {
            [5] = Operations[5]
                .WithLanding(
                    "Отразите контрудар ФЗИ. Сорвите высадку на Форпост-Прайме и орбитальной станции.",
                    new LandingPlan(
                        4,
                        SkirmishScenario.Amber,
                        new LandingTarget("Форпост-Прайм", -25, -12, 12),
                        new LandingTarget("Форпост / Орбитальная станция", -28, 12, 8)
                    ),
                    captures: false
                ),
            [8] = Operations[8]
                .WithLanding(
                    "Прикройте десант на Полюсе. Адриана пытается выйти на связь во время атаки.",
                    new LandingPlan(
                        2,
                        SkirmishScenario.Blue,
                        true,
                        new LandingTarget("Полярис", 19, -15, 12),
                        new LandingTarget("Полюс III", 21, 14, 11),
                        new LandingTarget("Полюс / Орбитальная станция", 26, 0, 5)
                    ),
                    captures: true
                ),
            [9] = Operations[9]
                .WithLanding(
                    "Сорвите контрнаступление. Защитите населённые объекты Лантана от десанта КЖ.",
                    new LandingPlan(
                        4,
                        SkirmishScenario.Amber,
                        new LandingTarget("Лантан-Прайм", -24, -15, 16),
                        new LandingTarget("Лантан III", -21, 13, 9),
                        new LandingTarget("Лантан / Орбитальная станция", -28, -1, 4)
                    ),
                    captures: false
                ),
            [10] = Operations[10].WithJointAssault(),
            [11] = Operations[11]
                .WithLanding(
                    "Прорвите оборону столицы и прикройте высадку на Аурелии. Адриана передаёт документы по открытому каналу.",
                    new LandingPlan(
                        2,
                        SkirmishScenario.Blue,
                        true,
                        new LandingTarget("Аурелия-Прайм", 19, -16, 12),
                        new LandingTarget("Аурелия III", 22, 14, 9),
                        new LandingTarget("Аурелия / Орбитальная станция", 26, 0, 6)
                    ),
                    captures: true
                ),
        };

        private readonly CampaignSave state;
        private SkirmishScenario active;
        private CampaignReplay activeReplay;

        public Campaign(
            CampaignSave saved = null,
            FleetCatalog catalog = null,
            GalaxyMap galaxy = null
        )
        {
            this.catalog = catalog;
            this.galaxy = galaxy;
            state =
                saved != null
                && saved.version == 1
                && saved.operation >= 0
                && saved.operation <= Operations.Count
                && saved.credits >= 0
                && saved.credits < 1000000
                && saved.flagship >= 0
                && saved.flagship <= FlagshipCapacity
                && saved.escort >= 0
                && saved.escort <= EscortCapacity
                && (
                    saved.faction == ""
                    || (saved.operation == Operations.Count && ContainsFaction(saved.faction))
                )
                    ? Copy(saved)
                    : new CampaignSave();
            if (catalog != null)
            {
                InitializeFleet(saved == null);
                InitializeProduction();
            }
            if (InOfflineGalaxy && state.territories.Length == 0)
                InheritStoryControl();
            if (InOfflineGalaxy && state.galaxySortie != null)
                preparedGalaxyOperation = state.galaxySortie.ToOperation();
            state.archive ??= state.lastReplay.Available
                ? new[] { CopyReplay(state.lastReplay) }
                : Array.Empty<CampaignReplay>();
        }

        public static Campaign StartAtAwareness(FleetCatalog catalog, GalaxyMap galaxy = null)
        {
            var template = new Campaign(catalog: catalog).Snapshot();
            template.operation = Operations.Count;
            template.startedAtAwareness = true;
            return new Campaign(template, catalog, galaxy);
        }

        public bool StartedAtAwareness => state.startedAtAwareness;
        public int OperationIndex => state.operation;
        public CampaignOperation Current =>
            preparedGalaxyOperation
            ?? ResolveOperation(OperationIndex, state.alternativeRescue, expandedStory: true);

        internal static CampaignOperation ResolveOperation(
            int index,
            bool alternativeRescue,
            bool expandedStory
        ) =>
            index < 0 || index >= Operations.Count ? null
            : alternativeRescue && index == GardenOperationIndex ? GardenExtraction
            : expandedStory && ExpandedStoryOperations.TryGetValue(index, out var operation)
                ? operation
            : Operations[index];

        public string Rank =>
            state.faction.Length > 0 ? "Контр-адмирал"
            : OperationIndex >= 6 ? "Капитан I ранга"
            : OperationIndex >= 3 ? "Капитан II ранга"
            : "Капитан III ранга";
        public string Faction => state.faction;
        public string StoryDispatch =>
            state.lastReplay.galaxySortie != null
            || state.lastReplay.operation != OperationIndex - 1
                ? ""
                : state.lastReplay.operation switch
                {
                    0 =>
                        "Марек Восс: «Твой отец верил, что свободный флот может изменить судьбу Лиора. Эти корабли теперь твои».",
                    1 =>
                        "Командование выдало гуманитарный груз ФЗИ за подкуп жителей. В эфире слышны другие позывные, чем у тех, кого называли наёмниками.",
                    2 =>
                        "На сбитых аппаратах видна символика ФЗИ. Командование требует передать записи и прекратить самостоятельную проверку.",
                    3 =>
                        "Элиза говорит, что была заложницей. В архиве крейсера осталась повреждённая запись о задержанном агенте.",
                    4 =>
                        "У повстанцев свои опознавательные знаки и требования к КЖ. Марек объявляет их ложным сопротивлением.",
                    7 => "Адриана Вальтер: «Ты защищал свой мир. Но здесь ты не защищаешь никого».",
                    8 =>
                        "Перехваченные сообщения различают операции ФЗИ и КЖ. Элиза прерывает попытку Адрианы передать документы.",
                    9 =>
                        "Документы показывают, что пиратские победы не снизили бедность Лиора. Элиза передала ложное сообщение вместо вызова Адрианы.",
                    10 =>
                        "Командование требует сохранить верфи и промышленные объекты Кассиопеи. Их доход уже распределён в приказах.",
                    11 =>
                        "Адриана передала архивы ФЗИ, записи о налогах Лиора и приказы пиратов. Марек признал, что война шла за прибыль и власть. Элиза признала связь с пиратами. Независимые капитаны остались с вашим флотом.",
                    _ => "",
                };

        public string LastReport => state.report;
        public CampaignReplay LastReplay => CopyReplay(state.lastReplay);
        public IReadOnlyList<CampaignReplay> Archive => state.archive.Select(CopyReplay).ToArray();
        public int Credits => state.credits;
        public int FlagshipHull => state.flagship;
        public int EscortHull => state.escort;
        public int FlagshipService =>
            FlagshipHull == 0 ? FlagshipReplacement : (FlagshipCapacity - FlagshipHull + 1) / 2;
        public int EscortService =>
            EscortHull == 0 ? EscortReplacement : (EscortCapacity - EscortHull + 1) / 2;
        public bool CanLaunch =>
            catalog != null
                ? LaunchBlocker.Length == 0
                : Current != null
                    && FlagshipHull > 0
                    && active == null
                    && (!Current.RequiresLandingCarrier || EscortHull > 0);

        public bool Controls(string systemId) =>
            InOfflineGalaxy
                ? PersonallyControls(systemId)
                : Array.IndexOf(state.controlledSystems, systemId) >= 0;

        public CampaignSave Snapshot() => Copy(state);

        public bool Service(bool flagship)
        {
            int cost = flagship ? FlagshipService : EscortService;
            if (active != null || cost == 0 || state.credits < cost)
                return false;
            state.credits -= cost;
            if (flagship)
                state.flagship = FlagshipCapacity;
            else
                state.escort = EscortCapacity;
            return true;
        }

        public SkirmishScenario Launch(DoctrineProgram doctrine, WeaponFit weapon)
        {
            if (!CanLaunch)
                throw new InvalidOperationException("Кампания не готова к вылету.");
            activeReplay = new CampaignReplay
            {
                version = 2,
                operation = OperationIndex,
                rescueRules = true,
                expandedStory = true,
                alternativeRescue = state.alternativeRescue,
                flagship = state.flagship,
                escort = state.escort,
                doctrine = (doctrine ?? DoctrineProgram.Assault).Source,
                module = weapon?.ModuleId,
            };
            active = new SkirmishScenario(doctrine, weapon, Current, state.flagship, state.escort);
            return active;
        }

        public void Cancel(SkirmishScenario battle)
        {
            if (battle == active)
                active = null;
        }

        public bool Settle(SkirmishScenario battle)
        {
            if (battle == null || battle != active || !battle.IsComplete)
                return false;

            var operation = Current;
            bool victory = battle.ObjectiveMet;
            RunProduction(5 + battle.Battle.Tick / (BattleSimulation.TicksPerSecond * 60));
            int recoveryMinimum;
            if (activeReplay.version == 3)
                recoveryMinimum = SettleFleet(battle);
            else
            {
                state.flagship = battle.SurvivingHull(SkirmishScenario.BlueFlagshipId);
                state.escort = battle.SurvivingHull(2);
                recoveryMinimum = FlagshipService + EscortService;
            }
            bool cruiserTransferred = battle.CruiserSecured;
            int payout =
                (
                    victory ? operation.Reward
                    : InOfflineGalaxy ? 0
                    : 45
                ) + (cruiserTransferred ? CruiserCompensation : 0);
            state.credits = Math.Min(999999, state.credits + payout);
            int recovery = Math.Max(0, recoveryMinimum - state.credits);
            state.credits += recovery;
            string tactical =
                battle.Outcome == BattleOutcome.BlueVictory ? "тактическая победа"
                : battle.Outcome == BattleOutcome.AmberVictory ? "тактическое поражение"
                : "обе стороны выбыли";
            state.report =
                $"{operation.Name} · {(victory ? "задача выполнена" : "операция сорвана")} · {tactical} · +{payout} кр."
                + (
                    cruiserTransferred
                        ? $" · Крейсер передан командованию (+{CruiserCompensation} кр.)"
                        : ""
                )
                + (operation.BoardingRescue && !victory ? " · Открыта операция спасения" : "")
                + (recovery > 0 ? $" · помощь верфи +{recovery} кр." : "");
            if (InOfflineGalaxy && state.galaxySortie != null)
                state.report += ConcludeGalaxySortie(victory);
            else if (victory)
            {
                if (operation.ControlTarget != null && !Controls(operation.ControlTarget))
                {
                    var controlled = new List<string>(state.controlledSystems)
                    {
                        operation.ControlTarget,
                    };
                    state.controlledSystems = controlled.ToArray();
                }
                state.operation++;
                state.alternativeRescue = false;
            }
            else if (operation.BoardingRescue)
                state.alternativeRescue = true;
            activeReplay.ticks = battle.Battle.Tick;
            activeReplay.result = victory ? "Задача выполнена" : "Операция сорвана";
            if (activeReplay.version == 3)
            {
                activeReplay.doctrineOrders = battle.DoctrineOrders.ToArray();
                activeReplay.reinforcementOrders = battle
                    .ReinforcementLog.Select(order => order.Copy())
                    .ToArray();
            }
            state.lastReplay = activeReplay;
            state.archive = new[] { activeReplay }
                .Concat(state.archive)
                .Take(ArchiveCapacity)
                .ToArray();
            active = null;
            return true;
        }

        public bool DeclareFaction(string faction)
        {
            if (Current != null || state.faction.Length > 0 || !ContainsFaction(faction))
                return false;
            state.faction = faction;
            InheritStoryControl();
            return true;
        }

        private static bool ContainsFaction(string name)
        {
            foreach (string faction in Factions)
                if (faction == name)
                    return true;
            return false;
        }

        private static CampaignSave Copy(CampaignSave saved) =>
            new CampaignSave
            {
                operation = saved.operation,
                alternativeRescue = saved.alternativeRescue,
                startedAtAwareness = saved.startedAtAwareness,
                galaxyTurn = Math.Max(0, saved.galaxyTurn),
                productionCycle = Math.Max(0, saved.productionCycle),
                productionMinutes = Math.Max(0, saved.productionMinutes),
                yardStock = saved.yardStock?.Select(entry => entry?.Copy()).ToArray(),
                galaxySortie = saved.galaxySortie?.Copy(),
                territories = saved.territories?.Select(territory => territory.Copy()).ToArray()
                    ?? Array.Empty<Territory>(),
                credits = saved.credits,
                flagship = saved.flagship,
                escort = saved.escort,
                faction = saved.faction,
                report = saved.report ?? "",
                lastReplay = CopyReplay(saved.lastReplay),
                archive = saved
                    .archive?.Where(replay => replay.Available)
                    .Take(ArchiveCapacity)
                    .Select(CopyReplay)
                    .ToArray(),
                fleet = saved.fleet?.Select(ship => ship.Copy()).ToArray(),
                fleetFlagship = saved.fleetFlagship,
                nextShipId = saved.nextShipId,
                modules = saved.modules == null ? null : (string[])saved.modules.Clone(),
                ammo = saved
                    .ammo?.Select(item => new FleetAmmo { id = item.id, quantity = item.quantity })
                    .ToArray(),
                doctrine = saved.doctrine,
                reserves = saved.reserves?.Select(profile => profile?.Copy()).ToArray(),
                graphPositions = saved
                    .graphPositions?.Select(position => position.Copy())
                    .ToArray(),
                controlledSystems =
                    saved.controlledSystems == null
                        ? Array.Empty<string>()
                        : (string[])saved.controlledSystems.Clone(),
            };

        private static CampaignReplay CopyReplay(CampaignReplay replay)
        {
            replay.galaxySortie = replay.galaxySortie?.Copy();
            replay.reserves = replay.reserves?.Select(ship => ship.Copy()).ToArray();
            replay.reinforcementOrders = replay
                .reinforcementOrders?.Select(order => order.Copy())
                .ToArray();
            replay.ships = replay.ships?.Select(ship => ship.Copy()).ToArray();
            replay.reserveDoctrines =
                replay.reserveDoctrines == null ? null : (string[])replay.reserveDoctrines.Clone();
            replay.doctrineOrders =
                replay.doctrineOrders == null
                    ? null
                    : (DoctrineSwitch[])replay.doctrineOrders.Clone();
            return replay;
        }
    }
}
