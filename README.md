# FLEET PROTOCOL

Unity 2D project. Open the repository root in Unity Hub with the editor version
recorded in `ProjectSettings/ProjectVersion.txt` and install the Web Build Support
module for that version.

## Builds and updates

- [Development notes](DEVNOTES.md)
- [News](NEWS.md)
- [Play in a browser](http://194.67.101.209:8090/)
- [WebGL builds](https://github.com/TSAR-it/FLEET-PROTOCOL/releases)
- [Public project repository](https://github.com/TSAR-it/FLEET-PROTOCOL-PUBLIC)

Publish player-facing notes and news in both repositories. Attach verified
WebGL ZIP archives to the matching GitHub Release in each repository.

## Offline campaign draft

The campaign opens on the 512-system starmap. **Флот** configures the launch
roster, flagship, formation lane, and installed weapon. **Верфь** buys hulls
from the Liore selection, buys replacement weapons, repairs armor and hull, and
replenishes ammunition. **FPGraph** builds the primary and two reserve
doctrines with movable blocks and connections. Connect each condition's
yes and no outputs, then save. **Карта** returns to the operation briefing. Victory or a successful
strategic objective advances the campaign toward the final faction choice.

In **Флот → Шаблоны флота**, save a fleet recipe to reuse in any offline
slot. Review the quote before commissioning missing hulls, weapons or
ammunition. Campaigns keep their own ships and balances.

The game stores campaign progress and up to 24 recent battles in this
browser. Open **Архив** to choose a battle. The replay starts with global visibility and supports historical
ship perspectives, pausing and seeking. It reconstructs the recorded
starting configuration with the matching simulation version. **Полигон**
loads the equipped fleet and its saved doctrines for free practice. Start,
pause, step one tick, or change the speed without spending campaign resources.
**Диагностика P0** opens the original instrumented range.


Campaign operations can have a strategic result independent of the fleet
outcome. Defend Kil against hostile landings, escort the convoy to its warp
zone, or occupy Terrace only after a fleet victory and all inhabited-site
landings. Captured systems remain marked on the starmap after reload.

## P0 flight range

Open `Assets/Scenes/Range.unity` in Unity and press Play. The range runs a fixed
eight-second scenario with two fleets, physical projectiles, and a contact log.
Use the restart button to repeat the run.

The same scenario runs without Unity from the repository root.

```sh
dotnet build Simulation/FleetProtocol.Simulation --configuration Release
dotnet test Simulation/FleetProtocol.Simulation.Tests --configuration Release
dotnet run --project Simulation/FleetProtocol.Range -- 240
```

The prototype follows GDD 1.0 sections 16, 18, and 43–46. The simulation owns its
30 Hz clock. It applies thrust, sweeps circles through the tick, resolves contacts
in time order, and integrates the remaining time. Exact ties use stable IDs,
with ship collisions before projectile contacts. Positions, masses, and energy
use normalized game units. Heading is measured in radians. A repeat on the same
build uses the same inputs and produces the same event sequence.

The range uses authored observations to exercise interception and records
contact energy as telemetry. Damage, armor, fog of war, and victory conditions
belong to the next combat slice. FPGraph and the galaxy campaign follow the
GDD milestones.

## P1 tactical battle

Select **Бой P1** in the range scene. The blue flagship provides the enemy
observation feed. Ships spend reactor and battery power, consume ammunition,
take directional armor and hull damage, and may fall back to their own warp
zone. The battle ends through destruction or departure. Select **Полигон P0**
to repeat the original diagnostic.

```sh
dotnet run --project Simulation/FleetProtocol.Range -- --skirmish
```

The P1 scenario uses preset fleets and provisional balance values. The backend
API currently records P0. The P1 scenario runs locally in the game and runner.

The telemetry panel lets the player switch observation to a ship with a
two-way radio path to the flagship. Radar estimates include an uncertainty
area and refresh once per second. The map and log show observed ship
destruction and warp departures. After flagship destruction the battle continues under doctrine with a
read-only global view. The player can see the available observations of any
surviving ship from either side.

## Fleet catalog

Regenerate the playable Liore selection from the project ship catalog.

```sh
python3 Tools/import_fleet_catalog.py FLEET_PROTOCOL_Ships_v2.3.json
```

Campaign prices use one draft credit for each started thousand catalog
credits. Hull, armor, mass, and ammunition values use the simulation's
normalized scale. The starting fleet retains its inherited ships and
has a gifted frigate in reserve.

## Operation preparation

The diagnostic **Бой P1** offers two doctrine presets and a flagship fitting.
The campaign briefing uses the saved block diagram and the
equipped fleet. Select **Начать операцию** to deploy. The combat log records the selected graph node and order
when a ship changes its decision. After the battle, **Подготовка** returns to
the setup screen.

The internal FPGraph format uses one entry, named nodes, `if … then … else …`
branches, and `advance`, `engage <distance>`, `hold`, and `withdraw` actions.
Conditions read identified contacts, a ship's own ammunition count, and hull
percentage. The validator rejects unknown references, cycles and invalid
arguments before the run. The fitting screen validates rank, functional type,
placement and mounting against the selected catalog slot. A compatible gun
changes energy consumption and its associated ammunition.

To validate or refresh the tactical resources from a matching source pair:

```sh
python3 Tools/import_range_art.py FLEET_PROTOCOL_Ships_v2.3.json FLEET_PROTOCOL_Game_Sprites_v1.zip --audit-only
```

Omit `--audit-only` to regenerate the four P1 hulls, visual marker, roster,
and flagship refit data.

## Project layout

- `Assets/Scenes/` holds game scenes.
- `Assets/Simulation/` holds the Unity-independent simulation source.
- `Assets/Range/` holds the Unity presentation of the P0 scenario.
- `Simulation/` holds the standalone .NET build, runner, and tests.
- `Assets/Settings/` holds shared input and rendering configuration.
- `Assets/Editor/Build/` holds the WebGL build entry point.
- `Packages/` and `ProjectSettings/` hold the Unity dependency and project configuration.
- `.github/workflows/` holds GitHub Actions workflows.

Keep new game code and assets together by feature under `Assets/`. Move or rename
assets through the Unity Project window so their `.meta` files and references move
with them. Keep editor-only scripts in an `Editor/` folder. Design and production
documents live in the project's shared Google Drive folder.

## Backend

See [the backend guide](Backend/README.md) to start the PostgreSQL replay API.

## Code checks

With the .NET 10 SDK installed, run these from the repository root.

```sh
dotnet tool restore
dotnet csharpier format Assets Packages Simulation Backend
dotnet csharpier check Assets Packages Simulation Backend
actionlint
```

CSharpier formats Unity C# sources, actionlint checks GitHub Actions, and Unity's
`Assets/Default.ruleset` treats selected C# compiler diagnostics as errors.

## WebGL

The [preview server](http://194.67.101.209:8090/) automatically installs
published archives from the public repository. See the [deployment guide](Deploy/WebGL/README.md)
for the release format, systemd services, and build metadata route.

Pull requests and pushes to `draft` run the code checks and headless simulation tests.
Pushes to `main` and manual runs on `main`
also build the enabled Unity scenes, upload the `FleetProtocol-WebGL` artifact,
and deploy the same build to GitHub Pages after the checks pass.

Configure Pages to use GitHub Actions and set `UNITY_EMAIL` and `UNITY_PASSWORD`
as repository Actions secrets. For Unity Personal, also set `UNITY_LICENSE`.
For a serial-based plan, set `UNITY_SERIAL`. Follow the
[GameCI activation guide](https://game.ci/docs/github/activation/) for the specific
license type.

To build locally, set `UNITY_EDITOR` to the Unity executable and run from the
repository root with the Unity Editor closed.

```sh
"$UNITY_EDITOR" -batchmode -nographics -quit -projectPath "$PWD" \
  -buildTarget WebGL -executeMethod FleetProtocol.Editor.WebGLBuild.Run -logFile -
python3 -m http.server 8000 --directory Build/WebGL/FleetProtocol
```

Open `http://localhost:8000` while the server is running.

On a workstation with limited RAM, put Unity and its build workers in one
systemd scope. This profile caps the build at 4,500 MiB of RAM and 350 MiB of
swap. Check the memory available to other applications before starting.

```sh
systemd-run --user --scope --unit=fleet-webgl-build \
  -p MemoryHigh=4100M -p MemoryMax=4500M -p MemorySwapMax=350M \
  env DOTNET_PROCESSOR_COUNT=3 "$UNITY_EDITOR" -batchmode -nographics -quit \
  -job-worker-count 2 -projectPath "$PWD" -buildTarget WebGL -fleetPreview \
  -executeMethod FleetProtocol.Editor.WebGLBuild.Run -logFile -
```

Wait for Unity to finish before starting the browser smoke test on the same
workstation.

