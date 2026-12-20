using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class Narrative1318Tests
{
    [Theory]
    [InlineData("en", true)]
    [InlineData("hu", true)]
    [InlineData("en", false)]
    [InlineData("hu", false)]
    public async Task Inn1321_SavedCauseStandsAloneInTheInnAndDungeon(string language, bool saved)
    {
        var data = companions.Serialize();
        data.CompanionStates.Single(c => c.Id == CompanionId.Vex).IsRecruited = true;
        var fallen = data.CompanionStates.Single(c => c.Id == CompanionId.Aldric);
        fallen.IsRecruited = fallen.IsDead = true;
        var cause = saved ? DeathType.Sacrifice : DeathType.Combat;
        fallen.DeathType = cause;
        string stored = Loc.GetIn("en", saved ? "companion.death_sacrifice" : "companion.death_slain", saved ? "Shield" : "Goblin");
        data.FallenCompanions.Add(new CompanionDeath
        {
            CompanionId = fallen.Id, Type = cause, Circumstance = stored
        });
        companions.Deserialize(data);
        GameConfig.Language = language;
        string expected = CompanionSystem.CircumstanceLabel(stored);
        if (language == "en")
            Assert.Equal(saved ? "Died protecting Shield from a killing blow" : "Slain by Goblin in combat", expected);

        string inn = await Visit(_ => new InnLocation(), "ManageParty", new[] { "0" });
        Assert.Single(inn.Split('\n'), row => row.Trim() == expected);
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(Array.Empty<string>()), output);
        var dungeon = new DungeonLocation();
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, terminal);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(dungeon, player);
        typeof(DungeonLocation).GetMethod("ShowCompanionStatus", Private)!.Invoke(dungeon, null);
        Assert.Contains("Aldric - " + expected, Flat(Town1310Tests.Plain(terminal, output)));
        Assert.Equal(stored, Assert.Single(companions.Serialize().FallenCompanions).Circumstance);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Inn1321_DetailsShowCurrentAndMaximumWithoutHealing(bool hurt, bool raiseMaximum)
    {
        using var gear = new GearScope1321();
        var vex = companions.GetCompanion(CompanionId.Vex)!;
        vex.Level = 30;
        vex.IsRecruited = true;
        int before = companions.GetCompanionHP(vex.Id);
        if (hurt) Assert.False(companions.DamageCompanion(vex.Id, 15, out _));
        int current = before - (hurt ? 15 : 0);
        if (raiseMaximum)
            vex.EquippedItems[EquipmentSlot.Body] = EquipmentDatabase.RegisterDynamic(new Equipment
            {
                Name = "Health Vest", Slot = EquipmentSlot.Body, MaxHPBonus = 49
            });
        int max = companions.GetCompanionMaxHP(vex);
        Assert.Equal(before + (raiseMaximum ? 49 : 0), max);
        string detail = await Visit(_ => new InnLocation(), "TalkToRecruitedCompanion", new[] { "0" }, vex);
        string roster = await Visit(_ => new InnLocation(), "ManageParty", new[] { "0" });
        string health = $"HP: {current}/{max}";
        Assert.Contains(health, detail);
        Assert.Contains(health, roster);
        Assert.Equal(current, companions.GetCompanionHP(vex.Id));
    }
}
