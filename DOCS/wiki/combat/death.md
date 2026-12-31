---
title: Death and resurrection
path: /wiki/en/combat/death/
checked: 1.3.26
sources: Scripts/Systems/CombatEngine.cs, Scripts/Server/GroupFollowerDeath.cs, Scripts/Systems/PermadeathHelper.cs, Scripts/Locations/DungeonLocation.cs, Scripts/Core/Character.cs, Scripts/Core/GameConfig.cs, Scripts/Systems/FactionSystem.cs, Scripts/Systems/MentalSystem.cs, Scripts/Systems/GodBoonSystem.cs, Scripts/Systems/DifficultySystem.cs, Scripts/Systems/CharacterCreationSystem.cs, Scripts/Locations/TempleLocation.cs
history: 1.3.26 | none
history: 1.3.25 | A death on Nightmare difficulty deletes every save of the hero, autosaves and the backup too.
history: 1.3.24 | Coming back from death ends poison, bleeding and burning, and coming back where you fell after a fight with a dungeon room's monsters puts you in the room you came from.
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | With permanent death disabled, a group follower who dies returns to the Temple at full HP without spending gold or a resurrection, and a Divine Favor rescue ends the fight without a win or a reward.
history: 1.3.17 | none
history: 1.3.16 | After a first death the death menu says 1 death this playthrough, not 1 deaths.
history: 1.3.15 | The death menu shows how many times you have died this playthrough, with no limit: nothing on that menu erases a character.
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | none
history: 1.3.10 | After the death page the game says a life was spent and how many are left, and the Temple's hall says it once more when you arrive.
history: 1.3.9 | none
history: 1.3.8 | none
history: 1.3.7 | Losing levels at death takes from an Abysswarden or a Voidreaver the Constitution those levels gave.
history: 1.3.6 | Last Stand and Death's Door now keep you fighting at 1 HP, each once per fight, in place of ending the fight, and they come before Divine Favor.
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.3 | A Downed companion cannot take a killing blow in your place, and allies still Downed when you die stand up with half their maximum HP.
history: 1.3.2 | none
---
This page is about dying in a monster fight. Player fights have their own rules: see [PvP](/wiki/en/combat/pvp/). For allies who fall see [when an ally falls](/wiki/en/combat/party/#when-an-ally-falls) and [when a companion dies](/wiki/en/combat/companions/#when-a-companion-dies).

## What happens when you die

When your HP reaches 0 in a monster fight, the game first tries to save you, in this order.

1. A companion may take the killing blow and die in your place: see [a companion who dies for you](/wiki/en/combat/companions/#a-companion-who-dies-for-you).
2. Last Stand, then Death's Door (see below). Either leaves you at 1 HP and the fight goes on.
3. Divine Favor, for members of the Faith (see below). It ends the fight with you alive.
4. Mortis's Miracle: see [Mortis and death protection](/wiki/en/gods/miracles/#mortis-and-death-protection). It ends the fight with you alive.

If none of these saves you, you die. An arrest or exhibition loss leaves you at 1 HP without using a resurrection. This includes pit fights and nonlethal waves of the [Gauntlet](/wiki/en/world/anchor-road/). Each Gauntlet wave has a {{balance:GauntletDeathChancePercent}} percent chance to be a fight to the death. Even a nonlethal loss costs experience and Fame.

## Last Stand: why you survived at 1 HP

Last Stand leaves you at 1 HP when a killing blow lands in a round you began above half your maximum HP. It works once per fight, and the fight goes on: you keep fighting at 1 HP. If the same blow also killed the last monster, the fight ends as a win. Once it has fired, the status line in combat shows it spent until the fight ends.

### Death's Door

Death's Door does the same once per fight when you began the round above a quarter of your maximum HP, and the fight goes on too. A later killing blow in a fight where Last Stand is spent goes to Death's Door if it can still fire. It does not work in arrest or exhibition fights.

Neither works on Nightmare difficulty, in a player fight, or when the death comes from a Mental collapse. If you began the round at a quarter of your HP or less, nothing guards that round.

### Divine Favor

A member of the Faith has a {{percent:DivineFavorBaseChance}} percent chance at rank 0, rising to {{percent:DivineFavorMaxChance}} percent at the top rank, to survive a death with a tenth of maximum HP, once per fight. The fight then ends without a win: the enemies still standing remain, and you earn nothing from it.

## What a death costs

Every real death in a monster fight costs {{balance:MentalDeathLoss}} Mental and up to 3 Fame, or 1 Fame if you fall as a group follower. Then it depends on the mode.

## Resurrect in single-player: the death menu

In single-player you choose how to come back from a menu:

- **Divine Intervention:** shown while you have resurrections left. It spends one and you come back where you fell with half your maximum HP. A new character has 3 resurrections, and in single-player you never get more.
- **Temple Resurrection:** half of the gold you carry. You wake at the Temple with three quarters of your maximum HP. Each character can use it 3 times in all, ever; it is offered even with no gold.
- **Deal with Death:** from level 5 with 500 Darkness or more. It costs 500 Darkness and permanently takes 2 to 5 points from one random stat among Strength, Defense, Stamina, Agility and Charisma, or 10 to 25 maximum HP. You come back where you fell with a quarter of your maximum HP.
- **Accept Fate:** always offered. You lose up to 5 levels (never below level 1) and the stats those levels gave, your experience is set to the start of your new level, you lose 75 percent of the gold you carry (Mortis's boon lowers this), one random equipped item is destroyed, and gear above your new level moves to your pack. You wake at the Temple with a tenth of your maximum HP.

Gold in the bank is never touched. Coming back from death ends poison, bleeding and burning. If you come back where you fell after a fight with the monsters of a dungeon room, you stand in the room you came from, when there is a way back. The menu shows how many times you have died this playthrough; a single-player character is never erased for dying, except on Nightmare.

### Nightmare

On Nightmare difficulty death is permanent: every save of the hero is deleted, autosaves and the backup too. There is no menu. Nightmare is a single-player difficulty; online characters play on Normal.

## Resurrect online: resurrections

Online, each death spends one resurrection automatically and you wake at the Temple with half your maximum HP. After the death page the game says a life was spent and how many are left, and the Temple's hall says it once more when you arrive. A death with no resurrections left erases the character. A new character starts with 3; the server can set this from 0 to 99.

### Getting resurrections back

- You regain 1 each time you reach a level that is a multiple of 10, up to your starting number.
- The Rite of Return at the Temple restores 1 for {{balance:RiteOfReturnBaseCost}} gold + your level squared x {{balance:RiteOfReturnCostPerLevelSquared}}: 50,000 gold at level 20. You can use it once every {{balance:RiteOfReturnCooldownHours}} hours, and not above your starting number.

### When the server disables permanent death

No character is erased. If you fight alone or lead a dungeon group, you choose from the single-player death menu. As a [group follower](/wiki/en/combat/groups/), you leave the fight and return to the Temple with full HP automatically. You spend no gold or resurrection. The death still counts and costs up to 1 Fame.
