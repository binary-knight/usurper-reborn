---
title: Dungeon travel and outposts
path: /wiki/en/world/dungeon/
checked: 1.3.26
sources: Scripts/Locations/DungeonLocation.cs, Scripts/Data/DungeonSettlementData.cs, Scripts/Systems/MentalSystem.cs, Scripts/Systems/DungeonGenerator.cs, Scripts/Systems/MonsterGenerator.cs, Scripts/Systems/OldGodBossSystem.cs, Scripts/Systems/SevenSealsSystem.cs, Scripts/Core/GameConfig.cs, Scripts/Systems/DungeonBalance.cs, Scripts/Systems/CombatEngine.Dungeon.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | Only a living story companion in the room with you can make a remark.
history: 1.3.20 | A new section on preparing for floor 25; party size and depth still apply to ordinary rooms and floor bosses.
history: 1.3.19 | none
history: 1.3.18 | When an Old God blocks the way, L shows both your level limit and the deepest floor you can reach, and G then O walks you to an outpost you have revealed.
history: 1.3.17 | Re-entering an explored room on a seal floor tries for the seal again, so a floor whose rooms are all explored still gives its seal.
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | The outpost's torch and lockpick are named Enchanted Torch (+10 HP) and Lockpick Set (+2 Dexterity), and the outpost supply rows keep the prices in one column.
history: 1.3.10 | A fifth outpost, the Cinder Post, stands on floor 85, healing and mana potions at an outpost cost 1.25 times the town price for your level, and the outpost's smoke bomb is now Smoke Powder (+2 Agility).
history: 1.3.9 | none
history: 1.3.8 | An ally told to wait in a room catches up with you when you change floor or leave the dungeon.
history: 1.3.7 | none
history: 1.3.6 | none
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.3 | From monster level 25 monster groups grow a little with each level and monsters have more HP and hit harder, so the deep floors are built for a full team of five.
history: 1.3.2 | Floors keep their outposts and special rooms, and dungeon entry names a saved party member who is dead.
history: 1.3.0 | Rooms you cleared stay cleared after a disconnect, a reconnect or a save taken on the floor, floors 4 to 10 mix monster families in groups of up to three, and elite monsters appear from floor 3.
history: 1.2.5 | Monster names in rooms and group summaries and the dungeon merchant's wares are shown in each player's language, and long dungeon rows wrap at 79 columns.
history: 1.2.4 | The follower room view, reward labels, skill toggle names, the descend message's theme, duelist cries and gear are translated into all five languages.
history: 1.2.3 | Dungeon screens, outpost greetings and lore, the map and group broadcasts are translated into all five languages, and group broadcasts wrap at 79 columns.
---
The dungeon has 100 floors. Dungeon rooms can contain monsters, treasure, features and routes deeper. Progress is not only a damage check: supplies and Mental matter across the entire trip.

What you can meet in a room, from chests, traps and shrines to puzzles and strangers, is on [dungeon features and random events](/wiki/en/world/dungeon-features/). The rarest events have their own page, [rare encounters](/wiki/en/world/rare-encounters/), and the monsters theirs, [monsters](/wiki/en/monsters/).

## Entering and choosing a floor

The first time you enter, the game puts you on the floor equal to your level. Later visits start on the floor you last stood on. On the floor overview, L changes the floor: type a floor number, or a step such as +1 or -1.

## How deep you can go

The deepest floor you may enter is your level + 3 at levels 1 to 5, your level + 5 at levels 6 to 15, your level + 8 at levels 16 to 30 and your level + 10 from level 31, never past floor 100. At level 20 your level limit is floor 28. If a guardian blocks the way, L shows both the level limit and the deepest floor you can reach. Ask for a deeper floor by number or step and the game explains why you stop at the gate. You may always go back up to any shallower floor. The same limit applies to the stairs down.

Some floors have a guardian that must be dealt with before you can go deeper: you can reach such a floor but not pass it until its guardian is resolved. Which floors these are is in the spoiler below.

:::spoiler Spoiler: guardian floors and the Old Gods
The guardian floors are the Old God floors: Maelketh on floor 25, Veloura on 40, Thorgrim on 55, Noctura on 70, Aurelion on 85, Terravok on 95 and Manwe on 100. A god counts as resolved when it is defeated, saved, allied, awakened or consumed. Aurelion is met in the Deep Temple of the Temple, not in the floor 85 boss room.

An Old God appears in its boss room only when your level is at least its floor minus 10 (15, 30, 45, 60, 75, 85 and 90) and enough other gods are resolved: none for Maelketh, 1 for Veloura and Thorgrim, 2 for Noctura, 3 for Aurelion, 4 for Terravok and 6 for Manwe. Until then the boss room holds an ordinary floor boss, and beating it does not open the way down.

On the 5 floors before each Old God floor, ordinary monsters gain HP and damage but not Defense: 5% five floors out, then 10%, 15%, 20% and 25% on the floor just before the god. This bonus ends on the god's floor and skips floor bosses. [Party size and depth](/wiki/en/monsters/) still affect ordinary rooms and floor bosses.
:::

## Floor layout

Each floor's layout is the same every time you visit it and the same for every player. A floor has 15 + floor / 8 rooms, at least 15 and at most 25: floors 1 to 7 have 15 rooms, floor 40 has 20 and floors 80 to 100 have 25. The floor has a danger rating of 1 + floor / 10 (at most 10) and each room a danger value of 1 to 3; neither number changes a fight.

### Dungeon floors table

The theme, rooms and floor boss of every floor. The boss's name comes from the floor's theme and its number; its stats come from a monster family of the floor's level, see [floor bosses](/wiki/en/monsters/bosses/#floor-bosses).

{{table:dungeon-floors}}

## Floor clear bonus

When you take the stairs down from a floor whose monster rooms are all cleared, you get a one time bonus of 50 x floor^1.2 experience and 25 x floor^1.15 gold: 792 experience and 353 gold for floor 10. A few special floors pay three times as much (spoiler below). The bonus is paid once per floor per character.

## Do dungeon monsters respawn

A floor's cleared monster rooms fill again when you come back after at least {{balance:FloorRESPAWN_HOURS}} real hour away from that floor. The boss room fills again too, and your once per floor camp comes back. Looted treasure, sprung traps and used events do not come back. A few special floors never respawn once you have cleared them (spoiler below).

:::spoiler Spoiler: floors that pay triple and never respawn
The seal floors (15, 30, 45, 60, 80 and 99) and the secret boss floors (25, 50, 75 and 99) pay a triple floor clear bonus and stay cleared for good once cleared. A seal floor counts as cleared when you hold its seal.
:::

## Rest and exploration

New rooms add depth strain, while already explored rooms do not charge that room strain again. Completed monster fights add their own strain. Camp in a cleared room where the option is available. Camp and Safe Haven rest share a floor allowance; the amounts are on [dungeon features](/wiki/en/world/dungeon-features/#camping-and-safe-rooms). A room you cleared stays cleared after a disconnect, a reconnect or a save taken on the floor.

While Broken you cannot take the stairs down or change to a deeper floor, and in the Breaking band the game asks you twice before you go deeper. [Mental treatment](/wiki/en/characters/mental/) belongs in your expedition plan.

When you enter a room, there is a 15% chance of a remark from a living story companion in the room. Companions who stayed behind or are waiting elsewhere cannot speak here. Only story companions and NPC allies offer directions. They skip backtracking comments while you follow a route chosen with G.

## Dungeon outposts

Five floors have a safe outpost room with no monsters or traps: floors 10, 20, 35, 65 and 85. An outpost can heal, sell supplies and tell its lore; not every outpost does all three.

If a route to a revealed outpost is known and its event is still available, press G then O to walk there. Press V in the room to visit.

{{table:outposts}}

### Outpost healing

Healing costs (10 + floor x 5) gold times the outpost's price factor, and restores the outpost's share of your missing HP and missing mana and cures poison. You can heal again as often as you pay.

### Outpost supplies

A healing or mana potion costs 1.25 times the town price for your level. Other supplies cost their base price times 1 + floor / 10 (the table shows the price on each outpost's floor). A torch heals 10 HP at once, a lockpick gives +2 Dexterity and smoke powder +2 Agility for your next fight; smoke powder is not a smoke bomb and does not help you flee. At your carrying limit the outpost refuses a potion, antidote or herb and takes no gold.

### Outpost lore

Each outpost tells its lore one passage at a time, a new passage each time you ask, until you have heard them all.

These are dungeon destinations, distinct from the [Outskirts settlement](/wiki/en/world/settlement/) beyond the city gates.

## Preparing for floor 25

You can explore alone or with a few allies on the early floors. If a floor boss starts costing most of your potions, check your weapon and armor and recruit before pushing deeper. Small parties get less help as they approach floor 25.

Bring a tank, a healer and allies who can deal sustained damage to the first Old God. Equip the whole party. Practice [party cover](/wiki/en/combat/party/) in ordinary rooms from floor 20. A heal before the enemies act can restore cover. In the fight with Maelketh himself, rely on your own armor and healing. His attacks bypass cover. There is no required class or party size to enter.

## Boss readiness

Every floor ends in a boss room. Floor bosses are tougher than the monsters around them and can bring escorts; their numbers and rewards are on [floor bosses](/wiki/en/monsters/bosses/#floor-bosses). Before committing, review equipment, consumables, resources and group condition.

## The seven seals

Seven seals are part of the story. They are not gates: you can pass a seal floor without its seal. Where they are and how a seal is found is in the spoiler.

:::spoiler Spoiler: seal floors and how to find a seal
The first seal is found in town at the Temple; the others lie on dungeon floors 15, 30, 45, 60, 80 and 99. Collecting them pays 1,000, 2,000, 3,000, 4,000, 5,000, 6,000 and 10,000 experience in that order. A seal floor has 3 extra rooms that can hold the seal. On a seal floor the seal is found for certain once 75% of the floor's rooms are explored. Before that it is found on entering a shrine, a lore library, a secret vault, a meditation chamber, the boss room or a room with a shrine event, or a plain chamber 20% of the time; from 50% explored any other room can hold it, with a chance of 15% rising toward 25%. Re-entering a room already explored tries again under the same rules, so a floor whose rooms are all explored still gives its seal.
:::
