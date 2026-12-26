//! M0: admins, the environment flag and bot accounts. Pure rules are in `account_rules`.
//!
//! - `admin` (private): identities allowed to call the admin-only reducers. `init` inserts
//!   its caller (the database owner) on a fresh database.
//! - `server_config` (public singleton, `id` 0): the environment. A missing row means
//!   `Production`.
//! - `bot_account` (public since visuals pass 3: clients show QAI and test spawns): registered
//!   bots, `Qai` or `TestSpawn`.
//!
//! `require_may_act` is the one gate used by `join` and every gameplay reducer: a
//! `TestSpawn` caller is refused unless the environment is `Local` or `Test`. Scheduled
//! reducers don't call it.

use spacetimedb::{Identity, ReducerContext, SpacetimeType, Table};

use crate::account_rules::{self, Env, Kind};

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub enum Environment {
    Local,
    Test,
    Production,
}

#[derive(SpacetimeType, Clone, Copy, Debug, PartialEq, Eq)]
pub enum BotKind {
    Qai,
    TestSpawn,
}

impl Environment {
    fn rule(self) -> Env {
        match self {
            Environment::Local => Env::Local,
            Environment::Test => Env::Test,
            Environment::Production => Env::Production,
        }
    }
}

impl BotKind {
    fn rule(self) -> Kind {
        match self {
            BotKind::Qai => Kind::Qai,
            BotKind::TestSpawn => Kind::TestSpawn,
        }
    }
}

#[spacetimedb::table(accessor = admin)]
pub struct Admin {
    #[primary_key]
    pub identity: Identity,
}

/// Singleton: the only row has `id` 0.
#[spacetimedb::table(accessor = server_config, public)]
pub struct ServerConfig {
    #[primary_key]
    pub id: u32,
    pub environment: Environment,
}

#[spacetimedb::table(accessor = bot_account, public)]
pub struct BotAccount {
    #[primary_key]
    pub identity: Identity,
    pub kind: BotKind,
}

const CONFIG_ID: u32 = 0;

/// Called from `init`: the caller there is the database owner.
pub fn add_init_admin(ctx: &ReducerContext) {
    let who = ctx.sender();
    if ctx.db.admin().identity().find(who).is_none() {
        ctx.db.admin().insert(Admin { identity: who });
        log::info!("admin: {who} added by init");
    }
}

/// The current environment; a missing config row means `Production`.
pub fn environment(ctx: &ReducerContext) -> Environment {
    ctx.db
        .server_config()
        .id()
        .find(CONFIG_ID)
        .map(|c| c.environment)
        .unwrap_or(Environment::Production)
}

/// The gate for `join` and the gameplay reducers.
pub fn require_may_act(ctx: &ReducerContext) -> Result<(), String> {
    let env = environment(ctx).rule();
    let kind = ctx.db.bot_account().identity().find(ctx.sender()).map(|b| b.kind.rule());
    if account_rules::may_act(env, kind) {
        Ok(())
    } else {
        Err(account_rules::refusal(env))
    }
}

/// Admin-only and only in `Local` or `Test` (tuning, test controls).
pub fn require_admin_in_test_env(ctx: &ReducerContext) -> Result<(), String> {
    require_admin(ctx)?;
    let env = environment(ctx);
    if account_rules::is_test_env(env.rule()) {
        Ok(())
    } else {
        Err(format!("Not allowed in the {env:?} environment (change tuning by a publish)"))
    }
}

fn require_admin(ctx: &ReducerContext) -> Result<(), String> {
    if ctx.db.admin().identity().find(ctx.sender()).is_some() {
        Ok(())
    } else {
        Err("Admin only".into())
    }
}

#[spacetimedb::reducer]
pub fn set_environment(ctx: &ReducerContext, environment: Environment) -> Result<(), String> {
    require_admin(ctx)?;
    let row = ServerConfig { id: CONFIG_ID, environment };
    if ctx.db.server_config().id().find(CONFIG_ID).is_some() {
        ctx.db.server_config().id().update(row);
    } else {
        ctx.db.server_config().insert(row);
    }
    log::info!("admin: environment set to {environment:?} by {}", ctx.sender());
    Ok(())
}

#[spacetimedb::reducer]
pub fn register_bot(ctx: &ReducerContext, identity: Identity, kind: BotKind) -> Result<(), String> {
    require_admin(ctx)?;
    let row = BotAccount { identity, kind };
    if ctx.db.bot_account().identity().find(identity).is_some() {
        ctx.db.bot_account().identity().update(row);
    } else {
        ctx.db.bot_account().insert(row);
    }
    log::info!("admin: bot {identity} registered as {kind:?}");
    Ok(())
}

#[spacetimedb::reducer]
pub fn unregister_bot(ctx: &ReducerContext, identity: Identity) -> Result<(), String> {
    require_admin(ctx)?;
    if ctx.db.bot_account().identity().delete(identity) {
        log::info!("admin: bot {identity} unregistered");
        Ok(())
    } else {
        Err(format!("{identity} is not a registered bot"))
    }
}
