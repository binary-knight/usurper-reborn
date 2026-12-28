using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;

namespace UsurperReborn.Tests;

/// <summary>1.3.24: the seams shared by the fight and character tests: an engine on a scripted terminal, and a call
/// into one of its private methods.</summary>
internal static class FightA1324
{
    internal const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>The draws are fixed: every Next gives its lowest value, so an ability always comes.</summary>
    internal sealed class LowRandom : Random
    {
        public override int Next() => 0;
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0.0;
    }

    internal sealed class Rig
    {
        public CombatEngine Engine = null!;
        public TerminalEmulator Term = null!;
        public MemoryStream Output = new();
        public Character Hero = null!;
        public CombatResult Result = null!;

        public string Text
        {
            get
            {
                Term.StreamWriterInternal?.Flush();
                return Plain(Encoding.UTF8.GetString(Output.ToArray()));
            }
        }

        public object? Call(string method, params object?[] args)
        {
            var m = typeof(CombatEngine).GetMethod(method, F)!;
            try { return m.Invoke(Engine, args); }
            catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
        }

        public async Task Run(string method, params object?[] args) => await (Task)Call(method, args)!;
    }

    internal static string Plain(string s) => Regex.Replace(s, "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");

    /// <summary>The text with every run of spaces and line ends as one space, for a line that may wrap.</summary>
    internal static string Flat(string s) => Regex.Replace(Plain(s), @"\s+", " ").Trim();

    internal static Character Hero(string name = "Tester", CharacterClass cls = CharacterClass.Warrior, long hp = 5000, int level = 20)
    {
        var c = PartySurvival133Harness.Hero(hp);
        c.Name1 = name; c.Name2 = name; c.Class = cls; c.Level = level;
        return c;
    }

    internal static Monster Foe(string name, string family = "Beast", long hp = 400, params string[] abilities) => new Monster
    {
        Name = name, TierName = name, FamilyName = family, Level = 8, HP = hp, MaxHP = 400, Strength = 40, Defence = 5,
        Experience = 1, Gold = 0, IsActive = true, SpecialAbilities = abilities.ToList(),
    };

    internal static Rig NewRig(Character hero, IEnumerable<Monster>? monsters = null, IEnumerable<Character>? team = null,
        Random? random = null, params string[] lines)
    {
        var rig = new Rig { Hero = hero };
        rig.Term = new TerminalEmulator(new LineStream(lines.Concat(Enumerable.Repeat("", 30))), rig.Output);
        rig.Engine = new CombatEngine(rig.Term);
        var mates = team?.ToList() ?? new List<Character>();
        typeof(CombatEngine).GetField("random", F)!.SetValue(rig.Engine, random ?? new Random(1324));
        typeof(CombatEngine).GetField("_combatOwner", F)!.SetValue(rig.Engine, hero);
        typeof(CombatEngine).GetField("currentPlayer", F)!.SetValue(rig.Engine, hero);
        typeof(CombatEngine).GetField("currentTeammates", F)!.SetValue(rig.Engine, mates);
        rig.Result = new CombatResult
        {
            Player = hero, Teammates = mates, CombatLog = new List<string>(),
            Monsters = monsters?.ToList() ?? new List<Monster>(), CurrentRound = 2,
        };
        return rig;
    }
}
