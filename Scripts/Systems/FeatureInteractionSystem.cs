using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake.UI;
using UsurperRemake.Utils;

namespace UsurperRemake.Systems;

/// <summary>
/// Enhanced feature interaction system that makes dungeon features meaningful
/// Features now provide: lore, meaningful choices, skill challenges, and story connections
/// </summary>
public class FeatureInteractionSystem
{
    private static FeatureInteractionSystem? _instance;
    public static FeatureInteractionSystem Instance => _instance ??= new FeatureInteractionSystem();

    private Random random = Random.Shared;

    /// <summary>
    /// Process a feature interaction with meaningful outcomes
    /// </summary>
    public async Task<FeatureOutcome> InteractWithFeature(
        RoomFeature feature,
        Character player,
        int dungeonLevel,
        DungeonTheme theme,
        TerminalEmulator terminal,
        List<Character>? teammates = null, bool settleInDungeon = false)
    {
        var outcome = new FeatureOutcome { SettleInDungeon = settleInDungeon };

        // Determine what kind of interaction this will be
        var interactionType = DetermineInteractionType(feature, player, dungeonLevel);

        switch (interactionType)
        {
            case FeatureInteractionType.LoreDiscovery:
                await HandleLoreDiscovery(feature, player, dungeonLevel, theme, terminal, outcome);
                break;

            case FeatureInteractionType.SkillChallenge:
                await HandleSkillChallenge(feature, player, dungeonLevel, terminal, outcome);
                break;

            case FeatureInteractionType.MoralChoice:
                await HandleMoralChoice(feature, player, dungeonLevel, terminal, outcome, teammates);
                break;

            case FeatureInteractionType.ClassSpecific:
                await HandleClassSpecific(feature, player, dungeonLevel, terminal, outcome, teammates);
                break;

            case FeatureInteractionType.RiskReward:
                await HandleRiskReward(feature, player, dungeonLevel, terminal, outcome);
                break;

            case FeatureInteractionType.MemoryTrigger:
                await HandleMemoryTrigger(feature, player, dungeonLevel, terminal, outcome);
                break;

            case FeatureInteractionType.OceanInsight:
                await HandleOceanInsight(feature, player, dungeonLevel, terminal, outcome);
                break;

            default:
                await HandleStandardInteraction(feature, player, dungeonLevel, terminal, outcome);
                break;
        }

        if (!settleInDungeon) await terminal.PressAnyKey();
        return outcome;
    }

    private FeatureInteractionType DetermineInteractionType(RoomFeature feature, Character player, int dungeonLevel)
    {
        // Weight different interaction types based on context
        var roll = random.Next(100);

        // Higher levels get more interesting interactions
        int loreChance = 15 + (dungeonLevel / 10);
        int skillChance = 20;
        int moralChance = 10 + (dungeonLevel / 20);
        int classChance = 15;
        int riskChance = 20;
        int memoryChance = 5 + (dungeonLevel / 15);
        int oceanChance = 5 + (dungeonLevel / 25);

        // Feature type influences what happens
        if (feature.Interaction == FeatureInteraction.Read)
        {
            loreChance += 30;
            oceanChance += 15;
        }
        else if (feature.Interaction == FeatureInteraction.Examine)
        {
            memoryChance += 10;
            loreChance += 10;
        }
        else if (feature.Interaction == FeatureInteraction.Open || feature.Interaction == FeatureInteraction.Break)
        {
            riskChance += 20;
            skillChance += 10;
        }

        // Near Old God floors, boost relevant interactions
        if (IsNearOldGodFloor(dungeonLevel))
        {
            loreChance += 20;
            oceanChance += 20;
            memoryChance += 15;
        }

        int cumulative = 0;
        if (roll < (cumulative += loreChance)) return FeatureInteractionType.LoreDiscovery;
        if (roll < (cumulative += skillChance)) return FeatureInteractionType.SkillChallenge;
        if (roll < (cumulative += moralChance)) return FeatureInteractionType.MoralChoice;
        if (roll < (cumulative += classChance)) return FeatureInteractionType.ClassSpecific;
        if (roll < (cumulative += riskChance)) return FeatureInteractionType.RiskReward;
        if (roll < (cumulative += memoryChance)) return FeatureInteractionType.MemoryTrigger;
        if (roll < (cumulative += oceanChance)) return FeatureInteractionType.OceanInsight;

        return FeatureInteractionType.Standard;
    }

    private bool IsNearOldGodFloor(int level)
    {
        int[] godFloors = { 25, 40, 55, 70, 85, 95, 100 };
        return godFloors.Any(f => Math.Abs(level - f) <= 5);
    }

    #region Lore Discovery

    private async Task HandleLoreDiscovery(RoomFeature feature, Character player, int level,
        DungeonTheme theme, TerminalEmulator terminal, FeatureOutcome outcome)
    {
        var lore = GetLoreForLevel(level, theme, feature);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("feature.interact_with", feature.Interaction.ToString().ToLower(), feature.Name));
        terminal.WriteLine("");
        await Pacing.Wait(800);

        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("feature.catches_attention"));
        terminal.WriteLine("");
        terminal.SetColor("white");

        // Retain the selected public lines. Followers should read this account
        // in their own language, without another roll or the reader's visions.
        outcome.LoreLines = lore.Text;
        outcome.IsBattleRecord = lore.IsBattleRecord;
        foreach (var line in lore.Text)
        {
            UIHelper.WriteRow(terminal, $"  {ResolveLoreLine(line)}");
            await Pacing.Wait(400);
        }

        if (lore.IsBattleRecord)
        {
            var story = StoryProgressionSystem.Instance;
            if (feature.ThemeKey == "dg.feat.cav.2" &&
                story?.HasStoryFlag(StoryProgressionSystem.MaelkethCrystalRecord) == true)
                UIHelper.WriteRow(terminal, Loc.Get("feature.battle_record_pool"), "cyan");
            outcome.RememberRecord(story, feature);
        }

        terminal.WriteLine("");
        await Pacing.Wait(500);

        // Apply lore effects
        if (lore.GrantsExperience)
        {
            long xp = CalculateScaledReward(level, 50, 150);
            player.Experience += xp;
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("feature.knowledge_xp", xp));
            outcome.ExperienceGained = xp;
        }

        if (lore.AffectsAlignment)
        {
            // v0.57.12: paired movement -- lore events nudge you toward light/dark AND away from the opposite
            int amount = Math.Abs(lore.AlignmentShift);
            bool good = lore.AlignmentShift > 0;
            AlignmentSystem.Instance.ChangeAndReport(player, amount, good, good ? "feature.lore_light" : "feature.lore_dark",
                terminal, good ? "bright_yellow" : "dark_magenta", good ? "feature.drawn_to_light" : "feature.drawn_to_darkness");
        }

        if (lore.RevealsOldGod != null)
        {
            // Only show "sense presence" if the god hasn't been defeated yet
            bool godDefeated = false;
            if (Enum.TryParse<OldGodType>(lore.RevealsOldGod, out var godType))
            {
                var story = StoryProgressionSystem.Instance;
                if (story.OldGodStates.TryGetValue(godType, out var godState))
                    godDefeated = godState.Status == GodStatus.Defeated || godState.Status == GodStatus.Consumed || godState.Status == GodStatus.Saved || godState.Status == GodStatus.Allied;
            }

            if (!godDefeated)
            {
                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("feature.sense_presence", lore.RevealsOldGod));
            }
        }

        // Track for achievements
        outcome.LoreDiscovered = true;
        outcome.Success = true;
    }

    // v0.65.0 (druidah report: dungeon feature epitaph / "I've lived before" lore not
    // translated). The LoreFragment.Text arrays (theme lore, per-Old-God lore, generic
    // lore, memory + ocean-insight fragments) are hardcoded English picked at random, so
    // there's no stable per-fragment key. Resolve each displayed line by a content hash:
    // feature.lore.<sha256(line)[:12]>. en.json carries the English under those hashed
    // keys; translations override per language; a missing key falls back to the English
    // line. The same hash is computed by the generator that seeds en.json, so they match.
    private static string ResolveLoreLine(string line) => ResolveLoreLineIn(GameConfig.Language, line);

    internal static string ResolveLoreLineIn(string lang, string line)
    {
        if (string.IsNullOrEmpty(line)) return line;
        string key = "feature.lore." + LoreLineKey(line);
        string localized = Loc.GetIn(lang, key);
        return localized == key ? line : localized;
    }

    private static string LoreLineKey(string line)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(line));
        return Convert.ToHexString(hash).Substring(0, 12).ToLowerInvariant();
    }

    private LoreFragment GetLoreForLevel(int level, DungeonTheme theme, RoomFeature feature)
    {
        // Near Old God floors, give god-specific lore
        if (level >= 20 && level <= 30)
            return GetMaelkethLore(feature);
        if (level >= 35 && level <= 45)
            return GetVelouraLore(feature);
        if (level >= 50 && level <= 60)
            return GetThorgrimLore(feature);
        if (level >= 65 && level <= 75)
            return GetNocturaLore(feature);
        if (level >= 80 && level <= 90)
            return GetAurelionLore(feature);
        if (level >= 90 && level <= 100)
            return GetTerravokLore(feature);

        // Theme-based lore for other levels
        return GetThemeLore(theme, level, feature);
    }

    private LoreFragment GetMaelkethLore(RoomFeature feature)
    {
        var fragments = new List<LoreFragment>
        {
            new()
            {
                Text = new[]
                {
                    "\"Before the breaking, Maelketh was the shield of mortals.\"",
                    "\"He stood against the void when others fled.\"",
                    "\"But endless war corrodes even divine steel...\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Maelketh"
            },
            new()
            {
                IsBattleRecord = true,
                Text = new[]
                {
                    "Ancient battle records, written in dried blood:",
                    "\"The Broken Blade did not break in battle.\"",
                    "\"He broke himself, to spare his followers.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Maelketh"
            },
            new()
            {
                Text = new[]
                {
                    "A warrior's oath, carved into stone:",
                    "\"I swear by Maelketh's unwounded heart,\"",
                    "\"that I shall never raise blade against the innocent.\"",
                    "",
                    "The stone is cracked. The oath was broken."
                },
                GrantsExperience = true,
                AffectsAlignment = true,
                AlignmentShift = 5
            }
        };
        return fragments[random.Next(fragments.Count)];
    }

    private LoreFragment GetVelouraLore(RoomFeature feature)
    {
        var fragments = new List<LoreFragment>
        {
            new()
            {
                Text = new[]
                {
                    "Rose petals, somehow still fragrant after centuries:",
                    "\"She loved so deeply that her heart became the world.\"",
                    "\"When the world broke, so did she.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Veloura"
            },
            new()
            {
                Text = new[]
                {
                    "A love letter, never delivered:",
                    "\"The Fading Heart taught us that love is not weakness.\"",
                    "\"It is the only strength that matters.\"",
                    "\"Remember this when you face her.\""
                },
                GrantsExperience = true,
                AffectsAlignment = true,
                AlignmentShift = 10
            }
        };
        return fragments[random.Next(fragments.Count)];
    }

    private LoreFragment GetThorgrimLore(RoomFeature feature)
    {
        var fragments = new List<LoreFragment>
        {
            new()
            {
                Text = new[]
                {
                    "Court records, brittle with age:",
                    "\"The Unjust Judge was once called The Righteous.\"",
                    "\"But justice without mercy becomes cruelty.\"",
                    "\"And he had forgotten mercy long before the breaking.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Thorgrim"
            }
        };
        return fragments[random.Next(fragments.Count)];
    }

    private LoreFragment GetNocturaLore(RoomFeature feature)
    {
        var fragments = new List<LoreFragment>
        {
            new()
            {
                Text = new[]
                {
                    "The shadows seem to whisper:",
                    "\"She was not always the Shadow Queen.\"",
                    "\"Once, she was the Light's own sister.\"",
                    "\"What changed her? The same thing that will change you.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Noctura",
                AffectsAlignment = true,
                AlignmentShift = -5
            },
            new()
            {
                Text = new[]
                {
                    "A chill wind carries a scent of night-blooming flowers.",
                    "Scratched into the wall in desperate handwriting:",
                    "\"The shadows that took her smelled of midnight gardens.\"",
                    "\"She was grace itself. And then she was gone.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Noctura",
                AffectsAlignment = true,
                AlignmentShift = -5
            },
            new()
            {
                Text = new[]
                {
                    "Dark petals are pressed between the pages of an old journal:",
                    "\"She watched him from the shadows, her brother,",
                    "  the Light -- and felt something a sister should not.\"",
                    "\"When he chose another, the shadows grew teeth.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Noctura",
                AffectsAlignment = true,
                AlignmentShift = -10
            }
        };
        return fragments[random.Next(fragments.Count)];
    }

    private LoreFragment GetAurelionLore(RoomFeature feature)
    {
        var fragments = new List<LoreFragment>
        {
            new()
            {
                Text = new[]
                {
                    "Light dances across ancient script:",
                    "\"The Dimming Light burns brightest before going dark.\"",
                    "\"He still believes he can save everyone.\"",
                    "\"That belief may be his salvation... or his doom.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Aurelion",
                AffectsAlignment = true,
                AlignmentShift = 15
            },
            new()
            {
                Text = new[]
                {
                    "A faded mural shows two figures -- one radiant, one gentle.",
                    "Beneath it, barely legible:",
                    "\"Alethia was his light. His grace. His reason.\"",
                    "\"When she was taken, his light began to dim.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Aurelion",
                AffectsAlignment = true,
                AlignmentShift = 15
            },
            new()
            {
                Text = new[]
                {
                    "A prayer is carved into the stone, worn smooth by time:",
                    "\"Alethia, beloved of the Light, whose grace healed",
                    "  all wounds and whose laughter silenced all sorrow.\"",
                    "\"She was murdered. And the Light has never recovered.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Aurelion",
                AffectsAlignment = true,
                AlignmentShift = 20
            }
        };
        return fragments[random.Next(fragments.Count)];
    }

    private LoreFragment GetTerravokLore(RoomFeature feature)
    {
        var fragments = new List<LoreFragment>
        {
            new()
            {
                Text = new[]
                {
                    "The stone itself seems to speak:",
                    "\"The Worldbreaker sleeps, but dreams.\"",
                    "\"In his dreams, mountains rise and fall.\"",
                    "\"Pray he does not dream of you.\""
                },
                GrantsExperience = true,
                RevealsOldGod = "Terravok"
            }
        };
        return fragments[random.Next(fragments.Count)];
    }

    private LoreFragment GetThemeLore(DungeonTheme theme, int level, RoomFeature feature)
    {
        var fragments = theme switch
        {
            DungeonTheme.Catacombs => new List<LoreFragment>
            {
                new()
                {
                    Text = new[]
                    {
                        "An epitaph, surprisingly well-preserved:",
                        "\"Here lies one who remembered.\"",
                        "\"May the next cycle treat them kinder.\""
                    },
                    GrantsExperience = true
                },
                new()
                {
                    Text = new[]
                    {
                        "Scratched into the wall by desperate fingers:",
                        "\"They told me I had lived before.\"",
                        "\"I did not believe them.\"",
                        "\"Now I remember everything.\""
                    },
                    GrantsExperience = true
                }
            },
            DungeonTheme.Sewers => new List<LoreFragment>
            {
                new()
                {
                    Text = new[]
                    {
                        "Scratched into the slimy brick with a rusted nail:",
                        "\"The water flows down. Always down.\"",
                        "\"But I have seen it flow backward.\"",
                        "\"Time itself is confused in this place.\""
                    },
                    GrantsExperience = true
                },
                new()
                {
                    Text = new[]
                    {
                        "A waterlogged journal, barely legible:",
                        "\"They built these tunnels to forget what lies beneath.\"",
                        "\"But the water remembers. It always remembers.\""
                    },
                    GrantsExperience = true
                }
            },
            DungeonTheme.Caverns => new List<LoreFragment>
            {
                new()
                {
                    Text = new[]
                    {
                        "Luminous fungi spell out words on the cave wall:",
                        "\"The stone was here before the gods.\"",
                        "\"It will be here after they are forgotten.\""
                    },
                    GrantsExperience = true
                },
                new()
                {
                    Text = new[]
                    {
                        "An old prospector's last entry, carved into bedrock:",
                        "\"I dug too deep and found the Ocean.\"",
                        "\"Not water -- something older. Something that knows my name.\""
                    },
                    GrantsExperience = true
                }
            },
            DungeonTheme.AncientRuins => new List<LoreFragment>
            {
                new()
                {
                    Text = new[]
                    {
                        "Ancient text, partially translated:",
                        "\"The cycle was not always a prison.\"",
                        "\"Once, it was a gift - a chance to learn.\"",
                        "\"Manwe twisted it when he lost faith in us.\""
                    },
                    GrantsExperience = true
                },
                new()
                {
                    Text = new[]
                    {
                        "A scholar's final notes:",
                        "\"Seven Seals. Seven Truths. Seven chances.\"",
                        "\"But the eighth truth was hidden from us.\"",
                        "\"Find it, and the cycle ends.\""
                    },
                    GrantsExperience = true
                }
            },
            DungeonTheme.DemonLair => new List<LoreFragment>
            {
                new()
                {
                    Text = new[]
                    {
                        "Words burned into the stone floor, still smoldering:",
                        "\"We were not always demons.\"",
                        "\"We were the first to remember -- and the gods punished us for it.\""
                    },
                    GrantsExperience = true
                },
                new()
                {
                    Text = new[]
                    {
                        "A warning scrawled in ash across a charred altar:",
                        "\"Manwe fears what sleeps beneath his throne.\"",
                        "\"The Ocean does not serve the gods. The gods serve it.\""
                    },
                    GrantsExperience = true
                }
            },
            DungeonTheme.FrozenDepths => new List<LoreFragment>
            {
                new()
                {
                    Text = new[]
                    {
                        "Words preserved in the ice, as if spoken yesterday:",
                        "\"I froze myself so I would not forget.\"",
                        "\"When the thaw comes, tell them: the cycle can be broken.\""
                    },
                    GrantsExperience = true
                },
                new()
                {
                    Text = new[]
                    {
                        "A frozen traveler's final thought, etched into frost:",
                        "\"Cold stops the cycle. Nothing changes here.\"",
                        "\"Perhaps that is its own kind of mercy.\""
                    },
                    GrantsExperience = true
                }
            },
            DungeonTheme.VolcanicPit => new List<LoreFragment>
            {
                new()
                {
                    Text = new[]
                    {
                        "Letters forged in cooled magma, impossibly precise:",
                        "\"The fire remembers every soul it has consumed.\"",
                        "\"Each one returns. Each one burns again.\"",
                        "\"This is Manwe's mercy.\""
                    },
                    GrantsExperience = true
                },
                new()
                {
                    Text = new[]
                    {
                        "A blacksmith's prayer, hammered into volcanic glass:",
                        "\"I forge weapons to fight gods.\"",
                        "\"They break. I reforge. They break again.\"",
                        "\"But each blade is sharper than the last.\""
                    },
                    GrantsExperience = true
                }
            },
            DungeonTheme.AbyssalVoid => new List<LoreFragment>
            {
                new()
                {
                    Text = new[]
                    {
                        "The darkness itself seems to whisper:",
                        "\"You have reached the edge of what Manwe created.\"",
                        "\"Beyond this, only the Ocean remains.\"",
                        "\"Step forward, and remember everything.\""
                    },
                    GrantsExperience = true
                },
                new()
                {
                    Text = new[]
                    {
                        "Floating in the void, glowing faintly with their own light:",
                        "\"This is where the first cycle began.\"",
                        "\"And where the last one will end.\"",
                        "\"Are you the one who finally remembers?\""
                    },
                    GrantsExperience = true
                }
            },
            _ => new List<LoreFragment>
            {
                new()
                {
                    Text = new[]
                    {
                        "Someone has been here before you.",
                        "They left a message: \"Trust your instincts.\"",
                        "\"The answer is always in the question.\""
                    },
                    GrantsExperience = true
                }
            }
        };

        return fragments[random.Next(fragments.Count)];
    }

    #endregion

    #region Skill Challenge

    /// <summary>
    /// 1.3.24: a feature that can fail or be left alone is shown by its name and look first; "You open the ..." comes
    /// only with the success (ShowFeatureDone).
    /// </summary>
    private static void ShowFeatureBeforeTheOutcome(RoomFeature feature, TerminalEmulator terminal)
    {
        terminal.WriteLine(feature.Name, "yellow");
        UsurperRemake.UI.UIHelper.WriteRow(terminal, feature.Description, "cyan");
    }

    private static void ShowFeatureDone(RoomFeature feature, TerminalEmulator terminal) =>
        terminal.WriteLine(Loc.Get("feature.interact_with", feature.Interaction.ToString().ToLower(), feature.Name), "cyan");

    private async Task HandleSkillChallenge(RoomFeature feature, Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome)
    {
        // Determine which stat to test based on feature type
        var (stat, statValue) = GetRelevantStat(feature, player);
        string statName = StatLabel(stat);

        ShowFeatureBeforeTheOutcome(feature, terminal);
        terminal.WriteLine("");
        await Pacing.Wait(600);

        // Determine difficulty based on dungeon level
        // DC scales gently: 8 at floor 1, 20 at floor 50, 33 at floor 100
        int difficulty = 8 + (level / 4);
        int roll = random.Next(1, 21);
        // v0.57.9 (Lumina report: Int 967 capped to +20, feature check failed at floor 94):
        // previous cap of 20 meant every stat over 200 contributed nothing to the check,
        // which defeated the whole point of a Magician building Intelligence. The comment
        // about "trivializing checks at endgame" was also backwards -- capping at 20 makes
        // floor-94 checks feel random for a committed caster, where they should feel like
        // confident wins. Raised the cap to 40. Stat 400+ now caps out, which at the
        // maximum DC of 33 means auto-pass for a committed specialist; mid-stat (100-300)
        // still has a meaningful roll; low-stat (<100) is still mostly at the mercy of d20.
        int statBonus = Math.Min(statValue / 10, 40);
        int total = roll + statBonus;
        bool success = total >= difficulty;

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("feature.stat_check", statName, difficulty));
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("feature.roll_result", roll, statBonus, statName, total));
        await Pacing.Wait(800);
        terminal.WriteLine("");

        if (success)
        {
            await HandleSkillSuccess(feature, player, level, terminal, outcome, stat);
        }
        else
        {
            await HandleSkillFailure(feature, player, level, terminal, outcome, stat);
        }

        outcome.Success = success;
    }

    // v1.2.3: the stat code is the identifier the reward switch reads; the label is shown only.
    private (string stat, int value) GetRelevantStat(RoomFeature feature, Character player)
    {
        return feature.Interaction switch
        {
            FeatureInteraction.Open => ("STR", (int)player.Strength),
            FeatureInteraction.Search => ("INT", (int)player.Intelligence),
            FeatureInteraction.Read => ("INT", (int)player.Intelligence),
            FeatureInteraction.Take => ("DEX", (int)player.Dexterity),
            FeatureInteraction.Break => ("STR", (int)player.Strength),
            FeatureInteraction.Use => ("WIS", (int)player.Wisdom),
            FeatureInteraction.Enter => ("DEX", (int)player.Dexterity),
            _ => ("WIS", (int)player.Wisdom)
        };
    }

    private static string StatLabel(string stat) => stat switch
    {
        "STR" => Loc.Get("ui.stat_strength"),
        "INT" => Loc.Get("ui.stat_intelligence"),
        "DEX" => Loc.Get("ui.stat_dexterity"),
        _ => Loc.Get("ui.stat_wisdom")
    };

    private async Task HandleSkillSuccess(RoomFeature feature, Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome, string stat)
    {
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("feature.success"));
        ShowFeatureDone(feature, terminal);
        terminal.WriteLine("");
        await Pacing.Wait(500);

        // Better rewards for skill successes
        var rewardType = random.Next(100);

        if (rewardType < 30)
        {
            // Stat boost (temporary but useful)
            int boost = 2 + (level / 20);
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("feature.hidden_knowledge"));
            terminal.WriteLine(Loc.Get("feature.stat_boost", boost, StatLabel(stat)));

            // Apply temporary stat boost based on the stat code
            switch (stat)
            {
                // 1.3.6 G4: entries with no rounds, as before (the fight start clears them)
                case "STR": player.AddSlotBonus(BonusSlot.Attack, "feature_insight", boost, 0); break;
                case "DEX": player.AddSlotBonus(BonusSlot.Defense, "feature_insight", boost, 0); break;
                case "INT": player.Mana = Math.Min(player.MaxMana, player.Mana + boost * 5); break;
            }
        }
        else if (rewardType < 60)
        {
            // Good loot
            long gold = CalculateScaledReward(level, 100, 300);
            player.Gold += gold;
            terminal.SetColor("yellow");
            outcome.GoldLine(terminal, Loc.Get("feature.gold_reward", gold));
            outcome.GoldGained = gold;
        }
        else if (rewardType < 80)
        {
            // Healing potions
            int potions = 1 + (level / 30);
            player.Healing = Math.Min(player.MaxPotions, player.Healing + potions);
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("feature.find_potions", potions, potions > 1 ? "s" : ""));
        }
        else
        {
            // XP bonus
            long xp = CalculateScaledReward(level, 75, 200);
            player.Experience += xp;
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("feature.challenge_xp", xp));
            outcome.ExperienceGained = xp;
        }
    }

    private async Task HandleSkillFailure(RoomFeature feature, Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome, string stat)
    {
        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("feature.failed"));
        terminal.WriteLine("");
        await Pacing.Wait(500);

        var failureType = random.Next(100);

        if (failureType < 40)
        {
            // Minor consequence - small damage (never lethal)
            long damage = level + random.Next(1, 10);
            player.HP = Math.Max(1, player.HP - damage);
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("feature.failure_damage", damage));
            outcome.DamageTaken = damage;
        }
        else if (failureType < 70)
        {
            // No consequence, just failure
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("feature.nothing_happens"));
        }
        else
        {
            // Learn from failure
            long xp = CalculateScaledReward(level, 20, 50);
            player.Experience += xp;
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("feature.learn_mistake", xp));
            outcome.ExperienceGained = xp;
        }
    }

    #endregion

    #region Moral Choice

    private async Task HandleMoralChoice(RoomFeature feature, Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome, List<Character>? teammates)
    {
        var choice = GetMoralChoice(feature, level);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("feature.interact_with", feature.Interaction.ToString().ToLower(), feature.Name));
        terminal.WriteLine("");
        await Pacing.Wait(600);

        terminal.SetColor("white");
        foreach (var line in choice.Situation)
        {
            UIHelper.WriteRow(terminal, line);
            await Pacing.Wait(300);
        }

        bool mira = choice.HasWound && teammates?.Any(t => t is
            { IsCompanion: true, CompanionId: CompanionId.Mira, IsAlive: true, IsWaiting: false }) == true;
        bool examine = choice.HasWound && (mira || player.Class is CharacterClass.Cleric or CharacterClass.Paladin);
        string input;
        while (true)
        {
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("feature.what_do_you_do"), "yellow");
            terminal.WriteLine("");
            UIHelper.WriteRow(terminal, $"[1] {choice.Option1.Description}", "bright_cyan");
            UIHelper.WriteRow(terminal, $"[2] {choice.Option2.Description}", "bright_magenta");
            UIHelper.WriteRow(terminal, $"[3] {Loc.Get("feature.walk_away")}", "gray");
            if (examine)
                UIHelper.WriteRow(terminal, $"[4] {Loc.Get("dungeon.moral.dying_creature.examine")}", "cyan");
            terminal.WriteLine("");

            input = await terminal.GetValidChoice("> ", examine ? new[] { "1", "2", "3", "4" } : new[] { "1", "2", "3" }, "3");
            terminal.WriteLine("");
            if (input != "4") break;

            // Looking and answering cost nothing. The original decision still belongs to the player.
            examine = false;
            await ExamineWound(terminal, mira);
        }

        switch (input)
        {
            case "1":
                await ApplyMoralChoice(player, choice.Option1, terminal, outcome, level);
                break;
            case "2":
                await ApplyMoralChoice(player, choice.Option2, terminal, outcome, level);
                break;
            default:
                terminal.SetColor("gray");
                if (choice.HasWound)
                    UIHelper.WriteRow(terminal, Loc.Get("dungeon.moral.dying_creature.leave"));
                else
                {
                    terminal.WriteLine(Loc.Get("feature.not_your_concern"));
                    terminal.WriteLine(Loc.Get("feature.wisdom_walk_away"));
                }
                break;
        }

        outcome.ChoiceMade = true;
    }

    private static async Task ExamineWound(TerminalEmulator terminal, bool mira)
    {
        bool remembers = StoryProgressionSystem.Instance?.HasStoryFlag(StrangerEncounterSystem.ComfortInSleep) == true;
        UIHelper.WriteRow(terminal, Loc.Get(mira ? "dungeon.moral.dying_creature.mira" : "dungeon.moral.dying_creature.wound"), "cyan");
        UIHelper.WriteRow(terminal, Loc.Get("dungeon.moral.dying_creature.waking"), "white");
        terminal.WriteLine("");
        UIHelper.WriteRow(terminal, $"[1] {Loc.Get("dungeon.moral.dying_creature.unsure")}", "white");
        if (remembers)
            UIHelper.WriteRow(terminal, $"[2] {Loc.Get("dungeon.moral.dying_creature.comfort")}", "white");
        UIHelper.WriteRow(terminal, $"[0] {Loc.Get("dungeon.moral.dying_creature.silence")}", "gray");
        var reply = await terminal.GetValidChoice("> ", remembers ? new[] { "1", "2", "0" } : new[] { "1", "0" }, "0");
        UIHelper.WriteRow(terminal, Loc.Get(reply switch
        {
            "1" => "dungeon.moral.dying_creature.honest",
            "2" => "dungeon.moral.dying_creature.name",
            _ => "dungeon.moral.dying_creature.hand"
        }), "cyan");
    }

    private async Task ApplyMoralChoice(Character player, MoralOption option, TerminalEmulator terminal,
        FeatureOutcome outcome, int level)
    {
        terminal.SetColor(option.IsLight ? "bright_yellow" : "dark_magenta");
        foreach (var line in option.ResultText.Split('\n'))
            UIHelper.WriteRow(terminal, line);
        terminal.WriteLine("");
        await Pacing.Wait(500);

        // Apply alignment shift to Chivalry/Darkness
        if (option.AlignmentShift != 0)
        {
            // v0.57.12: paired movement -- soul-path choices also cleanse the opposite scale
            int amount = Math.Abs(option.AlignmentShift);
            bool good = option.AlignmentShift > 0;
            AlignmentSystem.Instance.ChangeAndReport(player, amount, good, good ? "feature.soul_light" : "feature.soul_dark",
                terminal, good ? "bright_cyan" : "dark_red", good ? "feature.soul_toward_light" : "feature.soul_toward_darkness");
        }

        // Apply rewards/consequences
        if (option.GoldReward != 0)
        {
            player.Gold += option.GoldReward;
            terminal.SetColor(option.GoldReward > 0 ? "yellow" : "red");
            if (option.GoldReward > 0) outcome.GoldLine(terminal, Loc.Get("feature.reward_gold_plus", option.GoldReward));
            else terminal.WriteLine(Loc.Get("feature.reward_gold_minus", option.GoldReward));
            outcome.GoldGained = option.GoldReward;
        }

        if (option.ExperienceReward != 0)
        {
            long scaledXP = CalculateScaledReward(level, (int)option.ExperienceReward, (int)(option.ExperienceReward * 2));
            player.Experience += scaledXP;
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("feature.reward_xp", scaledXP));
            outcome.ExperienceGained = scaledXP;
        }

        if (option.HealthChange != 0)
        {
            long before = player.HP;
            player.HP = Math.Clamp(before + option.HealthChange, 1, player.MaxHP);
            long applied = player.HP - before;
            if (applied > 0)
                terminal.WriteLine(Loc.Get("feature.reward_hp_plus", applied), "green");
            else if (applied < 0)
                terminal.WriteLine(Loc.Get("feature.reward_hp_minus", applied), "red");
            else if (option.HealthChange > 0)
                terminal.WriteLine(Loc.Get("settlement.already_full_hp"), "gray");
        }

        outcome.Success = true;
    }

    private MoralChoice GetMoralChoice(RoomFeature feature, int level)
    {
        var choices = new List<MoralChoice>
        {
            new()
            {
                HasWound = true,
                Situation = new[]
                {
                    Loc.Get("dungeon.moral.dying_creature.sit.0"),
                    Loc.Get("dungeon.moral.dying_creature.sit.1"),
                    Loc.Get("dungeon.moral.dying_creature.sit.2")
                },
                Option1 = new MoralOption
                {
                    Description = Loc.Get("dungeon.moral.dying_creature.opt1_desc"),
                    ResultText = Loc.Get("dungeon.moral.dying_creature.opt1_result"),
                    AlignmentShift = 5,
                    ExperienceReward = 30,
                    IsLight = true
                },
                Option2 = new MoralOption
                {
                    Description = Loc.Get("dungeon.moral.dying_creature.opt2_desc"),
                    ResultText = Loc.Get("dungeon.moral.dying_creature.opt2_result"),
                    AlignmentShift = -10,
                    GoldReward = 50,
                    IsLight = false
                }
            },
            new()
            {
                Situation = new[]
                {
                    Loc.Get("dungeon.moral.stolen_gold.sit.0"),
                    Loc.Get("dungeon.moral.stolen_gold.sit.1"),
                    Loc.Get("dungeon.moral.stolen_gold.sit.2"),
                    Loc.Get("dungeon.moral.stolen_gold.sit.3")
                },
                Option1 = new MoralOption
                {
                    Description = Loc.Get("dungeon.moral.stolen_gold.opt1_desc"),
                    ResultText = Loc.Get("dungeon.moral.stolen_gold.opt1_result"),
                    AlignmentShift = -3,
                    GoldReward = 100,
                    IsLight = false
                },
                Option2 = new MoralOption
                {
                    Description = Loc.Get("dungeon.moral.stolen_gold.opt2_desc"),
                    ResultText = Loc.Get("dungeon.moral.stolen_gold.opt2_result"),
                    AlignmentShift = 15,
                    ExperienceReward = 50,
                    IsLight = true
                }
            },
            new()
            {
                Situation = new[]
                {
                    Loc.Get("dungeon.moral.magical_trap.sit.0"),
                    Loc.Get("dungeon.moral.magical_trap.sit.1"),
                    Loc.Get("dungeon.moral.magical_trap.sit.2")
                },
                Option1 = new MoralOption
                {
                    Description = Loc.Get("dungeon.moral.magical_trap.opt1_desc"),
                    ResultText = Loc.Get("dungeon.moral.magical_trap.opt1_result"),
                    AlignmentShift = 10,
                    ExperienceReward = 40,
                    IsLight = true
                },
                Option2 = new MoralOption
                {
                    Description = Loc.Get("dungeon.moral.magical_trap.opt2_desc"),
                    ResultText = Loc.Get("dungeon.moral.magical_trap.opt2_result"),
                    AlignmentShift = -5,
                    HealthChange = 20, // Easier path forward
                    IsLight = false
                }
            },
            new()
            {
                Situation = new[]
                {
                    Loc.Get("dungeon.moral.fallen_spirit.sit.0"),
                    Loc.Get("dungeon.moral.fallen_spirit.sit.1"),
                    Loc.Get("dungeon.moral.fallen_spirit.sit.2"),
                    Loc.Get("dungeon.moral.fallen_spirit.sit.3")
                },
                Option1 = new MoralOption
                {
                    Description = Loc.Get("dungeon.moral.fallen_spirit.opt1_desc"),
                    ResultText = Loc.Get("dungeon.moral.fallen_spirit.opt1_result"),
                    AlignmentShift = 20,
                    ExperienceReward = 75,
                    HealthChange = 50, // Blessing
                    IsLight = true
                },
                Option2 = new MoralOption
                {
                    Description = Loc.Get("dungeon.moral.fallen_spirit.opt2_desc"),
                    ResultText = Loc.Get("dungeon.moral.fallen_spirit.opt2_result"),
                    AlignmentShift = -20,
                    GoldReward = 300,
                    IsLight = false
                }
            }
        };

        return choices[random.Next(choices.Count)];
    }

    #endregion

    #region Class Specific

    private async Task HandleClassSpecific(RoomFeature feature, Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome, List<Character>? teammates = null)
    {
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("feature.interact_with", feature.Interaction.ToString().ToLower(), feature.Name));
        terminal.WriteLine("");
        await Pacing.Wait(600);

        var className = player.Class.ToString();
        terminal.SetColor("bright_magenta");
        var article = "aeiouAEIOU".Contains(className[0]) ? "an" : "a";
        terminal.WriteLine(Loc.Get("feature.class_training_reveals", article, className));
        terminal.WriteLine("");
        await Pacing.Wait(400);

        await ApplyClassSpecificBonus(player, level, terminal, outcome, teammates);

        outcome.Success = true;
    }

    private async Task ApplyClassSpecificBonus(Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome, List<Character>? teammates = null)
    {
        switch (player.Class)
        {
            case CharacterClass.Warrior:
            case CharacterClass.Barbarian:
                terminal.SetColor("bright_red");
                terminal.WriteLine(Loc.Get("feature.spot_weaknesses"));
                terminal.WriteLine(Loc.Get("feature.next_battle_easier"));
                player.AddSlotBonus(BonusSlot.Attack, Character.FeatureWeaknessSource, 5 + (level / 10), 0);   // 1.3.6 G4: no rounds; 1.3.7: the next fight keeps it
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("feature.attack_power_bonus", 5 + (level / 10)));
                break;

            case CharacterClass.Magician:
            case CharacterClass.Sage:
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("feature.magical_residue"));
                terminal.WriteLine(Loc.Get("feature.absorb_magic"));
                int manaGain = 10 + (level / 5);
                player.Mana = Math.Min(player.MaxMana, player.Mana + manaGain);
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("feature.mana_restored", manaGain));
                break;

            case CharacterClass.Cleric:
            case CharacterClass.Paladin:
                // Player report (Lv.20 cleric): self-only heal here was redundant -- the
                // cleric is back-row, rarely needs healing, and "if the cleric needs
                // healing something already went bad." Class fantasy fits a party-wide
                // divine presence radiating from the feature, not a pocket heal for the
                // caster. Heal player and every alive teammate for 25% MaxHP each.
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("feature.divine_presence"));
                long playerHeal = player.MaxHP / 4;
                long playerHpBefore = player.HP;
                player.HP = Math.Min(player.MaxHP, player.HP + playerHeal);
                long actualPlayerHeal = player.HP - playerHpBefore;
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("feature.divine_heal", actualPlayerHeal));
                if (teammates != null && teammates.Count > 0)
                {
                    int healedCount = 0;
                    foreach (var ally in teammates)
                    {
                        if (ally == null || !ally.IsAlive) continue;
                        long allyHeal = ally.MaxHP / 4;
                        long allyHpBefore = ally.HP;
                        ally.HP = Math.Min(ally.MaxHP, ally.HP + allyHeal);
                        long actualAllyHeal = ally.HP - allyHpBefore;
                        if (actualAllyHeal > 0)
                        {
                            if (ally.IsCompanion) CompanionSystem.Instance.SyncCompanionHP(ally);
                            terminal.WriteLine(Loc.Get("feature.divine_heal_ally", ally.DisplayName, actualAllyHeal));
                            healedCount++;
                        }
                    }
                    if (healedCount == 0 && teammates.Any(t => t != null && t.IsAlive))
                    {
                        // Everyone else is already at full HP -- keep the radiance flavor
                        // line so the party-wide effect is visible even when there's nothing
                        // to mend.
                        terminal.WriteLine(Loc.Get("feature.divine_heal_all_full"));
                    }
                }
                break;

            case CharacterClass.Assassin:
                terminal.SetColor("dark_gray");
                terminal.WriteLine(Loc.Get("feature.hidden_passages"));
                terminal.WriteLine(Loc.Get("feature.hidden_supplies"));
                int vials = 1 + (level / 25);
                player.PoisonVials = Math.Min(GameConfig.MaxPoisonVials, player.PoisonVials + vials);
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("feature.poison_vials", vials, vials > 1 ? "s" : "", player.PoisonVials));
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("feature.coat_blade_hint"));
                break;

            case CharacterClass.Ranger:
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("feature.wilderness_resources"));
                long gold = CalculateScaledReward(level, 50, 150);
                player.Gold += gold;
                int healing = 1;
                player.Healing = Math.Min(player.MaxPotions, player.Healing + healing);
                terminal.SetColor("yellow");
                outcome.GoldLine(terminal, Loc.Get("feature.sellable_materials", gold));
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("feature.herbal_remedy"));
                outcome.GoldGained = gold;
                break;

            case CharacterClass.Bard:
                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("feature.old_song"));
                terminal.WriteLine(Loc.Get("feature.melody_secrets"));
                long xp = CalculateScaledReward(level, 75, 175);
                player.Experience += xp;
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("feature.bardic_xp", xp));
                outcome.ExperienceGained = xp;
                break;

            default:
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("feature.find_useful"));
                long defaultGold = CalculateScaledReward(level, 30, 100);
                player.Gold += defaultGold;
                terminal.SetColor("yellow");
                outcome.GoldLine(terminal, Loc.Get("feature.plus_gold", defaultGold));
                outcome.GoldGained = defaultGold;
                break;
        }
    }

    #endregion

    #region Risk Reward

    private async Task HandleRiskReward(RoomFeature feature, Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome)
    {
        ShowFeatureBeforeTheOutcome(feature, terminal);
        terminal.WriteLine("");
        await Pacing.Wait(600);

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("feature.looks_dangerous"));
        terminal.WriteLine("");

        // Show the risk/reward proposition
        long potentialGold = CalculateScaledReward(level, 200, 500);
        long potentialDamage = (level * 3) + random.Next(10, 30);
        int successChance = 50 + (int)(player.Dexterity / 5) + (int)(player.Intelligence / 10);
        successChance = Math.Clamp(successChance, 20, 85);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("feature.potential_reward", potentialGold));
        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("feature.potential_risk", potentialDamage));
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("feature.success_chance", successChance));
        terminal.WriteLine("");

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("feature.take_risk"));

        // v1.1.15: yes or no; anything else asks again
        if (await terminal.AskYesNoAsync("> "))
        {
            int roll = random.Next(100);
            terminal.WriteLine("");

            if (roll < successChance)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("feature.success"));
                ShowFeatureDone(feature, terminal);
                terminal.WriteLine(Loc.Get("feature.extract_treasure"));
                player.Gold += potentialGold;
                terminal.SetColor("yellow");
                outcome.GoldLine(terminal, Loc.Get("feature.plus_gold", potentialGold));
                outcome.GoldGained = potentialGold;
                outcome.Success = true;
            }
            else
            {
                terminal.SetColor("bright_red");
                terminal.WriteLine(Loc.Get("feature.failed"));
                terminal.WriteLine(Loc.Get("feature.trap_springs"));
                player.HP = Math.Max(1, player.HP - potentialDamage);
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("feature.minus_hp", potentialDamage));
                outcome.DamageTaken = potentialDamage;
                outcome.Success = false;

                // But you might still get something
                if (random.Next(100) < 30)
                {
                    long partialGold = potentialGold / 3;
                    player.Gold += partialGold;
                    terminal.SetColor("yellow");
                    outcome.GoldLine(terminal, Loc.Get("feature.grabbed_gold", partialGold));
                    outcome.GoldGained = partialGold;
                }
            }
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("feature.wisdom_leave"));
            terminal.WriteLine(Loc.Get("feature.leave_undisturbed"));
        }
    }

    #endregion

    #region Memory Trigger

    private async Task HandleMemoryTrigger(RoomFeature feature, Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome)
    {
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("feature.interact_with", feature.Interaction.ToString().ToLower(), feature.Name));
        terminal.WriteLine("");
        await Pacing.Wait(600);

        terminal.SetColor("bright_magenta");
        terminal.WriteLine(Loc.Get("feature.feels_familiar"));
        terminal.WriteLine("");
        await Pacing.Wait(800);

        // Trigger amnesia system memory
        var memory = GetMemoryFragment(level);

        terminal.SetColor("dark_magenta");
        terminal.WriteLine(Loc.Get("feature.memory_surfaces"));
        terminal.WriteLine("");
        terminal.SetColor("white");

        foreach (var line in memory.Text)
        {
            terminal.WriteLine($"  \"{ResolveLoreLine(line)}\"");
            await Pacing.Wait(500);
        }

        terminal.WriteLine("");
        await Pacing.Wait(500);

        // The memory system uses enum-based fragments, so just display the thematic text
        // This creates atmosphere without requiring tight integration
        // Slight mental boost from memory recovery. v1.1.15: through MentalSystem.Change (capped)
        int mentalBefore = player.Mental;
        MentalSystem.Change(player, GameConfig.MentalMemoryRecoveryGain);
        MentalUi.AnnounceMentalChange(terminal, player, mentalBefore);

        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("feature.memory_fades"));

        // Grant XP for memory discovery
        long xp = CalculateScaledReward(level, 50, 150);
        player.Experience += xp;
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("feature.plus_xp", xp));
        outcome.ExperienceGained = xp;
        outcome.MemoryTriggered = true;
        outcome.Success = true;
    }

    private FeatureMemoryFragment GetMemoryFragment(int level)
    {
        var fragments = new List<FeatureMemoryFragment>
        {
            new()
            {
                FragmentId = "past_life_1",
                Text = new[]
                {
                    "You've been here before.",
                    "Not in this life. But before.",
                    "How many times have you walked these halls?"
                }
            },
            new()
            {
                FragmentId = "the_letter",
                Text = new[]
                {
                    "The letter in your handwriting...",
                    "You remember writing it now.",
                    "But you don't remember why."
                }
            },
            new()
            {
                FragmentId = "the_stranger",
                Text = new[]
                {
                    "There was someone with you.",
                    "Someone who promised to help you remember.",
                    "Where did they go?"
                }
            },
            new()
            {
                FragmentId = "the_cycle",
                Text = new[]
                {
                    "Death is not the end.",
                    "You know this because you remember dying.",
                    "And waking. And dying again."
                }
            },
            new()
            {
                FragmentId = "manwe_truth",
                Text = new[]
                {
                    "The Creator did not create the cycle.",
                    "He is as trapped as you are.",
                    "But he has forgotten this."
                }
            }
        };

        // Higher level = deeper memories
        int maxIndex = Math.Min(fragments.Count - 1, level / 20);
        return fragments[random.Next(0, maxIndex + 1)];
    }

    #endregion

    #region Ocean Insight

    private async Task HandleOceanInsight(RoomFeature feature, Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome)
    {
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("feature.interact_with", feature.Interaction.ToString().ToLower(), feature.Name));
        terminal.WriteLine("");
        await Pacing.Wait(600);

        terminal.SetColor("bright_blue");
        terminal.WriteLine(Loc.Get("feature.everything_stops"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        var insight = GetOceanInsight(level);

        terminal.SetColor("bright_cyan");
        foreach (var line in insight.Text)
        {
            terminal.WriteLine($"  {ResolveLoreLine(line)}");
            await Pacing.Wait(600);
        }

        terminal.WriteLine("");
        await Pacing.Wait(800);

        var result = OceanPhilosophySystem.Instance?.RecordInsight("feature:" + insight.InsightType, player);
        if (result == OceanPhilosophySystem.InsightResult.Gained)
        {
            outcome.OceanInsightGained = true;
            terminal.WriteLine(Loc.Get("feature.feel_different"), "bright_magenta");
        }
        else if (result != null)
        {
            terminal.WriteLine(Loc.Get(result == OceanPhilosophySystem.InsightResult.Blocked
                ? "ocean.insight_blocked" : "ocean.insight_familiar"), "gray");
        }

        // Ocean insights grant significant XP
        long xp = CalculateScaledReward(level, 100, 250);
        player.Experience += xp;
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("feature.plus_xp", xp));
        outcome.ExperienceGained = xp;
        outcome.Success = true;
    }

    private FeatureOceanInsight GetOceanInsight(int level)
    {
        var insights = new List<FeatureOceanInsight>
        {
            new()
            {
                InsightType = "wave_self",
                Text = new[]
                {
                    "You are not a wave fighting the ocean.",
                    "You ARE the ocean, dreaming of being a wave.",
                    "When you understand this, truly understand...",
                    "The dream ends."
                }
            },
            new()
            {
                InsightType = "cycle_nature",
                Text = new[]
                {
                    "The cycle is not punishment.",
                    "It is opportunity.",
                    "Each life, you remember a little more.",
                    "One day, you will remember everything."
                }
            },
            new()
            {
                InsightType = "god_truth",
                Text = new[]
                {
                    "The Old Gods are not your enemies.",
                    "They are your forgotten family.",
                    "Broken, yes. Corrupted, yes.",
                    "But still... family."
                }
            },
            new()
            {
                InsightType = "identity",
                Text = new[]
                {
                    "Who are you?",
                    "Not your name. Names are waves.",
                    "Who are you beneath the name?",
                    "Beneath the memories?",
                    "Beneath the self?"
                }
            },
            new()
            {
                InsightType = "final_truth",
                Text = new[]
                {
                    "There is no hero.",
                    "There is no villain.",
                    "There is only the ocean,",
                    "dreaming itself into waves,",
                    "and waking up."
                }
            }
        };

        // Higher level = deeper insights
        int maxIndex = Math.Min(insights.Count - 1, level / 20);
        return insights[random.Next(0, maxIndex + 1)];
    }

    #endregion

    #region Standard Interaction

    private async Task HandleStandardInteraction(RoomFeature feature, Character player, int level,
        TerminalEmulator terminal, FeatureOutcome outcome)
    {
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("feature.interact_with", feature.Interaction.ToString().ToLower(), feature.Name));
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(feature.Description);
        terminal.WriteLine("");
        await Pacing.Wait(800);

        // Standard outcomes but still level-scaled
        var roll = random.Next(100);

        if (roll < 35)
        {
            long gold = CalculateScaledReward(level, 30, 100);
            player.Gold += gold;
            terminal.SetColor("yellow");
            outcome.GoldLine(terminal, Loc.Get("feature.find_gold", gold));
            outcome.GoldGained = gold;
        }
        else if (roll < 55)
        {
            long xp = CalculateScaledReward(level, 25, 75);
            player.Experience += xp;
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("feature.learn_something", xp));
            outcome.ExperienceGained = xp;
        }
        else if (roll < 70)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("feature.nothing_interest"));
        }
        else if (roll < 85)
        {
            int potion = 1;
            player.Healing = Math.Min(player.MaxPotions, player.Healing + potion);
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("feature.find_healing_potion"));
        }
        else
        {
            long damage = level + random.Next(5, 15);
            player.HP = Math.Max(1, player.HP - damage);
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("feature.trap_damage", damage));
            outcome.DamageTaken = damage;
        }

        outcome.Success = roll < 85; // Not a trap = success
    }

    #endregion

    #region Utility

    private long CalculateScaledReward(int level, int baseMin, int baseMax)
    {
        // Rewards scale with level^1.5 to stay relevant
        double multiplier = Math.Pow(level, 1.5) / 10.0;
        multiplier = Math.Max(1.0, multiplier);

        int baseReward = random.Next(baseMin, baseMax + 1);
        // v0.65.3: dungeon features are much rarer now (see DungeonGenerator.GenerateRoomFeatures),
        // so each reward is bumped to compensate -- the ones you find should feel worth it.
        return (long)(baseReward * multiplier * GameConfig.DungeonFeatureRewardMultiplier);
    }

    #endregion
}

#region Data Classes

public enum FeatureInteractionType
{
    Standard,
    LoreDiscovery,
    SkillChallenge,
    MoralChoice,
    ClassSpecific,
    RiskReward,
    MemoryTrigger,
    OceanInsight
}

public class FeatureOutcome
{
    public bool Success { get; set; }
    public long GoldGained { get; set; }

    // The dungeon prints the receipt after the split and before the final key.
    // Standalone callers and solo players keep the original encounter text.
    internal bool SettleInDungeon { get; init; }
    internal List<string> SoloGoldLines { get; } = new();
    internal void GoldLine(TerminalEmulator terminal, string text)
    {
        if (SettleInDungeon) SoloGoldLines.Add(text);
        else UIHelper.WriteRow(terminal, text);
    }

    public long ExperienceGained { get; set; }
    public long DamageTaken { get; set; }
    public bool LoreDiscovered { get; set; }
    internal IReadOnlyList<string> LoreLines { get; set; } = Array.Empty<string>();
    internal bool IsBattleRecord { get; set; }

    internal void RememberRecord(StoryProgressionSystem? story, RoomFeature feature)
    {
        if (!IsBattleRecord || story == null) return;
        story.SetStoryFlag(StoryProgressionSystem.MaelkethBattleRecord, true);
        if (feature.ThemeKey == "dg.feat.cav.1")
            story.SetStoryFlag(StoryProgressionSystem.MaelkethCrystalRecord, true);
    }

    public bool MemoryTriggered { get; set; }
    public bool OceanInsightGained { get; set; }
    public bool ChoiceMade { get; set; }
}

public class LoreFragment
{
    internal bool IsBattleRecord { get; init; }
    public string[] Text { get; set; } = Array.Empty<string>();
    public bool GrantsExperience { get; set; }
    public bool AffectsAlignment { get; set; }
    public int AlignmentShift { get; set; }
    public string? RevealsOldGod { get; set; }
}

public class MoralChoice
{
    internal bool HasWound { get; init; }
    public string[] Situation { get; set; } = Array.Empty<string>();
    public MoralOption Option1 { get; set; } = new();
    public MoralOption Option2 { get; set; } = new();
}

public class MoralOption
{
    public string Description { get; set; } = "";
    public string ResultText { get; set; } = "";
    public int AlignmentShift { get; set; }
    public long GoldReward { get; set; }
    public long ExperienceReward { get; set; }
    public long HealthChange { get; set; }
    public bool IsLight { get; set; }
}

public class FeatureMemoryFragment
{
    public string FragmentId { get; set; } = "";
    public string[] Text { get; set; } = Array.Empty<string>();
}

public class FeatureOceanInsight
{
    public string InsightType { get; set; } = "";
    public string[] Text { get; set; } = Array.Empty<string>();
}

#endregion
