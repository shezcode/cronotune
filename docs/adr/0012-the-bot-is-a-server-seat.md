# The Bot is a server Seat

A Solo game pits one person against a Bot. The Bot is a real Seat in the room's Live truth that the server plays
itself: the coordinator schedules its Placement from the Turn's clock, as it already does for a placement made when
the deadline runs out, and the Placement goes through the same rules and events as anyone else's. Clients render
the Bot like any other player, marked with a badge. It never holds a connection, so the rules that read "connected"
(Empty game, Host passing, reconnect grace) are written to treat it as a person who is never there but never
leaves.

## Considered Options

- **The client fakes the second player.** Rejected: it breaks Live truth (ADR-0001), since the browser would be
  inventing a player the server does not know about. It also cannot ever know the correct gap, which rules out a Bot
  that adapts to the player's skill later.
- **A headless client that connects to the hub as a guest.** Rejected: a second process to run and keep connected,
  and it still could not know the correct gap.

## Consequences

- An adaptive Bot later is a change to how it picks a gap, nothing more: the server already knows the answer.
- Every rule that counts connected Seats must decide what a Bot is; the Bot must be exempt from seat expiry, or the
  reconnect grace window would remove it.
- A Solo game writes no Final standings and no stats, so beating a Bot that guesses at random cannot be farmed.
