---
title: Player combat and duels
path: /wiki/en/combat/pvp/
checked: 1.3.26
sources: Scripts/Systems/CombatEngine.cs, Scripts/Systems/StreetEncounterSystem.cs, Scripts/Locations/BaseLocation.cs, Scripts/Locations/DungeonLocation.cs, Scripts/Core/GameConfig.cs, Scripts/Locations/ArenaLocation.cs, Scripts/Locations/InnLocation.cs, Scripts/Locations/DormitoryLocation.cs, DOCS/release-notes/RELEASE_NOTES_1.2.0.md
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | Accepting an NPC's challenge in the street does not use one of the 3 daily duel wins, and a beaten duelist yields, gives no monster kill credit and pays no kill contract.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | The Arena and Dormitory menu rows fit within 79 columns in every language.
history: 1.3.10 | none
history: 1.3.9 | Combat speed in a player fight is now the key X.
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | Weapon enchants and life steal now work in a player fight, and the target's magic resistance cuts a spell's damage there by up to half.
history: 1.3.5 | An item you take from a sleeper you beat in the Dormitory keeps its enchantments, effects and curse.
history: 1.3.4 | none
history: 1.3.3 | none
history: 1.3.2 | none
history: 1.3.0 | Fights between players make no hit roll, a dual-wielder's swings each use the weapon in their own hand, S in a duel shows your status without spending the turn, and duels with townspeople share one daily cap of 3 wins and spare the beaten NPC in an honor duel.
history: 1.2.7 | none
history: 1.2.6 | none
history: 1.2.5 | After a PvP win, players in every language now salvage gold from the loser's worn weapon (30% chance) and armor (25% chance) at half their value.
history: 1.2.4 | none
---
Player fights use a different rule context from ordinary monster encounters. Read the menu and confirmation before entering a duel, arena fight or street conflict.

## Rules that do not carry over

Ordinary monster-fight Mental losses do not apply to player fights. The [hit roll](/wiki/en/combat/#the-hit-roll) of a monster fight is not made in a fight between players. A dual-wielder's swings each use the weapon in their own hand here too. Miracles are not available in player fights. Boons can still apply where their effect fits; Discordia's player-damage boon is one example.

Do not infer PvP healing or control behavior from a monster fight. Sage duel behavior and limits were adjusted in 1.2.0, and the target can have its own defenses.

## PvP damage

Your swing in a player fight does Strength + the weapon power of that hand + a random 1 to 15, times your weapon setup (two-handed bonus, off hand at half), minus the defender's Defense + a random 0 to Defense / 8, at least 1. Armor power is not taken off in a player fight.

- **Crit:** 5 percent plus 1 percent per 10 Dexterity, with no ceiling, for 1.5 times the damage.
- **Defending:** the defender's Defense counts 1.5 times.
- **Shield:** the defender blocks 20 percent of the time and adds its shield's bonus to Defense for that hit.
- **Blinded:** a blinded fighter misses {{balance:PvPBlindedMissPercent}} percent of weapon swings.

A spell that hits for damage in a player fight, yours or your opponent's, is cut by the target's [magic resistance](/wiki/en/items/enchanting/#magic-resistance) last, after the Team HQ Barracks: MR / (MR + 100) of the hit, at most half, at least 1 left. Weapon swings are not cut by it.

Your opponent's swing at you, when the game fights for it (an NPC, or the Arena's copy of a player), is one swing a turn with no crit, and it does half damage while you defend.

Weapon enchants work in a player fight. Each of your weapon hits can set off the fire, frost, lightning, poison, holy and shadow effects of the weapon in the hand that struck, with the same chance and share of the hit as against a monster, taken from the hit after the Team HQ Armory and Barracks. Your opponent's strike sets off those of its main hand weapon and heals it by its gear's life steal, as your life steal heals you.

- **Holy:** not the double damage it does to undead monsters; Aurelion's attunement still adds its bonus.
- **Lightning:** its stun follows the hold rules of a player fight: no new hold on a fighter who already cannot act or has just shaken a hold off, and each hold soon after another is shorter.
- **Frost:** slows for {{balance:FrostEnchantDuration}} rounds. A slowed fighter's basic attack makes half its swings, at least one; your opponent's strike is one swing a turn anyway, so frost does not change it.
- **Poison:** one hit of 10 percent of the hit, or the weapon's poison value raised by the Armory, not 4 rounds of poison.

## PvP rewards

A win pays experience: 50 x the loser's level, times 1 + 0.15 x (the loser's level - your level), kept between 0.25 and 2, at least 10. Beating a level 12 at level 10 pays 50 x 12 x 1.3 = 780. Nothing is paid for a spare, an escape or a loss.

Gold: half of the gold the loser carries plus 10 to 29 gold per level of the loser. In the Arena and when you attack a sleeper at the Inn or the Dormitory the half is not taken; that place takes its own share instead (the [Arena](/wiki/en/online/arena/) takes 10 percent).

## Duels with townspeople

You can win up to 3 duels a day across challenges you issue to townspeople and ordinary Inn patrons. Accepting an NPC's challenge in the street leaves that allowance untouched. Insulting the challenger starts a hostile fight.

A beaten duelist yields and keeps their original HP. You earn combat rewards and can fulfill a bounty to defeat the NPC. The win gives no monster kill credit and pays no kill contract. In a duel, S shows your status and asks for your action again without spending your turn.

The wandering duelist in the dungeon can return for a rematch if you accept the challenge. Insulting the duelist makes the fight lethal. [Seth Able](/wiki/en/world/rest/) has his own challenge at the Inn.

## Salvage

After a PvP win you may salvage gold from the loser's worn weapon (30% chance) and body armor (25% chance) at half their value. Salvage gold is capped per fight by your level.

## Social consequences

A duel is not permission to murder a townsperson. Murder, arrest, guild standing and god taboos belong to their respective systems. Check [law and prison](/wiki/en/world/law/) before starting street violence.
