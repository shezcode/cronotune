# HitsterClient

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 22.1.8.

## Development server

To start a local development server, run:

```bash
ng serve
```

Once the server is running, open your browser and navigate to `http://localhost:4200/`. The application will automatically reload whenever you modify any of the source files.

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
`@angular/localize` and separate locale builds. Choose **English / Español** in the
site header. The URL keeps the choice through navigation and refreshes; changing
language reloads the same route, including its query parameters. Old unprefixed
links (including room invitations) redirect to English. Both builds use the same
API and browser identity. The language picker is on the site pages, before joining
a room, so switching languages does not interrupt a live turn.

`npm run build` builds both production locales. The nginx config serves both SPA
fallbacks and the shared root-relative audio/font assets. For local development,
`npm start` serves English; `npm start -- --configuration spanish` serves Spanish.
Switch between dev-server configurations to change language locally; the language
links themselves target the production URL structure.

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
