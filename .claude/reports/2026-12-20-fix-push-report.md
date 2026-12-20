# Fix push report, 2026-12-20

Prompt: `.claude/prompts/2026-12-20-fix-push.md`. Follows `.claude/reports/2026-12-20-rollback-point-report.md`.

**Result:** fixed. `main` (`4b47f09`) and the annotated tag `pre-upgrade-baseline` are on GitHub.

## Cause

`github_rsa` is not a key GitHub accepts. Jim's test succeeded only because, without `IdentitiesOnly`, Windows OpenSSH offered the ED25519 key from the Windows ssh-agent first, and GitHub accepted that one. Git runs its bundled ssh (`/usr/bin/ssh`, OpenSSH 9.5p1), which cannot reach the Windows ssh-agent. So git never offered the working key: first it had no usable key, and then the `-i github_rsa -o IdentitiesOnly=yes` setting forced the rejected key.

## Final `core.sshCommand`

```
file:.git/config	C:/Windows/System32/OpenSSH/ssh.exe
```

This differs from the template in step 5 of the prompt. That template would have made `github_rsa` the only key offered, and GitHub rejects `github_rsa` with both ssh binaries (step 4). Using the Windows ssh binary with no `-i` lets it use the agent's ED25519 key. Only `.git/config` was changed. No ssh config, global git config, key file or agent state was touched.

## Step 1: what supplies the ssh command (Git Bash)

```
$ git config --show-origin --get-all core.sshCommand
file:.git/config	ssh -i ~/.ssh/github_rsa -o IdentitiesOnly=yes
GIT_SSH_COMMAND=<unset>  GIT_SSH=<unset>  HOME=/c/Users/james  USERPROFILE=C:\Users\james
$ git --version
git version 2.43.0.windows.1
$ which -a ssh
/usr/bin/ssh
/bin/ssh
/c/WINDOWS/System32/OpenSSH/ssh
```

No environment variable overrode the config, and `~` resolved correctly. `which -a` also listed duplicate PATH entries, trimmed above.

## Step 2: key folder (Git Bash)

`C:/Users/james/.ssh/` contains `github_rsa` (1675 bytes, Feb 2016, PEM `BEGIN RSA PRIVATE KEY`), `github_rsa.pub`, `id_ed25519`, `id_ed25519.pub`, `known_hosts` and `known_hosts.old`. The absolute path of the key is `C:/Users/james/.ssh/github_rsa`.

## Step 3: what git runs (Git Bash, `GIT_TRACE=1 git ls-remote origin`)

```
trace: run_command: unset GIT_PREFIX; GIT_PROTOCOL=version=2 'ssh -i ~/.ssh/github_rsa -o IdentitiesOnly=yes' -o SendEnv=GIT_PROTOCOL git@github.com 'git-upload-pack '\''jappenzeller/SYSTEM.git'\'''
git@github.com: Permission denied (publickey).
```

Git used the repo setting, which resolves `ssh` to Git's bundled `/usr/bin/ssh`.

## Step 4: test the key without git

The bundled ssh, OpenSSH_9.5p1 (Git Bash):

```
$ ssh -i C:/Users/james/.ssh/github_rsa -o IdentitiesOnly=yes -T git@github.com
git@github.com: Permission denied (publickey).
debug1: Will attempt key: C:/Users/james/.ssh/github_rsa RSA SHA256:5iJ2M/1GDUE323pCRO2Wdhfr0BC6h8C5U3jSge8R7Gk explicit
debug1: Offering public key: C:/Users/james/.ssh/github_rsa RSA SHA256:5iJ2M/... explicit
debug1: Authentications that can continue: publickey
```

Windows OpenSSH, `C:\Windows\System32\OpenSSH\ssh.exe` (OpenSSH_for_Windows_9.5p2, run from PowerShell), with the same command and the same rejection:

```
debug1: Offering public key: C:/Users/james/.ssh/github_rsa RSA SHA256:5iJ2M/... explicit
debug1: Authentications that can continue: publickey
git@github.com: Permission denied (publickey).
```

Jim's exact command, `ssh -v -i ~/.ssh/github_rsa -T git@github.com` (PowerShell, which resolves to Windows OpenSSH):

```
debug1: Will attempt key: <key comment: personal email> ED25519 SHA256:2LU6GFPgmDQEZtCJmN4Heonj5cSBwrmTdtnNS7RJvYw agent
debug1: Will attempt key: C:\\Users\\james/.ssh/github_rsa RSA SHA256:5iJ2M/... explicit
debug1: Offering public key: <key comment: personal email> ED25519 SHA256:2LU6GFPg... agent
debug1: Server accepts key: <key comment: personal email> ED25519 SHA256:2LU6GFPg... agent
Hi jappenzeller! You've successfully authenticated, but GitHub does not provide shell access.
```

## Step 5: fix and check (Git Bash)

```
$ git config core.sshCommand "C:/Windows/System32/OpenSSH/ssh.exe"
$ git ls-remote origin
9dc3113292595ed684a931b432f719ac81b16913	HEAD
9dc3113292595ed684a931b432f719ac81b16913	refs/heads/main
```

## Step 6: push (Git Bash)

```
$ git push origin main
To github.com:jappenzeller/SYSTEM.git
   9dc3113..4b47f09  main -> main
$ git push origin pre-upgrade-baseline
To github.com:jappenzeller/SYSTEM.git
 * [new tag]         pre-upgrade-baseline -> pre-upgrade-baseline
```

## Step 7: verify (Git Bash)

```
$ git log origin/main..HEAD --oneline
(empty)
$ git ls-remote --tags origin pre-upgrade-baseline
c08bb35c5f3195ecfaa32d7ae9ec0e2a6d03e270	refs/tags/pre-upgrade-baseline
```

`c08bb35` is the annotated tag object. It points at commit `4b47f09478621a7d8634175e97e6af17bebbe941`, which is `HEAD`.

## Notes

- The fix depends on the Windows ssh-agent service (running, automatic start) holding the ED25519 key. If the agent is emptied, pushes will fail again until the key is re-added.
- `~/.ssh/github_rsa` appears to be an old key that is no longer on the GitHub account. Removing or rotating it is Jim's call; it was not touched.
