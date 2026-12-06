# Fleet Protocol backend

The operator API records the fixed 240-tick `range-p0` scenario and runs
`skirmish-p1` to its tactical outcome using the shared simulation. The Unity
build can still run entirely offline. Completed diagnostics store every frame
and contact, independently of future simulation releases.

The trusted campaign API starts from the game's catalog and persists the
server-computed fleet, credits, mission progress and battle result.

## Run locally

Copy the root `.env.example` to `.env`, set a random API token and database
passwords with a separate `openssl rand -hex 32` value for each, and set the file mode to `0600`. Keep the
file outside release archives. Run from the repository root.

```sh
FLEET_BUILD_REVISION="$(git rev-parse HEAD)" docker compose up -d --build
curl -fsS http://127.0.0.1:8086/health/ready
```

Compose binds the API to loopback. PostgreSQL uses only the project network.
The bootstrap password stays in the database container and the API connects
as the non-superuser owner of the Fleet database.
Use an SSH tunnel to reach the remote loopback port. A normal stop or restart
preserves the database volume. Back up PostgreSQL before a schema upgrade.
Readiness returns HTTP 503 when the database or schema is unavailable.

## API

Supply `Authorization: Bearer <operator token>` for each API request. The
health endpoints provide only status codes and need no token.

- `POST /api/v1/runs` takes a request UUID and the scenario ID
  `range-p0` or `skirmish-p1`. Reusing the same UUID returns the stored run.
  A P1 replay includes the outcome, hull, zonal armor, energy, and rounds.
  It returns 201 for a new run and 200 for a repeated matching request. A reused
  request ID with another scenario returns 409. A saturated server returns 429.
- `GET /api/v1/runs/{id}` returns the summary or 404.
- `GET /api/v1/runs/{id}/replay` returns the stored timeline or 404. Position
  and velocity are two-dimensional, headings use radians, and contact time
  is measured in seconds from the start of the indicated tick.

### Campaigns

- `PUT /api/v1/campaigns/{id}` creates a story campaign using the supplied UUID
  or returns the current state of the existing campaign.
- `GET /api/v1/campaigns/{id}` returns the current revision, fleet, credits
  and operation summary.
- `POST /api/v1/campaigns/{id}/orders` accepts a `requestId`,
  `expectedRevision` and `action`. Purchase uses `model`, deployment uses
  `shipId` and `deployed`, and doctrine updates use `slot` and `source`.
  The `sortie` action simulates and settles the current operation on the
  server. Galactic orders `capture`, `raid` and `liberate` use `systemId`.
  Each accepted request advances the revision once. Conflicting revisions
  return 409, and an exact retry returns the original order result.

The replay format is for the completed diagnostic scenario. A future live
battle API needs per-observer projections and access control before serving
snapshots to game clients. The operator token belongs on trusted clients.

## Service boundaries

The game rules live in the shared C# assembly. The API owns scenario selection,
authorization and persistence. PostgreSQL commits the summary and raw versioned
replay together. A replay read returns its stored format directly, so changing
a future serializer does not rewrite a historical payload.

The diagnostic token authorizes one operator. A live deployment with multiple
players will need player identity, per-fleet permissions, and a separate
projection for each observer. Keep the simulation authoritative and generate
projections before any live data reaches clients.
