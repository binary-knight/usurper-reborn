using System;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.18: the Armor Shop's Electron and GMCP menu names each number key after the slot the shop opens on that
/// key (ArmorSlots[key - 1], as the terminal menu and the key handling use). Keys 1 and 2 were the other way round.
/// </summary>
[Collection("SharedGameSingletons")]
public class ArmorShopMenu1318Tests
{
    private static EquipmentSlot[] Slots() =>
        (EquipmentSlot[])typeof(ArmorShopLocation).GetField("ArmorSlots", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    private static string LabelOf(EquipmentSlot slot) => slot == EquipmentSlot.Body
        ? Loc.Get("armor_shop.electron_body")
        : Loc.Get("ui." + slot.ToString().ToLowerInvariant());

    [Fact]
    public void EveryNumberKey_IsLabelledWithTheSlotItOpens()
    {
        var prev = GameConfig.Language;
        try
        {
            GameConfig.Language = "en";
            var menu = ArmorShopLocation.ElectronMenu();
            var slots = Slots();
            slots[0].Should().Be(EquipmentSlot.Head, "the terminal menu and key 1 open Head");
            for (int k = 1; k <= slots.Length; k++)
            {
                var item = menu.Single(m => m.Key == k.ToString());
                item.Label.Should().Be(LabelOf(slots[k - 1]), $"key {k} opens {slots[k - 1]}");
                item.Icon.Should().Be("armor-" + slots[k - 1].ToString().ToLowerInvariant());
            }
            menu.Single(m => m.Key == "1").Label.Should().Be("Head");
            menu.Single(m => m.Key == "2").Label.Should().Be(Loc.Get("armor_shop.electron_body"));
        }
        finally { GameConfig.Language = prev; }
    }
}
