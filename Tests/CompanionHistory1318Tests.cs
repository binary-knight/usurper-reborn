using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

// Use the same isolated save directory and singleton cleanup as the companion settings tests.
public partial class CA140Carries
{
    private static SessionContext? HistoryLogin(bool online)
    {
        FreshProcess();
        if (!online) return null;
        var session = new SessionContext { Username = PlayerName, CharacterKey = PlayerName };
        session.InitializeSystems();
        SessionContext.Current = session;
        return session;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task History1318_SaveAndReconnectRetainEventsInOrderForEachCompanion(bool online)
    {
        using var writer = HistoryLogin(online);
        var ids = new[] { CompanionId.Mira, CompanionId.Lyris, CompanionId.Aldric, CompanionId.Melodia };
        foreach (var id in ids)
        {
            var c = CompanionSystem.Instance.GetCompanion(id)!;
            c.IsRecruited = true;
            c.LoyaltyLevel = 83;
            c.PersonalQuestStarted = true;
            c.PersonalQuestBeat = 1;
            for (int i = 0; i <= 100; i++)
                c.AddHistory(new CompanionEvent
                {
                    Type = i == 100 ? CompanionEventType.QuestStarted : CompanionEventType.LoyaltyChange,
                    Description = $"{id} {i}", LoyaltyChange = i % 3, Timestamp = Recruited.AddMinutes(i)
                });
        }
        var data = SaveOf(SaveSystem.Instance.SerializeStorySystemsPublic());
        foreach (var id in ids)
            Assert.Equal(100, data.StorySystems.Companions.Single(c => c.Id == (int)id).History.Count);
        ISaveBackend backend = online ? new SqlSaveBackend(DbPath) : FileBackend();
        Assert.True(await backend.WriteGameData(PlayerName, data));
        using var reader = HistoryLogin(online);
        var loaded = await backend.ReadGameData(PlayerName);
        Assert.NotNull(loaded);
        Assert.Empty(CompanionSystem.Instance.GetCompanion(CompanionId.Lyris)!.History);
        SaveSystem.Instance.RestoreStorySystems(loaded!.StorySystems);
        foreach (var id in ids)
        {
            var c = CompanionSystem.Instance.GetCompanion(id)!;
            Assert.Equal(83, c.LoyaltyLevel);
            Assert.True(c.PersonalQuestStarted);
            Assert.Equal(1, c.PersonalQuestBeat);
            Assert.Equal(Enumerable.Range(1, 100).Select(i => $"{id} {i}"), c.History.Select(e => e.Description));
            Assert.Equal(CompanionEventType.QuestStarted, c.History.Last().Type);
            Assert.Equal(1, c.History.Last().LoyaltyChange);
            Assert.Equal(Recruited.AddMinutes(100), c.History.Last().Timestamp);
        }
    }

    [Fact]
    public void History1318_FallenCompanionsRetainTheirCauseAndThePlayersLevel()
    {
        FreshProcess();
        var state = CompanionSystem.Instance.Serialize();
        var aldric = state.CompanionStates.Single(c => c.Id == CompanionId.Aldric);
        aldric.IsRecruited = true;
        aldric.IsDead = true;
        aldric.DeathType = DeathType.Sacrifice;
        state.FallenCompanions.Add(new CompanionDeath
        {
            CompanionId = CompanionId.Aldric, Type = DeathType.Sacrifice, DeathDay = 4, PlayerLevel = 23
        });
        CompanionSystem.Instance.Deserialize(state);
        var saved = SaveSystem.Instance.SerializeStorySystemsPublic();
        FreshProcess();
        SaveSystem.Instance.RestoreStorySystems(saved);
        var pair = Assert.Single(CompanionSystem.Instance.GetFallenCompanions());
        Assert.Equal(DeathType.Sacrifice, pair.Companion.DeathType);
        Assert.Equal(23, pair.Death.PlayerLevel);
        Assert.Equal(4, pair.Death.DeathDay);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"history\":null}")]
    public void History1318_OlderCharactersStartEmptyWithoutLosingOtherFields(string json)
    {
        var info = JsonSerializer.Deserialize<CompanionSaveInfo>(json, SaveJson)!;
        info.Id = (int)CompanionId.Lyris;
        info.LoyaltyLevel = 68;
        info.DisabledSpells.Add("test");
        var state = SaveSystem.CompanionStateFromSave(new StorySystemsData { Companions = new() { info } });
        var saved = Assert.Single(state.CompanionStates);
        Assert.Empty(saved.History);
        Assert.Null(saved.DeathType);
        Assert.Equal(68, saved.LoyaltyLevel);
        Assert.Equal("test", Assert.Single(saved.DisabledSpells));
        Assert.Equal("No history recorded yet.", Loc.GetIn("en", "inn.journey_begun"));
    }
}
