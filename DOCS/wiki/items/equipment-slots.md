---
title: Equipment slots
path: /wiki/en/items/equipment-slots/
checked: 1.3.26
sources: Scripts/Core/EquipmentEnums.cs, Scripts/Core/Character.cs, Scripts/Systems/InventorySystem.cs, Scripts/Locations/BaseLocation.cs, Scripts/Core/Items.cs, Scripts/Systems/EquipmentComparison.cs, Scripts/Systems/CombatEngine.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | Purchases, trade packages and gear taken off a character respect the 50 item limit.
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | Every bow needs both hands, a swap checks for pack space before anything comes off, worn cursed gear stays in its slot, and the list for one slot has pages and its own item numbers.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.11 | none
history: 1.3.10 | The loot comparison for a two-handed weapon counts the off hand weapon and names the off hand item it takes off.
history: 1.3.9 | none
history: 1.3.8 | none
history: 1.3.7 | The maximum HP from Titan's Resolve shows as soon as the item is put on or taken off, and a loot item keeps its effect line after it has been worn.
history: 1.3.6 | none
history: 1.3.5 | Life steal, mana steal and a shield's enchanted armor class are kept when an item moves between your equipment and your backpack.
history: 1.3.4 | none
history: 1.3.3 | none
history: 1.3.2 | A Mystic Shaman follows its own main hand and armor weight rules.
history: 1.3.0 | When you dual wield, each swing uses the weapon in its own hand and Status shows the weapon power of each hand, and the loot comparison for a shield warns when the shield would take off the weapon your spells or abilities need.
history: 1.2.7 | none
history: 1.2.6 | none
history: 1.2.5 | Equipment and backpack rows mark weapons [1H] or [2H] and armor weight as [Lgt], [Med] or [Hvy], with stats separated by spaces.
history: 1.2.4 | none
history: 1.2.3 | none
---
Your character wears equipment in named slots. Open your inventory from a location menu with `*` or the `/inventory` command to see every slot and change what is in it.

## Slots on the inventory screen

The inventory screen groups the slots in three sections. The key before each slot selects it.

Select a slot to see only the items that fit it. Use `<` or `>` to turn pages and enter the number shown, such as `B16`, to inspect an item. The numbers belong to the current list. After `Q` takes you back to the full backpack, the same number may refer to a different item.

**Weapons**

- 1, Main Hand: your main weapon.
- 2, Off Hand: a second one-handed weapon or a shield.

**Armor**

- 3, Head: helms.
- 4, Body: chest armor and robes.
- 5, Arms: bracers.
- 6, Hands: gloves.
- 7, Legs: greaves.
- 8, Feet: boots.
- 9, Waist: belts.
- F, Face: masks. While following a dungeon leader, press `*` to see your mask and `U` to choose an item to remove.
- C, Cloak: cloaks.

Your follower inventory uses the numbers on the list you opened. If a drop moves an item, you still equip the one you chose. If it has left the pack, choose again. Make room before removing gear. A swap can use the space freed by the item you equip, but a two-handed weapon may send two items back to your pack.

**Accessories**

- N, Neck: an amulet or necklace.
- L, Left Ring: a ring.
- R, Right Ring: a ring.

## Weapon slots and handedness

There are two weapon slots, Main Hand and Off Hand. Each weapon is one-handed, two-handed or off-hand only. Shields, bucklers and tower shields are off-hand only.

- A one-handed weapon can go in either hand.
- Two one-handed weapons and no shield is dual wielding. Each swing uses the weapon in its own hand, the off-hand swing deals half damage, and Status shows the weapon power of each hand.
- A two-handed weapon fills both hands. Equipping one moves whatever was in both hands to your inventory.
- Equipping a shield while you hold a two-handed weapon takes the two-handed weapon off.
- A one-handed weapon cannot go in the off hand while you hold a two-handed weapon; the game refuses with a message.
- Staves, mauls, polearms and bows always count as two-handed.
- When loot offers a shield, the comparison warns if the shield would take off the weapon your class's spells or abilities need.
- A cursed item you wear stays in its slot. You cannot take it off, and a swap that would replace it is refused. With a cursed item in either hand you cannot equip a two-handed weapon, and a shield cannot replace a cursed two-handed weapon. Lift the curse first: see [shops](/wiki/en/items/shops/).

## Pack space

The backpack holds 50 items. Taking a drop needs one free space in the recipient's pack. Equipping a drop into an empty slot works even with a full pack if nothing comes off. Replacing both weapons with a two-handed drop needs two spaces. Equipping the same drop from your pack frees one of those spaces. Gear that a companion or NPC teammate swaps out goes to your pack, so the free spaces must be in yours. A purchase that does not fit is refused before you pay, a trade package is accepted or cancelled only when all of its items fit, and taking gear off a character moves only what fits, so the rest stays on.

With timed party loot, trying to take an item with a full pack passes it along. Unequip All stops when the pack fills.

At home, the equipment menu uses the same space and slot checks as the backpack. A cloak goes into its own slot. When you swap gear from a pack, a party drop or a companion menu, your current HP and mana stay the same unless the new outfit lowers a maximum below what you have.

## Rings

A ring fits either finger. When you equip one from your backpack, choose the finger to compare and replace. A dropped ring is compared with an empty finger first, or the weaker ring if both fingers are occupied. Armor power appears separately from the stat total.

## Reading bonuses

All Stats includes Constitution and Intelligence. Titan's Resolve raises maximum HP by 5% once, even if you wear several pieces with that effect. The comparison shows how much maximum HP you gain or lose from Titan's Resolve alone at your current stats. For example, adding the first piece at 487 maximum HP gives 24 more. Adding a second piece gives no further increase.

## Restrictions

Level, class, strength and armor weight limits still apply to each slot. Prestige classes ignore the class and armor weight limits. Browse the [weapon list](/wiki/en/items/weapons/), [armor and accessories](/wiki/en/items/armor/) and the full [equipment catalog](/wiki/en/items/) by slot.
