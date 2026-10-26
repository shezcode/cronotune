# Cronotune design conventions

Cronotune is a phone-first party music game. Its design system is **neobrutalist**: one light theme, a cream page with
black ink, bright accent fills, thick black borders, hard offset shadows (no blur), square corners, an uppercase
condensed poster face for display text and a grotesque for everything else.

## There are no library components here. Build with the tokens.

The production app is Angular, so `window.CronotuneDS` exports **nothing**. Write your own React markup and style it
**only** with the CSS custom properties from `styles.css`. Link `styles.css` once. It loads the fonts and the
tokens, and also sets the `body` defaults (`--surface-page` background, `--ink` text, `--font-ui` at `--text-md`)
and a global `:focus-visible` outline (`--focus-ring`). There are no utility classes, so don't invent a class
vocabulary. Use inline `style={{...}}` or a local stylesheet that only reads `var(--*)`.

## Token vocabulary (exact names)

- **Surfaces / ink:** `--surface-page` (cream), `--surface-raised` (white cards), `--ink` (all text, borders and shadows).
- **Accents:** `--accent-primary` (pink, the main call to action), `--accent-yellow`, `--accent-cyan`, `--accent-lime`.
- **Status:** `--status-correct` (lime), `--status-wrong` (red-orange), `--timer-warn`, `--timer-danger`.
- **Edges:** `--border` (3px solid ink), `--border-width`, `--radius` (always 0), `--shadow-hard` (4px offset),
  `--shadow-hard-lg` (6px offset), `--focus-ring`, `--focus-ring-offset`.
- **Type:** `--font-display` (Anton, display only, always `text-transform: uppercase`, `--font-weight-regular`,
  `--line-height-tight`) and `--font-ui` (Space Grotesk, everything else). Weights: `--font-weight-regular|medium|bold`.
  Sizes: `--text-xs|sm|md|lg|xl|2xl` for UI text, `--display-sm|md|lg|xl` for headlines. Line heights: `--line-height-body`.
- **Spacing:** `--space-1` through `--space-8` (0.25rem, 0.5, 0.75, 1, 1.5, 2, 3, 4rem). Use these for padding and gaps, never raw px.
- **Motion:** `--duration-fast|base|slow`, `--ease-snap`. These drop to 0ms under `prefers-reduced-motion`.

Do not use `--palette-*` directly. They are the raw layer, and the semantic tokens above point at them.

## Hard rules (WCAG 2.2 AA)

- Text on any accent or status fill is **always `var(--ink)`**, never white. Every fill reaches 4.5:1 against ink.
- Never use colour as the only signal: pair `--status-correct` and `--status-wrong` with a word or icon.
- No rounded corners, gradients, blurred shadows, tonal surfaces, or Material-style ripples.
- Interactive elements get `--border`. Raised elements (cards, buttons) also get a hard shadow.
- Design for a phone first: single column, large tap targets, `--space-4` page padding.

## Idiomatic snippet

```jsx
<section style={{ background: 'var(--surface-raised)', border: 'var(--border)', boxShadow: 'var(--shadow-hard-lg)',
                  padding: 'var(--space-5)', display: 'grid', gap: 'var(--space-4)' }}>
  <h1 style={{ fontFamily: 'var(--font-display)', fontWeight: 'var(--font-weight-regular)', fontSize: 'var(--display-md)',
               lineHeight: 'var(--line-height-tight)', textTransform: 'uppercase', margin: 0 }}>Guess the year</h1>
  <p style={{ margin: 0 }}>Place the song on your timeline.</p>
  <button style={{ font: 'inherit', fontWeight: 'var(--font-weight-bold)', background: 'var(--accent-primary)',
                   color: 'var(--ink)', border: 'var(--border)', borderRadius: 'var(--radius)',
                   boxShadow: 'var(--shadow-hard)', padding: 'var(--space-3) var(--space-5)' }}>Lock in</button>
</section>
```

The source of truth is `styles.css`. Its `@import`s are `_ds_bundle.css` (every token, with comments) and
`fonts/fonts.css`. Read it before styling.
