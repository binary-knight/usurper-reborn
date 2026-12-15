using System.Reflection;
using System.Text;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class DungeonXP1318Tests : IDisposable
{
    private readonly bool pacing = Pacing.Disabled;
    private readonly string language = GameConfig.Language;
    private readonly Character? previous = GameEngine.Instance.CurrentPlayer;
    private readonly List<string> npcIds = GameEngine.Instance.DungeonPartyNPCIds;
    private readonly Character hero = TeamCornerRig.Hero(team: "Scouts");
    private readonly DungeonLocation dungeon = new();
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    public DungeonXP1318Tests()
    {
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        hero.TeamXPIsExplicit = true;
        hero.TeamXPPercent = [75, 25, 0, 0, 0];
        hero.AutoRedistributeXP = true;
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(dungeon, hero);
        // The dungeon has its own player. Leave the save target unset for scripted edits.
        GameEngine.Instance.CurrentPlayer = null;
    }

    public void Dispose()
    {
        Pacing.Disabled = pacing;
        GameConfig.Language = language;
        GameEngine.Instance.CurrentPlayer = previous;
        GameEngine.Instance.SetDungeonPartyNPCs(npcIds);
    }

    private static NPC Sage() => TeamCornerRig.Npc("xp_sage_1318", "Sage", "Scouts", level: 20);

    private async Task<string> Screen(string method, params string[] lines)
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(lines), output);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, term);
        object[]? args = method switch
        {
            "AddCompanionsToParty" or "ShowFloor5GuardianIntro" => [hero, term],
            "AddCompanionToParty" => [CompanionSystem.Instance.GetCompanion(CompanionId.Aldric)!],
            "RestoreNPCTeammates" => [term],
            _ => null,
        };
        await (Task)typeof(DungeonLocation).GetMethod(method, Private)!.Invoke(dungeon, args)!;
        term.StreamWriterInternal!.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
    }

    private Task<string> Prompt() => Screen("GetUserChoice", "B");

    [Fact]
    public async Task Restore_ActiveCompanionTakesFirstSlotAndSavedNpcShowsZeroBeforeChoice()
    {
        var sage = Sage();
        var live = NPCSpawnSystem.Instance.ActiveNPCs;
        live.Add(sage);
        try
        {
            GameEngine.Instance.CurrentPlayer = hero;
            GameEngine.Instance.SetDungeonPartyNPCs([sage.ID]);
            PartySurvival133Harness.FreshCompanion();
            await Screen("AddCompanionsToParty");
            await Screen("RestoreNPCTeammates");

            string prompt = await Prompt();
            prompt.Should().Contain("[0] You 75%").And.Contain("[1] Aldric 25%").And.Contain("[2] Sage 0%");
            (await Prompt()).Should().NotContain(Loc.Get("dungeon.xp_now"));
            dungeon.RemoveFallenCompanion(CompanionId.Aldric, default);
            (await Prompt()).Should().Contain("[1] Sage 25%").And.NotContain("Aldric");
            hero.TeamXPPercent.Should().Equal(75, 25, 0, 0, 0);
        }
        finally
        {
            live.Remove(sage);
            PartySurvival133Harness.RestoreSilence();
        }
    }

    [Fact]
    public async Task GuardianBeforeFirstPrompt_ShowsPayoutBeforeTheExistingPause()
    {
        dungeon.teammates.Add(Sage());
        var text = await Screen("ShowFloor5GuardianIntro", "");
        int preview = text.IndexOf("[1] Sage 25%", StringComparison.Ordinal);
        preview.Should().BeGreaterThanOrEqualTo(0);
        text.IndexOf(Loc.Get("ui.press_enter").Trim(), StringComparison.Ordinal).Should().BeGreaterThan(preview);
        (await Prompt()).Should().NotContain(Loc.Get("dungeon.xp_now"));
    }

    [Fact]
    public async Task ReactivateInDungeon_AppendsRatherThanReorderingUntilNextEntry()
    {
        PartySurvival133Harness.FreshCompanion();
        try
        {
            CompanionSystem.Instance.DeactivateCompanion(CompanionId.Aldric);
            dungeon.teammates.Add(Sage());
            (await Prompt()).Should().Contain("[1] Sage 25%");
            await Screen("AddCompanionToParty");
            (await Prompt()).Should().Contain("[1] Sage 25%").And.Contain("[2] Aldric 0%");
        }
        finally { PartySurvival133Harness.RestoreSilence(); }
    }

    [Fact]
    public async Task ReorderAndWait_ChangesPreviewWithoutChangingSavedSlotsOrPromptingForReview()
    {
        var sage = Sage();
        var mira = new Character { Name2 = "Mira", IsCompanion = true, HP = 20, Level = 20 };
        dungeon.teammates.AddRange([sage, mira]);
        (await Prompt()).Should().Contain("[1] Sage 25%").And.Contain("[2] Mira 0%");
        dungeon.teammates.Reverse();
        (await Prompt()).Should().Contain("[1] Mira 25%").And.Contain("[2] Sage 0%");
        mira.WaitingAt = new WaitMark(6, "hall");
        (await Prompt()).Should().Contain("[1] Sage 25%").And.NotContain("Mira");
        string party = await Screen("ManageTeam", "X", "B");
        party.Should().Contain("[1] Sage 25%").And.Contain(Loc.Get("dungeon.xp_label_npc", 1, sage.DisplayName, sage.Level, sage.ClassName));
        mira.WaitingAt = null;
        (await Prompt()).Should().Contain("[1] Mira 25%").And.Contain("[2] Sage 0%");
        hero.TeamXPPercent.Should().Equal(75, 25, 0, 0, 0);
    }

    [Fact]
    public async Task EchoAndGroup_DoNotShiftOrReceiveSlotPayouts()
    {
        var sage = Sage();
        var echo = new Character { Name2 = "Echo", HP = 10, IsEcho = true };
        var follower = new Character { Name2 = "Follower", HP = 10, RemoteTerminal = new TerminalEmulator(new MemoryStream(), new MemoryStream()) };
        dungeon.teammates.AddRange([echo, follower, sage]);
        (await Prompt()).Should().Contain("[1] Sage 25%").And.NotContain("Echo").And.NotContain("Follower");
        var rig = PartySurvival133Harness.NewRig(hero, dungeon.teammates);
        var shares = CombatEngine.ResolveTeamXPShares(hero, rig.Team);
        long before = sage.Experience;
        PartySurvival133Harness.Call(rig.Engine, "DistributeTeamSlotXP", hero, rig.Team, 100L, rig.Term, shares);
        sage.Experience.Should().Be(before + 25);
        echo.Experience.Should().Be(0);
        follower.Experience.Should().Be(0);
        dungeon.teammates.Remove(follower);
        (await Prompt()).Should().NotContain(Loc.Get("dungeon.xp_now"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task DefaultAndEven_DoNotShowACustomSplit(bool explicitSplit, bool even)
    {
        hero.TeamXPIsExplicit = explicitSplit;
        hero.TeamXPEvenSplit = even;
        dungeon.teammates.Add(Sage());
        (await Prompt()).Should().NotContain(Loc.Get("dungeon.xp_now"));
        await Screen("ShowXPDistributionMenu", "1", "101", "B");
        hero.TeamXPPercent.Should().Equal(75, 25, 0, 0, 0);
        hero.TeamXPEvenSplit.Should().Be(even);
        hero.TeamXPIsExplicit.Should().Be(explicitSplit);
    }

    [Theory]
    [InlineData(true, 73, 27)]
    [InlineData(false, 85, 15)]
    public async Task VacantSlot_CountsTowardTotalAndEditLimit_AndPreviewShowsRedistribution(bool redistribute, int self, int ally)
    {
        hero.TeamXPPercent = [60, 15, 25, 0, 0];
        hero.AutoRedistributeXP = redistribute;
        dungeon.teammates.Add(Sage());
        var text = await Screen("ShowXPDistributionMenu", "0", "85", "B");
        text.Should().Contain(Loc.Get("dungeon.xp_total", 100)).And.NotContain(Loc.Get("dungeon.xp_unallocated", 25));
        text.Should().Contain(Loc.Get("dungeon.xp_total_exceeded", 125));
        text.Should().Contain($"[0] You {self}%").And.Contain($"[1] Sage {ally}%");
        hero.TeamXPPercent.Should().Equal(60, 15, 25, 0, 0);
    }

    [Fact]
    public async Task Solo_CanClearReservedShareBeforeEditingSelf()
    {
        hero.Team = "";
        var text = await Screen("ManageTeam", "X", "0", "100", "1", "0", "0", "100", "B");
        text.Should().Contain(Loc.Get("dungeon.xp_total_exceeded", 125));
        hero.TeamXPPercent.Should().Equal(100, 0, 0, 0, 0);
        dungeon.teammates.Add(Sage());
        (await Prompt()).Should().Contain("[0] You 100%").And.Contain("[1] Sage 0%");
    }

    [Fact]
    public async Task LegacyOverAllocation_NormalizesOnlyThisPayout_AfterRedistribution()
    {
        // The old editor allowed 100% for the player after the 25% ally left.
        hero.TeamXPPercent = [100, 25, 0, 0, 0];
        var sage = Sage();
        dungeon.teammates.Add(sage);
        CombatEngine.ResolveTeamXPShares(hero, dungeon.teammates).Should().Equal(80, 20, 0, 0, 0);
        (await Prompt()).Should().Contain("[0] You 80%").And.Contain("[1] Sage 20%")
            .And.Contain(Loc.Get("dungeon.xp_overallocated"));
        sage.HP = 0;
        dungeon.teammates.Add(new Character { Name2 = "Mira", HP = 20, IsCompanion = true });
        CombatEngine.ResolveTeamXPShares(hero, dungeon.teammates).Should().Equal(91, 0, 9, 0, 0);
        sage.HP = 100;
        CombatEngine.ResolveTeamXPShares(hero, dungeon.teammates).Should().Equal(80, 20, 0, 0, 0);
        hero.TeamXPPercent.Should().Equal(100, 25, 0, 0, 0);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task Prompt_FitsTerminalColumnsAndKeepsFullNamesWithShares(string language)
    {
        GameConfig.Language = language;
        hero.TeamXPPercent = [60, 15, 15, 15, 15];
        for (int n = 1; n <= 4; ++n)
            dungeon.teammates.Add(new Character { Name2 = new string('龍', 15) + n, HP = 20 });
        string text = await Prompt();
        foreach (var row in text.Split('\n'))
            UIHelper.VisibleLength(row.TrimEnd('\r')).Should().BeLessThanOrEqualTo(79);
        for (int n = 1; n <= 4; ++n)
            text.Should().Contain(Loc.Get("dungeon.xp_now_slot", n, dungeon.teammates[n - 1].DisplayName, 12));
        UIHelper.VisibleLength("  " + Loc.Get("dungeon.xp_mode_custom")).Should().BeLessThanOrEqualTo(79);
        UIHelper.VisibleLength("  " + Loc.Get("dungeon.xp_mode_even")).Should().BeLessThanOrEqualTo(79);
    }
}
