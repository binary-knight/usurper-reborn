---
title: The Music Shop
path: /wiki/en/world/music-shop/
checked: 1.3.26
sources: Scripts/Locations/MusicShopLocation.cs, Scripts/Data/EquipmentData.cs, Scripts/Core/GameConfig.cs, Scripts/Systems/CombatEngine.cs
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | none
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | none
history: 1.3.19 | none
history: 1.3.18 | An instrument that cannot be equipped goes in your bag and costs nothing if the bag is full, a group follower's song counts down once per dungeon fight and Fortune's Tune pays on the follower's own share, and Cadence can be asked about one tune.
history: 1.3.17 | none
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
history: 1.3.6 | none
history: 1.3.5 | none
history: 1.3.4 | none
history: 1.3.3 | none
history: 1.3.2 | A bought instrument is put on at the counter only for a Bard or a prestige class, not for a Mystic Shaman.
history: 1.3.0 | A companion of the shop who left you over resentment is away from the shop until forgiveness in the Temple's Faith room brings the companion back.
history: 1.2.5 | Instrument names and the Electron menu labels are shown in the player's language, and long purchase messages wrap at 79 columns.
---
The Music Shop specializes in instruments, performances and songs rather than general weapons. Instruments are equipment with their own weapon type and restrictions.

## Instruments

Browse the shop, compare the level and purchase requirements, and check whether the intended user can equip the instrument. The shop does not simply hide every low-level instrument from a high-level shopper.

The shop tries to equip a new instrument for Bards and prestige classes. If you cannot equip it, for example because a cursed weapon is stuck in your main hand, the instrument goes in your bag. If it needs bag space and your bag is full, you keep your gold.

For a Bard, an instrument can be relevant to the actions you use. It is not interchangeable with a sword merely because both occupy a weapon slot.

## Music Shop songs: prices and effects

Hiring a performance (P) is a service, not buying an instrument. A performance gives you a song buff for your next {{balance:SongBuffDuration}} fights, and a new song replaces the one you have. A Bard pays 25 percent less. Prices, with no tax added:

- **War March:** 200 + level x 10 gold. +{{percent:SongWarMarchBonus}} percent attack damage.
- **Lullaby of Iron:** 200 + level x 10 gold. +{{percent:SongIronLullabyBonus}} percent defense.
- **Fortune's Tune:** 300 + level x 15 gold. +{{percent:SongFortuneBonus}} percent gold from kills.
- **Battle Hymn:** 400 + level x 20 gold. +{{percent:SongBattleHymnBonus}} percent attack and +{{percent:SongBattleHymnBonus}} percent defense.

At level 20 War March costs 400 gold, or 300 for a Bard.

Joining a dungeon fight as a follower uses one fight of your song, including a fight you retreat from. A party member waiting outside keeps the bonus. Fortune's Tune adds gold to the pool when the leader has it. Otherwise, a follower with the song gets the bonus on their own share. The two bonuses do not stack.

When Cadence performs The Hymn of the Sleeping Earth as a Battle Hymn, press M after the song to ask who taught her the tune. Enter returns to the shop. The question costs nothing and leaves the song bonus unchanged.

## Lore songs and companions

Lore songs (L) become available when you defeat, save or ally with an Old God. A meeting alone appears in Progress, but the song still needs an ending. Hearing a song for the first time contributes to Awakening. Companion-related shop options depend on story state. A companion who left you over resentment is away from the shop, and the shop then says that forgiveness in the Temple's Faith room can bring the companion back.

See [companions](/wiki/en/combat/companions/) and [shops](/wiki/en/items/shops/) for the broader distinctions.
