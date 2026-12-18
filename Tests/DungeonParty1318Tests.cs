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
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PartySurvival133Harness;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class DungeonParty1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Team = "Dungeon Scouts 1318";
    private readonly bool pacing = Pacing.Disabled;
    private readonly Character? previousHero = GameEngine.Instance.CurrentPlayer;
    private readonly List<string> previousNpcs = GameEngine.Instance.DungeonPartyNPCIds;
    private readonly List<string> previousPlayers = GameEngine.Instance.DungeonPartyPlayerNames;
    private readonly DungeonLocation dungeon = new();
    private readonly Character hero = TeamCornerRig.Hero(team: Team);

    public DungeonParty1318Tests()
    {
        Pacing.Disabled = true;
        GameEngine.Instance.CurrentPlayer = hero;
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(dungeon, hero);
    }

    public void Dispose()
    {
        Pacing.Disabled = pacing;
        GameEngine.Instance.CurrentPlayer = previousHero;
        GameEngine.Instance.SetDungeonPartyNPCs(previousNpcs);
        GameEngine.Instance.SetDungeonPartyPlayers(previousPlayers);
    }

    private async Task<string> Screen(string method, string[] lines, object? argument = null, Action<int>? before = null)
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(lines, before), output);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, term);
        var run = typeof(DungeonLocation).GetMethod(method, Private)!;
        await (Task)run.Invoke(dungeon, argument == null ? null : new[] { argument })!;
        term.StreamWriterInternal!.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "");
    }

    private Task<string> Join(NPC npc, Action<int>? before = null) =>
        Screen("AddTeammateToParty", new[] { "1", "y" }, new List<NPC> { npc }, before);

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task TemporaryBeast_CannotReceiveGearThroughThePartyMenu(string lang)
    {
        using var scope = Loc.RenderLanguage(lang);
        var wolf = UsurperRemake.Data.BeastData.BuildCombatWrapper(
            UsurperRemake.Data.BeastData.GetById("dire_wolf")!, 25, "Wolf");
        dungeon.teammates.Add(wolf);
        var view = await Screen("ManagePartyInDungeon", new[] { "1", "Q", "Q" });
        var refusal = Loc.Get("dungeon.beast_cannot_equip");
        view.Should().Contain(refusal);
        refusal.Length.Should().BeLessOrEqualTo(79);
    }

    private static NPC Sage(int level = 20) => TeamCornerRig.Npc("dungeon_1318_sage", "Sage", Team, level);

    [Theory]
    [InlineData("en", 4)]
    [InlineData("en", 3)]
    [InlineData("hu", 4)]
    [InlineData("hu", 3)]
    public async Task Rejoin_NamesWaitingAlliesAndExplainsOtherAbsencesEvenAtCapacity(string lang, int present)
    {
        var first = TeamCornerRig.Npc("return_first", "Celia", Team);
        var waiting = TeamCornerRig.Npc("return_waiting", "Bartholomew Thistlewood", Team);
        var dead = TeamCornerRig.Npc("return_dead", "Anwen", Team, dead: true);
        var jailed = TeamCornerRig.Npc("return_jailed", "Cordelia Hawthorne", Team);
        jailed.DaysInPrison = 2;
        var crew = new[] { first, waiting, dead, jailed };
        var saved = crew.Select(n => n.ID).Concat(new[] { waiting.ID, "return_missing" }).ToList();
        var live = NPCSpawnSystem.Instance.ActiveNPCs;
        string language = GameConfig.Language;
        try
        {
            GameConfig.Language = lang;
            live.AddRange(crew);
            GameEngine.Instance.SetDungeonPartyNPCs(saved);
            for (int i = 0; i < present; i++)
                dungeon.teammates.Add(new Character { Name1 = $"Companion {i}", IsCompanion = true, HP = 20 });

            using var output = new MemoryStream();
            var term = new TerminalEmulator(new MemoryStream(), output);
            typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, term);
            var restore = typeof(DungeonLocation).GetMethod("RestoreNPCTeammates", Private)!;
            await (Task)restore.Invoke(dungeon, new[] { term })!;
            term.StreamWriterInternal!.Flush();
            string text = Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "");
            foreach (var row in text.Replace("\r", "").Split('\n'))
                row.Length.Should().BeLessOrEqualTo(79, row);
            text = Regex.Replace(text, @"\s+", " ");
            text.Should().Contain(Loc.Get("dungeon.teammate_dead", dead.DisplayName))
                .And.Contain(Loc.Get("dungeon.teammate_arrested", jailed.DisplayName))
                .And.NotContain(Loc.Get("dungeon.allies_skipped", dead.DisplayName, 4))
                .And.NotContain(Loc.Get("dungeon.allies_skipped", jailed.DisplayName, 4))
                .And.NotContain("return_missing").And.NotContain("ally/allies");
            text.Split(Loc.Get("dungeon.allies_skipped", waiting.DisplayName, 4)).Length.Should().Be(2);
            text.Split(Loc.Get("dungeon.use_party_management")).Length.Should().Be(2);
            if (present == 3)
            {
                text.Should().Contain(Loc.Get("dungeon.allies_rejoin", 1))
                    .And.NotContain(Loc.Get("dungeon.allies_skipped", first.DisplayName, 4));
                dungeon.teammates.Should().Contain(first);
            }
            else
                text.Should().Contain(Loc.Get("dungeon.allies_skipped", first.DisplayName, 4));
            dungeon.teammates.Should().HaveCount(4).And.NotContain(waiting);
            GameEngine.Instance.DungeonPartyNPCIds.Should().Equal(saved);
        }
        finally
        {
            GameConfig.Language = language;
            foreach (var npc in crew) live.Remove(npc);
        }
    }

    [Theory]
    [InlineData(true, 0, 400, 190, 1000, false)] // cover alone brings a 750 hit down to 210
    [InlineData(false, 1000, 400, 25, 625, false)]   // link alone leaves 375 for the hero
    [InlineData(true, 1000, 106, 1, 895, false)]     // one HP left without a sacrifice
    [InlineData(true, 1000, 105, 1, 895, true)]     // the remaining 105 is lethal
    [InlineData(true, 51, 160, 1, 1, true)]       // a wounded caster can only take 50
    [InlineData(false, 0, 400, 1, 1000, true)]
    public async Task Sacrifice_OnlyWhenTheHitIsLethalAfterCoverAndLink(
        bool covered, int linkHP, int hp, int remaining, int casterHP, bool lethal)
    {
        var aldric = FreshCompanion(loyalty: 100);
        try
        {
            var owner = Hero(hp: 1000, potions: 0);
            owner.HP = hp;
            owner.ArmPow = aldric.ArmPow = 350;
            var caster = Ally("Sage", 1000, 1000);
            if (linkHP > 0)
            {
                caster.HP = linkHP;
                owner.EmpathicLinkCaster = caster;
                owner.EmpathicLinkRounds = 2;
            }
            var wolf = Mob(str: 10000);
            wolf.TauntedBy = owner.DisplayName;
            wolf.TauntRoundsLeft = 2;
            wolf.TauntStickChance = 100;
            var fight = NewRig(owner, new[] { aldric, caster }, new[] { wolf }, script: Enters);
            var party = new CombatResult
            {
                Player = owner, Monsters = fight.Result.Monsters, Teammates = fight.Team, CurrentRound = 1,
                GuardFloor = 25, RoundGuard = covered ? aldric : null
            };

            await CallAsync(fight.Engine, "ProcessMonsterAction", wolf, owner, party, party.Monsters);

            Assert.Equal(lethal, CompanionSystem.Instance.GetCompanion(CompanionId.Aldric)!.IsDead);
            Assert.Equal(!lethal, fight.Team.Contains(aldric));
            Assert.Equal(remaining, owner.HP);
            Assert.Equal(casterHP, caster.HP);
        }
        finally { RestoreSilence(); }
    }

    [Theory]
    [InlineData(3, false, false, false, 1)]
    [InlineData(0, false, false, false, 0)]
    [InlineData(3, true, false, false, 0)]
    [InlineData(3, false, true, false, 0)]
    [InlineData(3, false, false, true, 1)]
    public void RoomMilitia_TheSameFighterCountsOnceWithoutSpendingTheBuff(
        int fights, bool arrest, bool exhibition, bool present, int expected)
    {
        const int floor = 12;
        typeof(DungeonLocation).GetField("currentDungeonLevel", Private)!.SetValue(dungeon, floor);
        hero.SettlementBuffType = (int)SettlementBuffType.Militia;
        hero.SettlementBuffCombats = fights;
        hero.IsArrestCombat = arrest;
        hero.IsExhibitionCombat = exhibition;
        if (present) dungeon.teammates.Add(SettlementMilitia.Build(hero));
        var waiting = Ally();
        waiting.IsSettlementMilitia = true; // an absent fighter cannot block a reinforcement
        waiting.WaitingAt = new WaitMark(floor, "hall");
        dungeon.teammates.Add(waiting);
        var enemy = Mob(hp: 10000, str: 1000);

        dungeon.PrepareRoom(new[] { enemy });

        Assert.Equal(present ? 2 : 1, dungeon.teammates.Count);
        Assert.Equal(fights, hero.SettlementBuffCombats);
        var combatants = dungeon.teammates.Where(t => !t.IsWaiting).ToList();
        SettlementMilitia.JoinFight(hero, combatants);
        Assert.Equal(expected, combatants.Count);
        var (hp, attack) = DungeonBalance.RoomFactors(floor, expected);
        Assert.Equal((long)Math.Round(10000 * hp), enemy.MaxHP);
        Assert.Equal((long)Math.Round(1000 * attack), enemy.Strength);
    }

    [Theory]
    [InlineData("TryFightPlacedTarget", null)]
    [InlineData("RunChainBeat", "")]
    [InlineData("StrangersEncounter", "F")]
    [InlineData("StrangersEncounter", "P")]
    [InlineData("HarassedWomanEncounter", "H")]
    public async Task RoomFight_SpecialEncountersEnterCombatOnTheCurrentFloor(string method, string? choice)
    {
        const int floor = 22;
        typeof(DungeonLocation).GetField("currentDungeonLevel", Private)!.SetValue(dungeon, floor);
        typeof(DungeonLocation).GetField("dungeonRandom", Private)!.SetValue(dungeon, new Random(1318));
        hero.Gold = 0; // Choosing to pay starts the failed bribe fight.
        hero.HP = hero.MaxHP = hero.BaseMaxHP = 50000; // survive any Swift elite before the first prompt
        hero.Mental = 100;
        hero.HintsShown.Clear();
        var keys = choice == null ? new[] { "" } : new[] { choice, "" };
        var input = new LineStream(keys, i =>
        {
            if (i == keys.Length - 1) throw new IOException("first combat prompt");
        });
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, new TerminalEmulator(input, Stream.Null));
        object[] args = Array.Empty<object>();
        if (method == "TryFightPlacedTarget")
        {
            hero.Name2 = "DungeonTarget1318";
            var room = new DungeonRoom { Id = "hall" };
            var map = new DungeonFloor { Level = floor, CurrentRoomId = room.Id };
            map.Rooms.Add(room);
            typeof(DungeonLocation).GetField("currentFloor", Private)!.SetValue(dungeon, map);
            args = new object[] { room };
            var quest = new Quest { Id = "placed1318", Occupier = hero.Name2 };
            quest.Objectives.Add(new QuestObjective(QuestObjectiveType.KillBoss, "Hunt", 1, "ruffian", "Ruffian")
                { TargetFloor = floor });
            QuestSystem.AddQuestToDatabase(quest);
        }
        else if (method == "RunChainBeat")
            args = new object[] { hero, new Companion { Id = CompanionId.Lyris }, 1 };

        try
        {
            var action = typeof(DungeonLocation).GetMethod(method, Private)!;
            var end = await Assert.ThrowsAsync<IOException>(() => (Task)action.Invoke(dungeon, args)!);
            Assert.Equal("first combat prompt", end.Message);
            // Only monsters stamped with the actual room floor trigger the party hint.
            Assert.Contains(HintSystem.HINT_DUNGEON_PARTY, hero.HintsShown);
        }
        finally
        {
            if (method == "TryFightPlacedTarget") QuestSystem.RemovePlayerQuests(hero.Name2);
        }
    }

    [Theory]
    [InlineData(CombatOutcome.PlayerEscaped, false)]
    [InlineData(CombatOutcome.Victory, true)]
    public async Task Sacrifice_FreesTheSlotBeforeCombatEnds_AndKeepsTheMemorial(CombatOutcome outcome, bool second)
    {
        var aldric = FreshCompanion(loyalty: 100);
        var system = CompanionSystem.Instance;
        system.OnCompanionDeath += dungeon.RemoveFallenCompanion;
        try
        {
            var token = new Item { Name = "Keepsake" };
            var data = system.GetCompanion(CompanionId.Aldric)!;
            data.Inventory.Add(token);
            data.PersonalQuestStarted = true;
            dungeon.teammates.Add(aldric);
            if (second)
            {
                system.GetCompanion(CompanionId.Lyris)!.IsRecruited = true;
                system.ActivateCompanion(CompanionId.Lyris);
                dungeon.teammates.Add(system.GetCompanionsAsCharacters().Single(w => w.CompanionId == CompanionId.Lyris));
            }
            while (dungeon.teammates.Count < 4)
                dungeon.teammates.Add(TeamCornerRig.Npc($"guard_{dungeon.teammates.Count}", "Guard", Team));

            hero.HP = 10;
            var fight = NewRig(owner: hero, team: dungeon.teammates, script: Enters);
            fight.Team.Should().NotBeSameAs(dungeon.teammates);
            await CallAsync(fight.Engine, "CheckCompanionSacrifice", hero, 50, fight.Result);
            hero.HP.Should().Be(1);
            fight.Team.Should().NotContain(aldric);
            dungeon.teammates.Should().HaveCount(3).And.NotContain(aldric);

            fight.Result.Outcome = outcome;
            fight.Engine.ResolveDownedAtFightEnd(fight.Result);
            var healable = (List<Character>)typeof(DungeonLocation).GetMethod("GetAllPartyMembers", Private)!.Invoke(dungeon, null)!;
            healable.Should().NotContain(t => t.CompanionId == CompanionId.Aldric);
            healable.Count(t => t.CompanionId == CompanionId.Lyris).Should().Be(second ? 1 : 0);
            hero.Inventory.Count(i => i == token).Should().Be(1);
            var save = system.Serialize();
            save.ActiveCompanions.Should().NotContain(CompanionId.Aldric);
            save.FallenCompanions.Should().ContainSingle(f => f.CompanionId == CompanionId.Aldric);
            var state = save.CompanionStates.Single(c => c.Id == CompanionId.Aldric);
            state.IsDead.Should().BeTrue();
            state.IsActive.Should().BeFalse();
            state.PersonalQuestStarted.Should().BeTrue();
            state.Inventory.Should().BeEmpty();

            var sage = Sage();
            var live = NPCSpawnSystem.Instance.ActiveNPCs;
            live.Add(sage);
            try
            {
                var shown = await Screen("ManageTeam", new[] { "A", "1" });
                shown.Should().NotContain(Loc.Get("combat.injured")).And.Contain(Loc.Get("dungeon.npc_joins", sage.DisplayName));
                dungeon.teammates.Should().HaveCount(4).And.Contain(sage);
            }
            finally { live.Remove(sage); }
        }
        finally
        {
            system.OnCompanionDeath -= dungeon.RemoveFallenCompanion;
            RestoreSilence();
        }
    }

    [Fact]
    public async Task DownedCompanion_KeepsSlotAndRecovers()
    {
        var ally = FreshCompanion();
        var system = CompanionSystem.Instance;
        system.OnCompanionDeath += dungeon.RemoveFallenCompanion;
        try
        {
            dungeon.teammates.Add(ally);
            var fight = NewRig(team: dungeon.teammates);
            await Down(fight, ally);
            ally.IsDowned.Should().BeTrue();
            dungeon.teammates.Should().ContainSingle().Which.Should().BeSameAs(ally);
            fight.Engine.ResolveDownedAtFightEnd(fight.Result);
            ally.IsAlive.Should().BeTrue();
            dungeon.teammates.Should().Contain(ally);
        }
        finally
        {
            system.OnCompanionDeath -= dungeon.RemoveFallenCompanion;
            RestoreSilence();
        }
    }

    [Fact]
    public async Task EmptyRefresh_RemovesOnlyTheOldCompanion()
    {
        var previous = FreshCompanion();
        try
        {
            var sage = Sage();
            dungeon.teammates.AddRange(new[] { previous, sage });
            CompanionSystem.Instance.DeactivateCompanion(CompanionId.Aldric);
            var refresh = typeof(DungeonLocation).GetMethod("AddCompanionsToParty", Private)!;
            await (Task)refresh.Invoke(dungeon, new object[] { hero, new TerminalEmulator(new MemoryStream(), new MemoryStream()) })!;
            dungeon.teammates.Should().ContainSingle().Which.Should().BeSameAs(sage);
        }
        finally { RestoreSilence(); }
    }

    [Fact]
    public async Task MissingNpcIds_OnlyExcludeTheSameInstance()
    {
        var one = TeamCornerRig.Npc("", "Scout", Team);
        var two = TeamCornerRig.Npc("", "Lookout", Team);
        dungeon.teammates.Add(one);
        var live = NPCSpawnSystem.Instance.ActiveNPCs;
        live.AddRange(new[] { one, two });
        try
        {
            string shown = await Screen("ManageTeam", new[] { "A", "1" });
            shown.Should().Contain(Loc.Get("dungeon.npc_joins", two.DisplayName));
            await Screen("ManageTeam", new[] { "B" });
            dungeon.teammates.Should().Equal(one, two);
        }
        finally { live.Remove(one); live.Remove(two); }
    }

    [Fact]
    public async Task ReloadedNpc_OnlyTheWoundedPartyMemberAppears()
    {
        var held = Sage(30);
        var copy = TeamCornerRig.Reloaded(held);
        held.HP = 27;
        dungeon.teammates.Add(held);
        var live = NPCSpawnSystem.Instance.ActiveNPCs;
        live.Add(copy);
        try
        {
            string screen = await Screen("ManageTeam", new[] { "B" });
            screen.Should().Contain("27/100").And.NotContain("100/100");
            screen.Should().NotContain(Loc.Get("dungeon.fee_label", TeamBalanceSystem.Instance.CalculateEntryFee(hero, copy)));
        }
        finally { live.Remove(copy); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateNpc_NeverChargesOrAnnouncesAJoin(bool duringConfirmation)
    {
        var held = Sage(30);
        var copy = TeamCornerRig.Reloaded(held);
        long before = hero.Gold;
        long fee = TeamBalanceSystem.Instance.CalculateEntryFee(hero, copy);
        fee.Should().BePositive();
        if (!duringConfirmation) dungeon.teammates.Add(held);
        string screen = await Join(copy, line => { if (duringConfirmation && line == 1) dungeon.teammates.Add(held); });
        if (!duringConfirmation) screen.Should().NotContain(Loc.Get("dungeon.npc_demand_fee", fee));
        screen.Should().NotContain(Loc.Get("dungeon.npc_joins", copy.DisplayName)).And.NotContain(Loc.Get("dungeon.paid_fee", fee));
        hero.Gold.Should().Be(before);
        copy.CurrentLocation.Should().Be("Main Street");
        dungeon.teammates.Should().ContainSingle().Which.Should().BeSameAs(held);
    }

    [Fact]
    public async Task FreshHigherLevelNpc_PaysOnceAndKeepsPenalty()
    {
        var npc = Sage(30);
        long before = hero.Gold;
        long fee = TeamBalanceSystem.Instance.CalculateEntryFee(hero, npc);
        string shown = await Join(npc);
        shown.Should().Contain(Loc.Get("dungeon.paid_fee", fee)).And.Contain(Loc.Get("dungeon.xp_penalty_warning", 75));
        hero.Gold.Should().Be(before - fee);
        dungeon.teammates.Should().ContainSingle().Which.Should().BeSameAs(npc);
    }

    private static Character Follower() => new()
    {
        HP = 30, Name2 = "Follower", RemoteTerminal = new TerminalEmulator(new MemoryStream(), new MemoryStream())
    };

    [Theory]
    [InlineData("solo", false, 50)]
    [InlineData("waiting", false, 50)]
    [InlineData("fallen", false, 50)]
    [InlineData("companion", true, 33)]
    [InlineData("player", true, 50)]
    [InlineData("custom", false, 13)]
    public async Task NewAlly_ShowsCurrentShare_AndOnlyEarnedBonus(string party, bool bonus, int share)
    {
        var companion = new Character { IsCompanion = true, HP = 50, Level = 20 };
        switch (party)
        {
            case "player": dungeon.teammates.Add(Follower()); break;
            case "companion": dungeon.teammates.Add(companion); break;
            case "waiting": companion.WaitingAt = new WaitMark(6, "hall"); dungeon.teammates.Add(companion); break;
            case "fallen": companion.HP = 0; dungeon.teammates.Add(companion); break;
            case "custom": hero.TeamXPIsExplicit = true; hero.TeamXPPercent = new[] { 87, 13, 0, 0, 0 }; break;
        }
        var sage = Sage();
        string shown = await Join(sage);
        shown.Should().Contain(Loc.Get("dungeon.ally_xp_share", sage.DisplayName, share));
        shown.Contains(Loc.Get("dungeon.team_bonus")).Should().Be(bonus);
    }

    private sealed class FirstChoice : Random
    {
        public override int Next(int maxValue) => 0;
    }

    private DungeonRoom Route(bool cleared)
    {
        var floor = new DungeonFloor { Level = 6, CurrentRoomId = "hall", BossDefeated = true };
        var hall = new DungeonRoom { Id = "hall", Name = "Hall", IsExplored = true, IsCleared = true };
        var path = new DungeonRoom { Id = "path", Name = "Path", IsExplored = cleared, IsCleared = cleared };
        var stairs = new DungeonRoom { Id = "stairs", Name = "Stairs", IsExplored = true, IsCleared = true, HasStairsDown = true };
        hall.Exits[Direction.East] = new RoomExit(path.Id, "east");
        path.Exits[Direction.East] = new RoomExit(stairs.Id, "east");
        floor.Rooms.AddRange(new[] { hall, path, stairs });
        typeof(DungeonLocation).GetField("currentFloor", Private)!.SetValue(dungeon, floor);
        typeof(DungeonLocation).GetField("_companionCommentRng", Private)!.SetValue(dungeon, new FirstChoice());
        return hall;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectionsAndBacktracking_OnlyUseLivingPresentNpcSpeakers(bool mixed)
    {
        var hall = Route(false);
        dungeon.teammates.AddRange(new[] { Follower(), Follower() });
        if (mixed) dungeon.teammates.Add(Sage());
        for (int i = 0; i < 3; ++i)
        {
            var direction = await Screen("TryCompanionNavigationComment", Array.Empty<string>(), hall);
            var backtrack = await Screen("TryCompanionBacktrackComment", Array.Empty<string>());
            foreach (var text in new[] { direction, backtrack })
            {
                if (mixed) text.Should().Contain("Sage").And.NotContain("Follower");
                else text.Should().BeEmpty();
            }
        }
    }

    [Fact]
    public async Task AbsentAndIneligibleTeammates_CannotGiveDirections()
    {
        var hall = Route(false);
        var waiting = Sage();
        waiting.WaitingAt = new WaitMark(6, "elsewhere");
        dungeon.teammates.AddRange(new Character[]
        {
            waiting, new NPC { HP = 0 }, new Character { HP = 10, IsEcho = true }, new Character { HP = 10, IsPet = true }
        });
        (await Screen("TryCompanionNavigationComment", Array.Empty<string>(), hall)).Should().BeEmpty();
        (await Screen("TryCompanionBacktrackComment", Array.Empty<string>())).Should().BeEmpty();
    }

    private DungeonRoom Outpost(bool known = true, bool spent = false)
    {
        var hall = Route(true);
        var floor = (DungeonFloor)typeof(DungeonLocation).GetField("currentFloor", Private)!.GetValue(dungeon)!;
        floor.Level = 10;
        var room = new DungeonRoom
        {
            Type = RoomType.Settlement, Id = "forge", Name = "Forge", IsExplored = known,
            IsCleared = true, HasEvent = true, EventType = DungeonEventType.Settlement, EventCompleted = spent
        };
        hall.Exits[Direction.North] = new RoomExit(room.Id, "north");
        floor.Rooms.Add(room);
        return room;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task Guide_WalksToAKnownSettlementWithoutSpendingTheEvent(string language)
    {
        var old = GameConfig.Language;
        try
        {
            GameConfig.Language = language;
            var forge = Outpost();
            string text = await Screen("ShowDungeonNavigator", new[] { "O" });
            text.Should().Contain($"[O] {Loc.Get("dungeon.nav_outpost")} - Forge, {Loc.Get("dungeon.nav_room_away", 1)}");
            text.Should().Contain(Loc.Get("dungeon.nav_rooms_away", 2));
            if (language == "en") text.Should().Contain("1 room away").And.NotContain("1 rooms away");
            dungeon.CurrentRoom.Should().BeSameAs(forge);
            forge.EventCompleted.Should().BeFalse();
        }
        finally { GameConfig.Language = old; }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Guide_HidesTheOutpostShortcutForUndiscoveredAndSpentEvents(bool known, bool spent)
    {
        Outpost(known, spent);
        var shown = await Screen("ShowDungeonNavigator", new[] { "" });
        shown.Should().NotContain("[O]");
        dungeon.CurrentRoom!.Id.Should().Be("hall");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Guide_EmptyRouteListDistinguishesACompleteFloor(bool cleared)
    {
        Route(cleared);
        var floor = (DungeonFloor)typeof(DungeonLocation).GetField("currentFloor", Private)!.GetValue(dungeon)!;
        floor.CurrentRoomId = "stairs";
        var shown = await Screen("ShowDungeonNavigator", new[] { "" });
        shown.Contains(Loc.Get("dungeon.floor_cleared")).Should().Be(cleared);
        shown.Contains(Loc.Get("dungeon.no_known_destinations")).Should().Be(!cleared);
    }

    [Fact]
    public async Task GuidedSteps_SkipBacktracking_ManualCommentsDoNotRepeat()
    {
        Route(true);
        dungeon.teammates.Add(new Character { IsCompanion = true, CompanionId = CompanionId.Lyris, HP = 50, Name2 = "Lyris" });
        var guided = await Screen("ShowDungeonNavigator", new[] { "S" });
        dungeon.CurrentRoom!.Id.Should().Be("stairs");
        guided.Should().NotContain("Lyris");
        var first = await Screen("MoveToRoom", Array.Empty<string>(), "path");
        var second = await Screen("MoveToRoom", Array.Empty<string>(), "stairs");
        first.Should().Contain(Loc.Get("companion.backtrack.lyris.0"));
        second.Should().Contain(Loc.Get("companion.backtrack.lyris.1"));
    }
}
