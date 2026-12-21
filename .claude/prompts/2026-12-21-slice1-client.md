# Prompt: slice 1, part 2 — Unity 6.7 client

Date: 2026-12-21
Design: `design/slice-1-identity-position.md` (client section; source of truth)
Earlier reports: `.claude/reports/2026-12-20-slice1-server-bots-report.md` ("For the Unity prompt" section), `.claude/reports/2026-12-20-slice1-join-report.md`
Report to: `.claude/reports/2026-12-21-slice1-client-report.md`

## Background

The server (`server/`, database `system` on the local 2.19.0 server) and the bots (`bots/`) are done. Players are created only by `join(name)`; `set_name` renames; `update_position(Vec3, Quat)` moves. Positions are world-local, sphere center at the origin, +Y is the north pole, radius 300, players at radius 301. Bot rotations use Unity's convention.

Jim created the Unity project in Hub at `client/` with Unity **6000.7.1f1**, template Universal 3D, linked to the String Tech org, with the AI Assistant (`com.unity.ai.assistant` 2.23.0-pre.2, which includes Unity MCP). It contains only `SampleScene`. It is not yet tracked in git.

## Rules

- Check every SpacetimeDB API against 2.19.0 (the official `unity.mdc` guide from the 2.19 `chat-console-cs` template, the SDK source, the generated bindings). Don't copy from `../SYSTEM-legacy`.
- Enter Play Mode runs with domain reload off (6.7 default). No mutable static state. If a static is unavoidable, reset it with `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`.
- No singleton enforcement or duplicate-destroy code. One bootstrap object in the scene owns the connection and hands references to the rest.
- Logic in scripts. Build the scene with an editor script, not by hand-editing scene YAML.
- The Unity editor must be closed while you run Unity in batch mode. Check that `client/Temp/UnityLockfile` is absent or not locked first; if the project is open, stop and ask Jim to close it.
- Unity executable: `C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe`. Always pass `-batchmode -quit -projectPath <repo>/client -logFile <file>` and check the log for errors.
- Don't touch `server/` (no publishes in this prompt), `spec/`, research folders, or `.vscode/`.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

### 1. Git hygiene for the Unity project

Add to the root `.gitignore`: `client/*.csproj`, `client/*.sln`, `client/*.slnx`, `client/.vs/`, `client/.utmp/`, and anything else Unity generates that the existing `[Ll]ibrary/`, `[Tt]emp/`, `[Ll]ogs/`, `[Uu]ser[Ss]ettings/`, `[Bb]uild*/` rules don't already cover. Confirm with `git status` that only `Assets/`, `Packages/` and `ProjectSettings/` under `client/` would be tracked.

### 2. SpacetimeDB Unity SDK

- Add the Unity SDK to `client/Packages/manifest.json` by git URL **pinned to tag `v2.19.0`**. Confirm the exact repo URL and that the tag exists before using it (the earlier report suggests `https://github.com/clockworklabs/com.clockworklabs.spacetimedbsdk.git#v2.19.0`).
- Enable the `client/` line in `scripts/generate-bindings.ps1`, output `client/Assets/Scripts/module_bindings`, namespace `SpacetimeDB.Types`. Run the script; confirm the bots' bindings are unchanged.

### 3. Project settings

- Player settings: company `String Tech`, product `SYSTEM`. WebGL: compression off or Gzip with decompression fallback on, so a plain local static server works. Run in background on.
- Enter Play Mode options: leave the 6.7 default (domain reload off).
- Input System as the active input handler.

### 4. Scripts (`client/Assets/Scripts/`, one assembly definition `System.Client`)

- `Bootstrap` (MonoBehaviour, in the scene): owns the `DbConnection`.
  - Config fields: server URL (default `http://127.0.0.1:3000`), database (default `system`).
  - Token: read from `PlayerPrefs` key `spacetime.token`; connect with it, or with no token the first time. Save the token from `OnConnect`.
  - Subscribes to `player` with the typed query builder.
  - Calls `FrameTick()` every frame on the main thread.
  - Disconnects cleanly on destroy and on application quit.
  - Exposes the connection, the local identity and a "subscription applied" signal to the other components (plain C# events or a small service object; no statics).
- `PlayerRegistry`: listens to `player` insert/update/delete. Creates a capsule per **online** row (hides offline rows, removes deleted ones). The local player's capsule gets `LocalPlayerController`; the others get `RemotePlayerView`.
- `LocalPlayerController`: WASD moves along the sphere surface at 10 units/s, keeping radius 301 and up along the surface normal. Mouse X turns around the surface normal. Sends `update_position` at most 10 times per second and only while moving or turning. Rotation in Unity's convention (same as the bots).
- `RemotePlayerView`: moves toward the latest server position and rotation each frame (simple exponential smoothing).
- `CameraFollow`: third person, behind and above the local player, up vector along the surface normal.
- `JoinPanel` (UI Toolkit or uGUI, whichever is simpler in 6.7): shown only when the subscription is applied and the local identity has no row. A name field and a Join button calling `join(name)`. Shows the server's error text on failure (e.g. name taken). Hidden once the local row exists.
- A small status label: connection state, local name, number of online players.

### 5. Scene (editor script)

- `Assets/Editor/SceneBuilder.cs` with a menu item and a static method callable by `-executeMethod`.
- It creates `Assets/Scenes/World.unity`: a sphere of radius 300 at the origin with a plain URP lit material, the directional light, the global volume, the camera with `CameraFollow`, the `Bootstrap` object with `PlayerRegistry`, and the UI.
- Sets `World` as the only scene in the build settings. Delete `SampleScene`.
- Run it in batch mode.

### 6. Build

- `Assets/Editor/BuildScript.cs` with `BuildWeb` (WebGL to `client/Builds/Web`) and `BuildWindows` (to `client/Builds/Windows`).
- Run a compile check in batch mode, then `BuildWeb`. Both must finish with no errors in the log. Record build time and output size.
- Don't run `BuildWindows` unless `BuildWeb` fails in a way that needs comparison.

### 7. Hand-off checks for Jim (don't run them yourself)

Checks 4 and 5 from the design need someone watching the screen. In the report, write step-by-step instructions for Jim:
- how to start Bot1 and Bot2 (`bots/`, existing token files);
- check 4: open `client/` in the editor, open `World`, press Play, join with a name, walk; what he should see; the SQL query that shows his row and its position changing;
- check 5: how to serve `client/Builds/Web` locally (pick a method that needs nothing extra installed, e.g. `python -m http.server` if Python exists, otherwise `dotnet`-based or Unity's own Build and Run), which URL to open, and what he should see.
- Note that the editor and the WebGL build use different `PlayerPrefs`, so they will be two different players.

### 8. Commit and push

Only if steps 1–6 succeeded:
- Commit `client/` (tracked parts only), `.gitignore`, `scripts/generate-bindings.ps1`, and this prompt. Do not stage `.vscode/settings.json`.
  - Subject: `Slice 1: Unity 6.7 client (connect, join, move)`
- Write the report, commit it, push.

## Report

Write `.claude/reports/2026-12-21-slice1-client-report.md` with:
- SDK package URL and tag, how it was verified.
- Every 2.19 or Unity 6.7 API point that differed from this prompt or the design, and what you did.
- Script list with line counts, and how components get their references (no statics).
- Batch-mode log results: errors (should be none) and warnings worth knowing.
- WebGL build time and size.
- Jim's step-by-step instructions for checks 4 and 5 (step 7).
- Commit hashes and push output.

In chat, give a 3-line summary only: built yes/no, pushed yes/no, anything Jim must do before the checks.
