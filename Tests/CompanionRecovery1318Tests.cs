using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

// Reuse the isolated story-system instances and scratch file and SQL save backends.
public partial class CA140Carries
{
    private static Companion RecoveryMember(CompanionId id = CompanionId.Mira)
    {
        var system = CompanionSystem.Instance;
        var member = system.GetCompanion(id)!;
        member.IsRecruited = true;
        member.Level = 25;
        member.Experience = GameConfig.GetExperienceForLevel(26) - 1;
        member.BaseStats.HP = 600;
        member.BaseStats.MagicPower = 83;
        member.Wisdom = 70;
        member.HealingPotions = 2;
        member.ManaPotions = 4;
        Assert.True(system.ActivateCompanion(id));
        return member;
    }

    private static Character Rebuilt(CompanionId id = CompanionId.Mira) =>
        CompanionSystem.Instance.GetCompanionsAsCharacters().Single(c => c.CompanionId == id);

    private static Character RecoveryLeader() => new()
    {
        Name1 = "Leader", Name2 = "Leader", Class = CharacterClass.Warrior, AI = CharacterAI.Human,
        Race = CharacterRace.Human, Level = 25, HP = 500, BaseMaxHP = 500, MaxHP = 500,
        CombatSpeed = CombatSpeed.Instant, SmokeBombs = 1, Stamina = 100, AutoLevelUp = false
    };

    private static TerminalEmulator RecoveryTerminal() =>
        new(new LineStream(Enumerable.Repeat("", 100)), new MemoryStream());

    private static DungeonLocation RecoveryRoom(Character leader, params Character[] team)
    {
        var room = new DungeonLocation();
        typeof(BaseLocation).GetField("terminal", INP)!.SetValue(room, RecoveryTerminal());
        typeof(BaseLocation).GetField("currentPlayer", INP)!.SetValue(room, leader);
        room.teammates.AddRange(team);
        return room;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void StaleVitals1318_AbsentOrFallenCompanionsKeepTheirLastRecordedHealthAndMana(bool recruited, bool dead)
    {
        var system = CompanionSystem.Instance;
        var member = RecoveryMember();
        var wrapper = Rebuilt();
        wrapper.HP = 75;
        wrapper.Mana = 19;
        system.SyncCompanionVitals(wrapper);
        member.IsRecruited = recruited;
        member.IsDead = dead;
        wrapper.HP = 95;
        wrapper.Mana = 35;
        system.SyncCompanionVitals(wrapper);
        Assert.Equal(75, system.GetCompanionHP(member.Id));
        Assert.Equal(19, member.CurrentMana);
    }

    [Theory]
    [InlineData("RestInRoom", 4, true)]
    [InlineData("RestInRoom", 4, false)]
    [InlineData("RestSpotEncounter", 3, true)]
    [InlineData("RestSpotEncounter", 3, false)]
    public async Task Recovery1318_RestUpdatesJournalAndPartyOnce(string action, int divisor, bool nearFull)
    {
        FreshProcess();
        var system = CompanionSystem.Instance;
        var member = RecoveryMember();
        RecoveryMember(CompanionId.Melodia);
        var ally = Rebuilt();
        var waiting = Rebuilt(CompanionId.Melodia);
        waiting.WaitingAt = new WaitMark(6, "camp");
        waiting.HP = 1;
        system.SyncCompanionState(waiting);
        ally.HP = nearFull ? ally.MaxHP - 1 : 1;
        ally.Mana = nearFull ? ally.MaxMana - 1 : 1;
        system.SyncCompanionState(ally);
        long hp = Math.Min(ally.HP + ally.MaxHP / divisor, ally.MaxHP);
        long mana = Math.Min(ally.Mana + ally.MaxMana / divisor, ally.MaxMana);
        var room = RecoveryRoom(RecoveryLeader(), ally, waiting);
        var prior = Pacing.Disabled;
        try
        {
            Pacing.Disabled = true;
            await (Task)typeof(DungeonLocation).GetMethod(action, INP)!.Invoke(room, null)!;
            Assert.Equal(hp, system.GetCompanionHP(member.Id));
            Assert.Equal((hp, mana), (ally.HP, ally.Mana));
            Assert.True((bool)typeof(DungeonLocation).GetField("hasCampedThisFloor", INP)!.GetValue(room)!);
            await (Task)typeof(DungeonLocation).GetMethod("RestSpotEncounter", INP)!.Invoke(room, null)!;
            var again = Rebuilt();
            Assert.Equal((hp, mana), (again.HP, again.Mana));
            Assert.Equal((hp, mana), (ally.HP, ally.Mana));
            Assert.Equal(4, member.ManaPotions);
            Assert.Equal(1, Rebuilt(CompanionId.Melodia).HP);
            Assert.Equal(0, Rebuilt(CompanionId.Melodia).Mana);
        }
        finally { Pacing.Disabled = prior; }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 900)]
    [InlineData(true, 900)]
    public async Task Recovery1318_SaveLoadAndInnKeepInjuryManaAndStock(bool online, long mana)
    {
        using var writer = HistoryLogin(online);
        var member = RecoveryMember();
        var reserve = RecoveryMember(CompanionId.Melodia);
        var fallen = RecoveryMember(CompanionId.Aldric);
        var ally = Rebuilt();
        Assert.True(ally.MaxMana >= mana);
        ally.HP -= 128;
        ally.Mana = mana;
        ally.ManaPotions = 0;
        ally.Healing = 1;
        var system = CompanionSystem.Instance;
        system.SyncCompanionState(ally);
        var other = Rebuilt(reserve.Id);
        other.Mana = 0;
        other.HP = 31;
        system.SyncCompanionState(other);
        Assert.True(system.DeactivateCompanion(reserve.Id));
        fallen.IsDead = true;
        var data = SaveOf(SaveSystem.Instance.SerializeStorySystemsPublic());
        ISaveBackend backend = online ? new SqlSaveBackend(DbPath) : FileBackend();
        Assert.True(await backend.WriteGameData(PlayerName, data));
        using var reader = HistoryLogin(online);
        var loaded = await backend.ReadGameData(PlayerName);
        SaveSystem.Instance.RestoreStorySystems(loaded!.StorySystems);
        system = CompanionSystem.Instance;
        var actual = Assert.Single(system.GetCompanionsAsCharacters());
        Assert.Equal((ally.HP, mana, 0L, 1L, ally.Level), (actual.HP, actual.Mana, actual.ManaPotions, actual.Healing, actual.Level));
        var inn = (Character)typeof(InnLocation).GetMethod("CreateCompanionCharacterWrapper", INP)!
            .Invoke(new InnLocation(), new object[] { system.GetCompanion(member.Id)! })!;
        Assert.Equal((ally.HP, mana), (inn.HP, inn.Mana));
        Assert.True(system.GetCompanion(fallen.Id)!.IsDead);
        Assert.Equal(1, system.RestoreAllPartyHP(RecoveryLeader()));
        Assert.Equal(0, system.RestoreAllPartyHP(RecoveryLeader()));
        Assert.Equal(Rebuilt().MaxMana, Rebuilt().Mana);
        Assert.True(system.ActivateCompanion(reserve.Id));
        var returned = Rebuilt(reserve.Id);
        Assert.Equal((31L, 0L), (returned.HP, returned.Mana));
    }

    [Fact]
    public void Recovery1318_LegacySaveAndDownedOrOutOfRangeValues()
    {
        FreshProcess();
        var member = RecoveryMember();
        var system = CompanionSystem.Instance;
        var state = system.Serialize();
        var saved = state.CompanionStates.Single(c => c.Id == member.Id);
        Assert.Null(saved.CurrentHP);
        Assert.Null(saved.CurrentMana);
        var ally = Rebuilt();
        ally.HP = 13;
        ally.Mana = 0;
        system.SyncCompanionState(ally);
        system.Deserialize(state);
        Assert.Equal(Rebuilt().MaxHP, Rebuilt().HP);
        Assert.Equal(415, Rebuilt().Mana);
        saved.CurrentHP = 0;
        saved.CurrentMana = long.MaxValue;
        system.Deserialize(state);
        Assert.Equal(Rebuilt().MaxHP / 2, Rebuilt().HP);
        Assert.Equal(Rebuilt().MaxMana, Rebuilt().Mana);
        saved.CurrentHP = int.MaxValue;
        saved.CurrentMana = -10;
        system.Deserialize(state);
        Assert.Equal(Rebuilt().MaxHP, Rebuilt().HP);
        Assert.Equal(0, Rebuilt().Mana);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(4, 3)]
    [InlineData(0, 0)]
    public async Task Recovery1318_LastAndPartialPotionUseThenRestock(int supply, int left)
    {
        FreshProcess();
        var member = RecoveryMember();
        member.ManaPotions = supply;
        var ally = Rebuilt();
        ally.Mana = ally.MaxMana - 1;
        var engine = new CombatEngine(RecoveryTerminal());
        var prior = Pacing.Disabled;
        try
        {
            Pacing.Disabled = true;
            var result = new CombatResult { Player = RecoveryLeader(), CombatLog = new() };
            bool used = await (Task<bool>)typeof(CombatEngine).GetMethod("TeammateUseManaPotion", INP)!
                .Invoke(engine, new object[] { ally, result })!;
            Assert.Equal(supply > 0, used);
            Assert.Equal(left, member.ManaPotions);
            Assert.Equal(left, Rebuilt().ManaPotions);
            if (used) Assert.Equal(ally.MaxMana, Rebuilt().Mana);
            Assert.Equal(2, Rebuilt().Healing);
            CompanionSystem.Instance.RefillAllPartyPotions(result.Player);
            Assert.Equal(3 + member.Level / 3, Rebuilt().ManaPotions);
        }
        finally { Pacing.Disabled = prior; }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public async Task Recovery1318_FightThenRetreatKeepsActualManaAndSupply(int supply)
    {
        FreshProcess();
        var member = RecoveryMember();
        member.ManaPotions = supply;
        var ally = Rebuilt();
        ally.Mana = 0;
        ally.HP--;
        var leader = RecoveryLeader();
        var engine = new CombatEngine(new TerminalEmulator(new LineStream(new[] { "D", "R", "R", "R" },
            i => { if (i == 1) ally.Mana -= 7; }), new MemoryStream()));
        engine.SeedRandomForTests(121);
        var enemies = new List<Monster> { new() { Name = "Sewer Rat", Level = 1, HP = 10000, MaxHP = 10000, Strength = 1 } };
        var prior = Pacing.Disabled;
        try
        {
            Pacing.Disabled = true;
            var fight = await engine.PlayerVsMonsters(leader, enemies, new List<Character> { ally }, offerMonkEncounter: false);
            Assert.Equal(CombatOutcome.PlayerEscaped, fight.Outcome);
            Assert.True(ally.ManaPotions < supply);
            Assert.Equal(supply == 1, ally.ManaPotions == 0);
            var rebuilt = Rebuilt();
            Assert.Equal((ally.HP, ally.Mana, ally.ManaPotions), (rebuilt.HP, rebuilt.Mana, rebuilt.ManaPotions));
        }
        finally { Pacing.Disabled = prior; }
    }

    [Theory]
    [InlineData("feature", 900)]
    [InlineData("chest", 0)]
    [InlineData("boss", 1)]
    [InlineData("combat", 900)]
    public void Recovery1318_AwardOnceUpdatesLevelAndHistory(string path, long mana)
    {
        FreshProcess();
        var member = RecoveryMember();
        var system = CompanionSystem.Instance;
        var ally = Rebuilt();
        var leader = RecoveryLeader();
        var follower = RecoveryLeader();
        follower.RemoteTerminal = RecoveryTerminal();
        var room = RecoveryRoom(leader, ally, follower);
        ally.Mana = mana;
        ally.HP -= 77;
        long start = member.Experience;
        const long xp = 2405;
        if (path == "feature")
        {
            var feature = new RoomFeature("Pool", "Records", FeatureInteraction.Examine);
            leader.Experience += xp;
            typeof(DungeonLocation).GetMethod("SplitFeatureOutcome", INP)!
                .Invoke(room, new object[] { leader, feature, new FeatureOutcome { ExperienceGained = xp } });
        }
        else if (path == "combat")
        {
            var engine = new CombatEngine(RecoveryTerminal());
            typeof(CombatEngine).GetField("currentPlayer", INP)!.SetValue(engine, leader);
            typeof(CombatEngine).GetMethod("DistributeTeamSlotXP", INP)!
                .Invoke(engine, new object[] { leader, new List<Character> { ally }, xp, RecoveryTerminal(), new[] { 50, 50, 0, 0, 0 } });
            system.SyncCompanionLevelToWrappers(room.teammates);
        }
        else
        {
            string source = path == "boss" ? "dungeon.reward_src_boss_defeated" : "dungeon.reward_src_treasure_chest";
            typeof(DungeonLocation).GetMethod("AwardDungeonReward", INP)!
                .Invoke(room, new object[] { xp, 0L, source, path == "boss" });
        }
        Assert.Equal(start + (path == "combat" ? xp / 2 : xp * 3 / 4), member.Experience);
        Assert.Equal(26, member.Level);
        Assert.Equal(member.Level, ally.Level);
        Assert.Equal(77, ally.MaxHP - ally.HP);
        Assert.Equal(mana, ally.Mana);
        var next = Rebuilt();
        Assert.Equal((ally.MaxHP, ally.HP, ally.MaxMana, mana), (next.MaxHP, next.HP, next.MaxMana, next.Mana));
        system.SyncCompanionLevelToWrappers(room.teammates);
        Assert.Equal(77, ally.MaxHP - ally.HP);
        Assert.Equal(mana, ally.Mana);
        var entry = Assert.Single(member.History);
        Assert.Equal(1, entry.LoyaltyChange);
        var key = path is "combat" or "boss" ? "companion.history_level_combat" : "companion.history_level_travel";
        Assert.Equal(Loc.GetIn("en", key), entry.Description);
        var previous = GameConfig.Language;
        try
        {
            foreach (var lang in new[] { "en", "hu", "fr", "es", "it", "zh" })
            {
                GameConfig.Language = lang;
                var label = CompanionSystem.HistoryLabel(member, entry);
                Assert.Equal(Loc.GetIn(lang, key), label);
                Assert.True(UIHelper.VisibleLength(label) <= 55);
            }
        }
        finally { GameConfig.Language = previous; }
        Assert.Equal(1, system.LevelUpCompanion(member.Id, 1));
        Assert.Equal(Loc.GetIn("en", "companion.history_level_training"), member.History.Last().Description);
    }

    [Theory]
    [InlineData(CharacterClass.Cleric)]
    [InlineData(CharacterClass.Paladin)]
    public async Task Recovery1318_DivinePresencePersistsAndLeavesDownedAllyAlone(CharacterClass role)
    {
        FreshProcess();
        var system = CompanionSystem.Instance;
        var member = RecoveryMember();
        var second = RecoveryMember(CompanionId.Aldric);
        var ally = Rebuilt();
        var downed = Rebuilt(second.Id);
        ally.HP = 20;
        ally.Mana = 0;
        downed.HP = 0;
        downed.Lifecycle = AllyLifecycle.Downed;
        system.SyncCompanionState(ally);
        system.SyncCompanionHP(downed);
        var leader = RecoveryLeader();
        leader.Class = role;
        var party = new List<Character> { ally, downed };
        await (Task)typeof(FeatureInteractionSystem).GetMethod("ApplyClassSpecificBonus", INP)!
            .Invoke(FeatureInteractionSystem.Instance, new object[] { leader, 25, RecoveryTerminal(), new FeatureOutcome(), party })!;
        Assert.Equal(20 + ally.MaxHP / 4, ally.HP);
        Assert.Equal(ally.HP, system.GetCompanionHP(member.Id));
        Assert.Equal(ally.HP, Rebuilt().HP);
        Assert.Equal(0, Rebuilt().Mana);
        Assert.True(downed.IsDowned);
        Assert.Equal(0, downed.HP);
        Assert.Equal(0, system.GetCompanionHP(second.Id));
    }

    [Theory]
    [InlineData("1", 0)]
    [InlineData("0", 1)]
    public async Task Recovery1318_LeaderManaPotionOnlySpendsGiverStock(string choice, int remaining)
    {
        FreshProcess();
        var member = RecoveryMember();
        var ally = Rebuilt();
        var leader = RecoveryLeader();
        leader.ManaPotions = 1;
        var room = RecoveryRoom(leader, ally);
        var term = new TerminalEmulator(new LineStream(new[] { "1", choice }), new MemoryStream());
        typeof(BaseLocation).GetField("terminal", INP)!.SetValue(room, term);
        var prior = Pacing.Disabled;
        try
        {
            Pacing.Disabled = true;
            await (Task)typeof(DungeonLocation).GetMethod("GiveManaPotsToTeammate", INP)!
                .Invoke(room, new object[] { leader, room.teammates })!;
            Assert.Equal(remaining, leader.ManaPotions);
            Assert.Equal(remaining == 0, ally.Mana > 415);
            Assert.Equal(ally.Mana, Rebuilt().Mana);
            Assert.Equal(4, member.ManaPotions);
        }
        finally { Pacing.Disabled = prior; }
    }
}
