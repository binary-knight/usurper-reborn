---
title: Potions, herbs and supplies
path: /wiki/en/items/consumables/
checked: 1.3.26
sources: Scripts/Locations/HealerLocation.cs, Scripts/Systems/CombatEngine.cs, Scripts/Systems/PotionBonus.cs, Scripts/Core/GameConfig.cs, Scripts/Core/Character.cs, Scripts/Locations/HomeLocation.cs, Scripts/Locations/MagicShopLocation.cs, Scripts/Locations/BaseLocation.cs, Scripts/Systems/CityControlSystem.cs, Scripts/Systems/MentalSystem.cs, Scripts/Systems/DifficultySystem.cs, Scripts/Systems/MaintenanceSystem.cs, Scripts/Systems/DailySystemManager.cs, Scripts/Locations/DungeonLocation.cs, Scripts/Systems/OldGodBossSystem.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | Online and in BBS door games, potion spoilage happens once at each player's own daily reset.
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | The Healer works out how many potions and antidotes you can afford with tax on the whole order and asks before charging a total that differs from the quoted price, and each player's potion wait in an Old God fight shows in the menu and no longer costs a turn when you press I.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | Members of the Faith pay 15 to 35 percent less at the Healer for potions, antidotes and Willow Draught, and the dungeon merchant's healing potion costs the town price for your level minus 15 on any floor.
history: 1.3.10 | A healing potion drunk in a fight is refused at full health and asks first when under 10 percent of maximum HP is missing, and a dungeon outpost or street merchant sells potions at 1.25 times the town price and takes no gold for one you cannot carry.
history: 1.3.9 | none
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | none
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.3 | U spends one healing potion to rescue a Downed ally, and in an Old God fight a rescue starts the potion cooldown.
history: 1.3.2 | The difficulty's healing multiplier applies to every healing potion you or your party drink, and a Mystic Shaman drinks a mana potion automatically like the other mana classes.
history: 1.3.0 | A healing potion heals at least 20 percent of the drinker's maximum HP, and a potion given to an ally at least 20 percent of the ally's maximum HP.
history: 1.2.7 | none
history: 1.2.6 | none
history: 1.2.5 | Healer menus and the potion and herb labels are shown in all five languages.
history: 1.2.4 | none
---
Consumables solve particular problems. Healing supplies restore HP, mana supplies restore casting resources, antidotes cure poison, Willow Draught restores Mental in the dungeon and herbs give a short buff. One does not substitute for the others.

## Use the correct supply

Check the combat and room menus for available consumable actions. Herbs and potions can interact with healing bonuses; the final amount is not always the raw item label.

## How much a healing potion heals

A healing potion heals 30 + 5 x your level + a random 10 to 29, or {{percent:ScaledPotionMaxHPFraction}} percent of the drinker's maximum HP when that is more. At level 10 with 800 maximum HP the flat part is 90 to 109 and 20 percent is 160, so a potion heals 160. It never heals more than the HP you are missing. A potion given to an ally uses the ally's maximum HP for the 20 percent. Outside a fight in the dungeon the random part is 10 to 30.

### Potion Mastery (Alchemist)

An Alchemist's healing potions heal {{percent:AlchemistPotionMasteryBonus}} percent more, also when the Alchemist gives one to an ally. Mana potions do not get the bonus.

## Potions in a fight

In a fight, I drinks healing potions: as many as it takes to fill your HP, all in one action, each healing the same rolled amount. With both kinds of potion and HP and mana both missing, I asks which kind. A mana potion restores 30 + 5 x your level mana, one per action. Drinking is your action for the round. At full HP a healing potion is refused and your action is not spent; when you are missing less than 10 percent of your maximum HP, the game asks first, and No spends nothing. H heals an ally with a potion or a spell, and U spends one potion to lift a [Downed ally](/wiki/en/combat/party/#downed-allies).

### Potion cooldown in Old God fights

In an Old God fight, wait {{balance:bossPotionCooldownRounds}} round after drinking a healing or mana potion or using one to rescue a Downed ally. The menu shows your own wait. If you press I during the cooldown, you can choose another action for the same turn. A follower still has the original time limit. Rescue returns when the wait ends. The cooldown ends with the fight. Ordinary fights and floor bosses have no potion cooldown. Herbs have none anywhere.

### Difficulty and potions

On Easy every healing potion you or your party drink heals 25 percent more, and on Nightmare 25 percent less, in a fight or out of it. The multiplier comes before Potion Mastery and the Infirmary, and the heal and the number of potions to full HP that a menu shows include it. An opponent's potion in a fight against another player is not changed.

### Auto-combat and Auto Heal

Auto-combat drinks one healing potion when your HP is at or below your threshold: {{balance:AutoCombatHealPercentDefault}} percent by default, set from {{balance:AutoCombatHealPercentMin}} to {{balance:AutoCombatHealPercentMax}} in steps of 10.

With Auto Heal on, after a fight you drink healing potions until the HP you are missing is less than half an average potion. The average potion is 50 + 5 x your level, or 20 percent of your maximum HP when that is more, times the difficulty multiplier above (with Potion Mastery, 50 percent more). A class with mana does the same with mana potions, by 30 + 5 x level.

Willow Draught stops at your ordinary Mental cap and is kept if there is nothing to restore. Addiction and Broken require their own treatment decisions.

## Healing potion price and how many you can carry

A healing potion costs {{balance:HealingPotionBaseCost}} + level squared / 2 gold before tax: 300 at level 20, 1,350 at level 50 and 5,100 at level 100. You can carry 20 + (level - 1) healing potions: 39 at level 20. That is also how many the Healer and the Magic Shop let you buy up to. At daily maintenance, if you have at least 22 healing potions, half the excess over 20 spoils, rounded down. Online and in BBS door games this happens once at your own daily reset, when your Chivalry and Darkness deed counters also refill. The Healer (B) and the Magic Shop (H) both sell them; the Magic Shop puts its own price modifiers on the same base price. The Healer rounds tax on the whole order of healing potions, mana potions or antidotes. If the total differs from the quoted price times the quantity, you see the exact cost and can decline before paying.

## Mana potion

A mana potion restores 30 + level x 5 mana and costs {{balance:ManaPotionBaseCost}} + level squared / 2 gold before tax: 130 mana for 350 gold at level 20. You can carry 20 + (level - 1). Any class can buy them, to give to a teammate. One you give to a teammate restores 20 + 3 x your level + 5 to 24 mana. The Healer (M) and the Magic Shop (M) sell them.

## Antidotes

An antidote costs 75 gold at the Healer (N) before tax and cures poison. You can carry 5 + level / 10, rounded down: 7 at level 20 and 15 at level 100.

## Willow Draught

A Willow Draught costs as much as {{balance:MentalWillowPotionMultiplier}} healing potions at your level, plus tax: 600 gold at level 20 before tax. It restores {{balance:MentalWillowDraughtGain}} Mental in the dungeon, and you can carry {{balance:MaxWillowDraughts}}. Buy it at the [Healer](/wiki/en/world/healer/) (W).

## Herbs

Herbs grow in the Herb Garden at [Home](/wiki/en/world/home/). Each Garden level unlocks the next herb and one more herb a day to gather, up to 5 a day at level 5. Use a herb with `/herb` (or `/j`) anywhere, from J at Home, or in combat.

{{table:herbs}}

Only one herb buff is active at a time; a new herb buff replaces the old one. A buff counts down by fights. An Alchemist's Healing Herb heals {{percent:AlchemistPotionMasteryBonus}} percent more (37.5 percent of maximum HP), and an Alchemist's herb buffs last half as long again: 7 fights in place of {{balance:HerbBuffDuration}}, 4 in place of {{balance:HerbSwiftDuration}}.

## Keep a reserve

Bring enough supplies to return safely, not just to win the next fight. Camp or town treatment can save consumables, but neither is available in every situation.
