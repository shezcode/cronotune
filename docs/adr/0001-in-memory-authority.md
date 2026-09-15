# In-memory game authority, Postgres as audit trail only

The authoritative state of an in-progress game (the `Live truth`) lives in memory in a single-instance
server registry, serialised per room. Postgres is written only at game end, and never read back to resume
a game — it is an `Audit trail` for final standings and stats, not a recovery mechanism.

We chose this because it makes the rules engine and turn authority simple, fully in-process, and trivially
unit-testable — the project's core technical argument — and because games are short (~15 min) party
sessions where a lost game on the rare server restart is acceptable.

## Consequences

- A server restart or crash ends all in-progress games. This is a documented, accepted limitation.
- Horizontal scaling is out of reach without a Redis backplane and distributed locks. Single-instance by
  design; noted as future work rather than built.
- The `rounds`, `placements`, and `timeline_cards` concepts exist as live-truth objects; only final
  standings and stats are persisted (see decision on minimal audit).
