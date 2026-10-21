# A neobrutalist design system on the CDK, without Angular Material

The first UI was default Angular Material 3 with hand-written per-component CSS and no tokens of its own, and
it looked generic and unfinished. We replaced it with our own neobrutalist design system: one light theme, a
cream background with black ink, a single brand palette of bright accents, thick black borders, hard offset
shadows, square corners, and a condensed poster typeface for display text over a grotesque for the UI. It is
built from plain CSS custom properties and our own primitives in `shared/ui/`. `@angular/material` was
removed and `@angular/cdk` kept for drag-drop, focus handling and overlays.

WCAG 2.2 AA is a hard rule. Bright fills limit which text colours can sit on them, so text on an accent fill is
black ink, and colour is never the only signal.

## Considered Options

- **Restyle Material through its tokens.** Rejected: Material's look (rounded shapes, tonal surfaces, soft
  elevation, ripples) is the opposite of neobrutalism, every override fights its internals on upgrade, and the
  app only used its buttons and snackbar.
- **Tailwind.** Rejected: it would mean rewriting every template for no gain at this size. Native custom
  properties fit the existing per-component CSS.
- **Selectable themes or dark mode.** Rejected: each extra theme multiplies the contrast work for little
  payoff in a phone party game.

## Consequences

- Don't reintroduce Material components. New UI pieces belong in `shared/ui/`.
- The redesign is checked by hand on a phone and with axe DevTools, not by automated visual or contrast tests.
