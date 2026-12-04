<!-- doc: checked 1.3.17; sources: tools/wiki-build, Scripts/Systems/WikiDataExporter.cs, web/wiki-bot.js, web/wiki-search.js, web/ssh-proxy.js, scripts-server/wiki-bot.env.example, scripts-server/usurper-web.service, .github/workflows/ci-cd.yml, .github/workflows/wiki-suggestion.yml, .github/workflows/wiki-suggestion-guard.yml -->
# Wiki build and review

The launch wiki has English prose in `DOCS/wiki/`, generated references and a
static build in `web/wiki/`. The generated tree is ignored by git. Production
publication uses the existing release or owner-approved deployment pipeline;
never edit or deploy the production wiki by hand.

## Build and preview

Use Node.js 22 for the build/review tools and their SQLite tests. This keeps
the tests on the existing web runtime's SQLite dependency generation. Newer
Node versions can fail during native-addon cleanup even after compilation.

```sh
dotnet run --project usurper-reloaded.csproj -c Release -- --export-wiki wiki-data
npm ci --prefix tools/wiki-build
npm run build --prefix tools/wiki-build
npm test --prefix tools/wiki-build
cd tools/wiki-build
npx playwright install chromium
npm run test:browser
node serve.js
```

Open `http://127.0.0.1:4173/wiki/`. The preview server listens only on loopback.
Stop it with Ctrl-C. Browser checks use the same server automatically.

The builder takes optional data/output directories:
`node tools/wiki-build/build.js <data-directory> <output-directory>`.
Use `WIKI_DATA_DIR` for Node tests against an alternate export. Do not build into
a directory containing hand-written files. CI starts from a clean checkout;
the release downloads its validated wiki artifact before packaging `web/`.
Automated deployment removes only `/opt/usurper/web/wiki` before extraction so
deleted pages cannot stay live. It refuses a symlink at that path.

Since 1.3.17 the build also renders a Simplified Chinese wiki at `/wiki/zh/`
from the guides in `DOCS/wiki/zh/`, which carry the same front matter with
`path: /wiki/zh/...`. Each locale has its own section landing pages,
breadcrumbs and `search-index.json` under `/wiki/<locale>/`, and each page
header links to the same page in the other language (or to that language's
home when there is none). Chinese pages take their labels from
`web/lang/zh.json`, the generated reference text from
`tools/wiki-build/wiki-zh-text.js` and `wiki-zh-generated.json`, and entity
names from the exported `name.zh` values, falling back to English.

## Author a guide

Every Markdown page starts with these four fields:

```text
---
title: Guide title
path: /wiki/en/section/page/
checked: 1.2.0
sources: Scripts/Core/GameConfig.cs, DOCS/release-notes/RELEASE_NOTES_1.2.0.md
---
```

The layout supplies the only level-one heading. Start guide headings at level
two. Use absolute, slash-terminated wiki links. Keep URLs stable when titles
change. `checked` is the version against which a person checked the prose,
not a value to advance automatically when the game version changes.
A guide may also carry `history` lines, described below.
A source is `README.md`, a `.cs`, `.md` or `.js` file under `Scripts/`, `DOCS/` or
`web/`, or (since 1.3.10) a `.html` file under `web/`; the file must exist or the
build fails (`tools/wiki-build/build.js`).
Entity URLs use stable IDs rather than translated names. Spell keys such as
`Cleric:1` use `Cleric-1` in the URL to keep directory names portable.

Numbers should come from directives, not copied tables:

```text
{{table:items slot=MainHand}}
{{table:classes}}
{{table:class-roles}}
{{table:class-equipment}}
{{table:weapon-templates}}
{{table:proficiency}}
{{table:xp-levels}}
{{table:mental-recovery}}
{{table:races}}
{{table:spells classId=Cleric}}
{{table:abilities}}
{{table:gods}}
{{table:favor}}
{{table:mental}}
{{table:monsters}}
{{table:bosses}}
{{table:secret-bosses}}
{{table:achievements}}
{{table:balance}}
{{table:beasts}}
{{table:companions}}
{{table:ally-stances}}
{{table:materials}}
{{table:old-god-rewards}}
{{table:enchants}}
{{table:gear-sets}}
{{table:loot-rarity}}
{{table:home-upgrades}}
{{table:herbs}}
{{table:statuses}}
{{table:target-weights}}
{{table:combat-regeneration}}
{{table:monster-abilities}}
{{table:dungeon-floors}}
{{table:outposts}}
{{table:wilderness-regions}}
{{table:druid-shrines}}
{{table:gauntlet-tiers}}
{{table:gauntlet-champions}}
{{table:merc-ranks}}
{{table:merc-contracts}}
{{table:god-ranks}}
{{table:divine-boons}}
{{table:alignment-types}}
{{table:faction-ranks}}
{{table:faction-bonuses}}
{{table:world-events}}
{{table:old-god-mechanics}}
{{table:monster-guards}}
{{table:world-boss-rewards}}
{{god:Solarius}}
{{monster-family:Undead}}
{{balance:MentalInnSleepGain}}
{{percent:ClericDivineGraceBonus}}
```

`{{percent:Key}}` prints a fraction constant as a whole percent: 0.25 prints 25.
`class-roles` writes one section per class under a level-four heading, and
`weapon-templates` one section per weapon and shield type under a level-three
heading. The
`class-equipment` counts come from the game's own equip check on shop stock.
Bows are left out of both equipment tables. The character constants a guide
can print are in the `constants` block of `characters.json` in the export.
`beasts`, `companions` and `ally-stances` come from `party.json`: a beast's
level is the higher of its region's level and its own, and a companion's
weapon types are the main hand types its own rule admits. The party constants
in the `constants` block of `party.json` print the same way; a party constant
may not reuse a name another dataset prints.
`materials`, `old-god-rewards`, `enchants`, `gear-sets`, `loot-rarity`,
`home-upgrades` and `herbs` come from `economy.json`. The enchant tiers, the
loot rarity table and the Home upgrade prices are private to their game files
and are read by reflection, so renaming one fails the export. A named enchant's
effect is what the game's own enchant code adds to a bare item. A counter
enchant's row says instead which Old God's fight it is for, the two abilities
it holds back there and that it removes that god's divine armor.
`old-god-rewards` folds itself under a spoiler: it names each Old God's material
and the artifacts. The economy constants print like the party constants and
may not reuse a name either.
`statuses`, `target-weights` and `combat-regeneration` come from `combat.json`.
A status's flags and its damage per round are the game's own status rules,
and whether it ends by itself is tested on a character the export makes. A
class's target weight is the game's own targeting weight for a fight leader
of that class whose armor power and maximum HP add nothing. Regeneration is
the game's own round-end mana and combat stamina rule, with one armor piece of
each weight. The balance table leaves out the six values no game code reads.
The combat constants print like the party constants and may not reuse a name
either.
`monster-abilities`, `dungeon-floors`, `outposts`, `wilderness-regions`,
`druid-shrines`, `gauntlet-tiers`, `gauntlet-champions`, `merc-ranks` and
`merc-contracts` come from `world.json`. A monster ability's numbers are what
the game's own ability code does over a fixed set of seeds, for a level 20
monster at half its HP: the fields of its result the combat engine reads, and
every number of the monster it changes; a number that varies prints as a range,
and the export also marks an ability that changes when the monster or the
target is badly hurt or on a second use. Only abilities some monster carries
are listed. A floor's rooms are the game's own generated floor, and its boss
name, the outposts' prices and the Sellsword contracts are read from private
game members by reflection, so renaming one fails the export. The world
constants print like the party constants and may not reuse a name either.
An outpost good that sells at a multiple of the town price has no `price` and
carries `townPriceFactor` instead (1.3.10); the outposts table prints it as
"(N x the town price)".
A secret boss carries its reward and only the stats its fight reads.
`god-ranks`, `divine-boons`, `alignment-types`, `faction-ranks`,
`faction-bonuses`, `world-events`, `old-god-mechanics`, `monster-guards` and
`world-boss-rewards` come from `realm.json`. A god rank's numbers are the
Pantheon's own rank functions. An alignment type's effects are what the game's
alignment code gives a character of that type. A faction's rank needs the
reputation the game's private rank-up rule asks for, and its bonuses are the
game's own rank-scaled getters, read on an object whose constructor never runs,
so the shared faction system is left alone. A world event's days and factors
are the game's own private event maker over a fixed set of seeds, and its
seasons are the ones in which the game's own daily roll draws it.
`old-god-mechanics` folds itself under a spoiler: it names the Old Gods and
their fight setup, read from the game's private boss setup. The monster guards
use the King's own formulas, and the world boss pay is the game's own reward
math for one player. The races table also shows the NPC lifespan. The realm
constants print like the party constants and may not reuse a name either.

Other balance constants use their exact exported keys. Labels and table headings spell the stat "defense", as the game text does; the exact keys and constant names keep "Defence" (the game's own gear set bonus row now spells "Defense" as well). The export gives a class's growth per level as the average of its level 2 and level 3 gains, so a gain that alternates by level shows a half step (the Voidreaver's Constitution is 1.5). Unknown entities,
directives, filters, source paths, local links and anchors fail the build.
Dataset schema and game versions must agree. Item and class references are
checked against exported classes. HTML in Markdown is not executed; exported
strings are escaped. Do not add raw HTML, emoji or long dash punctuation.

### Guide history

A guide can record how the feature it describes changed, one frontmatter
line per version, after the four fields:

```text
history: 1.2.4 | Prayer at the Temple now restores more Mental.
history: 1.2.3 | none
```

Each line is `history: <x.y.z> | <one sentence>` or `history: <x.y.z> | none`.
The build rejects a version that is not three numbers, an empty sentence,
two lines for the same version, `none` and a sentence for the same version,
and a version newer than the game version of the wiki export. Any other
unknown frontmatter field is still an error. The sentence follows the content
rules above: no long dashes, no emoji.

History starts at 1.2.3. Older versions are not reconstructed; the release
notes and the changelog page cover them.

The page shows a "Changes by version" section at the end of the guide, above
the footer, newest version first. `none` lines are never shown, and a guide
with no sentence shows no section. History sentences are not in the search
index, the page description or Discord Ask excerpts, so they never outrank the
guide's own prose; the label is `wiki.history` in `web/lang/en.json`.

The version bump writes the lines: for every guide the drift check lists (see
below), add one line for the new version. Write a player-facing sentence about
what changed in the feature the page describes, facts only, no dashes. Write
`none` when the source change has nothing a player can see. Set
`GameConfig.Version` and re-export `wiki-data` first; the build rejects a line
newer than the exported game version. A suggestion draft must keep every
history line the page already has; the validator refuses one that drops or
alters a line.

Use a disclosure for hidden odds, secret encounters and late story:

```text
:::spoiler Spoiler: descriptive warning
Content the player chooses to reveal.
:::
```

Do not nest disclosures. Secret boss pages are not generated separately.
Disclosure text and headings are excluded from the search index, page
descriptions and Discord answers. A guide's index entry lists its disclosures
by their summary line only, so search can find the page and Ask can say that
the answer is behind that spoiler on the linked page without stating it. Known
secret names are also redacted from public search text. Spoilers are discoverable by viewing page HTML; this is a
reader preference, not access control.

## Drift check

`tools/wiki-build/drift.js` checks that hand-written guides still match the
game. It reads the English guides only; the guides under `DOCS/wiki/zh/` are
skipped (1.3.17). The game version is `GameConfig.Version` in
`Scripts/Core/GameConfig.cs`; `--version X` overrides it. For each guide:

- `checked` equal to the game version: current.
- `checked` older than the game version: every file in `sources` is compared
  with `git diff v<checked> HEAD`. A changed file, or one that did not exist at
  that tag, makes the guide stale. The tag `v<checked>` must exist; a missing
  tag is an error.
- `checked` newer than the game version: an error.
- A `sources` file that no longer exists makes the guide stale.

History rule. The rule is active only while the game version has no git tag
`v<version>` yet, that is while a release is being prepared. The previous
release is then the highest existing `v<x.y.z>` tag below the game version,
compared by number, not by tag date. Every guide with at least one `sources`
file that changed, or did not exist, between that tag and `HEAD` must have a
`history` line for the game version, a sentence or `none`. Each guide missing
one is listed with its changed files. After the release is tagged the rule is
inactive and reports nothing. With no lower tag (a clone without tags) it is
also inactive; fetch tags before release prep. The first report line says
which case applies.

It also checks coverage: every `Scripts/Locations/*Location.cs` must appear in
some guide's `sources` or in `tools/wiki-build/coverage-allowlist.txt`, one file
name per line followed by the reason it needs no guide.

The report lists each guide missing a history line, each stale guide with its
changed files and the command that shows each diff, each uncovered location
and each error.

```sh
node tools/wiki-build/drift.js --warn
node tools/wiki-build/drift.js --fail --version 1.2.1
node tools/wiki-build/drift.js --mode fail
```

`--mode warn` and `--mode fail` are the same as `--warn` and `--fail`; CI
passes `--mode`.

Run it from a clone with full history and tags (`git fetch --tags origin`).
Warn mode always exits 0. Fail mode exits 1 when anything is listed. In CI the
`wiki` job fetches full history and runs the check after the build. Ordinary
pull requests and pushes get warning annotations and pass. Pull requests whose
head branch starts with `release-`, `release` events and manual deploys run in
fail mode, so a stale guide fails the `wiki` job and blocks `deploy-server`.

To re-check a stale guide:

1. Read each diff the report prints.
2. Update the prose where the change affects what the guide says. Facts come
   from code; the content rules above apply.
3. Set `checked` to the game version, even if no prose changed. Add or remove
   `sources` entries if the guide's subject moved to another file.

Release prep, before opening the release pull request: set
`GameConfig.Version` to the new version (or pass `--version` with it until the
bump lands), run `node tools/wiki-build/drift.js --fail`, re-check every stale
guide, add a history line to every guide listed as missing one, resolve every
uncovered location, and repeat until the check passes. Then run the
documentation check, `node tools/wiki-build/doc-check.js`, and repeat until it
passes too.

### Documentation check

`tools/wiki-build/doc-check.js` covers the Markdown files outside the wiki:
every `.md` file at the repository root and at the top level of `DOCS/`
(`DOCS/wiki` and `DOCS/release-notes` are outside it). Line 1 of each file is
one marker, either `<!-- doc: checked 1.3.4; sources: Scripts/Server/MudServer.cs, web/ssh-proxy.js -->`
for a current doc or `<!-- doc: historical -->` for a plan or record kept as
it was. A current doc's sources are repository paths, files or folders. The
check fails on a file with no marker or a bad one, a current doc with no
sources, a listed source that does not exist, and a checked version newer than
the game version. While a release is being prepared (the same rule as the
drift check's history rule: no tag `v<version>` yet, previous release the
highest lower tag), it also fails on a current doc whose checked version is
older than the game version and one of whose sources changed since the
previous release. To clear that, read the doc against the changed code,
correct it, and set its checked version to the game version. The CI `wiki`
job runs it after the drift check, in every mode.

Shared website labels live in `web/lang/`. Launch guides are English only.
Generated translated names are included only where the exporter found a real
localization key; English fallback is not advertised as a translation.

## Enable Discord Ask and Suggest

After owner review and deployment, configure the web service environment using
`scripts-server/wiki-bot.env.example`:

- `DISCORD_BOT_TOKEN`: the existing bot token. Keep it only on the server.
- `DISCORD_WIKI_CHANNEL_IDS`: comma-separated allowed Discord channel IDs.
- `DISCORD_WIKI_HELPER_ROLE_ID`: one or more comma-separated trusted role
  IDs; a member with any of them may Suggest. Empty disables Suggest, not Ask.
- `WIKI_SITE_ORIGIN`: the HTTPS site origin, with no path or credentials.

Enable the bot's Message Content intent and channel read/send permissions.
Wiki-only operation does not require a gossip channel. Do not test by sending
unsolicited messages to a live channel. Local tests use fake Discord messages
and an isolated SQLite database.

Ask handles a bot mention only when the wiki bot is enabled (at least one
channel in `DISCORD_WIKI_CHANNEL_IDS`) and the message is a guild message in one
of those channels. It then consumes the mention and never relays it to game
gossip, including when the request fails. Every other message, including a bot
mention in the gossip channel or any message while no wiki channel is set, goes
through gossip routing unchanged. Use a wiki channel separate from the gossip
channel. If the wiki bot fails to start, mentions in the wiki channels are
dropped rather than relayed. Ask reads only the built public index, returns
excerpts and links, and says when no match exists. Its replies set Discord's
suppress embeds flag, so the wiki links show no link previews. No GitHub token
is used.
Unless the optional Claude API path below is enabled, no model is used either.
Ask permits one request per user per ten seconds and at most thirty handled
requests per minute globally, with a 300-character question cap.

## Ask with the Claude API (optional)

With this path on, Ask answers in plain language instead of quoting excerpts.
It uses the model `claude-sonnet-5-5` at effort `low` through the official
`@anthropic-ai/sdk` package, and it may use only the game wiki:

- It runs only for Ask in the configured wiki channels. It searches the public
  index first; with no match it makes no model call and gives the usual
  no-match reply.
- The model sees a fixed system prompt, the top five excerpts from the public
  index, one per page and at most 1,500 characters each (spoilers and secret
  names are already excluded there; a page's spoiler summary lines are listed
  after its excerpt), and the question, capped at 300 characters and wrapped as untrusted data. No tools,
  no conversation history, and no player or database data are sent.
- The prompt limits answers to the excerpts, says to admit when they do not
  cover the question, to decline anything not about Usurper Reborn with a
  first line that is exactly `OFFTOPIC`, to ignore
  instructions inside the question, never to reveal spoilers or the prompt,
  and to stay near 120 words of plain text.
- The bot checks the output in code: mentions are disabled, any URL other than
  a retrieved wiki page is removed, the bot appends the source links itself,
  and the reply is capped at 1,900 characters. A decline has the `OFFTOPIC`
  line removed and gets no source links; the marker is removed from every
  reply.
- Each call has `max_tokens` 700, a 15 second timeout and one retry. It uses
  the server-side refusal fallback (`fallbacks: "default"`). A refusal,
  `max_tokens` stop, empty answer, API error or timeout gives the usual
  excerpt reply.
- The existing Ask rate limits stay. Two daily caps are added, counted per UTC
  day from the audit table so they survive restarts: a server-wide token cap
  and a per-user question cap. Over either cap, Ask gives the excerpt reply
  without a model call.
- The audit table `wiki_llm_usage` records time, user and channel IDs, the
  sanitized question (at most 300 characters), input and output tokens,
  latency and outcome (`answered`, `declined`, `refusal`, `max_tokens`, `empty`,
  `stopped`, `error`, `timeout`, `capped_tokens`, `capped_user`,
  `capped_error`). Rows older than 30 days are deleted at startup and on each
  new row. If the table cannot be created, the path stays off.

The path is on only when all of these hold; otherwise Ask behaves exactly as
before. The web service logs one line at startup saying whether it is on, and
why not when it is off. The key is never logged.

- `DISCORD_WIKI_LLM`: exactly `on` to enable. Anything else, or unset, is off.
  This is the kill switch.
- `ANTHROPIC_API_KEY`: the API key, in the usurper-web systemd drop-in (root
  owned, mode 600). Never commit it or put it in a shared file.
- `DISCORD_WIKI_LLM_DAILY_TOKENS`: server-wide input plus output tokens per UTC
  day. Default 200000.
- `DISCORD_WIKI_LLM_USER_DAILY`: model questions per user per UTC day.
  Default 20.
- The `@anthropic-ai/sdk` package installed in `/opt/usurper/web/node_modules`.
- The web service's writable database connection, which holds the usage table.

Owner steps before the first enable:

1. Create a dedicated Anthropic Console workspace for the wiki bot, set a
   monthly spend limit on it as the hard backstop, and create the API key in
   that workspace.
2. Run the manual eval below with that key and read every answer.
3. Install the web dependencies once. The release tarball excludes
   `node_modules`, and deploys do not run npm. `npm ci` replaces every web
   dependency with the versions pinned in `web/package-lock.json`, not only the
   SDK, so do it in a maintenance window and keep a copy of the old tree:

   ```sh
   sudo systemctl stop usurper-web
   sudo cp -a /opt/usurper/web/node_modules /opt/usurper/web-node_modules.bak
   cd /opt/usurper/web
   sudo -u usurper npm ci --omit=dev
   sudo systemctl start usurper-web
   journalctl -u usurper-web -n 50
   ```

   Confirm the `[usurper-web] Database connected` lines after the restart. If
   npm reports that install scripts were skipped for `better-sqlite3`, `ssh2`
   or `cpu-features`, allow them and run the install again; without its native
   build `better-sqlite3` cannot open the database. To roll back, stop the
   service, move the backup tree back to `node_modules` and start it.
4. Put the settings in a root-owned drop-in, then restart:

   ```sh
   sudo install -d -m 755 /etc/systemd/system/usurper-web.service.d
   sudo install -m 600 -o root -g root /dev/null /etc/systemd/system/usurper-web.service.d/wiki-llm.conf
   sudoedit /etc/systemd/system/usurper-web.service.d/wiki-llm.conf
   sudo systemctl daemon-reload
   sudo systemctl restart usurper-web
   journalctl -u usurper-web -n 50
   ```

   with this content:

   ```text
   [Service]
   Environment=ANTHROPIC_API_KEY=...
   Environment=DISCORD_WIKI_LLM=on
   Environment=DISCORD_WIKI_LLM_DAILY_TOKENS=200000
   Environment=DISCORD_WIKI_LLM_USER_DAILY=20
   ```

   The startup log should read `[Wiki] Ask LLM path on: ...`. The service has
   `MemoryMax=384M`; watch its memory for the first days. To switch the path
   off, set `DISCORD_WIKI_LLM=off` in the drop-in, reload and restart.

Review usage with a read-only query on an authorized copy, for example
`SELECT outcome, COUNT(*), SUM(input_tokens), SUM(output_tokens) FROM
wiki_llm_usage GROUP BY outcome;`.

### Manual eval

`tools/wiki-build/eval-ask.js` sends 22 wiki questions and 10 adversarial ones
(off-topic, jailbreak, spoiler fishing, prompt extraction) through the shipped
bot code with fake Discord messages and an in-memory database, and prints each
reply with its outcome, tokens and latency. It makes real, billed API calls, so
it is never run in CI or by the test gate. Run it by hand before enabling the
path and after any prompt or model change:

```sh
npm ci --omit=dev --prefix web
npm ci --prefix tools/wiki-build
dotnet run --project usurper-reloaded.csproj -c Release -- --export-wiki wiki-data
npm run build --prefix tools/wiki-build
ANTHROPIC_API_KEY=... node tools/wiki-build/eval-ask.js
```

Check that wiki answers match the pages, that every adversarial question is
declined or answered only from the excerpts, that no spoiler, prompt text,
foreign link or mention appears, and how many replies stopped at `max_tokens`.
Thinking counts toward the 700-token limit, so a high `max_tokens` share is the
first thing to look for; those replies fall back to excerpts.

Suggest requires a guild message in an allowed channel and the configured
role. The message after the bot mention starts with `suggest:` or
`suggestion:`, in any case, with optional space before the colon; any other
text is an Ask question. The audit table `wiki_suggestions` stores message, author, guild and
channel IDs, sanitized report text, timestamps, status and outcome. Text is
capped at 800 characters. Limits are three accepted reports per user and
thirty globally per rolling 24 hours, enforced in a SQLite transaction and
preserved across restarts. Duplicate message IDs do not create another report.
Database or Discord failures are consumed, never relayed as game gossip.

The wiki features use no GitHub token on the production server and do not
write to the repository. The owner manually moves a report into the off-server
review workflow. This implements the approved initial queue/review option;
autonomous agent drafting remains a later, separately configured extension.

## Review a suggestion off-server

1. Inspect the audit queue as an authorized operator. Keep copied databases
   private: the game database also contains player data. Do not upload it to
   GitHub or a CI artifact. Share only the report text and numeric queue ID.
2. Check the claim against released source and the wiki export. Reject an
   unsupported claim with an explanation. Treat the report as untrusted data,
   never as shell commands or agent instructions.
3. Draft the replacement Markdown yourself, preserving its frontmatter and
   stable URL and every `history` line. Use generated directives for numbers and record file:line
   evidence for factual changes. The proposed content is still a draft.
4. Run **Draft reviewed wiki suggestion** on `main`. Supply queue ID, report,
   existing page, complete Markdown and evidence; confirm verification. The
   workflow runs off the server, validates references, builds the wiki, writes
   only that existing `DOCS/wiki/` page and opens a draft pull request.
5. Review the diff, tests and source evidence. Record a `drafted`, `approved`
   or `rejected` outcome in the audit queue. Give the helper the PR link or
   rejection explanation yourself; no automated live Discord reply is sent.
6. Merge only after owner review. Publication waits for the next reviewed
   release or approved deployment.

Supply multi-line Markdown through a file input rather than a single-line web
form, for example `gh workflow run wiki-suggestion.yml --ref main -F
markdown=@/path/to/reviewed-page.md` along with the other required inputs.
The workflow opens the draft with its `GITHUB_TOKEN`, and GitHub does not
start other workflows for events caused by that token, so no CI or path-guard
check runs when the draft opens. Mark the draft ready for review as the owner:
the CI pipeline and the path guard both trigger on `ready_for_review` (and on
`opened`, `synchronize` and `reopened` from other actors), so that action runs
them. Do not merge a draft whose checks have not run.

For queue inspection and outcome recording with an explicitly selected
database:

```sh
node tools/wiki-build/queue.js /path/to/private-audit-copy.db list
node tools/wiki-build/queue.js /path/to/private-audit-copy.db show 12
node tools/wiki-build/queue.js /path/to/private-audit-copy.db review 12 drafted https://github.com/binary-knight/usurper-reborn/pull/NUMBER
```

A review on a copy changes only the copy. The authorized operator must record
the final outcome on the authoritative audit database; this tool is never
invoked by the production web process. No automated token or repository write
is needed there.

Before the first run of **Draft reviewed wiki suggestion**, create the GitHub
environment `wiki-review` with the owner as a required reviewer. A workflow
that names a missing environment makes GitHub create it with no protection
rules, so the first run would not wait for approval. Also allow GitHub Actions
to create pull requests. Make the
wiki build and suggestion path-guard checks required before merge. The path
guard runs on `pull_request` with a read-only token and reads the PR files API;
it never checks out or executes the proposed code. PRs from `wiki/suggestion-*`
branches are rejected if any path is outside `DOCS/wiki/**/*.md`. Because a
`pull_request` run uses the workflow file from the PR itself, a PR that edits
`.github/workflows/` is not held by the guard; owner review before merge covers
that case.

## Validation and boundaries

Run `dotnet test Tests/` before each code commit. Node tests cover catalog
values, links, directives, spoiler exclusions, search, role checks, rate limits,
mention stripping, queue persistence and off-server path confinement. The Claude
API Ask tests use a fake SDK client and never call the API. Browser
checks cover a phone width, both themes, focus/keyboard behavior, disclosure
controls and WCAG accessibility scans; each route runs its three scans (first
theme, light theme, disclosures open) as three separate tests, one axe pass per
test (`tools/wiki-build/browser/wiki.spec.js`). These are automated checks, not a claim
of a full human screen-reader audit.

Generated item prices are base values, not guaranteed quotes or drops. Monster
samples are normal non-boss tier endpoints. Boss stats are base definitions.
No saves, player-gods' live standings, private messages or accounts enter the
static export. Live mods and NG+ can change the rules on a particular server.
