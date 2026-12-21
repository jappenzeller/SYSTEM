# Prompt: slice 1 client — fix the WebGL link by removing com.unity.ai.inference

Date: 2026-12-21
Original prompt: `.claude/prompts/2026-12-21-slice1-client.md` (all its rules still apply)
Previous report: `.claude/reports/2026-12-21-slice1-client-report.md`
Report to: `.claude/reports/2026-12-21-slice1-client-webgl-fix-report.md`

## Background

`BuildWeb` failed at the Emscripten link: `libAppUITextMateLib.a` from `com.unity.dt.app-ui` 2.3.3 needs embind symbols that Unity 6000.7.1f1's toolchain doesn't provide. In `client/Packages/packages-lock.json`, the only package that depends on `com.unity.dt.app-ui` is `com.unity.ai.inference` 2.6.1 (depth 0, added by the project template). `com.unity.ai.assistant` 2.23.0-pre.2 does not list `ai.inference` or `app-ui` among its dependencies. SYSTEM has no runtime ML, so `ai.inference` (Sentis) isn't needed.

Decision (Jim): remove `com.unity.ai.inference`. Keep `com.unity.ai.assistant` (Assistant + Unity MCP).

## Steps

1. Confirm the editor is closed (lockfile check, as before).
2. Remove `com.unity.ai.inference` from `client/Packages/manifest.json`. Don't add `com.unity.dt.app-ui` back by hand.
3. Run the compile check in batch mode. It must finish with 0 errors. Check that `com.unity.dt.app-ui` and `com.unity.ai.inference` are gone from `packages-lock.json`.
   - If `com.unity.ai.assistant` now fails to compile, or `app-ui` is still pulled in by another package, stop and report which package and why. Don't try further fixes.
4. Run `BuildWeb`. It must finish with no errors. Record build time and the size of `client/Builds/Web`.
5. Continue with the original prompt's step 8: commit and push. Include both prompts and both reports. Do not stage `.vscode/settings.json`.
   - Subject: `Slice 1: Unity 6.7 client (connect, join, move)`

## Report

Write `.claude/reports/2026-12-21-slice1-client-webgl-fix-report.md` with: the manifest change, the packages that disappeared from the lock file, compile check result, `BuildWeb` result (time, size, warnings worth knowing), and commit hashes with push output. Point to the first report for Jim's check 4 and 5 instructions; update them only if something changed.

In chat, give a 3-line summary only: WebGL built yes/no, pushed yes/no, anything Jim must do.
