using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake.BBS;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: an ending taken up again at the login, then New Game+. Single player has no account name, and the key was "player": the
/// saves of a hero of that name were deleted, and the new hero was given the name without being asked. Online it is the
/// account's row that is replaced, as before.
/// </summary>
[Collection("SharedGameSingletons")]
public class NgPlusName200Tests
{
    private static void Same(string want, string scenario)
    {
        string got = IsolatedGame.Run(scenario, "no");
        Assert.True(want == got, got);
    }

    [Fact]
    public void SinglePlayer_TheNewLifeTakesNobodysSaves_AndAsksForItsName() =>
        Same("name asked for yes; the hero called player: save as it was, autosave as it was; new hero Second Life, saved yes; the finished hero's save there",
            nameof(RecruitPoolRuns.NewLifeAtLogin));

    [Fact]
    public void Online_TheAccountsRowHoldsTheNewHero() =>
        Same("name asked for yes; row player holds Second Life", nameof(RecruitPoolRuns.NewLifeAtLoginOnline));
}

internal static partial class RecruitPoolRuns
{
    /// <summary>No to the gods' offer, yes to New Game+, then creation with Quick Start; each answer goes by the question on the screen.</summary>
    private sealed class NewLife200
    {
        public const string Second = "Second Life";
        public bool Asked, Began;
        private bool _made;
        private int _after;

        public string? Answer(string tail)
        {
            bool At(string key) => tail.EndsWith(Loc.Get(key).Trim(), StringComparison.Ordinal);
            if (_made) return ++_after > 12 ? null : "";
            if (At("ending.immortal_ascend_prompt")) return "N";
            if (At("ending.ngplus_begin_prompt")) { Began = true; return "Y"; }
            if (At("creation.name_prompt")) { Asked = true; return Second; }
            if (At("creation.qs_gender")) { _made = true; return "1"; }
            if (At("ui.your_choice"))
                return tail.Contains(Loc.Get("creation.qs_back_hint"), StringComparison.Ordinal) ? "1"
                    : tail.Contains(Loc.Get("creation.custom_start_desc"), StringComparison.Ordinal) ? "Q" : "";
            return "";
        }

        /// <summary>Nothing when the new hero was made; otherwise how far the run came and the end of its screen.</summary>
        public string Missed(MemoryStream screen)
        {
            if (_made) return "";
            string all = System.Text.RegularExpressions.Regex.Replace(Encoding.UTF8.GetString(screen.ToArray()), @"\x1b\[[0-9;?]*[A-Za-z]", "");
            return $"; NOT REACHED, New Game+ {(Began ? "yes" : "no")}, the screen ends: " + all[Math.Max(0, all.Length - 500)..].ReplaceLineEndings(" / ");
        }
    }

    private static void LoadToTheNewLife(Dissolution1324 w, string file)
    {
        var load = typeof(GameEngine).GetMethod("LoadSaveByFileName", BindingFlags.NonPublic | BindingFlags.Instance)!;
        try { ((Task)load.Invoke(w.Engine, new object[] { file })!).GetAwaiter().GetResult(); }
        catch (IOException) { /* the end of the answers */ }
    }

    public static string NewLifeAtLogin(string word)
    {
        var life = new NewLife200();
        var w = new Dissolution1324(word) { Answer = life.Answer, Ending = EndingType.Defiant };
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();
            string At(string file) => Path.Combine(w.Dir, file);
            // another hero of the same player, called "player" in small letters: that is how the key was written
            string other = File.ReadAllText(At(Dissolution1324.Name + ".json")).Replace($"\"{Dissolution1324.Name}\"", "\"player\"");
            string[] files = { "player.json", "player_autosave_20261226_100000.json" };
            foreach (var f in files) File.WriteAllText(At(f), other);

            LoadToTheNewLife(w, Dissolution1324.Name + ".json");

            string State(string f) => !File.Exists(At(f)) ? "gone" : File.ReadAllText(At(f)) == other ? "as it was" : "another hero's now";
            string hero = w.Engine.CurrentPlayer?.Name2 ?? "none";
            return $"name asked for {(life.Asked ? "yes" : "no")}; the hero called player: save {State(files[0])}, autosave {State(files[1])}; "
                + $"new hero {hero}, saved {(File.Exists(At(hero + ".json")) ? "yes" : "no")}; "
                + $"the finished hero's save {(File.Exists(At(Dissolution1324.Name + ".json")) ? "there" : "gone")}" + life.Missed(w.Out);
        }
        finally { w.Done(); }
    }

    public static string NewLifeAtLoginOnline(string word)
    {
        const string key = "player";      // the name DoorMode gives without a session
        var life = new NewLife200();
        var w = new Dissolution1324(word) { Answer = life.Answer, Ending = EndingType.Defiant };
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();      // the rooms and the town as there
            typeof(DoorMode).GetField("_onlineMode", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, true);
            var db = new SqlSaveBackend(Path.Combine(w.Dir, "game.db"));
            SaveSystem.InitializeWithBackend(db);
            w.MakeHero(key, resolved: true);
            SaveSystem.Instance.SaveGame(key, w.Hero).GetAwaiter().GetResult().Should().BeTrue();

            LoadToTheNewLife(w, key);

            var row = db.ReadGameData(key).GetAwaiter().GetResult();
            return $"name asked for {(life.Asked ? "yes" : "no")}; row {key} holds {row?.Player?.Name2 ?? "nobody"}" + life.Missed(w.Out);
        }
        finally { w.Done(); }
    }
}
