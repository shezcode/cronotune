# Cronotune

A real-time online multiplayer music-timeline party game. This glossary fixes
the language of the domain so the spec, the code, and the memoria all use words the same way.

## Catalogue

**Track**:
A single recorded song in the catalogue, identified by its Spotify id and (when playable) matched to a
Deezer id. Its most important attribute is its release year.
_Avoid_: Song, tune.

**Deck**:
A region-scoped set of Tracks a game draws from: an Edition deck or a Mix. Only decks of at least the minimum
deck size are offered. A room starts on the English Mix, and the host can change the deck in the Lobby; it is
locked once the game starts. Regions are Spanish and English.

**Edition deck**:
A Deck built from one curated source playlist, such as Cronotune Español, Cronotune US or Cronotune Platinum.

**Mix**:
The Deck holding every Playable track of every Edition deck in its region, each once. Nobody curates it: adding
an edition grows it.
_Avoid_: "all songs", "pool"; and counting a Track twice because two editions share it.

**Playable track**:
A Track that can be drawn into a game: it has a Deezer preview and a verified year. A Track whose year is only
guessed stays in the catalogue but is never drawn, until a Manual year or a later vote verifies it.
_Avoid_: calling a Track with a preview but a guessed year playable.

**Minimum deck size**:
The fewest Playable tracks a Deck must hold to be offered to players: 200. A big enough room can still need more
(the game refuses to start on too small a deck).
_Avoid_: "activation threshold" — the old bar of 95% of a Deck's Tracks year-verified, retired once guessed
years stopped being drawn.

**Year provenance**:
Where a Track's release year came from. Four sources vote: MusicBrainz (the recording's first release),
Wikidata (the song's publication), Spotify and Deezer (the release they carry, often a remaster or compilation).
A year is verified when two agree within a year, one of them is MusicBrainz or Wikidata, and no source dates
it earlier still; Manual (a human override) wins over everything (ADR-0008).

**Spotify**:
A build-time-only, single-user curation source. Used offline by the seeder to obtain playlist track
lists and metadata — never called at request time, never the source of truth for the year.
_Avoid_: treating Spotify as a runtime dependency or an audio source.

**Deezer**:
The runtime audio source. Supplies the 30-second preview (fetched once per Round and served from memory) and a release-year vote.

**MusicBrainz**:
A build-time-only, open music database. The seeder takes a release-year vote from it: the earliest release
of the recording, which remasters and compilations don't change.

**Wikidata**:
A build-time-only, open encyclopaedic database. The seeder takes a release-year vote from it: the date the
song was published, as its Wikipedia article gives it.

## Play

**Turn**:
One active player's go. It has one round id and one deadline, set by the room's Turn duration. A skip draws a
second Track within the same Turn and restarts the deadline at the full Turn duration, counted from when the
new Track's preview is ready. At most one skip per Turn, so a Turn lasts at most twice the Turn duration.

**Turn duration**:
How long the active player has to place the Track before it is placed for them. A Room setting; the host
picks it from a short list of presets in the Lobby (30, 45, 60 or 90 s; 45 s by default).
_Avoid_: "round length" or "round time" — the clock belongs to the Turn, and a Round has none.

**Round**:
A Turn's Track, placed by the active player and resolved. A skipped Track is returned to the bottom of the
Draw pile and is not a Round. `RoundResolved` is the only moment the Track's identity (title, artist, year)
becomes known to any client.

**Draw pile**:
A game's shuffled queue of the Deck's playable Tracks, built when the game starts and held only in memory.
Starting cards and every Round's Track come from it, so no Track appears twice; a skipped Track goes to the
bottom.

**Timeline**:
A player's ordered, owned Cards. Its length is the win condition. Every Timeline is public: during a Turn
everyone watches the active player's, from the start of the Turn until the next one starts, Round outcome
included.

**Target cards**:
How many Cards a Timeline must hold to win. A Room setting the host picks in the Lobby.

**Card**:
A Track a player owns on their Timeline. A player earns a Card by placing a Track correctly.

**Placement**:
An active player's attempt to slot the current Track into their own Timeline, expressed as a year
interval (lower/upper bound), never as a positional index. Until confirmed (or placed by the deadline) the
pick is private to the active player; once it locks, the whole room sees the gap it chose.

**Token (game token)**:
An in-play currency a player earns by correctly naming a Track's title and artist on their turn, spent
to skip the current Track. The award is revealed only when the Round resolves: until then nobody, the
guesser included, can tell a right guess from a wrong one. (Spending tokens to challenge another player is
deferred; see decisions.)
_Avoid_: confusing with an auth token or the Audio token.

**Audio token**:
An opaque, room-scoped, ~90s credential exchanged for the Round's preview audio, served from server memory. Carries no identifying
information about the Track.
_Avoid_: calling it single-use — it is shared by every player in the room for one Round.

**Audio mode**:
A room setting the host chooses in the Lobby, locked once the game starts: which devices play a Round's
preview and Outcome cue. `AllDevices` (the default) suits a group playing apart; `ActivePlayerOnly` plays it only on the
active player's device, so a group in one room hears one copy, from whoever's turn it is. Clients enforce
it; `AudioReady` still reaches the whole room, since the Audio token reveals nothing.

**Personal volume**:
A player's listening level on their own device, independent of the Room's Audio mode and every other
player's listening level.
_Avoid_: Room volume, shared volume.

**Outcome cue**:
The short sound that tells players how a Round went, one for a correct placement and one for an incorrect one,
played when the Round resolves. Everyone hears the Round's outcome, not their own; it plays only on the
devices the Audio mode lets play sound, it is silenced by the same mute as the preview, and it is not a
Room setting. A client that learns of a resolved Round only from a snapshot (a refresh or reconnect) does not
play it. Naming the title and artist has no cue.
_Avoid_: "verification sound" — verification is the Deck's Year provenance, not a Round.

**Pause**:
The Host's suspension of a game in progress, at any moment, mid-Turn included; only a Host's Resume ends it,
and nobody's return does. While paused no game action is accepted (only Resume and players leaving), and
every Seat is held whether or not its owner is connected. A Pause that lasts 30 minutes abandons the game.
The Host may pause as often as they like.
_Avoid_: "stop", "restart", "freeze" — stop and restart read as ending a game and starting a new one; and
calling an Empty game paused.

**Resume**:
The Host's act that ends a Pause and carries the same game on from where it was. A paused Turn gets back the
time it had left, but never less than 10 seconds, and its preview plays again from the start; a Pause between
Turns restarts the full gap before the next Turn. A Seat still disconnected starts a fresh reconnect grace
window.

**Chat**:
The room's shared text channel, open to every attached Seat in any phase, Paused and game over included, and mid-Turn
too: nothing hides a Round's Track from what players say to each other. Live-only: a Chat message reaches only the
connections attached when it is sent, and is never stored, replayed to a returning Seat, or written to the Audit
trail. It names its sender by the display name they had when sending, so it stays readable after Return to Lobby
gives everyone new Player ids. Chat is not a game action: a Pause does not stop it.
_Avoid_: "message" on its own (the Invite is a message too); "guess" (a Guess is the title and artist named for a Token).

**Room settings**:
The choices the host makes in the Lobby that shape a game: Deck, Audio mode, Turn duration and Target cards.
Only the Host can change them, only in the Lobby; every player sees the current values, read-only, and they
are locked once the game starts. They carry over when the room returns to the Lobby for the next game.

**Solo game**:
A game one person, Guest or Registered user, plays against one Bot, so they can try Cronotune without gathering
a group. It is played by the same rules as any game, but its room is closed to anyone else, the person is
always its Host and always takes the first Turn, its Audio mode is fixed to `AllDevices`, and Return to Lobby
keeps the Bot. It does not count: it writes nothing to the Audit trail and leaves a Registered user's stats untouched.
_Avoid_: "demo" (it is the real game, not a cut-down one); confusing it with Dev mode, which exists only in
Development.

**Bot**:
A Seat the server plays itself, with no person behind it. On its Turn it lets 10–15 seconds of the preview
play, then places the Track in one of its Timeline's gaps at random; it never names a Track, so it never earns
or spends Tokens. A Bot never counts as connected and is never Host, so it cannot keep a game going by
itself: a Solo game whose person is away is an Empty game, and one they leave is over.
_Avoid_: "AI", "CPU", "AI player" — it promises no skill.

## State & identity

**Live truth**:
The authoritative in-memory game state held per room by the server. If a client disagrees, the server
wins. Live truth does not survive a server restart — this is deliberate.
_Avoid_: treating the database as the live source of game state.

**Audit trail**:
The record persisted to Postgres at game end only: final standings plus registered-user stats. It is
never read back to resume a game. Per-round detail (placements, timelines) lives only in `Live truth` and
is not persisted.
_Avoid_: "persistence" as a synonym for recovery or liveness.

**Final standings**:
The end-of-game ranking (winner and ordered players) recorded to the `Audit trail`. The only game-outcome
data that outlives a session.

**Seat**:
A player's place in a game, keyed by their durable identity (`user_id` or `guest_id`). A returning
player reclaims their Seat — same timeline, tokens, and turn order — by re-presenting the same identity;
`JoinRoom` is idempotent on it. A Seat survives a disconnect only within the live server process and only
until the reconnect grace window expires, in the Lobby as in a game; a Pause holds it however long the
disconnect lasts. Leaving on purpose gives up the Seat at
once.

**Identity id**:
A durable `user_id` or `guest_id`: the `sub` claim of the caller's token. It names a person across rooms.
_Avoid_: calling it the player id; the auth endpoint's `playerId` is this value.

**Player id**:
In a room or game, the id of a Seat. It names a place in one room, so the same identity has a different
Player id in each room it joins. Every room and hub payload that says `playerId` means this.
_Avoid_: confusing it with the Identity id.

**Empty game**:
A game nobody is connected to stands still: no Turn starts and none is placed for anyone. The first player
back sets it going again with the time the clock had left, but never less than 10 seconds.
Each Seat's reconnect grace window keeps running meanwhile, and if one runs out with nobody back, the game is
abandoned and the room removed. A Pause overrides it: a paused game that empties stays paused.
_Avoid_: "paused game" — Pause is the Host's act; and calling a single player's absence an Empty game.

**Lobby**:
The pre-game phase of a room. Seats exist only in memory here; they reach Postgres when the game starts.
A Seat joined over REST counts as disconnected until its owner attaches over the hub. An empty or idle
Lobby is removed. Once a game is over, its Host can return the room to the Lobby: the players still there get
fresh Seats (new Player ids) for the next game, under the same room code. A room whose game is over and
that nobody returns to the Lobby is removed once idle for long enough.

**Room code**:
The short code that names a room. Players join by entering it, and it stays the same across games played
in the same room.

**Invite**:
The message the Host copies from the Lobby to bring players in: the Room code plus a link that opens the
join screen with that code already filled in. It does not seat anyone by itself; the recipient still
chooses to join.
_Avoid_: "share link" — the code is part of the message, for players who type it in on another device.

**Host**:
The Seat of the identity that created the room. It alone may start the game. If that identity has not
joined, the room has no host. When the host disconnects (or leaves the Lobby), the role passes to the
connected Seat with the lowest turn order, and stays there if the old host returns. A Lobby host who merely
disconnects keeps the role for the reconnect grace window; it passes only if the window expires or they leave.
With nobody connected a Lobby host is left without one; an in-game host keeps the role until they return or
another player connects.

**Guest**:
An anonymous player identified by a short-lived guest token and a server-generated English display name
(music-themed adjective + noun). No user row; stats are discarded at game end. The client persists the
guest token so a page refresh reclaims the same Seat.

**Registered user**:
A player with a persisted account whose stats and match history survive games.

**Admin**:
A Registered user who can manage the Track catalogue and verify years.
