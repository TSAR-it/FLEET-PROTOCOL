using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class FleetPreparationTests
    {
        [Theory]
        [InlineData("entry missing\na: hold")]
        [InlineData("entry a\na: if contact then a else b\nb: hold")]
        [InlineData("entry a\na: if ammo-at-most 1.5 then b else b\nb: hold")]
        [InlineData("entry a\na: engage 50")]
        public void InvalidGraphIsRejectedBeforeBattle(string text)
        {
            Assert.Throws<FormatException>(() => DoctrineProgram.Parse(text));
        }

        [Fact]
        public void ConditionsAndRefittingDriveOneBattleWithObservableDecisions()
        {
            var refit = LoadRefit();
            Assert.True(refit.TryFit("K-III-RAIL", out var factory, out _));
            Assert.True(refit.TryFit("P-III-RAIL", out var replacement, out _));
            Assert.False(refit.TryFit("", out _, out _));
            Assert.False(refit.TryFit("K-III-ART", out _, out _));
            Assert.False(refit.TryFit("K-II-RAIL", out _, out _));
            Assert.NotEqual(factory.AmmoId, replacement.AmmoId);
            Assert.True(replacement.ShotPower > factory.ShotPower);

            var assault = new SkirmishScenario(DoctrineProgram.Assault, factory);
            var keepRange = new SkirmishScenario(
                DoctrineProgram.Parse(DoctrineProgram.StandoffText),
                replacement
            );
            var journal = new List<DoctrineTrace>();
            for (int tick = 0; tick < 330; tick++)
            {
                assault.Step();
                keepRange.Step();
                journal.AddRange(keepRange.Decisions);
            }

            Assert.Contains(journal, entry => entry.Decision.Order == DoctrineOrder.Advance);
            Assert.Contains(journal, entry =>
                entry.Decision.Order == DoctrineOrder.Engage && entry.Decision.Distance == 29
            );
            Assert.All(journal, entry => Assert.True(keepRange.IsBlueShip(entry.ShipId)));
            Assert.NotEqual(
                assault.Battle.Ships.Select(ship => ship.Motion.Position).ToArray(),
                keepRange.Battle.Ships.Select(ship => ship.Motion.Position).ToArray()
            );
        }

        [Fact]
        public void WithdrawalDoctrineCausesShipsToReachTheZoneAndLeave()
        {
            var scenario = new SkirmishScenario(
                DoctrineProgram.Parse("entry escape\nescape: withdraw")
            );
            for (int i = 0; i < 1200 && scenario.Outcome == BattleOutcome.InProgress; i++)
                scenario.Step();

            Assert.Equal(2, scenario.EvacuatedCount);
            Assert.Equal(BattleOutcome.AmberVictory, scenario.Outcome);
        }

        internal static FlagshipRefit LoadRefit()
        {
            using var document = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "tactical-roster.json"))
            );
            return document
                .RootElement.GetProperty("refit")
                .Deserialize<FlagshipRefit>(new JsonSerializerOptions { IncludeFields = true });
        }
    }
}
