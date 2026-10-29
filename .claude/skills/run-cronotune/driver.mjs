// Line-oriented browser driver for Cronotune: one command per stdin line, piped or under tmux.
// Each `as <name>` is its own browser context (own localStorage = own guest player), so one run can seat several
// players in the same room. Needs playwright-core in $PW_DIR and an installed Chrome (see SKILL.md).
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
import readline from 'node:readline';

const require = createRequire(`${process.env.PW_DIR ?? `${process.env.HOME}/.cache/cronotune-pw`}/`);
const { chromium } = require('playwright-core');

const BASE = process.env.BASE_URL ?? 'http://localhost:4200';
const SHOTS = process.env.SHOTS_DIR ?? '/tmp/cronotune-shots';
mkdirSync(SHOTS, { recursive: true });

const browser = await chromium.launch({
  executablePath: process.env.CHROME ?? '/usr/bin/google-chrome',
  // The host's AppArmor blocks Chrome's sandbox; autoplay flag lets track previews start without a real click.
  args: ['--no-sandbox', '--autoplay-policy=no-user-gesture-required'],
});
const pages = new Map();
const errors = new Map();
let current;
let room = '';

async function as(name) {
  if (!pages.has(name)) {
    const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, locale: 'en-GB' });
    const page = await context.newPage();
    page.setDefaultTimeout(15000);
    errors.set(name, []);
    page.on('console', (m) => m.type() === 'error' && errors.get(name).push(m.text()));
    page.on('pageerror', (e) => errors.get(name).push(String(e)));
    pages.set(name, page);
  }
  current = name;
}

// `text=Foo` and CSS both go straight to Playwright's locator engine.
const loc = (sel) => pages.get(current).locator(sel).first();

const commands = {
  as: (name) => as(name),
  nav: (path) => pages.get(current).goto(new URL(path, BASE).href),
  click: (sel) => loc(sel).click(),
  fill: (rest) => {
    const [sel, ...value] = rest.split(' ');
    return loc(sel).fill(value.join(' '));
  },
  press: (key) => pages.get(current).keyboard.press(key),
  'wait-for': (sel) => loc(sel).waitFor(),
  'wait-url': (part) => pages.get(current).waitForURL((u) => u.href.includes(part)),
  text: async (sel) => console.log((await loc(sel).innerText()).trim()),
  // Saves the room code from the current /lobby|game|results/<code> URL; later lines can say $ROOM.
  room: async () => console.log((room = pages.get(current).url().split('/').pop().split('?')[0])),
  url: async () => console.log(pages.get(current).url()),
  eval: async (js) => console.log(JSON.stringify(await pages.get(current).evaluate(js))),
  screenshot: async (name) => {
    const file = `${SHOTS}/${name || `${current}-${Date.now()}`}.png`;
    await pages.get(current).screenshot({ path: file, fullPage: true });
    console.log(file);
  },
  errors: async () => console.log(JSON.stringify(errors.get(current))),
  sleep: (ms) => new Promise((r) => setTimeout(r, Number(ms))),
  quit: async () => {
    await browser.close();
    process.exit(0);
  },
};

await as('p1');
console.log('ready');
const rl = readline.createInterface({ input: process.stdin });
for await (const raw of rl) {
  const line = raw.trim().replaceAll('$ROOM', room);
  if (!line || line.startsWith('#')) continue;
  const [cmd, ...args] = line.split(' ');
  const fn = commands[cmd];
  if (!fn) {
    console.log(`? unknown command: ${cmd} (${Object.keys(commands).join(', ')})`);
    continue;
  }
  try {
    await fn(args.join(' '));
    console.log(`ok ${current}> ${line}`);
  } catch (e) {
    // Keep going: a failed step under tmux should not kill the session.
    console.log(`ERR ${current}> ${line}: ${e.message.split('\n')[0]}`);
  }
}
await browser.close();
