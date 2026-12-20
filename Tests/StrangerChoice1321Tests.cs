using System.Reflection;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class Narrative1318Tests
{
    private async Task<string> Answer1321(StrangerEncounter scene, params string[] keys)
    {
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(keys), output);
        var location = new DungeonLocation();
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(location, terminal);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(location, player);
        await (Task)typeof(BaseLocation).GetMethod("DisplayStrangerEncounter", Private)!
            .Invoke(location, new object[] { scene })!;
        return Town1310Tests.Plain(terminal, output);
    }

    [Theory]
    [InlineData("1", StrangerResponseType.Reflective, 12)]
    [InlineData("0", StrangerResponseType.Silent, 0)]
    public async Task Stranger1321_OnlyAnOfferedNumberAnswersTheKnight(string key, StrangerResponseType reply, int change)
    {
        var stranger = StrangerEncounterSystem.Instance;
        var scene = Encounter("ctx_mid_wave", StrangerDisguise.WoundedKnight);
        int before = stranger.Receptivity;
        string screen = Flat(await Answer1321(scene, "*", "", key, ""));
        Assert.Contains(Loc.Get("ui.invalid_choice_retry"), screen);
        Assert.Contains(Loc.Get("stranger.ctx_mid_wave.response." + key + ".reply.1"), screen);
        Assert.Equal(5, stranger.EncountersHad);
        Assert.Equal(reply, stranger.ResponseHistory[5]);
        Assert.Equal(change, stranger.Receptivity - before);
        Assert.Contains("ctx_mid_wave", stranger.UsedDialogueIds);
    }

    [Fact]
    public async Task Stranger1321_LostConnectionBeforeReplyPreservesEncounterAndEvent()
    {
        var stranger = StrangerEncounterSystem.Instance;
        var scene = Encounter("ctx_mid_wave", StrangerDisguise.WoundedKnight);
        stranger.RecordGameEvent(StrangerContextEvent.WaveFragmentCollected);
        await Assert.ThrowsAsync<ConnectionClosedException>(() => Answer1321(scene, "*"));
        Assert.Equal(4, stranger.EncountersHad);
        Assert.False(stranger.ResponseHistory.ContainsKey(5));
        Assert.DoesNotContain("ctx_mid_wave", stranger.UsedDialogueIds);
        Assert.Contains(StrangerContextEvent.WaveFragmentCollected, stranger.RecentGameEvents);
    }

    [Fact]
    public async Task Stranger1321_LegacyChoicesRequireANumberToo()
    {
        var scene = new StrangerEncounter { Disguise = StrangerDisguise.OldBeggar };
        string screen = Flat(await Answer1321(scene, "*", "2", ""));
        Assert.Contains(Loc.Get("stranger.fallback.option.2.reply"), screen);
        Assert.Equal(1, StrangerEncounterSystem.Instance.EncountersHad);
    }

    [Fact]
    public async Task Stranger1321_ScriptedChoiceSurvivesBadInputAndDisconnect()
    {
        var stranger = StrangerEncounterSystem.Instance;
        const ScriptedEncounterType type = ScriptedEncounterType.AfterFirstOldGod;
        stranger.QueueScriptedEncounter(type);
        var scene = StrangerEncounterSystem.ScriptedEncounters[type];
        Task<string> Open(params string[] input) =>
            Visit(_ => new DungeonLocation(), "DisplayScriptedStrangerEncounter", input, scene);
        await Assert.ThrowsAsync<ConnectionClosedException>(() => Open("*"));
        Assert.Contains(type, stranger.PendingScriptedEncounters);
        Assert.DoesNotContain(type, stranger.CompletedScriptedEncounters);
        string screen = Flat(await Open("*", "3", ""));
        Assert.Contains(Loc.Get("stranger.scripted.AfterFirstOldGod.response.3.reply.1"), screen);
        Assert.Contains(type, stranger.CompletedScriptedEncounters);
        Assert.Equal(1, stranger.EncountersHad);
        Assert.Equal(scene.Responses.Single(r => r.Key == "3").ResponseType, stranger.ResponseHistory[1]);
    }

    [Theory]
    [InlineData("ctx_mid_companion_grief", StrangerContextEvent.CompanionDied)]
    [InlineData("ctx_mid_after_god", StrangerContextEvent.OldGodDefeated)]
    [InlineData("ctx_late_after_seal", StrangerContextEvent.SealCollected)]
    [InlineData("ctx_early_after_death", StrangerContextEvent.PlayerDied)]
    public void Stranger1321_ExhaustingGeneralDialogueDoesNotInventAnEvent(string id, StrangerContextEvent required)
    {
        var stranger = StrangerEncounterSystem.Instance;
        player.Level = 37;
        int count = required == StrangerContextEvent.PlayerDied ? 4 : 9;
        var pool = (List<ContextualStrangerDialogue>)typeof(StrangerEncounterSystem)
            .GetField("ContextualDialoguePool", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        stranger.Deserialize(new StrangerEncounterData { EncountersHad = count, PlayerSuspectsStranger = true });
        stranger.UsedDialogueIds.UnionWith(pool.Select(d => d.Id).Where(x => x != id));
        Assert.Null(stranger.GetContextualEncounter("MainStreet", player));
        stranger.RecordGameEvent(StrangerContextEvent.WaveFragmentCollected);
        Assert.Null(stranger.GetContextualEncounter("MainStreet", player));
        Assert.DoesNotContain(id, stranger.UsedDialogueIds);
        Assert.Equal(count, stranger.EncountersHad);
        Assert.Equal(StrangerContextEvent.WaveFragmentCollected, Assert.Single(stranger.RecentGameEvents));

        // A general alternative can still appear. The matching event takes priority once recorded.
        stranger.UsedDialogueIds.Remove("ctx_suspects_identity");
        Assert.Equal("ctx_suspects_identity", stranger.GetContextualEncounter("MainStreet", player)?.ContextualDialogueId);
        stranger.RecordGameEvent(required);
        stranger.Deserialize(stranger.Serialize());
        var chosen = stranger.GetContextualEncounter("MainStreet", player);
        Assert.NotNull(chosen);
        Assert.Equal(id, chosen.ContextualDialogueId);
        stranger.RecordEncounterWithResponse(chosen, StrangerResponseType.Accepted, 0);
        Assert.Contains(id, stranger.UsedDialogueIds);
        Assert.Empty(stranger.RecentGameEvents);
        Assert.Equal(count + 1, stranger.EncountersHad);
    }
}
