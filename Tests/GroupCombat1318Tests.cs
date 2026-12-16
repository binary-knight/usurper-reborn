using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public partial class GroupCombat1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly MudServer? oldServer = MudServer.Instance;
    private readonly GroupSystem? oldGroups = GroupSystem.Instance;
    private readonly SessionContext? oldContext = SessionContext.Current;
    private readonly bool oldPacing = Pacing.Disabled;
    private readonly GroupSystem groups = new();
    private readonly DungeonGroup group;
    private readonly PlayerSession lead, actor, observer;
    private readonly Character follower;
    private readonly CombatEngine engine;
    private readonly CombatResult result;
    private readonly MemoryStream leaderScreen = new();
    private readonly Screen screen = new();
    private readonly Input input = new();

    public GroupCombat1318Tests()
    {
        // Only the in-memory session directory and queues. No listener, network or database.
        var server = new MudServer(0, ":memory:");
        group = groups.CreateGroup("captain");
        group.IsInDungeon = true;
        PlayerSession Member(string user, string lang, TerminalEmulator term)
        {
            var session = new PlayerSession(user, "Web", null!, Stream.Null, null!, server, default);
            server.ActiveSessions[user] = session;
            typeof(PlayerSession).GetProperty("Context")!.SetValue(session,
                new SessionContext
                {
                    Username = user, Language = lang, Terminal = term,
                    // Normal sessions create this before the equipment check at a loot offer.
                    Alignment = new AlignmentSystem()
                });
            term.MessageSource = () => session.IncomingMessages.TryDequeue(out var msg) ? msg : null;
            if (!group.IsLeader(user))
            {
                session.IsGroupFollower = true;
                groups.AddMember(group, user);
            }
            return session;
        }
        lead = Member("captain", "en", new TerminalEmulator(Stream.Null, leaderScreen));
        actor = Member("scout", "hu", new TerminalEmulator(input, screen));
        observer = Member("healer", "fr", new TerminalEmulator(Stream.Null, Stream.Null));
        SessionContext.Current = lead.Context;
        Pacing.Disabled = true;
        Character Hero(PlayerSession session) => new()
        {
            Name1 = session.Username, Name2 = session.Username, AI = CharacterAI.Human,
            Class = CharacterClass.Warrior, Level = 20, HP = 310, MaxHP = 400, Mental = 80,
            GroupPlayerUsername = session.Username, CombatSpeed = CombatSpeed.Instant,
            RemoteTerminal = session == lead ? null : session.Context!.Terminal,
            CombatInputChannel = Channel.CreateBounded<string>(1)
        };
        follower = Hero(actor);
        result = new CombatResult
        {
            Player = Hero(lead), Teammates = new List<Character> { follower, Hero(observer) },
            Monsters = new List<Monster> { new() { Name = "Ogre", Level = 20, HP = 1000, MaxHP = 1000, IsActive = true } }
        };
        engine = new CombatEngine(lead.Context!.Terminal);
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(engine, result.Player);
        typeof(CombatEngine).GetField("currentTeammates", Private)!.SetValue(engine, result.Teammates);
    }

    public void Dispose()
    {
        input.Lines.Writer.TryComplete();
        follower.CombatInputChannel?.Writer.TryComplete();
        SessionContext.Current = oldContext;
        typeof(GroupSystem).GetProperty("Instance")!.SetValue(null, oldGroups);
        typeof(MudServer).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, oldServer);
        Pacing.Disabled = oldPacing;
    }

    private sealed class Input : MemoryStream
    {
        public readonly Channel<string> Lines = Channel.CreateUnbounded<string>();
        public readonly TaskCompletionSource ReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource ReadAfterEnter = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool enter;
        public bool Cancelled;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            try
            {
                ReadStarted.TrySetResult();
                if (enter) ReadAfterEnter.TrySetResult();
                string line = await Lines.Reader.ReadAsync(token);
                enter = line.Length == 0;
                return Encoding.UTF8.GetBytes(line + "\n", buffer.Span);
            }
            catch (OperationCanceledException) { Cancelled = true; throw; }
        }
    }

    private static string Plain(MemoryStream output) => UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");

    private sealed class Screen : MemoryStream
    {
        public Action<string>? OnWrite;
        public override void Write(byte[] buffer, int offset, int count)
        {
            base.Write(buffer, offset, count);
            OnWrite?.Invoke(Plain(this));
        }
    }

    private Task Combat(string method, params object[] args) =>
        (Task)typeof(CombatEngine).GetMethod(method, Private)!.Invoke(engine, args)!;

    private Task Turn() => Combat("ProcessGroupedPlayerTurn", follower, result.Player, result.Monsters, result);

    private Task Follow()
    {
        var dungeon = new DungeonLocation();
        SessionContext.Current = actor.Context;
        try
        {
            return (Task)typeof(DungeonLocation).GetMethod("GroupFollowerLoop", Private)!.Invoke(dungeon,
                new object[] { follower, follower.RemoteTerminal!, group, actor, lead, dungeon })!;
        }
        finally { SessionContext.Current = lead.Context; }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public void CapturedBlockAndDamageNameTheDefenderAndKeepOtherTargets(string lang)
    {
        var term = lead.Context!.Terminal;
        term.StartCapture();
        var rec = Loc.BeginRecording();
        try
        {
            term.WriteLine(Loc.Get("combat.monster_attacks", "Ogre"));
            term.WriteLine(Loc.Get("combat.you_block", "Ogre"));
            term.WriteLine(Loc.Get("combat.shield_absorbs", 42));
            term.WriteLine(Loc.Get("combat.shield_absorbs_most", 110));
            term.WriteLine(Loc.Get("combat.monster_hits", "Ogre", 111));
            term.WriteLine(Loc.Get("combat.you_dodge_chance", "Ogre", 12));
            term.WriteLine(Loc.Get("combat.you_recover_hp", 17));
            var self = Loc.Get("combat.actor_you");
            term.WriteLine(Loc.Get("combat.ability_you_recover", self, 19));
            CombatEngine.WriteAllyHeal(term, true, self, "scout", 20);
            CombatEngine.WriteAllyHeal(term, false, "healer", "scout", 25);
            term.WriteLine(Loc.Get("combat.monster_hits_companion_hp", 8, "scout", 302, 400));
        }
        finally { Loc.EndRecording(rec); }
        string capture = term.StopCapture()!;
        Assert.Contains(Loc.Get("combat.you_block", "Ogre"), capture);
        string shown = UIHelper.StripAnsi(CombatEngine.CapturedInLanguage(rec, capture, lang, "captain"));
        Assert.Contains(Loc.GetIn(lang, "combat.monster_attacks_companion", "Ogre", "captain"), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.you_block_third", "captain", "Ogre"), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.shield_absorbs_third", "captain", 42), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.shield_absorbs_most_third", "captain", 110), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.monster_hits_companion", "Ogre", "captain", 111), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.you_dodge_chance_third", "captain", "Ogre", 12), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.ally_recovers_hp", "captain", 17), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.ability_npc_recovers", "captain", 19), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.heals_target_hp", "captain", "scout", 20), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.heals_target_hp", "healer", "scout", 25), shown);
        Assert.Contains(Loc.GetIn(lang, "combat.monster_hits_companion_hp", 8, "scout", 302, 400), shown);
        var wide = CombatEngine.CapturedInLanguage(rec, capture, lang, new string('A', GameConfig.MaxNameLength));
        Assert.All(wide.Split('\n'), row => Assert.True(UIHelper.VisibleLength(row.TrimEnd('\r')) <= 79, row));
    }

    [Fact]
    public async Task EarlierActionsAndTurnMarkerPrecedeOneRosterAndTimedPrompt()
    {
        actor.EnqueueMessage("earlier action");
        var turn = Turn();
        string text = Plain(screen);
        follower.CombatInputChannel!.Writer.TryWrite("D");
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        int earlier = text.IndexOf("earlier action", StringComparison.Ordinal);
        int marker = text.IndexOf(Loc.GetIn("hu", "combat.group_leader_turn", "scout"), StringComparison.Ordinal);
        int status = text.IndexOf(Loc.GetIn("hu", "combat.combat_status_header"), StringComparison.Ordinal);
        Assert.True(earlier >= 0 && earlier < marker && marker < status, text);
        Assert.Empty(actor.IncomingMessages);
        Assert.DoesNotContain(Loc.GetIn("hu", "combat.allies_header"), text);
        Assert.Contains(Loc.GetIn("hu", "combat.party_label"), text);
        Assert.Equal(2, text.Split("captain").Length);
        Assert.Equal(2, text.Split("healer").Length);
        Assert.EndsWith(Loc.GetIn("hu", "combat.group_turn_prompt", GameConfig.GroupCombatInputTimeoutSeconds), text);
        Assert.Contains(Loc.GetIn("fr", "combat.group_leader_turn", "scout"), string.Join("\n", observer.IncomingMessages));
        Assert.Contains(Loc.Get("combat.group_leader_turn", "scout"), Plain(leaderScreen));
        Assert.True(follower.IsDefending);
    }

    [Theory]
    [InlineData("R")]
    [InlineData("M")]
    public async Task Retreat_TheNextFightOnTheSameVisitStillReadsThePlayersAction(string choice)
    {
        if (choice == "M")
        {
            Assert.True(GodRegistry.SetWorshippedGod(follower, "Umbrath"));
            follower.GodFavor = 80;
            FavorSystem.Bind(follower);
        }
        follower.Dexterity = 200;
        engine.SeedRandomForTests(1);
        var channel = follower.CombatInputChannel!;
        var turn = Turn();
        Assert.True(follower.IsAwaitingCombatInput);
        Assert.True(channel.Writer.TryWrite(choice));
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(follower, result.Teammates);
        Assert.False(follower.IsAwaitingCombatInput);
        Assert.Equal(choice == "M", follower.MiracleUsedToday);
        Assert.Same(channel, follower.CombatInputChannel);
        Assert.False(channel.Reader.Completion.IsCompleted);

        // The next encounter takes a new combat roster from the live party.
        result.Teammates.Add(follower);
        follower.IsDefending = false;
        var second = Turn();
        Assert.True(follower.IsAwaitingCombatInput);
        Assert.True(channel.Writer.TryWrite("D"));
        await second.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(follower.IsDefending);
        Assert.False(follower.IsAwaitingCombatInput);
    }

    [Fact]
    public async Task ReplyDuringMenuIsAcceptedAfterDiscardingStaleInput()
    {
        follower.CombatInputChannel!.Writer.TryWrite("A");
        bool submitted = false;
        screen.OnWrite = text =>
        {
            if (!text.Contains(Loc.GetIn("hu", "combat.choose_action").Trim())) return;
            screen.OnWrite = null;
            submitted = follower.IsAwaitingCombatInput && follower.CombatInputChannel.Writer.TryWrite("D");
        };
        var turn = Turn();
        if (!submitted) follower.CombatInputChannel.Writer.TryWrite("D");
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(submitted);
        Assert.True(follower.IsDefending);
        Assert.False(follower.IsAwaitingCombatInput);
    }

    [Fact]
    public async Task LootHasOneDetailedOfferAndTheOtherFollowerSeesTheResult()
    {
        var item = new Item { Name = "Test Plate", Type = global::ObjType.Body, IsIdentified = true, Armor = 50, Strength = 7, Value = 500 };
        var loot = Combat("DisplayEquipmentDrop", item, result.Monsters[0], follower);
        follower.RemoteTerminal!.FlushIncomingMessages();
        string text = Plain(screen);
        follower.CombatInputChannel!.Writer.TryWrite("T");
        await loot.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(2, text.Split("Test Plate").Length);
        Assert.Contains(Loc.GetIn("hu", "combat.loot_bonuses", Loc.GetIn("hu", "ui.stat_str") + " +7"), text);
        Assert.EndsWith(Loc.GetIn("hu", "ui.your_choice"), text);
        Assert.Contains(item, follower.Inventory);
        Assert.Contains(Loc.GetIn("en", "combat.loot_teammate_takes", "scout", "Test Plate"), Plain(leaderScreen));
        string received = string.Join("\n", observer.IncomingMessages);
        Assert.Contains(Loc.GetIn("fr", "combat.loot_broadcast_for", "scout"), received);
        Assert.Contains(Loc.GetIn("fr", "combat.loot_teammate_takes", "scout", "Test Plate").Trim(), received);
    }

    [Fact]
    public async Task LootChoiceKeepsAnUnidentifiedItemHiddenFromEveryReader()
    {
        var item = new Item { Name = "Secret Plate", Type = global::ObjType.Body, IsIdentified = false, Armor = 25 };
        var loot = Combat("DisplayEquipmentDrop", item, result.Monsters[0], follower);
        follower.CombatInputChannel!.Writer.TryWrite("T");
        await loot.WaitAsync(TimeSpan.FromSeconds(3));
        string leadView = Plain(leaderScreen);
        string recipient = Plain(screen);
        string observerView = string.Join("\n", observer.IncomingMessages);
        Assert.DoesNotContain("Secret Plate", leadView + recipient + observerView);
        Assert.Contains(Loc.GetIn("en", "combat.loot_teammate_takes", "scout",
            LootGenerator.GetUnidentifiedNameIn("en", item)), leadView);
        Assert.Contains(Loc.GetIn("fr", "combat.loot_teammate_takes", "scout",
            LootGenerator.GetUnidentifiedNameIn("fr", item)).Trim(), observerView);
        Assert.DoesNotContain(Loc.GetIn("hu", "combat.loot_equip_option"), recipient);
        Assert.Contains(item, follower.Inventory);
    }

    [Fact]
    public async Task ChatDuringLongerTurnRestoresRemainingTimeAndRealFollowerReadAcceptsDefend()
    {
        var loop = Follow();
        var turn = Turn();
        var redraw = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        screen.OnWrite = text =>
        {
            if (text.Contains("incoming chat"))
                redraw.TrySetResult(text);
        };
        await Task.Delay(1100); // at least one second off the displayed timer
        actor.EnqueueMessage("incoming chat");
        string view = await redraw.Task.WaitAsync(TimeSpan.FromSeconds(3));
        screen.OnWrite = null;
        input.Lines.Writer.TryWrite("D");
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        input.Lines.Writer.TryWrite("Q");
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(follower.IsDefending);
        Assert.Contains(Enumerable.Range(1, GameConfig.GroupCombatInputTimeoutSeconds - 1),
            remaining => view.EndsWith(Loc.GetIn("hu", "combat.group_turn_prompt", remaining), StringComparison.Ordinal));
    }

    [Fact]
    public async Task DisbandCancelsIdleReadAndTownReceivesNextLine()
    {
        var loop = Follow();
        Assert.False(loop.IsCompleted);
        groups.DisbandGroup(lead.Username, "group too small");
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(input.Cancelled);
        Assert.Null(follower.RemoteTerminal!.CurrentInputGuard);
        input.Lines.Writer.TryWrite("town");
        Assert.Equal("town", await follower.RemoteTerminal.GetInput("").WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Theory]
    [InlineData("Burn")]
    [InlineData("Immolate")]
    [InlineData("")]
    public async Task FollowerAbility_OneLocalizedHitPerSessionAndRealStatus(string ability)
    {
        var target = new Player
        {
            Name1 = "scout", Name2 = "scout", Class = CharacterClass.Warrior, Level = 20,
            HP = 1000000, MaxHP = 1000000, Mental = 80, CombatSpeed = CombatSpeed.Instant,
            RemoteTerminal = follower.RemoteTerminal, GroupPlayerUsername = actor.Username
        };
        result.Teammates![0] = target;
        var foe = new Monster
        {
            Name = "Drake", TierName = "Drake", FamilyName = "Beast", Level = 400,
            HP = 1000000, MaxHP = 1000000, Strength = 600, WeapPow = 50, IsActive = true,
            SpecialAbilities = ability.Length == 0 ? new List<string>() : new List<string> { ability }
        };
        engine.SeedRandomForTests(1318);
        bool tactics = GameConfig.MonsterTacticsEnabled;
        try
        {
            GameConfig.MonsterTacticsEnabled = false;
            for (int attempt = 0; attempt < 10; ++attempt)
            {
                long before = target.HP;
                actor.IncomingMessages.Clear();
                observer.IncomingMessages.Clear();
                await Combat("MonsterAttacksCompanion", foe, target, result, new List<Monster> { foe });
                long amount = before - target.HP;
                Assert.True(amount > 0);
                string hu = UIHelper.StripAnsi(string.Join("\n", actor.IncomingMessages));
                string fr = UIHelper.StripAnsi(string.Join("\n", observer.IncomingMessages));
                Assert.Equal(2, hu.Split(Loc.GetIn("hu", "combat.group_hits_you",
                    MonsterNames.DisplayIn("hu", foe), amount, target.HP, target.MaxHP)).Length);
                Assert.Equal(2, fr.Split(Loc.GetIn("fr", "combat.group_hits_ally",
                    MonsterNames.DisplayIn("fr", foe), target.DisplayName, amount)).Length);
                Assert.Empty(lead.IncomingMessages);
                if (ability.Length == 0) return;
                if (ability == "Burn")
                {
                    string text = Plain(leaderScreen);
                    Assert.Contains(Loc.Get("mability.burn_scorch.ally", MonsterNames.Display(foe), target.DisplayName), text);
                    Assert.DoesNotContain(Loc.Get("mability.burn_scorch.you", MonsterNames.Display(foe)), text);
                }
                if (!target.HasStatus(StatusEffect.Burning)) continue;
                Assert.Contains(Loc.GetIn("hu", "combat.afflicted_with", Loc.GetIn("hu", "status.burning")), hu);
                Assert.Contains(Loc.GetIn("fr", "combat.companion_afflicted", target.DisplayName,
                    Loc.GetIn("fr", "status.burning")), fr);
                return;
            }
            Assert.Fail("Seed must exercise the applied status path.");
        }
        finally { GameConfig.MonsterTacticsEnabled = tactics; }
    }

    [Fact]
    public async Task Death_StopsIdleFollowerAndResolvesOnceAtTemple()
    {
        follower.Location = (int)GameLocation.Dungeons;
        var loop = Follow();
        follower.HP = 0;
        GroupFollowerDeath.Mark(follower, "Ogre");
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(input.Cancelled);
        Assert.Empty(actor.IncomingMessages);
        Assert.Equal("Ogre", follower.PendingGroupDeath);
        Assert.Equal(0, follower.PlaythroughDeaths);
        SessionContext.Current = actor.Context;
        try
        {
            Assert.True(await GroupFollowerDeath.Resolve(follower, actor.Context!.Terminal, follower.PendingGroupDeath!));
            string header = Loc.Get("group.follower_death_header", MonsterNames.Display("Ogre"));
            Assert.Equal(2, Plain(screen).Split(header).Length);
        }
        finally { SessionContext.Current = lead.Context; }
        Assert.Null(follower.PendingGroupDeath);
        Assert.Equal(1, follower.PlaythroughDeaths);
        Assert.Equal((int)GameLocation.Temple, follower.Location);
        Assert.True(follower.IsAlive);
    }
}
