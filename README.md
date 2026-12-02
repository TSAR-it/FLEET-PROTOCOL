# FLEET PROTOCOL

Unity 2D project. Open the repository root in Unity Hub with the editor version
recorded in `ProjectSettings/ProjectVersion.txt` and install the Web Build Support
module for that version.

## Project layout

- `Assets/Scenes/` holds game scenes.
- `Assets/Settings/` holds shared input and rendering configuration.
- `Assets/Editor/Build/` holds the WebGL build entry point.
- `Packages/` and `ProjectSettings/` hold the Unity dependency and project configuration.
- `.github/workflows/` holds GitHub Actions workflows.

Keep new game code and assets together by feature under `Assets/`. Move or rename
assets through the Unity Project window so their `.meta` files and references move
with them. Keep editor-only scripts in an `Editor/` folder. Design and production
documents live in the project's shared Google Drive folder.

## Code checks

With the .NET 10 SDK installed, run these from the repository root.

```sh
dotnet tool restore
dotnet csharpier format Assets Packages
dotnet csharpier check Assets Packages
actionlint
```

CSharpier formats Unity C# sources, actionlint checks GitHub Actions, and Unity's
`Assets/Default.ruleset` treats selected C# compiler diagnostics as errors.

## WebGL

Pull requests run the code checks. Pushes to `main` and manual runs on `main`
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
