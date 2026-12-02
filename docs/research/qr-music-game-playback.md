# How QR music-card games play audio (Hitster, QRSong!, Hitify, Bopster)

Research note, 2026-11-04. Question: when you scan a card's QR code, how does the phone end up playing the
song, how is the title kept hidden, and what does the backend do? Each claim is tagged
**[verified]** (checked against the primary source: vendor page, official doc, source code, or a request
I made myself) or **[inferred]** (my reading of the evidence, not stated by the owner).

## TL;DR

- **Official Hitster** QR = `http://www.hitstergame.com/<lang>/<card#>` or `.../<lang>/<sku>/<card#>`.
  The app downloads a **public static JSON** (`gameset_database.json`) mapping `(sku, CardNumber)` →
  **Spotify track id**, then has the user's own **Spotify app** play that track (App Remote SDK on mobile).
  There's no audio and no title/year in that lookup: the year is printed on the card. Full tracks need
  Premium; Free/no-account users get short previews. **[verified mapping; playback mechanism inferred]**
- **Custom-card generators** (QRSong!, Hitify, Bopster, OSS clones) read a public playlist through the
  streaming service's API, print one card per track (QR on one side, artist/title/year on the other) and
  either (a) encode the plain streaming link (`open.spotify.com/track/...`), so the title shows when you
  scan, or (b) encode their own URL/id, which their scanner resolves and plays with metadata hidden.
- **Ways to play the audio:** Spotify App Remote/Connect (Premium for on-demand), the Spotify Embed
  (previews unless logged in), 30-s previews from Deezer/iTunes, a matching YouTube video, or audio you
  host yourself.
- **Spotify's Developer Policy bans games outright** ("Do not create a game, including trivia quizzes",
  III.2). It also forbids playback without showing cover art and metadata (II.5). Since 15 May 2025,
  extended quota needs a registered business with ≥250k MAU. Small third-party apps get around this by
  using the streaming app itself, embeds, previews or YouTube. Hitster's own legal basis with Spotify is
  **not public** (I found no partnership announcement).

---

## 1. Official Hitster (Jumbo)

### 1.1 What the QR encodes — verified

- Cards encode a URL of the form `http://www.hitstergame.com/de/00268`: a language segment plus a
  five-digit card number ([Spotube issue #2258](https://github.com/KRTirtho/spotube/issues/2258)).
  Expansion/edition cards add a SKU segment:
  `https://www.hitstergame.com/de/aaaa0039/00181`
  ([SubSonicSter README](https://codeberg.org/langhaarschneider/SubSonicSter);
  [Spotube #2258 comment by Haxe18](https://github.com/KRTirtho/spotube/issues/2258)).
- If you open that URL in a browser **without the app**, you are redirected to the download page. I
  checked this myself on 2026-11-04: `http://www.hitstergame.com/de/00268` → 301 →
  `https://hitstergame.com/pages/download#erid99780260` → 302 → `/en-nl/pages/download`. So the URL is a
  deep-link/universal-link target: the app claims it, and in a browser it is just an install prompt.
  **[verified redirect; universal-link claim inferred]**

### 1.2 How the id becomes a track — verified

- The Hitster FAQ says: "HITSTER uses an online database to connect to your music streaming service"
  ([FAQ v3](https://hitstergame.com/en-ca/faq-v3/)).
- That database is a public JSON file:
  `https://hitster.jumboplay.com/hitster-assets/gameset_database.json`. It was first pointed out in
  [Spotube #2258](https://github.com/KRTirtho/spotube/issues/2258), and I downloaded it myself
  (2026-11-04: 3.6 MB, `updated_on` = 2026-11-04, **173 gamesets, 50,340 cards**). Its shape:

  ```json
  {"updated_on":1793786062,"gamesets":[{"sku":"aaaa0100","gameset_data":{
    "gameset_language":"Sweden ","gameset_name":"Hitster Disney - Sweden ",
    "cards":[{"CardNumber":"00150","Spotify":"5uPaqMMt59KGrdKIitDRqa"}, ...]}}]}
  ```

  The only card fields are `CardNumber`, `Spotify` (a track id) and an optional `ArtistType`
  (`solo`/`group`). **There's no title, artist or year**: the answer exists only on the printed card.
- So resolution is **server-hosted data, looked up on the client**. The app fetches a static file and maps
  `(sku, card#)` → Spotify id locally. Hosting the table remotely lets Jumbo swap ids when "the company
  owning the music rights removed the song or moved the song to another album" ([FAQ
  v3](https://hitstergame.com/en-ca/faq-v3/)) without shipping an app update. **[the purpose is inferred;
  the FAQ says "Without this connection we can't manage any changes the streaming platforms … might
  make"]**
- How a plain `/<lang>/<card#>` URL (no SKU) maps to a SKU (e.g. German base set ↔ `aaaa0002 Hitster
  Original`) is **not verified**. The JSON has no SKU equal to a bare language code.

### 1.3 How playback works

- The app plays the song and shows only play/pause and stop. Year, title, cover and artist are not shown
  ([Hitster FAQ, older version as quoted in search results](https://hitstergame.com/en-us/faq/)). The
  current FAQ adds "Gyrosensor"/"Countdown" modes where "you will need to place your device face down to
  hide the track details" ([FAQ](https://hitstergame.com/en-us/faq/)). **[verified]**
- Account tiers ([FAQ](https://hitstergame.com/en-us/faq/), [FAQ v3](https://hitstergame.com/en-ca/faq-v3/)):
  a paid account gives "full tracks" or "Previews"; with no account "you are limited to a fragment of
  music". Older FAQ text said 20 seconds without an account and 30-s previews for Premium (search-result
  snippets of the same page; the current page no longer gives numbers). The Nordic FAQ says that with
  Spotify Free "you must press 'play' in Spotify for the song to start", and that Free "may cause the wrong
  song to open" ([Nordic FAQ](https://nordics.hitstergame.com/sv-en/faq/)). **[verified, wording has
  changed over time]**
- **Mechanism — inferred, but strongly supported:**
  - The Spotify iOS/Android SDKs ("App Remote") let an app "interact with the Spotify app running in the
    background as a service", offloading "playback, authentication, networking, and offline caching"
    ([iOS SDK](https://developer.spotify.com/documentation/ios)). "App Remote SDK requires the Spotify app
    to be installed" ([Android getting started](https://developer.spotify.com/documentation/android/tutorials/getting-started)).
  - `PlayerApi.play("spotify:track:…")`: "Capabilities.canPlayOnDemand must be true to play a Track"
    ([PlayerApi ref](https://spotify.github.io/android-sdk/app-remote-lib/docs/com/spotify/android/appremote/api/PlayerApi.html)).
    Free mobile users can't play on demand. That is the most plausible explanation for Hitster's "wrong
    song plays on Free" bug and the shuffle complaint in
    [Spotube #2258](https://github.com/KRTirtho/spotube/issues/2258): the Spotify app plays something
    from the context instead of the exact track. **[inference]**
  - The audio therefore never passes through Jumbo's servers. The user's Spotify client streams it and
    Hitster acts as a remote control. The FAQ points the same way ("No information is being shared
    between Spotify and us"; reconnecting/disconnect issues on iOS; "Connecting to a Google Chromecast or
    AppleTV is not supported") ([FAQ](https://hitstergame.com/en-us/faq/)).
  - The no-account "fragment" most likely comes from a preview clip. Its source isn't documented.
    **[not verified]**
- The current FAQ talks about "your preferred music streaming service" and switching services in
  settings ([FAQ](https://hitstergame.com/en-us/faq/)), but I could not confirm which services besides
  Spotify the app supports today. The JSON maps only to Spotify ids. **[not verified]** A separate Nordic
  app exists; Jumbo announced a replacement "that uses entirely different technology", tentatively for
  January 2025 ([Nordic FAQ](https://nordics.hitstergame.com/sv-en/faq/)).

### 1.4 Accounts, privacy, terms

- Publisher: Koninklijke Jumbo B.V. / Jumbo Group B.V. The store labels say "Data Not Collected", while
  the [app privacy page](https://hitstergame.com/en-au/pages/app-privacy) describes Firebase analytics
  and crash data. (I saw these through search snippets and did not fetch the store pages myself.)
- **Relationship with Spotify: not public.** I found no Spotify or Jumbo announcement. The FAQ treats
  Spotify as an outside platform ("Because the app relies on platforms like Apple, Google and
  Spotify, future changes to those services may affect its availability", [FAQ](https://hitstergame.com/en-us/faq/)).
  How a game that hides metadata fits Spotify policy III.2/II.5 (§3) is unknown. It may rest on a private
  agreement. **[not verified]**

## 2. Custom-card generators and alternative scanners

| Product | What the QR holds | How it plays | Title hidden? | Source |
|---|---|---|---|---|
| **QRSong!** (qrsong.io) | Not documented publicly | Own app; "uses Spotify to play full tracks"; Free + Premium, but "Hidden mode is only supported by Premium accounts"; also scans Hitster cards | In app, Premium only | [download page](https://www.qrsong.io/en/download-app), [make-hitster-cards](https://www.qrsong.io/en/make-hitster-cards) |
| **Hitify** (hitify.app) | Scanned at `hitify.app/scan` (payload not documented) | "30-second previews that play directly in the browser — no Spotify app or account needed" (preview provider not named) | Yes, web scanner | [FAQ](https://hitify.app/en/faq) |
| **Bopster** (bopster.app) | "Standard" (URL only) or "Enhanced" (music info stored in the QR) | Web "Bopster Live": *YouTube Conversion* (finds a YouTube match for a Spotify/Apple/Deezer/Tidal link; video blurred); *Spotify Basic* = "short previews unless you're logged in to Spotify Premium in the same browser"; *Spotify Advanced* "not open to new users"; Tidal | Yes | [scan article](https://bopster.app/en/article/scan-with-bopster-live-en), [bopster.app](https://bopster.app/en) |
| **fjlein/hitster** (OSS) | `track["external_urls"]["spotify"]`, i.e. `open.spotify.com/track/<id>` | Phone camera → Spotify app opens and plays | **No**, Spotify shows it | [main.py](https://github.com/fjlein/hitster/blob/main/main.py) |
| **JonasScholl/hitster** (OSS) | `<host>/qr/am/<appleSongId>` (or a direct audio URL) | Web/Expo scanner calls the public `https://itunes.apple.com/lookup?id=…` and plays `previewUrl`; the Spotify path plays full tracks because "Spotify has deprecated preview URLs" | Yes (toggles) | [appleMusic.ts](https://github.com/JonasScholl/hitster/blob/main/app/src/utils/appleMusic.ts), [README](https://github.com/JonasScholl/hitster) |
| **ruuda/hitsgame** (OSS) | URL to a self-hosted, metadata-stripped `.mp4` with an unguessable name | Phone browser auto-plays it | Yes (no metadata in file) | [README](https://github.com/ruuda/hitsgame) |
| **SubSonicSter / SongSeeker** (OSS) | Official Hitster URLs | Map card# via community CSVs to a Subsonic server / YouTube | Yes | [SubSonicSter](https://codeberg.org/langhaarschneider/SubSonicSter), [songseeker](https://github.com/Garnetklee/songseeker) |

Notes:

- How cards get made is the same everywhere **[verified across sites]**: paste a **public** playlist link,
  the tool pulls the tracks through the service API, then prints duplex PDFs with the QR on the front and
  artist/title/year on the back ([QRSong!](https://www.qrsong.io/en),
  [Hitify FAQ](https://hitify.app/en/faq), [fjlein](https://github.com/fjlein/hitster)).
- The hard part is the **release year**. QRSong! says "Every year is checked by AI and a human team, so
  remasters do not quietly break your timeline" because services "report the year of the version you are
  playing" ([make-hitster-cards](https://www.qrsong.io/en/make-hitster-cards)). Bopster has a "Yearify"
  check ([bopster.app](https://bopster.app/en)). Cronotune faces the same problem (ADRs 0005, 0006, 0008).
- **Why the QR choice matters:** a bare streaming link always leaks the title. QRSong! itself warns that
  with generic codes "there is no way … to hide the answer while it is playing"
  ([make-hitster-cards](https://www.qrsong.io/en/make-hitster-cards)). Hiding the answer always needs an
  intermediary scanner (app or web page) that resolves the id and controls the display.
- A third-party scanner for official cards, Hitster4All, opens the card's song in Apple Music, YouTube
  Music, Deezer and others, and needs a paid subscription to that service. (Search snippet of
  [hitster4all.com](https://www.hitster4all.com/); I didn't inspect it.)
- One OSS author recorded the Spotify policy risk explicitly (III.2 bans games, II.5 requires showing
  metadata) and accepted it only for a private, ≤5-user development-mode app
  ([Bramvdw94/hitster-web-app#10](https://github.com/Bramvdw94/hitster-web-app/issues/10)).

## 3. Platform constraints (primary docs)

### Spotify

- **Developer Policy** (effective 15 May 2025, [developer.spotify.com/policy](https://developer.spotify.com/policy)),
  quoted verbatim from a fetch of the page:
  - III.2: "Do not create a game, including trivia quizzes."
  - II.5: "there shall be no playback of Spotify Content without showing relevant cover art and metadata
    in your SDA." So hiding the title is a second, separate violation.
  - IV.1: "Streaming of music sound recordings through the Spotify Platform shall only be made available
    to subscribers to the Premium Spotify Service"; widgets and preview clips are exempt.
  - III.4: "you can't create an application which plays content from a single source to several
    simultaneous listeners." V.2.2: preview clips "may only be used to promote the underlying content."
  - IV.2: no commercial use for streaming SDAs (paid cards or in-app purchases).
- **Playback surfaces**:
  - Web API `PUT /me/player/play`: "only works for users who have Spotify Premium", scope
    `user-modify-playback-state`, takes `uris` / `context_uri` / `device_id`
    ([ref](https://developer.spotify.com/documentation/web-api/reference/start-a-users-playback)).
  - Web Playback SDK creates "a local Spotify Connect device in your browser" and "requires a Spotify
    Premium subscription" ([docs](https://developer.spotify.com/documentation/web-playback-sdk)).
  - App Remote (iOS/Android) drives the installed Spotify app; tracks need `canPlayOnDemand` (§1.3).
  - Embeds: using them means accepting the Developer Terms ([docs](https://developer.spotify.com/documentation/embeds)).
    The "previews when logged out, full track when logged in" behaviour comes from Bopster's description,
    not from Spotify's docs. **[not verified at source]**
- **Nov 27 2024 changes**: new apps, and development-mode apps without a pending extension, lost
  "30-second preview URLs, in multi-get responses", plus recommendations, audio features, and
  algorithmic/editorial playlists
  ([blog](https://developer.spotify.com/blog/2024-11-27-changes-to-the-web-api)).
- **Quota**: development mode allows "Up to 5 authenticated Spotify users", each on an allowlist, and the
  owner needs Premium. Since May 15 2025, extended quota is open only to organizations: "Established
  Business Entity", "Launched Service", "at least 250k MAUs", key markets, commercial viability
  ([quota modes](https://developer.spotify.com/documentation/web-api/concepts/quota-modes),
  [blog 2025-04-15](https://developer.spotify.com/blog/2025-04-15-updating-the-criteria-for-web-api-extended-access)).
  This is why Bopster's "Spotify Advanced" is closed to new users **[inferred]**, and why a hobby clone
  can't reach the public through the Spotify Web API.

### Deezer

- Public, auth-free `GET https://api.deezer.com/track/<id>` returns `preview`. When I called it on
  2026-11-04, it returned a **signed, expiring** CDN URL
  (`cdnt-preview.dzcdn.net/...mp3?hdnea=exp=…~hmac=…`) and a `release_date`. **[verified by request]**
  That matches ADR 0002's "Preview URLs rotate". I could not render Deezer's terms or guidelines for
  game/quiz rules (the page needs a login). **[not verified]**

### Apple

- Apple Music API song attributes include `previews` (required) and `releaseDate` ("when known, in
  YYYY-MM-DD or YYYY format") ([Songs.Attributes](https://developer.apple.com/documentation/applemusicapi/songs/attributes-data.dictionary),
  read from the doc JSON). Generators also use the unauthenticated iTunes lookup API's `previewUrl`
  ([JonasScholl appleMusic.ts](https://github.com/JonasScholl/hitster/blob/main/app/src/utils/appleMusic.ts)).
  Full playback through MusicKit needs the user's Apple Music subscription (general knowledge;
  **not re-verified here**). I didn't check Apple's terms on games.

## 4. Implications for Cronotune

Read against [ADR 0002](../adr/0002-spotify-metadata-deezer-audio.md):

1. **ADR 0002 avoids the trap the Hitster ecosystem lives in.** Driving users' Spotify (App Remote,
   Connect, Web Playback SDK) means Premium for every listener, a ≤5-user cap unless you are a 250k-MAU
   business, and a direct conflict with Policy III.2 (games) and II.5 (metadata must be shown). Keeping
   Spotify offline-only, for curation by a single developer, stays clear of all three. Bopster's closed
   "Spotify Advanced" and the OSS author's dev-mode-only risk acceptance show the alternative isn't
   viable for a public app.
2. **Cronotune is already a server-side version of Hitster's design**, and the stronger one. Hitster
   keeps an *id → track* table and hides the answer by printing it on paper. Its JSON is world-readable,
   but it holds no title or year, only Spotify ids that anyone can look up. Cronotune keeps both the
   table and the answer on the server and proxies the audio bytes, so the client never sees an id, URL or
   title (ADR 0002). If Cronotune ever prints physical cards, encode an **opaque per-card id resolved by
   our server**, never a streaming link (that leaks the title, as fjlein-style cards do) and never a
   Deezer id (anyone can look it up through the public API).
3. **Previews are the same compromise Hitster makes for no-account players.** Hitify and the
   JonasScholl Apple path also stream 30-s previews from a public catalog. The difference is that they
   hand the preview URL to the client, which leaks the answer to anyone inspecting the network.
   Cronotune's proxy (ADR 0002) closes that hole. Re-resolving per round is right: Deezer preview URLs
   are signed and expire (verified above).
4. **The year problem is industry-wide.** QRSong! uses "AI and a human team" and Bopster has
   "Yearify". This supports ADRs 0005/0006/0008/0011 (source-voted, verified years only).
5. **Remaining risks:**
   - Deezer's terms on quiz/game use of previews are unverified (§3). Check them before any public launch.
   - Spotify Policy III.2 likely applies even to *offline seeding for a game*, if the seeder is read as an
     SDA "for" a game. Today it is low risk because it is single-user and build-time (ADR 0004), and it
     can be dropped as ADR 0002 already says.
   - One shared buffer serving many listeners is fine for Deezer under ADR 0002. It would breach Spotify
     III.4 if Spotify audio were ever used, which is one more reason never to switch.

## Unverified / open

- Exactly which SDK the Hitster app calls (App Remote vs Web API Connect), and where its no-account
  "fragment" audio comes from. Confirming it would need decompiling the APK.
- Which non-Spotify services the current Hitster app supports.
- Any Jumbo–Spotify agreement.
- QRSong!'s QR payload format and its playback SDK.
- Hitify's preview provider.
- Spotify Embed preview/full behaviour, as documented by Spotify itself.
- Deezer and Apple game/quiz terms.
