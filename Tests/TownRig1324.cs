using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;

namespace UsurperReborn.Tests;

/// <summary>1.3.24: a town screen on a script, and the shared systems it writes into put back at the end.</summary>
internal sealed class TownRig1324 : IDisposable
{
    public const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags S = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo Romance = typeof(RomanceTracker).GetField("_fallbackInstance", S)!;
    private static readonly FieldInfo Day = typeof(DailySystemManager).GetField("currentDay", F)!;

    private readonly object? _romanceBefore = Romance.GetValue(null);
    private readonly object? _dayBefore = Day.GetValue(DailySystemManager.Instance);
    private readonly List<NPC> _rosterBefore = NPCSpawnSystem.Instance.ActiveNPCs.ToList();
    private readonly List<ChildData> _childrenBefore = FamilySystem.Instance.SerializeChildren();
    private readonly List<string> _newsBefore = News.ToList();
    private readonly King? _kingBefore = CastleLocation.GetCurrentKing();
    private readonly SettlementState _settlementBefore = SettlementSystem.Instance.State;
    private readonly HashSet<object> _relationsBefore = Relations.Keys.Cast<object>().ToHashSet();
    private readonly bool _onlineBefore = UsurperRemake.BBS.DoorMode.IsOnlineMode, _pacingBefore = Pacing.Disabled, _srBefore = GameConfig.ScreenReaderMode;
    private readonly string _languageBefore = GameConfig.Language;

    public static List<string> News => (List<string>)typeof(NewsSystem).GetField("_todaysNews", F)!.GetValue(NewsSystem.Instance)!;
    private static System.Collections.IDictionary Relations =>
        (System.Collections.IDictionary)typeof(RelationshipSystem).GetField("_instanceRelationships", F)!.GetValue(RelationshipSystem.Instance)!;

    public TownRig1324()
    {
        Pacing.Disabled = true;
        GameConfig.ScreenReaderMode = false;
        GameConfig.Language = "en";
        TeamCornerRig.SetOnline(false);
        Romance.SetValue(null, new RomanceTracker());
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        Today = 50;
    }

    public void Dispose()
    {
        Pacing.Disabled = _pacingBefore;
        GameConfig.ScreenReaderMode = _srBefore;
        GameConfig.Language = _languageBefore;
        TeamCornerRig.SetOnline(_onlineBefore);
        Romance.SetValue(null, _romanceBefore);
        Day.SetValue(DailySystemManager.Instance, _dayBefore);
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        NPCSpawnSystem.Instance.ActiveNPCs.AddRange(_rosterBefore);
        FamilySystem.Instance.DeserializeChildren(_childrenBefore);
        News.Clear();
        News.AddRange(_newsBefore);
        CastleLocation.SetKing(_kingBefore!);
        SettlementSystem.Instance.State = _settlementBefore;
        foreach (var key in Relations.Keys.Cast<object>().Where(k => !_relationsBefore.Contains(k)).ToList()) Relations.Remove(key);
    }

    /// <summary>The game's own day counter.</summary>
    public int Today { set => Day.SetValue(DailySystemManager.Instance, value); }

    public static Character Hero(string name = "Corvane") => new Character
    {
        Name1 = name, Name2 = name, ID = "hero-1324e", Class = CharacterClass.Warrior, Race = CharacterRace.Human, Level = 20, Age = 30,
        Sex = CharacterSex.Male, Orientation = SexualOrientation.Bisexual, AI = CharacterAI.Human, Mental = 100, MentalHintShown = true,
        BaseMaxHP = 3000, MaxHP = 3000, HP = 3000, Gold = 1_000_000, Chivalry = 500, Fame = 500,
    };

    /// <summary>A grown townsperson who stands in the live list.</summary>
    public static NPC Townsperson(string name, string team = "", int level = 14)
    {
        var npc = new NPC
        {
            ID = "e1324-" + name.ToLowerInvariant(), Name1 = name, Name2 = name, Team = team, TeamPW = "pw", Class = CharacterClass.Warrior,
            Race = CharacterRace.Human, Sex = CharacterSex.Female, Age = 25, BirthDate = DateTime.Now.AddHours(-25.5 * GameConfig.NpcLifecycleHoursPerYear),
            Level = level, HP = 900, MaxHP = 900, BaseMaxHP = 900, CurrentLocation = "Inn",
        };
        npc.Personality = PersonalityProfile.GenerateForArchetype("commoner");
        npc.Brain = new NPCBrain(npc, npc.Personality);
        NPCSpawnSystem.Instance.ActiveNPCs.Add(npc);
        return npc;
    }

    /// <summary>A townsperson the hero is married to, in both books the game keeps.</summary>
    public static (NPC Npc, Spouse Record) Wed(Character hero, string name)
    {
        var npc = Townsperson(name);
        var both = RelationshipSystem.GetOrCreateRelationship(hero, npc);
        both.Relation1 = both.Relation2 = GameConfig.RelationMarried;
        RomanceTracker.Instance.AddSpouse(npc.ID);
        return (npc, RomanceTracker.Instance.Spouses.Single(s => s.NPCId == npc.ID));
    }

    /// <summary>Runs one method of a place with the answers typed in, and returns what stood on the screen.</summary>
    public static async Task<string> Show(BaseLocation place, Character hero, string method, object?[] args, params string[] answers)
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(answers.Concat(Enumerable.Repeat("", 12))), output);
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(place, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(place, hero);
        await (Task)place.GetType().GetMethod(method, F)!.Invoke(place, args)!;
        term.StreamWriterInternal!.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;]*[A-Za-z]", "").Replace("\r", "");
    }

    /// <summary>A key typed at the place's own menu.</summary>
    public static Task<string> Key(BaseLocation place, Character hero, string key, params string[] answers) =>
        Show(place, hero, "ProcessChoice", new object?[] { key }, answers);
}
