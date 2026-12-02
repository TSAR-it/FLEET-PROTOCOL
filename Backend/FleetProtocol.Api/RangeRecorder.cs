using System.Numerics;
using System.Reflection;
using FleetProtocol.Simulation;

namespace FleetProtocol.Api;

internal static class RangeRecorder
{
    internal const string ScenarioId = "range-p0";
    private const int ScenarioVersion = 1;
    private const int ReplayVersion = 1;
    private const int DurationTicks = 240;

    internal static RecordedRun Run(Guid requestId, CancellationToken cancellationToken)
    {
        var scenario = new RangeScenario();
        var frames = new ReplayFrame[DurationTicks + 1];
        var contacts = new List<ContactEvent>();
        var build = typeof(RangeScenario)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion;

        frames[0] = Snapshot(scenario.Battle);
        for (int tick = 1; tick <= DurationTicks; tick++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            scenario.Step();
            frames[tick] = Snapshot(scenario.Battle);
            foreach (var contact in scenario.Battle.Contacts)
            {
                contacts.Add(
                    new ContactEvent(
                        tick - 1,
                        contact.TimeInTick,
                        contact.Kind == ContactKind.ProjectileImpact
                            ? "projectileImpact"
                            : "shipCollision",
                        contact.SourceId,
                        contact.TargetId,
                        Coordinates.From(contact.Position),
                        contact.Energy
                    )
                );
            }
        }

        Guid id = Guid.NewGuid();
        var replay = new RunReplay(
            id,
            ReplayVersion,
            ScenarioId,
            ScenarioVersion,
            build,
            BattleSimulation.TicksPerSecond,
            frames,
            contacts
        );
        var summary = new RunSummary(
            id,
            requestId,
            ScenarioId,
            ScenarioVersion,
            ReplayVersion,
            build,
            DurationTicks,
            contacts.Count(contact => contact.Kind == "projectileImpact"),
            contacts.Count(contact => contact.Kind == "shipCollision")
        );
        return new RecordedRun(summary, replay);
    }

    private static ReplayFrame Snapshot(BattleSimulation battle) =>
        new(
            battle.Tick,
            battle
                .Ships.Select(ship => new ShipFrame(
                    ship.Id,
                    ship.Fleet,
                    Coordinates.From(ship.Motion.Position),
                    Coordinates.From(ship.Motion.Velocity),
                    ship.Motion.Heading
                ))
                .ToArray(),
            battle
                .Projectiles.Select(projectile => new ProjectileFrame(
                    projectile.Id,
                    projectile.SourceId,
                    Coordinates.From(projectile.Position),
                    Coordinates.From(projectile.Velocity)
                ))
                .ToArray()
        );
}

internal sealed record RunRequest(Guid RequestId, string? ScenarioId);

internal sealed record Coordinates(float X, float Y)
{
    internal static Coordinates From(Vector2 vector) => new(vector.X, vector.Y);
}

internal sealed record ShipFrame(
    int Id,
    int Fleet,
    Coordinates Position,
    Coordinates Velocity,
    float Heading
);

internal sealed record ProjectileFrame(
    int Id,
    int SourceId,
    Coordinates Position,
    Coordinates Velocity
);

internal sealed record ReplayFrame(int Tick, ShipFrame[] Ships, ProjectileFrame[] Projectiles);

internal sealed record ContactEvent(
    int Tick,
    float TimeInTick,
    string Kind,
    int SourceId,
    int TargetId,
    Coordinates Position,
    float Energy
);

internal sealed record RunSummary(
    Guid Id,
    Guid RequestId,
    string ScenarioId,
    int ScenarioVersion,
    int ReplayVersion,
    string SimulationBuild,
    int FinalTick,
    int ProjectileImpacts,
    int ShipCollisions
);

internal sealed record RunReplay(
    Guid Id,
    int ReplayVersion,
    string ScenarioId,
    int ScenarioVersion,
    string SimulationBuild,
    int TicksPerSecond,
    ReplayFrame[] Frames,
    List<ContactEvent> Contacts
);

internal sealed record RecordedRun(RunSummary Summary, RunReplay Replay);
