# Report: slice 1 — acceptance checks 4 and 5

Date: 2026-12-21
Prompt: `.claude/prompts/2026-12-21-slice1-checks-4-5.md`
Design: `design/slice-1-identity-position.md`, acceptance checks 4 and 5

**Result: check 4 passed and check 5 passed.** One usability issue to fix: the mouse cursor stays visible while you play (see "Not as expected").

## Processes

| Process | Task | PIDs | Stopped |
|---|---|---|---|
| SpacetimeDB server (`spacetime start --non-interactive`) | `bz2nqg6qg` | `spacetime.exe` 66308, `spacetimedb-cli.exe` 64984, `spacetimedb-standalone.exe` 31992 | No, left running as the prompt asks |
| Bot1, first attempt | `bnljobsex` | n/a | Exited at build time (see "Not as expected") |
| Bot1 (`dotnet run --no-build`) | `blp0u5a9j` | `dotnet.exe` 19244, `SystemBots.exe` 67960 | Yes |
| Bot2 | `bwq2uhx7x` | `dotnet.exe` 79508, `SystemBots.exe` 21328 | Yes |
| WebGL static server (`python -m http.server 8080`) | `bimc5mcez` | `python.exe` 67764 | Yes |

After cleanup, `Get-Process` finds none of 19244, 67960, 79508, 21328 or 67764, and port 8080 no longer answers. 31992 (the server) is still running.

## Setup

### Step 1: server

The server came up in about 1 s.

```
 name            | online
 (some = "Bot2") | false
 (some = "Bot3") | false
 (some = "Bot1") | false
```

### Step 2: bots

```
[Bot1] Connected as identity C20094C5...12F9.
[Bot1] Player row found. Name: Bot1. Position: (-29.91, 270.37, 128.86).
[Bot1] Online (2): Bot1, Bot2
[Bot2] Connected as identity C20001C0...7914.
[Bot2] Player row found. Name: Bot2. Position: (-147.30, 199.40, -170.72).
[Bot2] Online (2): Bot1, Bot2
```

SQL showed Bot1 and Bot2 `online = true`, and Bot3 `false`.

### Step 3: WebGL server

- `GET http://localhost:8080/` returns 200 (6,349 bytes, `index.html`).
- `GET /Build/Web.wasm` returns 200 with `application/wasm`.

## Check 4: Unity editor Play Mode — PASS

**Jim's report:** "I logged in as superstringman and followed the blue capsule around, worked perfectly." The only issue was the visible cursor.

**Server log:**

```
2026-12-21T22:43:45.585794Z INFO: join ... player c200e2ed91a3d103a772106ba97c028d22b95a33dfc7e30b0eeea28912feb5be joined as 'superstringman' at (8.12, 300.68, 11.28)
```

**SQL**, two queries 5 s apart (17:45:23 and 17:45:28 local). By then Jim had already left Play Mode:

```
 (some = "superstringman") | false | (x = 84.6213, y = 271.37982, z = 98.96072)   (same in both)
 (some = "Bot1")           | true  | (-54.18, 292.66, 44.91)  ->  (-100.73, 279.51, 48.28)
 (some = "Bot2")           | true  | (97.69, 159.19, -236.04) ->  (112.62, 162.55, -226.92)
```

- **Row and name:** there is a row named `superstringman`.
- **Movement:** I couldn't query while he walked, because Play Mode had already stopped. The row still shows he moved:
  - He spawned at (8.12, 300.68, 11.28), 2.3° from the pole, within the 30-unit spawn cap.
  - His last position is at radius 301.000 and 134.2 units of arc from the pole.
  - So `update_position` calls reached the server and kept the radius at 301.
- **Offline after Play Mode:** confirmed. The row is `online = false` and is kept.

## Check 5: WebGL build in the browser — PASS

**Jim's report:** "it worked fine". He had already closed the tab when he reported, and he didn't say separately whether he saw Bot1 and Bot2 moving.

**Server log:**

```
2026-12-21T22:46:20.564147Z INFO: join ... player c2003b0ff2c7a0d49e013bd9f40967a5f2b2bb47f5f2b476185d2cb9875f3f8a joined as 'superstringmanweb' at (-6.46, 300.04, -23.09)
```

**SQL** after the tab was closed:

```
 0xc2003b0f...3f8a | (some = "superstringmanweb") | false | (x = 96.829926, y = 203.86371, z = 199.15962)
```

- **Separate player:** the browser has its own identity (`0xc2003b0f...`), as expected, because `PlayerPrefs` in WebGL is stored apart from the editor's.
- **Spawn:** 23.9 units of arc from the pole, within 30.
- **Movement:** the last position is at radius 301.000 and 248.0 units of arc from the pole, so the browser client sent positions over the WebGL WebSocket path.
- **Messages processed:** the join completed and the client kept sending positions. So the SDK's WebGL message coroutine on `SpacetimeDBNetworkManager` works, along with the `RemoveConnection` handover in `Bootstrap`.
- **Offline after closing the tab:** confirmed, `online = false`.

## Final state

```
 (some = "Bot2")              | false
 (some = "Bot3")              | false
 (some = "superstringman")    | false
 (some = "Bot1")              | false
 (some = "superstringmanweb") | false
```

There are five player rows, all offline and all kept.

## Not as expected

1. **The mouse cursor stays visible during play (both checks).** Jim found it distracting: the cursor moves around the screen while mouse X turns the player.
   - Suggested fix, for a later prompt, since this one doesn't allow code changes: once the local player exists, `LocalPlayerController` sets `Cursor.lockState = CursorLockMode.Locked` and `Cursor.visible = false`.
   - Esc releases it, and a click re-locks it.
   - The cursor should stay unlocked while the join panel is showing, so the name field and button still work.
   - In WebGL, the browser only allows pointer lock after a user gesture, so lock on the first click, not on load.
2. **I couldn't check movement live.** For both checks, Jim had ended the session before I queried, so I couldn't watch a position change between two queries. Movement is shown instead by each row's final position against its spawn point in the server log: 134 and 248 units of arc away. For a stricter run, query while he is still walking.
3. **Bot1's first start failed** with `Error writing to source link file ... Bots.sourcelink.json ... being used by another process`.
   - Cause: two `dotnet run` builds of the same project ran in parallel.
   - Fix: restarted Bot1 with `--no-build`.
   - When starting several bots, build once (`dotnet build -c Release`), then start each with `--no-build`.
4. **Check 5 detail not confirmed:** Jim didn't say whether he saw Bot1 and Bot2 moving in the browser. Check 4 confirms the remote-player view works in the editor.

## Commit

This report only. See the commit that adds this file.
