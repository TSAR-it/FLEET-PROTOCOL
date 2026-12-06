using Xunit;

namespace FleetProtocol.Simulation.Tests
{
    public sealed class ReinforcementTests
    {
        [Fact]
        public void ReservationsAreAtomicAndEvacuatedShipsSkipOneWave()
        {
            var schedule = new ReinforcementSchedule(10);
            schedule.Register(1, 6, true);
            schedule.Register(2, 4, false);
            schedule.Register(3, 5, false);

            Assert.Equal(
                ReinforcementResult.CapacityExceeded,
                schedule.Request(10, new[] { 2, 3 })
            );
            Assert.Equal(0, schedule.Reserved);
            Assert.Equal(ReinforcementResult.Accepted, schedule.Request(11, new[] { 2 }));
            Assert.Equal(ReinforcementResult.AlreadyReserved, schedule.Request(12, new[] { 2 }));
            Assert.Equal(10, schedule.Used);

            schedule.Depart(1, 12, lost: false);
            Assert.Equal(ReinforcementResult.Accepted, schedule.Request(13, new[] { 1 }));
            Assert.Equal(3, schedule.ScheduledWave(1));

            int wave = ReinforcementSchedule.TicksPerWave;
            Assert.Empty(schedule.Arrive(wave - 1));
            Assert.Equal(2, Assert.Single(schedule.Arrive(wave)));
            schedule.Depart(2, wave + 1, lost: true);
            Assert.Equal(ReinforcementResult.Unavailable, schedule.Request(wave + 1, new[] { 2 }));

            Assert.Equal(1, Assert.Single(schedule.Arrive(2 * wave)));
            Assert.Equal(
                ReinforcementResult.CapacityExceeded,
                schedule.Request(2 * wave, new[] { 3 })
            );
            schedule.Depart(1, 2 * wave + 1, lost: true);
            Assert.Equal(ReinforcementResult.Accepted, schedule.Request(2 * wave + 2, new[] { 3 }));
            schedule.Close();
            Assert.Equal(0, schedule.Reserved);
            Assert.Empty(schedule.Arrive(3 * wave));
        }
    }
}
