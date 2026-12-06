using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class PlayerFleetTests
    {
        [Fact]
        public void PurchasedAndEditedFleetLaunchesAndReplaysFromItsSavedConfiguration()
        {
            var catalog = LoadCatalog();
            var campaign = new Campaign(catalog: catalog);
            var original = campaign.Fleet.First(ship => ship.id == campaign.Flagship);
            int credits = campaign.Credits;
            var corsair = catalog.variants.Single(hull => hull.name == "Корсар");
            Assert.NotEmpty(campaign.BuyShip("P-D08-02-02"));
            Assert.Equal(credits, campaign.Credits);
            Assert.Empty(campaign.BuyShip(corsair.id));
            var bought = campaign.Fleet.Last();
            Assert.Equal(corsair.id, bought.variant);
            Assert.False(bought.deployed);
            Assert.Equal(credits - corsair.price, campaign.Credits);
            Assert.Empty(campaign.SetDeployed(bought.id, true));
            Assert.Empty(campaign.SetFlagship(bought.id));
            Assert.Empty(campaign.SetLane(bought.id, DeploymentLane.Left));
            var frigate = campaign.Fleet.Single(ship => ship.variant == "P-F06-02-02");
            Assert.NotEmpty(campaign.SetDeployed(frigate.id, true));
            var alternative = campaign
                .Model(original.variant)
                .refit.modules.First(module => module.market && module.id != original.weapon);
            Assert.NotEmpty(campaign.EquipModule(original.id, alternative.id));
            Assert.Empty(campaign.BuyModule(original.id, alternative.id));
            Assert.Empty(campaign.EquipModule(original.id, alternative.id));
            Assert.Equal(0, campaign.Modules(alternative.id));
            Assert.Equal(1, campaign.Modules(original.weapon));
            Assert.Empty(campaign.Resupply(original.id));

            var originalDoctrine = DoctrineProgram.Parse(DoctrineProgram.StandoffText);
            var text =
                $"entry {originalDoctrine.Entry}\n"
                + string.Join("\n", originalDoctrine.Describe().Select(node => node.ToSource()));
            Assert.Empty(campaign.SaveDoctrine(text));
            Assert.NotEmpty(campaign.SaveDoctrine("entry missing"));
            var loaded = new Campaign(RoundTrip(campaign.Snapshot()), catalog);
            var battle = loaded.LaunchFleet();
            Assert.Equal(3, battle.Battle.Ships.Count(ship => ship.Fleet == SkirmishScenario.Blue));
            Assert.Equal(bought.id, battle.FlagshipId);
            Assert.Equal(bought.id, battle.Observe(bought.id).Observer.Id);
            Assert.True(
                battle.Battle.Ships.Single(ship => ship.Id == bought.id).Motion.Position.Y < -20
            );
            Assert.True(battle.SwitchDoctrine(1));
            Assert.Equal(30, battle.CommandPoints);
            battle.Step();
            Assert.True(battle.SwitchDoctrine(0));
            Assert.Equal(15, battle.CommandPoints);
            Assert.NotEmpty(loaded.SetDeployed(bought.id, false));
            Assert.NotEmpty(loaded.SaveDoctrine(DoctrineProgram.AssaultText));
            for (int step = 0; step < 3600 && !battle.IsComplete; step++)
                battle.Step();
            Assert.True(battle.IsComplete);
            Assert.True(loaded.Settle(battle));
            var replay = new Campaign(RoundTrip(loaded.Snapshot()), catalog).LastReplay.Open(
                null,
                catalog
            );
            Assert.NotNull(replay);
            Assert.Equal(bought.id, replay.FlagshipId);
            for (int i = 0; i < battle.Battle.Tick; i++)
                replay.Step();
            Assert.Equal(battle.Outcome, replay.Outcome);
            Assert.Equal(battle.Battle.Tick, replay.Battle.Tick);
            Assert.Equal(battle.DoctrineOrders.ToArray(), replay.DoctrineOrders.ToArray());
            Assert.Equal(battle.CommandPoints, replay.CommandPoints);
            var damaged = loaded.Fleet.FirstOrDefault(ship => loaded.RepairPrice(ship) > 0);
            if (damaged != null)
            {
                int repair = loaded.RepairPrice(damaged);
                int balance = loaded.Credits;
                Assert.Empty(loaded.RepairShip(damaged.id));
                Assert.Equal(balance - repair, loaded.Credits);
                Assert.Equal(
                    0,
                    loaded.RepairPrice(loaded.Fleet.Single(ship => ship.id == damaged.id))
                );
            }
        }

        [Fact]
        public void ExistingCampaignKeepsItsHullDamageRankAndReplay()
        {
            var previous = new CampaignSave
            {
                operation = 7,
                credits = 250,
                flagship = 29,
                escort = 72,
            };
            var campaign = new Campaign(RoundTrip(previous), LoadCatalog());

            Assert.Equal(250, campaign.Credits);
            Assert.Equal(7, campaign.OperationIndex);
            Assert.Equal(29, campaign.Fleet.First(ship => ship.id == 1).hull);
            Assert.True(campaign.Fleet.First(ship => ship.id == 2).legacyLanding);
            Assert.True(campaign.CanLaunch);
        }

        [Fact]
        public void CampaignFromShipyardToFactionChoiceUsesThePlayerFleet()
        {
            var catalog = LoadCatalog();
            var campaign = new Campaign(catalog: catalog);
            Assert.Empty(campaign.BuyShip("P-C10-02-01"));
            Assert.Empty(campaign.SetDeployed(campaign.Fleet.Last().id, true));

            for (int mission = 0; mission < Campaign.Operations.Count; mission++)
            {
                foreach (var ship in campaign.Fleet.Where(ship => ship.deployed))
                {
                    if (ship.destroyedWeapon)
                    {
                        var replacement = campaign
                            .Model(ship.variant)
                            .refit.modules.First(module =>
                                campaign.Modules(module.id) > 0
                                || (module.market && campaign.ModuleStock(module) > 0)
                            );
                        if (campaign.Modules(replacement.id) == 0)
                            Assert.Empty(campaign.BuyModule(ship.id, replacement.id));
                        Assert.Empty(campaign.EquipModule(ship.id, replacement.id));
                    }
                    if (ship.destroyedShield)
                        Assert.Empty(campaign.ReplaceShield(ship.id));
                    Assert.Empty(campaign.RepairShip(ship.id));
                    Assert.Empty(campaign.Resupply(ship.id));
                }

                Assert.Empty(
                    campaign.SaveDoctrine(
                        mission == 2
                            ? "entry attack\nattack: engage 18"
                            : DoctrineProgram.AssaultText
                    )
                );
                var battle = campaign.LaunchFleet();
                var rescueStages = new HashSet<RescueStatus>();
                for (int step = 0; step < 3600 && !battle.IsComplete; step++)
                {
                    if (mission == 3)
                        rescueStages.Add(battle.Rescue);
                    battle.Step();
                }
                Assert.True(
                    battle.IsComplete && battle.ObjectiveMet,
                    $"{Campaign.Operations[mission].Name} · {battle.Rescue} · {battle.Outcome}"
                );
                if (mission == 3)
                {
                    Assert.Contains(RescueStatus.Approach, rescueStages);
                    Assert.Contains(RescueStatus.Boarding, rescueStages);
                    Assert.Contains(RescueStatus.Extraction, rescueStages);
                    Assert.Equal(RescueStatus.Rescued, battle.Rescue);
                    Assert.True(battle.CruiserSecured);
                }
                Assert.True(campaign.Settle(battle));
                campaign = new Campaign(RoundTrip(campaign.Snapshot()), catalog);
                if (campaign.OperationIndex == 3)
                {
                    var frigate = campaign.Fleet.FirstOrDefault(ship =>
                        campaign.Model(ship.variant).shipClass == "Фрегат"
                    );
                    if (frigate != null)
                        Assert.Empty(campaign.SetDeployed(frigate.id, true));
                }
                if (
                    campaign.Current?.RequiresLandingCarrier == true
                    && !campaign.Fleet.Any(ship =>
                        ship.deployed && campaign.Model(ship.variant).landing
                    )
                )
                {
                    Assert.Empty(campaign.BuyShip("P-C03-02-01"));
                    Assert.Empty(campaign.SetDeployed(campaign.Fleet.Last().id, true));
                }
                if (campaign.Flagship == 0)
                {
                    Assert.Empty(campaign.BuyShip("P-C10-02-01"));
                    Assert.Empty(campaign.SetDeployed(campaign.Fleet.Last().id, true));
                }
            }

            Assert.True(campaign.Controls("D2-01"));
            Assert.True(campaign.DeclareFaction("ФЗИ"));
        }

        [Fact]
        public void AVisualReserveGraphSavesItsLayoutAndItsOrderReachesOnlyConnectedShips()
        {
            var catalog = LoadCatalog();
            var data = new Campaign(catalog: catalog);
            var positions = new[]
            {
                new DoctrinePosition
                {
                    id = "hold",
                    x = 209,
                    y = 110,
                },
            };
            var blocks = new[]
            {
                new DoctrineNode { Id = "hold", Action = "hold" },
            };
            Assert.Empty(data.SaveGraph(1, "hold", blocks, positions));
            Assert.NotEmpty(data.SaveGraph(1, null, blocks, positions));
            var disconnected = new[]
            {
                new DoctrineNode
                {
                    Id = "check",
                    Action = "contact",
                    No = "check",
                },
            };
            Assert.NotEmpty(data.SaveGraph(1, "check", disconnected, positions));
            Assert.Empty(data.SetLane(1, DeploymentLane.Left));
            Assert.Empty(data.SetLane(2, DeploymentLane.Right));

            var restored = new Campaign(RoundTrip(data.Snapshot()), catalog);
            Assert.Equal("entry hold\nhold: hold", restored.DoctrineAt(1));
            Assert.Equal(209, Assert.Single(restored.PositionsAt(1)).x);
            var battle = restored.LaunchFleet();
            Assert.True(battle.SwitchDoctrine(1));
            battle.Step();

            Assert.Contains(battle.Decisions, trace =>
                trace.ShipId == 1 && trace.Decision.Order == DoctrineOrder.Hold
            );
            Assert.Contains(battle.Decisions, trace =>
                trace.ShipId == 2 && trace.Decision.Order == DoctrineOrder.Advance
            );
        }

        [Fact]
        public void TrainingUsesTheOwnedFleetAndLeavesTheCampaignUntouched()
        {
            var campaign = new Campaign(catalog: LoadCatalog());
            var model = campaign.ShipyardStock.First(campaign.Available);
            Assert.Empty(campaign.BuyShip(model.id));
            int flagship = campaign.Fleet.Last().id;
            Assert.Empty(campaign.SetDeployed(flagship, true));
            Assert.Empty(campaign.SetFlagship(flagship));
            var saved = JsonSerializer.Serialize(campaign.Snapshot(), Fields);

            var training = campaign.OpenTraining();
            Assert.NotNull(training);
            Assert.Equal(flagship, training.FlagshipId);
            Assert.Equal(model.id, training.Roster[flagship].id);
            Assert.True(training.SwitchDoctrine(1));
            for (int tick = 0; tick < 2400 && !training.IsComplete; tick++)
                training.Step();

            Assert.True(training.IsComplete);
            Assert.False(campaign.Settle(training));
            Assert.Equal(saved, JsonSerializer.Serialize(campaign.Snapshot(), Fields));
            Assert.NotNull(campaign.LaunchFleet());
            Assert.Null(campaign.OpenTraining());
        }

        [Fact]
        public void ShipyardReplacesDestroyedShieldAndOldReplaysKeepTheirOriginalPhysics()
        {
            var catalog = LoadCatalog();
            var state = new Campaign(catalog: catalog).Snapshot();
            var original = state.fleet.Single(ship => ship.id == 2);
            var spec = catalog.Find(original.variant).shield;
            Assert.NotNull(spec);
            original.destroyedShield = true;
            original.armor[spec.zone] = 0;
            var campaign = new Campaign(state, catalog);
            Assert.False(campaign.CanLaunch);
            Assert.Empty(campaign.RepairShip(original.id));
            Assert.False(campaign.CanLaunch);
            Assert.Empty(campaign.ReplaceShield(original.id));

            var battle = campaign.LaunchFleet();
            Assert.NotNull(battle.Battle.Ships.Single(ship => ship.Id == original.id).Shield);
            Finish(battle);
            Assert.True(campaign.Settle(battle));
            var record = campaign.LastReplay;
            Assert.True(record.shieldRules);
            Assert.NotNull(
                record
                    .Open(null, catalog)
                    .Battle.Ships.Single(ship => ship.Id == original.id)
                    .Shield
            );
            record.shieldRules = false;
            Assert.Null(
                record
                    .Open(null, catalog)
                    .Battle.Ships.Single(ship => ship.Id == original.id)
                    .Shield
            );
        }

        private static void Finish(SkirmishScenario battle)
        {
            for (int step = 0; step < 3600 && !battle.IsComplete; step++)
                battle.Step();
            Assert.True(battle.IsComplete);
        }

        [Fact]
        public void AQuietReceiverRetainsRadarHistoryAndOnlyActiveEmittersGiveSectors()
        {
            var campaign = new Campaign(catalog: LoadCatalog());
            Assert.Empty(campaign.SaveDoctrine("entry hold\nhold: hold"));
            var battle = campaign.LaunchFleet();
            var observer = battle.Battle.Ships.Single(ship => ship.Id == battle.FlagshipId);
            observer.RadarRange = 160;
            observer.PassiveRange = 160;
            observer.RadioSilent = true;
            var target = battle.Battle.Ships.Single(ship => ship.Id == 3);
            target.RadioRange = 160;
            target.RadarRange = 0;
            var second = battle.Battle.Ships.Single(ship => ship.Id == 4);
            second.RadioSilent = true;
            second.RadarRange = 0;
            foreach (
                var friendly in battle.Battle.Ships.Where(ship =>
                    ship.Fleet == SkirmishScenario.Blue && ship != observer
                )
            )
                friendly.RadarRange = 0;

            for (int tick = 0; tick < BattleSimulation.TicksPerSecond; tick++)
                battle.Step();

            var view = battle.Observe(null);
            var radio = Assert.Single(view.Radio, sector => sector.ReceiverId == observer.Id);
            var towards = target.Motion.Position - radio.Origin;
            Assert.InRange(MathF.Atan2(towards.Y, towards.X), radio.Left, radio.Right);
            Assert.True(radio.OuterRadius >= towards.Length());
            Assert.Single(view.AvailableObservers);
            var radar = view.Radar.First();
            Assert.Equal(BattleSimulation.TicksPerSecond, radar.SampledTick);

            observer.RadarRange = 0;
            target.RadioSilent = true;
            for (int tick = 0; tick < BattleSimulation.TicksPerSecond; tick++)
                battle.Step();

            var stale = battle.Observe(null).Radar.First();
            Assert.Equal(radar.SampledTick, stale.SampledTick);
            Assert.True(stale.Uncertainty > radar.Uncertainty);
            Assert.Equal(
                radio.SampledTick,
                Assert
                    .Single(battle.Observe(null).Radio, sector => sector.ReceiverId == observer.Id)
                    .SampledTick
            );
        }

        [Fact]
        public void AReservedHullArrivesThroughTheWarpZoneAtTheNextWave()
        {
            var campaign = new Campaign(catalog: LoadCatalog());
            int frigate = campaign.Fleet.Single(ship => ship.variant == "P-F06-02-02").id;
            Assert.Empty(campaign.SetDeployed(1, false));
            var battle = campaign.LaunchFleet();

            Assert.Contains(frigate, battle.ReinforcementCandidates);
            Assert.Equal(ReinforcementResult.Accepted, battle.RequestReinforcements(frigate));
            Assert.Equal(2, battle.ScheduledReinforcementWave(frigate));
            Assert.DoesNotContain(battle.Battle.Ships, ship => ship.Id == frigate);

            // Advance the clock while all ships stay at their deployment positions.
            for (int tick = 0; tick < ReinforcementSchedule.TicksPerWave; tick++)
                battle.Battle.Step();
            battle.Step();

            Assert.Equal(frigate, Assert.Single(battle.ReinforcementsArriving));
            Assert.Equal(2, battle.ReinforcementWave);
            var arrival = Assert.Single(battle.Battle.Ships, ship => ship.Id == frigate);
            Assert.InRange(arrival.Motion.Position.X, -53, -51);
            Assert.Equal(0, battle.ReservedCapacity);
        }

        [Fact]
        public void AVisualReserveInstructionRegistersOnceAndIsReplayedAtItsOriginalTick()
        {
            var catalog = LoadCatalog();
            var campaign = new Campaign(catalog: catalog);
            var reserve = campaign.Fleet.Single(ship => ship.variant == "P-F06-02-02");
            Assert.Empty(campaign.SetDeployed(1, false));
            var block = new DoctrineNode
            {
                Id = "call",
                Action = "reinforce",
                Value = reserve.id.ToString(),
            };
            Assert.Empty(
                campaign.SaveGraph(0, "call", new[] { block }, Array.Empty<DoctrinePosition>())
            );

            var battle = campaign.LaunchFleet();
            battle.Step();
            Assert.Equal(2, battle.ScheduledReinforcementWave(reserve.id));
            Finish(battle);
            Assert.True(campaign.Settle(battle));
            var record = campaign.LastReplay;
            var order = Assert.Single(record.reinforcementOrders);
            Assert.Equal(0, order.tick);
            Assert.Equal(reserve.id, Assert.Single(order.ships));

            var replay = record.Open(null, catalog);
            replay.Step();
            Assert.Equal(2, replay.ScheduledReinforcementWave(reserve.id));
            Finish(replay);
            Assert.Equal(0, replay.ReservedCapacity);
            Assert.Equal(battle.Outcome, replay.Outcome);
            Assert.Equal(battle.Battle.Tick, replay.Battle.Tick);
        }

        [Fact]
        public void AntennaLossIsolatesTheFlagshipButKeepsItsOwnPerspective()
        {
            var catalog = LoadCatalog();
            var campaign = new Campaign(catalog: catalog);
            var battle = campaign.LaunchFleet();
            int id = battle.FlagshipId;
            var observer = battle.Battle.Ships.Single(ship => ship.Id == id);
            var model = catalog.Find(campaign.Fleet.Single(ship => ship.id == id).variant);
            Assert.Equal(2, battle.Observe(null).AvailableObservers.Count);
            var mount = (ArmorZone)model.antenna.zone;
            observer.Systems.Damage(mount, observer.Systems.Armor(mount));
            battle.Step();

            Assert.True(observer.AntennaDestroyed);
            Assert.False(observer.RadioReceiverEnabled);
            var isolated = battle.Observe(2);
            Assert.False(isolated.IsGlobal);
            Assert.Equal(id, isolated.Observer.Id);
            Assert.Single(isolated.AvailableObservers);
            Assert.Single(isolated.OwnShips);
            var escort = battle.Battle.Ships.First(ship =>
                ship.Id != id && ship.Fleet == observer.Fleet
            );
            var near = Assert.Single(isolated.OpticalAllies);
            Assert.Equal(escort.Id, near.Id);
            Assert.Equal(escort.Motion.Position, near.Position);
            observer.Systems.RepairArmor(mount, observer.Systems.ArmorCapacity);
            Assert.True(observer.AntennaDestroyed);

            Finish(battle);
            Assert.True(campaign.Settle(battle));
            var survivor = campaign.Fleet.Single(ship => ship.id == id);
            Assert.True(survivor.destroyedAntenna);
            var restored = new Campaign(RoundTrip(campaign.Snapshot()), catalog);
            Assert.Empty(restored.ReplaceSensor(id, antenna: true));
            Assert.False(restored.Fleet.Single(ship => ship.id == id).destroyedAntenna);
        }

        [Fact]
        public void TextDoctrineSurvivesVisualEditingAndCommandsTheSavedReserveSlot()
        {
            var catalog = LoadCatalog();
            var campaign = new Campaign(catalog: catalog);
            const string text =
                "# Keep the assigned position until visual contact\n"
                + "entry watch\n"
                + "watch: if contact then fire else wait\n"
                + "fire: engage 25\n"
                + "wait: hold";
            var positions = new[]
            {
                new DoctrinePosition
                {
                    id = "watch",
                    x = 340,
                    y = 174,
                },
            };
            const int slot = 2;
            Assert.Empty(campaign.SaveGraphSource(slot, text, positions));
            Assert.NotEmpty(campaign.SaveGraphSource(slot, "entry missing", positions));
            Assert.Equal(text, campaign.DoctrineAt(slot));

            var restored = new Campaign(RoundTrip(campaign.Snapshot()), catalog);
            var graph = DoctrineProgram.Parse(restored.DoctrineAt(slot));
            var branches = graph.Describe();
            Assert.Equal("wait", branches.Single(node => node.Id == "watch").No);
            Assert.Equal(340, Assert.Single(restored.PositionsAt(slot)).x);
            branches.Single(node => node.Id == "fire").Value = "27";
            Assert.Empty(
                restored.SaveGraph(slot, graph.Entry, branches, restored.PositionsAt(slot))
            );
            Assert.Equal(
                27,
                DoctrineProgram.Parse(restored.DoctrineAt(slot)).Evaluate(true, 100, 8).Distance
            );

            var battle = restored.LaunchFleet();
            Assert.True(battle.SwitchDoctrine(slot));
            battle.Step();
            var command = Assert.Single(battle.Decisions, trace =>
                trace.ShipId == restored.Flagship
            );
            Assert.Equal(DoctrineOrder.Hold, command.Decision.Order);
        }

        [Fact]
        public void FleetTemplateQuotesOwnedAndMissingEquipmentBeforeApplyingItAcrossCampaigns()
        {
            var catalog = LoadCatalog();
            var source = new Campaign(catalog: catalog);
            Assert.Empty(source.BuyShip("P-K08-02-01"));
            int cutter = source.Fleet.Last().id;
            Assert.Empty(source.SetDeployed(cutter, true));
            Assert.Empty(source.SetFlagship(cutter));
            Assert.Empty(source.SetLane(cutter, DeploymentLane.Left));
            var photon = source.Fleet.First();
            var option = source
                .Model(photon.variant)
                .refit.modules.First(module => module.market && module.id != photon.weapon);
            Assert.Empty(source.BuyModule(photon.id, option.id));
            Assert.Empty(source.EquipModule(photon.id, option.id));
            var retreat = DoctrineProgram.Parse("entry regroup\nregroup: withdraw");
            Assert.Empty(
                source.SaveGraph(
                    2,
                    retreat.Entry,
                    retreat.Describe(),
                    new[]
                    {
                        new DoctrinePosition
                        {
                            id = "regroup",
                            x = 245,
                            y = 93,
                        },
                    }
                )
            );
            var template = JsonSerializer.Deserialize<FleetTemplate>(
                JsonSerializer.Serialize(source.CaptureFleetTemplate("Контур"), Fields),
                Fields
            );
            var target = new Campaign(catalog: catalog);
            int credits = target.Credits;
            var quote = target.PreviewFleetTemplate(template);
            Assert.Empty(quote.Error);
            Assert.Equal(2, quote.Purchases.Count);
            Assert.True(quote.Cost > 0);
            Assert.Equal(credits, target.Credits);
            Assert.DoesNotContain(target.Fleet, ship => ship.variant == "P-K08-02-01");
            Assert.NotEmpty(target.ApplyFleetTemplate(template, quote.Cost - 1));
            Assert.Equal(credits, target.Credits);

            var poorSave = target.Snapshot();
            poorSave.credits = quote.Cost - 1;
            var poor = new Campaign(poorSave, catalog);
            Assert.NotEmpty(poor.ApplyFleetTemplate(template, quote.Cost));
            Assert.Equal(poorSave.credits, poor.Credits);
            Assert.DoesNotContain(poor.Fleet, ship => ship.variant == "P-K08-02-01");

            Assert.Empty(target.ApplyFleetTemplate(template, quote.Cost));
            Assert.Equal(credits - quote.Cost, target.Credits);
            var restored = new Campaign(RoundTrip(target.Snapshot()), catalog);
            var flagship = restored.Fleet.Single(ship => ship.id == restored.Flagship);
            Assert.Equal("P-K08-02-01", flagship.variant);
            Assert.Equal(DeploymentLane.Left, flagship.lane);
            Assert.Equal(option.id, restored.Fleet.Single(ship => ship.id == photon.id).weapon);
            Assert.Equal(retreat.Source, restored.DoctrineAt(2));
            Assert.Equal(245, Assert.Single(restored.PositionsAt(2)).x);
            Assert.Equal(0, restored.PreviewFleetTemplate(template).Cost);
            Assert.Equal(restored.Flagship, restored.LaunchFleet().FlagshipId);
            Assert.NotEmpty(restored.ApplyFleetTemplate(template, 0));
        }

        [Fact]
        public void ShipyardStockAndPricesFollowSavedProductionCycles()
        {
            var catalog = LoadCatalog();
            var campaign = new Campaign(catalog: catalog);
            var cutter = catalog.Find("P-K08-02-01");
            int price = campaign.ShipPrice(cutter);
            int supply = campaign.ShipStock(cutter);
            Assert.True(supply > 0);
            for (int unit = 0; unit < supply; unit++)
            {
                Assert.Empty(campaign.BuyShip(cutter.id));
                Assert.Equal(price, campaign.ShipPrice(cutter));
            }
            Assert.Equal(0, campaign.ShipStock(cutter));
            Assert.NotEmpty(campaign.BuyShip(cutter.id));

            var restored = new Campaign(RoundTrip(campaign.Snapshot()), catalog);
            Assert.Equal(0, restored.ShipStock(cutter));
            Assert.True(restored.WaitForProduction());
            Assert.True(campaign.WaitForProduction());
            Assert.Equal(1, restored.ProductionCycle);
            Assert.True(restored.ShipPrice(cutter) > price);
            Assert.Equal(
                JsonSerializer.Serialize(campaign.Snapshot().yardStock, Fields),
                JsonSerializer.Serialize(restored.Snapshot().yardStock, Fields)
            );
        }

        [Fact]
        public void EmptyDoctrineFieldsFromUnitySaveRestoreTheBuiltInGraphs()
        {
            var catalog = LoadCatalog();
            var initial = new Campaign(catalog: catalog).Snapshot();
            initial.doctrine = "";
            initial.reserves = new[]
            {
                new DoctrineProfile { source = "" },
                null,
            };
            var restored = new Campaign(initial, catalog);
            Assert.Equal(DoctrineProgram.AssaultText, restored.Doctrine);
            Assert.Equal(DoctrineProgram.StandoffText, restored.DoctrineAt(1));
            Assert.NotNull(restored.LaunchFleet());
        }

        [Fact]
        public void AwarenessSupportsIndependentTerritorialOperationsAndReplays()
        {
            var catalog = LoadCatalog();
            const string neutral = "N1";
            const string disputed = "P1";
            var galaxy = new GalaxyMap
            {
                systems = new[]
                {
                    new GalaxySystem
                    {
                        id = neutral,
                        name = "Пустошь",
                        owner = "Н",
                    },
                    new GalaxySystem
                    {
                        id = disputed,
                        name = "Граница",
                        owner = "П",
                        industry_index = 12,
                    },
                    new GalaxySystem
                    {
                        id = "K1",
                        name = "Богатая земля",
                        owner = "К",
                        industry_index = 14,
                    },
                },
            };
            var federation = Campaign.StartAtAwareness(catalog, galaxy);
            var pirates = Campaign.StartAtAwareness(catalog, galaxy);
            Assert.True(federation.StartedAtAwareness);
            Assert.True(pirates.DeclareFaction("Пираты"));
            Assert.True(federation.DeclareFaction("ФЗИ"));
            Assert.False(federation.DeclareFaction("КЖ"));
            Assert.False(federation.PlanGalaxySortie(neutral, GalaxyOperation.Capture));
            Assert.True(federation.PlanGalaxySortie(disputed, GalaxyOperation.Liberate));

            var restored = new Campaign(RoundTrip(federation.Snapshot()), catalog, galaxy);
            Assert.Equal(disputed, restored.Current.System);
            var liberation = FinishFleet(restored);
            Assert.Equal("И", restored.Owner(disputed));
            Assert.False(restored.PersonallyControls(disputed));
            Assert.Equal("П", pirates.Owner(disputed));
            Assert.Equal(0, pirates.GalaxyTurn);
            Assert.Equal(1, restored.GalaxyTurn);

            Assert.True(pirates.PlanGalaxySortie(neutral, GalaxyOperation.Capture));
            FinishFleet(pirates);
            Assert.Equal("П", pirates.Owner(neutral));
            Assert.True(pirates.PersonallyControls(neutral));
            Assert.Equal("Н", restored.Owner(neutral));

            Assert.True(pirates.PlanGalaxySortie("K1", GalaxyOperation.Raid));
            foreach (var ship in pirates.Fleet.Where(ship => ship.deployed))
            {
                if (ship.destroyedWeapon)
                {
                    var weapon = pirates
                        .Model(ship.variant)
                        .refit.modules.First(module => module.market);
                    Assert.Empty(pirates.BuyModule(ship.id, weapon.id));
                    Assert.Empty(pirates.EquipModule(ship.id, weapon.id));
                }
                if (ship.destroyedShield)
                    Assert.Empty(pirates.ReplaceShield(ship.id));
                Assert.Empty(pirates.RepairShip(ship.id));
                Assert.Empty(pirates.Resupply(ship.id));
            }
            FinishFleet(pirates);
            Assert.Equal("К", pirates.Owner("K1"));
            Assert.True(pirates.RaidBlocked("K1"));
            Assert.False(pirates.PlanGalaxySortie("K1", GalaxyOperation.Capture));
            Assert.False(pirates.PlanGalaxySortie("K1", GalaxyOperation.Raid));

            var archived = restored.Archive.Single();
            var replay = archived.Open(null, catalog);
            for (int tick = 0; tick < archived.ticks; tick++)
                replay.Step();
            Assert.Equal(liberation.Battle.Tick, replay.Battle.Tick);
            Assert.Equal(liberation.ObjectiveMet, replay.ObjectiveMet);
        }

        private static SkirmishScenario FinishFleet(Campaign campaign)
        {
            var battle = campaign.LaunchFleet();
            for (int step = 0; step < 3600 && !battle.IsComplete; step++)
                battle.Step();
            Assert.True(battle.IsComplete && battle.ObjectiveMet, campaign.Current.Name);
            Assert.True(campaign.Settle(battle));
            return battle;
        }

        private static readonly JsonSerializerOptions Fields = new JsonSerializerOptions
        {
            IncludeFields = true,
        };

        private static FleetCatalog LoadCatalog() =>
            JsonSerializer.Deserialize<FleetCatalog>(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fleet-catalog.json")),
                Fields
            );

        private static CampaignSave RoundTrip(CampaignSave save) =>
            JsonSerializer.Deserialize<CampaignSave>(
                JsonSerializer.Serialize(save, Fields),
                Fields
            );
    }
}
