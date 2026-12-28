using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.FightA1324;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the party's lines after a fight count the potions the hero gave. And a wolf coordinates with the pack only
/// while another of its kind lives; its extra attack is the same either way.
/// </summary>
[Collection("SharedGameSingletons")]
public class PartyFight1324Tests
{
    private static Character Ally(string name = "Mira", long hp = 10) =>
        PartySurvival133Harness.Ally(name, hp, 1000);

    private static string Report(Rig rig)
    {
        rig.Term.StreamWriterInternal?.Flush();
        rig.Output.SetLength(0);
        rig.Engine.PrintPartyFightSummary(rig.Result);
        return Flat(rig.Text);
    }

    private static string Yours(int drunk, int yours) => $"{drunk} ({yours} {Loc.Get("combat.party_summary_yours")})";

    [Theory]
    [InlineData("en", "1", 1)]
    [InlineData("hu", "1", 1)]
    [InlineData("en", "F", 0)]
    public async Task PotionsGivenThroughAidAlly_AreInThePartysLines(string lang, string amount, int given)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = Hero();
        hero.Healing = 5;
        var ally = Ally();
        var rig = NewRig(hero, new[] { Foe("Wolf") }, new[] { ally }, null, "1", "1", amount);
        await rig.Run("HandleHealAlly", hero, rig.Result.Monsters);
        int used = 5 - (int)hero.Healing;
        used.Should().BePositive();
        if (given > 0) used.Should().Be(given); else used.Should().BeGreaterThan(1);
        Report(rig).Should().Contain(Yours(used, used));
    }

    [Fact]
    public async Task ManaPotionsGivenThroughAidAlly_AreInThePartysLines()
    {
        using var language = Loc.RenderLanguage("en");
        var hero = Hero();
        hero.Healing = 0; hero.ManaPotions = 3;
        var ally = Ally(hp: 1000);
        ally.MaxMana = ally.BaseMaxMana = 5000; ally.Mana = 0;
        var rig = NewRig(hero, new[] { Foe("Wolf") }, new[] { ally }, null, "1", "1", "1");
        await rig.Run("HandleHealAlly", hero, rig.Result.Monsters);
        hero.ManaPotions.Should().Be(2);
        Report(rig).Should().Contain(Loc.Get("combat.party_summary_mana", 1));
    }

    /// <summary>The quick aid of the fight menu, as the action it returns is carried out.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuickAid_IsInTheAllysLine_AndAddsNoLineForTheHero(bool mana)
    {
        using var language = Loc.RenderLanguage("en");
        var hero = Hero("Leader");
        hero.Healing = 5; hero.ManaPotions = 5;
        var ally = Ally(hp: mana ? 1000 : 10);
        ally.MaxMana = ally.BaseMaxMana = 5000; ally.Mana = 0;
        var rig = NewRig(hero, new[] { Foe("Wolf") }, new[] { ally });
        await rig.Run("ProcessPlayerActionMultiMonster",
            new CombatAction { Type = CombatActionType.HealAlly, HealTargetOverride = ally, GiveManaPotion = mana }, hero, rig.Result.Monsters, rig.Result);
        (mana ? hero.ManaPotions : hero.Healing).Should().Be(4);
        string report = Report(rig);
        report.Should().Contain(mana ? Loc.Get("combat.party_summary_mana", 1) : Yours(1, 1));
        report.Should().NotContain("Leader");
    }

    /// <summary>A follower of the group helps the leader: the leader still has no line among the allies.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFollowersAidToTheLeader_AddsNoLineForTheLeader(bool mana)
    {
        using var language = Loc.RenderLanguage("en");
        var leader = Hero("Leader");
        leader.HP = mana ? leader.MaxHP : 10;
        leader.MaxMana = leader.BaseMaxMana = 5000; leader.Mana = 0;
        var follower = Hero("Follower");
        follower.RemoteTerminal = new TerminalEmulator(new MemoryStream(), new MemoryStream());   // what marks a follower
        follower.Healing = 5; follower.ManaPotions = 5;
        var rig = NewRig(leader, new[] { Foe("Wolf") }, new[] { follower, Ally() });
        await rig.Run("ProcessPlayerActionMultiMonster",
            new CombatAction { Type = CombatActionType.HealAlly, HealTargetOverride = leader, GiveManaPotion = mana }, follower, rig.Result.Monsters, rig.Result);
        (mana ? follower.ManaPotions : follower.Healing).Should().Be(4, "the potion was given");
        Report(rig).Should().Contain("Mira").And.NotContain("Leader");
    }

    /// <summary>An ally's own potion is not one of the hero's, and no potion is still 0.</summary>
    [Fact]
    public async Task AnAllysOwnPotion_StaysItsOwn()
    {
        using var language = Loc.RenderLanguage("en");
        var hero = Hero();
        var ally = Ally(); ally.Healing = 2;
        var idle = Ally("Bran", 900);
        var rig = NewRig(hero, new[] { Foe("Wolf") }, new[] { ally, idle });
        (await (Task<bool>)rig.Call("TeammateHealWithPotion", ally, ally, rig.Result, false)!).Should().BeTrue();
        rig.Engine.StatsFor(ally).PotionsDrunk.Should().Be(1);
        rig.Engine.StatsFor(ally).PotionsFromPlayer.Should().Be(0);
        rig.Engine.StatsFor(idle).PotionsDrunk.Should().Be(0);
        Report(rig).Should().NotContain(Loc.Get("combat.party_summary_yours"));
    }

    // ---------------------------------------------------------------- the pack

    private static async Task<string> WolfTurn(bool atAlly, Monster wolf, params Monster[] others)
    {
        var hero = Hero(hp: 1_000_000);
        var ally = Ally(hp: 1000);
        ally.HP = ally.MaxHP = ally.BaseMaxHP = 1_000_000;
        var foes = new List<Monster> { wolf };
        foes.AddRange(others);
        var rig = NewRig(hero, foes, new[] { ally }, new LowRandom());
        if (atAlly) await rig.Run("MonsterAttacksCompanion", wolf, ally, rig.Result, foes);
        else (await (Task<bool>)rig.Call("TryMonsterSpecialAbility", wolf, hero, rig.Result, foes)!).Should().BeTrue();
        return rig.Text;
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("hu", false)]
    [InlineData("en", true)]
    [InlineData("hu", true)]
    public async Task TheLastWolf_HasNoPackToCoordinateWith(string lang, bool atAlly)
    {
        using var language = Loc.RenderLanguage(lang);
        var wolf = Foe("Wolf", "Beast", 400, "PackTactics");
        var deadWolf = Foe("Wolf", "Beast", 0, "PackTactics");
        var armor = Foe("Animated Armor", "Construct");
        string text = await WolfTurn(atAlly, wolf, deadWolf, armor);
        string name = MonsterNames.Display(wolf);
        text.Should().Contain(Loc.GetIn(lang, "mability.multiattack", name));
        text.Should().NotContain(Loc.GetIn(lang, "mability.pack_coordinate", name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWolfWithAnotherWolf_StillCoordinates(bool atAlly)
    {
        using var language = Loc.RenderLanguage("en");
        var wolf = Foe("Wolf", "Beast", 400, "PackTactics");
        string text = await WolfTurn(atAlly, wolf, Foe("Dire Wolf", "Beast", 400, "PackTactics"));
        text.Should().Contain(Loc.Get("mability.pack_coordinate", MonsterNames.Display(wolf)));
    }

    [Fact]
    public void TheExtraAttack_IsTheSameEitherWay()
    {
        var r = MonsterAbilities.ExecuteAbility(MonsterAbilities.AbilityType.PackTactics, Foe("Wolf"), Hero());
        (r.ExtraAttacks, r.DamageMultiplier).Should().Be((1, 1.1f));
    }
}
