using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class CursePreview1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo Fallback = typeof(CompanionSystem).GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
    private readonly object? previousCompanions = Fallback.GetValue(null);
    private readonly CompanionSystem companions = new();
    private readonly King? king = CastleLocation.GetCurrentKing();
    private readonly string language = GameConfig.Language;
    private readonly bool pacing = Pacing.Disabled;
    private readonly Character player = TeamCornerRig.Hero();

    public CursePreview1318Tests()
    {
        GameConfig.Language = "en";
        Pacing.Disabled = true;
        CastleLocation.SetKing(null!);
    }

    public void Dispose()
    {
        Fallback.SetValue(null, previousCompanions);
        CastleLocation.SetKing(king!);
        Pacing.Disabled = pacing;
        GameConfig.Language = language;
    }

    private Item Pack(ObjType type, int armor = 0)
    {
        var item = new Item { Type = type, Name = "Cursed Cap", Armor = armor, IsCursed = true, Cursed = true, Value = 500 };
        player.Inventory.Add(item);
        return item;
    }

    private string listing = "";

    // Capture the screen at the moment the terminal reads the answer, before any receipt.
    private async Task<string> Quote(string answer, int selection = 1)
    {
        var shop = new MagicShopLocation();
        using var output = new MemoryStream();
        var gold = player.Gold;
        string? quote = null;
        TerminalEmulator terminal = null!;
        terminal = new TerminalEmulator(new LineStream(new[] { selection.ToString(), answer }, i =>
        {
            terminal.StreamWriterInternal!.Flush();
            if (i == 0)
            {
                listing = Town1310Tests.Plain(terminal, output);
                output.SetLength(0);
            }
            else
            {
                Assert.Equal(gold, player.Gold);
                quote = Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
            }
        }), output);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(shop, terminal);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(shop, player);
        await (Task)typeof(MagicShopLocation).GetMethod("RemoveCurse", Private)!.Invoke(shop, new object[] { player })!;
        Assert.NotNull(quote);
        return quote;
    }

    private static void Preview(string quote, string label, int before, int after)
    {
        string line = Loc.Get("magic_shop.curse_preview", Loc.Get(label), before, after);
        Assert.Contains(line, quote.Split('\n'));
        Assert.True(UIHelper.VisibleLength(line) <= 79, line);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task DecliningAfterPreviewKeepsTheItemAndTheTaxedFee(string lang)
    {
        GameConfig.Language = lang;
        var ruler = King.CreateNewKing("Ruler", CharacterAI.Human, CharacterSex.Male);
        ruler.KingTaxPercent = 5;
        ruler.CityTaxPercent = 2;
        CastleLocation.SetKing(ruler);
        var armor = Pack(ObjType.Body, 92);
        armor.Strength = -2;
        armor.Wisdom = -1;
        var gold = player.Gold;
        var quote = await Quote("N");
        Preview(quote, "ui.armor_class", 92, 58);
        var prompt = Loc.Get("magic_shop.curse_confirm", ItemNames.Display(armor), $"{1391:N0}").Trim();
        Assert.Contains(prompt, Regex.Replace(quote, @"\s+", " "));
        Assert.Equal(gold, player.Gold);
        Assert.True(armor.IsCursed && armor.Cursed);
        Assert.Equal((92, -2, -1, 500L), (armor.Armor, armor.Strength, armor.Wisdom, armor.Value));
    }

    [Theory]
    [InlineData(ObjType.Body)]
    [InlineData(ObjType.Head)]
    [InlineData(ObjType.Arms)]
    [InlineData(ObjType.Hands)]
    [InlineData(ObjType.Legs)]
    [InlineData(ObjType.Feet)]
    [InlineData(ObjType.Waist)]
    [InlineData(ObjType.Face)]
    [InlineData(ObjType.Abody)]
    [InlineData(ObjType.Shield)]
    public async Task BackpackArmorChargesOnceAndAppliesTheQuotedCut(ObjType type)
    {
        var item = Pack(type, 30);
        if (type == ObjType.Shield) item.ShieldBonus = 8;
        var quote = await Quote("Y");
        Preview(quote, "ui.armor_class", 30, 19);
        if (type == ObjType.Shield)
        {
            Preview(quote, "magic_shop.shield_bonus", 8, 8);
            Assert.Equal(8, item.ShieldBonus);
        }
        Assert.Equal(19, item.Armor);
        Assert.False(item.IsCursed || item.Cursed);
        Assert.Equal(9000, player.Gold);
    }

    [Fact]
    public async Task BackpackWeaponShowsLossEvenWhenPowerDropsToZero()
    {
        var item = Pack(ObjType.Weapon);
        item.Attack = 1;
        Preview(await Quote("Y"), "ui.weapon_power", 1, 0);
        Assert.Equal(0, item.Attack);
    }

    [Theory]
    [InlineData(ObjType.Neck)]
    [InlineData(ObjType.Fingers)]
    public async Task BackpackAccessoryRestoresStrengthBeforeApplyingTheAccessoryCut(ObjType type)
    {
        var item = Pack(type, 10);
        item.Strength = 11;
        item.HP = 50;
        var quote = await Quote("Y");
        Preview(quote, "ui.stat_strength", 11, 8);
        Preview(quote, "ui.max_hp", 50, 30);
        Assert.Equal((8, 30, 10), (item.Strength, item.HP, item.Armor));
    }

    [Theory]
    [InlineData("player")]
    [InlineData("companion")]
    [InlineData("npc")]
    public async Task SelectedWornGearShowsEveryPowerBeforeTheFee(string owner)
    {
        var other = Pack(ObjType.Body, 30);
        var worn = new Equipment { Name = "Cursed Shield", Slot = EquipmentSlot.OffHand, IsCursed = true,
            WeaponPower = 125, ArmorClass = 92, ShieldBonus = 9, Value = 500 };
        var id = EquipmentDatabase.RegisterDynamic(worn);
        var npc = TeamCornerRig.Npc("test-npc", "Guard", "Preview");
        if (owner == "npc")
        {
            player.Team = npc.Team;
            npc.EquippedItems[worn.Slot] = id;
            NPCSpawnSystem.Instance.ActiveNPCs.Add(npc);
        }
        else if (owner == "companion")
        {
            var companion = companions.GetCompanion(CompanionId.Aldric)!;
            companion.IsRecruited = true;
            Assert.True(companions.ActivateCompanion(companion.Id));
            companion.EquippedItems[worn.Slot] = id;
        }
        else player.EquippedItems[worn.Slot] = id;

        try
        {
            var quote = await Quote("N", 2);
            Preview(quote, "ui.weapon_power", 125, 80);
            Preview(quote, "ui.armor_class", 92, 58);
            Preview(quote, "magic_shop.shield_bonus", 9, 5);
            Assert.Equal(10000, player.Gold);
            Assert.True(worn.IsCursed);
            Assert.Equal((125, 92, 9), (worn.WeaponPower, worn.ArmorClass, worn.ShieldBonus));
            await Quote("Y", 2);
            Assert.False(worn.IsCursed);
            Assert.Equal((80, 58, 5), (worn.WeaponPower, worn.ArmorClass, worn.ShieldBonus));
            Assert.Equal(9000, player.Gold);
            Assert.True(other.IsCursed);
        }
        finally
        {
            if (owner == "npc") NPCSpawnSystem.Instance.ActiveNPCs.Remove(npc);
        }
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("hu", true)]
    [InlineData("zh", true)]
    public async Task Penalties1321_BackpackListsOnlyNegativeEffectsTheShopRemoves(string lang, bool mixed)
    {
        GameConfig.Language = lang;
        var armor = Pack(ObjType.Body, 92);
        int con = (int)LootGenerator.SpecialEffect.Constitution;
        armor.LootEffects.Add((con, -2));
        armor.LootEffects.Add((con, 9));
        var expected = new List<string>();
        if (mixed)
        {
            armor.Strength = -2;
            armor.Wisdom = -1;
            armor.MagicProperties.MagicResistance = -8;
            armor.Defence = -3;
            armor.LootEffects.Add(((int)LootGenerator.SpecialEffect.Intelligence, -4));
            armor.LootEffects.Add(((int)LootGenerator.SpecialEffect.AllStats, -1));
            expected.AddRange(new[] { Loc.Get("ui.stat_str") + "-2", Loc.Get("ui.stat_wis") + "-1", Loc.Get("ui.stat_mr") + "-8" });
        }
        expected.Add(Loc.Get("ui.stat_con") + "-2");
        if (mixed)
        {
            expected.Add(Loc.Get("ui.stat_int") + "-4");
            expected.Add(Loc.Get("item.effect.all_stats.name") + "-1");
        }

        var before = armor.LootEffects.ToArray();
        await Quote("N");
        Assert.Contains(Loc.Get("magic_shop.curse_effect", string.Join(", ", expected)), Regex.Replace(listing, @"\s+", " "));
        Assert.DoesNotContain(Loc.Get("ui.stat_def") + "-3", listing);
        Assert.All(listing.Split('\n'), row => Assert.True(UIHelper.VisibleLength(row) <= 79, row));
        Assert.Equal(10000, player.Gold);
        Assert.True(armor.IsCursed);
        Assert.Equal(before, armor.LootEffects);
        await Quote("Y");
        Assert.Equal((con, 9), Assert.Single(armor.LootEffects));
        Assert.Equal(mixed ? 4 : 0, armor.MagicProperties.MagicResistance);
        Assert.Equal(mixed ? -3 : 0, armor.Defence);
        Assert.Equal(mixed ? 8400 : 9000, player.Gold);
    }

    [Fact]
    public async Task Penalties1321_WornArmorListsHPAndResistanceButNotUnaffectedStats()
    {
        using var gear = new GearScope1321();
        var worn = new Equipment { Name = "Cursed Cap", Slot = EquipmentSlot.Head, IsCursed = true,
            MaxHPBonus = -10, MagicResistance = -6, ConstitutionBonus = -2, DefenceBonus = -1 };
        player.EquippedItems[worn.Slot] = EquipmentDatabase.RegisterDynamic(worn);
        await Quote("Y");
        Assert.Contains(Loc.Get("magic_shop.curse_effect", "HP-10, MR-6"), listing);
        Assert.DoesNotContain("Con-2", listing);
        Assert.DoesNotContain("Def-1", listing);
        Assert.Equal((0, 3, -2, -1), (worn.MaxHPBonus, worn.MagicResistance, worn.ConstitutionBonus, worn.DefenceBonus));
    }

    [Fact]
    public async Task WornAccessoryShowsItsOwnBonuses()
    {
        var ring = new Equipment { Name = "Cursed Ring", Slot = EquipmentSlot.RFinger,
            StrengthBonus = -2, MaxHPBonus = 50, IsCursed = true };
        player.EquippedItems[ring.Slot] = EquipmentDatabase.RegisterDynamic(ring);
        var quote = await Quote("Y");
        Preview(quote, "ui.stat_strength", -2, 0);
        Preview(quote, "ui.max_hp", 50, 60);
        Assert.Equal((0, 60), (ring.StrengthBonus, ring.MaxHPBonus));
    }
}
