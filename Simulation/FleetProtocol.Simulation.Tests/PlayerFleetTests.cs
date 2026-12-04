using System;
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
