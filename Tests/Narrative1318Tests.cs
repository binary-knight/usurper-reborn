using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using static UsurperReborn.Tests.PartySurvival133Harness;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public partial class Narrative1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly string oldLanguage = GameConfig.Language;
    private readonly bool oldSilence = GameConfig.MomentOfSilenceEnabled;
    private readonly Character? oldPlayer = GameEngine.Instance.CurrentPlayer;
    private readonly Character player = TeamCornerRig.Hero();
    private readonly (FieldInfo Field, object? Value)[] previous = new[]
    {
        typeof(CompanionSystem), typeof(StoryProgressionSystem), typeof(GriefSystem),
        typeof(OceanPhilosophySystem), typeof(StrangerEncounterSystem), typeof(BetrayalSystem), typeof(DreamSystem)
    }.Select(t => t.GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!)
        .Select(f => (f, f.GetValue(null))).ToArray();
    private readonly CompanionSystem companions;

    public Narrative1318Tests()
    {
        // Each recruitment choice sets a per-visit flag. Isolate it from the other languages.
        foreach (var (field, _) in previous) field.SetValue(null, null);
        companions = CompanionSystem.Instance;
        GameConfig.Language = "en";
        GameEngine.Instance.CurrentPlayer = player;
    }

    public void Dispose()
    {
        GameConfig.Language = oldLanguage;
        GameConfig.MomentOfSilenceEnabled = oldSilence;
        GameEngine.Instance.CurrentPlayer = oldPlayer;
        foreach (var (field, value) in previous) field.SetValue(null, value);
    }

    private async Task<string> Visit(Func<TerminalEmulator, BaseLocation> create, string method, string[] input, params object[] args)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(input), output);
        var location = create(term);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(location, term);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(location, player);
        await (Task)location.GetType().GetMethod(method, Private)!.Invoke(location, args)!;
        term.StreamWriterInternal!.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");
    }

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task Inn_CompanionsSpeakInTheirOwnVoices_ObjectivesStayInTheJournal(string language)
    {
        GameConfig.Language = language;
        foreach (var id in Enum.GetValues<CompanionId>())
        {
            var c = companions.GetCompanion(id)!;
            string key = $"companion.{id.ToString().ToLowerInvariant()}.quest_invite";
            Loc.HasIn(language, key).Should().BeTrue();
            string invite = Loc.Get(key);
            invite.Should().NotContain(c.Name).And.NotBe(c.LocQuestDescription);
            if (language != "en") invite.Should().NotBe(Loc.GetIn("en", key));
            string talk = Flat(await Visit(_ => new InnLocation(), "AttemptCompanionRecruitment", new[] { "T", "" }, c));
            talk.Should().Contain(invite).And.NotContain(c.LocQuestDescription);
            talk.Replace(" ", "").Split(c.LocBackstory.Replace(" ", "")).Length.Should().Be(2);

            c.IsRecruited = true;
            c.LoyaltyLevel = 50;
            string offer = Flat(await Visit(_ => new InnLocation(), "HandlePersonalQuestInteraction", new[] { "Y", "" }, c));
            offer.Should().Contain(invite).And.NotContain(c.LocQuestDescription);
            c.PersonalQuestStarted.Should().BeTrue();
            string status = Flat(await Visit(_ => new InnLocation(), "HandlePersonalQuestInteraction", new[] { "" }, c));
            status.Should().Contain(c.LocQuestHint).And.Contain(c.LocQuestDescription).And.NotContain(invite).And.NotContain($"\"{c.LocQuestDescription}\"");
            var journal = JournalSystem.BuildInProgressLines(player);
            Flat(string.Join(" ", journal.Select(row => row.Text))).Should().Contain(c.LocQuestDescription).And.NotContain(invite);
            foreach (var row in journal.Where(row => row.Color == "gray"))
                UIHelper.VisibleLength(row.Text).Should().BeLessOrEqualTo(75);
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task RecruitmentTalkAtTheTempleShrineAndPrison_UsesSpokenInvitations(string language)
    {
        GameConfig.Language = language;
        var mira = companions.GetCompanion(CompanionId.Mira)!;
        var lyris = companions.GetCompanion(CompanionId.Lyris)!;
        var vex = companions.GetCompanion(CompanionId.Vex)!;
        var answers = new[] { "T", "N", "" };
        string temple = Flat(await Visit(term => new TempleLocation(term, null!, null!), "VisitMeditationChapel", answers));
        temple.Should().Contain(mira.LocQuestInvitation).And.Contain(mira.LocDescription).And.NotContain(mira.LocQuestDescription);
        if (language == "en")
            temple.Should().Contain("It's all I know how to do.").And.Contain("Some people can't be saved.");
        string shrine = Flat(await Visit(_ => new DungeonLocation(), "TryLyrisRecruitment", answers, player));
        shrine.Should().Contain(lyris.LocQuestInvitation).And.Contain(lyris.LocDialogueHint(2)).And.NotContain(lyris.LocQuestDescription);
        string prison = Flat(await Visit(term => new PrisonLocation(GameEngine.Instance, term), "TalkToVex", new[] { "N", "" }, player, vex));
        prison.Should().Contain(vex.LocQuestInvitation).And.Contain(vex.LocDescription).And.NotContain(vex.LocQuestDescription);
    }

    [Theory]
    [InlineData("en", "Aldric takes the full force of the blow.")]
    [InlineData("hu", "Aldric fogja fel a csapás teljes erejét.")]
    public async Task Sacrifice_TakesTheHitWithoutAttackingAndLeavesAPermanentMemorial(string language, string defensiveLine)
    {
        GameConfig.Language = language;
        var aldric = FreshCompanion(loyalty: 100);
        var enemy = Mob(hp: 1265);
        var fight = NewRig(player, new[] { aldric }, new[] { enemy }, Enters);
        await CallAsync(fight.Engine, "CheckCompanionSacrifice", player, (int)player.HP, fight.Result);
        fight.Term.StreamWriterInternal!.Flush();
        string text = Flat(UIHelper.StripAnsi(fight.Text));
        text.Should().Contain(defensiveLine).And.Contain(Loc.Get("companion.death_shielded", player.DisplayName));
        if (language == "en")
            text.Should().NotContain("themselves").And.NotContain("land a devastating blow").And.Contain("I kept my word");
        player.HP.Should().Be(1);
        enemy.HP.Should().Be(1265);
        fight.Team.Should().BeEmpty();
        var death = CompanionSystem.Instance.Serialize().FallenCompanions.Single();
        death.Type.Should().Be(DeathType.Sacrifice);
        death.Circumstance.Should().Be(Loc.GetIn("en", "companion.death_sacrifice", player.DisplayName));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task History_ResolvesAllSceneChoicesAfterReloadAndShowsOnlyTheSceneForLegacyEvents(string language)
    {
        foreach (var id in Enum.GetValues<CompanionId>())
        {
            var companion = companions.GetCompanion(id)!;
            companion.IsRecruited = true;
            companion.LoyaltyLevel = 50;
            for (int beat = 1; beat <= 2; beat++)
            {
                companions.ModifyLoyalty(id, 8, $"quest chain beat {beat}");
                for (int choice = 1; choice <= 3; choice++)
                    DungeonLocation.RecordChainChoice(companion, beat, choice);
            }
        }
        string json = JsonSerializer.Serialize(companions.Serialize());
        GameConfig.Language = language;
        var restored = new CompanionSystem();
        restored.Deserialize(JsonSerializer.Deserialize<CompanionSystemData>(json)!);
        foreach (var id in Enum.GetValues<CompanionId>())
        {
            var c = restored.GetCompanion(id)!;
            var screen = await Visit(_ => new InnLocation(), "ShowCompanionHistory", new[] { "" }, c);
            screen.Should().NotContain("quest chain beat").And.NotContain("cbeat.");
            foreach (string row in screen.Split('\n'))
                UIHelper.VisibleLength(row).Should().BeLessOrEqualTo(79);
            c.History.Should().HaveCount(8);
            for (int beat = 1; beat <= 2; beat++)
            {
                string scene = $"cbeat.{id.ToString().ToLowerInvariant()}{beat}";
                int index = (beat - 1) * 4;
                string title = Loc.Get(scene + ".title");
                CompanionSystem.HistoryLabel(c, c.History[index]).Should().Be(title);
                for (int choice = 1; choice <= 3; choice++)
                {
                    var evt = c.History[index + choice];
                    evt.Description.Should().Be($"{scene}.c{choice}");
                    evt.LoyaltyChange.Should().BePositive();
                    string label = CompanionSystem.HistoryLabel(c, evt);
                    label.Should().Contain(title).And.Contain(Loc.Get($"{scene}.c{choice}"));
                    Flat(screen).Replace(" ", "").Should().Contain(label.Replace(" ", ""));
                }
            }
        }
    }
}
