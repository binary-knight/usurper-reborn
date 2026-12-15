using System.Reflection;
using System.Text;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class Omens1318Tests : IDisposable
{
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo Ocean = typeof(OceanPhilosophySystem)
        .GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
    private readonly object? savedOcean = Ocean.GetValue(null);
    private readonly bool pacing = Pacing.Disabled;
    private readonly MemoryStream output = new();
    private readonly Character hero = new() { Name2 = "Hero", HP = 40, MaxHP = 100 };

    public Omens1318Tests()
    {
        Pacing.Disabled = true;
        _ = new OceanPhilosophySystem();
    }

    public void Dispose()
    {
        Pacing.Disabled = pacing;
        Ocean.SetValue(null, savedOcean);
        output.Dispose();
    }

    private TerminalEmulator Reply(string answer) => new(new LineStream(new[] { answer, "" }), output);

    private string Read(TerminalEmulator term)
    {
        term.StreamWriterInternal!.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
    }

    [Theory]
    [InlineData("cat_kneeling_mourner", "1", "fallen coin", "back among the offerings")]
    [InlineData("sew_runoff_shrine", "2", "coin caught in the grate", "both wishes")]
    [InlineData("void_scattered_coin", "2", "Take a share", "take a handful")]
    public async Task Coin_UsesWhatIsThereEvenWithAnEmptyPurse(string id, string choice, string label, string result)
    {
        using var language = Loc.RenderLanguage("en");
        var terminal = Reply(choice);
        var entry = DiscoveryCatalog.ById(id)!;
        var outcome = await DiscoverySystem.Instance.RunDiscovery(entry, hero, entry.MinFloor, terminal);
        string text = Read(terminal);
        Assert.Contains(label, text);
        Assert.Contains(result, text);
        Assert.True(outcome.ChoiceMade);
        Assert.Equal(outcome.GoldGained, hero.Gold);
        if (id == "void_scattered_coin") Assert.True(hero.Gold > 0);
        else Assert.Equal(0, hero.Gold);
        Assert.Equal(id != "void_scattered_coin", outcome.OceanInsightGained);
        Assert.Equal(id == "sew_runoff_shrine" ? 0 : 10, hero.Chivalry);
        if (id == "sew_runoff_shrine") Assert.Equal(0.07f, hero.WellRestedBonus);
    }

    private sealed class Roll(int percent) : Random
    {
        public override double NextDouble() => 0;
        public override int Next(int maxValue) => maxValue == 100 ? percent : maxValue - 1;
    }

    [Theory]
    [InlineData(19, true)]
    [InlineData(20, false)]
    public async Task Amulet_TheBlessingEndsWithTheBeggarKeepingIt(int roll, bool blessed)
    {
        using var language = Loc.RenderLanguage("en");
        var terminal = Reply("L");
        hero.Gold = 50;
        var street = new StreetEncounterSystem();
        typeof(StreetEncounterSystem).GetField("_random", Instance)!.SetValue(street, new Roll(roll));
        var result = await street.CheckForEncounter(hero, GameLocation.MainStreet, terminal);
        string text = Read(terminal);
        Assert.Equal(blessed, text.Contains("murmurs a blessing"));
        Assert.Equal(blessed, text.Contains("hand the amulet back"));
        Assert.Empty(hero.Inventory);
        Assert.Equal(50, result.GoldLost);
        Assert.Equal(0, hero.Gold);
        Assert.Equal(20, hero.Chivalry);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    public async Task Spirit_TheDaughterAnswersOrTheRingBecomesGoldOrYouWalkAway(string choice)
    {
        using var language = Loc.RenderLanguage("en");
        var terminal = Reply(choice);
        var system = new FeatureInteractionSystem();
        // Examine on floor 14 rolls a moral choice, then the last entry is the fallen spirit.
        typeof(FeatureInteractionSystem).GetField("random", Instance)!.SetValue(system, new Roll(50));
        var grate = new RoomFeature("grate", "a drainage grate", FeatureInteraction.Examine);
        var outcome = await system.InteractWithFeature(grate, hero, 14, DungeonTheme.Sewers, terminal);
        string text = Read(terminal);
        Assert.Contains("[1] Let the spirit speak through the ring", text);
        Assert.Contains("[2] Break the ring for gold", text);
        Assert.DoesNotContain("Carry my ring", text);
        Assert.Equal(choice == "1", text.Contains("I hear you, Da."));
        Assert.Equal(choice == "1", text.Contains("crumbles to salt.\r\nThe spirit blesses you"));
        Assert.Equal(choice == "2", text.Contains("shatters into cold gold coins"));
        Assert.Equal(choice == "3", text.Contains(Loc.Get("feature.not_your_concern")));
        Assert.Empty(hero.Inventory);
        Assert.Equal(choice == "1" ? 20 : 0, hero.Chivalry);
        Assert.Equal(choice == "2" ? 20 : 0, hero.Darkness);
        Assert.Equal(choice == "1" ? 90 : 40, hero.HP);
        Assert.Equal(choice == "2" ? 300 : 0, hero.Gold);
        Assert.Equal(choice == "1", hero.Experience > 0);
        Assert.Equal(hero.Experience, outcome.ExperienceGained);
        Assert.Equal(hero.Gold, outcome.GoldGained);
    }

    [Theory]
    [InlineData("en", "hand the amulet back", "I hear you, Da.", "salt")]
    [InlineData("es", "Le devuelves", "Te oigo, papá.", "sal")]
    [InlineData("fr", "Vous lui rendez", "Je t'entends, papa.", "sel")]
    [InlineData("hu", "Visszaadod", "Hallak, apa.", "sóvá")]
    [InlineData("it", "Gli restituisci", "Ti sento, papà.", "sale")]
    [InlineData("zh", "还给了他", "爹，我听见了", "盐")]
    public void LocalizedScenes_ResolveHereAndFit(string lang, string returned, string answer, string salt)
    {
        string Line(string key, int indent = 0)
        {
            Assert.True(Loc.HasIn(lang, key), $"{lang}: {key}");
            var text = Loc.GetIn(lang, key);
            if (lang is "en" or "hu")
                foreach (var row in text.Split('\n'))
                    Assert.True(indent + UIHelper.VisibleLength(row) <= 79, $"{lang}: {key}: {row}");
            return text;
        }

        Line("street_encounter.beggar.strange_amulet");
        Assert.Contains(returned, Line("street_encounter.beggar.luck_amulet"));
        const string spirit = "dungeon.moral.fallen_spirit.";
        for (int i = 0; i < 4; i++) Line(spirit + $"sit.{i}");
        Line(spirit + "opt1_desc", 4);
        Line(spirit + "opt2_desc", 4);
        Line(spirit + "opt2_result");
        string goodbye = Line(spirit + "opt1_result");
        Assert.Contains(answer, goodbye);
        Assert.Contains(salt, goodbye);
        foreach (var (key, english) in DiscoverySystem.ExportLocKeys())
        {
            if (!key.StartsWith("discovery.cat_kneeling_mourner.") && !key.StartsWith("discovery.sew_runoff_shrine.")
                && !key.StartsWith("discovery.void_scattered_coin.")) continue;
            string line = Line(key, key.EndsWith(".label") ? 6 : key.EndsWith(".desc") ? 4 : 2);
            if (lang == "en") Assert.Equal(english, line);
        }
    }
}
