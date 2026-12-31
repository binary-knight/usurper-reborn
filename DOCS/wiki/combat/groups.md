---
title: Groups, followers and support
path: /wiki/en/combat/groups/
checked: 1.3.26
sources: Scripts/Systems/CombatEngine.cs, Scripts/Server/GroupFollowerDeath.cs, Scripts/Systems/PermadeathHelper.cs, Scripts/Locations/DungeonLocation.cs, Scripts/Systems/TeammatePolicy.cs, Scripts/Systems/MonsterTactics.cs, Scripts/Core/Character.cs, Scripts/Core/GameConfig.cs, Scripts/Systems/SpellSystem.cs, Scripts/Systems/PotionBonus.cs, DOCS/release-notes/RELEASE_NOTES_1.2.0.md
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | Each player rolls their own armor against an ordinary hit, Turn Undead with no target picks an undead or demon foe, Sanctuary protects for three enemy phases whatever the turn order, and Bless Weapon lasts through the fight.
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | The follower menu names what H will do and for whom, a follower has 30 seconds from the prompt, a retreat leaves only the current fight, the survivors fight on when the leader falls, and each player gets their own round-start healing and Defense bonuses.
history: 1.3.17 | After a group loot pass where a follower passed and the leader's ally took the item, the leader's character is saved, not the follower's.
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | none
history: 1.3.10 | none
history: 1.3.9 | none
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | An invulnerable teammate, companion or grouped player now takes no damage from a monster's attack, and Death's Embrace now leaves an ally at 15 percent of its maximum HP after a killing hit.
history: 1.3.5 | Each party member's own HP and mana regeneration gear restores a share of its maximum HP and mana each round, at most 10 percent.
history: 1.3.4 | A monster under a Cyclebreaker's Probability Shift misses a teammate or companion with 30 percent of its normal attacks.
history: 1.3.3 | An NPC of your team at 0 HP in your fight is Downed, and the oath-mark speaks only when a monster finishes it.
history: 1.3.2 | Every party member regains stamina and mana at round end, a Cleric teammate cures poison and disease with Purify, and a living Paladin on your side makes monsters roll against 2 more armor class.
history: 1.3.0 | Teammates and companions roll to hit as you do, a healing potion given to an ally heals at least 20 percent of the ally's maximum HP, and a hired NPC or a friend in your party carries the oath-mark of your banner.
history: 1.2.7 | none
history: 1.2.6 | none
history: 1.2.5 | Group combat lines name monsters in each player's own language and wrap inside 79 columns.
history: 1.2.4 | A follower's turn screen, menus, round status, group lines and NPC ally victory lines are shown in each player's own language.
---
Groups can combine damage, healing and protection. A teammate has its own resources and condition; your healthy leader does not make everyone healthy.

## Taking a turn as a follower

The party row shows your health, the leader's and each teammate's. Your action menu ends with a prompt showing how many seconds you have to reply. You have 30 seconds from that prompt before you attack automatically. If a chat message arrives, the prompt returns with the time left.

Use the spell numbers on your own turn. If Turn Undead is C6 and Cure Light is C1, **C6T2** aims at enemy 2 and **C1T1** heals you. The numbers can change with the spells you know and the mana you have. With no target, Turn Undead picks the undead foe or demon with the most HP. If no eligible foe remains, **C6** lets you choose again with the time left. In that case, if Turn Undead is your best attack spell, **C** alone tries your best heal for the party member with the lowest percentage of HP left. A specific enemy still in the fight stays your target, even if the spell has no effect on it.

As a follower, check the method and recipient shown beside **H** before you press it. H uses your highest-level available healing spell for the ally with the lowest percentage of HP left. A party spell heals the group. Without a usable heal, you give that ally one healing potion. If you cannot restore an ally's HP, H can give one mana potion to the ally with the lowest percentage of mana left. Potions come from your pack. If the choice becomes unavailable, you can choose again with the time left. Use **I** to drink a potion yourself.

If a turn or loot offer begins while you have the inventory, unequip or potion menu open, press Enter to close the menu. You can still answer in the time left. If you type your answer straight away, it goes to the new prompt and leaves the menu alone.

When you have first claim on a drop, read the item's bonuses above your choices. The other players see whether you equip it, take it or pass. If the leader ends the dungeon run, you return to town without pressing Enter.

R takes only you out of the current fight, and you can act in the next one: see [retreating as a group follower](/wiki/en/combat/fleeing/#retreating-as-a-group-follower). If the leader falls while another player still stands, the fight goes on and the survivors keep taking their turns. If they win, the leader's death is settled first. Unless it erases the leader's character, the fight then pays its experience, gold and loot. A leader who returns to the Temple ends the run, and no floor boss bonus or secret boss reward is paid.

Only the leader can discover a seal or read a fragment in a dungeon library. Lead a group or visit on your own to collect yours. A fragment awarded for a shared boss victory follows the rules for that fight.

If you join an Old God fight as a follower, Progress records the meeting even if the party loses. Your own choices, seals and the god's fate in your story stay with you.

## Support roles

Heals restore HP. Party wards absorb later damage and are not the same as immediately filling health. Sage ward changes in 1.2.0 make support relevant to party survival; read the spell description before deciding whether a heal or shield is needed.

In dungeon combat, Sanctuary protects its target for three enemy phases, starting with the round it lands. Turn order makes no difference. A stronger ward holds until it expires. Bless Weapon lasts through the fight. The attack number shows Strength plus weapon power, with temporary bonuses listed separately.

## Hits and potions

A teammate or companion makes the same [hit roll](/wiki/en/combat/#the-hit-roll) as you for each physical swing at a monster, with its own stats. A healing potion you give to an ally heals at least 20 percent of the ally's maximum HP.

## Who monsters attack

With allies alive, each monster picks its target at random, weighted: the chance to be picked is your weight divided by the sum of every party member's weight. A Paladin weighs 180 and a Magician 60, so with only those two the Paladin is picked 3 times in 4. A taunt comes first: a taunted monster attacks the taunter while the taunt lasts, every time for a hard taunt such as Taunt (T) and some of the time for a soft one. Alone, you are always the target.

The weight starts from the class:

{{table:target-weights}}

Then it changes:

- Armor power above 50 adds 30, above 30 adds 15, below 15 takes 20 off.
- Maximum HP above 500 adds 20, below 100 takes 20 off.
- [Defend](/wiki/en/combat/#defend-d) adds 40 for you, a grouped player, or an ally on the Aggressive stance; the table's last column shows it at the class weight.
- An ally's weight is then multiplied by its [stance](/wiki/en/combat/party/#ally-stances): 70 percent on Cautious.
- The weight is never below 10.
- Beast, Insectoid, Shadow and Undead monsters add {{balance:PredatorBonus}} to anyone at {{balance:PredatorHpPercent}} percent HP or less. Goblinoid, Fey and Demonic monsters add {{balance:SkirmisherBonus}} to a Magician, Sage, Cleric, Alchemist, Wavecaller or Abysswarden. Neither applies in an Old God fight.

## Monster hits on allies

A monster's normal attack on a teammate or companion makes no hit roll: it lands unless the ally holds a dodge of the next attack (Death's Embrace gives one), the monster is distracted (25 percent miss for an ordinary distraction, at most 60), the ally has Blur (20 percent miss) or the monster is under Probability Shift (30 percent miss).

An invulnerable teammate, companion or grouped player (Divine Shield, Avatar of Light, Divine Intervention, Avatar of Grace or Eternal Vigil) takes no damage from a monster's normal attack or from its ability, as you do; a status or mana drain from the ability still lands. A boss's party-wide blast and channelled attack are not blocked, for you or an ally. Death's Embrace on an ally works as on you: the first monster hit that would bring it to 0 HP leaves it at 15 percent of its maximum HP instead, and it dodges the next attack.

- **Ally defense:** for an ordinary hit, each player rolls their own Defense plus about 75% to 100% of their armor power, whether leading or following. NPC allies add a random amount below Defense / 8 and a random 0 to 5 x the square root of armor power. With 400 armor power a player rolls 300 to 400 armor and an NPC rolls 0 to 100. Allies add any ward, temporary defense and 2 while a living Paladin is in the party. A Barbarian or Mystic Shaman ally then takes 2 less, never below the minimum. A grouped player's own Well-Rested, food and song bonuses to Defense count too.
- **Several hits in one round:** the second hit on the same ally that round does 25 percent less and every later one 50 percent less.
- **Minimum and caps:** a hit does at least the larger of 1, 5 percent of the attack and 0.25 percent of the ally's maximum HP, and at most 75 percent of its maximum HP (85 percent from a boss, {{percent:BossFirstRoundsDamageCapPercent}} percent in a boss fight's first {{balance:BossFirstRoundsDamageCapRounds}} rounds). An ally that defends takes half.
- **Bosses:** a boss's hit on an ally does at least 1.5 x the boss's level before the cut for several hits in a round. In an Old God fight no single hit on an ally takes more than {{percent:OldGodTeammateDamageCapPercent}} percent of its maximum HP.

## Teammates regenerate stamina, mana and gear regeneration

At the end of every round each living party member regains combat stamina and, for a class with mana, mana, by the same rule as you on its own stats: see [regeneration in combat](/wiki/en/combat/#regeneration-in-combat). It happens also after you have fallen. Each also regains HP and mana from its own regeneration gear, as a share of its maximum. At the start of the round, each living player gets their own Troll regeneration, Terravok shrine healing and Blessed Aura if eligible. These effects continue when you follow another player or the leader falls.

## Curing poison and disease

A Cleric in your party who knows Purify casts it on a living party member who is poisoned or diseased once nobody needs healing, you first, then whoever has the smallest share of HP left. Purify removes the Poisoned and Diseased statuses and trap poison. It costs normal mana, one cast a turn, and the Inn's spell switch for Purify turns it off. A party healer never picks Purify as a heal.

## The oath-mark

An NPC hired for your team, and an NPC friend who joins your dungeon party, carries the oath-mark of your banner; story companions do not. The game says so when you hire, in your team view and when someone joins the party. The oath-mark does not change the chance that a fall at your side is permanent: see [when an ally falls](/wiki/en/combat/party/#when-an-ally-falls). When one of them is finished in your fight and will recover, the game says the oath-mark held. When one is lost for good, a short scene plays. If the one who fell and will recover is your spouse, lover or affair partner, the marriage or romance is not ended.

## Mental in a group

Grouped followers pay their own dungeon strain and end-of-fight losses using their own race, class and HP. Camp and Safe Haven recovery is shared with grouped followers. Fear and hallucinations still follow the affected player's Mental.

A follower who collapses may leave the group for rescue or die in deeper floors. Inspect group condition before another fight.

If you die as a follower, you leave the fight. With [permanent death](/wiki/en/combat/death/) disabled, you return to the Temple at full HP without spending gold or a resurrection. Only solo fighters and leaders see the death menu. With permanent death enabled, followers and leaders follow the same resurrection rules.

## Devotion

Living grouped players earn their own god's qualifying victory deeds, within their own daily cap. A Miracle is also personal to the player who can call it.

Read [party and allies](/wiki/en/combat/party/) for party size, fees, experience and stances, [teams and guilds](/wiki/en/online/teams/) for the social side and [companions](/wiki/en/combat/companions/) for story followers.
