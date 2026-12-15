using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class PartySupplies1318Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly bool oldPacing = Pacing.Disabled;
    private readonly string oldLanguage = GameConfig.Language;
    private readonly DifficultyMode oldDifficulty = DifficultySystem.CurrentDifficulty;
    private readonly bool oldScaling = GameConfig.ScaledPotionsEnabled;

    public PartySupplies1318Tests()
    {
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        DifficultySystem.CurrentDifficulty = DifficultyMode.Normal;
        GameConfig.ScaledPotionsEnabled = true;
    }

    public void Dispose()
    {
        Pacing.Disabled = oldPacing;
        GameConfig.Language = oldLanguage;
        DifficultySystem.CurrentDifficulty = oldDifficulty;
        GameConfig.ScaledPotionsEnabled = oldScaling;
    }

    private sealed class LowRoll : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
    }

    private static async Task<string> Run(Character hero, string method, object arg, params string[] input)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(input), output);
        var room = new DungeonLocation();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(room, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(room, hero);
        typeof(DungeonLocation).GetField("dungeonRandom", F)!.SetValue(room, new LowRoll());
        typeof(DungeonLocation).GetField("currentDungeonLevel", F)!.SetValue(room, 10);
        await (Task)typeof(DungeonLocation).GetMethod(method, F)!.Invoke(room, new[] { hero, arg })!;
        term.StreamWriterInternal?.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    [Theory]
    [InlineData(12, "Y", 4)]
    [InlineData(2, "Y", 2)]
    [InlineData(12, "N", 0)]
    public async Task Consent_DistinguishesAvailableStockFromAnEstimate(int stock, string choice, int used)
    {
        // At level 10 the flat average is 100 and a low roll heals 90.
        // The owner's level 2 Infirmary raises those amounts to 120 and 108.
        var owner = new Character { Level = 10, HP = 170, MaxHP = 400, Healing = stock, Class = CharacterClass.Warrior,
            Team = "Medics", HQLevelsTeam = "Medics", HQInfirmaryLevel = 2 };
        var friend = new Character { Name2 = "Healer", Level = 22, HP = 599, MaxHP = 600 };
        var text = await Run(owner, "HealEntireParty", new List<Character> { friend }, choice);
        text.Should().Contain(Loc.Get("dungeon.heal_party_requires", 3));
        text.Should().Contain($"[Y] Heal until full or out of potions (up to {stock})");
        if (stock < 3) text.Should().Contain("You may run out").And.NotContain("Will use all");
        owner.Healing.Should().Be(stock - used);
        owner.HP.Should().Be(used == 0 ? 170 : used == 2 ? 386 : 400);
        friend.HP.Should().Be(used == 4 ? 600 : 599);
        if (used > 0) text.Should().Contain(Loc.Get("dungeon.used_potions_total", used, used == 4 ? 231 : 216));
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("hu", false)]
    [InlineData("en", true)]
    public async Task Settlement_ReportsAntidoteStockOnlyAfterAnActualPurchase(string language, bool full)
    {
        GameConfig.Language = language;
        var buyer = new Character { Level = 10, Gold = 200 };
        buyer.Antidotes = full ? buyer.MaxAntidotes : 0;
        var camp = new DungeonSettlement { Id = "camp", Floor = 10, TradeItems = new[] { "Antidote" } };
        var text = await Run(buyer, "SettlementTrade", camp, "1", "", "0");
        buyer.Gold.Should().Be(full ? 200 : 160);
        buyer.Antidotes.Should().Be(full ? buyer.MaxAntidotes : 1);
        string receipt = Loc.Get("healer.current_antidotes", buyer.Antidotes, buyer.MaxAntidotes);
        text.Contains(receipt).Should().Be(!full);
    }
}
