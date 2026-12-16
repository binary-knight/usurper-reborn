using System.IO;
using Microsoft.Data.Sqlite;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;
using Edit = UsurperRemake.Systems.OnlineAdminConsole.CompanionEdit;

namespace UsurperReborn.Tests;

// Reuse the isolated save directory and per-session cleanup from the companion save tests.
public partial class CA140Carries
{
    private static PlayerSession AdminTarget(SessionContext ctx, string selected, string? loaded)
    {
        ctx.CharacterKey = selected;
        ctx.Engine = new GameEngine
        {
            CurrentPlayer = loaded == null ? null : new Character { Name1 = loaded, Name2 = "Alias", Gold = 17 }
        };
        var session = new PlayerSession(PlayerName, "Web", null!, Stream.Null, null!, null!, default) { IsInGame = true };
        typeof(PlayerSession).GetProperty("Context")!.SetValue(session, ctx);
        return session;
    }

    [Theory]
    [InlineData("unchanged")]
    [InlineData("logout")]
    [InlineData("removed")]
    [InlineData("banned")]
    public async Task AdminSave1318_OnlyTheOriginalSaveCanBeUpdated(string between)
    {
        FreshProcess();
        var db = new SqlSaveBackend(DbPath);
        var save = SaveWithSettings();
        save.Player.Gold = 17;
        Assert.True(await db.WriteGameData(PlayerName, save));
        if (between == "logout") await db.RegisterOnline(PlayerName, PlayerName, "Inn");

        // The update runs after the new value was typed but before the editor reads S.
        bool changed = false;
        using var input = new LineStream(new[] { "3", "250", "S", "", "Q", "Y" }, line =>
        {
            if (line != 2 || between == "unchanged") return;
            if (between == "logout")
            {
                save.Player.BankGold = 125;
                Assert.True(db.WriteGameData(PlayerName, save).GetAwaiter().GetResult());
                db.UnregisterOnline(PlayerName).GetAwaiter().GetResult();
            }
            else
            {
                using var conn = new SqliteConnection($"Data Source={DbPath}");
                conn.Open();
                using var update = conn.CreateCommand();
                update.CommandText = between == "removed"
                    ? "DELETE FROM players WHERE username = @key"
                    : "UPDATE players SET is_banned = 1 WHERE username = @key";
                update.Parameters.AddWithValue("@key", PlayerName);
                Assert.Equal(1, update.ExecuteNonQuery());
            }
            changed = true;
        });
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(input, output);
        await new OnlineAdminConsole(terminal, db).EditPlayer(PlayerName.ToUpperInvariant());
        terminal.StreamWriterInternal?.Flush();
        Assert.Equal(between != "unchanged", changed);
        if (between == "banned") await db.UnbanPlayer(PlayerName);
        var after = await db.ReadGameData(PlayerName);
        if (between == "removed") Assert.Null(after);
        else
        {
            Assert.Equal(changed ? 17 : 250, after!.Player.Gold);
            if (between == "logout")
            {
                Assert.False(await db.IsPlayerOnline(PlayerName));
                Assert.Equal(125, after.Player.BankGold);
            }
        }
        if (changed)
            Assert.Contains(Loc.Get("sysop.player_edit_failed"), System.Text.Encoding.UTF8.GetString(output.ToArray()));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AdminLogin1318_ConsoleEditSurvivesTheNextCharacterSave(bool alternate, bool inGame)
    {
        using var quests = new QuestListScope();
        using var ctx = HistoryLogin(true)!;
        string key = alternate ? SqlSaveBackend.GetAltKey(PlayerName) : PlayerName;
        using var session = AdminTarget(ctx, key, key);
        session.IsInGame = inGame;
        var priorServer = MudServer.Instance;
        try
        {
            await TeamCornerRig.Online(async (db, _) =>
            {
                var server = new MudServer(0, ":memory:");
                server.ActiveSessions[PlayerName] = session;
                var save = SaveWithSettings();
                save.Player.Name1 = key;
                save.Player.Name2 = "Alias";
                save.Player.Gold = 17;
                save.Player.AutoEquipDisabled = true;
                Assert.True(await db.WriteGameData(key, save));
                var loaded = (await db.ReadGameData(key))!;
                var hero = (Character)typeof(GameEngine).GetMethod("RestorePlayerFromSaveData", INP)!
                    .Invoke(ctx.Engine, new object[] { loaded.Player })!;
                ctx.Player = ctx.Engine.CurrentPlayer = hero;
                SaveSystem.Instance.RestoreStorySystems(loaded.StorySystems);
                Assert.Equal(17, hero.Gold);

                using var input = new LineStream(new[] { "3", "250", "S", "" });
                var term = new TerminalEmulator(input, new MemoryStream());
                await new OnlineAdminConsole(term, db).EditPlayer(key.ToUpperInvariant());
                Assert.Equal(250, (await db.ReadGameData(key))!.Player.Gold);
                Assert.Equal(250, hero.Gold);
                Assert.Equal(inGame, session.IsInGame);
                session.IsInGame = true;
                Assert.True(await SaveSystem.Instance.SaveGame(key, hero));
                var next = (await db.ReadGameData(key))!.Player;
                Assert.Equal(250, next.Gold);
                Assert.Equal(key, next.Name1);
            });
        }
        finally { typeof(MudServer).GetField("_instance", SNP)!.SetValue(null, priorServer); }
    }

    [Fact]
    public void AdminLogin1318_EditsStayAppliedWhenTheEarlierStorySnapshotArrives()
    {
        using var ctx = HistoryLogin(true)!;
        using var session = AdminTarget(ctx, PlayerName, PlayerName);
        session.IsInGame = false;
        var earlier = SaveWithSettings();
        earlier.Player.HP = 199;
        earlier.Player.Mana = 81;
        var hero = ctx.Engine.CurrentPlayer!;
        var edit = SaveWithSettings();
        edit.Player.Gold = 250;
        edit.Player.HP = edit.Player.MaxHP = 175;
        edit.Player.Mana = edit.Player.MaxMana = 72;
        var changes = new OnlineAdminConsole.StoryEdits();
        var companion = edit.StorySystems.Companions.Single(c => c.Id == (int)CompanionId.Aldric);
        changes.ChangeCompanion(edit, companion, Edit.Kill);
        int god = (int)OldGodType.Maelketh;
        changes.Gods.Add(god);
        edit.StorySystems.OldGodStates[god] = (int)GodStatus.Defeated;

        ctx.Engine.SetPlayerRestoreSource(earlier.Player);
        Assert.True(OnlineAdminConsole.ApplyEditsToLiveSession(session, PlayerName, edit, changes, playerEdited: true));
        Assert.Equal(250, hero.Gold);
        Assert.True(ctx.Companions.GetCompanion(CompanionId.Aldric)!.IsDead);
        Assert.True(ctx.Story.IsGodResolved(OldGodType.Maelketh));
        hero.Gold += 5;
        SaveSystem.Instance.RestoreStorySystems(earlier.StorySystems);
        ctx.Engine.FinishPlayerRestore();
        Assert.Equal((175L, 72L), (earlier.Player.HP, earlier.Player.Mana));
        Assert.Equal(255, hero.Gold);
        var next = SaveSystem.Instance.SerializeStorySystemsPublic();
        Assert.True(next.Companions.Single(c => c.Id == companion.Id).IsDead);
        Assert.Equal(companion.Id, Assert.Single(next.FallenCompanions).CompanionId);
        Assert.Equal((int)GodStatus.Defeated, next.OldGodStates[god]);

        // The restore consumes the pending edits exactly once.
        SaveSystem.Instance.RestoreStorySystems(earlier.StorySystems);
        ctx.Engine.FinishPlayerRestore();
        Assert.False(ctx.Companions.GetCompanion(CompanionId.Aldric)!.IsDead);
        Assert.False(ctx.Story.IsGodResolved(OldGodType.Maelketh));
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    public void AdminStory1318Tests_SkipOtherSlotsAndSelectionScreens(bool selectedAlt, bool loadedAlt, bool empty, bool inGame)
    {
        using var ctx = HistoryLogin(true)!;
        using var session = AdminTarget(ctx, selectedAlt ? PlayerName + "__alt" : PlayerName,
            empty ? null : loadedAlt ? PlayerName + "__alt" : PlayerName);
        session.IsInGame = inGame;
        var save = SaveWithSettings();
        var edits = new OnlineAdminConsole.StoryEdits();
        save.Player.Gold = 250;
        var saved = save.StorySystems.Companions.Single(c => c.Id == (int)CompanionId.Aldric);
        saved.Inventory.Add(new InventoryItemData { Name = "Main bag" });
        edits.ChangeCompanion(save, saved, Edit.Kill);
        Assert.False(OnlineAdminConsole.ApplyEditsToLiveSession(session, PlayerName, save, edits, playerEdited: true));
        if (!empty) Assert.Equal(17, ctx.Engine.CurrentPlayer!.Gold);
        var live = ctx.Companions.GetCompanion(CompanionId.Aldric)!;
        Assert.False(live.IsDead);
        Assert.Empty(live.Inventory);
        Assert.Empty(ctx.Companions.GetFallenCompanions());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AdminStory1318Tests_MoveItemDuringEditAndKeepLiveProgress(bool kill, bool alt)
    {
        using var ctx = HistoryLogin(true)!;
        string key = alt ? PlayerName + "__alt" : PlayerName;
        using var session = AdminTarget(ctx, key, key);
        var live = ctx.Companions.GetCompanion(CompanionId.Aldric)!;
        live.Inventory.Add(new Item { Name = "Taken" });
        var bag = live.Inventory;
        var save = SaveWithSettings();
        save.Player.Name1 = key;
        save.Player.Gold = 250;
        var saved = save.StorySystems.Companions.Single(c => c.Id == (int)CompanionId.Aldric);
        Assert.Equal("Taken", Assert.Single(saved.Inventory).Name);
        var edits = new OnlineAdminConsole.StoryEdits();
        if (kill) edits.ChangeCompanion(save, saved, Edit.Kill);
        Assert.Equal(kill, edits.HasChanges);

        var player = ctx.Engine.CurrentPlayer!;
        player.Inventory.Add(Assert.Single(bag));
        bag.Clear();
        live.HealingPotions = 7;
        live.PersonalQuestBeat = 2;
        live.AddHistory(new CompanionEvent { Description = "A new choice" });
        var other = ctx.Companions.GetCompanion(CompanionId.Mira)!;
        other.IsRecruited = true;
        Assert.True(ctx.Companions.ActivateCompanion(CompanionId.Mira));
        Assert.True(OnlineAdminConsole.ApplyEditsToLiveSession(session, key.ToUpperInvariant(), save, edits, playerEdited: !kill));
        Assert.Equal(kill ? 17 : 250, player.Gold);
        Assert.Same(bag, live.Inventory);
        Assert.Empty(live.Inventory);
        Assert.Equal("Taken", Assert.Single(player.Inventory).Name);
        Assert.Equal(kill, live.IsDead);
        Assert.True(ctx.Companions.IsCompanionActive(CompanionId.Mira));
        var nextSave = SaveSystem.Instance.SerializeStorySystemsPublic();
        var next = nextSave.Companions.Single(c => c.Id == saved.Id);
        Assert.Equal(kill, next.IsDead);
        Assert.Empty(next.Inventory);
        Assert.Equal(7, next.HealingPotions);
        Assert.Equal(2, next.PersonalQuestBeat);
        Assert.Equal("A new choice", Assert.Single(next.History).Description);
        if (kill) Assert.Equal(saved.Id, Assert.Single(nextSave.FallenCompanions).CompanionId);
    }

    [Fact]
    public void AdminStory1318Tests_OnlySelectedGodAndGriefAreChanged()
    {
        using var ctx = HistoryLogin(true)!;
        var save = SaveWithSettings();
        var edits = new OnlineAdminConsole.StoryEdits();
        int god = (int)OldGodType.Maelketh;
        save.StorySystems.OldGodStates[god] = (int)GodStatus.Allied;
        edits.Gods.Add(god);
        Assert.True(edits.HasChanges);
        var other = ctx.Story.OldGodStates[OldGodType.Veloura];
        other.Status = GodStatus.Saved;
        ctx.Grief.Deserialize(new GriefSystemData
        {
            ActiveGrief = new() { new() { CompanionId = CompanionId.Aldric }, new() { CompanionId = CompanionId.Mira } },
            Memories = new() { new() { CompanionId = CompanionId.Aldric }, new() { CompanionId = CompanionId.Aldric, NpcId = "npc" } }
        });
        var saved = save.StorySystems.Companions.Single(c => c.Id == (int)CompanionId.Aldric);
        edits.ChangeCompanion(save, saved, Edit.Unrecruit);
        edits.ApplyTo(ctx, save.StorySystems);
        Assert.Equal(GodStatus.Allied, ctx.Story.OldGodStates[OldGodType.Maelketh].Status);
        Assert.True(ctx.Story.OldGodStates[OldGodType.Maelketh].HasBeenEncountered);
        Assert.Equal(GodStatus.Saved, other.Status);
        var grief = ctx.Grief.Serialize();
        Assert.Equal(CompanionId.Mira, Assert.Single(grief.ActiveGrief).CompanionId);
        Assert.Equal("npc", Assert.Single(grief.Memories).NpcId);
    }

    [Theory]
    [InlineData("Kill")]
    [InlineData("Resurrect")]
    [InlineData("Unrecruit")]
    public async Task AdminStory1318Tests_OfflineAndLiveStatusSurviveNextSave(string action)
    {
        using var ctx = HistoryLogin(true)!;
        var save = SaveWithSettings();
        var live = ctx.Companions.GetCompanion(CompanionId.Aldric)!;
        live.PersonalQuestStarted = true;
        live.PersonalQuestBeat = 2;
        live.Inventory.Add(new Item { Name = "Kept" });
        Assert.True(ctx.Companions.ActivateCompanion(live.Id));
        save.StorySystems = SaveSystem.Instance.SerializeStorySystemsPublic();
        var saved = save.StorySystems.Companions.Single(c => c.Id == (int)live.Id);
        var edits = new OnlineAdminConsole.StoryEdits();
        edits.ChangeCompanion(save, saved, Edit.Kill);
        if (action != "Kill") edits.ChangeCompanion(save, saved, System.Enum.Parse<Edit>(action));
        var db = new SqlSaveBackend(DbPath);
        Assert.True(await db.WriteGameData(PlayerName, save));
        var offline = (await db.ReadGameData(PlayerName))!.StorySystems;
        edits.ApplyTo(ctx, save.StorySystems);
        foreach (var story in new[] { offline, SaveSystem.Instance.SerializeStorySystemsPublic() })
        {
            var result = story.Companions.Single(c => c.Id == saved.Id);
            Assert.Equal("Kept", Assert.Single(result.Inventory).Name);
            Assert.False(result.IsActive);
            Assert.DoesNotContain(saved.Id, story.ActiveCompanionIds);
            Assert.Equal(action == "Kill", result.IsDead);
            Assert.Equal(action != "Unrecruit", result.IsRecruited);
            Assert.Equal(action == "Unrecruit" ? 0 : 2, result.PersonalQuestBeat);
            if (action == "Kill")
            {
                Assert.Equal(DeathType.Combat, result.DeathType);
                Assert.Equal(save.Player.Level, Assert.Single(story.FallenCompanions).PlayerLevel);
            }
            else
            {
                Assert.Null(result.DeathType);
                Assert.Empty(story.FallenCompanions);
            }
        }
    }
}
