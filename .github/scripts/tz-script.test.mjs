// node --test .github/scripts: the head script of src/Web/Components/App.razor that stores the browser's time zone in the tz cookie: when it reloads the page.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import vm from 'node:vm';

const code = /<script>(\(function\(\)\{try\{var z=.*?)<\/script>/s.exec(readFileSync(new URL('../../src/Web/Components/App.razor', import.meta.url), 'utf8'))[1];

/** Runs the script in a page that has `cookie` (what document.cookie reads), keeps the cookie it writes only when `cookies`, and a sessionStorage that holds `flag`. */
function run({ cookie = '', cookies = true, agent = 'Mozilla/5.0 Chrome/130', zone = 'Europe/Paris', flag = null, storage = true } = {}) {
  const page = { cookie, reloads: 0, written: [], flag };
  const document = {
    get cookie() { return page.cookie; },
    set cookie(v) { page.written.push(v); if (cookies) page.cookie = (page.cookie ? page.cookie + '; ' : '') + v.split(';')[0]; },
  };
  const sessionStorage = {
    getItem: () => { if (!storage) throw new Error('blocked'); return page.flag; },
    setItem: (_, v) => { if (!storage) throw new Error('blocked'); page.flag = v; },
  };
  vm.runInNewContext(code, {
    document, sessionStorage, navigator: { userAgent: agent },
    location: { reload: () => { page.reloads++; } },
    Intl: { DateTimeFormat: () => ({ resolvedOptions: () => ({ timeZone: zone }) }) },
  });
  return page;
}

test('a first visit stores the zone (secure) and reloads once', () => {
  const p = run();
  assert.equal(p.reloads, 1);
  assert.match(p.written[0], /^tz=Europe\/Paris;.*;secure$/);
});

test('a visit that already carries the zone does nothing', () => {
  const p = run({ cookie: 'a=1; tz=Europe/Paris' });
  assert.deepEqual([p.reloads, p.written.length], [0, 0]);
});

test('a travelled visitor gets the cookie updated without a reload', () => {
  const p = run({ cookie: 'tz=Asia/Tokyo' });
  assert.deepEqual([p.reloads, p.written.length], [0, 1]);
});

test('a client that drops the cookie between loads reloads once per session, not forever', () => {
  const first = run({ cookies: false });
  assert.equal(first.reloads, 0, 'the write did not stick: no reload');
  const kept = run({ cookie: '' });
  assert.equal(kept.reloads, 1);
  const again = run({ flag: kept.flag }); // the cookie was cleared, the tab's sessionStorage was not
  assert.equal(again.reloads, 0);
});

test('a crawler, a browser without sessionStorage or without a zone is never reloaded', () => {
  assert.equal(run({ agent: 'Mozilla/5.0 (compatible; Googlebot/2.1)' }).reloads, 0);
  assert.equal(run({ agent: 'Mozilla/5.0 HeadlessChrome/130' }).reloads, 0);
  assert.equal(run({ storage: false }).reloads, 0);
  assert.equal(run({ zone: '' }).reloads, 0);
});
