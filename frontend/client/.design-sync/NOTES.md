# design-sync notes

- **Tokens-only sync.** The app is Angular, so there are no React components to bundle. `.design-sync/entry.mjs` is an
  empty module used as `--entry`, and the converter reports `[ZERO_MATCH]` and treats the DS as tokens-only. What ships is
  `styles.css` (tokens from `src/styles.css` via `cssEntry`), the self-hosted fonts, and the conventions header.
- **Converter deps.** `react`, `react-dom` and `@types/react` are installed into `.ds-sync/node_modules` (the client has
  no React), and `--node-modules .ds-sync/node_modules` is passed.
- **Font fork.** `src/styles.css` uses root-absolute `url('/fonts/...')` (Angular serves `public/` at `/`). Stock
  `lib/css.mjs` leaves those as they are, so the fonts would 404 in Claude Design. `.design-sync/overrides/css.mjs`
  resolves them against `<pkg>/public`. On re-sync, diff it against the bundled `lib/css.mjs`.
- The build log line "4 dead @font-face block(s) dropped" is expected. It's the duplicate faces inside
  `_ds_bundle.css`, and `fonts/fonts.css` carries the working ones.
- **Render check.** There are no component cards, so validate runs with `--no-render-check`. The fonts and tokens were
  checked by hand by screenshotting a probe page in local headless Chrome (all 4 faces loaded).
- Command (from `frontend/client`):
  `node .ds-sync/resync.mjs --config .design-sync/config.json --node-modules .ds-sync/node_modules --entry ./.design-sync/entry.mjs --out ./ds-bundle --no-render-check [--remote .design-sync/.cache/remote-sync.json]`

## Re-sync risks

- Token names in `conventions.md` are hand-listed. Re-validate them against `ds-bundle/_ds_bundle.css` whenever
  `src/styles.css` changes.
- If `shared/ui/` primitives land, they're Angular, so they still can't ship as live components. Document their look in
  `conventions.md` instead.
- If the font file names or `public/fonts` location change, the fork's `public/` mapping needs checking.
