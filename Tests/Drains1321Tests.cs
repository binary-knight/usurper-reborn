using System.Reflection;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private Equipment DrainWeapons1321(int life, int mana, int coat)
    {
        lead.Context!.InitializeSystems();
        var blade = new Equipment { Name = "Knife", Slot = EquipmentSlot.MainHand,
            Handedness = WeaponHandedness.OneHanded, WeaponType = WeaponType.Sword, WeaponPower = 10 };
        var axe = new Equipment { Name = "Axe", Slot = EquipmentSlot.OffHand, LifeSteal = life, ManaSteal = mana,
            Handedness = WeaponHandedness.OneHanded, WeaponType = WeaponType.Axe, WeaponPower = 20 };
        follower.EquippedItems[blade.Slot] = EquipmentDatabase.RegisterDynamic(blade);
        follower.EquippedItems[axe.Slot] = EquipmentDatabase.RegisterDynamic(axe);
        if (coat > 0)
            follower.EquippedItems[EquipmentSlot.Body] = EquipmentDatabase.RegisterDynamic(
                new Equipment { Name = "Coat", Slot = EquipmentSlot.Body, ManaSteal = coat });
        Assert.True(follower.IsDualWielding);
        return axe;
    }

    private (string self, Func<string, string> observer) Strike1321(long hit, EquipmentSlot hand, string name)
    {
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream([]), output);
        var fight = new CombatEngine(terminal);
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(fight, follower);
        var target = result.Monsters[0];
        target.Name = name;
        target.HP = 0;
        using var language = Loc.RenderLanguage("hu");
        terminal.StartCapture();
        var record = Loc.BeginRecording();
        try
        {
            typeof(CombatEngine).GetMethod("ApplyPostHitEnchantments", Private)!
                .Invoke(fight, new object[] { follower, target, hit, result, false, hand, false });
        }
        finally { Loc.EndRecording(record); }
        Assert.Equal(0, target.HP);
        string captured = terminal.StopCapture()!;
        terminal.StreamWriterInternal!.Flush();
        return (Plain(output), lang => UIHelper.StripAnsi(CombatEngine.CapturedInLanguage(record, captured, lang, follower.DisplayName)));
    }

    [Theory]
    [InlineData(0, 0, "Orc")]
    [InlineData(40, 40, "Orc")]
    [InlineData(100, 70, "Orc")]
    [InlineData(100, 0, "Demon")]
    public void Life1321_ReceiptMatchesEffectiveRecovery(int missing, int restored, string name)
    {
        using var scope = new GearScope1321();
        DrainWeapons1321(10, 0, 0);
        follower.MaxHP = 1809;
        follower.HP = 1809 - missing;
        var (self, seen) = Strike1321(700, EquipmentSlot.OffHand, name);
        Assert.Equal(1809 - missing + restored, follower.HP);
        if (restored == 0) Assert.Empty(self.Trim());
        else Assert.Contains(Loc.GetIn("hu", "combat.lifedrinker", restored), self);
        foreach (string language in new[] { "en", "fr" })
        {
            if (restored == 0) Assert.Empty(seen(language).Trim());
            else Assert.Contains(Loc.GetIn(language, "combat.tm_lifedrinker", follower.DisplayName, restored), seen(language));
        }
    }

    [Theory]
    [InlineData(0, 0, true, 0, "Orc", 0)]
    [InlineData(500, 0, true, 0, "Orc", 0)]
    [InlineData(500, 40, true, 0, "Orc", 40)]
    [InlineData(500, 400, true, 0, "Orc", 284)]
    [InlineData(500, 400, true, 0, "Angel", 0)]
    [InlineData(500, 400, false, 0, "Orc", 0)]
    [InlineData(500, 400, false, 2, "Orc", 37)]
    [InlineData(500, 400, true, 2, "Orc", 321)]
    public void Siphon1321_BothHandsActorAndTwoReaders(int maximum, int missing, bool off, int coat, string name, int restored)
    {
        using var scope = new GearScope1321();
        DrainWeapons1321(0, 15, coat);
        follower.Class = maximum == 0 ? CharacterClass.Barbarian : CharacterClass.Cleric;
        follower.MaxMana = maximum;
        follower.Mana = maximum - missing;
        follower.CurrentCombatStamina = 9;
        long stamina = follower.CurrentCombatStamina;
        long leaderMana = result.Player.Mana, otherMana = result.Teammates[1].Mana;
        var hand = off ? EquipmentSlot.OffHand : EquipmentSlot.MainHand;
        var (self, seen) = Strike1321(1894, hand, name);
        Assert.Equal(maximum - missing + restored, follower.Mana);
        Assert.Equal(stamina, follower.CurrentCombatStamina);
        Assert.Equal(leaderMana, result.Player.Mana);
        Assert.Equal(otherMana, result.Teammates[1].Mana);
        if (restored == 0) Assert.Empty(self.Trim());
        else Assert.Contains(Loc.GetIn("hu", "combat.enchant_siphon", restored), self);
        foreach (string lang in new[] { "en", "fr" })
        {
            if (restored == 0) Assert.Empty(seen(lang).Trim());
            else Assert.Contains(Loc.GetIn(lang, "combat.tm_enchant_siphon", follower.DisplayName, restored), seen(lang));
            Assert.DoesNotContain(Loc.GetIn(lang, "combat.enchant_siphon", restored), seen(lang));
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void SiphonInventory1321_EquippedSlotAndDetail(string lang)
    {
        using var scope = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var item = DrainWeapons1321(15, 7, 2);
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream([]), output);
        var inv = new InventorySystem(terminal, follower);
        typeof(InventorySystem).GetMethod("DisplaySlot", Private)!
            .Invoke(inv, new object[] { "Off", EquipmentSlot.OffHand, "2" });
        typeof(InventorySystem).GetMethod("DisplayItemDetails", Private)!
            .Invoke(inv, new object[] { item, EquipmentSlot.OffHand });
        terminal.StreamWriterInternal!.Flush();
        string shown = Plain(output);
        Assert.Contains(Loc.Get("ui.stat_siphon") + ":7%", shown);
        Assert.Contains(Loc.Get("item.effect.mana_steal.name") + ": 7%", shown);
        Assert.Contains(Loc.Get("ui.life_steal") + ": 15%", shown);
        Assert.DoesNotContain("9%", shown);
        Assert.All(shown.Split('\n'), row => Assert.True(row.Length <= 79, row));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(40, 40)]
    [InlineData(138, 138)]
    [InlineData(500, 229)]
    public async Task HolyHeal1321_IndependentOfGift(int missing, int healed)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage("en");
        lead.Context!.InitializeSystems();
        var who = result.Player;
        who.Chivalry = 900;
        who.Darkness = 0;
        who.MaxHP = 2291;
        who.HP = who.MaxHP - missing;
        int before = who.Inventory.Count;
        var alignment = new AlignmentSystem();
        typeof(AlignmentSystem).GetField("_random", Private)!.SetValue(alignment, new ScriptRandom(0));
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream([]), output);
        Assert.True(await alignment.CheckAlignmentEvent(who, terminal));
        terminal.StreamWriterInternal!.Flush();
        string shown = Plain(output);
        Assert.Equal(2291 - missing + healed, who.HP);
        if (healed == 0) Assert.DoesNotContain("HP restored", shown);
        else Assert.Contains(Loc.Get("alignment.event_hp_restored", healed), shown);
        Assert.Equal(before + 1, who.Inventory.Count);
        Assert.Contains(Loc.Get("alignment.event_renown_gift", who.Inventory.Last().Name), shown);
    }
}
