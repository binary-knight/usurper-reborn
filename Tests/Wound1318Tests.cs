using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class CA140Carries
{
    private sealed class WoundRolls : Random
    {
        public override int Next(int maxValue) => maxValue switch
        {
            100 => 50, // the moral choice at a floor 17 Examine feature
            4 => 0,   // the dying creature
            _ => throw new ArgumentOutOfRangeException(nameof(maxValue))
        };
        public override int Next(int minValue, int maxValue) => minValue;
    }

    private static async Task<(string Text, FeatureOutcome Outcome)> Wound(
        Character hero, List<Character>? party, params string[] inputs)
    {
        var system = new FeatureInteractionSystem();
        typeof(FeatureInteractionSystem).GetField("random", INP)!.SetValue(system, new WoundRolls());
        var grille = new RoomFeature("valve", "", FeatureInteraction.Examine);
        FeatureOutcome outcome = null!;
        var text = await RoadScreen(async terminal =>
        {
            outcome = await system.InteractWithFeature(grille, hero, 17, DungeonTheme.Sewers, terminal, party);
        }, inputs);
        return (text, outcome);
    }

    private static Character WoundPlayer(CharacterClass role) => new()
        { Name2 = "Reader", Class = role, HP = 71, MaxHP = 100, Mana = 23, MaxMana = 30, Level = 23 };

    [Theory]
    [InlineData(CharacterClass.Cleric, "none", true, false)]
    [InlineData(CharacterClass.Paladin, "none", true, false)]
    [InlineData(CharacterClass.Cleric, "Mira", true, true)]
    [InlineData(CharacterClass.Warrior, "Mira", true, true)]
    [InlineData(CharacterClass.Warrior, "waiting", false, false)]
    [InlineData(CharacterClass.Warrior, "fallen", false, false)]
    [InlineData(CharacterClass.Warrior, "none", false, false)]
    [InlineData(CharacterClass.Cleric, "fallen", true, false)]
    public async Task Healers1318_OnlyAHealerOrPresentMiraExaminesTheWound(CharacterClass role,
        string ally, bool mayExamine, bool miraSpeaks)
    {
        FreshProcess();
        var hero = WoundPlayer(role);
        List<Character>? party = ally == "none" ? null : new()
        {
            new() { IsCompanion = true, CompanionId = CompanionId.Mira, HP = ally == "fallen" ? 0 : 5,
                WaitingAt = ally == "waiting" ? new WaitMark(17, "door") : null }
        };
        var (screen, outcome) = await Wound(hero, party, mayExamine ? new[] { "4", "0", "3" } : new[] { "4", "3" });
        Assert.Equal(mayExamine, screen.Contains("Examine the wound"));
        Assert.Equal(miraSpeaks, screen.Contains("Mira kneels"));
        Assert.Equal(mayExamine && !miraSpeaks, screen.Contains("The wound is beyond"));
        Assert.Equal(mayExamine, screen.Contains("little finger"));
        Assert.DoesNotContain("I think you'll know", screen);
        Assert.Contains("The purse lies", screen);
        Assert.DoesNotContain("its kind", screen);
        Assert.True(outcome.ChoiceMade);
        Assert.Equal(0, hero.Chivalry + hero.Darkness + hero.Gold + hero.Experience);
        Assert.Equal(71, hero.HP);
        Assert.Equal(23, hero.Mana);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    public async Task WoundChoice1318_OneQuestionNoExtraRewardOrChangeOfDecision(string finalChoice)
    {
        FreshProcess();
        var hero = WoundPlayer(CharacterClass.Cleric);
        var (screen, outcome) = await Wound(hero, null, "4", "1", "4", finalChoice);
        Assert.Equal(2, screen.Split("[4] Examine the wound").Length);
        Assert.Equal(2, screen.Split("Will I know where I am").Length);
        Assert.Contains("Don't make it up for me", screen);
        Assert.Contains(Loc.GetIn("en", "ui.invalid_choice_choose", "1, 2, 3"), screen);
        Assert.Equal(finalChoice == "1" ? 5 : 0, hero.Chivalry);
        Assert.Equal(finalChoice == "2" ? 10 : 0, hero.Darkness);
        Assert.Equal(finalChoice == "2" ? 50 : 0, hero.Gold);
        Assert.Equal(finalChoice == "1", hero.Experience > 0);
        Assert.Equal(hero.Experience, outcome.ExperienceGained);
        Assert.Equal(hero.Gold, outcome.GoldGained);
        Assert.Equal(71, hero.HP);
        Assert.Equal(23, hero.Mana);
    }

    [Theory]
    [InlineData("ctx_mid_sleep", "1", true)]
    [InlineData("ctx_mid_sleep", "3", false)]
    [InlineData("ctx_mid_sleep", "0", false)]
    [InlineData("ctx_mid_wave", "1", false)]
    public async Task Sleep1318_OnlyTheComfortingAnswerReturnsAfterReload(string id, string selected, bool remembers)
    {
        FreshProcess();
        var hero = WoundPlayer(CharacterClass.Cleric);
        // Two choices in the sleep conversation are reflective and grant the same receptivity.
        StrangerResponseOption Option(string key) => new()
            { Key = key, Text = key, ResponseType = StrangerResponseType.Reflective, ReceptivityChange = 12 };
        var scene = new StrangerEncounter
        {
            ContextualDialogueId = id, Disguise = StrangerDisguise.WoundedKnight,
            ResponseOptions = new() { Option("1"), Option("3"), new() { Key = "0", ResponseType = StrangerResponseType.Silent } }
        };
        await RoadScreen(terminal =>
        {
            var dungeon = new DungeonLocation();
            typeof(BaseLocation).GetField("terminal", INP)!.SetValue(dungeon, terminal);
            typeof(BaseLocation).GetField("currentPlayer", INP)!.SetValue(dungeon, hero);
            return (Task)typeof(BaseLocation).GetMethod("DisplayStrangerEncounter", INP)!.Invoke(dungeon, new object[] { scene })!;
        }, selected);
        var save = SaveSystem.Instance.SerializeStorySystemsPublic();
        FreshProcess();
        SaveSystem.Instance.RestoreStorySystems(save);
        var (text, _) = await Wound(hero, null, "4", remembers ? "2" : "0", "1");
        Assert.Equal(remembers, text.Contains("I think you'll know who you are."));
        Assert.Equal(remembers, text.Contains("whispers its name twice"));
        Assert.Equal(5, hero.Chivalry);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("zh")]
    public void MercyText1318_AllLinesUseTranslatedKeys(string lang)
    {
        string[] suffixes = { "sit.0", "sit.1", "sit.2", "opt1_result", "opt2_desc", "opt2_result", "leave",
            "examine", "mira", "wound", "waking", "unsure", "comfort", "silence", "honest", "name", "hand" };
        foreach (string suffix in suffixes)
        {
            string key = $"dungeon.moral.dying_creature.{suffix}";
            Assert.True(Loc.HasIn(lang, key));
            if (lang is "en" or "hu")
                Assert.All(UIHelper.MessageRows("[4] " + Loc.GetIn(lang, key)), line => Assert.InRange(line.Length, 1, 79));
        }
    }
}
