---
title: Quests and discoveries
path: /wiki/en/world/quests/
checked: 1.3.26
sources: Scripts/Locations/QuestHallLocation.cs, Scripts/Systems/QuestSystem.cs, Scripts/Core/Quest.cs, Scripts/Core/GameConfig.cs, Scripts/Locations/CastleLocation.cs, Scripts/Systems/GodBoonSystem.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | Online, joining a group starts the count for your next descent, going down stairs or choosing a deeper floor together counts toward Survive the depths for every player who travels, and the guide explains what Floors Explored counts.
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | A royal quest to clear a floor names one floor you can reach and asks for a single clear of it, the Journal checks off a floor clear at the last monster fight, and a quest that pays Chivalry or Darkness shows both changes at turn-in.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | A quest the world reset failed on the online server no longer comes back after a server restart.
history: 1.3.10 | A stolen royal artifact's Relic Thief, a Crown criminal and a bounty board champion wait on a named dungeon floor once you take the quest and killing them completes it, Sellsword contracts are turned in at the Sellsword Hall, and a Survive quest counts only the floors you go down after taking it.
history: 1.3.9 | The Castle's line that sends you to the Quest Hall names the keys of the Main Street layout you use.
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | none
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.3 | none
history: 1.3.2 | Crown monster bounties pay twice their tier's gold and experience, and the Bandits on the Trade Road contract can be finished.
history: 1.3.0 | One kill or one defeat advances each quest objective once, and the Quest Hall quest to slay a monster type's champion shows the champion's own name and is completed by killing that champion in the dungeon.
history: 1.2.5 | A player in any language can no longer take a second royal quest, and royal quests to clear a dungeon floor are now floor quests.
---
Quests have different origins: the Quest Hall's bounty board, the Crown's bounties, royal quests from an audience at the Castle, the [Sellsword Hall](/wiki/en/world/anchor-road/#sellsword-hall-contracts) on Anchor Road, conversations and exploration can each lead to a goal. Check the active quest text rather than interpreting every rumor as an accepted task.

## Track the actual objective

A target, prerequisite and reward belong to the specific quest. Finishing a similar activity does not necessarily satisfy another quest. One kill or one defeat advances each objective once. A Quest Hall quest to slay a monster type's champion shows the name the champion has in the fight, and killing that champion in the dungeon completes it. When you take it, that champion is placed on a floor you can reach (see below). Return to the appropriate giver or use the quest menu when the game asks for it.

## How many quests a day

You can claim {{balance:MaxQuestsPerDay}} quests a day at the Quest Hall, and the hall shows at most {{balance:MaxAvailableQuestsShown}} open quests, only those whose level range holds your level.

## The Quest Hall bounty board

The board keeps 5 open dungeon quests for your level and refreshes each day; an unclaimed one leaves after 3 days. A quest's difficulty is your level / 5, plus or minus 1, kept between 1 and 4. It is offered from your level - 5 to your level + 15 and gives you {{balance:DefaultQuestDays}} days plus its difficulty to finish. Its target is one of four kinds, aimed at floors between your level - 10 and your level + 10:

- **Defeat a boss:** kill a monster type's champion of about your level + 3 x difficulty. When you take it, the champion waits in one room of a floor at your level + 3 x difficulty, kept within its type's levels and the floors you can reach; the quest names the floor, and any other champion of that type also counts.
- **Expedition:** reach a floor about your level + 2 x difficulty + 1 to 3 and defeat 3 + 2 x difficulty monsters.
- **Clear a floor:** reach and clear a floor about your level + difficulty, plus or minus a little. On an ordinary floor, the Journal checks off the objective when you win the last monster fight. Take the stairs down to collect the separate first-clear bonus.
- **Survive the depths:** after you take it, descend 3 x difficulty + 2 to 4 floors (at most 15; each floor down counts) and defeat 10 monsters.

Online, joining a dungeon group records the floor you reach for your expeditions and deepest floor. It starts the count for your next descent. For **Survive the depths**, going down stairs or choosing a deeper floor together counts for every player who travels. Going up adds nothing to that quest. Your own map, return floor, Seals and Old God choices stay yours.

**Floors Explored** in your statistics counts your own visits. You gain 1 when you enter the dungeon and the game loads a floor, when you take the stairs down, or when you use L to move to another floor. Moving from 16 to 21 with L adds 1. Using L to go back to 16 adds another 1.

Joining a group, following its leader, taking a portal, walking upstairs and clearing a floor add nothing to this statistic. Loading a saved game keeps your total.

## Quest reward by tier

A quest's reward tier follows its difficulty: low for difficulty 1, medium for 2, high for 3 and 4. Its kind is one of five at random:

- Experience: your level x 100, 500 or 1,000.
- Gold: your level x 150, 500 or 1,000.
- Healing potions: 50, 100 or 200, as many as fit under the potion limit.
- Chivalry or Darkness starts at 25, 75 or 110 points. The gain shrinks at high values. The other scale drops by half the base amount, rounded down. Both scales stay between 0 and {{balance:AlignmentCap}}.

The change happens when you turn in the quest. The receipt shows both changes. If a Clear Floor bounty pays Darkness, the people who posted it want the monsters gone so they can ambush the next party.

Every completed quest also adds 5 Fame, and 3 more for a Crown bounty or a quest against an NPC. A quest from a faction adds 50 standing with it.

## Crown bounties

The Crown keeps 3 to 5 bounties on the board; an unclaimed one leaves after 7 days, and each gives 14 days to finish. 70 percent of new bounties name a living NPC of level 5 or more (never the ruler or a story character); the rest name a criminal in the dungeon.

### Bounty on an NPC

A bounty on an NPC pays its level x 100 x its difficulty in gold, where the difficulty is its level / 15 + 1, at most 4, and the pay at most 25,500. Beating that NPC in a fight pays it whether or not you claimed the bounty, unless another player claimed it. It also pays experience: the higher of your level x 50 and a fifth of the gold. A level 45 NPC (difficulty 4) pays 18,000 gold and, to a level 40 character, 3,600 experience. Judicar's boon can raise the gold. The [law guide](/wiki/en/world/law/#bounties) covers bounties on players and kill contracts.

### Crown monster bounties

A monster bounty asks you to kill one named criminal: a Bandit Leader, an Escaped Prisoner, a Cult Leader, a Rogue Mage or an Orc Warlord. Its difficulty is 1 to 4, and you can take it from level 5 x its difficulty. When you take it, the criminal waits in one room of a floor at your level + 3 x difficulty (within the floors you can reach), and the quest names the floor. Killing the criminal completes it. It pays twice the gold or experience of its base tier (low for difficulty 1, medium for 2, high for 3 and 4); potions and Chivalry or Darkness are paid at the base tier.

## Royal quests

A royal quest comes from an audience at the [Castle](/wiki/en/world/castle/#royal-quests); you can hold one at a time. Its difficulty is 1 + your level / 15, at most 4, and it gives you 7 + 2 x difficulty days. The offer shows what it pays: when you accept, a quarter of (500 to 999) x your level x (difficulty + 1) gold and a quarter of (100 to 199) x your level x (difficulty + 1) experience; when you complete it, your level x 1,000 gold.

The ruler may ask you to kill 5 + 3 x difficulty monsters, recover the stolen artifact from the Relic Thief, investigate a floor, clear a floor or slay any dungeon floor boss. For an investigation or a hunt for the thief, the starting target is your level + 3 x difficulty. Floors stay between 1 and your level + 10, up to floor 100.

For a clear, the offer names the floor before you accept. Clear that one floor once. The target starts at your level - 5 + 5 x difficulty, within reach and below the first Old God blocking your way. The ruler skips Old God floors, seal floors and floors that stay cleared, stepping down to a lower number if needed. At level 35, if Maelketh still bars the way at floor 25, the offer and your Journal both name floor 24.

An older commission with no progress follows the same rule when you load it. If you already started a tally, you keep the original count and your credit toward it.

## Keep story discoveries in context

Some paths depend on choices and resolved encounters. This wiki does not put late outcomes or ending walkthroughs into search snippets. Secret boss definitions are available through an explicit disclosure in the [boss reference](/wiki/en/monsters/bosses/).
