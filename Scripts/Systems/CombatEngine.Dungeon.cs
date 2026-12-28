using System.Collections.Generic;
using System.Linq;
using UsurperRemake.Systems;
using UsurperRemake.UI;

public partial class CombatEngine
{
    private bool PresentInParty(Character c) =>
        c != null && c.IsAlive && !c.IsDowned && !c.IsWaiting && !DetachedFollower(c);

    internal bool FightingAlone() => currentTeammates?.Any(PresentInParty) != true;

    // The floor belongs to this encounter. A summon has no room of its own.
    // Fights marked as story fights, including the post-Manwe betrayal, bypass cover.
    internal int GuardFloorFor(List<Monster> monsters, bool storyFight)
    {
        // Maelketh uses the original fight. Ordinary rooms on his floor still teach cover.
        if (storyFight || BossContext?.GodType == OldGodType.Maelketh) return 0;
        int floor = BossContext?.BossData?.DungeonFloor ?? monsters.FirstOrDefault()?.RoomFloor ?? 0;
        return floor >= DungeonBalance.GuardFloor ? floor : 0;
    }

    // The hint speaks of what comes before the first Old God, so it ends with his floor.
    internal static bool PartyHintFits(int roomFloor) =>
        roomFloor >= DungeonBalance.GuardFloor && roomFloor <= DungeonLocation.OldGodFloors[0];

    // A fighting beast uses Warrior as a marker for basic attacks. It still takes
    // incoming damage but does not fill a party slot or act as a tank.
    private bool PresentFighter(Character c) => PresentInParty(c) && !c.IsPet;

    private static bool CanGuard(Character c) => !c.IsPet && !IsHeld(c) && !c.HasStatus(StatusEffect.Charmed);

    private static bool FrontLine(Character c) => c.Class == CharacterClass.Tidesworn || IsPartyTank(c);

    // An active taunt takes precedence. A frontliner can also screen a boss's area attack
    // when someone else leads the party. Use one tank, even when several are present.
    internal static Character? AreaGuard(Monster boss, List<Character> present)
    {
        if (boss.TauntRoundsLeft > 0 && !string.IsNullOrEmpty(boss.TauntedBy))
        {
            var taunter = present.FirstOrDefault(c => c.DisplayName == boss.TauntedBy && CanGuard(c));
            if (taunter != null) return taunter;
        }
        return present.Where(c => FrontLine(c) && CanGuard(c)).MaxBy(c => c.HP);
    }

    private void WriteGuardLine(CombatResult result, string key, params object[] args)
    {
        UIHelper.WriteRow(terminal, Loc.Get(key, args), "bright_cyan");
        if (result.Teammates.Any(t => t.IsGroupedPlayer && !DetachedFollower(t)))
            BroadcastGroupLocalized(result, lang => GroupLineWrapped(lang, "\u001b[1;36m", key, args));
    }

    // Keep the announced target for this fight. Summons, escorts and separate boss
    // encounters never inherit a floor boss's extra actions.
    internal (Monster? Boss, int Actions) WarnFloorBoss(CombatResult result)
    {
        if (BossContext != null || result.GuardFloor < DungeonBalance.LateBossFloor) return (null, 1);
        var boss = result.Monsters.FirstOrDefault(m => m.IsBoss && m.RoomFloor == result.GuardFloor);
        if (boss == null) return (null, 1);
        int actions = boss.RoomFloor >= DungeonBalance.ThirdBossActionFloor ? 3 : 2;
        WriteGuardLine(result, "combat.floor_boss_actions", GameConfig.BossFirstRoundsDamageCapRounds + 1, actions);
        return (boss, actions);
    }

    // One line on the first enemy turn and when cover changes, never one per hit.
    internal void UpdateRoundGuard(CombatResult result, int roundNumber)
    {
        if (result.GuardFloor == 0) return;
        var previous = result.RoundGuard;
        result.RoundGuard = ChooseRoundGuard(result);
        if (roundNumber != 1 && previous == result.RoundGuard) return;
        if (result.RoundGuard is { } guard)
            WriteGuardLine(result, "combat.guard_set", guard.DisplayName, DungeonBalance.ArmorTarget(result.GuardFloor));
        else if (previous != null || result.Teammates?.Any(PresentFighter) == true)
            WriteGuardLine(result, "combat.guard_missing", DungeonBalance.GuardHealthPercent);
    }

    // Choose after allies have acted. A heal in this round can enable cover immediately.
    // A wound during the enemy turn does not cancel cover until next round. Losing the guard does.
    internal Character? ChooseRoundGuard(CombatResult result)
    {
        if (result.GuardFloor == 0 || result.Teammates == null || result.Teammates.Count == 0) return null;

        Character? guard = null;
        int living = 0;
        void Consider(Character member)
        {
            if (!PresentFighter(member)) return;
            living++;
            if (member.ArmPow <= 0 || !CanGuard(member)) return;
            if (!member.IsDefending && (!FrontLine(member) || member.HP * 100 < member.MaxHP * DungeonBalance.GuardHealthPercent)) return;
            if (guard == null || member.ArmPow > guard.ArmPow) guard = member;
        }
        Consider(result.Player);
        foreach (var mate in result.Teammates)
            if (mate != result.Player) Consider(mate);
        return living > 1 ? guard : null;
    }
}
