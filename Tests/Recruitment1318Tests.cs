using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class Narrative1318Tests
{
    [Theory]
    [InlineData(CompanionId.Vex, true)]
    [InlineData(CompanionId.Vex, false)]
    [InlineData(CompanionId.Melodia, true)]
    [InlineData(CompanionId.Melodia, false)]
    [InlineData(CompanionId.Aldric, true)]
    [InlineData(CompanionId.Aldric, false)]
    public async Task Reserve_AFullPartyOffersTheSwitchInsteadOfAnImmediateFight(CompanionId id, bool full)
    {
        var previousSave = SaveSystem.Instance;
        var dir = Directory.CreateTempSubdirectory("recruitment1318-");
        var delay = Pacing.Disabled;
        try
        {
            Pacing.Disabled = true;
            var backend = new FileSaveBackend();
            typeof(FileSaveBackend).GetField("baseSaveDirectory", Private)!.SetValue(backend, dir.FullName);
            SaveSystem.InitializeWithBackend(backend);
            player.Level = 30;
            var others = companions.GetAllCompanions().Where(x => x.Id != id).Take(full ? 4 : 3).ToList();
            foreach (var c in others) c.IsRecruited = true;
            Assert.True(companions.SetActiveCompanions(others.Select(c => c.Id).ToList()));
            var recruit = companions.GetCompanion(id)!;
            string text = Flat(id switch
            {
                CompanionId.Aldric => await Visit(_ => new InnLocation(), "TriggerAldricBanditEvent", new[] { "Y", "", "" }, recruit),
                CompanionId.Melodia => await Visit(_ => new MusicShopLocation(), "RecruitMelodia", new[] { "Y", "", "" }),
                _ => await Visit(_ => new InnLocation(), "AttemptCompanionRecruitment", new[] { "R", "", "" }, recruit)
            });
            Assert.True(recruit.IsRecruited);
            Assert.Equal(!full, recruit.IsActive);
            Assert.Equal(full, text.Contains(Loc.Get("companion.waits_tavern", recruit.Name)));
            Assert.Equal(full, text.Contains(Loc.Get("companion.reserve_switch")));
            Assert.DoesNotContain(Loc.Get("music_shop.party_full"), text);
            string active = id switch
            {
                CompanionId.Aldric => "inn.bandit.aldric_joined",
                CompanionId.Melodia => "music_shop.recruit_success3",
                _ => "inn.companion_fight_by_side"
            };
            Assert.Equal(!full, text.Contains(Loc.Get(active)));
            if (id == CompanionId.Melodia)
            {
                var revisit = await Visit(_ => new MusicShopLocation(), "RecruitMelodia", new[] { "" });
                Assert.Equal(!full, revisit.Contains(Loc.Get("music_shop.already_traveling")));
                Assert.Equal(full, revisit.Contains(Loc.Get("companion.reserve_switch")));
            }
        }
        finally
        {
            Pacing.Disabled = delay;
            typeof(SaveSystem).GetField("instance", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, previousSave);
            dir.Delete(true);
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Guard_TheReceiptAddressesOneGuardOrTheWholeWatch(string lang)
    {
        GameConfig.Language = lang;
        string one = InnLocation.GuardPosition(1);
        string two = InnLocation.GuardPosition(2);
        Assert.Equal(Loc.Get("inn.rent_guard_position"), one);
        Assert.Equal(Loc.Get("inn.rent_guards_position", 2), two);
        Assert.Contains("2", two);
        Assert.DoesNotContain("(s)", one + two);
        foreach (string row in new[] { one, two, Loc.Get("companion.reserve_switch") })
            Assert.True(UIHelper.VisibleLength(row) <= 79, row);
    }

    [Fact]
    public void QuestHint_VexHasTwoOtherRoutesBeforeTenDaysTogether()
    {
        var companion = companions.GetCompanion(CompanionId.Vex)!;
        Assert.Contains("second story scene", companion.LocQuestHint);
        Assert.Contains("10 real days", companion.LocQuestHint);
        Assert.Contains("floor 70+", companion.LocQuestHint);
    }
}
