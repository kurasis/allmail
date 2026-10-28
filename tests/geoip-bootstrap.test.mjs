import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import vm from 'node:vm';

// Exercise the exact production expression. Browser/proxy/CORS semantics are tested on Windows.
const source = readFileSync(new URL('../src/ProtonProfiles.App/Browser/AutoTimeZoneBootstrap.cs', import.meta.url), 'utf8');
const expression = source.match(/var expression = \$\$"""([\s\S]*?)""";/)[1]
  .replace('{{JsonSerializer.Serialize(new[] { ipv4Url, ipv6Url })}}', '["https://v4.invalid/","https://v6.invalid/"]');

async function run(fetch, timers = {}) {
  const timersLeft = new Set();
  const context = vm.createContext({fetch, AbortController, TextDecoder,
    setTimeout: timers.setTimeout ?? ((fn, ms) => { const id = setTimeout(fn, ms); timersLeft.add(id); return id; }),
    clearTimeout: id => { clearTimeout(id); timersLeft.delete(id); }});
  try { return JSON.parse(JSON.stringify(await vm.runInContext(expression, context))); }
  finally { for (const id of timersLeft) clearTimeout(id); }
}

test('IPv4 works with unavailable IPv6 and uses no credentials, cache, redirects or referrer', async () => {
  const calls = [];
  const result = await run(async (url, options) => {
    calls.push(options);
    return url.includes('v4.') ? new Response('{"ip":"81.2.69.160"}') : new Response('', {status:503});
  });
  assert.deepEqual(result, [{status:'Success', ip:'81.2.69.160'}, {status:'HttpError', httpStatus:503}]);
  assert.equal(calls.length, 2);
  for (const options of calls) {
    assert.equal(options.credentials, 'omit'); assert.equal(options.cache, 'no-store');
    assert.equal(options.redirect, 'error'); assert.equal(options.referrerPolicy, 'no-referrer');
  }
});

test('network errors contain no raw URL, response or exception text', async () => {
  assert.deepEqual(await run(async () => {throw new Error('secret-token https://private.invalid/');}),
    [{status:'NetworkError'}, {status:'NetworkError'}]);
});

test('timeout is distinct from a network error', async () => {
  assert.deepEqual(await run(async (_, {signal}) => {
    assert.equal(signal.aborted, true); throw new Error('aborted');
  }, {setTimeout: fn => {fn(); return 0;}}), [{status:'Timeout'}, {status:'Timeout'}]);
});

for (const body of ['<html>denied secret-token</html>', '{"ip":42}', '{"ip":"'+'x'.repeat(46)+'"}', 'null']) {
  test('invalid body is reduced to a closed category: ' + body.slice(0, 20), async () => {
    assert.deepEqual(await run(async () => new Response(body)), [{status:'InvalidResponse'}, {status:'InvalidResponse'}]);
  });
}

test('oversized streams are cancelled without exporting their contents', async () => {
  let cancelled = 0;
  const result = await run(async () => ({ok:true, body:{getReader:() => ({
    read:async () => ({done:false, value:new Uint8Array(1025)}),
    cancel:async () => {cancelled++;},
  })}}));
  assert.deepEqual(result, [{status:'TooLarge'}, {status:'TooLarge'}]); assert.equal(cancelled, 2);
});
