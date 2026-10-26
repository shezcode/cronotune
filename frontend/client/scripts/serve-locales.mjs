// `npm start`: one dev server per locale, laid out like production. Open http://localhost:4200/; it proxies /es/ to
// the Spanish server on :4201 (proxy.locales.mjs), so the language picker switches builds as nginx.conf does.
import { spawn } from 'node:child_process';

const servers = [
  spawn('ng', ['serve', '--host', '0.0.0.0', '--configuration', 'development'], {
    stdio: 'inherit',
  }),
  spawn('ng', ['serve', '--configuration', 'spanish'], { stdio: 'inherit' }),
];

const stopAll = () => servers.forEach((server) => server.kill());
process.on('SIGINT', stopAll);
process.on('SIGTERM', stopAll);
servers.forEach((server) =>
  server.on('exit', (code) => {
    stopAll();
    process.exitCode ||= code ?? 0;
  }),
);
