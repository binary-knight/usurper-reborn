using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22: shared pieces of the pack cap tests. A hero with a pack filled to a given count, scripted screens whose
/// output is read back as plain text, the expected refusal lines, and a scratch save backend for the screens that
/// save. The tests use only what the game had before the cap was held, so each one fails on the old code by its
/// assertions, not by a missing member.
/// </summary>
internal static class PackCap1322Rig
{
    public const BindingFlags PI = BindingFlags.Instance | BindingFlags.NonPublic;
    public const BindingFlags PS = BindingFlags.Static | BindingFlags.NonPublic;
    public const int Cap = 50;

    public static Character Hero(CharacterClass cls = CharacterClass.Warrior, long gold = 50_000_000)
    {
        var c = new Player
        {
            Name1 = "Packer", Name2 = "Packer", AI = CharacterAI.Human, Class = cls, Race = CharacterRace.Human, Level = 30,
            BaseMaxHP = 3000, BaseStrength = 200, BaseDexterity = 150, BaseConstitution = 150, BaseIntelligence = 150,
            BaseWisdom = 150, BaseCharisma = 100, BaseDefence = 100, BaseStamina = 150, BaseAgility = 150, Mental = 90,
            MentalHintShown = true, Gold = gold,
        };
        c.RecalculateStats();
        c.HP = c.MaxHP;
        c.HintsShown.Add(HintSystem.HINT_FIRST_PURCHASE_TAX);
        return c;
    }

    /// <summary>Fills the pack with plain rocks to exactly <paramref name="count"/> items.</summary>
    public static void Fill(Character c, int count)
    {
        c.Inventory = new List<Item>();
        for (int i = 0; i < count; i++) c.Inventory.Add(new Item { Name = $"Rock {i}", Type = ObjType.Body, Value = 1 });
    }

    /// <summary>The items in the pack that are not the filler rocks.</summary>
    public static List<string> Added(Character c) => c.Inventory.Where(i => !i.Name.StartsWith("Rock ")).Select(i => i.Name).ToList();

    public static Equipment Piece(string name, EquipmentSlot slot, int minLevel = 1, WeaponHandedness h = WeaponHandedness.None)
    {
        var e = slot is EquipmentSlot.MainHand or EquipmentSlot.OffHand
            ? new Equipment { Name = name, Slot = slot, Handedness = h, WeaponType = WeaponType.Dagger, WeaponPower = 1, MinLevel = minLevel }
            : new Equipment { Name = name, Slot = slot, ArmorClass = 1, MinLevel = minLevel };
        EquipmentDatabase.RegisterDynamic(e);
        return e;
    }

    /// <summary>A worn ID that does not resolve (EquipmentDatabase has no such piece), as an unloaded dynamic item leaves.</summary>
    public const int UnknownWornId = 1_999_999_777;

    public static void WearUnknown(Character c, EquipmentSlot slot)
    {
        if (EquipmentDatabase.GetById(UnknownWornId) != null) throw new InvalidOperationException("the unknown ID resolves");
        c.EquippedItems[slot] = UnknownWornId;
    }

    public static readonly EquipmentSlot[] ArmorSlots =
    {
        EquipmentSlot.Head, EquipmentSlot.Body, EquipmentSlot.Arms, EquipmentSlot.Hands, EquipmentSlot.Legs,
        EquipmentSlot.Feet, EquipmentSlot.Waist, EquipmentSlot.Face, EquipmentSlot.Cloak,
    };

    /// <summary>An NPC wearing one weak piece in each named slot.</summary>
    public static NPC Wearer(string id, string name, params EquipmentSlot[] slots)
    {
        var npc = new NPC
        {
            ID = id, Name1 = name, Name2 = name, Class = CharacterClass.Warrior, Race = CharacterRace.Human, Level = 30,
            BaseMaxHP = 2000, BaseStrength = 150, BaseDexterity = 100, BaseConstitution = 100, BaseAgility = 100, BaseStamina = 100,
        };
        npc.RecalculateStats();
        npc.HP = npc.MaxHP;
        foreach (var s in slots)
            if (!npc.EquipItem(Piece($"Kept {s}", s), out var m)) throw new InvalidOperationException(m);
        return npc;
    }

    public static int Worn(Character c) =>
        Enum.GetValues(typeof(EquipmentSlot)).Cast<EquipmentSlot>().Where(s => s != EquipmentSlot.None).Count(s => c.GetEquipment(s) != null);

    /// <summary>A screen on a script: the terminal reads the lines given (then empty lines), and Text is what it printed.</summary>
    public sealed class Screen
    {
        public readonly TerminalEmulator Term;
        private readonly MemoryStream _out = new();

        public Screen(params string[] lines)
        {
            Term = new TerminalEmulator(new LineStream(lines.Concat(Enumerable.Repeat("", 40))), _out);
        }

        public string Text
        {
            get
            {
                Term.StreamWriterInternal?.Flush();
                return Regex.Replace(Encoding.UTF8.GetString(_out.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
            }
        }

        /// <summary>The printed text with every run of white space as one space, so a wrapped line reads as one.</summary>
        public string Flat => Squash(Text);
    }

    public static string Squash(string s) => Regex.Replace(s, @"\s+", " ");

    public static Screen At(BaseLocation loc, Character hero, params string[] lines)
    {
        var s = new Screen(lines);
        typeof(BaseLocation).GetField("terminal", PI)!.SetValue(loc, s.Term);
        typeof(BaseLocation).GetField("currentPlayer", PI)!.SetValue(loc, hero);
        return s;
    }

    public static async Task Call(object target, string method, params object?[] args)
    {
        var m = target.GetType().GetMethod(method, PI) ?? typeof(BaseLocation).GetMethod(method, PI)
            ?? throw new MissingMethodException(target.GetType().Name, method);
        try
        {
            var r = m.Invoke(target, args);
            if (r is Task t) await t;
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
    }

    public static async Task<T> CallFor<T>(object? target, Type type, string method, BindingFlags flags, params object?[] args)
    {
        var m = type.GetMethod(method, flags) ?? throw new MissingMethodException(type.Name, method);
        try
        {
            var r = m.Invoke(target, args);
            if (r is Task<T> t) return await t;
            return (T)r!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
    }

    // ---------- the lines a refusal prints ----------

    /// <summary>What a pack at <paramref name="count"/> is told when <paramref name="pieces"/> items would go into it.</summary>
    public static string NoRoom(int count, int pieces)
    {
        if (count > Cap) return OverCap(count);
        int free = Cap - count;
        if (free == 0) return pieces == 1 ? Loc.Get("pack.full_needs_one", pieces) : Loc.Get("pack.full_needs", pieces);
        return Loc.Get("pack.no_room", pieces, free);
    }

    public static string OverCap(int count) => Loc.Get("pack.over_cap", count, Cap);

    /// <summary>What a pack at <paramref name="count"/> is told when equipping a purchase sends <paramref name="needed"/> worn pieces to it.</summary>
    public static string Swap(int count, int needed) =>
        count > Cap ? OverCap(count) : Loc.Get("equip.swap_space", needed, Math.Max(0, Cap - count));

    public static string TakeSome(int taken, int stay) => Loc.Get("pack.take_some", taken, stay);

    // ---------- a scratch save backend ----------

    private static readonly FieldInfo SaveInstance = typeof(SaveSystem).GetField("instance", PS)!;

    /// <summary>Runs body with SaveSystem on a scratch SQLite database (removed after), the gear-save hook stubbed.</summary>
    public static async Task WithSaves(Func<SqlSaveBackend, string, Task> body)
    {
        string path = Path.Combine(Path.GetTempPath(), $"usurper-packcap-{Guid.NewGuid():N}.db");
        var before = SaveInstance.GetValue(null);
        var hook = BaseLocation.GearSaveHookForTests;
        bool pacing = Pacing.Disabled;
        Pacing.Disabled = true;
        var db = new SqlSaveBackend(path);
        SaveSystem.InitializeWithBackend(db);
        BaseLocation.GearSaveHookForTests = _ => Task.CompletedTask;
        try { await body(db, path); }
        finally
        {
            BaseLocation.GearSaveHookForTests = hook;
            SaveInstance.SetValue(null, before);
            Pacing.Disabled = pacing;
            SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch { }
        }
    }

    public static object? Scalar(string path, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={path}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
