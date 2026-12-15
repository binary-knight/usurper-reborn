using System.Reflection;
using System.Text;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class Narrative1318Tests
{
    private static void Fits(string screen)
    {
        foreach (string row in screen.Split('\n'))
            Assert.True(UIHelper.VisibleLength(row) <= 79, row);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("fr")]
    [InlineData("zh")]
    public async Task SecondChairOnlyTellsTheFiveStoriesWhenAsked(string lang)
    {
        GameConfig.Language = lang;
        var bard = companions.GetCompanion(CompanionId.Melodia)!;
        bard.IsRecruited = true;
        foreach (int choice in new[] { 1, 2, 3 })
        {
            bard.PersonalQuestBeat = 0;
            bard.LoyaltyLevel = 50;
            string screen = await Visit(_ => new DungeonLocation(), "RunChainBeat",
                new[] { choice.ToString(), "" }, player, bard, 1);
            if (lang is "en" or "hu") Fits(screen);
            string story = Flat(screen).Replace(" ", "");
            int last = -1;
            foreach (char letter in "abcdef")
            {
                string key = $"cbeat.melodia1.r1{letter}";
                Assert.True(Loc.HasIn(lang, key));
                int index = story.IndexOf(Loc.Get(key).Replace(" ", ""), StringComparison.Ordinal);
                if (choice == 1) Assert.True(index > last, key);
                else Assert.Equal(-1, index);
                last = index;
            }
            Assert.Contains(Loc.Get("cbeat.melodia1.reward").Replace(" ", ""), story);
            Assert.DoesNotContain(Loc.Get("cbeat.melodia2.p2").Replace(" ", ""), story);
            Assert.Equal(1, bard.PersonalQuestBeat);
            Assert.Equal($"cbeat.melodia1.c{choice}", bard.History.Last().Description);
        }
        Assert.Contains(lang == "zh" ? "加雷斯" : "Gareth", Loc.Get("cbeat.melodia1.r1a"));
        Assert.Contains(lang == "zh" ? "贝林" : "Berrin", Loc.Get("cbeat.melodia1.r1e"));
    }

    private void Memorial()
    {
        var data = companions.Serialize();
        var shield = data.CompanionStates.Single(c => c.Id == CompanionId.Aldric);
        shield.IsRecruited = shield.IsDead = true;
        shield.DeathType = DeathType.Sacrifice;
        data.FallenCompanions.Add(new CompanionDeath { CompanionId = CompanionId.Aldric, Type = DeathType.Sacrifice });
        companions.Deserialize(data);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task MiraUsesOnlyRecordedWordsAndWaitsForAnInvitation(string lang)
    {
        GameConfig.Language = lang;
        var mira = companions.GetCompanion(CompanionId.Mira)!;
        mira.IsRecruited = true;
        mira.LoyaltyLevel = 55;
        async Task<string> Talk(string answer)
        {
            int loyalty = mira.LoyaltyLevel;
            var screen = await Visit(_ => new InnLocation(), "TalkToRecruitedCompanion", new[] { answer, "" }, mira);
            Fits(screen);
            Assert.Equal(loyalty, mira.LoyaltyLevel);
            return Flat(screen);
        }
        string first = await Talk("0");
        Assert.Contains(Loc.Get("inn.companion_mid_mira"), first);
        Assert.DoesNotContain(Loc.Get("inn.tales_mira_hands"), first);
        Assert.DoesNotContain(Loc.Get("inn.tales_mira_quiet"), first);
        Assert.Contains(Loc.Get("inn.tales_mira_quiet"), await Talk("S"));
        Assert.DoesNotContain(Loc.Get("inn.tales_mira_bandage"), await Talk("D"));
        DungeonLocation.RecordChainChoice(mira, 1, 1);
        Assert.Contains(Loc.Get("inn.tales_mira_hands"), await Talk("S"));
        DreamSystem.Instance.ExperiencedDreams.Add("dream_with_mira");
        mira.LoyaltyLevel = 90;
        string dream = await Talk("D");
        Assert.Contains(Loc.Get("inn.tales_mira_quiet"), await Talk("S"));
        Assert.Contains(Loc.Get("inn.companion_high_mira"), dream);
        Assert.Contains(Loc.Get("inn.tales_mira_bandage"), dream);
        Assert.DoesNotContain(Loc.Get("inn.tales_mira_bandage"), await Talk("0"));
    }

    [Fact]
    public async Task SilentServiceAndTheMemorialLeadToAnEmptyPlace()
    {
        var mira = companions.GetCompanion(CompanionId.Mira)!;
        mira.IsRecruited = true;
        string scene = await Visit(_ => new DungeonLocation(), "RunChainBeat", new[] { "3", "" }, player, mira, 1);
        Assert.DoesNotContain("high compliment", scene);
        Assert.Contains(Loc.Get("cbeat.mira1.r3b"), Flat(scene));
        string key = Loc.Get("inn.tales_mira_empty_chair");
        async Task<string> Sit() => Flat(await Visit(_ => new InnLocation(), "TalkToRecruitedCompanion",
            new[] { "S", "" }, companions.GetCompanion(CompanionId.Mira)!));
        Assert.DoesNotContain(key, await Sit());
        Memorial();
        Assert.Contains(key, await Sit());
        companions.GetCompanion(CompanionId.Aldric)!.IsDead = false;
        Assert.DoesNotContain(key, await Sit());
    }

    [Fact]
    public async Task VexAddsAStoryOnlyOnTalk()
    {
        var vex = companions.GetCompanion(CompanionId.Vex)!;
        async Task<string> Talk(string key) => Flat(await Visit(_ => new InnLocation(), "AttemptCompanionRecruitment", new[] { key, "" }, vex));
        Assert.DoesNotContain(Loc.Get("inn.tales_vex_apple"), await Talk("0"));
        Assert.Contains(Loc.Get("inn.tales_vex_apple"), await Talk("T"));
    }

    private sealed class FlashbackRoll(int index) : Random
    {
        public override int Next(int limit) => limit == 5 ? index : 0;
    }

    private static void Grieve(CompanionId id) => GriefSystem.Instance.Deserialize(new GriefSystemData
    {
        ActiveGrief = new() { new GriefState { CompanionId = id, CompanionName = id.ToString(), CurrentStage = GriefStage.Denial } }
    });

    [Fact]
    public void DenialRemembersEachReachAndOnlyAldricHasTheShield()
    {
        var grief = GriefSystem.Instance;
        Grieve(CompanionId.Aldric);
        string? Flash(int index) => grief.GetPostCombatFlashback(new FlashbackRoll(index));
        Assert.Equal(Loc.Get("grief.flashback_denial_0", "Aldric"), Flash(0));
        Assert.Equal(Loc.Get("grief.tales_shield", "Aldric"), Flash(3));
        Assert.Equal(Loc.Get("grief.tales_shadow_again", "Aldric"), Flash(0));
        Grieve(CompanionId.Vex);
        Assert.Equal(Loc.Get("grief.flashback_denial_0", "Vex"), Flash(0));
        Assert.Equal(Loc.Get("grief.flashback_denial_3", "Vex"), Flash(3));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task JaduAcknowledgesGriefAtFullMentalWithoutCharging(string lang)
    {
        GameConfig.Language = lang;
        player.Mental = GameConfig.MaxMentalStability;
        long gold = player.Gold;
        async Task<string> Talk()
        {
            var screen = await Visit(_ => new HealerLocation(), "TalkTherapy", new[] { "" });
            Fits(screen);
            return Flat(screen);
        }
        Assert.Contains(Loc.Get("healer.therapy_nothing", player.Name2, "Jadu"), await Talk());
        Grieve(CompanionId.Aldric);
        Assert.Contains(Loc.Get("healer.tales_missing", "Jadu", "Aldric"), await Talk());
        Assert.Equal(gold, player.Gold);
        Assert.True(GriefSystem.Instance.IsGrieving);
        companions.GetCompanion(CompanionId.Aldric)!.IsRecruited = true;
        Assert.Contains(Loc.Get("healer.therapy_nothing", player.Name2, "Jadu"), await Talk());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VeteranRecognizesAReturningWitness(bool met)
    {
        var story = StoryProgressionSystem.Instance;
        story.OldGodStates[OldGodType.Maelketh].HasBeenEncountered = met;
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "" }), output);
        await (Task)typeof(OpeningSequenceSystem).GetMethod("ShowGodStirringWarning", Private)!
            .Invoke(new OpeningSequenceSystem(), new object[] { player, term, "Maelketh" })!;
        term.StreamWriterInternal!.Flush();
        string text = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
        Assert.Equal(met, text.Contains(Loc.Get("opening.tales_awake")));
        Assert.Equal(!met, text.Contains(Loc.Get("opening.veteran_dangerous")));
        Assert.True(story.HasStoryFlag(OpeningSequenceSystem.MaelkethWarningFlag));
    }

    [Theory]
    [InlineData("en", true, 1, "fail")]
    [InlineData("en", false, 1, "fail")]
    [InlineData("en", true, 0, "fail")]
    [InlineData("hu", true, 1, "fail")]
    [InlineData("hu", true, 1, "success")]
    [InlineData("hu", true, 1, "leave")]
    public async Task CrystalRequiresALivingWitnessWhoHasHeardTheWall(string lang, bool present, int beat, string action)
    {
        GameConfig.Language = lang;
        var bard = companions.GetCompanion(CompanionId.Melodia)!;
        bard.IsRecruited = true;
        bard.PersonalQuestBeat = beat;
        player.Wisdom = action == "success" ? 400 : 0;
        long hp = player.HP;
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { action == "leave" ? "0" : "1", "" }), output);
        // Use a high DC to force the failed checks even on a natural 20.
        var result = await new DiscoverySystem().RunDiscovery(DiscoveryCatalog.ById("cav_singing_crystal"), player,
            60, term, new() { new Character { IsCompanion = true, CompanionId = bard.Id, HP = present ? 20 : 0 } });
        term.StreamWriterInternal!.Flush();
        Assert.Equal(action != "fail", result.Success);
        Assert.Equal(action == "fail", player.HP < hp);
        string screen = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
        Fits(screen);
        string text = Flat(screen);
        Assert.Equal(action == "success", text.Contains(Loc.Get("discovery.cav_singing_crystal.test.success.0")));
        Assert.Equal(action == "fail" && present && beat != 0, text.Contains(Loc.Get("discovery.tales_crystal")));
    }

    [Theory]
    [InlineData(EquipmentSlot.Neck)]
    [InlineData(EquipmentSlot.Neck2)]
    public void CampLightRequiresTheWornAmuletAndAppearsOnce(EquipmentSlot slot)
    {
        var dungeon = new DungeonLocation();
        var bard = new Character { HP = 25, IsCompanion = true, CompanionId = CompanionId.Melodia };
        var party = new List<Character> { bard };
        var item = new Item { Name = "Fine Amulet of Warding", Type = ObjType.Neck, Family = "Amulet of Warding" };
        bard.Inventory.Add(item);
        Assert.Null(dungeon.MelodiaAtCamp(party));
        bard.Inventory.Remove(item);
        bard.EquippedItems[slot] = EquipmentDatabase.RegisterDynamic(CombatEngine.ConvertLootItemToEquipment(item));
        bard.HP = 0;
        Assert.Null(dungeon.MelodiaAtCamp(party));
        bard.HP = 25;
        Assert.Equal(Loc.Get("dungeon.tales_camp_light"), dungeon.MelodiaAtCamp(party));
        Assert.Null(dungeon.MelodiaAtCamp(party));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void StoryTitlesAndGretasMemoriesFitTheTerminal(string lang)
    {
        GameConfig.Language = lang;
        foreach (var id in Enum.GetValues<CompanionId>())
        {
            var companion = companions.GetCompanion(id)!;
            for (int beat = 1; beat <= 2; beat++)
            {
                string key = companion.ChainSceneKey(beat) + ".title";
                Assert.True(Loc.HasIn(lang, key));
                Assert.InRange(UIHelper.VisibleLength(Loc.Get(key)), 1, 71);
            }
        }
        const string greta = "Greta_FormerAdventurer";
        var stage = TownNPCStorySystem.MemorableNPCs[greta].StoryStages.Single(s => s.StageId == 1);
        var lines = TownNPCStorySystem.GetLocalizedDialogue(greta, stage);
        Assert.Equal(6, lines.Length);
        Assert.Equal(Loc.Get("npc_story.greta.stage1.dialogue.5"), lines.Last());
        Assert.DoesNotContain("Noctura", string.Join(" ", lines));
        foreach (var line in lines) Fits(string.Join("\n", UIHelper.MessageRows("  " + line)));
    }

    private StrangerEncounter Encounter(string id, StrangerDisguise disguise)
    {
        // Exhaust the other stories and disguises so the actual contextual picker is deterministic.
        var stranger = StrangerEncounterSystem.Instance;
        var data = stranger.Serialize();
        data.EncountersHad = 4;
        stranger.Deserialize(data);
        player.Level = 35;
        var pool = (List<ContextualStrangerDialogue>)typeof(StrangerEncounterSystem)
            .GetField("ContextualDialoguePool", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        stranger.UsedDialogueIds.Clear();
        stranger.UsedDialogueIds.UnionWith(pool.Select(d => d.Id).Where(x => x != id));
        stranger.EncounteredDisguises.Clear();
        stranger.EncounteredDisguises.UnionWith(Enum.GetValues<StrangerDisguise>().Where(d => d != disguise));
        var e = stranger.GetContextualEncounter("MainStreet", player)!;
        Assert.Equal(id, e.ContextualDialogueId);
        Assert.Equal(disguise, e.Disguise);
        Assert.NotNull(e.ResponseOptions);
        Assert.Equal("0", e.ResponseOptions.Last().Key);
        Assert.Equal(Loc.Get($"stranger.{id}.response.0.reply.1"), Assert.Single(e.ResponseOptions.Last().StrangerReply));
        Assert.Equal(Loc.Get($"stranger.{id}.response.2.text"), e.ResponseOptions[1].Text);
        foreach (var option in e.ResponseOptions)
            Fits($"    [{option.Key}] {option.Text}");
        return e;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void StrangerKeepsSilenceAndJokeWhileOfferingOnlyWitnessedReplies(string lang)
    {
        GameConfig.Language = lang;
        const string id = "ctx_mid_sleep";
        var knight = StrangerDisguise.WoundedKnight;
        var crone = StrangerDisguise.OldBeggar;
        Assert.Equal(3, Encounter(id, knight).ResponseOptions!.Count);
        DreamSystem.Instance.ExperiencedDreams.Add("dream_maelketh_before");
        var option = Encounter(id, knight).ResponseOptions![2];
        Assert.Equal("3", option.Key);
        Assert.Equal(12, option.ReceptivityChange);
        Assert.Equal(Loc.Get("stranger.tales_kneeling"), Assert.Single(option.StrangerReply));
        Memorial();
        Assert.Equal(3, Encounter(id, crone).ResponseOptions!.Count);
        player.PlaythroughDeaths = 1;
        Assert.Equal(Loc.Get("stranger.tales_returned", "Aldric"), Encounter(id, crone).ResponseOptions![2].Text);
        Assert.Equal(3, Encounter(id, StrangerDisguise.HoodedTraveler).ResponseOptions!.Count);
    }

    [Fact]
    public void TheWaveGetsADissentOnlyAfterTheStoriesAndWithMelodiaPresent()
    {
        var bard = companions.GetCompanion(CompanionId.Melodia)!;
        bard.IsRecruited = true;
        Assert.True(companions.SetActiveCompanions(new() { bard.Id }));
        string[] Reply() => Encounter("ctx_mid_wave", StrangerDisguise.OldBeggar).ResponseOptions![0].StrangerReply;
        Assert.Single(Reply());
        DungeonLocation.RecordChainChoice(bard, 1, 1);
        Assert.Equal(Loc.Get("stranger.tales_watch"), Reply().Last());
        bard.IsDead = true;
        Assert.Single(Reply());
    }
}
