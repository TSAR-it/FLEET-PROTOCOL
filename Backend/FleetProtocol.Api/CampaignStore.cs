using System.Text.Json;
using FleetProtocol.Simulation;
using Npgsql;
using NpgsqlTypes;

namespace FleetProtocol.Api;

internal sealed class CampaignStore(NpgsqlDataSource dataSource)
{
    private const int SimulationBudget = 2 * 60 * 60 * BattleSimulation.TicksPerSecond;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        IncludeFields = true,
        IgnoreReadOnlyProperties = true,
    };

    private readonly FleetCatalog catalog = LoadResource<FleetCatalog>("fleet.json");
    private readonly GalaxyMap galaxy = LoadResource<GalaxyMap>("galaxy.json");

    internal async Task<CampaignView> CreateAsync(Guid id, CancellationToken cancellationToken)
    {
        var starting = new Campaign(catalog: catalog, galaxy: galaxy);
        await using var insert = dataSource.CreateCommand(
            """
            INSERT INTO fleet_campaigns (id, revision, state)
            VALUES (@id, 0, @state)
            ON CONFLICT (id) DO NOTHING
            """
        );
        insert.Parameters.AddWithValue("id", id);
        AddJson(insert, "state", starting.Snapshot());
        if (await insert.ExecuteNonQueryAsync(cancellationToken) == 1)
            return View(id, 0, starting);
        return await FindAsync(id, cancellationToken)
            ?? throw new InvalidOperationException("The saved campaign disappeared.");
    }

    internal async Task<CampaignView?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT revision, state FROM fleet_campaigns WHERE id = @id"
        );
        command.Parameters.AddWithValue("id", id);
        await using var rows = await command.ExecuteReaderAsync(cancellationToken);
        return await rows.ReadAsync(cancellationToken)
            ? View(id, rows.GetInt32(0), FromState(rows.GetString(1)))
            : null;
    }

    internal async Task<IResult> ApplyAsync(
        Guid id,
        CampaignOrder order,
        CancellationToken cancellationToken
    )
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT revision, state FROM fleet_campaigns WHERE id = @id FOR UPDATE",
            connection,
            transaction
        );
        command.Parameters.AddWithValue("id", id);
        int revision;
        string state;
        await using (var rows = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await rows.ReadAsync(cancellationToken))
                return Results.NotFound();
            revision = rows.GetInt32(0);
            state = rows.GetString(1);
        }

        command.Parameters.AddWithValue("request", order.RequestId);
        AddJson(command, "intent", order);
        command.CommandText = """
            SELECT intent = @intent, result FROM fleet_campaign_orders
            WHERE campaign_id = @id AND request_id = @request
            """;
        await using (var rows = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await rows.ReadAsync(cancellationToken))
                return rows.GetBoolean(0)
                    ? Results.Text(rows.GetString(1), "application/json")
                    : Results.Conflict(
                        new { error = "Request ID already used for a different order." }
                    );
        }
        if (revision != order.ExpectedRevision)
            return Results.Conflict(new { revision, error = "Campaign revision changed." });

        Campaign campaign = FromState(state);
        string error = Apply(campaign, order, cancellationToken);
        if (error.Length != 0)
            return Results.BadRequest(new { error });

        int next = checked(revision + 1);
        var view = View(id, next, campaign);
        command.Parameters.AddWithValue("revision", next);
        AddJson(command, "state", campaign.Snapshot());
        AddJson(command, "result", view);
        command.CommandText = """
            UPDATE fleet_campaigns SET state = @state, revision = @revision WHERE id = @id;
            INSERT INTO fleet_campaign_orders (campaign_id, request_id, revision, intent, result)
            VALUES (@id, @request, @revision, @intent, @result)
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(view);
    }

    private static string Apply(
        Campaign campaign,
        CampaignOrder order,
        CancellationToken cancellationToken
    ) =>
        order.Action switch
        {
            "buy" when order.Model is not null => campaign.BuyShip(order.Model),
            "deploy" when order.Deployed.HasValue => campaign.SetDeployed(
                order.ShipId,
                order.Deployed.Value
            ),
            "flagship" => campaign.SetFlagship(order.ShipId),
            "repair" => campaign.RepairShip(order.ShipId),
            "supply" => campaign.Resupply(order.ShipId),
            "module-buy" when order.Model is not null => campaign.BuyModule(
                order.ShipId,
                order.Model
            ),
            "module-equip" when order.Model is not null => campaign.EquipModule(
                order.ShipId,
                order.Model
            ),
            "doctrine"
                when order.Source is not null && order.Slot is >= 0 and < Campaign.DoctrineSlots =>
                campaign.SaveGraphSource(
                    order.Slot,
                    order.Source,
                    campaign.PositionsAt(order.Slot)
                ),
            "faction" when order.Model is not null && campaign.DeclareFaction(order.Model) => "",
            "capture"
                when order.SystemId is not null
                    && campaign.PlanGalaxySortie(order.SystemId, GalaxyOperation.Capture) => "",
            "liberate"
                when order.SystemId is not null
                    && campaign.PlanGalaxySortie(order.SystemId, GalaxyOperation.Liberate) => "",
            "raid"
                when order.SystemId is not null
                    && campaign.PlanGalaxySortie(order.SystemId, GalaxyOperation.Raid) => "",
            "production-wait" when campaign.WaitForProduction() => "",
            "sortie" => ResolveSortie(campaign, cancellationToken),
            _ => "Invalid or unavailable campaign order.",
        };

    private static string ResolveSortie(Campaign campaign, CancellationToken cancellationToken)
    {
        if (!campaign.CanLaunch)
            return campaign.LaunchBlocker;

        var battle = campaign.LaunchFleet();
        for (int step = 0; step < SimulationBudget && !battle.IsComplete; step++)
        {
            if ((step & 127) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            battle.Step();
        }
        return campaign.Settle(battle) ? "" : "The operation needs an interactive session.";
    }

    private Campaign FromState(string state) =>
        new(
            JsonSerializer.Deserialize<CampaignSave>(state, Json)
                ?? throw new InvalidOperationException("Missing campaign state."),
            catalog,
            galaxy
        );

    private static CampaignView View(Guid id, int revision, Campaign campaign) =>
        new(
            id,
            revision,
            campaign.OperationIndex,
            campaign.Current?.Name,
            campaign.Credits,
            campaign.Rank,
            campaign.Faction,
            campaign.Flagship,
            campaign
                .Fleet.Select(ship => new OwnedHull(
                    ship.id,
                    ship.variant,
                    ship.hull,
                    ship.rounds,
                    ship.weapon,
                    ship.deployed
                ))
                .ToArray(),
            campaign.LastReport
        );

    private static T LoadResource<T>(string name)
    {
        using var stream = typeof(CampaignStore).Assembly.GetManifestResourceStream(
            "FleetProtocol.Api." + name
        ) ?? throw new InvalidOperationException("Missing content " + name);
        return JsonSerializer.Deserialize<T>(stream, Json)
            ?? throw new InvalidOperationException("Invalid content " + name);
    }

    private static void AddJson<T>(NpgsqlCommand command, string name, T value) =>
        command.Parameters.AddWithValue(
            name,
            NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(value, Json)
        );
}

internal sealed record CampaignOrder(
    Guid RequestId,
    int ExpectedRevision,
    string Action,
    int ShipId,
    string? Model,
    bool? Deployed,
    int Slot,
    string? Source,
    string? SystemId
);

internal sealed record OwnedHull(
    int Id,
    string Model,
    int Hull,
    int Rounds,
    string Weapon,
    bool Deployed
);

internal sealed record CampaignView(
    Guid Id,
    int Revision,
    int Operation,
    string? Objective,
    int Credits,
    string Rank,
    string Faction,
    int Flagship,
    OwnedHull[] Fleet,
    string LastReport
);
