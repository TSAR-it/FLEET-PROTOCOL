using System.Linq;
using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class CampaignTests
    {
        [Fact]
        public void CampaignPlaysThroughAllOperationsAndRestoresProgressBetweenFlights()
        {
            var refit = FleetPreparationTests.LoadRefit();
            Assert.True(refit.TryFit(refit.defaultModuleId, out var factory, out _));
            var campaign = new Campaign();
            for (int mission = 0; mission < Campaign.Operations.Count; mission++)
            {
                Assert.Equal(mission, campaign.OperationIndex);
                Assert.False(campaign.DeclareFaction("ФЗИ"));
                var sortie = campaign.Launch(DoctrineProgram.Assault, factory);
                Assert.False(campaign.Settle(sortie));
                Finish(sortie);

                Assert.True(campaign.Settle(sortie));
                Assert.True(
                    sortie.ObjectiveMet,
                    $"{Campaign.Operations[mission].Name} · {sortie.Battle.Tick} · {string.Join(" | ", sortie.LandingSites.Select(site => $"{site.Name}={site.Captured}"))} · {string.Join(",", sortie.Battle.Ships.Select(ship => $"{ship.Id}@{ship.Motion.Position} s={ship.Systems?.MainDriveAvailable}"))}"
                );
                if (mission == 5 || mission == 9)
                    Assert.True(sortie.IsDefendingLanding);
                if (mission == 8 || mission == 11)
                {
                    Assert.NotEmpty(sortie.LandingSites);
                    Assert.All(sortie.LandingSites, site => Assert.True(site.Captured));
                }
                if (mission == 10)
                    Assert.True(sortie.HasRelayObjective && sortie.RelayDisabled);
                if (mission == 4)
                    Assert.Equal(ConvoyStatus.Escaped, sortie.Convoy);
                Assert.False(campaign.Settle(sortie));
                Assert.NotEmpty(campaign.LastReport);

                campaign = new Campaign(campaign.Snapshot());
                var replay = campaign.LastReplay.Open(refit);
                Assert.NotNull(replay);
                Assert.True(replay.ObserveReplay(null).IsGlobal);
                Assert.Equal(
                    mission == 10 ? 6
                        : mission == 4 ? 5
                        : 4,
                    replay.ObserveReplay(null).AvailableObservers.Count
                );
                for (int tick = 0; tick < campaign.LastReplay.ticks; tick++)
                    replay.Step();
                Assert.Equal(sortie.Outcome, replay.Outcome);
                Assert.Equal(sortie.Convoy, replay.Convoy);
                Assert.Equal(sortie.ObjectiveMet, replay.ObjectiveMet);
                Assert.Equal(sortie.Battle.Tick, replay.Battle.Tick);
                if (campaign.FlagshipService > 0)
                    Assert.True(campaign.Service(true));
                if (campaign.EscortService > 0)
                    Assert.True(campaign.Service(false));
            }

            Assert.Null(campaign.Current);
            Assert.True(campaign.Controls("C1-01"));
            Assert.True(campaign.Controls("D2-01"));
            Assert.Equal(
                Enumerable.Range(0, Campaign.Operations.Count).Reverse(),
                campaign.Archive.Select(record => record.operation)
            );
            var oldSave = campaign.Snapshot();
            oldSave.archive = null;
            var migrated = new Campaign(oldSave);
            Assert.Equal(oldSave.lastReplay.operation, Assert.Single(migrated.Archive).operation);
            var earliest = campaign.Archive.Last();
            var earliestReplay = earliest.Open(refit);
            for (int tick = 0; tick < earliest.ticks; tick++)
                earliestReplay.Step();
            Assert.True(earliestReplay.ObjectiveMet);
            Assert.Equal("Задача выполнена", earliest.result);
            Assert.True(campaign.DeclareFaction("ФЗИ"));
            Assert.False(campaign.DeclareFaction("КЖ"));
            var loaded = new Campaign(campaign.Snapshot());
            Assert.Equal("ФЗИ", loaded.Faction);
            Assert.Equal("Контр-адмирал", loaded.Rank);
            Assert.False(loaded.CanLaunch);
        }

        [Fact]
        public void DefendingKilEarnsItsRewardAfterATacticalRetreat()
        {
            var campaign = new Campaign(new CampaignSave { operation = 2 });
            var refit = FleetPreparationTests.LoadRefit();
            Assert.True(refit.TryFit(refit.defaultModuleId, out var factory, out _));
            var sortie = campaign.Launch(
                DoctrineProgram.Parse(
                    "entry supply\nsupply: if ammo-at-most 8 then retreat else attack\nattack: engage 17\nretreat: withdraw"
                ),
                factory
            );

            Finish(sortie);

            Assert.Equal(BattleOutcome.AmberVictory, sortie.Outcome);
            Assert.True(sortie.ObjectiveMet);
            Assert.All(sortie.LandingSites, site => Assert.False(site.Captured));
            Assert.True(campaign.Settle(sortie));
            Assert.Equal(3, campaign.OperationIndex);
            Assert.Contains("тактическое поражение", campaign.LastReport);
        }

        [Fact]
        public void WinningInOrbitDoesNotSecureTerraceWithoutAllItsLandingSites()
        {
            var campaign = new Campaign(new CampaignSave { operation = 7 });
            var refit = FleetPreparationTests.LoadRefit();
            Assert.True(refit.TryFit(refit.defaultModuleId, out var factory, out _));
            var rapidWithdrawal = DoctrineProgram.Parse(
                "entry supply\nsupply: if ammo-at-most 10 then retreat else attack\nattack: engage 29\nretreat: withdraw"
            );
            var sortie = campaign.Launch(rapidWithdrawal, factory);

            Finish(sortie);

            Assert.Equal(BattleOutcome.BlueVictory, sortie.Outcome);
            Assert.Contains(sortie.LandingSites, site => !site.Captured);
            Assert.False(sortie.ObjectiveMet);
            Assert.True(campaign.Settle(sortie));
            Assert.Equal(7, campaign.OperationIndex);
            Assert.False(new Campaign(campaign.Snapshot()).Controls("D2-01"));
        }

        [Fact]
        public void LandingContinuesAfterTheDefendingFleetWithdraws()
        {
            var campaign = new Campaign(new CampaignSave { operation = 2 });
            var sortie = campaign.Launch(
                DoctrineProgram.Parse("entry retreat\nretreat: withdraw"),
                null
            );
            while (sortie.Outcome == BattleOutcome.InProgress && sortie.Battle.Tick < 900)
                sortie.Step();

            Assert.Equal(BattleOutcome.AmberVictory, sortie.Outcome);
            Assert.False(sortie.IsComplete);
            Assert.False(campaign.Settle(sortie));

            bool sawFlight = false;
            while (!sortie.IsComplete && sortie.Battle.Tick < 3600)
            {
                sortie.Step();
                sawFlight |= sortie.Battle.Ships.Any(ship => ship.IsLandingCraft);
            }
            Assert.True(sawFlight);
            Assert.True(sortie.IsComplete);
            Assert.True(campaign.Settle(sortie));
        }

        [Fact]
        public void AFailedBoardingOpensTheAlternativeRescueAndPreservesLegacyReplays()
        {
            var initial = new CampaignSave { operation = 3 };
            var campaign = new Campaign(initial);
            var refit = FleetPreparationTests.LoadRefit();
            Assert.True(refit.TryFit(refit.defaultModuleId, out var factory, out _));

            var original = campaign.Launch(
                DoctrineProgram.Parse("entry retreat\nretreat: withdraw"),
                factory
            );
            Assert.Equal(RescueStatus.Breach, original.Rescue);
            original.Step();
            Assert.DoesNotContain(original.Battle.Ships, ship => ship.IsLandingCraft);
            Finish(original);
            Assert.Equal(RescueStatus.Failed, original.Rescue);
            Assert.False(original.ObjectiveMet);
            Assert.True(campaign.Settle(original));
            Assert.Equal(3, campaign.OperationIndex);

            var replay = campaign.LastReplay;
            Assert.Equal("Трофейный сигнал", replay.Details.Name);
            Assert.Equal(RescueStatus.Breach, replay.Open(refit).Rescue);
            replay.rescueRules = false;
            Assert.Equal(RescueStatus.None, replay.Open(refit).Rescue);

            var resumed = new Campaign(campaign.Snapshot());
            Assert.Equal("Спасение в Гардене", resumed.Current.Name);
            Assert.False(resumed.Current.RequiresLandingCarrier);
            var extraction = resumed.Launch(DoctrineProgram.Assault, factory);
            Finish(extraction);
            Assert.True(extraction.ObjectiveMet);
            Assert.Equal(ConvoyStatus.Escaped, extraction.Convoy);
            Assert.True(resumed.Settle(extraction));
            Assert.Equal(4, resumed.OperationIndex);

            var alternativeReplay = resumed.LastReplay;
            Assert.Equal("Спасение в Гардене", alternativeReplay.Details.Name);
            var rescueReplay = alternativeReplay.Open(refit);
            Finish(rescueReplay);
            Assert.Equal(extraction.Battle.Tick, rescueReplay.Battle.Tick);
            Assert.Equal(extraction.Convoy, rescueReplay.Convoy);
        }

        private static void Finish(SkirmishScenario sortie)
        {
            for (int i = 0; i < 3600 && !sortie.IsComplete; i++)
                sortie.Step();
            Assert.True(sortie.IsComplete);
        }

        [Fact]
        public void EvacuationLeavesTheOperationAvailableAndPreservesTheFlagship()
        {
            var campaign = new Campaign(new CampaignSave { credits = 0, escort = 0 });
            var sortie = campaign.Launch(
                DoctrineProgram.Parse("entry retreat\nretreat: withdraw"),
                null
            );
            for (int i = 0; i < 3600 && sortie.Outcome == BattleOutcome.InProgress; i++)
                sortie.Step();

            Assert.True(campaign.Settle(sortie));
            Assert.Equal(BattleOutcome.AmberVictory, sortie.Outcome);
            Assert.Equal(0, campaign.OperationIndex);
            Assert.True(campaign.CanLaunch);
        }
    }
}
