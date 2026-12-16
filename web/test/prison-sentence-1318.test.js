'use strict';
// 1.3.18: the admin page shows the days left of a prison sentence as the game counts them (PrisonSentence), and a
// sentence set there counts from that moment. The functions and the edit route are cut from web/ssh-proxy.js.
const test = require('node:test');
const assert = require('node:assert');
const vm = require('node:vm');
const Database = require('better-sqlite3');
const { slice, proxySource } = require('./balance-api-harness');

function load() {
  const src = proxySource();
  const db = new Database(':memory:');
  db.exec('CREATE TABLE players (username TEXT, player_data TEXT); CREATE TABLE online_players (username TEXT);' +
    ' CREATE TABLE wizard_log (wizard_name TEXT, action TEXT, target TEXT, details TEXT, created_at TEXT);');
  let body = {};
  const ctx = { db, dbWrite: db, JSON, Intl, Date, readBody: async () => body, sendJson(res, status, data) { res.status = status; res.data = data; } };
  vm.createContext(ctx);
  const api = vm.runInContext(slice(src, "// 1.3.18: the days left of a player's prison sentence", 'function truncate(str, max) {') +
    `\nasync function edit(method, playerUsername, playerAction, req, res) {\n${slice(src, '  // POST /api/admin/players/:username/edit', '  // GET /api/admin/players/:username/raw')}\n}` +
    '\n;({ prisonDaysLeft, edit });', ctx);
  const save = (player) => { db.exec('DELETE FROM players'); db.prepare('INSERT INTO players VALUES (?, ?)').run('cellmate', JSON.stringify({ player })); };
  const stored = () => JSON.parse(db.prepare('SELECT player_data FROM players').get().player_data).player;
  const edit = async (changes) => { body = { changes }; const res = {}; await api.edit('POST', 'cellmate', '/edit', {}, res); assert.strictEqual(res.status, 200, JSON.stringify(res.data)); };
  return { left: (p, now) => api.prisonDaysLeft(p, new Date(now)), save, stored, edit, src };
}

test('the days left follow the 7 PM Eastern days, as in the game', () => {
  const { left } = load();
  for (const [days, counted, now, want] of [
    [7, '2026-12-01T12:00:00Z', '2026-12-01T23:59:00Z', 7], [7, '2026-12-01T12:00:00Z', '2026-12-02T00:00:00Z', 6],
    [1, '2026-12-01T23:59:59Z', '2026-12-02T00:00:00Z', 0], [7, '2026-12-01T12:00:00Z', '2026-12-08T12:00:00Z', 0],
    [3, '2026-07-01T12:00:00Z', '2026-07-01T23:00:00Z', 2], [5, '2026-10-31T12:00:00Z', '2026-11-02T12:00:00Z', 3],
    [5, '2027-03-13T12:00:00Z', '2027-03-15T12:00:00Z', 3], [4, '2026-12-05T12:00:00Z', '2026-12-01T12:00:00Z', 4],
    [0, '2026-12-01T12:00:00Z', '2026-12-04T12:00:00Z', 0],
  ]) assert.strictEqual(left({ daysInPrison: days, prisonCountedAt: counted }, now), want, `${days} from ${counted} at ${now}`);
});

test('a save from before 1.3.18 counts from its last daily reset, and one with no known time keeps its days', () => {
  const { left } = load();
  const none = '0001-01-01T00:00:00';
  assert.strictEqual(left({ daysInPrison: 7, prisonCountedAt: none, lastDailyResetBoundary: '2026-12-01T12:00:00Z' }, '2026-12-04T12:00:00Z'), 4);
  assert.strictEqual(left({ daysInPrison: 7, lastDailyResetBoundary: none }, '2026-12-04T12:00:00Z'), 7);
  assert.strictEqual(left({}, '2026-12-04T12:00:00Z'), 0);
});

test('an edit of the days counts from now, and an edit of another field leaves the time alone', async () => {
  const t = load();
  t.save({ daysInPrison: 2, prisonCountedAt: '2026-01-01T00:00:00Z', gold: 1 });
  await t.edit({ 'player.gold': 50 });
  assert.deepStrictEqual(t.stored(), { daysInPrison: 2, prisonCountedAt: '2026-01-01T00:00:00Z', gold: 50 });
  await t.edit({ 'player.daysInPrison': 5 });
  assert.strictEqual(t.stored().daysInPrison, 5);
  assert.ok(Math.abs(Date.parse(t.stored().prisonCountedAt) - Date.now()) < 60000);
  assert.strictEqual(t.left(t.stored(), Date.now()), 5);
  assert.match(t.src, /daysInPrison: prisonDaysLeft\(p, new Date\(\)\),/);
});
