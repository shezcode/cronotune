# Game rules page content spec

The `/rules` page explains the core player loop using the canonical terms in the root `CONTEXT.md` and the frozen rules in `spec.md` §2:

- A Track plays; the active player places its Card on their own Timeline by year.
- The active player has 45 seconds to name the title and artist and submit Placement. On expiry, Placement is auto-submitted after the latest Card as a normal attempt.
- A correct Placement keeps the Card on the Timeline; an incorrect Placement discards it.
- Correctly naming both title and artist on the active player's Turn earns one Token regardless of Placement correctness.
- Spending one Token skips the current Track; it returns to the bottom of the Deck and a fresh Track is drawn. At most one skip per Turn.
- First player to reach 10 Cards on their Timeline wins.
- The call to action links to `/play`.

The component uses the site header/footer and shared Button and Panel primitives. Its single page heading is “Game rules.”
