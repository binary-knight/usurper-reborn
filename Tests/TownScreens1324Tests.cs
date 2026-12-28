using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24, what town screens say: an ally ready for the next level, the audience's tax row, a building with its gold
/// together, a gang member in prison, a fallen ally under Potions, a member's sheet after new gear, the second flirt.
/// Each runs the screen the menu key opens.
/// </summary>
[Collection("SharedGameSingletons")]
public class TownScreens1324Tests : IDisposable
{
    private const BindingFlags F = TownRig1324.F;
    private readonly TownRig1324 _town = new();
    private readonly Character _hero = TownRig1324.Hero();

    public void Dispose() => _town.Dispose();

    private static string[] Rows(string shown) => shown.Split('\n').Select(r => r.TrimEnd()).ToArray();

    // ---------- Level Master, Help Team Member ----------

    private async Task<string> Help(params string[] answers)
    {
        var master = new LevelMasterLocation();
        typeof(LevelMasterLocation).GetField("currentMaster", F)!.SetValue(master,
            typeof(LevelMasterLocation).GetField("NeutralMaster", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null));
        return await TownRig1324.Show(master, _hero, "HelpTeamMember", null, answers);
    }

    private static long Next(int level) => GameConfig.GetExperienceForLevel(level + 1);

    [Theory] [InlineData("en")] [InlineData("hu")] [InlineData("fr")] [InlineData("es")] [InlineData("it")] [InlineData("zh")]
    public async Task AnAllyWithEnoughExperience_IsReady_AndNeverNeedsLessThanNothing(string language)
    {
        GameConfig.Language = language;
        _hero.Team = "Owls";
        TownRig1324.Townsperson("Ready", "Owls").Experience = Next(14) + 448;
        TownRig1324.Townsperson("Short", "Owls").Experience = Next(14) - 1234;

        string ready = await Help("1", "0");
        ready.Should().NotContain("-448");
        ready.Should().Contain(Loc.Get("level_master.help_ally_entry", 1, "Ready", "", 14, "0"));
        ready.Should().Contain("Ready:" + Loc.Get("level_master.bbs_ready"));
        ready.Should().NotContain(Loc.Get("level_master.help_needs_xp", "Ready", "0", 15));
        Rows(ready).Where(r => r.Contains("Ready")).Should().HaveCount(2).And.OnlyContain(r => TextWidth.Width(r) <= 79);   // the box above is 80 wide, as before

        string wanting = await Help("2", "0");
        wanting.Should().Contain(Loc.Get("level_master.help_ally_entry", 2, "Short", "", 14, $"{1234:N0}"));
        wanting.Should().Contain(Loc.Get("level_master.help_needs_xp", "Short", $"{1234:N0}", 15));
        wanting.Should().NotContain(Loc.Get("level_master.bbs_ready"));
    }

    // ---------- Castle, Audience ----------

    [Theory] [InlineData("en")] [InlineData("hu")] [InlineData("fr")] [InlineData("es")] [InlineData("it")] [InlineData("zh")]
    public async Task TheAudience_SaysWhatTaxReliefDoes_Once(string language)
    {
        GameConfig.Language = language;
        CastleLocation.SetKing(King.CreateNewKing("Old Aldous", CharacterAI.Computer, CharacterSex.Male));
        var castle = new CastleLocation();
        typeof(CastleLocation).GetField("currentKing", F | BindingFlags.Static)?.SetValue(castle, CastleLocation.GetCurrentKing());
        var rows = Rows(await TownRig1324.Show(castle, _hero, "SeekAudience", null, "R"));
        rows.Should().Contain($" [T] {Loc.Get("castle.tax_relief")}");
        rows.Should().Contain($" [B] {Loc.Get("castle.request_blessing")}{Loc.Get("castle.req_temp_stat_boost")}", "the other rows keep their word of what they do");
        rows.Should().Contain($" [R] {Loc.Get("castle.return_castle")}", "the next row stands on a line of its own");
    }

    // ---------- Outskirts, the list of buildings ----------

    [Fact]
    public async Task ABuildingWithGoldInIt_IsInProgress_OnTheListToo()
    {
        SettlementSystem.Instance.State = new SettlementState();
        var state = SettlementSystem.Instance.State;
        state.ActiveBuilding = SettlementBuilding.Tavern;
        state.Buildings[SettlementBuilding.Tavern].ResourcePool = 5175;
        string none = Loc.Get("settlement.tier.None"), going = Loc.Get("settlement.in_progress");
        async Task<string[]> List() => Rows(await TownRig1324.Show(new SettlementLocation(), _hero, "ShowBuildingDetails", null));
        string Name(SettlementBuilding b) => SettlementSystem.GetBuildingDisplayName(b);

        (await List()).Should().Contain($"  {Name(SettlementBuilding.Tavern)} -- {going}")
            .And.Contain($"  {Name(SettlementBuilding.Palisade)} -- {none}", "nobody builds there");

        state.Buildings[SettlementBuilding.Tavern].ResourcePool = 0;
        (await List()).Should().Contain($"  {Name(SettlementBuilding.Tavern)} -- {none}", "chosen, and no gold yet");

        state.Buildings[SettlementBuilding.Tavern].Tier = BuildingTier.Foundation;
        state.Buildings[SettlementBuilding.Tavern].ResourcePool = 10;
        (await List()).Should().Contain($"  {Name(SettlementBuilding.Tavern)} -- {SettlementSystem.GetTierDisplayName(BuildingTier.Foundation)}");
    }

    // ---------- Team Corner, Your Team Status ----------

    [Theory] [InlineData("en")] [InlineData("hu")]
    public async Task AMemberInPrison_StandsInPrison_OnTheTeamsSheet(string language)
    {
        GameConfig.Language = language;
        _hero.Team = "Owls";
        var jailed = TownRig1324.Townsperson("Jailed", "Owls");
        var free = TownRig1324.Townsperson("Freeman", "Owls");
        NPCSpawnSystem.Instance.ImprisonNPC(jailed, 3);
        jailed.CurrentLocation = free.CurrentLocation = "Healer";   // where the last fight left them
        async Task<string> Row(string name) => Rows(await TownRig1324.Show(new TeamCornerLocation(), _hero, "ShowYourTeamStatus", null)).Single(r => r.StartsWith(name));
        (await Row("Jailed")).Should().Contain(Loc.Get("location.prison")).And.NotContain("Healer");
        (await Row("Freeman")).Should().Contain("Healer").And.NotContain(Loc.Get("location.prison"));
        TextWidth.Width(await Row("Jailed")).Should().BeLessThanOrEqualTo(79);
        NPCSpawnSystem.Instance.ReleaseNPC(jailed);
        (await Row("Jailed")).Should().NotContain(Loc.Get("location.prison"));
    }

    // ---------- Dungeon, Potions ----------

    [Theory] [InlineData("en", false)] [InlineData("hu", false)] [InlineData("en", true)]
    public async Task AFallenAlly_StandsUnderPotions_AndIsNotOfferedOne(string language, bool reader)
    {
        GameConfig.Language = language;
        GameConfig.ScreenReaderMode = reader;
        _hero.Healing = 5;
        var up = TownRig1324.Townsperson("Standing", "Owls");
        var down = TownRig1324.Townsperson("Fallen", "Owls");
        up.HP = 500;
        down.HP = 0;
        var dungeon = new DungeonLocation();
        ((List<Character>)typeof(DungeonLocation).GetField("teammates", F)!.GetValue(dungeon)!).AddRange(new Character[] { up, down });

        string shown = await TownRig1324.Show(dungeon, _hero, "UsePotions", null, "T", "0", "Q");
        var fallen = Rows(shown).Where(r => r.Contains("Fallen")).ToList();
        fallen.Should().NotBeEmpty().And.OnlyContain(r => r.Contains("0/900") && r.EndsWith(Loc.Get("team.member_dead_tag")), "on the list of the party and nowhere else");
        fallen.Should().OnlyContain(r => TextWidth.Width(r) <= 79);
        Rows(shown).Should().Contain(r => r.Contains("Standing") && r.Contains("500/900") && !r.Contains(Loc.Get("team.member_dead_tag")));

        up.HP = 0;   // nobody left standing: the list still names them
        Rows(await TownRig1324.Show(dungeon, _hero, "UsePotions", null, "Q")).Count(r => r.EndsWith(Loc.Get("team.member_dead_tag"))).Should().Be(2);
    }

    // ---------- Team Corner, Equip Member ----------

    [Fact]
    public async Task TheMembersSheet_ShowsTheNewMaximum_AfterTwoPiecesOfASet()
    {
        _hero.Team = "Owls";
        var npc = TownRig1324.Townsperson("Wearer", "Owls");
        npc.BaseConstitution = 40;   // never worked out since the arrival: the stored maximum is the bare one
        foreach (var (name, type) in new[] { ("Leather Cap", ObjType.Head), ("Leather Boots", ObjType.Feet) })
            _hero.Inventory.Add(new Item { Name = name, Family = name, Type = type, Armor = 1, Value = 10, IsIdentified = true });
        BaseLocation.GearSaveHookForTests = _ => Task.CompletedTask;
        string shown;
        try { shown = await TownRig1324.Show(new TeamCornerLocation(), _hero, "ManageCharacterEquipment", new object?[] { npc }, "E", "3", "1", "8", "1", "Q", "Q"); }
        finally { BaseLocation.GearSaveHookForTests = null; }
        npc.GetEquipment(EquipmentSlot.Head).Should().NotBeNull();
        npc.GetEquipment(EquipmentSlot.Feet).Should().NotBeNull();
        long expected = 900 + StatEffectsSystem.GetConstitutionHPBonus(40, npc.Level) + 10;
        npc.MaxHP.Should().Be(expected);
        Rows(shown).Should().Contain(Loc.Get("team.examine_hp", 900, expected, 0, 0));
    }

    // ---------- talk: the flirt after one that fell flat ----------

    /// <summary>The lines offered as a flirt. The list of answers is built by the talk's own method; the talk around it is not walked.</summary>
    private HashSet<string> SecondFlirts(NPC npc, bool lastWentWell)
    {
        var talk = new VisualNovelDialogueSystem();
        typeof(VisualNovelDialogueSystem).GetField("player", F)!.SetValue(talk, _hero);
        typeof(VisualNovelDialogueSystem).GetField("flirtCountThisSession", F)!.SetValue(talk, 1);
        ((Dictionary<string, ConversationState>)typeof(VisualNovelDialogueSystem).GetField("npcConversationStates", F)!.GetValue(talk)!)
            [npc.ID] = new ConversationState { LastFlirtWasPositive = lastWentWell };
        return Enumerable.Range(0, 80).SelectMany(_ => (List<ConversationOption>)typeof(VisualNovelDialogueSystem)
                .GetMethod("BuildConversationOptions", F)!.Invoke(talk, new object[] { npc, 20, RomanceRelationType.None })!)
            .Where(o => o.Type == ConversationType.Flirt).Select(o => o.Text).ToHashSet();
    }

    [Fact]
    public void AnApology_IsNotOfferedAsAFlirt()
    {
        var npc = TownRig1324.Townsperson("Maelis");
        npc.Brain!.Personality.Orientation = SexualOrientation.Bisexual;   // the drawn one may not care for the hero
        SecondFlirts(npc, lastWentWell: false).Should().Equal(Loc.Get("dialogue.vn.flirt.careful_2"));
        SecondFlirts(npc, lastWentWell: true).Should().BeEquivalentTo(Enumerable.Range(1, 4).Select(i => Loc.Get($"dialogue.vn.flirt.bolder_{i}")));
    }
}
