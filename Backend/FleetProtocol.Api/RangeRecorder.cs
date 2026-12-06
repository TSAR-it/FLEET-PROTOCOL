using System.Numerics;
using System.Reflection;
using System.Text.Json.Serialization;
using FleetProtocol.Simulation;

namespace FleetProtocol.Api;

internal static class RangeRecorder
{
    internal const string RangeId = "range-p0";
    internal const string SkirmishId = "skirmish-p1";
    private const int RangeTicks = 240;

    internal static bool Supports(string scenarioId) =>
        scenarioId == RangeId || scenarioId == SkirmishId;

    internal static RecordedRun Run(
        Guid requestId,
        string scenarioId,
        CancellationToken cancellationToken
    )
    {
        if (scenarioId == SkirmishId)
        {
            var scenario = new SkirmishScenario();
            return Record(
                requestId,
                scenarioId,
                scenario.Battle,
                scenario.Step,
                () => !scenario.IsComplete,
                () => scenario.Outcome.ToString(),
                cancellationToken
            );
        }

        var range = new RangeScenario();
        return Record(
            requestId,
            RangeId,
            range.Battle,
            range.Step,
            () => range.Battle.Tick < RangeTicks,
            () => null,
            cancellationToken
        );
    }

    private static RecordedRun Record(
        Guid requestId,
        string scenarioId,
        BattleSimulation battle,
        Action step,
        Func<bool> pending,
        Func<string?> outcome,
        CancellationToken cancellationToken
    )
    {
        const int scenarioVersion = 1;
        int replayVersion = scenarioId == RangeId ? 1 : 2;
        var frames = new List<ReplayFrame> { Snapshot(battle, replayVersion) };
        var contacts = new List<ContactEvent>();
        var build = typeof(RangeScenario)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion;
        while (pending())
        {
            cancellationToken.ThrowIfCancellationRequested();
            step();
            frames.Add(Snapshot(battle, replayVersion));
            foreach (var contact in battle.Contacts)
            {
                contacts.Add(
                    new ContactEvent(
                        battle.Tick - 1,
                        contact.TimeInTick,
                        contact.Kind switch
                        {
                            ContactKind.ProjectileImpact => "projectileImpact",
                            ContactKind.ShieldImpact => "shieldImpact",
                            _ => "shipCollision",
                        },
                        contact.SourceId,
                        contact.TargetId,
                        Coordinates.From(contact.Position),
                        contact.Energy
                    )
                );
            }
        }

        Guid id = Guid.NewGuid();
        string? result = outcome();
        var replay = new RunReplay(
            id,
            replayVersion,
            scenarioId,
            scenarioVersion,
            build,
            BattleSimulation.TicksPerSecond,
            frames.ToArray(),
            contacts,
            result
        );
        var summary = new RunSummary(
            id,
            requestId,
            scenarioId,
            scenarioVersion,
            replayVersion,
            build,
            battle.Tick,
            contacts.Count(contact => contact.Kind == "projectileImpact"),
            contacts.Count(contact => contact.Kind == "shipCollision"),
            result
        );
        return new RecordedRun(summary, replay);
    }

    private static ReplayFrame Snapshot(BattleSimulation battle, int version) =>
        new(
            battle.Tick,
            battle
                .Ships.Select(ship => new ShipFrame(
                    ship.Id,
                    ship.Fleet,
                    Coordinates.From(ship.Motion.Position),
                    Coordinates.From(ship.Motion.Velocity),
                    ship.Motion.Heading,
                    version >= 2 && ship.Systems is ShipSystems systems
                        ? new SystemsFrame(
                            systems.Hull,
                            systems.Energy,
                            systems.Rounds,
                            Enum.GetValues<ArmorZone>().Select(systems.Armor).ToArray()
                        )
                        : null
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
    float Heading,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        SystemsFrame? Systems = null
);

internal sealed record SystemsFrame(float Hull, float Energy, int Rounds, float[] Armor);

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
    int ShipCollisions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Outcome = null
);

internal sealed record RunReplay(
    Guid Id,
    int ReplayVersion,
    string ScenarioId,
    int ScenarioVersion,
    string SimulationBuild,
    int TicksPerSecond,
    ReplayFrame[] Frames,
    List<ContactEvent> Contacts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Outcome = null
);

internal sealed record RecordedRun(RunSummary Summary, RunReplay Replay);
