# Report: slice 1, part 2 — Unity 6.7 client

Date: 2026-12-21
Prompt: `.claude/prompts/2026-12-21-slice1-client.md`

> **Update:** resolved by `.claude/prompts/2026-12-21-slice1-client-webgl-fix.md`. Removing `com.unity.ai.inference` dropped `com.unity.dt.app-ui`, and `BuildWeb` then succeeded. See `.claude/reports/2026-12-21-slice1-client-webgl-fix-report.md`. The rest of this report reflects the state before that fix.

**Result: STOPPED at step 6, before any commit.** Steps 1–5 succeeded and the project compiles with no errors. The WebGL build (`BuildWeb`) fails at the final Emscripten link step. The cause is a prebuilt native library in `com.unity.dt.app-ui`, which the project's Unity AI packages pull in, not our code. The prompt doesn't cover this failure, so I've committed nothing. All work is in the working tree; this report is also uncommitted.

## Blocker: WebGL link failure in `com.unity.dt.app-ui`

```
wasm-ld: error: .../il2cppOutput/build/GameAssembly.a(bindings.cpp.o): undefined symbol: _embind_register_class
  ... _embind_register_class_constructor, _embind_register_class_function,
      _emval_incref, _emval_decref, _emval_new_array, _emval_take_value
emcc: error: '...wasm-ld.exe' ... failed (returned 1)
BuildScript: WebGL Failed in 329.4 s, 58.2 MB reported, 1 errors, 153 warnings
```

### Source

- `bindings.cpp.o` comes from `Library/PackageCache/com.unity.dt.app-ui@289b962ff437/Runtime/Core/Platform/WebGL/Plugins/libAppUITextMateLib.a`. It is the only library in the package cache containing that object.
- That WebGL plugin library uses Emscripten's embind.
- `com.unity.dt.app-ui` resolves to 2.3.3 at depth 1. In `packages-lock.json` it is listed as a dependency of `com.unity.ai.inference` 2.6.1, which requires at least 1.3.6. It is part of the AI Assistant / AI Inference stack that came with the project. Nothing in SYSTEM uses it.
- The registry's latest version of `com.unity.dt.app-ui` is 3.0.1.

### One fix attempt, reverted

- I added `-lembind` to `PlayerSettings.WebGL.emscriptenArgs` and rebuilt.
- The `_embind_register_*` symbols then resolved, but `_emval_take_value` (34 references) and `_emval_as` (6) stayed undefined. That points to the library being compiled against a different Emscripten embind ABI than the one in Unity 6000.7.1f1. A linker flag can't fix that.
- I removed the flag again, and `webGLEmscriptenArgs` is back to empty.
- Logs:
  - `05-buildweb.log`: the second build, with the flag.
  - `06-setup-revert.log`: the revert.

### Options for Jim (not done, because each changes the packages Jim set up)

1. **Pin `com.unity.dt.app-ui` to 3.0.1** in `client/Packages/manifest.json`, then rebuild. This may fix the library. The risk is that the AI Assistant 2.23.0-pre.2 or AI Inference 2.6.1 packages don't compile against 3.x.
2. **Remove `com.unity.ai.inference`** from the manifest, if the AI Assistant / Unity MCP features you need don't depend on it. This removes the only listed dependent of `app-ui`.
3. **Keep the packages and exclude the plugin from WebGL.** The `.meta` file sits in an immutable package, so this needs the package embedded, meaning copied into `client/Packages/`. That's more maintenance.
4. **Report it to Unity** as a 6000.7.1f1 + `com.unity.dt.app-ui` 2.3.3 WebGL link bug, and do the WebGL check (design check 5) later.

My recommendation is to try option 1 first, since it's one line and quick to undo. If the AI packages then fail to compile, try option 2.

## What was done (steps 1–5, plus the build script)

### 1. Git hygiene

Added to the root `.gitignore`:

- `client/*.csproj`, `client/*.sln`, `client/*.slnx`, `client/*.pidb`, `client/*.booproj`, `client/*.svd`, `client/*.pdb`, `client/*.mdb`, `client/*.opendb`, `client/*.VC.db`
- `client/.vs/`, `client/.vscode/`, `client/.idea/`, `client/.utmp/`, `client/.consulo/`
- `client/[Mm]emory[Cc]aptures/`, `client/[Rr]ecordings/`, `client/sysinfo.txt`, `client/crashlytics-build.properties`
- `client/Assets/Plugins/Editor/JetBrains*`, `client/Assets/StreamingAssets/aa*`, `*.unitypackage`

`Library/`, `Temp/`, `Logs/`, `UserSettings/` and `Builds/` were already covered.

`git status --untracked-files=all client` now lists only paths under `client/Assets/`, `client/Packages/` and `client/ProjectSettings/` (128 files). `ProjectSettings/Packages/com.unity.ai.assistant/Settings.json` holds only UI flags, nothing sensitive. `ProjectSettings.asset` holds the Unity Cloud project id and org `string-tech`, which is normal to commit.

### 2. SDK and bindings

- **Package:** `"com.clockworklabs.spacetimedbsdk": "https://github.com/clockworklabs/com.clockworklabs.spacetimedbsdk.git#v2.19.0"`.
- **How I verified it:**
  - `git ls-remote` shows `refs/tags/v2.19.0` at `a47e2ac4552e8fdf94e613e0cd1fa8658c9a8048`.
  - A shallow clone of that tag has `package.json` version `2.19.0`.
  - Unity resolved it to `PackageCache/com.clockworklabs.spacetimedbsdk@a47e2ac4552e`, the same commit.
- **Bindings script:** `scripts/generate-bindings.ps1` now also generates `client/Assets/Scripts/module_bindings`, with the generator's default namespace `SpacetimeDB.Types`.
- **Bot bindings:** `git status bots/` was clean after the run, and `diff -r` shows the bot and client bindings are identical.
- **`.meta` files are safe:** `spacetime generate` leaves files in the output folder that it doesn't write, so Unity's `.meta` files survive later runs. I checked this with a probe file.

### 3. Project settings

These are set by `Assets/Editor/ProjectSetup.cs`, which runs in batch mode and is idempotent.

- Company `String Tech`, product `SYSTEM`, run in background on.
- WebGL compression is `Disabled` (`webGLCompressionFormat: 2`). It had been Brotli with no fallback.
- Left unchanged, because they were already as the prompt wants:
  - Enter Play Mode options: enabled, with domain reload off (`m_EnterPlayModeOptions: 1`).
  - Active input handler: Input System only (`activeInputHandler: 1`).

### 4. Scripts

All runtime scripts are in `client/Assets/Scripts/`, in assembly `System.Client`. The C# namespace is `SystemClient`, so it doesn't shadow `System`.

| File | Lines | Role |
|---|---|---|
| `Bootstrap.cs` | 129 | Owns the `DbConnection`: token in `PlayerPrefs["spacetime.token"]`, `AddQuery(q => q.From.Player())`, `FrameTick()` in `Update`, disconnect once on destroy and on quit |
| `PlayerRegistry.cs` | 117 | Handles `player` insert, update and delete: a capsule per online row, offline rows hidden, deleted rows destroyed. Adds `LocalPlayerController` or `RemotePlayerView` |
| `LocalPlayerController.cs` | 88 | WASD at 10 u/s on the sphere at radius 301, mouse X turns around the normal, `update_position` at most 10 Hz and only while moving or turning. `LookRotation(forward, normal)`, the same convention as the bots |
| `RemotePlayerView.cs` | 28 | Exponential smoothing toward the latest server pose |
| `CameraFollow.cs` | 36 | Third person, behind and above the player, up vector along the surface normal |
| `JoinPanel.cs` | 75 | uGUI panel, shown when the subscription is applied and there is no local row. Calls `join(name)` and shows the server's error text |
| `StatusLabel.cs` | 24 | Shows state, local name and online count |
| `System.Client.asmdef` | 18 | References `com.clockworklabs.spacetimedbsdk`, `Unity.InputSystem` and `UnityEngine.UI` |
| `link.xml` | 6 | Keeps the SDK, BSATN runtime and `System.Client` from being stripped (WebGL/IL2CPP) |

Editor scripts in `client/Assets/Editor/`:

| File | Lines | Role |
|---|---|---|
| `SceneBuilder.cs` | 257 | Menu item `SYSTEM/Build World Scene`, static method `SystemClient.Editor.SceneBuilder.BuildWorldScene` |
| `BuildScript.cs` | 53 | `BuildWeb` (output `Builds/Web`) and `BuildWindows` (output `Builds/Windows/SYSTEM.exe`). Exits with code 1 in batch mode if the build fails |
| `ProjectSetup.cs` | 28 | Player settings (step 3) |

**How components get their references (no statics):**

- `SceneBuilder` assigns private `[SerializeField]` references with `SerializedObject`:
  - Bootstrap → SDK network manager.
  - PlayerRegistry → Bootstrap, CameraFollow and the two materials.
  - JoinPanel and StatusLabel → Bootstrap, PlayerRegistry and their UI elements.
- `Bootstrap` raises plain C# events:
  - `ConnectionBuilt(DbConnection)`: raised in `Start` before the first `FrameTick`, so listeners register their row and reducer callbacks there.
  - `SubscriptionReady`.
- `Bootstrap` also exposes `Connection`, `LocalIdentity`, `SubscriptionApplied`, `State` and `LastError`.
- Listeners subscribe in `Awake`, and every `Awake` runs before `Bootstrap.Start`.
- `PlayerRegistry` passes the connection to `LocalPlayerController.Init` and sets `CameraFollow.Target`.
- Our code has no mutable static state. The only static members are pure helpers and `const` values.

### 5. Scene

- `SceneBuilder` ran in batch mode with exit code 0 and created `Assets/Scenes/World.unity`. It contains:
  - The world sphere, radius 300, with URP Lit `Assets/Materials/World.mat`.
  - A directional light.
  - A global volume using `Assets/Settings/WorldVolumeProfile.asset`, which is the template's `SampleSceneProfile` renamed with its GUID kept.
  - The camera, with `CameraFollow` and URP camera data.
  - `SpacetimeDB Network Manager`.
  - `Bootstrap` with `PlayerRegistry`.
  - An `EventSystem` with `InputSystemUIInputModule`.
  - A canvas with the status label and the join panel.
- `EditorBuildSettings` now lists only `Assets/Scenes/World.unity`. `SampleScene.unity` is deleted.
- I checked the scene file: every serialized reference is set.
- I left the template's `Readme.asset`, `TutorialInfo/` and `InputSystem_Actions.inputactions` in place. The prompt didn't ask to remove them.

### 6. Build

- **Compile check** (`01-compile.log`): exit 0, 0 `error CS`, no C# warnings from `Assets/`. `System.Client.dll` and `Assembly-CSharp-Editor.dll` built.
- **Source generator:** the SDK's analyzer `SpacetimeDB.BSATN.Codegen.dll` is in `System.Client.rsp`, so the `[SpacetimeDB.Type]` codegen runs on the bindings.
- **`BuildWeb`** (`03-buildweb.log`): failed at the WebGL link (see Blocker). It took 329 s to that point. `Builds/Web` holds only a partial output: `Build/Web.data`, 12.8 MB. There is no WebGL build time or size for a successful build.
- **`BuildWindows`:** not run. Its default scripting backend doesn't link `libAppUITextMateLib.a` (a WebGL-only plugin), so it wouldn't tell us anything about this failure.

## 2.19 SDK and Unity 6.7 points that differ from the prompt or design

1. **WebGL needs `SpacetimeDBNetworkManager`.**
   - In WebGL builds, the 2.19 SDK parses network messages in a coroutine. The `DbConnection` constructor starts it on `SpacetimeDBNetworkManager._instance`. With no manager in the scene, a WebGL client would never process a message.
   - So the scene has the SDK's `SpacetimeDBNetworkManager`. It is the SDK's own singleton, and it resets its static itself with `RuntimeInitializeOnLoadMethod(SubsystemRegistration)`.
   - The manager also calls `FrameTick` on every connection it holds. `Bootstrap` calls `networkManager.RemoveConnection(conn)` right after `Build()`, so it alone ticks the connection, as the prompt asks, and nothing ticks twice. The WebGL parsing coroutine keeps running.
2. **WebGL token.** The 2.19 `unity.mdc` warns that without automatic reconnect, a WebGL connection made with a saved token may return a short-lived token in `OnConnect`. So `Bootstrap` saves the token only when there was no saved one.
3. **The official guide's `SpacetimeManager` pattern** uses a static `Instance`, duplicate-destroy and `DontDestroyOnLoad`. I didn't use it, because the prompt forbids singletons. Serialized references and events replace it.
4. **UI is uGUI with legacy `Text` and `InputField`, using the built-in `LegacyRuntime.ttf`.**
   - UI Toolkit runtime needs a theme stylesheet asset.
   - TextMeshPro (part of uGUI 2.x) needs the TMP Essential Resources imported.
   - Legacy uGUI needs no extra assets in batch mode. `DefaultControls` builds the standard hierarchy.
5. **Input** reads `Keyboard.current` and `Mouse.current` directly, with no input actions asset. `InputSystemUIInputModule.AssignDefaultActions()` drives the UI.
6. **SDK package warning, harmless:** the SDK ships a `.meta` for `packages/spacetimedb.bsatn.runtime/2.19.0/lib/net10.0/SpacetimeDB.BSATN.Runtime.dll` without the DLL, so Unity logs "A meta data file exists but its asset ... can't be found". Unity uses the `netstandard2.1` DLL.

## Batch-mode logs

All logs are in `C:\Users\james\AppData\Local\Temp\claude\s\588360081967\scratchpad\unity-logs\`:

- `01-compile.log`: compile check. 66 s (the first run, including package resolution), exit 0, 0 errors.
- `02-scene.log`: `SceneBuilder`. 21 s, exit 0, no errors.
- `03-buildweb.log`: `BuildWeb`, first attempt. Link error.
- `04-setup.log`: `-lembind` applied.
- `05-buildweb.log`: second attempt, with `-lembind`. Different undefined symbols.
- `06-setup-revert.log`: flag removed.

### Warnings worth knowing

- About 150 shader warnings from `com.unity.ai.inference` (Sentis compute and pixel shaders). These come from the AI package, not from us.
- `emcc: warning: -sASYNCIFY=2 (JSPI) is still experimental`, and `lib_webgpu.js` notes about old Firefox versions. These come from Unity's WebGL toolchain defaults.
- URP: "Default Volume Profile has been modified to ensure all overrides are present". The URP preprocess step changes its own default profile at build time.
- Licensing client "Code 404 ... entitlement" lines. These are normal for batch mode and didn't block anything.

## Hand-off instructions for checks 4 and 5

These are ready for when the build is fixed. Check 4 (the editor) doesn't depend on the WebGL fix and can run now.

### Before either check: start the server and the bots

1. **Start the local SpacetimeDB server.** The one from the earlier session is no longer running. In a terminal:

   ```
   spacetime start
   ```

   Leave it running.
2. **Start the bots.** In two more terminals, from `H:\SpaceTime\SYSTEM\bots`:

   ```
   dotnet run -c Release -- --BotName=Bot1 --TokenFile=bot1.token
   dotnet run -c Release -- --BotName=Bot2 --TokenFile=bot2.token
   ```

   Each prints `Player row found. Name: BotN.` and then `Online (2): Bot1, Bot2` every 10 s.

### Check 4: Unity editor Play Mode

1. Open `H:\SpaceTime\SYSTEM\client` in Unity Hub with 6000.7.1f1.
2. The project's active platform is now WebGL, because the batch builds switched it. You can leave it, or switch back to Windows under File > Build Profiles. Either works in Play Mode.
3. Open `Assets/Scenes/World.unity`. If it ever needs rebuilding, use the menu `SYSTEM > Build World Scene`.
4. Press Play. You should see:
   - The grey sphere seen from above the north pole.
   - The status label, top left: `Connected | (not joined) | online: 2`.
   - Two blue capsules (Bot1 and Bot2) walking across the surface.
   - The panel "Enter a name to join SYSTEM".
5. Type a name of 3 to 20 characters (for example `Jim`) and click Join (or press Enter).
   - The panel disappears.
   - An orange capsule appears within 30 units of the pole, and the camera moves behind it.
   - The status shows `Connected | Jim | online: 3`.
   - A taken name such as `Bot1` shows the server's error text, `Name 'Bot1' is already taken`, in red.
6. Walk with WASD and turn by moving the mouse left and right. The capsule stays on the surface and the camera follows.
7. In another terminal, run this twice, a few seconds apart, while walking:

   ```
   spacetime sql system "SELECT name, online, \"position\" FROM player" --server local
   ```

   You should see three rows: `Bot1`, `Bot2` and your name, all `online = true`, with your position changing between the two queries.
8. Stop Play Mode. Your row stays, with `online = false`.
9. Press Play again. You reconnect as the same player: no panel, and the capsule appears where you left it.

### Check 5: WebGL build in the browser (after the build is fixed)

1. Build: in the editor, menu `SYSTEM > Build > Web (WebGL)`. Or in batch mode, with the editor closed:

   ```
   "C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe" -batchmode -quit -projectPath H:\SpaceTime\SYSTEM\client -buildTarget WebGL -executeMethod SystemClient.Editor.BuildScript.BuildWeb -logFile build-web.log
   ```

2. Serve the build. Python 3.11 is installed and compression is off, so a plain static server works:

   ```
   cd H:\SpaceTime\SYSTEM\client\Builds\Web
   python -m http.server 8080
   ```

3. Open `http://localhost:8080/` in Chrome or Edge.
4. You should see the same scene as in the editor. It's a new player, so the join panel shows. Join with a different name than the editor player (for example `JimWeb`) and walk with WASD.
5. Run the SQL query from check 4 twice. `JimWeb` appears as a new row and its position changes.

The editor and the WebGL build keep `PlayerPrefs` in different places: the registry for the editor, and the browser's IndexedDB for WebGL. They get different tokens, so they are **two different players**. Clearing the site's data in the browser creates a new player on the next load.

## Working tree (uncommitted)

```
 M .gitignore
 M scripts/generate-bindings.ps1
?? .claude/prompts/2026-12-21-slice1-client.md
?? .claude/reports/2026-12-21-slice1-client-report.md
?? client/   (128 trackable files under Assets/, Packages/, ProjectSettings/)
```

`.vscode/settings.json` also shows as modified. I didn't touch it, and it won't be staged.

## Commits and push

None. I stopped at step 6 because the WebGL build failed in a way the prompt doesn't cover.
