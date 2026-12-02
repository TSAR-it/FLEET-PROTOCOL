using System;
using FleetProtocol.Simulation;

if (args is ["--skirmish"])
{
    var skirmish = new SkirmishScenario();
    // Bound the diagnostic command, not the battle rules.
    for (int tick = 0; tick < 5400 && skirmish.Outcome == BattleOutcome.InProgress; tick++)
        skirmish.Step();
    Console.WriteLine(
        $"P1: {skirmish.Outcome}, tick {skirmish.Battle.Tick}, evacuated {skirmish.EvacuatedCount}"
    );
    foreach (var ship in skirmish.Battle.Ships)
        Console.WriteLine(
            $"Ship {ship.Id}: {ship.Systems.Hull:F1} hull, {ship.Systems.Rounds} rounds, position {ship.Motion.Position}"
        );
    return skirmish.Outcome == BattleOutcome.InProgress ? 1 : 0;
}

int ticks = 240;
if (args.Length != 0 && (args.Length != 1 || !int.TryParse(args[0], out ticks) || ticks < 0))
{
    Console.Error.WriteLine("Usage: FleetProtocol.Range [non-negative tick count | --skirmish]");
    return 2;
}

var scenario = new RangeScenario();
BattleSimulation battle = scenario.Battle;
Console.WriteLine(
    $"FLEET PROTOCOL / P0 range / {BattleSimulation.TicksPerSecond} ticks per second"
);

for (int tick = 0; tick < ticks; tick++)
{
    scenario.Step();
    foreach (BattleContact contact in battle.Contacts)
    {
        Console.WriteLine(
            FormattableString.Invariant(
                $"tick {battle.Tick - 1:D4}+{contact.TimeInTick:F5} {contact.Kind} {contact.SourceId:D2}->{contact.TargetId:D2} energy {contact.Energy:F2}"
            )
        );
    }
}

foreach (ShipBody ship in battle.Ships)
{
    Console.WriteLine(
        FormattableString.Invariant(
            $"ship {ship.Id:D2} p=({ship.Motion.Position.X:F3},{ship.Motion.Position.Y:F3}) v=({ship.Motion.Velocity.X:F3},{ship.Motion.Velocity.Y:F3})"
        )
    );
}

return 0;
