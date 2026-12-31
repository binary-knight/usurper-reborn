---
title: Armor and accessories
path: /wiki/en/items/armor/
checked: 1.3.25
sources: Scripts/Data/EquipmentData.cs, Scripts/Core/Items.cs, Scripts/Systems/GearSetSystem.cs, Scripts/Core/Character.cs, Scripts/Locations/BaseLocation.cs, Scripts/Systems/InventorySystem.cs
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | Swap previews show magic resistance, set changes and the final maximum HP and mana, shields show Shield Bonus and Ability Rating, and armor weight comes from the base piece.
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | A cursed piece you wear stays in place when a swap would replace it, and a swap is refused when your pack lacks room for what comes off.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.11 | none
history: 1.3.10 | none
history: 1.3.9 | none
history: 1.3.8 | none
history: 1.3.7 | The maximum HP from Titan's Resolve shows as soon as the item is put on or taken off, and a loot item keeps its effect line after it has been worn.
history: 1.3.6 | none
history: 1.3.5 | A shield keeps the armor class an enchant gave it when it goes through the backpack, and the Max HP and Max Mana loot effects add to your maximum when worn.
history: 1.3.4 | none
history: 1.3.3 | none
history: 1.3.2 | A Mystic Shaman follows its own armor weight limit.
history: 1.2.5 | Armor names show in your language, and shop and equipment rows mark armor weight as [Lgt], [Med] or [Hvy].
---
Armor class, defense bonuses, resistances and block effects are different fields. More expensive equipment can trade one kind of protection for another. Your class's armor rules still apply.

Use the [full equipment catalog](/wiki/en/items/) to compare slots and open an item for every nonzero stat and restriction.

## Evaluate the whole item

Check both bonus lists before a swap. Magic resistance (MR) is a rating, separate from the attribute total. Losing 20 MR can matter even when the new item has more armor.

A shield's Armor and Shield Bonus both count toward Armor Power. For example, 9 Armor and 22 Shield Bonus contribute 31. Replacing a shield that contributed 3 gains 28 Armor Power before any set change.

A higher Ability Rating makes Shield Bash and Holy Shield Slam hit harder. It also strengthens some defensive skills. The ordinary shield block check uses a fixed 20 percent roll.

A shield can support a shield-required ability. An accessory can add attributes or resource capacity without being body armor. A cursed item can have consequences that a single armor number does not reveal; the [loot guide](/wiki/en/items/) lists what a curse does.

Server-generated stock can differ from the fixed reference. Read the shop inspection before buying, and check Status after equipping.

The base piece determines armor weight. Titan's Cloth Leggings and Cloth Leggings of the Colossus are both light. Titan's Legplates and Titan's Greathelm are heavy.

## Gear sets

A swap preview lists set pieces and bonuses gained or lost. Check the final maximum HP and mana as well as the separate Titan's Resolve line. Losing Constitution can reduce maximum HP even when the new item adds armor. Lowering a maximum can bring the current pool down to that limit. Raising it again leaves the current pool where it is.

Item Armor Power is the total from worn equipment, including shield bonuses. Effective Armor Power also counts set bonuses and other character bonuses. The dungeon uses the effective value when choosing a guard.

There are 8 gear sets: Leather, Chain, Silk, Shadow, Steel, Reinforced, Forged and Mithril. Wearing pieces of one set gives bonuses at 2, 4 and 6 pieces (Silk at 2, 4 and 5), and every tier you reach adds up. A piece belongs to a set by its base name, so a shop piece and a dungeon drop of the same name both count, whatever their rarity or enchants.

{{table:gear-sets}}

## How set pieces are counted

Pieces are counted by the slot they fill, so two rings of one set count as 2. A Constitution bonus also raises maximum HP through Constitution, on top of any Max HP the set gives. NPCs, companions and PvP opponents get the same set bonuses. The `/gear` command (or `/eq`) lists each set you wear, with its pieces and which tiers are active, and an item's own screen names its set.
