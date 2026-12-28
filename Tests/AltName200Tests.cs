using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: "__alt" at the end of a name marks the second character of an account, online. In single player a name typed that way
/// was taken for one: a second name was asked for, the first save stood under one name and every later one under the other.
/// The third case stands here for SaveSystem.DeleteEverySave: online it goes by the account's name alone.
/// </summary>
[Collection("SharedGameSingletons")]
public class AltName200Tests
{
    private const string Second = "Wave Hero";

    /// <summary>Creation through its real screens with Quick Start; the name is given only when it is asked for.</summary>
    private static async Task<string> Create(string key, bool online)
    {
        var mode = typeof(DoorMode).GetField("_onlineMode", BindingFlags.NonPublic | BindingFlags.Static)!;
        bool before = DoorMode.IsOnlineMode;
        string path = Path.Combine(Path.GetTempPath(), $"usurper-altname-{Guid.NewGuid():N}.db");
        var screen = new MemoryStream();
        var answers = new Queue<string>(new[] { "Q", "1", "1", "" });
        bool asked = false; int all = 0;
        string Shown() => Regex.Replace(Encoding.UTF8.GetString(screen.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "");
        string? Next()
        {
            if (++all > 40) return null;
            if (!asked && Shown().TrimEnd().EndsWith(Loc.Get("creation.name_prompt").Trim(), StringComparison.Ordinal)) { asked = true; answers = new Queue<string>(new[] { "", "Q", "1", "1", "" }); return Second; }
            return answers.Count > 0 ? answers.Dequeue() : "";
        }
        try
        {
            mode.SetValue(null, online);
            var term = new TerminalEmulator(new Answers1324(Next), screen);
            var hero = await new CharacterCreationSystem(term) { RollStore = online ? new SqlSaveBackend(path) : null }.CreateNewCharacter(key);
            term.StreamWriterInternal?.Flush();
            string account = Shown().Contains($"{Loc.Get("character_creation.account")}: {key}") ? "yes" : "no";
            return hero == null ? "no hero: " + Shown() : $"{hero.Name1} / {hero.Name2}; a name asked for {(asked ? "yes" : "no")}; the account shown {account}";
        }
        finally
        {
            mode.SetValue(null, before);
            SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch { }
        }
    }

    private static void Same(string want, string got) => Assert.True(want == got, got);

    [Fact]
    public async Task InSinglePlayer_ATypedNameEndingLikeASecondCharacter_IsOneName() =>
        Same("Rage__alt / Rage__alt; a name asked for no; the account shown no", await Create("Rage__alt", online: false));

    [Fact]
    public async Task Online_TheSecondCharacterStillChoosesItsShownName() =>
        Same($"rage__alt / {Second}; a name asked for yes; the account shown no", await Create("rage__alt", online: true));

    [Fact]
    public void Online_TheEndingLeavesTheEntryUnderTheShownNameAlone() =>
        Same("row empty; faith of the account none; faith under the shown name kept", IsolatedGame.Run(nameof(RecruitPoolRuns.DissolveOnlineFaith), "DISSOLVE"));
}

internal static partial class RecruitPoolRuns
{
    public static string DissolveOnlineFaith(string word)
    {
        const string key = "aplayer", god = "Solarius";
        var w = new Dissolution1324(word) { DropAtThePause = true };
        try
        {
            typeof(DoorMode).GetField("_onlineMode", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, true);
            var db = new SqlSaveBackend(Path.Combine(w.Dir, "game.db"));
            SaveSystem.InitializeWithBackend(db);
            w.MakeHero(key, resolved: true);
            SaveSystem.Instance.SaveGame(key, w.Hero).GetAwaiter().GetResult().Should().BeTrue();
            var gods = GodSystemSingleton.Instance;
            foreach (var name in new[] { key, Dissolution1324.Name }) { gods.SetPlayerGod(name, god); gods.GetPlayerGod(name).Should().Be(god); }

            try { EndingsSystem.Instance.TriggerEnding(w.Hero, EndingType.Secret, w.Term).GetAwaiter().GetResult(); }
            catch (IOException) { /* the connection closes at the pause after the ending */ }

            bool there = db.ReadGameData(key).GetAwaiter().GetResult() != null;
            string Faith(string name) => gods.GetPlayerGod(name) == god ? "kept" : "none";
            return $"row {(there ? "there" : "empty")}; faith of the account {Faith(key)}; faith under the shown name {Faith(Dissolution1324.Name)}";
        }
        finally { w.Done(); }
    }
}
