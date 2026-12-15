using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class BountyAlignment1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly List<Quest> _saved = QuestSystem.GetAllQuests(true);
    private readonly string _language = GameConfig.Language;
    private readonly bool _electron = GameConfig.ElectronMode;

    public BountyAlignment1318Tests()
    {
        QuestSystem.ClearAllQuests();
        GameConfig.Language = "en";
        GameConfig.ElectronMode = false;
    }

    public void Dispose()
    {
        GameConfig.Language = _language;
        GameConfig.ElectronMode = _electron;
        QuestSystem.ClearAllQuests();
        foreach (var q in _saved) QuestSystem.AddQuestToDatabase(q);
    }

    private static Quest FloorBounty(QuestRewardType type = QuestRewardType.Darkness, string? name = null)
    {
        var quest = QuestSystem.CreateDungeonQuest(QuestTarget.ClearFloor, 3, name, 13);
        quest.RewardType = type; // Pin the random roll.
        return quest;
    }

    private static string Read(TerminalEmulator term, MemoryStream output)
    {
        term.StreamWriterInternal!.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");
    }

    [Fact]
    public void DarkBrief_UsesEachReadersLanguage_WithoutChangingTheSharedBounty()
    {
        var quest = FloorBounty();
        var named = FloorBounty(name: "Old Mine");
        quest.GetDisplayComment().Should().Contain("ambush the next party")
            .And.Contain("Turning in this bounty raises Darkness and lowers Chivalry");
        foreach (string lang in new[] { "en", "es", "fr", "hu", "it", "zh" })
        {
            GameConfig.Language = lang;
            Loc.HasIn(lang, "quest.dark_clear_floor").Should().BeTrue(lang);
            Loc.HasIn(lang, "quest.reward_alignment").Should().BeTrue(lang);
            quest.GetDisplayComment().Should().Be(Loc.GetIn(lang, "quest.dark_clear_floor", Loc.GetIn(lang, "quest.dungeon_name")));
            named.GetDisplayComment().Should().Be(Loc.GetIn(lang, "quest.dark_clear_floor", "Old Mine"));
        }
        quest.Comment.Should().Be("Dungeon quest in The Dungeon");
        quest.CommentKey.Should().Be("quest.dungeon_quest_comment");
        quest.CommentArgs.Should().Equal("loc:quest.dungeon_name");
        quest.RewardType.Should().Be(QuestRewardType.Darkness);
        quest.CalculateReward(13).Should().Be(110);
    }

    [Fact]
    public void OtherOffers_AndLegacyText_KeepTheirOwnBrief()
    {
        var quest = FloorBounty();
        foreach (var type in new[] { QuestRewardType.Chivalry, QuestRewardType.Experience, QuestRewardType.Potions, QuestRewardType.Money })
        {
            quest.RewardType = type;
            quest.GetDisplayComment().Should().Be(quest.Comment);
        }
        quest.RewardType = QuestRewardType.Darkness;
        quest.QuestTarget = QuestTarget.ReachFloor;
        quest.GetDisplayComment().Should().Be(quest.Comment);
        quest.QuestTarget = QuestTarget.ClearFloor;
        quest.Initiator = QuestSystem.CrownInitiator;
        quest.GetDisplayComment().Should().Be(quest.Comment);
        quest.Initiator = QuestSystem.BountyBoardInitiator;
        quest.CommentKey = "";
        quest.Comment = "Old notice";
        quest.GetDisplayComment().Should().Be("Old notice");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task Terminal_ShowsWrappedBriefAndObjectivesBeforeAcceptance(string lang)
    {
        var quest = FloorBounty();
        GameConfig.Language = lang;
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "1", "N" }), output);
        var hall = new QuestHallLocation(term);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(hall, term);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(hall, new Player { Name2 = "Tester", Level = 13 });
        await (Task)typeof(QuestHallLocation).GetMethod("ClaimQuest", Private)!.Invoke(hall, null)!;

        string text = Read(term, output);
        string brief = Loc.Get("quest.dark_clear_floor", Loc.Get("quest.dungeon_name"));
        string prompt = Loc.Get("quest_hall.accept_prompt").Trim();
        text.Should().Contain(prompt);
        string offer = text.Split(prompt)[0];
        Regex.Replace(offer, @"\s+", " ").Should().Contain(brief);
        offer.Should().Contain(quest.GetRewardDescription());
        foreach (var objective in quest.Objectives) offer.Should().Contain(objective.GetDisplayDescription());
        foreach (var line in offer.Split('\n')) UIHelper.VisibleLength(line).Should().BeLessOrEqualTo(79, line);
        text.Should().Contain(Loc.Get("quest_hall.quest_not_accepted"));
        quest.IsAvailable.Should().BeTrue();
    }

    [Theory]
    [InlineData(QuestRewardType.Darkness)]
    [InlineData(QuestRewardType.Chivalry)]
    public void Electron_OffersTheLocalizedTier_WithoutPresentingTheTierNumberAsPoints(QuestRewardType type)
    {
        var quest = FloorBounty(type);
        GameConfig.Language = "hu";
        var detail = (ElectronBridge.QuestDetailData)typeof(QuestHallLocation).GetMethod("BuildQuestDetail", Private)!
            .Invoke(new QuestHallLocation(null!), new object[] { quest })!;
        detail.Description.Should().Be(quest.GetDisplayComment());
        detail.Reward!.Extras.Should().Contain(quest.GetRewardDescription());
        detail.Reward.Darkness.Should().Be(0);
        detail.Reward.Chivalry.Should().Be(0);
    }

    [Theory]
    [InlineData("en", QuestRewardType.Darkness, 80, 0, -55, 110)]
    [InlineData("hu", QuestRewardType.Darkness, 20, 998, -20, 2)]
    [InlineData("en", QuestRewardType.Darkness, 0, 1000, 0, 0)]
    [InlineData("hu", QuestRewardType.Chivalry, 700, 90, 55, -55)]
    [InlineData("en", QuestRewardType.Chivalry, 1000, 18, 0, -18)]
    public void TurnIn_ShowsBothActualChanges(string lang, QuestRewardType type, int chiv, int dark, int deltaChiv, int deltaDark)
    {
        var quest = FloorBounty(type);
        var player = new Player { Name2 = "Tester", Level = 13, Chivalry = chiv, Darkness = dark };
        GameConfig.Language = lang;
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        QuestSystem.ClaimQuest(player, quest).Should().Be(QuestClaimResult.CanClaim);
        quest.Objectives.Select(o => o.ObjectiveType).Should().Equal(QuestObjectiveType.ReachDungeonFloor, QuestObjectiveType.ClearDungeonFloor);
        int floor = quest.Objectives[0].RequiredProgress;
        QuestSystem.OnDungeonFloorReached(player, floor);
        QuestSystem.CompleteQuest(player, quest.Id, term).Should().Be(QuestCompletionResult.RequirementsNotMet);
        QuestSystem.OnDungeonFloorCleared(player, floor);
        player.Chivalry.Should().Be(chiv);
        player.Darkness.Should().Be(dark);

        QuestSystem.CompleteQuest(player, quest.Id, term).Should().Be(QuestCompletionResult.Success);
        player.Chivalry.Should().Be(chiv + deltaChiv);
        player.Darkness.Should().Be(dark + deltaDark);
        string Signed(int n) => n > 0 ? $"+{n}" : n.ToString();
        Read(term, output).Should().Contain(Loc.Get("quest.reward_alignment", Signed(deltaChiv), Signed(deltaDark)));
    }
}
