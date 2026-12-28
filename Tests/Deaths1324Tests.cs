using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.FightA1324;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the death story and the death news name the foe whose blow brought the hero down, or the wounds when a
/// poison or a bleeding did; a hero or an ally who comes back from death is no longer poisoned.
/// </summary>
[Collection("SharedGameSingletons")]
public class Deaths1324Tests
{
    private static Monster[] Three() => new[] { Foe("Spark"), Foe("Ogre"), Foe("Harpy") };

    private static Character Dying(long hp = 1)
    {
        var hero = Hero(hp: 200, level: 5);
        hero.HP = hp;
        hero.Defence = hero.BaseDefence = 0;
        hero.Resurrections = 1;
        hero.Location = (int)GameLocation.Dungeons;
        hero.LastDungeonFloor = 3;
        hero.Gold = 1000;
        return hero;
    }

    private static async Task<T> InSession<T>(Character hero, string lang, Func<Task<T>> body)
    {
        var saved = SessionContext.Current;
        var difficulty = DifficultySystem.CurrentDifficulty;
        bool permadeath = GameConfig.OnlinePermadeathEnabled, reader = GameConfig.ScreenReaderMode, pacing = Pacing.Disabled;
        string language = GameConfig.Language;
        try
        {
            using var session = new SessionContext { Engine = new GameEngine(), Player = hero, Username = "tester", OutputStream = new MemoryStream() };
            SessionContext.Current = session;
            session.InitializeSystems();
            GameConfig.Language = lang;
            GameConfig.ScreenReaderMode = true;
            GameConfig.OnlinePermadeathEnabled = false;
            Pacing.Disabled = true;
            DifficultySystem.CurrentDifficulty = DifficultyMode.Normal;
            return await body();
        }
        finally
        {
            DifficultySystem.CurrentDifficulty = difficulty;
            GameConfig.OnlinePermadeathEnabled = permadeath;
            GameConfig.ScreenReaderMode = reader;
            GameConfig.Language = language;
            Pacing.Disabled = pacing;
            SessionContext.Current = saved;
        }
    }

    /// <summary>The fight's start, the blows of <paramref name="blows"/>, then the death with the answer of its menu.
    /// The round around the blows is not walked.</summary>
    private static Task<(string text, Character hero, CombatResult result)> Fall(string lang, Character hero, string answer,
        Monster[] foes, Func<Rig, Task> blows) => InSession(hero, lang, async () =>
    {
        var rig = NewRig(hero, foes, null, new Random(7), "", answer);
        rig.Call("BeginFightEvents", rig.Result);
        await blows(rig);
        hero.HP.Should().BeLessOrEqualTo(0, "the hero fell");
        rig.Result.Outcome = CombatOutcome.PlayerDied;
        await rig.Run("HandlePlayerDeath", rig.Result);
        return (Flat(rig.Text), hero, rig.Result);
    });

    /// <summary>Turns of one foe until the hero is down (a swing may miss).</summary>
    private static async Task Beat(Rig rig, Monster foe)
    {
        foe.Strength = 5000; foe.WeapPow = 5000;
        for (int i = 0; i < 60 && rig.Hero.HP > 0; i++)
            await rig.Run("ProcessMonsterAction", foe, rig.Hero, rig.Result, rig.Result.Monsters);
    }

    private static string FellTo(string lang, string killer) => Loc.GetIn(lang, "combat.death_story_fell", 3, killer);

    [Theory]
    [InlineData("en", 1)]
    [InlineData("hu", 1)]
    [InlineData("en", 2)]
    public async Task TheStory_NamesTheFoeWhoseBlowKilled(string lang, int killer)
    {
        var foes = Three();
        var (text, _, _) = await Fall(lang, Dying(), "1", foes, rig => Beat(rig, foes[killer]));
        string name = MonsterNames.DisplayIn(lang, foes[killer]);
        text.Should().Contain(FellTo(lang, name)).And.NotContain(FellTo(lang, MonsterNames.DisplayIn(lang, foes[0])));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task TheStory_OfAPoisonOrABleeding_NamesTheWounds(string lang)
    {
        // the whole fight: the poison of the hero's own counter runs before the first turn
        var hero = Dying();
        hero.Poison = 50; hero.PoisonTurns = 5;
        var foes = Three();
        string text = await InSession(hero, lang, async () =>
        {
            var rig = NewRig(hero, null, null, new Random(7), "", "1");
            await rig.Engine.PlayerVsMonsters(hero, foes.ToList(), offerMonkEncounter: false);
            return Flat(rig.Text);
        });
        text.Should().Contain(FellTo(lang, Loc.GetIn(lang, "combat.dot_killer")));
        text.Should().NotContain(FellTo(lang, MonsterNames.DisplayIn(lang, foes[0])));
    }

    /// <summary>The news of the last penalties. No answer of today's death menu leads there, so the method is called.</summary>
    [Fact]
    public async Task TheNews_NamesTheFoeWhoseBlowKilled()
    {
        var foes = Three();
        var hero = Dying();
        hero.Name1 = hero.Name2 = "Newsworthy";
        int before = NewsSystem.Instance.ReadNews().Count;
        await InSession(hero, "en", async () =>
        {
            var rig = NewRig(hero, foes, null, new Random(7), "", "");
            rig.Call("BeginFightEvents", rig.Result);
            await Beat(rig, foes[1]);
            await rig.Run("ApplyDeathPenalties", rig.Result);
            return 0;
        });
        var lines = NewsSystem.Instance.ReadNews().Skip(before).Where(l => l.Contains("Newsworthy")).ToList();
        lines.Should().Contain(l => l.Contains(MonsterNames.DisplayIn("en", foes[1])));
        lines.Should().NotContain(l => l.Contains(MonsterNames.DisplayIn("en", foes[0])));
    }

    /// <summary>A blow outlived is not the one that killed: the first foe strikes, the hero gets up, the third kills.</summary>
    [Fact]
    public async Task ABlowThatWasOutlived_IsNotNamed()
    {
        var foes = Three();
        var (text, _, _) = await Fall("en", Dying(), "1", foes, async rig =>
        {
            await Beat(rig, foes[1]);
            rig.Hero.HP = 1;
            await Beat(rig, foes[2]);
        });
        text.Should().Contain(FellTo("en", MonsterNames.DisplayIn("en", foes[2])));
    }

    /// <summary>The corruption an Old God laid on the hero is the god's, as in an ally's death.</summary>
    [Fact]
    public async Task ACorruptionsTick_NamesTheGod()
    {
        var foe = new[] { Foe("Ogre") };
        var hero = Dying();
        hero.CorruptionStacks = 3;
        var (text, _, _) = await Fall("en", hero, "1", foe, rig => { rig.Call("ProcessCorruptionTick", hero, rig.Result); return Task.CompletedTask; });
        text.Should().Contain(FellTo("en", MonsterNames.DisplayIn("en", foe[0])));
    }

    [Fact]
    public async Task ASingleFoe_AndADeathWithNoBlowSeen_AreNamedAsBefore()
    {
        var foe = new[] { Foe("Ogre") };
        string name = MonsterNames.DisplayIn("en", foe[0]);
        (await Fall("en", Dying(), "1", foe, rig => Beat(rig, foe[0]))).text.Should().Contain(FellTo("en", name));
        (await Fall("en", Dying(), "1", foe, rig => { rig.Hero.HP = 0; return Task.CompletedTask; })).text.Should().Contain(FellTo("en", name));
    }

    // ---------------------------------------------------------------- the poison

    private static void Poisoned(Character c)
    {
        c.Poison = 30; c.PoisonTurns = 9;
        c.ActiveStatuses[StatusEffect.Poisoned] = 5;
        c.ActiveStatuses[StatusEffect.Bleeding] = 5;
        c.ActiveStatuses[StatusEffect.Burning] = 5;
    }

    private static void IsClean(Character c)
    {
        (c.Poison, c.PoisonTurns).Should().Be((0, 0));
        c.HasStatus(StatusEffect.Poisoned).Should().BeFalse();
        c.HasStatus(StatusEffect.Bleeding).Should().BeFalse();
        c.HasStatus(StatusEffect.Burning).Should().BeFalse();
    }

    /// <summary>Divine Intervention (1) and the paid return at the Temple (2).</summary>
    [Theory]
    [InlineData("1", 100)]
    [InlineData("2", 150)]
    public async Task AHeroBackFromDeath_IsNotPoisoned(string answer, long hp)
    {
        var foe = new[] { Foe("Ogre") };
        var hero = Dying();
        var (_, back, _) = await Fall("en", hero, answer, foe, rig => { Poisoned(hero); hero.HP = 0; return Task.CompletedTask; });
        back.HP.Should().Be(hp, "the health a return gives is as before");
        IsClean(back);
    }

    /// <summary>The menu's other two ways: the fate accepted (the last row) and the bargain with death.</summary>
    [Theory]
    [InlineData(0L, "3", false)]
    [InlineData(600L, "3", true)]
    [InlineData(600L, "4", false)]
    public async Task AHeroWhoAcceptsTheFate_OrBargains_IsNotPoisoned(long darkness, string answer, bool bargain)
    {
        var foe = new[] { Foe("Ogre") };
        var hero = Dying();
        hero.Level = 20; hero.Darkness = darkness;
        var (text, back, _) = await Fall("en", hero, answer, foe, rig => { Poisoned(hero); hero.HP = 0; return Task.CompletedTask; });
        text.Contains(Loc.GetIn("en", "combat.accept_fate")).Should().Be(!bargain);
        text.Contains(Loc.GetIn("en", "combat.cold_presence")).Should().Be(bargain);
        back.HP.Should().BeGreaterThan(0);
        IsClean(back);
    }

    /// <summary>A good status is not taken: only what goes on hurting is.</summary>
    [Fact]
    public async Task AHeroBackFromDeath_KeepsARegeneration()
    {
        var foe = new[] { Foe("Ogre") };
        var hero = Dying();
        hero.ActiveStatuses[StatusEffect.Regenerating] = 4;
        var (_, back, _) = await Fall("en", hero, "1", foe, rig => { hero.HP = 0; return Task.CompletedTask; });
        back.HasStatus(StatusEffect.Regenerating).Should().BeTrue();
    }

    [Fact]
    public async Task ATeammateBroughtBackAtTheTeamCorner_IsNotPoisoned()
    {
        var dead = TeamCornerRig.Npc("npc-1324-back", "Fallen", "Backers", level: 1, dead: true);
        Poisoned(dead);
        NPCSpawnSystem.Instance.ActiveNPCs.Add(dead);
        try
        {
            var hero = TeamCornerRig.Hero(team: "Backers", gold: 10000);
            await new TeamCornerRig(hero, new[] { "fallen", "y", "" }).Run("ResurrectTeammate");
            dead.HP.Should().Be(50);
            hero.Gold.Should().Be(9000);
            IsClean(dead);
        }
        finally { NPCSpawnSystem.Instance.ActiveNPCs.RemoveAll(n => n.ID == "npc-1324-back"); }
    }

    [Fact]
    public async Task APartnerBroughtBackAtHome_IsNotPoisoned()
    {
        var dead = TeamCornerRig.Npc("npc-1324-home", "Beloved", "", level: 1, dead: true);
        Poisoned(dead);
        var spouses = RomanceTracker.Instance.Spouses;
        var spouse = new Spouse { NPCId = dead.ID, NPCName = dead.Name2 };
        NPCSpawnSystem.Instance.ActiveNPCs.Add(dead);
        spouses.Add(spouse);
        try
        {
            var hero = TeamCornerRig.Hero(gold: 10000);
            var home = new HomeLocation();
            var term = new TerminalEmulator(new LineStream(new[] { "1", "", "" }), new MemoryStream());
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(home, term);
            typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(home, hero);
            await (Task)typeof(HomeLocation).GetMethod("ResurrectAlly", F)!.Invoke(home, null)!;
            dead.HP.Should().Be(50);
            IsClean(dead);
        }
        finally
        {
            spouses.Remove(spouse);
            NPCSpawnSystem.Instance.ActiveNPCs.RemoveAll(n => n.ID == "npc-1324-home");
        }
    }

    /// <summary>The world's own return of the dead after some hours.</summary>
    [Fact]
    public void ANpcTheWorldBringsBack_IsNotPoisoned()
    {
        var active = NPCSpawnSystem.Instance.ActiveNPCs;
        var dead = TeamCornerRig.Npc("npc-1324-world", "Returner", "", level: 5, dead: true);
        Poisoned(dead);
        active.Add(dead);
        try
        {
            var sim = new WorldSimulator();
            var timers = (Dictionary<string, int>)typeof(WorldSimulator).GetField("deadNPCRespawnTimers", F)!.GetValue(sim)!;
            timers[dead.Id ?? dead.Name] = 1;
            typeof(WorldSimulator).GetMethod("ProcessNPCRespawns", F)!.Invoke(sim, null);
            dead.HP.Should().Be(dead.MaxHP);
            dead.IsDead.Should().BeFalse();
            IsClean(dead);
        }
        finally { active.RemoveAll(n => n.ID == "npc-1324-world"); }
    }

    /// <summary>A death outside a fight online: the free return, and the one that takes a life.</summary>
    [Theory]
    [InlineData(false, 200, 1)]
    [InlineData(true, 100, 0)]
    public async Task AnOnlineReturnOutsideAFight_IsNotPoisoned(bool permadeath, long hp, int livesLeft)
    {
        var hero = Dying(0);
        Poisoned(hero);
        await InSession(hero, "en", async () =>
        {
            GameConfig.OnlinePermadeathEnabled = permadeath;
            (await PermadeathHelper.HandleOnlineDeath(hero, new TerminalEmulator(new MemoryStream(), new MemoryStream()), "an unknown end"))
                .Should().BeTrue();
            return 0;
        });
        (hero.HP, hero.Resurrections).Should().Be((hp, livesLeft));
        IsClean(hero);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("zh")]
    public void TheEulogy_OfADeathByWounds_IsInTheReadersLanguage(string lang) =>
        Flat(PermadeathHelper.EulogyBroadcast(lang, "Tester", 5, CharacterClass.Warrior, Loc.GetIn("en", "combat.dot_killer")))
            .Should().Contain(Loc.GetIn(lang, "combat.dot_killer"));
}
