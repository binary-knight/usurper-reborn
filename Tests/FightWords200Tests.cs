using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using G = UsurperReborn.Tests.HitRoll128Golden;
using static UsurperReborn.Tests.FightA1324;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the fight says words, never a code, an English key or a name in a number's place; the hint of the first Old
/// God stops at his floor; a prompt names the key that does the
/// thing; the prison's columns stand two spaces apart.
/// </summary>
[Collection("SharedGameSingletons")]
public class FightWords200Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly bool pacing = Pacing.Disabled;
    private readonly bool reader = GameConfig.ScreenReaderMode;
    private readonly King? king = CastleLocation.GetCurrentKing();

    public FightWords200Tests()
    {
        Pacing.Disabled = true;
        GameConfig.ScreenReaderMode = false;
    }

    public void Dispose()
    {
        Pacing.Disabled = pacing;
        GameConfig.ScreenReaderMode = reader;
        CastleLocation.SetKing(king!);
    }

    public static IEnumerable<object[]> Languages() =>
        new[] { "en", "es", "fr", "hu", "it", "zh" }.Select(l => new object[] { l });

    private static string Source(params string[] path) =>
        File.ReadAllText(Path.Combine(new[] { Leftovers1114BTests.RepoRoot(), "Scripts" }.Concat(path).ToArray()));

    // ---------------------------------------------------------------- the hint of the first Old God

    [Theory]
    [InlineData(0, false)]
    [InlineData(19, false)]
    [InlineData(20, true)]
    [InlineData(25, true)]
    [InlineData(26, false)]
    [InlineData(70, false)]
    [InlineData(95, false)]
    public void TheHintBeforeTheFirstOldGod_StopsAtHisFloor(int floor, bool shown) =>
        CombatEngine.PartyHintFits(floor).Should().Be(shown);

    // ---------------------------------------------------------------- words in the fight

    [Theory]
    [MemberData(nameof(Languages))]
    public async Task ChainLightning_NamesEachFoeAndItsDamage(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = Hero(cls: CharacterClass.MysticShaman);
        Monster first = Foe("Wolf", hp: 1_000_000), second = Foe("Bandit", hp: 1_000_000);
        var foes = new List<Monster> { first, second };
        var rig = NewRig(hero, foes);
        rig.Call("BeginFightEvents", rig.Result);
        var use = ClassAbilitySystem.UseAbility(hero, "chain_lightning", new Random(1));
        long before = second.HP;
        await rig.Run("ApplyAbilityEffectsMultiMonster", hero, first, foes, use, rig.Result);
        long taken = before - second.HP;
        taken.Should().BeGreaterThan(0);
        string line = Loc.Get("combat.shaman_chain_lightning", MonsterNames.Display(second), taken);
        line.Should().Contain(MonsterNames.Display(second)).And.Contain(taken.ToString());
        Regex.Replace(rig.Text, @"\s", "").Should().Contain(Regex.Replace(line, @"\s", ""));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void AnImmuneAlly_ResistsTheEffectByItsName(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var mate = G.Mate("Ally One", 200_000, 40, 60);
        mate.HasStatusImmunity = true;
        mate.StatusImmunityDuration = 3;
        var rig = MagicResist136Rig.Rig(G.Hero(), new List<Character> { mate }, MagicResist136Rig.Caster("VenomousBite"));
        MagicResist136Rig.MonsterOnCompanion(rig, rig.Monsters[0], mate);
        Plain(rig.Shown()).Should().Contain(Loc.Get("combat.companion_iron_will_resists", "Ally One", Loc.Get("status.poisoned")));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void ABetterAbility_NamesItsNewLevelInThePlayersLanguage(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = Hero();
        hero.SkillProficiencies["power_strike"] = TrainingSystem.ProficiencyLevel.Untrained;
        var use = Enumerable.Range(0, 5).Select(_ => ClassAbilitySystem.UseAbility(hero, "power_strike", new LowRandom()))
            .First(r => r.SkillImproved);
        use.NewProficiencyLevel.Should().Be(Loc.Get("training.prof_poor"));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheEndOfAWard_NamesItInFull(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = Hero();
        hero.ActiveStatuses[StatusEffect.Blessed] = 1;
        var rig = NewRig(hero);
        rig.Engine.AdvancePartyWards(rig.Result);
        Flat(rig.Text).Should().Contain(Flat(Loc.Get("status.end_effect_fades", "Tester", Loc.Get("status.blessed"))))
            .And.NotContain(StatusEffect.Blessed.GetShortName());
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheCombatSpeed_IsAWordOfThePlayersLanguage(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        CombatEngine.SpeedName(CombatSpeed.Normal).Should().Be(Loc.GetIn(lang, "combat.speed_normal"));
        CombatEngine.SpeedName(CombatSpeed.Fast).Should().Be(Loc.GetIn(lang, "combat.speed_fast"));
        CombatEngine.SpeedName(CombatSpeed.Instant).Should().Be(Loc.GetIn(lang, "combat.speed_instant"));
    }

    /// <summary>The rows no short fight reaches: no message of a fight is handed the raw name of a status, a speed or
    /// an item type.</summary>
    [Fact]
    public void NoFightMessage_IsHandedARawName()
    {
        static Regex Raw(string names) => new(@"Loc\.Get\(""[a-z_.]+"",[^;]*?(?<![\w(])(" + names + @")\s*[,)]");
        var fight = Raw(@"abilityResult\.InflictStatus(\.ToString\(\)(\.ToLower\(\))?)?|itm\.Type|player\.CombatSpeed\.ToString\(\)");
        var worldBoss = Raw("preventingStatus|status");
        Source("Systems", "CombatEngine.cs").Split('\n').Where(row => fight.IsMatch(row)).Should().BeEmpty();
        Source("Systems", "WorldBossSystem.cs").Split('\n').Where(row => worldBoss.IsMatch(row)).Should().BeEmpty();
        fight.IsMatch("Loc.Get(\"combat.speed_set_to\", player.CombatSpeed.ToString())").Should().BeTrue("the guard knows the old form");
        worldBoss.IsMatch("Loc.Get(\"world_boss.resist_effect\", status)").Should().BeTrue("the guard knows the old form");
        worldBoss.IsMatch("Loc.Get(\"world_boss.resist_effect\", CombatEngine.StatusName(status))").Should().BeFalse();
    }

    // ---------------------------------------------------------------- the keys of a prompt

    private static string Keys(string prompt) => string.Concat(Regex.Matches(prompt, @"[\[(](\w)[\])]").Select(m => m.Groups[1].Value));

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheChestPrompt_NamesTheKeysThatWork(string lang)
    {
        Keys(Loc.GetIn(lang, "dungeon.treasure_chest_choice")).Should().Be("OSL");
        Keys(Loc.GetIn(lang, "dungeon.treasure_chest_choice_searched")).Should().Be("OL");
        Keys(Loc.GetIn(lang, "wilderness.ruins_search_or_leave")).Should().Be("SL");
    }

    // ---------------------------------------------------------------- the prison's tables

    private const string LongName = "Aranyszivu Hosszunevu Kalandor";   // 30, the longest a name can be

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheVisitorsList_KeepsItsColumnsApart(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        string longCrime = "Conspiracy against the crown and the theft of the royal seal";
        var held = new[]
        {
            new PrisonRecord { CharacterName = "Halvar Copperfield A", Crime = Loc.Get("castle.general_misconduct"), Sentence = 7, DaysServed = 4 },
            new PrisonRecord { CharacterName = LongName, Crime = longCrime, Sentence = 12, DaysServed = 0 },
        };
        var rows = CastleLocation.PrisonRows(held);
        rows.Should().OnlyContain(r => TextWidth.Width(r) <= 79);
        string[] Cells(string row) => Regex.Split(row.Trim(), " {2,}");
        Cells(rows[0]).Should().Equal(Loc.Get("castle.header_name"), Loc.Get("castle.header_crime"), Loc.Get("castle.header_days_left"));
        Cells(rows[1]).Should().Equal("Halvar Copperfield A", Loc.Get("castle.general_misconduct"), "3");
        var second = Cells(rows[2]);
        second.Should().HaveCount(3);
        second[0].Should().Be(LongName);
        second[2].Should().Be("12");
        string.Join(" ", rows.Skip(3).Select(r => r.Trim()).Prepend(second[1])).Should().Be(longCrime, "no word of the crime is lost");
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public async Task TheKingsList_KeepsItsColumnsApart(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        CastleLocation.SetKing(King.CreateNewKing("Tester", CharacterAI.Human, CharacterSex.Female));
        string name = "Halvar Copperfield", crime = "Stole a royal seal";   // each as wide as its column
        CastleLocation.GetCurrentKing()!.Prisoners[name] = new PrisonRecord { CharacterName = name, Crime = crime, Sentence = 7 };
        var castle = new CastleLocation();
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 12).Prepend("R")), output);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(castle, term);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(castle, Hero());
        typeof(CastleLocation).GetField("playerIsKing", Private)!.SetValue(castle, true);
        await (Task)typeof(CastleLocation).GetMethod("ManagePrisonCells", Private)!.Invoke(castle, null)!;
        term.StreamWriterInternal?.Flush();
        string text = Plain(Encoding.UTF8.GetString(output.ToArray()));
        text.Should().MatchRegex($@"1 {{2,}}{name} {{2,}}{crime} {{2,}}7 ");
        text.Split('\n').Where(r => r.Contains(name)).Should().OnlyContain(r => TextWidth.Width(r) <= 79);
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public async Task TheActivities_KeepTheirEffectsInOneColumn(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 12).Prepend("0")), output);
        var prison = new PrisonLocation(null!, term);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(prison, Hero());
        await (Task)typeof(PrisonLocation).GetMethod("HandleActivities", Private)!.Invoke(prison, new object?[] { Hero() })!;
        term.StreamWriterInternal?.Flush();
        var rows = Plain(Encoding.UTF8.GetString(output.ToArray())).Split('\n');
        var starts = new HashSet<int>();
        foreach (var activity in PrisonActivitySystem.Instance.GetAvailableActivities())
        {
            string name = PrisonActivitySystem.ActivityName(activity), effect = PrisonActivitySystem.ActivityEffect(activity);
            string row = rows.First(r => r.Contains(") " + name) && r.Contains(effect));
            row.Should().Contain(name + "  ");
            starts.Add(TextWidth.Width(row[..row.IndexOf(effect, StringComparison.Ordinal)]));
        }
        starts.Should().HaveCount(1);
    }
}
