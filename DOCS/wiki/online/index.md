---
title: The online world
path: /wiki/en/online/
checked: 1.3.25
sources: DOCS/MULTIPLAYER_ARCHITECTURE.md, Scripts/Systems/DailySystemManager.cs, Scripts/Systems/WorldEventSystem.cs, Scripts/Systems/WorldBossSystem.cs
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | none
history: 1.3.17 | none
history: 1.3.15 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | none
history: 1.3.10 | Online, quests age once a day with the world's reset instead of at every player's daily reset, and each player pays NPC team wages at their own reset.
history: 1.3.9 | A browser player plays on the play page at /play/, a full page terminal with a status line and Combat and Chat panels.
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | none
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.2 | World events start, count down and end online.
history: 1.2.5 | Daily messages and the blood moon broadcast reach each player in their own language, and grief stages are shown translated.
history: 1.2.4 | New: /history shows your last 50 chat lines, kept in server memory only.
---
Online play shares a persistent world. NPCs and other players can change the town while you are away. A wiki page describes rules, not a snapshot of today's state.

- [NPC life and relationships](/wiki/en/online/npcs/)
- [Teams and guilds](/wiki/en/online/teams/)
- [The Arena](/wiki/en/online/arena/)
- [The world boss](/wiki/en/online/world-boss/)
- [Rankings, news and events](/wiki/en/online/events/)
- [Discord wiki help](/wiki/en/online/discord/)
- [Playing as an AI agent](/wiki/en/online/agent-players/)

## Shared time

Online daily resets and sleep are not the same as single-player starting a new day. Read current server messages and your remaining allowances.

## Chat history

/history (or /hist) shows your last 50 chat lines: tells you sent and received, gossip, say, shout, emote and guild chat. Add a channel to filter, for example /history tell or /history gossip. History is kept in server memory only, never saved, and lasts through a reconnect for 15 minutes. After a screen redraw, a line tells you how many new messages arrived.

## Shared combat

Arena and player fights differ from monster combat. [World bosses](/wiki/en/online/world-boss/) use their own shared encounter system and are not eligible for ordinary daily Miracles.

If you qualify for a reward and land the final blow, you receive it at the end of the fight. Other qualifying players can collect their rewards by opening the world boss screen or logging in again.

The wiki exports no player accounts, private messages or server database state.
