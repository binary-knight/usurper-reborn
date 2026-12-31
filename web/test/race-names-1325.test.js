'use strict';
// The website names the small race as the game does. The game's word stands in Localization under race.hobbit;
// the old word is in no text a visitor or an administrator can read.
const test = require('node:test');
const assert = require('node:assert');
const fs = require('node:fs');
const path = require('node:path');

const WEB = path.join(__dirname, '..');
const read = (...p) => fs.readFileSync(path.join(WEB, ...p), 'utf8');
const word = (lang) => JSON.parse(read('..', 'Localization', lang + '.json'))['race.hobbit'];
const LANGS = ['en', 'es', 'fr', 'hu', 'it', 'zh'];
const OLD = /hobbit|霍比特/i;

test('every language file of the site uses the word the game uses for the race', () => {
  for (const lang of LANGS) {
    const site = JSON.parse(read('lang', lang + '.json'));
    assert.ok(word(lang), lang);
    assert.strictEqual(site['classes.hobbit_name'], word(lang), lang);
    assert.ok(site['r1.classes_races'].includes(word(lang)), lang);
    for (const [key, text] of Object.entries(site)) assert.doesNotMatch(String(text), OLD, lang + ' ' + key);
  }
});

test('the landing page and the Steam page show the new name before any language file loads', () => {
  const line = read('index.html').split('\n').find((l) => l.includes('data-i18n="r1.classes_races"'));
  assert.ok(line.includes(JSON.parse(read('lang', 'en.json'))['r1.classes_races']));
  assert.ok(read('steam.html').includes('<h4>' + word('en') + '</h4>'));
  for (const page of ['index.html', 'steam.html']) assert.doesNotMatch(read(page), OLD, page);
});

test('the dashboard and the admin answers name race 1 as the game does', () => {
  const dash = /var RACE_NAMES = \[([^\]]*)\]/.exec(read('dashboard.html'))[1].split(',').map((s) => s.trim().slice(1, -1));
  const proxy = /const RACE_NAMES = \{([^}]*)\}/.exec(read('ssh-proxy.js'))[1].split(',').map((s) => /(\d+): '([^']*)'/.exec(s));
  assert.strictEqual(dash.length, 10);
  assert.strictEqual(dash[1], word('en'));
  assert.deepStrictEqual(proxy.map((m) => [Number(m[1]), m[2]]), dash.map((name, i) => [i, name]));
});
