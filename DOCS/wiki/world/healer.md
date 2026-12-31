---
title: The Healer
path: /wiki/en/world/healer/
checked: 1.3.26
sources: Scripts/Locations/HealerLocation.cs, Scripts/Systems/FactionSystem.cs, Scripts/Systems/MentalSystem.cs, Scripts/Core/GameConfig.cs, Scripts/Core/Character.cs, Scripts/Systems/CityControlSystem.cs, Scripts/Locations/MainStreetDistricts.cs, Scripts/Locations/MainStreetClassic.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | Healing to full at the Healer also stops bleeding.
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | For potions and antidotes the Healer works out how many you can afford from the exact taxed total and shows that total for you to accept when it differs from the price times the quantity.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | Members of the Faith pay 15 to 35 percent less on every Healer price, and the Healer screen no longer shows alignment or world event price lines it never applied.
history: 1.3.10 | While Blessed Rain falls, healing HP at the Healer (H and F) is free with no tax, and the menu rows no longer run into each other in any language.
history: 1.3.9 | Main Street opens in the classic layout by default, with the districts layout a choice in Settings.
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | none
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.3 | none
history: 1.3.2 | none
history: 1.2.5 | The Healer's Electron menu labels and the names of cursed items shown for curse removal are in the player's language.
---
The Healer treats more than missing HP. Decide whether you need wound treatment, supplies, a cure, addiction rehab or Mental therapy. From Main Street press 1 for the Healer. With the district layout, open the Guild Row district with G, then press H.

## Healer cost for HP

The Healer restores HP for 2 gold per HP before tax. H heals the amount you choose; F heals you to full and also stops bleeding. While the Blessed Rain world event lasts, both are free, with no tax.

## Healer tax

Every Healer price has the king's tax and the city tax added, but the two together are capped at 15 percent however high the ruler sets them. With no ruler there is no tax. The Healer's prices do not change with your alignment or difficulty. Members of The Faith pay 15 to 35 percent less by rank on every Healer price, before tax, and the menu shows what they pay: a member's HP rate is 1.7 gold per HP at rank 0 and 1.3 at rank 8. The total rounds half up, so a small amount can differ slightly from the rate x HP: 1 HP at 1.65 costs 2 gold. Nobody else's price changes, and what Blessed Rain makes free stays free.

## Potions and antidotes

- B, healing potions: 100 + level squared / 2 gold each, 300 at level 20. You can carry 20 + (level - 1).
- M, mana potions: 150 + level squared / 2 gold each, 350 at level 20, restoring 30 + level x 5 mana. You can carry 20 + (level - 1).
- N, antidotes: 75 gold each. You can carry 5 + level / 10, rounded down.

All before tax. The Healer rounds taxes on the whole order. If that total differs from the quoted price times the quantity, you see the exact cost and can decline before paying. See [potions, herbs and supplies](/wiki/en/items/consumables/).

## Cure cost

A cure costs its base price times (1 + level to the power 0.6), before tax. At level 20 the factor is about 7.03, at level 50 about 11.46 and at level 100 about 16.85.

- P, poison: base 200, so 1,406 gold at level 20.
- C, diseases: Lover's Bane 1,000, blindness 1,500, plague 2,000, smallpox 2,500, measles 3,000, leprosy 3,500. You can cure one or all.
- D, a cursed item you wear: base 500. The Healer destroys the item; the [Magic Shop](/wiki/en/items/shops/) removes a curse and keeps the item.

## Talk Therapy

Therapy leaves your grief stage alone. If you told the Stranger you wanted to keep your memories, your next session with Jadu can reflect that choice.

Therapy restores Mental and clears Broken. The bill depends on missing Mental, your level and the Healer's tax. A Broken character has a minimum bill even if ordinary recovery has already raised Mental.

Check the quote and carried gold before confirming. Therapy can lift Mental above the addiction cap, but that surplus does not permanently remove the cap.

## Addiction Rehab

Rehab (A) costs {{balance:RehabBaseCost}} gold plus {{balance:RehabPerAddictionCost}} per point of addiction, before tax. It is offered to addicted characters. It clears addiction, cancels a pending drug crash, resets tolerance and also clears Broken. If you are not addicted, Talk Therapy is the usual Broken cure.

## Willow Draught

Willow Draught (W) is a separate supply for the dungeon. It restores {{balance:MentalWillowDraughtGain}} Mental up to your cap, not HP. It costs as much as {{balance:MentalWillowPotionMultiplier}} healing potions at your level, plus tax: 600 gold at level 20 before tax. You can carry {{balance:MaxWillowDraughts}}.

For the full recovery rules, see [Mental](/wiki/en/characters/mental/).
