# Integration tests use throwaway databases on a real Postgres server, not Testcontainers

Integration tests run against real Postgres, never mocks, but they do not start their own container. Each
test fixture creates a uniquely named `cronotune_test_<guid>` database on the server named by
`ConnectionStrings__Default`, and drops it afterwards. Locally that server is the dev container's `db`
service; in CI it is a Postgres service container on the backend job.

We chose this over Testcontainers (the spec's original plan) because the dev container deliberately has no
Docker: `.devcontainer/devcontainer.json` forbids docker-in-docker and Docker socket access, since socket
access is root-equivalent on the host and the container is where an AI agent works.

## Consequences

- Tests need a reachable Postgres server and a role allowed to create databases; without
  `ConnectionStrings__Default` they fail fast with an explanatory message.
- The Postgres version is whatever that server runs, so dev compose and the CI service must stay on the same
  major version as production (`postgres:16-alpine` in all three).
- A killed test run can leave `cronotune_test_*` databases behind. They are harmless and easy to sweep by prefix.
- The fixture only ever drops its own GUID-named database, never the developer's `cronotune` database.
