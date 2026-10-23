# Dev mode lives in main, behind two gates

Play-testing aids (dev mode: starting tokens, the room inspector, the hub trace and the inspector panel) ship in
`main` rather than on a long-lived branch. The inspector reveals the mystery track and the correct gap, breaking the
anti-cheat rule (spec.md §7.2, §7.4, §9) on purpose, so each half has a gate that does not depend on configuration:

- **Backend**: the API refuses to start when `DevMode:Enabled` is set in any environment but Development
  (`Program.cs`, pinned by `Deployment/DevModeGuardTests`). The flag still decides whether dev mode is on, but only
  a Development host may turn it on.
- **Frontend**: dev-only code lives under `src/app/dev/` and reaches the app solely through an
  `environments/*.ts` hook that the `development` build configuration swaps for its `*.dev.ts` twin (the same
  mechanism as `dev-routes.ts`). The production build never sees it, and CI fails a production bundle that contains
  the play-test panel or `/api/dev/`.

## Considered Options

- **A `dev/playtest-mode` branch kept off main.** Rejected: it drifts behind main with every merge, and because
  its tip contains everything in main, one merge from the wrong side ships the inspector. Safety rested on nobody,
  human or agent, ever slipping.
- **Gate on `DevMode:Enabled` alone.** Rejected: configuration comes from anywhere (an environment variable in a
  compose file), so one stray `DevMode__Enabled=true` would serve the inspector in production without a warning.

## Consequences

- A new play-testing aid follows the same shape: server behaviour reads `DevModeSettings` (which can only be on in
  Development), and client code goes behind an `environments/` hook. A new marker string worth catching belongs in
  the CI bundle check.
- Play-testing means running the API as Development and the client with its `development` configuration
  (`ng serve`); a production build or image cannot carry dev mode.
