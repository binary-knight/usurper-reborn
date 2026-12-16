using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

// Exercise the dungeon's leader and follower output with real group filters
// and session queues. The in-memory directory has no listener or database.
[Collection("SharedGameSingletons")]
public partial class DungeonEventParty1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly MudServer? oldServer = MudServer.Instance;
    private readonly GroupSystem? oldGroups = GroupSystem.Instance;
    private readonly SessionContext? oldSession = SessionContext.Current;
    private readonly bool oldPacing = Pacing.Disabled;
    private readonly GroupSystem groups = new();
    private readonly DungeonLocation dungeon = new();
    private readonly Character hero = Town1310Tests.Hero(28);
    private readonly MemoryStream output = new();
    private readonly PlayerSession lead, scout, healer, retired;
    private TerminalEmulator Screen => lead.Context!.Terminal;
    private string Report => Town1310Tests.Plain(Screen, output);

    public DungeonEventParty1318Tests()
    {
        var server = new MudServer(0, ":memory:");
        var group = groups.CreateGroup("captain");
        group.IsInDungeon = true;
        PlayerSession Member(string name, string lang, bool following)
        {
            var session = new PlayerSession(name, "Web", null!, Stream.Null, null!, server, default);
            var terminal = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 24)),
                group.IsLeader(name) ? output : Stream.Null);
            var ctx = new SessionContext { Username = name, Language = lang, Terminal = terminal };
            typeof(PlayerSession).GetProperty("Context")!.SetValue(session, ctx);
            server.ActiveSessions[name] = session;
            if (!group.IsLeader(name))
            {
                groups.AddMember(group, name);
                session.IsGroupFollower = following;
            }
            return session;
        }

        lead = Member("captain", "en", false);
        scout = Member("scout", "hu", true);
        healer = Member("healer", "fr", true);
        retired = Member("retired", "es", false);
        hero.Name1 = hero.Name2 = "Traveler";
        lead.Context!.Player = hero;
        SessionContext.Current = lead.Context;
        Pacing.Disabled = true;
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(dungeon, hero);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, Screen);
        Set("currentDungeonLevel", 25);
    }

    public void Dispose()
    {
        SessionContext.Current = oldSession;
        typeof(GroupSystem).GetProperty("Instance")!.SetValue(null, oldGroups);
        typeof(MudServer).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, oldServer);
        Pacing.Disabled = oldPacing;
        output.Dispose();
    }

    private void Set(string field, object value) =>
        typeof(DungeonLocation).GetField(field, Private)!.SetValue(dungeon, value);

    private Task Run(string method, params object[] args) =>
        (Task)typeof(DungeonLocation).GetMethod(method, Private)!.Invoke(dungeon, args)!;

    private static string[] Messages(PlayerSession member) =>
        member.IncomingMessages.Select(m => UIHelper.StripAnsi(m).Trim()).ToArray();

    private sealed class DartRolls(bool resist, int petRoll) : Random
    {
        public int Checks { get; private set; }
        public override int Next(int maxValue) => maxValue switch
        {
            100 => ++Checks switch { 1 => 99, 2 => resist ? 0 : 99, 3 => petRoll, _ => throw new InvalidOperationException() },
            5 or 6 => 1,
            8 => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(maxValue))
        };
    }

    public static IEnumerable<object[]> Darts()
    {
        foreach (string method in new[] { "TriggerTrap", "TrapEncounter" })
        foreach (int prior in new[] { 0, 3, 14 })
        {
            yield return new object[] { method, prior, true, -1, "resisted" };
            yield return new object[] { method, prior, true, 0, "resisted" };
            yield return new object[] { method, prior, false, 24, "toad" };
            yield return new object[] { method, prior, false, 25, "poisoned" };
            yield return new object[] { method, prior, false, -1, "poisoned" };
        }
    }

    [Theory]
    [MemberData(nameof(Darts))]
    public async Task PoisonDarts_SeparateDamageFromOneActualOutcome(string method, int prior, bool resist, int petRoll, string result)
    {
        hero.HP = hero.MaxHP = 1475;
        hero.Constitution = 191;
        hero.Agility = 18;
        hero.ActivePetId = petRoll < 0 ? "" : "marsh_toad";
        hero.Poison = prior == 0 ? 0 : 1;
        hero.PoisonTurns = prior;
        var rolls = new DartRolls(resist, petRoll);
        Set("dungeonRandom", rolls);

        var room = new DungeonRoom();
        if (method == "TriggerTrap") await Run(method, room);
        else await Run(method);

        room.TrapTriggered.Should().Be(method == "TriggerTrap");
        int lost = resist ? 25 : 50;
        hero.HP.Should().Be(1475 - lost);
        rolls.Checks.Should().Be(!resist && petRoll >= 0 ? 3 : 2);
        hero.PoisonTurns.Should().Be(result == "poisoned" ? Math.Max(10, prior) : prior);
        hero.Poison.Should().Be(prior > 0 || result == "poisoned" ? 1 : 0);
        Report.Should().Contain(Loc.Get("dungeon.trap_darts", lost));
        foreach (var (outcome, key) in new[] { ("resisted", "dungeon.dart_resist"),
            ("toad", "dungeon.toad_resist_poison"), ("poisoned", "dungeon.chest_poisoned") })
            Report.Contains(Loc.Get(key)).Should().Be(outcome == result, outcome);

        foreach (var member in new[] { scout, healer })
        {
            string lang = member.Context!.Language;
            var messages = Messages(member);
            messages.TakeLast(2).Should().Equal(Loc.GetIn(lang, "dungeon.bc_trap_darts", hero.Name2, lost),
                Loc.GetIn(lang, "dungeon.bc_darts_" + result, hero.Name2));
            messages.Length.Should().Be(method == "TriggerTrap" ? 3 : 2);
        }
        Messages(lead).Should().BeEmpty();
        Messages(retired).Should().BeEmpty();
    }

    [Fact]
    public async Task LowHealth_ReportsOnlyTheHpActuallyLost()
    {
        hero.HP = 4;
        Set("dungeonRandom", new DartRolls(false, 99));
        await Run("TriggerTrap", new DungeonRoom());
        hero.HP.Should().Be(1);
        Report.Should().Contain(Loc.Get("dungeon.trap_darts", 3));
        Messages(scout).Should().Contain(Loc.GetIn("hu", "dungeon.bc_trap_darts", hero.Name2, 3));
    }

    private sealed class Apparition : Random
    {
        public override int Next(int maxValue) => maxValue == 5 ? 2 : throw new InvalidOperationException();
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task Ghost_RemembersTheRoomWithoutPromisingADirection(string lang)
    {
        lead.Context!.Language = lang;
        var floor = DungeonGenerator.GenerateFloor(24);
        string start = floor.CurrentRoomId;
        Set("currentFloor", floor);
        Set("currentDungeonLevel", 24);
        Set("dungeonRandom", new Apparition());
        await Run("MysteryEventEncounter");
        foreach (string key in new[] { "ghost_seek_chamber", "ghost_find_seek", "ghost_points" })
        {
            var line = Loc.GetIn(lang, "dungeon." + key);
            foreach (var row in UIHelper.MessageRows(line)) Report.Should().Contain(row);
        }
        if (lang == "en")
            Report.Should().Contain("I used to count the steps").And.Contain("before it can point")
                .And.NotContain("Seek the chamber").And.NotContain("towards a direction");
        floor.CurrentRoomId.Should().Be(start);
    }
}
