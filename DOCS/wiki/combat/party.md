---
title: Party and allies
path: /wiki/en/combat/party/
checked: 1.3.26
sources: Scripts/Locations/DungeonLocation.cs, Scripts/Systems/TeamBalanceSystem.cs, Scripts/Systems/CombatEngine.cs, Scripts/Systems/TeammatePolicy.cs, Scripts/Systems/TeamSystem.cs, Scripts/Systems/MaintenanceSystem.cs, Scripts/Systems/WorldSimulator.cs, Scripts/Systems/CompanionSystem.cs, Scripts/Locations/CastleLocation.cs, Scripts/Locations/LevelMasterLocation.cs, Scripts/Locations/TeamCornerLocation.cs, Scripts/Locations/InnLocation.cs, Scripts/Locations/HomeLocation.cs, Scripts/Systems/DailySystemManager.cs, Scripts/Core/GameConfig.cs, Scripts/Systems/DungeonBalance.cs, Scripts/Systems/CombatEngine.Dungeon.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | Shared finds split gold among the living players present, the post-fight lines show the party total and your share, and online the next menu shows a receipt for team wages.
history: 1.3.20 | Party cover in ordinary rooms from floor 20 goes by the Armor Power of the guard and of the fighter hit, and enrage in the later god fights weakens it.
history: 1.3.19 | none
history: 1.3.18 | The dungeon names each ally's experience share, shares never pay more than 100 percent, gold from a floor boss bonus, a floor clear or a chest is split like fight gold, a saved NPC who left your team does not rejoin, and a team holds up to 10 members.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | none
history: 1.3.10 | Online, each player pays the daily wage of the NPCs on the team at their own daily reset.
history: 1.3.9 | none
history: 1.3.8 | In a cleared dungeon room an ally can be told to wait, out of every fight, until you walk back, call it back, change floor or leave the dungeon; NPC allies who see a teammate finished remember it, a fall you could have stopped lowers their opinion of you without them bringing it up in talk, and the stance rows wrap at 79 columns.
history: 1.3.7 | none
history: 1.3.6 | An NPC ally's party heals, buffs and songs now reach you and give the ally its share only once, its ally heal can pick you, Death's Embrace now leaves an ally standing at 15 percent of its maximum HP, and Rescue lifts each Downed ally once per fight, so an ally finished after its rescue no longer counts as left to die.
history: 1.3.5 | A living companion now takes the NPC teammate's 75 percent share of the experience from room features and shared rewards.
history: 1.3.4 | none
history: 1.3.3 | A companion, NPC ally, spouse, lover or fighting beast at 0 HP is Downed: U rescues it with a healing potion, a Beast, Insectoid, Shadow or Undead monster or a boss can finish it, and it stands up with half its maximum HP when the fight ends.
history: 1.3.2 | An NPC at Friendship or closer charges 15 percent less to enter the dungeon and one at Anger or worse 25 percent more, a short purse leaves behind only the NPCs you cannot pay for, and NPC party members keep their gear.
---
Your dungeon party is you and the allies who fight beside you: story companions, NPCs from your team, your spouse and lovers, an active fighting beast, and as ruler your royal mercenaries. Online, grouped players and player echoes can join too. This guide covers what every kind of ally shares; [companions and beasts](/wiki/en/combat/companions/) covers the story companions and beasts themselves.

## Party size

A dungeon party holds you and at most 4 allies. When you enter the dungeon your active companions join first, then the NPC allies you took along while fewer than 4 allies are present, then your active fighting beast, which joins even when 4 are already there. Player echoes and royal mercenaries come after it and join only while fewer than 4 allies are present, the beast included.

## Who can join the party

On a dungeon floor's overview, T opens party management. A adds an NPC ally: an NPC on your team who is alive and not in prison, your spouse, or one of your lovers, while the same holds for them. C and a number add a recruited companion who is not active. Both need fewer than 4 allies in the party. R removes an ally. Royal mercenaries join by themselves while you rule.

If a saved NPC cannot return, the entry notice names the ally and tells you whether they are dead, in prison or waiting for room in the party.

## Covering heavy hits

With at least two fighters, you can use cover in ordinary dungeon encounters from floor 20. Practice on the way to floor 25. You can cover each other in the rooms there, but Maelketh bypasses cover. Cover works against the five later Old Gods who allow allies. Aurelion is a solo trial. A fighting beast cannot provide cover or fill the second slot. The game checks after the party acts, before the enemies strike. There is no cover during a surprise attack before your first turn.

- A Warrior, Paladin, Barbarian, Tidesworn, tank companion or NPC with a tank specialization can cover the party at 70% HP or higher. Heal them before the enemy turn to restore cover immediately.
- Any armored fighter can use **Defend** to cover the party for that round, even when hurt. The eligible fighter with the most Armor Power guards. Multiple guards do not stack.
- A wound matters at the next check. If the guard falls, leaves or cannot act, cover stops immediately. An ally waiting behind cannot guard.

Check the Armor Power target in the combat log. Both the guard and the fighter taking the hit need armor. On floors 20 to 25, aim for 350 each. This blocks 90% of the damage above 15% of the target's maximum HP. A 350 hit on someone with 1,000 maximum HP lands for 170. Empathic Link splits the damage that gets through.

By floor 35, two fighters meeting the target can stop all the excess. A guard with only half the required armor stops just one eighth of it even if the other fighter is fully equipped. Aim for 2,100 each on floor 50 and 3,590 each on floor 100. The threshold for cover falls to 7% of maximum HP by floor 35, stays there through 50 and rises to 13% by floor 80. Smaller hits still land in full.

In the party fights from Veloura onward, enrage cuts cover by one third until Dispel Evil clears the enrage. A Cleric ally can try this spell for you. Keep a damage dealer attacking. The god's [area attacks](/wiki/en/monsters/bosses/) grow stronger after the timer expires, even if you dispel enrage. Channels and damage over time have their own rules.

## Dungeon entry fee

An NPC ally more than 5 levels above you charges a fee each time you enter the dungeon: the levels above you minus 5 (at most 20), times 100, times 1 plus a tenth of its level rounded down. Example: you are level 10 and the NPC level 30, so 15 times 100 times 4 is 6,000 gold. Your spouse pays half that fee and a lover 25 percent less. Otherwise an NPC whose relation to you is Friendship or closer charges 15 percent less, and one at Anger or worse 25 percent more; a lover who is also a friend still pays 25 percent less. Story companions, beasts, player echoes and mercenaries charge nothing.

The game shows the fees and asks you to pay them. If you say no, every NPC ally with a fee stays at the entrance. If your gold does not cover them all, the game goes through the NPC allies from the dearest down and keeps each one whose fee your remaining gold still covers; you are asked to pay for those, and the others stay at the entrance. Your story companions, your beast, player echoes, mercenaries and allies without a fee come along either way. Saying no then leaves every NPC ally with a fee behind.

## Experience in a party

### Team bonus

Discoveries, room features and riddles divide gold among the living players present. Your NPC allies have no share of these finds. The game rounds each share down and drops the remainder. For example, a find of 3,040 gold gives three players 1,013 each. Experience from the same find follows the group level rules separately.

A fight won with at least one living story companion or grouped player in it pays 15 percent more experience and 15 percent more gold. NPC allies, beasts and mercenaries alone do not give the bonus.

### Experience cut for a stronger ally

Your experience from a fight is cut when the highest level living ally who is not a story companion or a grouped player is above your level: 6 to 10 levels above leaves you 75 percent, 11 to 15 leaves 50 percent, 16 to 20 leaves 25 percent, and 21 or more leaves 10 percent. Up to 5 levels above costs nothing.

### Experience split

After a fight the party total is the amount before personal bonuses. The game rounds each slot down to whole experience points, then applies your own Training Grounds, Awakening and weekly god bonuses to your share. For example, 70 percent of 1,524 gives 1,066. With a personal bonus of 165, your final gain is 1,231.

By default, combat experience is split evenly between you and every living ally below level 100 in the first 4 ally slots. You take the rounding remainder. Grouped players earn their own experience. They and player echoes skip these slots.

For a custom split, open T on the floor overview, then X. Slot 0 is yours. Percentages stay with slots 1 to 4 when allies change. For example, you give slot 1 to a hired ally at 25 percent and leave slot 2 at 0. If you recruit an active story companion and enter the dungeon again, the companion joins first and gets 25 percent. The hireling moves to slot 2 and gets 0. An ally told to wait skips the fight, so the allies behind it move up until it rejoins.

The dungeon shows your current custom split by name on entry and when the split changes. X shows both the saved percentages and what a fight would pay now. A dead or level 100 ally keeps its slot but gets no share. The shares of those slots and any empty slots go to you, or with R on, to you and the eligible allies evenly. An empty slot still counts toward the 100 percent limit. Set its share to 0 to free it up. E returns to an even split.

With no eligible allies, you get all the experience. Otherwise, any percentage you leave unassigned goes unpaid. If an older save totals more than 100 percent, combat scales the shares down to 100 percent and gives you the rounding remainder. The saved percentages stay unchanged until you edit them.

### Catch-up for allies below your level

An ally below your level gets 10 percent more of its experience share for each level it is behind, with no cap: 10 levels behind doubles it.

### Giving your experience to an ally

At the Level Master, H (help a team member) gives an active companion, an NPC on your team or your spouse up to half of your own experience; it leaves your total.

## Gold in a party

Without a grouped player in the fight you keep all the gold. Online, with a grouped player in the fight, the gold is split equally between you and every living ally except story companions and player echoes; each grouped player and each NPC ally gets one share. An ally told to wait gets no share. The leader sees both the total before the split and their own gain. Each share rounds down to a whole gold piece. A follower with a gold boon or Fortune's Tune sees the amount including that bonus.

The same allies share the gold from a floor boss bonus, a floor clear or a treasure chest. Without a living grouped player present, you keep that gold. Only living party members who came with you count toward the level gap for these rewards and room discoveries. Story companions still earn their usual experience.

## Ally stances

Each ally that takes orders has a stance: Balanced (the default), Aggressive or Cautious. Set it for a companion at the Inn with P, then T, or for any ally in a dungeon room with Y (party), then T. Grouped players, player echoes and royal mercenaries take no orders and always act Balanced. The thresholds are shares of the ally's own maximum HP:

{{table:ally-stances}}

An ally that is about to die drinks its own potion before helping anyone. An ally with only one potion keeps it for itself, unless the most hurt member is you and you are below 30 percent HP. A braced ally takes half damage for the round. Monsters choose a Cautious ally less often, and a braced Aggressive ally draws their attacks.

When nobody in the party needs a heal, a Cleric ally who can cast Purify cures a member who is poisoned or diseased: you first, then the member with the lowest share of HP.

An ally's party ability, such as a Bard's song, a Cleric's party prayer, an Alchemist's brew, a Wavecaller's or Tidesworn's party ability or a Shaman's totem, reaches you and every other living member once at the share it gives teammates, and the ally once at its own share. An ally's healing ability, such as Lay on Hands, heals the member with the lowest share of HP, you included, when that share is below the ally's own. An ally's Earthbind Totem cuts the monsters' attack as yours does, and an ally holding Bloodlust heals on its own kills. An ally casts Turn Undead only on an undead or demon foe and never uses Disappearing Act.

A Wavecaller's Empathic Link links one ally for 4 rounds: you pick the ally from the target list (Enter takes the most hurt ally), and an ally casting it links the most hurt living member, you included. While the link holds, half of each monster hit on the linked member goes to the Wavecaller instead, never taking the Wavecaller below 1 HP, and the linked member has 30 more defense; the Wavecaller gets no defense from it. With no living ally the ability is refused before it costs anything.

## Telling an ally to wait

In a cleared dungeon room, Y (party), then W tells an ally that takes orders to wait there; a fighting beast can wait too. Grouped players, player echoes and royal mercenaries take no such order, and only the leader of a group has it. A waiting ally keeps its place in the party, so it still counts toward the 4 allies, but it is in no fight, ambushes included, and it takes no experience or gold share, no potion, no camp or rest and no effect of a room feature. In the party menu it shows as waiting in place of its stance.

It rejoins when you walk into its room, with a line, or when you call it back with Y, then C, anywhere on the floor. It catches up with you, with a line, when you take the stairs or change floor in any other way, when you leave the dungeon by any exit, and when your session ends: a wait is never saved. An ally that leaves the party while it waits is no longer waiting. Online, a grouped follower's party view shows it as waiting.

## Potions and rest for allies

The victory summary lists the healing potions each ally used, including any borrowed from your belt. If the ally drank mana potions, it shows a separate count for those.

Resting at Home (E) or spending the night at the Inn in single-player fully heals your active companions and every NPC on your team or in your dungeon party. Both also refill their potions, as does the daily reset. When you sleep online at Home or in a rented room, you and your active companions recover full HP and mana. NPC allies and potion stocks stay as they were. An NPC ally that casts spells is filled to 2 healing potions plus half its level, any other to 5 plus half its level, never above 5 plus its level; a caster also gets 3 mana potions plus a third of its level, never above 3 plus half its level. A refill never lowers what an NPC ally already carries. Companion potions are on [companions and beasts](/wiki/en/combat/companions/#companion-potions-and-rest).

## Party gear

When several pieces of gear drop in an online fight, the leader and the other living players take turns getting the first offer. If someone leaves while deciding, the next player in line still gets their turn. A follower has 30 seconds to answer a first offer, and a player has 10 seconds to claim a piece someone else passed.

The recipient list skips fighting beasts, royal bodyguards and player echoes. These allies cannot keep equipment. When you equip an NPC ally with a drop, the gear it replaces goes into your backpack. Without room for it, the ally keeps what it wears.

NPCs in your party keep the gear you give them. The world does not re-gear or sell from an NPC on your team, an NPC in your dungeon party, your spouse or your lovers: only your own actions change their gear. NPCs on your team or in your dungeon party also stay out of the town's errands; your spouse and lovers still go about town and come home to you, but never to buy gear. Other NPCs do not attack an NPC on your team or in your dungeon party; a spouse or lover who is not in your dungeon party can still be attacked in town. Online, this covers your team, and your dungeon party while it is in the dungeon. NPCs outside a party shop for gear their class can use and replace a piece only with one that is stronger and worth more; the piece they replace goes to their stock for sale.

## Hiring NPCs

At Team Corner, N hires an NPC who is not on a team onto your own team. You need a team first, and it holds at most 10 members counting you (see [teams](/wiki/en/online/teams/)). Hiring works in single-player and online.

### Hire price

- The per-level part is the lower of {{balance:NpcRecruitmentCostPerLevel}} gold per level and {{balance:NpcRecruitmentCostPerLevelSquared}} gold times the level squared: lower below level 25, the same from level 25 up. The NPC's Strength, Defense and Agility added together, times 20 gold, are added.
- An NPC above your level costs {{balance:RecruitAboveLevelPercentPerLevel}} percent more for each level above you, up to {{balance:RecruitAboveLevelMaxPercent}} percent of the price at 10 levels above. An NPC more than 5 levels below you costs 30 percent less.
- Your relationship with the NPC then multiplies the price: Friendship {{percent:RecruitPriceFriendship}} percent, Trust {{percent:RecruitPriceTrust}}, Respect {{percent:RecruitPriceRespect}}, Normal {{percent:RecruitPriceNormal}}, Suspicious {{percent:RecruitPriceSuspicious}}, Anger {{percent:RecruitPriceAnger}}. An NPC at Enemy or Hate is listed but will not join.
- Your own grown child joins at {{percent:AdultChildRecruitmentDiscount}} percent of the price, whatever your relationship.
- No price is below 100 gold.
- The hire list shows the NPCs nearest your level first, within each relationship group.

### Who cannot be hired

An NPC already on a team, a special town character, a prisoner, an immortal and a dead NPC are not for hire. An NPC whose parent, sibling or child you killed refuses. Your spouse, lovers, casual partners and exes are not on the hire list: a spouse or lover joins the party from the dungeon party menu instead.

### The recruit pool

The town keeps a pool of up to {{balance:RecruitPoolSize}} NPCs without a team to hire: {{balance:RecruitPoolPerBand}} each at levels 1 to 5, 6 to 10 and 11 to 15. An NPC on your team does not age while it serves you. An NPC past its lifespan dies seven days after leaving your team.

### Daily wages

Each living NPC on your team costs a daily wage: the lower of {{balance:NpcDailyWagePerLevel}} gold per level and {{balance:NpcDailyWagePerLevelSquared}} gold times the level squared, at least 1. The wages are taken from the gold you carry once a day, at the daily maintenance. If you cannot pay them all, all the gold you carry is taken and nobody leaves the team. Online, the next menu shows how many NPCs were owed wages, the total due, the amount paid and the cash left. If you disconnect before that menu, your saved character keeps the receipt for your return.

## Royal mercenaries

Only the ruler can hire royal mercenaries, at the Castle with B (bodyguards). You can have up to {{balance:MaxRoyalMercenaries}}, and each costs {{balance:MercenaryBaseCost}} gold plus {{balance:MercenaryCostPerLevel}} gold per level of yours, from your own gold. They join your dungeon party while you rule, within the 4 ally limit, and take no stance orders.

## When an ally falls

An ally under Death's Embrace that a monster's hit brings to 0 HP rises at once with 15 percent of its maximum HP and dodges the next attack, as you do. It is not Downed and does not fall; the next hit that brings it to 0 HP is handled as below.

### Downed allies

A story companion, an NPC ally, your spouse or lover, or a fighting beast at 0 HP in a fight is Downed: it stays in the party at 0 HP, takes no turn, and no monster attack, heal or spell reaches it. The allies box of the combat screen shows a Downed ally as DOWN in place of its HP. Royal mercenaries and player echoes skip the Downed state, as described below. Grouped players have their own [death and resurrection rules](/wiki/en/combat/death/).

- **Rescue (U):** on your turn, while an ally is Downed and you hold a healing potion, U spends your turn and one from your belt to lift it with the heal it gives an ally (at least 20 percent of its maximum HP). Each ally can be rescued once per fight: if the same ally goes down again in that fight, U cannot lift it, and pressing U with only such allies Downed tells you so and spends nothing. With two or more you can still lift, you choose which. The Old God rule on drinks applies (see [consumables](/wiki/en/items/consumables/#potion-cooldown-in-old-god-fights)). Only the leader of the fight can rescue; a group follower cannot.
- **The finish:** a Beast, Insectoid, Shadow or Undead monster, or any boss, spends its action to announce that it closes on the earliest Downed ally, and on its first action of a later round spends it again to finish that ally. Other monsters, champions and elites of other families never finish anyone. A taunt on the monster or a hold that costs it its turn loses the finish, and a rescue ends it; the monster may announce again later.
- **The end of the fight:** every ally still Downed when the fight ends, won, fled or lost, stands up again with half its maximum HP. The end of a fight never finishes anyone.

Grief, the Mental loss and the loyalty cost of leaving a companion to die come only with a finish, never with a down. A Downed ally counts as left to die when it was Downed at the start of your turn, you could have rescued it (it had not already been rescued in that fight) and you did not choose Rescue. The party summary after a fight shows how often each ally went down and was rescued.

When a monster finishes an ally, every other NPC ally and story companion in the fight saw it, Downed ones included; a royal mercenary, a player echo and a grouped player do not count. Each NPC ally who saw it remembers the fall. If you could have rescued the fallen ally, by the same test, each NPC ally who saw it also remembers that you let it fall: its opinion of you drops by 0.1 (on a scale from -1 to 1), which gossip can carry through town and which lasts until newer memories push that one out, and each story companion who saw it loses {{balance:AbandonCompanionLoyaltyPenalty}} loyalty, with a line in its history.

### Story companion

A companion that a monster finishes is dead for good: see [when a companion dies](/wiki/en/combat/companions/#when-a-companion-dies).

### NPC ally

An NPC ally, spouse or lover that a monster finishes in your fight dies for good with a chance of {{percent:PermadeathChanceDungeonTeam}} percent times 1 minus {{balance:PermadeathLevelReduction}} per level of the NPC, never under 1 percent: 1.4 percent at level 20. No NPC death is permanent while fewer than {{balance:PermadeathPopulationFloor}} NPCs are alive or {{balance:PermadeathRaceFloor}} or fewer of its race are alive, and story NPCs are exempt. An ally who does not die for good comes back to life after a short while; if a saved party member is dead when you enter the dungeon, a line tells you, and it rejoins on a later entry once it is alive again; a saved party member who has left your team since (sacked, or gone from a team over its limit) does not rejoin, unless it is your spouse or lover, and a line tells you; Team Corner can raise a fallen member of your team for 1,000 gold per level. If it was Downed at the start of your turn, had not already been rescued in that fight, you held a usable healing potion and you did not choose Rescue, its opinion of you worsens when it is finished. A permanent death of your spouse, a lover or a friend starts grief: see [Mental](/wiki/en/characters/mental/). The oath-mark is on [groups](/wiki/en/combat/groups/#the-oath-mark).

### Royal mercenary

A mercenary who falls is gone for good; hire another at the Castle.

### Beast

A fighting beast is Downed like any ally and is never lost: see [fighting beasts](/wiki/en/combat/companions/#dire-wolf-and-storm-eagle-fighting-beasts).

### Player echo

A player echo that falls dissipates with no lasting effect on the player it copies.
