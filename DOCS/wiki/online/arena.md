---
title: The Arena
path: /wiki/en/online/arena/
checked: 1.3.26
sources: Scripts/Locations/ArenaLocation.cs, Scripts/Systems/PlayerCharacterLoader.cs, Scripts/Systems/GodBoonSystem.cs, Scripts/Locations/MainStreetDistricts.cs, Scripts/Core/GameConfig.cs, Scripts/Systems/CombatEngine.cs, Scripts/Locations/MainStreetClassic.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | H names the winner of each fight, S counts Arena results with offline defenses, and an absent player who falls in a gang war is entered in the Arena log.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | The Arena menu rows fit within 79 columns in every language.
history: 1.3.10 | none
history: 1.3.9 | Main Street opens in the classic layout by default, with the districts layout a choice in Settings.
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | Weapon enchants and life steal now work in Arena fights, and magic resistance cuts a spell's damage there by up to half.
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.3 | none
history: 1.3.2 | none
history: 1.3.1 | none
history: 1.3.0 | In an Arena fight a dual-wielder's swing uses the weapon in its own hand; before, every swing used both weapons' power added together.
history: 1.2.7 | none
history: 1.2.6 | none
history: 1.2.5 | After an Arena win, players in every language now salvage gold from the target's worn weapon and armor; before, English players never did.
history: 1.2.4 | The notice a defender gets after your Arena attack now reaches their mailbox.
history: 1.2.3 | none
---
The Arena is the online game's player-versus-player ground. It exists only in online play.

## Where is the Arena

From Main Street press 6 for the Arena; it is on the online row of the classic menu. With the district layout, open the Online district with O, then press A. The Arena does not appear in single-player. The Anchor Road Gauntlet is a different, monster-based challenge.

## How a fight works

Arena fights are asynchronous. You fight an AI-controlled copy of an offline player's saved character. The copy starts with the saved maximum HP, capped at its own recalculated maximum. Injuries from the save do not carry over. A follower of Terran keeps the Temple boon to maximum HP when attacking. The offline copy fights without Temple boons, so its maximum HP can be lower. Your own damage stays with you after the fight, so heal first.

Press A to attack. The list of targets leaves out:

- players who are online right now;
- you and your own alternate characters;
- anyone you already attacked today;
- a player who defended in a PvP fight today, won or lost, and has not logged in since;
- a player asleep at home.

A player resting in the Shadows safe house can be on the list, but choosing them is refused and uses no attack.

## What level for the Arena

You need level {{balance:MinPvPLevel}} to fight, you can attack {{balance:MaxPvPAttacksPerDay}} times a day, and the target must be within {{balance:PvPLevelRangeLimit}} levels of you.

## Winning and losing

### How much gold do I win in the Arena

A win takes {{percent:PvPGoldStealPercent}} percent of the gold the target carries, at most {{balance:PvPGoldPerFightCapPerLevel}} gold x your level in one fight; an alternate character's take is capped at {{balance:PvPAltGoldStealBase}} + {{balance:PvPAltGoldStealPerLevel}} x its level. A level 20 main can take up to 100,000 gold and a level 20 alt up to 3,000. A win can also salvage gold from the target's worn weapon (30% chance) and armor (25% chance) at half their value, and salvage counts toward the same cap. The win also pays 10 to 29 x the target's level in bonus gold, claims any bounty on the target and adds 10 Fame. If the target logs in during the fight, the gold taken from them is voided; the win, experience and bounty stand.

### How much experience for a PvP win

A win pays 50 x the target's level x (1 + 0.15 x the target's level minus yours) experience, with the level factor held between 0.25 and 2, at least 10. Beating a level 24 target at level 20: 1,200 x 1.6 = 1,920 experience. A team's Training headquarters adds to it.

### What do I lose if I lose in the Arena

A loss costs 10 percent of your experience, 25 percent of your gold and 5 Fame, and you revive at the Inn with half your maximum HP. The defender then also takes {{percent:PvPGoldStealPercent}} percent of the gold you have left, under the same cap at the defender's level.

## Records

- L shows the leaderboard of wins, losses and gold taken.
- H shows the ten latest fights, who won each one and any gold taken.
- S counts your wins and losses in the Arena log, including defenses while you were offline. It keeps each character separate. Fleeing leaves no Arena entry. The battle record on your character sheet uses separate counters.

An absent player who falls in a [gang war](/wiki/en/world/anchor-road/#gang-war-battle-rounds) is entered in the Arena log as beaten by the war's leader. It counts as one of the leader's attacks for the day and as a win on S, and for the fallen player as a loss and a defense; no gold is taken.

PvP wins count toward achievements.

Arena fights follow [player combat rules](/wiki/en/combat/pvp/): ordinary Mental loss and daily Miracles do not apply. A dual-wielder's swing uses the weapon in its own hand, for you and for the copy you fight.
