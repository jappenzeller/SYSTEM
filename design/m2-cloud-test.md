# M2 Cloud test deployment — design

Date: 2026-12-26. Status: draft with chosen defaults; Jim may change any of them.
Plan: `design/plan.md` (M2, between M1a and M1b). Runs after M1a is finished.

## What exists (Jim's accounts, from the old setup at tag `pre-upgrade-baseline`)

| Piece | Where | Old value |
|---|---|---|
| Test database | SpacetimeDB maincloud | `https://maincloud.spacetimedb.com`, database `system-test` (old 1.1 module) |
| Web build | AWS S3 + CloudFront | bucket `system-game-test`, distribution `EQN06IXQ89GVL` |
| Bots | AWS ECS Fargate, account 225284252441, us-east-1 | cluster `system-bots`, ECR repo `system-headless-client`, Secrets Manager `system-bot-credentials-dev`, log group `/ecs/system-headless-client-dev` |
| Production (later) | maincloud `system`, bucket `system-unity-game` | not used in M2 |

The old deploy script and the Fargate files are in the tag (`Scripts/deploy-spacetimedb.ps1`, `SYSTEM-headless-client/aws/`). Use them as reference, not as code to keep.

## 1. Database

- Publish the 2.19 module to maincloud `system-test`, **wiping it** (the old 1.1 schema can't migrate; development data may be wiped).
- **Ownership:** the CLI's current login must own `system-test`. Jim re-ran `spacetime login` on 2026-12-20, so this may be a different identity than the one that created it. If it doesn't own it: Jim logs in with the owning account, or we publish under a new name (`system-test-2`) and update the config. Check first.
- `init` makes the owner an admin. Then `set_environment(Test)`.
- Tuning: defaults (the real pace). Fast tuning only for a deliberate test, restored after.

## 2. Accounts on the test database

Tokens issued by the local server aren't valid on maincloud, so every bot is a new account there (fine: the database is fresh).

- **QAI** and **4 spawns** (Bot1–Bot4), each registered (`register_bot`) after its first join: QAI as `Qai`, the rest `TestSpawn`.
- Token files per environment: `bots/tokens/test/<name>.token` (gitignored), and in Secrets Manager for Fargate (one secret per bot, or one JSON secret holding all).
- Jim's own players join from the web build and the editor as usual.

## 3. Client configuration

| Option | How | Pros | Cons |
|---|---|---|---|
| A. `build-config.json` in StreamingAssets (old way) | Build writes server and database into the build | Known | The old pitfall: the file stayed in the project and the **editor** then connected to test (`spec/90-fixes-and-pitfalls.md`) |
| B. One build per environment (build profiles) | A settings asset per environment, chosen at build time | No runtime fetch | A rebuild per environment |
| **C. Runtime `config.json` next to the build (chosen)** | WebGL fetches `config.json` from the page's own folder at start (server URL, database, environment label). The deploy step writes it per environment and uploads it with the build. The editor never fetches it and keeps the serialized local values. | One WebGL build for every environment; the editor can't pick up a test config by accident; switching databases is an upload, not a build | One extra request at start; a missing file must fail loudly (show the error, don't fall back to localhost) |

Desktop (editor) stays local. A standalone build isn't needed in M2.

## 4. Web hosting

- Upload the WebGL build and `config.json` to `system-game-test` and invalidate the CloudFront distribution.
- Check the compression setup: Unity's compressed files need the right `Content-Encoding` headers from S3/CloudFront, or the build must use the decompression fallback. Use whichever the existing distribution already supports; say which.
- WebGL build check is needed (new config path, first cloud connection over `wss://`).

## 5. Bots in the cloud

| Option | How | Pros | Cons |
|---|---|---|---|
| A. Jim's PC | Run the bots locally against maincloud | Nothing to set up | The PC sleeps; not unattended |
| B. Small EC2 or Lightsail VM | systemd units, restart always | Simple, cheap, SSH to look at logs | A server to patch; tokens on disk |
| **C. ECS Fargate (chosen, it already exists)** | Container image in ECR; ECS services with restart by desired count; tokens from Secrets Manager; logs to CloudWatch | Already set up in the account; no server to manage; logs centralized; restarts for free | Docker image and task definitions to update for the new bots |

Details for C:
- **Two services:** `qai` (one process, QAI with `--Keeper`) and `spawns` (one process running Bot1–Bot4). Production will run only `qai`.
- **Several bots in one process:** the M0 session loop makes this cheap. Add a `--Bots` option (names), each bot its own session loop and token; one log with bot-name prefixes (already the format).
- Fargate Spot is fine for test.
- Config from environment variables (`ServerUrl`, `Database`) and the tokens from Secrets Manager mounted as environment variables or a file.

## 6. Deploy scripts

One script per piece, in `scripts/`, PowerShell first (Jim's shell), each taking `-Environment test`:
- `deploy-module.ps1`: build, publish (wipe only with `-Wipe`), bindings check.
- `deploy-web.ps1`: upload an existing WebGL build plus a generated `config.json`; invalidate CloudFront. (The build itself stays in the editor via MCP.)
- `deploy-bots.ps1`: build and push the image; update the ECS services.
Environment values (URLs, database names, bucket, distribution, cluster) in one checked-in file with no secrets.

## Exit check

- The web build at the CloudFront URL connects to `system-test`; Jim plays there.
- QAI and the spawns run in Fargate; the M1a 24 h check runs on the test database: Genesis's six links stay Active, no device stays full more than 2 h, neglected links decay. Then a QAI-alone run (spawns stopped) of at least 24 h answers whether QAI alone holds the core.
- After a few days, the maincloud usage (energy) for the test database is recorded in a report, so production cost can be estimated.

## Open

- Ownership of `system-test` (check first).
- Compression headers on the existing distribution.
- Secrets layout (one secret per bot or one JSON secret).
