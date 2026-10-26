// Dev-server mirror of nginx.conf's locale routing, so the language picker's /en/ and /es/ links work under
// `npm start`. The English server (:4200, base /en/) uses this file; the Spanish server (:4201, base /es/) is reached
// through it and keeps the plain API proxy in proxy.conf.json.
import api from './proxy.conf.json' with { type: 'json' };

const SPANISH_DEV_SERVER = 'http://localhost:4201';

/** nginx.conf's $preferred_locale: the language picker's cookie, else the first of en/es in Accept-Language. */
function preferredLocale(req) {
  const chosen = /(?:^|;)\s*cronotune_locale=(en|es)(?:;|$)/.exec(req.headers.cookie ?? '');
  const accepted = /(?:^|,)\s*(en|es)(?:[-;,\s]|$)/.exec(req.headers['accept-language'] ?? '');
  return chosen?.[1] ?? accepted?.[1] ?? 'en';
}

export default {
  ...api,
  '/es': { target: SPANISH_DEV_SERVER, ws: true },
  // Root-relative shared assets (fonts, audio cues) use the English copy, as nginx.conf's `try_files $uri /en$uri`.
  '^/(fonts|sounds)/': { target: SPANISH_DEV_SERVER, bypass: (req) => `/en${req.url}` },
  // Old links and invite URLs open in the preferred locale, as nginx.conf's `location /`.
  '^/(?!en/|es/|api/|hubs/|fonts/|sounds/)': {
    target: SPANISH_DEV_SERVER,
    bypass: (req, res) => {
      const location = req.url === '/en' ? '/en/' : `/${preferredLocale(req)}${req.url}`;
      res.writeHead(302, { Location: location, Vary: 'Accept-Language, Cookie' });
      res.end();
      return req.url;
    },
  },
};
