using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class GodDialogue1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const OldGodType War = OldGodType.Maelketh;
    private readonly SessionContext? prior = SessionContext.Current;
    private readonly bool reader = GameConfig.ScreenReaderMode;
    private readonly bool pacing = Pacing.Disabled;
    private static readonly FieldInfo BossInstance = typeof(OldGodBossSystem)
        .GetField("instance", BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? priorBoss = BossInstance.GetValue(null);
    // Mental 0 reaches the real modifier and HP calculations but stops before combat.
    private readonly Character hero = OldGodBuild134Support.Hero();
    private readonly SessionContext session;

    public GodDialogue1318Tests()
    {
        session = new SessionContext
        {
            Username = "pilgrim", Player = hero, Language = "en",
            Story = new StoryProgressionSystem(), Companions = new CompanionSystem(), Betrayal = new BetrayalSystem()
        };
        SessionContext.Current = session;
        BossInstance.SetValue(null, new OldGodBossSystem());
        GameConfig.ScreenReaderMode = true;
        Pacing.Disabled = true;
    }

    public void Dispose()
    {
        GameConfig.ScreenReaderMode = reader;
        Pacing.Disabled = pacing;
        BossInstance.SetValue(null, priorBoss);
        session.Dispose();
        SessionContext.Current = prior;
    }

    private async Task<string> Visit(BaseLocation place, string method, string[] lines, params object[] args)
    {
        using var output = new MemoryStream();
        var term = session.Terminal = new TerminalEmulator(new LineStream(lines), output);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(place, term);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(place, hero);
        await (Task)place.GetType().GetMethod(method, Private)!.Invoke(place, args)!;
        term.StreamWriterInternal!.Flush();
        string text = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");
        if (session.Language is "en" or "hu")
            Assert.All(text.Split('\n'), row => Assert.True(UIHelper.VisibleLength(row) <= 79, row));
        return text;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task Melodia_AsksAboutOnlyAGodThePlayerHasMet(string lang)
    {
        session.Language = lang;
        hero.WorshippedGod = "Terran";
        var shop = new MusicShopLocation();
        Task<string> Talk() => Visit(shop, "RecruitMelodia", new[] { "N", "" });
        string before = await Talk();
        Assert.Contains(Loc.Get("music_shop.recruit_ready3"), before);
        if (lang == "en") Assert.Contains("What do you hope to hear", before);
        foreach (var (god, state) in session.Story.OldGodStates)
        {
            string name = OldGodsData.GetGodBossData(god).LocName();
            Assert.DoesNotContain(name, before);
            state.HasBeenEncountered = true;
            string after = await Talk();
            Assert.Contains(Loc.Get("music_shop.recruit_met_god", name), after);
            Assert.Contains(name, after);
            Assert.DoesNotContain(Loc.Get("music_shop.recruit_ready3"), after);
            Assert.Contains(Loc.Get("music_shop.recruit_decline"), after);
            state.HasBeenEncountered = false;
        }
        Assert.False(session.Companions.IsCompanionRecruited(CompanionId.Melodia));
        Assert.Empty(hero.HeardLoreSongs);
    }

    private Task<string> Approach(params string[] lines)
    {
        var dungeon = new DungeonLocation();
        typeof(DungeonLocation).GetField("currentDungeonLevel", Private)!.SetValue(dungeon, 25);
        return Visit(dungeon, "TryOldGodBossEncounter", lines, hero, new DungeonRoom());
    }

    private static BossDialogue Modifiers()
    {
        var mods = typeof(OldGodBossSystem).GetField("activeCombatModifiers", Private)!.GetValue(OldGodBossSystem.Instance)!;
        return (BossDialogue)mods.GetType().GetMethod("ToDialogue")!.Invoke(mods, null)!;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task Return_OnlyAfterEnteringTheRoom_AllAnswersRemainAvailable(string lang)
    {
        session.Language = lang;
        var war = session.Story.OldGodStates[War];
        session.Story.OldGodStates[OldGodType.Veloura].HasBeenEncountered = true;
        Assert.Contains(Loc.Get("dungeon.god_intro_maelketh_4"), await Approach("N", ""));
        Assert.False(war.HasBeenEncountered);

        string first = await Approach("Y", "", "2", "", "");
        Assert.True(war.HasBeenEncountered);
        Assert.False(session.Story.IsGodResolved(War));
        string again = await Approach("Y", "", "3", "", "");
        foreach (string line in Loc.Get("dialogue.maelketh_encounter.maelketh_intro.text").Split('\n')
                     .Append(Loc.Get("dungeon.god_intro_maelketh_4")).Where(s => s.Length > 0))
        {
            Assert.Contains(line, first);
            Assert.DoesNotContain(line, again);
        }
        foreach (string line in Loc.Get("old_god.maelketh_return").Split('\n')
                     .Append(Loc.Get("dungeon.god_return_maelketh")).Where(s => s.Length > 0))
        {
            Assert.DoesNotContain(line, first);
            Assert.Contains(line, again);
        }
        foreach (string screen in new[] { first, again })
        {
            for (int i = 1; i <= 3; i++)
                Assert.Contains(Loc.Get($"dialogue.maelketh_encounter.maelketh_intro.choice_{i}"), screen);
            Assert.Contains(Loc.Get("dialogue.say_nothing_option"), screen);
        }
        Assert.Contains(Loc.Get("old_god.mod_maelketh_teachings"), again);
        Assert.DoesNotContain(Loc.Get("old_god.mod_fury_bright"), again);
        Assert.True(session.Story.HasStoryFlag("maelketh_teaching"));
        Assert.True(Modifiers().HasInsight);
        Assert.False(session.Story.IsGodResolved(War));

        string silent = await Approach("Y", "", "0", "");
        Assert.Contains(Loc.Get("old_god.maelketh_silence_rage"), silent);
        Assert.Equal(BossDialogue.None, Modifiers());

        session.Story.FullReset();
        string fresh = await Approach("Y", "", "1", "");
        Assert.Contains(Loc.Get("dialogue.maelketh_encounter.maelketh_intro.text").Split('\n')[0], fresh);
    }

    [Theory]
    [InlineData("en", "hand you held out in peace")]
    [InlineData("es", "mano que le tendiste en son de paz")]
    [InlineData("fr", "main que vous lui tendiez en signe de paix")]
    [InlineData("hu", "béke jeléül kinyújtott kezed")]
    [InlineData("it", "mano che gli hai teso in segno di pace")]
    [InlineData("zh", "你伸手求和")]
    public async Task Peace_TheGodStrikesFirstBeforeTheSameFuryAsAChallenge(string lang, string bridge)
    {
        session.Language = lang;
        string peace = await Approach("Y", "", "2", "", "");
        var fromPeace = Modifiers();
        Assert.True(fromPeace.HasRageBoost);
        Assert.Equal(1.25, fromPeace.DamageMultiplier);
        Assert.Equal(0.85, fromPeace.DefenseMultiplier);
        Assert.Equal(0.15, fromPeace.CriticalChance);
        string challenge = await Approach("Y", "", "1", "", "");
        Assert.Equal(fromPeace, Modifiers());
        string rejection = Loc.Get("dialogue.maelketh_encounter.maelketh_peace.text").Split('\n')[0];
        string fight = Loc.Get("dialogue.maelketh_encounter.maelketh_fight.text").Split('\n')[0];
        string fury = Loc.Get("old_god.mod_fury_bright");
        Assert.Contains(rejection, peace);
        Assert.True(peace.IndexOf(bridge, StringComparison.Ordinal) > peace.IndexOf(rejection, StringComparison.Ordinal));
        Assert.True(peace.IndexOf(fight, StringComparison.Ordinal) > peace.IndexOf(bridge, StringComparison.Ordinal));
        Assert.True(peace.IndexOf(fury, StringComparison.Ordinal) > peace.IndexOf(fight, StringComparison.Ordinal));
        Assert.DoesNotContain(bridge, challenge);
        Assert.Contains(fight, challenge);
        Assert.Contains(fury, challenge);
        Assert.True(session.Story.HasStoryFlag("maelketh_combat_start"));
        Assert.False(session.Story.HasStoryFlag("maelketh_teaching"));
    }
}
