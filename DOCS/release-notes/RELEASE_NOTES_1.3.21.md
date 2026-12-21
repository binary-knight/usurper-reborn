# Usurper Reborn v1.3.21

## Changelist

### Party combat

• Adjusted ordinary monster hits on a grouped player to roll that player's own armor, as the leader's do; NPC allies keep their own roll (#297)
• Fixed a Temple blessing's combat XP bonus not counting for a player following in a group (#297)
• Fixed God Slayer never counting down for a player following in a group; each fight now spends one charge (#297)
• Fixed Sanctuary on a later party member lasting two enemy turns instead of three; a ward now counts once per party round (#297)
• Fixed a ward ending early when Defend or Protect wore off; it now lasts while the blessing does (#297)
• Fixed a whole-fight weapon blessing counting down from 999 on the combat buff line, and the buff line now wraps (#297)
• Fixed a follower's fight opening listing the wrong party; it now lists everyone, the leader included (#297)
• Fixed followers being told they took a hit that landed on another party member (#297)
• Fixed a follower's action appearing only at the leader's next prompt (#297)
• Fixed followers missing a monster's self-heal, summon and damage reflection lines (#297)
• Fixed a healing ability's target menu being titled as an elixir and shown to the whole party (#297)
• Fixed Rally telling party members they recovered the stamina, and always reporting 50 when less was restored (#297)
• Fixed party members seeing another player's ability stamina and mana balance lines (#297)
• Fixed the post-fight XP lines showing a pool the party did not split; they now show party XP, your share and personal bonuses separately (#297)
• Fixed a follower's Turn Undead without a target aiming at a living foe; it picks an undead or demon foe, and with none you choose again (#297)
• Added spell aiming examples under a follower's spell list, which now wraps to the screen (#297)
• Adjusted a follower's bare C to try their best heal when Turn Undead is their best attack spell and has no target (#298)
• Fixed Lifedrinker and Siphon reporting more HP or mana than was restored, and party members seeing another player's Siphon as their own (#297)

### Combat

• Fixed a monster's summon during an ambush adding no reinforcements (#297)
• Adjusted a monster whose summon adds no reinforcements to make its normal attack instead (#298)
• Fixed Divine Smite's extra damage line calling every target undead; it names the target (#297)
• Fixed a Paladin's remaining daily Smite charges being lost when the character is saved and loaded (#297)
• Improved the Shield Bash and Intimidating Roar descriptions, and ability lists show each description on its own wrapped row (#297)

### The dungeon

• Fixed XP from dungeon events leaving players past a level threshold until later; with automatic level up on, each player levels up right away (#297)
• Fixed shared dungeon finds showing the whole amount as your gold; the screen shows the party total and your share (#297)
• Fixed a dungeon discovery promising attack or defense points when it grants Well-Rested; it shows the resulting bonus and fights (#297)
• Fixed portals and floor jumps not always updating your deepest floor record or floor quest progress, and players following in a group missing both when the party changes floors (#297)
• Fixed Survive the depths counting floors between your last floor and where you enter the dungeon or join a group; the count starts on arrival (#297)
• Fixed a deeper portal and the ten floor jump taking the party past an unresolved Old God floor (#297)
• Fixed a companion who stayed behind making remarks or starting story scenes in the dungeon (#297)
• Fixed an Old God encounter naming the artifact by its internal name, and the town's reaction building its sentence from fragments (#297)
• Fixed the Dwarven Outpost announcing +3 healing potions when your potion belt had less room; it shows the potions received (#297)

### Gear screens

• Fixed gear comparisons hiding magic resistance, including negative values (#297)
• Improved shield readouts to show Shield Bonus and Ability Rating separately, instead of Block or a percent, in shops, inventory and loot (#297)
• Added Item Armor Power and Effective Armor Power totals to inventory and equipment screens (#297)
• Added set piece changes, set bonuses gained or lost, and the resulting max HP, max mana and effective armor to previews before a swap (#297)
• Added the same preview for each item when equipping a companion or ally, for the selected slot (#297)
• Added a warning in inventory and companion previews when a shield would remove a two-handed weapon (#297)
• Fixed armor weight being read from an enchanted item's full name, so a Titan's Resolve piece of cloth could count as Heavy (#297)
• Fixed the Magic Shop curse list hiding maximum HP, magic resistance, Constitution, Intelligence and All Stats penalties that purification removes (#297)
• Added Siphon to the inventory item lists (#297)
• Fixed the artifact powers screen listing grants before conversion; it shows each stat's final amount (#297)
• Fixed the Creator's Eye claiming +50% critical chance and illusion immunity; it states its capped critical bonus (#297)

### World boss

• Fixed the world boss asking a player who already braced or interrupted to answer again; the screen shows your answer and the time left (#297)
• Fixed a typo, a cancelled spell or ability list, or a C with a number at the world boss costing the round or becoming an attack (#297)
• Fixed world boss class abilities checking leftover dungeon stamina without spending it; you start each fight full and recover stamina each round, and Rally restores it (#297)
• Fixed world boss class abilities ignoring mana; the list shows stamina and mana costs, and both are checked and spent (#298)

### Town and companions

• Added the active Temple blessing, its time left and its bonuses to the status screen, and a warning before an offering replaces it (#297)
• Fixed quest potion rewards stopping at 20 instead of your potion capacity (#297)
• Fixed the Journal sending you to the Level Master when your training points cannot buy a step on any skill (#297)
• Fixed the inn's companion details showing maximum HP as HP, and the memorial repeating its cause of death wording (#297)
• Fixed a street conversation announcing a Charisma point above the cap (#297)
• Fixed Sanctum donations, the street beggar and town story rewards showing Chivalry, Darkness and Faith changes that did not happen (#297)
• Fixed the warm light alignment event reporting HP restored at full health (#297)
• Fixed an invalid key spending a choice in a Stranger encounter; it asks again (#297)
• Fixed the Stranger using dialogue about events that had not happened, such as a companion's death (#297)
• Fixed plural wording for a login milestone due tomorrow and a buff with one fight left (#297)

### Online and BBS

• Fixed daily deed counters and healing potion spoilage running for only one character per server day online; each player resets at their own boundary (#297)
• Fixed BBS door deed counters and potion spoilage relying on the shared maintenance pass; each player now resets once on their own day (#298)
• Added a team wage receipt online, shown at the next menu with the number of team NPCs, the total due, the amount paid and cash left, kept through a disconnect (#297)
• Improved the guides for party combat, gear, shields, the world boss, Temple blessings and weapon damage (#297)
