---
title: Anchor Road challenges
path: /wiki/en/world/anchor-road/
checked: 1.3.26
sources: Scripts/Locations/AnchorRoadLocation.cs, Scripts/Systems/GangWar.cs, Scripts/Systems/GangWarAbsent.cs, Scripts/Locations/MainStreetDistricts.cs, Scripts/Core/GameConfig.cs, Scripts/Data/GauntletChampionData.cs, Scripts/Systems/QuestSystem.cs, Scripts/Systems/AlignmentSystem.cs, Scripts/Systems/MonsterGenerator.cs, Scripts/Systems/CombatEngine.cs, Scripts/Locations/MainStreetClassic.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | none
history: 1.3.19 | The list of rival teams counts players as members, and a war keeps its result when another player logs in during it.
history: 1.3.18 | A gang war is fought in battle rounds with up to 10 on each side, offline players of both teams included; members in prison sit out, and a team that holds the town with every member dead or in prison loses it without a fight.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | none
history: 1.3.10 | A contract is claimed only while it is still free, shows its days and says that failing takes no gold or standing, Sellsword contracts are turned in at the Sellsword Hall, and while you hold a bandit contract bandits are met in 3 fights in 8 in the forest and mountains.
history: 1.3.9 | Main Street opens in the classic layout by default, with the districts layout a choice in Settings.
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | Weapon enchants and life steal now work in bounty hunting and gang war fights, and magic resistance cuts a spell's damage there by up to half.
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.3 | Gauntlet monsters and champions of level 25 or more have more HP and hit harder, as dungeon monsters of that level do.
history: 1.3.2 | The Bandits on the Trade Road contract counts the wilderness bandits, needs 3 kills and lasts 14 days, and a jailbreak can be tried once a day.
history: 1.3.1 | none
history: 1.3.0 | none
history: 1.2.7 | none
history: 1.2.6 | none
history: 1.2.5 | A refused Sellsword Hall turn-in now says why in words, and the Gauntlet champion broadcast reaches each player in their own language.
history: 1.2.4 | none
history: 1.2.3 | none
---
Anchor Road is the town's challenge ground. From Main Street press C for Challenges. With the district layout, open the Castle Grounds district with C, then press C. It appears once the full town menu unlocks.

## Challenges

- **B Bounty hunting:** fight a townsperson with a dark reputation, or one near your level. It uses one of your daily player fights.
- **G Gang war:** your team fights another team. You need a team and team fights left for the day.
- **T The Gauntlet:** ten waves of monsters and champions, once a day, for an entry fee that grows with your level.
- **M Sellsword Hall:** take freelance contracts from three factions, a few a day.

The Gauntlet is not the [Arena](/wiki/en/online/arena/), which is online player combat.

## Bounty hunting pay

The board lists up to 5 NPCs with more than 200 Darkness, the darkest first; with none, 3 random NPCs up to your level + 5. A fight uses one of your daily player fights. A win pays the target's level x 100 + its Darkness in gold and its level x 50 experience, and leaves the target at 0 HP. A loss leaves you at 1 HP or more.

## The Gauntlet

You need level {{balance:GauntletMinLevel}}, one of your daily player fights and {{balance:GauntletEntryFeeQuadraticCoefficient}} x your level x your level gold (9,000 at level 30). You can run it once a day.

### Gauntlet waves

There are {{balance:GauntletWaveCount}} waves. Waves 1 to 3 are a single monster of your level - 3 + the wave number. Waves 4 to 10 are the seven champions in order, each a monster of your level + its level bonus (at most 100) with its own HP, Strength and Defense multipliers and abilities, fighting as a boss. You fight alone.

{{table:gauntlet-champions}}

Between waves you regain {{percent:GauntletHealBetweenWaves}} percent of your maximum HP and {{percent:GauntletManaRestoreBetweenWaves}} percent of your maximum mana, and before each wave after the first you can stop and keep what you have won.

### Gauntlet rewards

Each wave won pays {{balance:GauntletGoldPerWavePerLevel}} x your level gold and {{balance:GauntletXPPerWave}} x the wave number x your level experience, and 1 Fame for waves 1 to 3, 2 for 4 to 6, 3 for 7 to 9 and 5 for wave 10. At level 30, all ten waves pay 15,000 gold and 41,250 experience before the final bonus. Finishing wave 10 pays a final bonus by your level when you finish, and the title of that tier if it is your best so far:

{{table:gauntlet-tiers}}

A Grand Champion keeps +{{percent:GrandChampionDamageBonus}} percent damage and +{{percent:GrandChampionDefenseBonus}} percent defense for good. The Gauntlet has its own achievements.

### Gauntlet champion loot

Each champion you beat drops its own item, made at your level. One champion per run, chosen at the start (the Tyrant 35 percent of the time, each other champion about 11 percent), drops at your top rarity: Uncommon below level 20, Rare from 20, Epic from 40, Legendary from 60 and Artifact from 80. The others drop 1 or 2 rarities lower.

### Can I die in the Gauntlet

Each wave is to the death {{balance:GauntletDeathChancePercent}} percent of the time: losing that wave is a real death and also takes back the Fame of the run. Losing any other wave costs {{percent:GauntletDragoutXPLossPercent}} percent of your experience and the run's Fame + {{balance:GauntletDragoutFameLossPenalty}}. Fleeing a wave ends the run with what you have won.

## Sellsword Hall contracts

The Crown, the Shadows and the Faith each post contracts on the board, which refreshes once a day; an unclaimed contract leaves after {{balance:MercContractStaleDays}} days. You can claim {{balance:MaxMercContractsPerDay}} contracts a day and have 7 days to finish each one, 14 for Bandits on the Trade Road.

### Sellsword ranks

Your rank comes from the contracts you have completed, and it sets how many contracts each faction shows you and your pay. Tier 2 contracts appear from the Sellsword rank.

{{table:merc-ranks}}

### Sellsword contract pay

A contract pays your level x {{balance:MercContractBaseGoldTier1}} x the contract's pay factor in gold, times your rank's pay factor when you turn it in. Its count is the contract's base count + your level / 5, except Bandits on the Trade Road, which needs 3 kills at any level of the Bandit Scouts and Mountain Bandits of the [wilderness](/wiki/en/world/wilderness/); while you hold it, they are met in 3 fights in 8 there, not 1 in 8. At level 30, Unhallowed Dead (pay factor 1.0, base count 3) pays 4,500 gold for 9 Zombie kills before your rank's factor.

{{table:merc-contracts}}

A completed contract adds 15 standing (tier 1) or 20 (tier 2) with its faction, at most {{balance:MaxDailyMercStandingGain}} a day per faction. A Faith contract also moves you 3 toward Chivalry and a Shadows contract 3 toward Darkness. The count of completed contracts carries over into [New Game Plus](/wiki/en/characters/new-game-plus/).

## Gang war battle rounds

A gang war uses one of your team fights. Only a team with at least one NPC member can be attacked; the list of rival teams counts NPCs and players as members. Your side is you and up to 9 members of your team, the strongest first; theirs is up to 10 of their members, the weakest first. Living NPCs fight, and online so do the offline players of both teams, each as a copy of their saved character.

Members in prison sit out on both sides. So does a player who is online, sleeping at Home, resting in the Safe House, already attacked in the Arena or killed in a gang war that day since their last login, killed in their sleep, or in another gang war at that moment. Your other characters on the same account never join.

If a rival team holds the town and every member is dead or in prison, you take the town without a fight. A player killed in their sleep counts as dead; any other player member out of prison blocks the takeover, and so does one who is online. If nobody on the other team can fight for any other reason, the war is refused and you keep the team fight.

Before the first round, choose F (or Enter) for fast or D for detailed: fast shows only each round's results, detailed shows every blow of the bouts you do not fight yourself.

The war is fought in battle rounds. Each round you face the first living enemy and each living teammate takes the next living enemy; anyone left over waits for the next round. Your own bout is a normal fight. The other bouts are fought to the death by the game: a blow does the more of the striker's level x 3 and its Strength + weapon power - the target's Defense, plus a little; after 60 exchanges the fighter with the smaller share of its HP left falls. Each round ends with its results (who fell, in how many rounds) and the HP the survivors have left. The other fighters start at full HP, nobody heals between rounds, and a fallen NPC dies as in any team war (it can die for good, at 2 percent before the level reduction).

An offline player who falls keeps their gold. They get a mail, and their sleep report tells them of the war: they wake at the Temple with a quarter of their maximum HP and no mana. One who logs in before the war ends loses nothing. Each offline player who falls, on either side, uses one of your {{balance:MaxPvPAttacksPerDay}} [Arena](/wiki/en/online/arena/) attacks for the day and counts as an Arena win for you.

If you die or flee, your teammates finish the fights of that round, then the attack ends and is lost, even with teammates standing. If your teammates all fall but you stand, the war goes on. You win when every enemy is dead. Each enemy your side kills pays its level x 50 gold and its level x 25 experience, all to you, on top of what your own fights pay; a lost war pays half. A win over the team that holds the town gives your team the town.

## Town control

With a team you can press C to claim the town for your team, or F to give up town control.

## Prison grounds and jailbreak

P leads to the prison grounds outside the cells. You can view the prisoners, or try a jailbreak once a day. The chance is 30 + your level + Agility / 5 percent. A success moves you 50 toward Chivalry and makes the news. A failure costs a fifth of your maximum HP, never below 1, and moves you 25 toward Darkness. Nobody is freed either way.

## Status and return

S shows your challenge status, and R returns to Main Street.
