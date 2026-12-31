---
title: Temple rooms
path: /wiki/en/world/temple/
checked: 1.3.26
sources: Scripts/Locations/TempleLocation.cs, Scripts/Systems/GodSystem.cs, Scripts/Systems/AlignmentSystem.cs, Scripts/Systems/FactionSystem.cs, Scripts/Systems/FaithSystem.cs, Scripts/Systems/DivineBlessingSystem.cs, Scripts/Systems/GodDeedSystem.cs, Scripts/Core/GameConfig.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | Aurelion is fought alone in the Deep Temple, and Defend clears his Doom.
history: 1.3.19 | none
history: 1.3.18 | The Temple shows how many good and evil deeds you have left today.
history: 1.3.17 | none
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | none
history: 1.3.10 | On a Holy Day the Cloister meditation and an act of atonement are free.
history: 1.3.9 | none
history: 1.3.8 | none
history: 1.3.7 | none
history: 1.3.6 | none
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.3 | none
history: 1.3.2 | none
history: 1.3.0 | While a betrayal can be settled the Faith room lists B: forgive a betrayer, take revenge on the Stranger once if she escaped her fight, or make one act of atonement a day for a companion who left you, at 100 gold per level and at least 100.
history: 1.2.5 | From level 10, while the Seal of Creation is unfound, a priest points you to the first Seal in the Temple; Temple screens and player god notices are in each player's language.
history: 1.2.4 | The notice a player-god gets when you sacrifice gold at its altar now reaches its mailbox.
---
The Temple is organized into rooms. Legacy shortcuts can point you to the new location for an action.

## Nave and Undercroft

The Nave holds the altars and worship, prayer, offerings and the Altars screen. The Undercroft serves the dark gods and holds desecration. Evil characters can enter the Temple, though priests can refuse inappropriate offerings to good gods. Choosing and switching gods is on [gods and faith](/wiki/en/gods/).

### How much Chivalry from a Temple sacrifice

A gold offering at an altar moves your alignment by the gold / 100, from 1 up to {{balance:MaxAlignmentGainPerTempleSacrifice}}. An offering to a god whose Darkness is above its Goodness (Umbrath, Mortis and Discordia) moves you toward Darkness and adds the same amount to your Shadows standing; any other god moves you toward Chivalry and adds it to your Faith standing. 3,000 gold to a good god gives 30 of each. Gold to your own god also buys [Favor](/wiki/en/gods/favor/#gold-offering-how-much-favor-for-gold) and, from 100 gold, a [sacrifice blessing](/wiki/en/gods/favor/#the-gold-sacrifice-blessing); gold to another god while you worship one records divine wrath.

### What does desecrating an altar do

Desecration in the Undercroft needs a dark deed left for the day, and you cannot desecrate your own god's altar or do it more than twice a day. It moves you 15 to 30 toward Darkness, gives level^1.5 x 20 experience and lowers that god's standing until the weekly reset. The first desecration of the day brings a curse 30 percent of the time, 10 to 29 + your level damage; the second always does, for three times the damage and the loss of 1 point of a random attribute among Strength, Dexterity, Constitution, Intelligence, Wisdom and Charisma. The dark gods count it as a deed; Terran counts it as a grave taboo.

## Faith and Old Stones

The Faith room holds the Faith faction's oath and cloister: you join the Faith there (see [factions](/wiki/en/world/castle/#factions-the-crown-the-shadows-and-the-faith)).

### What does the Inner Sanctum give

The Inner Sanctum is for members of the Faith: once a day, for {{balance:InnerSanctumCost}} gold, it raises one of nine attributes by 1 for good, chosen at random among Strength, Defense, Stamina, Agility, Charisma, Dexterity, Wisdom, Intelligence and Constitution. On a Holy Day (a world event) the meditation is free.

### Settling a betrayal

While a betrayal can be settled, the Faith room also lists B: forgive a betrayer, take revenge on the Stranger once if she escaped her fight, or, for a companion who left you, make one act of atonement a day for gold. An act of atonement costs 100 gold per character level, at least 100 (nothing on a Holy Day), and counts as a kindness toward that companion's forgiveness. A forgiven companion waits at the Inn with loyalty 50. How resentment builds is on [companions](/wiki/en/combat/companions/#resentment-and-leaving).

Old Stones holds prophecies and visions. These are story-facing spaces, not a second Favor currency.

## Memory and deeper rooms

Halls of Memory and other rooms appear when their prerequisites apply. Absence from the current menu can be intentional progression, not a missing installation file.

Confession belongs at the [Church](/wiki/en/world/church/#how-much-does-confession-cost), not the Temple. Read [Favor](/wiki/en/gods/favor/) before worshipping, switching or giving up equipment.

:::spoiler Late Temple boss access
The Deep Temple opens for the eligible late story fight. Follow the game's quest and readiness messages; a dungeon pointer is not the fight itself. Resolved story encounters are remembered rather than being offered as ordinary repeatable altar actions.

Face Aurelion alone. Party members, pets and the Barracks militia wait outside. You keep your militia fights and cannot spend Sylvana’s Miracle here. Every fourth round Aurelion begins a spell and marks you with Doom. Auto-combat pauses. Choose **[D] Defend** on the marked turn or the next to interrupt the spell and clear Doom. On your third turn you can still clear Doom, but the spell has hit you. Corruption still builds until you leave.
:::
