# CronotuneClient

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 22.1.8.

## Development server

To start a local development server, run:

```bash
npm start
```

Once the server is running, open your browser and navigate to `http://localhost:4200/` (it redirects to `/en/`; see
[Interface languages](#interface-languages)). For the fake backend, run `npm run start:fake` instead. The application will automatically reload whenever you modify any of the source files.

## Code scaffolding

Angular CLI includes powerful code scaffolding tools. To generate a new component, run:

```bash
ng generate component component-name
```

For a complete list of available schematics (such as `components`, `directives`, or `pipes`), run:

```bash
ng generate --help
```

## Building

To build the project run:

```bash
ng build
```

This will compile your project and store the build artifacts in the `dist/` directory. By default, the production build optimizes your application for performance and speed.

## Running unit tests

To execute unit tests with the [Vitest](https://vitest.dev/) test runner, use the following command:

```bash
ng test
```

## Running end-to-end tests

For end-to-end (e2e) testing, run:

```bash
ng e2e
```

Angular CLI does not come with an end-to-end testing framework by default. You can choose one that suits your needs.

## Additional Resources

For more information on using the Angular CLI, including detailed command references, visit the [Angular CLI Overview and Command Reference](https://angular.dev/tools/cli) page.

### Interface languages

The UI ships in English (`/en/`) and Spanish (`/es/`), using Angular's built-in
`@angular/localize` and separate locale builds. Choose **EN / ES** with the toggle in the
site header. The URL keeps the choice through navigation and refreshes; changing
language reloads the same route, including its query parameters. Unprefixed links
(including room invitations) redirect to the locale last chosen with the toggle (the
`cronotune_locale` cookie), else the first of English/Spanish in the browser's
`Accept-Language`, else English. Both builds use the same
API and browser identity. The language picker is on the site pages, before joining
a room, so switching languages does not interrupt a live turn.

`npm run build` builds both production locales. The nginx config serves both SPA
fallbacks and the shared root-relative audio/font assets. `npm start` reproduces that
layout locally (`scripts/serve-locales.mjs`): English on :4200 under `/en/`, Spanish on
:4201 under `/es/`, and `proxy.locales.mjs` makes :4200 proxy `/es/` to the Spanish server
and redirect unprefixed paths, as nginx does. Open :4200 and the language picker switches
builds, as in production. The Spanish server runs with `prebundle: false` because both
dev servers would otherwise overwrite the same Vite dependency cache.

UI copy uses template `i18n` / `i18n-aria-label` markers and `$localize` for TypeScript
messages. Run `npm run extract-i18n` after editing copy, then update
`src/locale/messages.es.json` to match `messages.en.json`, keeping all `{$...}`
placeholders. Production builds fail on missing translations. Keep complete phrases
and their interpolated values together so translations can reorder them. Server
game errors are translated by their stable error codes; raw server prose is not
UI copy.

Track titles, artists, years, player names, room codes and deck catalogue data are
not translated. The page-wide `translate="no"` and Google `notranslate` opt-out
remain intentionally: browser translators can replace the text nodes Angular
updates and break live game text (#49), even with a localized interface (#90).
