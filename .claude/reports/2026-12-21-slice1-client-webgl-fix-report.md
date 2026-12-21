# Report: slice 1 client — WebGL link fix (remove com.unity.ai.inference)

Date: 2026-12-21
Prompt: `.claude/prompts/2026-12-21-slice1-client-webgl-fix.md`
Previous report: `.claude/reports/2026-12-21-slice1-client-report.md`, which has Jim's instructions for checks 4 and 5.

**Result: the WebGL build succeeds. Committed `6c59ddb` and pushed.**

## Manifest change

I removed one line from `client/Packages/manifest.json`:

```
-    "com.unity.ai.inference": "2.6.1",
```

`com.unity.ai.assistant` 2.23.0-pre.2 stays. I didn't add `com.unity.dt.app-ui` back by hand.

## Packages that left `packages-lock.json`

I compared the lock file before and after the change:

- `com.unity.ai.inference` 2.6.1
- `com.unity.dt.app-ui` 2.3.3

Nothing was added. Unity's package manager went from 67 registered packages to 65, and `Library/PackageCache` no longer has either package, including `libAppUITextMateLib.a`.

## Compile check

- Log: `07-compile-noinference.log`.
- 27 s, exit 0, 0 `error CS`.
- `Unity.AI.Assistant.Editor.dll`, `Unity.AI.MCP.Editor.dll`, `Unity.AI.MCP.Runtime.dll` and `System.Client.dll` are all in `Library/ScriptAssemblies`. The AI Assistant and Unity MCP still compile without `ai.inference` and `app-ui`.
- The early part of the log still shows `Unity.AppUI.*` assemblies being compiled. That was the stale package state Unity loaded at startup; it then re-resolved to 65 packages.

## `BuildWeb`

- Log: `08-buildweb.log`.
- **Succeeded** in 254.0 s (wall clock for the batch run: about 4.5 min). 0 errors and 0 build-report warnings. The report gives 52.8 MB.
- `client/Builds/Web` is 53 MB:

  | File | Size |
  |---|---|
  | `Build/Web.wasm` | 44.5 MB |
  | `Build/Web.data` | 10.5 MB |
  | `Build/Web.framework.js` | 353 KB |
  | `Build/Web.loader.js` | 28 KB |
  | `index.html` and `TemplateData/` | about 25 KB |

  Compression is off, as set in the first prompt, so the files are large but any static server can host them.
- Toolchain warnings worth knowing. All come from Unity's WebGL toolchain defaults, not from our code:
  - `emcc: warning: -sASYNCIFY=2 (JSPI) is still experimental`
  - `lib_webgpu.js` `#warning` lines about Firefox before 149 and 152 with WebGPU
  - `$stackTrace` is deprecated
  - `'$jspiPromising' depends on internal symbol '$getWasmTableEntry'`
- The roughly 150 Sentis shader warnings from the first build are gone along with `ai.inference`.

## Other changes

- **`.gitignore`:** the WebGL build copies Burst output into `client/Data/Plugins/` (`lib_burst_generated.cpp` and `.wasm`, 293 KB). It's generated, so I added `client/Data/` to `.gitignore` in the report commit. It wasn't committed.
- **First report:** it now has a pointer to this one at the top. Its hand-off steps for checks 4 and 5 are unchanged and still apply:
  - The server isn't running; start it with `spacetime start`.
  - The editor's active platform is WebGL, from the batch builds.
  - `Builds/Web` now exists, so for check 5, step 1 (the build) can be skipped. Go straight to `python -m http.server 8080` in `client/Builds/Web`.

## Commits and push

- `6c59ddb` Slice 1: Unity 6.7 client (connect, join, move). 131 files:
  - `client/Assets`, `client/Packages` and `client/ProjectSettings`
  - `.gitignore` and `scripts/generate-bindings.ps1`
  - both prompts and the first report
  - `.vscode/settings.json` was not staged.

  ```
  To github.com:jappenzeller/SYSTEM.git
     de101c3..6c59ddb  main -> main
  ```

- The report commit follows: this file plus the `client/Data/` ignore line.
