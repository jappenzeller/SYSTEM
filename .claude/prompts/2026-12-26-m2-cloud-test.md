# Prompt: M2 cloud test deployment

Date: 2026-12-26
**Run after M1a is finished** (part 2 and the charge menu committed).
Design: `design/m2-cloud-test.md` (source of truth). Plan: `design/plan.md` (M2).
Report to: `.claude/reports/YYYY-MM-DD-m2-cloud-test-report.md` (date of the run)

## Scope

Put the current game on the cloud test environment: the module on maincloud `system-test`, the WebGL build on S3/CloudFront with a runtime `config.json`, QAI and four spawns on ECS Fargate. Then start the M1a 24 h check there.

## Rules

- Same as earlier prompts. Reference the old deploy script and Fargate files in tag `pre-upgrade-baseline` (`Scripts/deploy-spacetimedb.ps1`, `SYSTEM-headless-client/aws/`); don't restore them.
- **Secrets:** no tokens, keys or credentials in git. Tokens in `bots/tokens/<env>/` (gitignored) and in Secrets Manager. Redact identities' tokens in the report (identities themselves are fine).
- **Ask Jim before anything that costs money or changes AWS resources** (new or changed ECS services, task definitions, secrets, IAM, S3 bucket settings, CloudFront settings): list what you'll create or change, then wait for his yes. Read-only AWS and SpacetimeDB commands need no ask.
- The test database may be wiped (old 1.1 schema). Local data stays as it is.
- If a step fails in a way this prompt doesn't cover, stop, write the report, and don't commit.

## Steps

1. **Look first (read only).** `spacetime login show` and the owner of maincloud `system-test`; the S3 bucket, CloudFront distribution (origin, behaviors, compression, headers), ECS cluster, ECR repo, secrets and log group from the design's table. Report what exists and what differs from the design. If the CLI doesn't own `system-test`, stop and ask Jim (log in as the owner, or use a new name).

2. **Environments file:** one checked-in file (e.g. `scripts/environments.json`) with server URLs, database names, bucket, distribution, cluster, service and repo names for `local` and `test` (production left as placeholders). No secrets.

3. **Client runtime config:** WebGL fetches `config.json` from the page's folder at start (server URL, database, environment label); a missing or bad file shows an error on screen and doesn't connect. The editor never fetches it and keeps its serialized local values. Remove nothing else.

4. **Bots:** `--Bots=QAI` / `--Bots=Bot1,Bot2,Bot3,Bot4` runs several bots in one process (one session loop each, own token, shared log with prefixes). `ServerUrl`, `Database` and tokens from environment variables or a mounted file. Dockerfile for the bots.

5. **Scripts** (`scripts/deploy-module.ps1`, `deploy-web.ps1`, `deploy-bots.ps1`, each with `-Environment`), per the design.

6. **Database:** ask Jim, then publish to `system-test` with a wipe; `set_environment(Test)`; confirm the admin row.

7. **Web:** build WebGL in the editor via MCP; run `deploy-web.ps1 -Environment test`; Jim opens the CloudFront URL in Chrome, joins, plays briefly (mine, store, charge menu). Fix compression or headers if needed (ask first).

8. **Bots in Fargate:** ask Jim with the list of changes; push the image; create or update two services (`qai` with `--Bots=QAI --Keeper`, `spawns` with Bot1–Bot4), Spot is fine; secrets per the design. After first joins, register QAI as `Qai` and the spawns as `TestSpawn`. Show CloudWatch log lines of each bot joining and working.

9. **Start the 24 h check** (M1a exit): record Genesis's six links and every device's fill at the start, and set up a way to sample them every 30 min for 24 h (a script on Jim's machine with `spacetime sql`, or a Fargate scheduled task; ask before creating AWS resources). Write the report now with the setup; the 24 h results go in a follow-up section of the same report when Jim says the run is over.

10. **Commit and push:** client, bots, scripts, Dockerfile, environments file, `design/m2-cloud-test.md`, this prompt, `CLAUDE.md` (how to deploy each piece; never commit tokens). Subject: `M2: cloud test deployment`. Then the report, commit, push.

## Report

Write the report with: what existed and what changed (AWS and SpacetimeDB, resource names); ownership result; compression and header setup; config path; how bots run in Fargate and where logs are; identities of QAI and spawns on test; the 24 h sampling setup; costs you can see (Fargate task sizes; maincloud usage after the first day if visible); state left behind; commit hashes and push output.

In chat, give a 3-line summary only: web on CloudFront works yes/no, bots running in Fargate yes/no, pushed yes/no.
