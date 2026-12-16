using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class CA140Carries
{
    [Theory]
    [InlineData("RentRoom", "inn", true)]
    [InlineData("SleepAtHomeOnline", "home", true)]
    [InlineData("QuitGame", "home", true)]
    [InlineData("RentRoom", "inn")]
    [InlineData("SleepAtHomeOnline", "home")]
    [InlineData("QuitGame", "home")]
    [InlineData("RentRoom", null)]
    [InlineData("QuitGame", null)]
    public async Task OnlineSleep1318_OnlyConfirmedSleepRestoresActiveCompanionsBeforeSave(
        string method, string? destination, bool mud = false)
    {
        using var quests = new QuestListScope();
        using var writer = HistoryLogin(true)!;
        var mode = typeof(DoorMode).GetField("_mudServerMode", SNP)!;
        var priorMode = mode.GetValue(null);
        var language = GameConfig.Language;
        bool pacing = Pacing.Disabled;
        try
        {
            mode.SetValue(null, mud);
            GameConfig.Language = "en";
            Pacing.Disabled = true;
            await TeamCornerRig.Online(async (db, _) =>
            {
                var hero = RecoveryLeader();
                hero.Name1 = hero.Name2 = PlayerName;
                hero.Gold = 50000;
                hero.HasReinforcedDoor = true;
                var system = CompanionSystem.Instance;
                var mira = RecoveryMember();
                var reserve = RecoveryMember(CompanionId.Melodia);
                foreach (var c in system.GetCompanionsAsCharacters())
                {
                    c.HP = 27;
                    c.Mana = 0;
                    c.ManaPotions = 0;
                    system.SyncCompanionState(c);
                }
                Assert.True(system.DeactivateCompanion(reserve.Id));
                Assert.True(Rebuilt().MaxMana > 0);
                string[] input = method == "RentRoom"
                    ? new[] { "D", destination == null ? "N" : "Y" }
                    : new[] { destination == null ? "C" : "H" };
                var term = new TerminalEmulator(new LineStream(input), new MemoryStream());
                writer.Player = hero;
                writer.Engine = new GameEngine { CurrentPlayer = hero };
                typeof(GameEngine).GetField("terminal", INP)!.SetValue(writer.Engine, term);
                BaseLocation place = method switch
                {
                    "RentRoom" => new InnLocation(),
                    "QuitGame" => new MainStreetLocation(),
                    _ => new HomeLocation()
                };
                typeof(BaseLocation).GetField("currentPlayer", INP)!.SetValue(place, hero);
                typeof(BaseLocation).GetField("terminal", INP)!.SetValue(place, term);
                Task Sleep() => (Task)place.GetType().GetMethod(method, INP)!.Invoke(place, null)!;
                if (destination == null)
                {
                    await Sleep();
                    Assert.Equal((27L, 0L), (Rebuilt().HP, Rebuilt().Mana));
                    Assert.Null(await db.GetSleepingPlayerInfo(PlayerName));
                    Assert.Equal(50000, hero.Gold);
                    return;
                }

                var exit = await Assert.ThrowsAsync<LocationExitException>(Sleep);
                Assert.Equal(GameLocation.NoWhere, exit.DestinationLocation);
                var rested = Rebuilt();
                Assert.Equal((rested.MaxHP, rested.MaxMana), (rested.HP, rested.Mana));
                Assert.Equal(destination, (await db.GetSleepingPlayerInfo(PlayerName))?.SleepLocation);
                if (mud && destination == "home")
                {
                    using var session = new PlayerSession(PlayerName, "MUD", null!, new MemoryStream(), db, null!, default);
                    await session.FinishDisconnectPersistAsync(writer.Engine);
                }
                var data = await db.ReadGameData(PlayerName);
                Assert.NotNull(data);
                using var reader = HistoryLogin(true);
                SaveSystem.Instance.RestoreStorySystems(data!.StorySystems);
                var reloaded = Rebuilt(mira.Id);
                Assert.Equal((rested.MaxHP, rested.MaxMana), (reloaded.HP, reloaded.Mana));
                Assert.Equal(0, reloaded.ManaPotions);
                Assert.True(CompanionSystem.Instance.ActivateCompanion(reserve.Id));
                Assert.Equal((27L, 0L), (Rebuilt(reserve.Id).HP, Rebuilt(reserve.Id).Mana));
            });
        }
        finally
        {
            mode.SetValue(null, priorMode);
            GameConfig.Language = language;
            Pacing.Disabled = pacing;
        }
    }
}
