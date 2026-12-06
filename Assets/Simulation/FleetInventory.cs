using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetProtocol.Simulation
{
    [Serializable]
    public sealed class FleetCatalog
    {
        public FleetHull[] variants = Array.Empty<FleetHull>();
        public ShipyardDefinition yard;

        public FleetHull Find(string id) => Array.Find(variants, hull => hull.id == id);
    }

    [Serializable]
    public sealed class FleetHull
    {
        public string id;
        public string model;
        public string name;
        public string shipClass;
        public string role;
        public int requiredRank;
        public int capacity;
        public int price;
        public int productionCost;
        public bool sold;
        public bool landing;
        public int hull;
        public int armor;
        public int rounds;
        public float mass;
        public float radius;
        public int armorZone;
        public int supplyPrice;
        public FleetShield shield;
        public FleetSensor antenna;
        public FleetSensor radar;
        public FlagshipRefit refit;
    }

    [Serializable]
    public sealed class FleetShield
    {
        public int zone;
        public float radius;
        public float capacity;
        public float recharge;
        public float power;
        public int overheat;
        public int price;

        public bool Available => radius > 1 && capacity > 0;
    }

    [Serializable]
    public sealed class FleetSensor
    {
        public string id;
        public int zone;
        public int price;
        public bool Available => !string.IsNullOrEmpty(id);
    }

    public enum DeploymentLane
    {
        Default,
        Left,
        Centre,
        Right,
    }

    [Serializable]
    public sealed class FleetShip
    {
        public int id;
        public string variant;
        public int hull;
        public int[] armor;
        public int rounds;
        public string weapon;
        public bool destroyedWeapon;
        public bool destroyedShield;
        public bool destroyedAntenna;
        public bool destroyedRadar;
        public bool deployed;
        public bool legacyLanding;
        public DeploymentLane lane;

        internal FleetShip Copy() =>
            new FleetShip
            {
                id = id,
                variant = variant,
                hull = hull,
                armor = armor == null ? null : (int[])armor.Clone(),
                rounds = rounds,
                weapon = weapon,
                destroyedWeapon = destroyedWeapon,
                destroyedShield = destroyedShield,
                destroyedAntenna = destroyedAntenna,
                destroyedRadar = destroyedRadar,
                deployed = deployed,
                lane = lane,
                legacyLanding = legacyLanding,
            };

        internal static FleetShip Commission(
            FleetHull hull,
            int id,
            bool deployed,
            int condition
        ) =>
            new FleetShip
            {
                id = id,
                variant = hull.id,
                hull = condition,
                armor = Enumerable.Repeat(hull.armor, 6).ToArray(),
                rounds = hull.rounds,
                weapon = hull.refit.defaultModuleId,
                deployed = deployed,
            };
    }

    public sealed partial class Campaign
    {
        private const int InventoryStart = 1000;
        private const string Photon = "K-K04-02-01";
        private const string Selena = "K-K14-02-01";
        private const string GiftedFrigate = "P-F06-02-02";
        private readonly FleetCatalog catalog;

        public IReadOnlyList<FleetShip> Fleet => state.fleet.Select(ship => ship.Copy()).ToArray();
        public int Flagship => state.fleetFlagship;
        public string Doctrine =>
            string.IsNullOrWhiteSpace(state.doctrine)
                ? DoctrineProgram.AssaultText
                : state.doctrine;
        public const int DoctrineSlots = 3;

        public string DoctrineAt(int slot)
        {
            if (slot == 0)
                return Doctrine;
            if (slot < 0 || slot >= DoctrineSlots)
                throw new ArgumentOutOfRangeException(nameof(slot));

            var stored = GetReserve(slot - 1)?.source;
            if (!string.IsNullOrWhiteSpace(stored))
                return stored;
            return slot == 1 ? DoctrineProgram.StandoffText : "entry retreat\nretreat: withdraw";
        }

        private DoctrineProfile GetReserve(int index) =>
            state.reserves != null && state.reserves.Length > index ? state.reserves[index] : null;

        public IReadOnlyList<FleetHull> ShipyardStock =>
            catalog.variants.Where(hull => hull.sold).ToArray();
        public int CareerRank =>
            state.faction.Length > 0 ? 3
            : OperationIndex >= 6 ? 2
            : OperationIndex >= 3 ? 1
            : 0;
        public int CommandLimit =>
            CareerRank == 3 ? 100
            : CareerRank == 2 ? 60
            : CareerRank == 1 ? 25
            : 10;
        public int CommandUsed =>
            state
                .fleet.Where(ship => ship.deployed)
                .Sum(ship => catalog.Find(ship.variant).capacity);
        public string LaunchBlocker
        {
            get
            {
                if (Current == null)
                    return InOfflineGalaxy
                        ? "Выберите операцию на карте."
                        : "Сюжетные операции завершены.";
                if (active != null)
                    return "Вылет уже начался.";
                if (!state.fleet.Any(ship => ship.id == Flagship && ship.deployed))
                    return "Назначьте флагман во вкладке «Флот».";
                if (state.fleet.Any(ship => ship.deployed && ship.destroyedWeapon))
                    return "Восстановите вооружение всех кораблей вылета.";
                if (state.fleet.Any(ship => ship.deployed && ship.destroyedShield))
                    return "Замените уничтоженные генераторы щитов в составе вылета.";
                if (
                    Current.RequiresLandingCarrier
                    && !state.fleet.Any(ship => ship.deployed && IsCarrier(ship))
                )
                    return "Включите во флот десантный носитель.";
                return "";
            }
        }

        public FleetHull Model(string id) => catalog.Find(id);

        public int Modules(string id) => state.modules.Count(module => module == id);

        public bool Available(FleetHull hull) => hull.requiredRank <= CareerRank;

        public string BuyShip(string variantId)
        {
            var hull = Model(variantId);
            if (active != null || hull == null || !hull.sold)
                return "Корпус недоступен в этой верфи.";
            if (!Available(hull))
                return "Для заказа нужно повысить звание.";
            if (ShipStock(hull) <= 0)
                return "Партия корпусов распродана.";
            int price = ShipPrice(hull);
            if (Credits < price)
                return "Недостаточно кредитов.";
            if (state.nextShipId == int.MaxValue)
                return "Реестр кораблей заполнен.";

            var ship = FleetShip.Commission(hull, state.nextShipId++, false, hull.hull);
            state.fleet = state.fleet.Append(ship).ToArray();
            state.credits -= price;
            CompletePurchase(hull.id);
            return "";
        }

        public string SetDeployed(int id, bool deployed)
        {
            var ship = Owned(id);
            if (ship == null)
                return "Корабль недоступен.";
            if (deployed == ship.deployed)
                return "";
            if (deployed && CommandUsed + Model(ship.variant).capacity > CommandLimit)
                return "Превышена командная вместимость.";

            ship.deployed = deployed;
            if (deployed && state.fleetFlagship == 0)
                state.fleetFlagship = id;
            else if (!deployed && state.fleetFlagship == id)
                state.fleetFlagship = state.fleet.FirstOrDefault(other => other.deployed)?.id ?? 0;
            return "";
        }

        public string SetFlagship(int id)
        {
            var ship = Owned(id);
            if (ship == null || !ship.deployed)
                return "Включите корабль в состав вылета.";
            state.fleetFlagship = id;
            return "";
        }

        public string SetLane(int id, DeploymentLane lane)
        {
            var ship = Owned(id);
            if (ship == null || lane < DeploymentLane.Default || lane > DeploymentLane.Right)
                return "Позиция недоступна.";
            ship.lane = lane;
            return "";
        }

        public int RepairPrice(FleetShip ship)
        {
            var model = Model(ship.variant);
            int armor = 6 * model.armor - ship.armor.Sum();
            return (model.hull - ship.hull + 1) / 2 + (armor + 7) / 8;
        }

        public string RepairShip(int id)
        {
            var ship = Owned(id);
            if (ship == null)
                return "Корабль недоступен.";
            int price = RepairPrice(ship);
            if (Credits < price)
                return "Недостаточно кредитов на ремонт.";
            state.credits -= price;
            var model = Model(ship.variant);
            ship.hull = model.hull;
            Array.Fill(ship.armor, model.armor);
            return "";
        }

        public string Resupply(int id)
        {
            var ship = Owned(id);
            if (ship == null)
                return "Корабль недоступен.";
            var model = Model(ship.variant);
            if (ship.rounds == model.rounds)
                return "";
            if (Credits < model.supplyPrice)
                return "Недостаточно кредитов на боезапас.";
            state.credits -= model.supplyPrice;
            ship.rounds = model.rounds;
            return "";
        }

        public string ReplaceSensor(int id, bool antenna)
        {
            var ship = Owned(id);
            if (ship == null || !(antenna ? ship.destroyedAntenna : ship.destroyedRadar))
                return "Модуль не требует замены.";
            var hull = Model(ship.variant);
            var part = antenna ? hull.antenna : hull.radar;
            if (part?.Available != true || Credits < part.price)
                return "Замена недоступна на верфи.";
            state.credits -= part.price;
            if (antenna)
                ship.destroyedAntenna = false;
            else
                ship.destroyedRadar = false;
            return "";
        }

        public string ReplaceShield(int id)
        {
            var ship = Owned(id);
            if (ship == null || !ship.destroyedShield)
                return "Генератор не требует замены.";
            var shield = Model(ship.variant).shield;
            if (shield?.Available != true)
                return "Для этого корпуса нет штатного генератора.";
            if (Credits < shield.price)
                return "Недостаточно кредитов на генератор.";
            state.credits -= shield.price;
            ship.destroyedShield = false;
            return "";
        }

        public string BuyModule(int id, string moduleId)
        {
            var ship = Owned(id);
            if (ship == null)
                return "Корабль недоступен.";
            var refit = Model(ship.variant).refit;
            if (!refit.TryFit(moduleId, out _, out var error))
                return error;
            var module = Array.Find(refit.modules, candidate => candidate.id == moduleId);
            if (!module.market)
                return "Этот модуль отсутствует в ассортименте верфи.";
            if (ModuleStock(module) <= 0)
                return "Партия модулей распродана.";
            int price = ModulePrice(module);
            if (Credits < price)
                return "Недостаточно кредитов на модуль.";
            state.credits -= price;
            CompletePurchase(module.id);
            state.modules = state.modules.Append(module.id).ToArray();
            return "";
        }

        public string EquipModule(int id, string moduleId)
        {
            var ship = Owned(id);
            if (ship == null)
                return "Корабль недоступен.";
            var refit = Model(ship.variant).refit;
            if (!refit.TryFit(moduleId, out var fit, out var error))
                return error;
            if (!ship.destroyedWeapon && ship.weapon == moduleId)
                return "";
            int stock = Array.IndexOf(state.modules, moduleId);
            if (stock < 0)
                return "Сначала приобретите совместимый модуль.";
            var nextStock = new List<string>(state.modules);
            nextStock.RemoveAt(stock);
            if (!ship.destroyedWeapon)
                nextStock.Add(ship.weapon);
            if (refit.TryFit(ship.weapon, out var oldFit, out _) && oldFit.AmmoId != fit.AmmoId)
            {
                ReturnAmmo(oldFit.AmmoId, ship.rounds);
                ship.rounds = LoadAmmo(fit.AmmoId, Model(ship.variant).rounds);
            }
            state.modules = nextStock.ToArray();
            ship.weapon = moduleId;
            ship.destroyedWeapon = false;
            return "";
        }

        public string SaveDoctrine(string source)
        {
            if (active != null)
                return "Доктрина редактируется до вылета.";
            try
            {
                state.doctrine = DoctrineProgram.Parse(source).Source;
                return "";
            }
            catch (FormatException error)
            {
                return error.Message;
            }
        }

        public IReadOnlyList<DoctrinePosition> PositionsAt(int slot)
        {
            var positions = slot == 0 ? state.graphPositions : GetReserve(slot - 1)?.positions;
            return positions?.Select(position => position.Copy()).ToArray()
                ?? Array.Empty<DoctrinePosition>();
        }

        public string SaveGraph(
            int slot,
            string entry,
            IReadOnlyList<DoctrineNode> nodes,
            IReadOnlyList<DoctrinePosition> positions
        )
        {
            if (active != null || slot < 0 || slot >= DoctrineSlots)
                return "Схема недоступна для редактирования.";
            if (string.IsNullOrEmpty(entry))
                return "Соедините блок «Старт» со входом первого блока.";
            if (
                nodes.Any(node =>
                    node.IsCondition
                    && (string.IsNullOrEmpty(node.Yes) || string.IsNullOrEmpty(node.No))
                )
            )
                return "Соедините оба выхода каждого условия.";
            return SaveGraphSource(slot, DoctrineProgram.WriteDraft(entry, nodes), positions);
        }

        public string SaveGraphSource(
            int slot,
            string source,
            IReadOnlyList<DoctrinePosition> positions
        )
        {
            if (active != null || slot < 0 || slot >= DoctrineSlots)
                return "Схема недоступна для редактирования.";
            try
            {
                DoctrineProgram.Parse(source);
            }
            catch (FormatException error)
            {
                return error.Message;
            }

            var layout = positions
                .Where(position =>
                    !string.IsNullOrWhiteSpace(position.id)
                    && float.IsFinite(position.x)
                    && float.IsFinite(position.y)
                    && position.x >= 0
                    && position.y >= 0
                )
                .Take(65)
                .Select(position => position.Copy())
                .ToArray();
            if (slot == 0)
            {
                state.doctrine = source;
                state.graphPositions = layout;
            }
            else
            {
                if (state.reserves == null || state.reserves.Length != DoctrineSlots - 1)
                    Array.Resize(ref state.reserves, DoctrineSlots - 1);
                state.reserves[slot - 1] = new DoctrineProfile
                {
                    source = source,
                    positions = layout,
                };
            }
            return "";
        }

        public SkirmishScenario LaunchFleet()
        {
            if (!CanLaunch)
                throw new InvalidOperationException(LaunchBlocker);
            var fleet = DeploymentSnapshot();
            var reserveShips = state
                .fleet.Where(ship =>
                    !ship.deployed && !ship.destroyedWeapon && !ship.destroyedShield
                )
                .Select(ship => ship.Copy())
                .ToArray();
            string[] reserves = { DoctrineAt(1), DoctrineAt(2) };
            activeReplay = new CampaignReplay
            {
                version = 3,
                operation = OperationIndex,
                rescueRules = true,
                expandedStory = true,
                shieldRules = true,
                radioRules = true,
                commandEconomy = true,
                sensorDamageRules = true,
                reinforcementLimit = CommandLimit,
                reserves = reserveShips,
                alternativeRescue = state.alternativeRescue,
                galaxySortie = state.galaxySortie?.Copy(),
                doctrine = Doctrine,
                ships = fleet,
                fleetFlagship = Flagship,
                reserveDoctrines = reserves,
            };
            active = new SkirmishScenario(
                DoctrineProgram.Parse(Doctrine),
                Current,
                catalog,
                fleet,
                Flagship,
                reserves,
                shieldRules: true,
                radioRules: true,
                commandEconomy: true,
                sensorDamageRules: true
            );
            active.ConfigureReinforcements(
                catalog,
                CommandLimit,
                fleet,
                reserveShips,
                shieldRules: true,
                sensorDamageRules: true
            );
            return active;
        }

        public bool CanTrain =>
            catalog != null
            && active == null
            && state.fleet.Any(ship => ship.id == Flagship && ship.deployed);

        public SkirmishScenario OpenTraining() =>
            CanTrain
                ? new SkirmishScenario(
                    DoctrineProgram.Parse(Doctrine),
                    null,
                    catalog,
                    DeploymentSnapshot(),
                    Flagship,
                    new[] { DoctrineAt(1), DoctrineAt(2) },
                    shieldRules: true,
                    radioRules: true,
                    commandEconomy: true,
                    sensorDamageRules: true
                )
                : null;

        private FleetShip[] DeploymentSnapshot() =>
            state.fleet.Where(ship => ship.deployed).Select(ship => ship.Copy()).ToArray();

        private FleetShip Owned(int id) =>
            active == null ? Array.Find(state.fleet, ship => ship.id == id) : null;

        internal static bool IsCarrier(FleetCatalog catalog, FleetShip ship) =>
            catalog.Find(ship.variant).landing || ship.legacyLanding;

        private bool IsCarrier(FleetShip ship) => IsCarrier(catalog, ship);

        private void ReturnAmmo(string id, int quantity)
        {
            if (quantity == 0)
                return;
            var stored = Array.Find(state.ammo, item => item.id == id);
            if (stored == null)
                state.ammo = state
                    .ammo.Append(new FleetAmmo { id = id, quantity = quantity })
                    .ToArray();
            else
                stored.quantity += quantity;
        }

        private int LoadAmmo(string id, int capacity)
        {
            var stored = Array.Find(state.ammo, item => item.id == id);
            if (stored == null)
                return 0;
            int quantity = Math.Min(capacity, stored.quantity);
            stored.quantity -= quantity;
            return quantity;
        }

        private void InitializeFleet(bool newCampaign)
        {
            if (state.fleet == null)
            {
                var ships = new List<FleetShip>();
                if (state.flagship > 0)
                    ships.Add(FleetShip.Commission(Model(Photon), 1, true, state.flagship));
                if (state.escort > 0)
                {
                    var escort = FleetShip.Commission(Model(Selena), 2, true, state.escort);
                    escort.legacyLanding = !newCampaign;
                    ships.Add(escort);
                }
                if (newCampaign)
                    ships.Add(
                        FleetShip.Commission(
                            Model(GiftedFrigate),
                            InventoryStart,
                            false,
                            Model(GiftedFrigate).hull
                        )
                    );
                state.fleet = ships.ToArray();
                state.fleetFlagship = state.fleet.FirstOrDefault(ship => ship.deployed)?.id ?? 0;
            }
            int highest = state.fleet.Length == 0 ? 0 : state.fleet.Max(ship => ship.id);
            state.nextShipId = Math.Max(InventoryStart, Math.Max(state.nextShipId, highest + 1));
            state.modules ??= Array.Empty<string>();
            state.ammo ??= Array.Empty<FleetAmmo>();
        }

        private int SettleFleet(SkirmishScenario battle)
        {
            foreach (FleetShip ship in state.fleet.Where(ship => battle.Participated(ship.id)))
                battle.UpdateCondition(ship);
            state.fleet = state.fleet.Where(ship => ship.hull > 0).ToArray();
            if (!state.fleet.Any(ship => ship.id == Flagship))
                state.fleetFlagship = state.fleet.FirstOrDefault(ship => ship.deployed)?.id ?? 0;

            if (state.fleet.Length == 0)
                return ShipyardStock.Where(Available).Min(ShipPrice);
            if (Current.RequiresLandingCarrier && !state.fleet.Any(IsCarrier))
                return ShipyardStock.Where(hull => hull.landing && Available(hull)).Min(ShipPrice);
            return 0;
        }
    }

    [Serializable]
    public sealed class FleetAmmo
    {
        public string id;
        public int quantity;
    }
}
