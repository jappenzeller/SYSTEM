//! M0: pure account rules (no SpacetimeDB dependency). Which callers may act in which
//! environment. The tables and reducers are in `admin`.

/// Deployment environment of a database. A missing config row means `Production`.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Env {
    Local,
    Test,
    Production,
}

/// Kind of a registered bot account. Unregistered callers are ordinary players.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Kind {
    Qai,
    TestSpawn,
}

/// True for environments where test spawns and test-only features are allowed.
pub fn is_test_env(env: Env) -> bool {
    matches!(env, Env::Local | Env::Test)
}

/// The one gate rule: may a caller of this kind (`None` = not a registered bot) use `join`
/// and the gameplay reducers in this environment? Test spawns only in `Local` or `Test`;
/// QAI and players everywhere.
pub fn may_act(env: Env, kind: Option<Kind>) -> bool {
    match kind {
        Some(Kind::TestSpawn) => is_test_env(env),
        Some(Kind::Qai) | None => true,
    }
}

/// The error a refused caller gets.
pub fn refusal(env: Env) -> String {
    format!("Test spawn accounts can't act in the {env:?} environment")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn spawn_allowed_only_in_local_and_test() {
        assert!(may_act(Env::Local, Some(Kind::TestSpawn)));
        assert!(may_act(Env::Test, Some(Kind::TestSpawn)));
        assert!(!may_act(Env::Production, Some(Kind::TestSpawn)));
    }

    #[test]
    fn qai_and_players_allowed_everywhere() {
        for env in [Env::Local, Env::Test, Env::Production] {
            assert!(may_act(env, Some(Kind::Qai)));
            assert!(may_act(env, None));
        }
    }

    #[test]
    fn test_envs() {
        assert!(is_test_env(Env::Local));
        assert!(is_test_env(Env::Test));
        assert!(!is_test_env(Env::Production));
    }
}
