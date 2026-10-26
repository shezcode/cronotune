## Dev mode is Development-only

Play-testing aids (anything that reveals hidden game state or bends the rules) stay behind two gates: on the server, `DevModeSettings`, which the API allows on only in Development; on the client, `src/app/dev/` reached only through an `environments/*.ts` hook swapped by the `development` build. Keep both gates, `Deployment/DevModeGuardTests` and the CI bundle check intact when adding or changing an aid; read `docs/adr/0010-dev-mode-lives-in-main-behind-two-gates.md` first.

## Agent skills

### Issue tracker

Issues are tracked in GitHub Issues on `shezcode/cronotune` (via the `gh` CLI). See `docs/agents/issue-tracker.md`.

### Triage labels

Default five-label vocabulary (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`). See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one root `CONTEXT.md` plus `docs/adr/`. See `docs/agents/domain.md`.
