using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public sealed partial class AppliedReceipts1318Tests
{
    private sealed class Friendly1321 : Random
    {
        public override int Next(int maxValue) => 0;
    }

    private async Task<EncounterResult> Street1321(string method, string action)
    {
        Screen(action, "");
        var street = new StreetEncounterSystem();
        typeof(StreetEncounterSystem).GetField("_random", F)!.SetValue(street, new Friendly1321());
        var result = new EncounterResult();
        await (Task)typeof(StreetEncounterSystem).GetMethod(method, F)!
            .Invoke(street, new object[] { hero, result, terminal })!;
        return result;
    }

    [Theory]
    [InlineData(29, 1)]
    [InlineData(30, 0)]
    [InlineData(47, 0)]
    public async Task Drink1321_GearDoesNotHideARealGainOrCreateAnExtraOne(int before, int gain)
    {
        using var gear = new GearScope1321();
        hero.BaseCharisma = before;
        var charm = new Equipment { Name = "Silver Charm", Slot = EquipmentSlot.Neck, CharismaBonus = 28, MinLevel = 1 };
        EquipmentDatabase.RegisterDynamic(charm);
        Assert.True(hero.EquipItem(charm, EquipmentSlot.Neck, out _));
        hero.RecalculateStats();
        Assert.Equal(before + 28, hero.Charisma);
        var result = await Street1321("ProcessRomanticEncounter", "Y");
        Assert.Equal(Loc.Get("street_encounter.romance.msg_connection"), result.Message);
        Assert.Equal(before + gain, hero.BaseCharisma);
        Assert.Equal(before + 28 + gain, hero.Charisma);
        Assert.Equal(gain == 1, Text().Contains("+1 Charisma"));
        Assert.Equal(gain == 0, Text().Contains(Loc.Get("street_encounter.romance.lamps").Trim()));
    }
}
