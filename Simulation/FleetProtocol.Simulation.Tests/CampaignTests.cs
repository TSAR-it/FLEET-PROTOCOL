using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class CampaignTests
    {
        [Fact]
        public void CampaignPlaysThroughAllOperationsAndRestoresProgressBetweenFlights()
        {
            var campaign = new Campaign();
            for (int mission = 0; mission < Campaign.Operations.Count; mission++)
            {
                Assert.Equal(mission, campaign.OperationIndex);
                Assert.False(campaign.DeclareFaction("ФЗИ"));
                var sortie = campaign.Launch(DoctrineProgram.Assault, null);
                Assert.False(campaign.Settle(sortie));
                for (int i = 0; i < 3600 && sortie.Outcome == BattleOutcome.InProgress; i++)
                    sortie.Step();

                Assert.True(campaign.Settle(sortie));
                Assert.Equal(BattleOutcome.BlueVictory, sortie.Outcome);
                Assert.False(campaign.Settle(sortie));
                Assert.NotEmpty(campaign.LastReport);

                campaign = new Campaign(campaign.Snapshot());
                var replay = campaign.LastReplay.Open(null);
                Assert.NotNull(replay);
                Assert.True(replay.ObserveReplay(null).IsGlobal);
                Assert.Equal(4, replay.ObserveReplay(null).AvailableObservers.Count);
                for (int tick = 0; tick < campaign.LastReplay.ticks; tick++)
                    replay.Step();
                Assert.Equal(sortie.Outcome, replay.Outcome);
                Assert.Equal(sortie.Battle.Tick, replay.Battle.Tick);
                if (campaign.FlagshipService > 0)
                    Assert.True(campaign.Service(true));
                if (campaign.EscortService > 0)
                    Assert.True(campaign.Service(false));
            }

            Assert.Null(campaign.Current);
            Assert.True(campaign.DeclareFaction("ФЗИ"));
            Assert.False(campaign.DeclareFaction("КЖ"));
            var loaded = new Campaign(campaign.Snapshot());
            Assert.Equal("ФЗИ", loaded.Faction);
            Assert.Equal("Контр-адмирал", loaded.Rank);
            Assert.False(loaded.CanLaunch);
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
