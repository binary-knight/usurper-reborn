using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>1.3.26: a fight offers to save an Old God only to a hero who holds the Soulweaver's Loom, which the save itself
/// asks of every god, and the god's own artifact where it has one. Read through RunBossCombat for every row, artifact count
/// and dialogue of the Old God fixture.</summary>
[Collection("SharedGameSingletons")]
public class GodSaveOffer1326Tests
{
    private const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;

    public static IEnumerable<object[]> Gods() => OldGodBuild134Support.Rows().Select(r => new object[] { r.Row });

    private static async Task<bool> Offered(OldGodBossData god, int counted, (string Field, object Value)[] dialogue, bool loom, bool blade)
    {
        var before = OldGodBuild134Support.SetArtifacts(counted);
        bool? offered = null;
        try
        {
            if (loom) StoryProgressionSystem.Instance.CollectedArtifacts.Add(ArtifactType.SoulweaversLoom);
            if (blade) StoryProgressionSystem.Instance.CollectedArtifacts.Add(ArtifactType.SunforgedBlade);
            OldGodBossSystem.DialogueSeamForTests = s => OldGodBuild134Support.SetModifiers(s, dialogue);
            OldGodBossSystem.FightSeamForTests = (_, ctx) => offered = ctx.CanSave;
            await (Task<BossEncounterResult>)typeof(OldGodBossSystem).GetMethod("RunBossCombat", Inst)!
                .Invoke(new OldGodBossSystem(), new object[] { OldGodBuild134Support.Hero(), god, new TerminalEmulator(new MemoryStream(), new MemoryStream()) })!;
        }
        finally
        {
            OldGodBossSystem.DialogueSeamForTests = null;
            OldGodBossSystem.FightSeamForTests = null;
            OldGodBuild134Support.RestoreArtifacts(before);
        }
        return offered ?? throw new InvalidOperationException("RunBossCombat did not reach the fight seam");
    }

    [Theory]
    [MemberData(nameof(Gods))]
    public async Task ASaveIsOffered_OnlyWithTheLoom_AndTheGodsOwnArtifact(string row)
    {
        var god = OldGodBuild134Support.Rows().Single(r => r.Row == row).Data;
        foreach (int counted in OldGodBuild134Support.ArtifactCounts)
            foreach (var (name, fields) in OldGodBuild134Support.Dialogues)
                foreach (bool loom in new[] { false, true })
                    foreach (bool blade in new[] { false, true })
                    {
                        bool right = row switch
                        {
                            "Veloura" or "Noctura" or "Terravok" => loom,
                            "Aurelion" => loom && blade,
                            _ => false,   // Maelketh, Thorgrim, Manwe and Noctura's betrayal cannot be saved
                        };
                        bool offered = await Offered(god, counted, fields, loom, blade);
                        Assert.True(right == offered, $"{row}, {counted} artifacts, dialogue {name}, Loom {loom}, Blade {blade}: offered {offered}");
                    }
    }
}
