using System.Collections.Generic;
using System.Threading.Channels;

public partial class CombatEngine
{
    // A follower can be back in town, or even in a different battle, before the
    // leader finishes. The channel belongs to one dungeon visit. The reference
    // on the character gives the departing session a way to end this fight early.
    internal sealed class FollowerFight(Character member)
    {
        private readonly Channel<string>? channel = member.CombatInputChannel;
        private readonly TerminalEmulator? remote = member.RemoteTerminal;
        private volatile bool closed;
        internal bool Detached => closed || member.RemoteTerminal != remote || member.CombatInputChannel != channel;

        internal void Begin()
        {
            lock (member.FollowerFightLock)
            {
                if (Detached || member.PendingGroupDeath != null || member.PendingMentalRescue)
                {
                    closed = true;
                    return;
                }
                member.ActiveFollowerFight = this;
                ClearBossMarks(member);
                member.PotionCooldownRounds = 0;
                member.BeginIronRationsFight();
            }
        }

        internal void Tick()
        {
            lock (member.FollowerFightLock)
                if (!Detached && member.PotionCooldownRounds > 0)
                    member.PotionCooldownRounds--;
        }

        internal void EndRations()
        {
            lock (member.FollowerFightLock)
                if (member.ActiveFollowerFight == this) member.EndIronRationsFight();
        }

        internal void Finish()
        {
            lock (member.FollowerFightLock)
            {
                if (member.ActiveFollowerFight != this) return;
                closed = true;
                member.ActiveFollowerFight = null;
                member.PotionCooldownRounds = 0;
                member.EndIronRationsFight();
                // A departing follower leaves the roster before the leader's normal cleanup.
                ClearTeammateFightEffects(member);
                ConsumeMealAndRest(member);
                ConsumeSong(member);
                ConsumeGodSlayer(member);
            }
        }
    }

    private readonly Dictionary<Character, FollowerFight> followerFights = new();

    // Only the leader edits the combat snapshot. A follower only closes their
    // participation, without waiting for a prompt or holding a lock over I/O.
    private bool DetachedFollower(Character member) =>
        member != null && followerFights.TryGetValue(member, out var fight) && fight.Detached;

    private void PruneDetachedFollowers()
    {
        if (followerFights.Count > 0)
            currentTeammates.RemoveAll(DetachedFollower);
    }
}
