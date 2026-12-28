using UsurperRemake.Utils;
using UsurperRemake.Systems;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Complete relationship system based on Pascal RELATION.PAS and RELATIO2.PAS
/// Manages social relationships, marriages, divorces, and family dynamics
/// Maintains perfect Pascal compatibility with original game mechanics
/// </summary>
public partial class RelationshipSystem
{
    // SessionContext-aware singleton: uses per-session instance in MUD mode,
    // falls back to static instance in single-player/BBS mode.
    // IMPORTANT: [ThreadStatic] is NOT compatible with async/await (continuations
    // can resume on different threads). AsyncLocal via SessionContext is correct.
    private static RelationshipSystem? _fallbackInstance;
    public static RelationshipSystem Instance
    {
        get
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            if (ctx != null) return ctx.Relationships;
            return _fallbackInstance ??= new RelationshipSystem();
        }
    }

    // Per-instance relationship data (routed through Instance for static method access)
    private Dictionary<string, Dictionary<string, RelationshipRecord>> _instanceRelationships = new();
    private static Dictionary<string, Dictionary<string, RelationshipRecord>> _relationships
    {
        get => Instance._instanceRelationships;
        set => Instance._instanceRelationships = value;
    }

    private static Random _random = Random.Shared;

    // Daily relationship gain tracking (v0.26) - prevents relationship flooding
    // Key format: "{character1}_{character2}_{date}" -> steps gained today
    private Dictionary<string, int> _instanceDailyGains = new();
    private static Dictionary<string, int> _dailyRelationshipGains
    {
        get => Instance._instanceDailyGains;
        set => Instance._instanceDailyGains = value;
    }
    private DateTime _instanceLastDailyReset = DateTime.MinValue;
    private static DateTime _lastDailyReset
    {
        get => Instance._instanceLastDailyReset;
        set => Instance._instanceLastDailyReset = value;
    }

    /// <summary>
    /// Relationship record structure based on Pascal RelationRec
    /// Tracks bidirectional relationships between characters
    /// </summary>
    public class RelationshipRecord
    {
        public string Name1 { get; set; } = "";         // player 1 name
        public string Name2 { get; set; } = "";         // player 2 name
        public CharacterAI AI1 { get; set; }            // player 1 AI type
        public CharacterAI AI2 { get; set; }            // player 2 AI type
        public CharacterRace Race1 { get; set; }        // player 1 race
        public CharacterRace Race2 { get; set; }        // player 2 race
        public int Relation1 { get; set; }              // pl1's relation to pl2
        public int Relation2 { get; set; }              // pl2's relation to pl1
        public string IdTag1 { get; set; } = "";        // player 1 unique ID
        public string IdTag2 { get; set; } = "";        // player 2 unique ID
        public int RecordNumber1 { get; set; }          // pl1 record number
        public int RecordNumber2 { get; set; }          // pl2 record number
        public int FileType1 { get; set; }              // pl1 file type (1=player, 2=npc)
        public int FileType2 { get; set; }              // pl2 file type (1=player, 2=npc)
        public bool Deleted { get; set; }               // is record deleted
        public int RecordNumber { get; set; }           // position in file
        public bool BannedMarry { get; set; }           // banned from marriage by King
        public int MarriedTimes { get; set; }           // times married
        public int MarriedDays { get; set; }            // days married
        public int Kids { get; set; }                   // children produced
        public int KilledBy1 { get; set; }              // name2 killed by name1 count
        public int KilledBy2 { get; set; }              // name1 killed by name2 count
        public DateTime CreatedDate { get; set; }       // when relationship started (real time)
        public DateTime LastUpdated { get; set; }       // last update time
        public int CreatedOnGameDay { get; set; }       // in-game day when relationship started (v0.26)
        public int LastPlayerContactDay { get; set; }   // v1.2: player's PresentDays at the last positive contact
        public int NeglectLetterSentDay { get; set; }   // v1.2.4: PresentDays when the spouse's neglect letter went out; sent this episode while > LastPlayerContactDay
    }
    
    /// <summary>
    /// Get relationship status between two characters
    /// Pascal equivalent: Social_Relation function
    /// </summary>
    public static int GetRelationshipStatus(Character character1, Character character2)
    {
        var relation = FindRecord(character1, character2, out _);
        if (relation == null)
            return GameConfig.RelationNormal;

        // Relation1 is Name1's feeling toward Name2, so orient by which side character1 is on
        return relation.Name1 == character1.Name ? relation.Relation1 : relation.Relation2;
    }
    
    /// <summary>
    /// Update relationship between two characters
    /// Pascal equivalent: Update_Relation procedure
    /// v0.26: Added daily relationship gain cap to prevent relationship flooding
    /// </summary>
    public static void UpdateRelationship(Character character1, Character character2, int direction, int steps = 1, bool _unused = false, bool overrideMaxFeeling = false)
    {
        var relation = GetOrCreateRelationship(character1, character2);

        // v1.2 (design item F): any positive contact from the player resets neglect, whether or
        // not the daily gain cap lets the relation move.
        // The player is whichever side has Human AI: a freshly created character is a plain
        // Character until its first reload, so a type test would miss the whole first session.
        if (direction > 0)
        {
            if (character1.IsPlayer) StampPlayerContact(relation, character1, character2);
            else if (character2.IsPlayer) StampPlayerContact(relation, character2, character1);
        }

        // Determine which side of the record represents character1's feeling
        // If record was created as (char1, char2), use Relation1
        // If record was created as (char2, char1), use Relation2
        bool isReversed = relation.Name1 != character1.Name;

        // Track old relation to detect new friendships
        int oldRelation = isReversed ? relation.Relation2 : relation.Relation1;

        // v0.26: Enforce daily relationship gain cap for positive relationship changes
        // Milestone events (confession, marriage) bypass the cap via overrideMaxFeeling
        int effectiveSteps = steps;
        if (direction > 0 && !overrideMaxFeeling)
        {
            effectiveSteps = EnforceDailyRelationshipCap(character1.Name, character2.Name, steps);
            if (effectiveSteps <= 0)
            {
                // Daily cap reached, no more gains today
                return;
            }
        }

        for (int i = 0; i < effectiveSteps; i++)
        {
            if (isReversed)
            {
                if (direction > 0)
                    relation.Relation2 = IncreaseRelation(relation.Relation2, overrideMaxFeeling);
                else if (direction < 0)
                    relation.Relation2 = DecreaseRelation(relation.Relation2);
            }
            else
            {
                if (direction > 0)
                    relation.Relation1 = IncreaseRelation(relation.Relation1, overrideMaxFeeling);
                else if (direction < 0)
                    relation.Relation1 = DecreaseRelation(relation.Relation1);
            }
        }

        // Track new friendship for achievements (when relation improves to Friendship level or better)
        // Friendship level is 40 or lower (lower = better relationship)
        int newRelation = isReversed ? relation.Relation2 : relation.Relation1;
        if (oldRelation > GameConfig.RelationFriendship && newRelation <= GameConfig.RelationFriendship)
        {
            // A new friendship was formed - track for achievements
            character1.Statistics?.RecordFriendMade();
            GodDeedSystem.Record(character1, GodAct.FriendMade);   // 1.2.0 Temple gods: Love deed (NPCs are skipped)
        }

        relation.LastUpdated = DateTime.Now;
        SaveRelationship(relation);

        // Send relationship change notification
        SendRelationshipChangeNotification(character1, character2, newRelation);
    }

    /// <summary>
    /// What character1's feeling toward character2 would be after UpdateRelationship with these positive steps: the day's
    /// remaining gain and the highest feeling reachable without overrideMaxFeeling are counted. Changes nothing.
    /// </summary>
    internal static int RelationAfterGain(Character character1, Character character2, int steps, bool overrideMaxFeeling)
    {
        int relation = GetRelationshipLevel(character1, character2);
        if (!overrideMaxFeeling)
            steps = Math.Min(steps, DailyGainLeft(DailyGainKey(character1.Name, character2.Name)));
        for (int i = 0; i < steps; i++)
            relation = IncreaseRelation(relation, overrideMaxFeeling);
        return relation;
    }

    /// <summary>The day's key of a pair, the same for both directions.</summary>
    private static string DailyGainKey(string name1, string name2)
    {
        bool inOrder = string.Compare(name1, name2, StringComparison.OrdinalIgnoreCase) <= 0;
        return $"{(inOrder ? name1 : name2)}_{(inOrder ? name2 : name1)}_{DateTime.Now:yyyyMMdd}";
    }

    private static int DailyGainLeft(string key) =>
        Math.Max(0, GameConfig.MaxDailyRelationshipGain - _dailyRelationshipGains.GetValueOrDefault(key, 0));

    /// <summary>
    /// Enforce daily relationship gain cap (v0.26)
    /// Returns the number of steps that can be applied without exceeding the cap
    /// </summary>
    private static int EnforceDailyRelationshipCap(string name1, string name2, int requestedSteps)
    {
        // Reset daily tracking if it's a new day
        if (_lastDailyReset.Date != DateTime.Now.Date)
        {
            _dailyRelationshipGains.Clear();
            _lastDailyReset = DateTime.Now;
        }

        // Normalized key order, so A→B and B→A share the same cap
        string key = DailyGainKey(name1, name2);
        int remaining = DailyGainLeft(key);

        if (remaining <= 0) return 0;

        int actualSteps = Math.Min(requestedSteps, remaining);
        _dailyRelationshipGains[key] = _dailyRelationshipGains.GetValueOrDefault(key, 0) + actualSteps;

        return actualSteps;
    }
    
    /// <summary>
    /// Convenience overload accepting the compatibility enum
    /// </summary>
    public static void UpdateRelationship(Character character1, Character character2, UsurperRemake.RelationshipType relationChange, int steps = 1, bool _unused = false, bool overrideMaxFeeling = false)
        => UpdateRelationship(character1, character2, (int)relationChange, steps, _unused, overrideMaxFeeling);
    
    /// <summary>
    /// Check if two characters are married
    /// Pascal equivalent: Are_They_Married function
    /// </summary>
    public static bool AreMarried(Character character1, Character character2)
    {
        var relation = GetRelationship(character1, character2);
        return relation != null && 
               relation.Relation1 == GameConfig.RelationMarried && 
               relation.Relation2 == GameConfig.RelationMarried;
    }
    
    /// <summary>
    /// Get spouse name for a character
    /// Pascal equivalent: Is_Player_Married function
    /// </summary>
    public static string GetSpouseName(Character character)
    {
        // v0.63.0 slice 4 (audit m10): pure read. Pre-fix this method mutated
        // relation records during a "read" (cleared marriage state when it
        // noticed the spouse was dead) which fired side-effects from every
        // call site -- BBS status lines, /who, dialogue render hooks. Reads
        // should be reads. Dead-spouse cleanup is now a separate
        // SyncDeadSpouseState(character) callable from a login healing path.
        // v1.0.2: a spouse who is GONE from the roster counts as dead. Pre-fix
        // this tested `spouse != null && spouse.IsDead`, which was unreachable --
        // GetNPCByName already excludes dead NPCs and returns null for them, so a
        // dead spouse fell through as "alive". Treating null as dead is what makes
        // the dead-spouse case work at all.
        //
        // Hoisted out of the loop (reviewer E3): computing it per-iteration let the
        // verdict change mid-scan during a roster rebuild. Gated on the roster being
        // settled and plausibly complete, never merely non-empty (reviewer B1).
        bool rosterTrusted = NPCSpawnSystem.Instance?.IsRosterTrustworthy ?? false;

        foreach (var relationGroup in _relationships.Values)
        {
            foreach (var relation in relationGroup.Values)
            {
                if (relation.Deleted) continue;
                if (relation.Relation1 != GameConfig.RelationMarried ||
                    relation.Relation2 != GameConfig.RelationMarried)
                    continue;

                // v1.0.4: a namesake who inherited the dead spouse's name is not the spouse
                if (relation.Name1 == character.Name)
                {
                    var spouse = NPCSpawnSystem.Instance?.GetNPCByName(relation.Name2, includeDead: true);
                    if (rosterTrusted && (IsPermanentlyGone(spouse) || !IsSameParty(relation.IdTag2, spouse!))) continue; // skip dead/gone, don't mutate
                    return relation.Name2;
                }
                if (relation.Name2 == character.Name)
                {
                    var spouse = NPCSpawnSystem.Instance?.GetNPCByName(relation.Name1, includeDead: true);
                    if (rosterTrusted && (IsPermanentlyGone(spouse) || !IsSameParty(relation.IdTag1, spouse!))) continue;
                    return relation.Name1;
                }
            }
        }

        return "";
    }

    /// <summary>
    /// 1.3.24: the name of the husband or wife of a townsperson, "" for none. The relation records answer first, as in
    /// GetSpouseName; townspeople who wed each other stand in NPCMarriageRegistry alone, which is asked after them.
    /// </summary>
    internal static string GetNpcSpouseName(NPC npc)
    {
        string recorded = GetSpouseName(npc);
        return recorded != "" ? recorded : RegisteredNpcSpouse(npc)?.Name2 ?? "";
    }

    /// <summary>
    /// 1.3.24: the husband or wife of a townsperson as a person in town, by the same two sources. Null for none, for one who is
    /// dead at the moment, and for a player.
    /// </summary>
    internal static NPC? GetNpcSpouse(NPC npc)
    {
        string recorded = GetSpouseName(npc);
        if (recorded != "") return NPCSpawnSystem.Instance?.GetNPCByName(recorded);
        var spouse = RegisteredNpcSpouse(npc);
        return spouse?.IsDead == false ? spouse : null;
    }

    /// <summary>
    /// The townsperson the registry weds to this one, found by id, so a namesake is never taken. The registry must name the
    /// two both ways: a later wedding of one of them, to a player too, leaves the other's entry behind.
    /// </summary>
    private static NPC? RegisteredNpcSpouse(NPC npc)
    {
        if (string.IsNullOrEmpty(npc.ID)) return null;
        var registry = NPCMarriageRegistry.Instance;
        string? id = registry.GetSpouseId(npc.ID);
        if (string.IsNullOrEmpty(id) || registry.GetSpouseId(id) != npc.ID) return null;
        var spouse = NPCSpawnSystem.Instance?.ActiveNPCs?.FirstOrDefault(n => n.ID == id);
        return IsPermanentlyGone(spouse) ? null : spouse;
    }

    /// <summary>
    /// v0.63.0 slice 4 (audit m10): explicit cleanup of dead-spouse marriage
    /// records. Pre-fix this work was done as a side-effect of GetSpouseName
    /// reads. Callable from login healing or daily-reset paths so the cleanup
    /// fires once per session in a controlled spot rather than at every read.
    /// Returns the number of stale records cleared.
    /// </summary>
    public static int SyncDeadSpouseState(Character character)
    {
        if (character == null) return 0;
        int cleared = 0;
        bool rosterLoaded = NPCSpawnSystem.Instance?.IsRosterTrustworthy ?? false;
        foreach (var relationGroup in _relationships.Values)
        {
            foreach (var relation in relationGroup.Values)
            {
                if (relation.Deleted) continue;
                if (relation.Relation1 != GameConfig.RelationMarried ||
                    relation.Relation2 != GameConfig.RelationMarried)
                    continue;

                bool involves =
                    relation.Name1 == character.Name || relation.Name2 == character.Name;
                if (!involves) continue;

                bool characterIsFirst = relation.Name1 == character.Name;
                string otherName = characterIsFirst ? relation.Name2 : relation.Name1;
                string otherId = characterIsFirst ? relation.IdTag2 : relation.IdTag1;
                var spouse = NPCSpawnSystem.Instance?.GetNPCByName(otherName, includeDead: true);
                // v1.0.2: missing counts as dead (see GetSpouseName). Guarded on
                // a loaded roster so an early call can never mass-widow.
                // v1.0.4: so does a namesake whose id differs from the record's.
                if (spouse == null && !rosterLoaded) continue;
                if (IsPermanentlyGone(spouse) || !IsSameParty(otherId, spouse!))
                {
                    relation.Relation1 = GameConfig.RelationNormal;
                    relation.Relation2 = GameConfig.RelationNormal;
                    SaveRelationship(relation);
                    cleared++;
                }
            }
        }

        // Clear player-side flags that reference a spouse who is no longer
        // resolvable. v1.0.2: this used to be gated behind `cleared > 0`, which
        // contradicted its own stated purpose (audit N8 was meant to clear a
        // dangling Married flag "when no live spouse can be found"). If the
        // relation record had already been downgraded by some other path, or
        // never existed, cleared stayed 0 and the stale flags survived. The
        // roster guard keeps this from firing before NPCs are loaded.
        // v1.0.2 (reviewer finding E1): require POSITIVE evidence that the named
        // spouse is gone before wiping these flags. An empty GetSpouseName is
        // not that evidence -- it also comes back empty when the relationship
        // table was never imported for this save, or when a record was already
        // downgraded by another path. Corroborate against RomanceTracker, which
        // is the register that actually decides married-ness: if it still lists
        // a spouse, this player is married and the flags stay. (SyncDeadPartners
        // runs immediately after this and heals RomanceTracker itself, so a
        // genuinely dead spouse is cleared there and then here on the next pass.)
        if (rosterLoaded && (character.IsMarried || character.Married))
        {
            bool spouseNameStillResolves = !string.IsNullOrEmpty(character.SpouseName)
                && !IsPermanentlyGone(NPCSpawnSystem.Instance?.GetNPCByName(character.SpouseName, includeDead: true));
            bool romanceStillSaysMarried =
                (RomanceTracker.Instance?.Spouses?.Count ?? 0) > 0;

            if (!spouseNameStillResolves
                && !romanceStillSaysMarried
                && string.IsNullOrEmpty(GetSpouseName(character)))
            {
                character.IsMarried = false;
                character.Married = false;
                character.SpouseName = "";
            }
        }
        return cleared;
    }
    
    /// <summary>
    /// Perform marriage ceremony between two characters
    /// Pascal equivalent: marry_routine from LOVERS.PAS
    /// v0.26: Added minimum relationship duration and NPC proposal acceptance
    /// </summary>
    public static bool PerformMarriage(Character character1, Character character2, out string message)
    {
        message = "";

        // Can't marry yourself
        if (character1 == character2 || character1.Name == character2.Name)
        {
            message = Loc.Get("relationship.marry_self");
            return false;
        }

        // Check if either character is permanently dead (IsDead is on NPC/Player, not base Character)
        if (character1 is NPC deadCheck1 && deadCheck1.IsDead)
        {
            message = Loc.Get("relationship.marry_dead", character1.Name);
            return false;
        }
        if (character2 is NPC deadCheck2 && deadCheck2.IsDead)
        {
            message = Loc.Get("relationship.marry_dead", character2.Name);
            return false;
        }

        // v0.63.0 slice 1: blood-tie / adoption gate. Single canonical chokepoint
        // for incest enforcement -- every player-facing marriage path (Church,
        // LoveCorner, Castle royal, VN proposal) routes through PerformMarriage.
        // Adoption is treated as blood here (game already treats adoption as
        // moral parenthood elsewhere). Sibling / half-sibling / grandparent /
        // grandchild are hard-blocked at slice 1; a softer "Targaryen mode"
        // can be added later if Dark playthroughs ask for it.
        var fam = UsurperRemake.Systems.FamilySystem.Instance;
        if (fam != null)
        {
            var rel = fam.GetFamilyRelation(character1, character2);
            if (UsurperRemake.Systems.FamilySystem.IsBlockingRelation(rel))
            {
                message = GetIncestRefusalMessage(rel, character2);
                return false;
            }
        }

        // Check marriage prerequisites
        if (!UsurperRemake.Systems.FamilySystem.IsOfAge(character1) || !UsurperRemake.Systems.FamilySystem.IsOfAge(character2))   // 1.3.24: by the birth date
        {
            message = Loc.Get("relationship.marry_age", GameConfig.MinimumAgeToMarry);
            return false;
        }

        if (GetSpouseName(character1) != "" || GetSpouseName(character2) != "")
        {
            message = Loc.Get("relationship.marry_already");
            return false;
        }

        if (character1.IntimacyActs < 1)
        {
            message = Loc.Get("ui.no_intimacy_acts");
            return false;
        }

        var relation = GetOrCreateRelationship(character1, character2);

        // Both must be in love to marry
        if (relation.Relation1 != GameConfig.RelationLove || relation.Relation2 != GameConfig.RelationLove)
        {
            message = Loc.Get("relationship.marry_not_in_love");
            return false;
        }

        // Check if marriage is banned
        if (relation.BannedMarry)
        {
            message = Loc.Get("relationship.marry_banned");
            return false;
        }

        // v0.26: Check minimum relationship duration (7 in-game days)
        int currentGameDay = 1;
        try { currentGameDay = StoryProgressionSystem.Instance.CurrentGameDay; }
        catch { /* StoryProgressionSystem not initialized */ }

        int daysSinceRelationshipStart = currentGameDay - relation.CreatedOnGameDay;
        if (daysSinceRelationshipStart < GameConfig.MinDaysBeforeMarriage)
        {
            int daysRemaining = GameConfig.MinDaysBeforeMarriage - daysSinceRelationshipStart;
            message = Loc.Get(daysRemaining > 1 ? "relationship.marry_too_new_days" : "relationship.marry_too_new_day", daysRemaining);
            return false;
        }

        // v0.26: NPC proposal acceptance check (if character2 is NPC)
        if (character2 is NPC npcPartner)
        {
            int acceptanceChance = CalculateProposalAcceptance(character1, npcPartner);
            int roll = _random.Next(100);
            if (roll >= acceptanceChance)
            {
                message = GetProposalRejectionMessage(npcPartner, acceptanceChance);
                return false;
            }
        }

        // Perform marriage ceremony
        relation.Relation1 = GameConfig.RelationMarried;
        relation.Relation2 = GameConfig.RelationMarried;
        relation.MarriedDays = 0;
        relation.MarriedTimes++;
        
        // Update character marriage status (use DisplayName for consistent lookups)
        character1.Married = true;
        character1.IsMarried = true;
        character1.SpouseName = character2.Name2; // v1.1.1: identity key; DisplayName carries the family surname and never matched Name2 lookups
        character1.MarriedTimes++;
        character1.IntimacyActs--;

        character2.Married = true;
        character2.IsMarried = true;
        character2.SpouseName = character1.Name2;
        character2.MarriedTimes++;
        WorldSnapshotCounters.AddMarriage();   // O2: one wedding for the hourly world snapshot
        GodDeedSystem.Record(character1, GodAct.Marriage);   // 1.2.0 Temple gods: Love deed, Chaos taboo (NPCs are skipped)
        GodDeedSystem.Record(character2, GodAct.Marriage);
        
        SaveRelationship(relation);

        // v0.63.0 slice 4 (audit M5): one-shot registration. Pre-fix this
        // block ran AddSpouse + RegisterMarriage TWICE on the player-NPC
        // path (once here for character2-as-NPC, once at the bottom). The
        // second registration was a no-op for the registries themselves
        // (idempotent) but caused metadata churn (MarriedDate reset,
        // RomanceTracker.AddSpouse re-cached name). Collapsed to a single
        // dispatch for each path -- player-NPC, NPC-player, NPC-NPC.
        if (character1 is NPC npc1Final && character2 is NPC npc2Final)
        {
            // NPC-NPC marriage path
            NPCMarriageRegistry.Instance?.RegisterMarriage(
                npc1Final.ID, npc2Final.ID, npc1Final.Name2, npc2Final.Name2);
        }
        else if (character2 is NPC npcSpouse)
        {
            // Player (character1) - NPC (character2) marriage path
            NPCMarriageRegistry.Instance?.RegisterMarriage(
                character1.ID ?? "", npcSpouse.ID, character1.Name, npcSpouse.Name2);
            RomanceTracker.Instance?.AddSpouse(npcSpouse.ID);
        }
        else if (character1 is NPC npcSpouse2)
        {
            // NPC (character1) - Player (character2) marriage path
            NPCMarriageRegistry.Instance?.RegisterMarriage(
                character2.ID ?? "", npcSpouse2.ID, character2.Name, npcSpouse2.Name2);
            RomanceTracker.Instance?.AddSpouse(npcSpouse2.ID);
        }

        // Online news: marriage
        if (OnlineStateManager.IsActive)
        {
            _ = OnlineStateManager.Instance!.AddNews(
                Loc.Get("family.news_wed", character1.Name, character2.Name), "romance");
        }

        // Generate wedding announcement
        var weddingMsgs = GameConfig.GetWeddingCeremonyMessages(); var ceremonyMessage = weddingMsgs[_random.Next(weddingMsgs.Length)];

        message = Loc.Get("relationship.wedding_complete") + "\n" +
                 Loc.Get("relationship.now_married", character1.Name, character2.Name) + "\n" +
                 ceremonyMessage;

        // Handle different-sex vs same-sex marriages
        if (character1.Sex != character2.Sex)
        {
            message += "\n" + Loc.Get("relationship.congrats_make_babies");
        }
        else
        {
            message += "\n" + Loc.Get("relationship.congrats_adopt_babies");
        }

        // Generate marriage news for the realm
        NewsSystem.Instance?.WriteMarriageNews(character1.Name, character2.Name, "Church");

        // Log the marriage event
        DebugLogger.Instance.LogMarriage(character1.Name, character2.Name);

        return true;
    }
    
    /// <summary>
    /// Process divorce between married characters
    /// Pascal equivalent: divorce procedure from LOVERS.PAS
    /// </summary>
    public static bool ProcessDivorce(Character character1, Character character2, out string message)
    {
        message = "";
        
        if (!AreMarried(character1, character2))
        {
            message = Loc.Get("relationship.divorce_not_married");
            return false;
        }
        
        var relation = GetRelationship(character1, character2);
        if (relation == null)
        {
            message = Loc.Get("relationship.divorce_no_record");
            return false;
        }
        
        // Generate divorce message based on marriage duration
        string durationMessage;
        if (relation.MarriedDays < 1)
        {
            durationMessage = Loc.Get("relationship.lasted_hours");
        }
        else if (relation.MarriedDays < 30)
        {
            durationMessage = Loc.Get("relationship.lasted_only_days", relation.MarriedDays);
        }
        else
        {
            durationMessage = Loc.Get("relationship.lasted_days", relation.MarriedDays);
        }
        
        // Update relationship status — both parties are hurt by divorce
        relation.Relation1 = GameConfig.RelationAnger;
        relation.Relation2 = GameConfig.RelationHate;
        relation.MarriedDays = 0;
        
        // Update character marriage status
        character1.Married = false;
        character1.IsMarried = false;
        character1.SpouseName = "";
        
        character2.Married = false;
        character2.IsMarried = false;
        character2.SpouseName = "";
        
        SaveRelationship(relation);
        
        // Clear NPCMarriageRegistry
        if (character2 is NPC divorcedNpc)
        {
            NPCMarriageRegistry.Instance?.EndMarriage(divorcedNpc.ID);
        }

        // Clear RomanceTracker spouse record
        if (character2 is NPC romNpc)
        {
            RomanceTracker.Instance?.Divorce(romNpc.ID, "Divorce", true);
        }

        // Handle child custody (children go to character2 - the spouse)
        HandleChildCustodyAfterDivorce(character1, character2);
        
        message = Loc.Get("relationship.divorce_finalized") + "\n" +
                 Loc.Get("relationship.divorced", character1.Name, character2.Name) + "\n" +
                 durationMessage + "\n" +
                 Loc.Get("relationship.lost_custody");

        // Generate divorce news for the realm
        NewsSystem.Instance?.WriteDivorceNews(character1.Name, character2.Name);

        return true;
    }
    
    /// <summary>
    /// Calculate experience gained from romantic interaction
    /// Pascal equivalent: Sex_Experience function
    /// </summary>
    public static long CalculateRomanticExperience(Character character1, Character character2, int experienceType)
    {
        long baseExperience = character1.Level * 110 + character2.Level * 90;
        
        return experienceType switch
        {
            0 => baseExperience / 2, // Kiss
            1 => baseExperience,     // Dinner
            2 => baseExperience / 3, // Hold hands
            3 => baseExperience * 2, // Intimate
            _ => baseExperience
        };
    }
    
    /// <summary>
    /// List all married couples
    /// Pascal equivalent: List_Married_Couples procedure
    /// </summary>
    public static List<string> GetMarriedCouples()
    {
        var couples = new List<string>();
        
        foreach (var relationGroup in _relationships.Values)
        {
            foreach (var relation in relationGroup.Values)
            {
                if (relation.Deleted) continue;
                
                if (relation.Relation1 == GameConfig.RelationMarried &&
                    relation.Relation2 == GameConfig.RelationMarried)
                {
                    couples.Add(Loc.Get(relation.MarriedDays == 1 ? "relationship.couple_married_day" : "relationship.couple_married_days",
                        relation.Name1, relation.Name2, relation.MarriedDays));   // v1.2.5: shown at once (Love Corner), not stored
                }
            }
        }
        
        return couples;
    }
    
    /// <summary>
    /// Generate relationship description string
    /// Pascal equivalent: Relation_String function
    /// </summary>
    public static string GetRelationshipDescription(int relationValue, bool useYou = false)
    {
        return relationValue switch
        {
            GameConfig.RelationMarried => useYou ? "You are married!" : "They are married",
            GameConfig.RelationLove => useYou ? "You are in love!" : "They are in love",
            GameConfig.RelationPassion => useYou ? "You have passionate feelings!" : "They have passionate feelings",
            GameConfig.RelationFriendship => useYou ? "You consider them a friend." : "They are friends",
            GameConfig.RelationTrust => useYou ? "You trust them." : "They trust each other",
            GameConfig.RelationRespect => useYou ? "You respect them." : "They respect each other",
            GameConfig.RelationNormal => useYou ? "You feel neutral towards them." : "They are neutral",
            GameConfig.RelationSuspicious => useYou ? "You are suspicious of them." : "They are suspicious",
            GameConfig.RelationAnger => useYou ? "You feel anger towards them!" : "They are angry",
            GameConfig.RelationEnemy => useYou ? "You consider them an enemy!" : "They are enemies",
            GameConfig.RelationHate => useYou ? "You HATE them!" : "They hate each other",
            _ => useYou ? "You feel indifferent." : "No relationship"
        };
    }
    
    /// <summary>
    /// Daily relationship maintenance
    /// Pascal equivalent: Relation_Maintenance procedure
    /// </summary>
    public static void DailyMaintenance()
    {
        foreach (var relationGroup in _relationships.Values)
        {
            foreach (var relation in relationGroup.Values)
            {
                if (relation.Deleted) continue;
                
                // Increment married days
                if (relation.Relation1 == GameConfig.RelationMarried &&
                    relation.Relation2 == GameConfig.RelationMarried)
                {
                    relation.MarriedDays++;
                    
                    // Random chance of divorce (5% chance - 1 in 20)
                    if (_random.Next(20) == 0)
                    {
                        ProcessAutomaticDivorce(relation);
                    }
                }
                
                relation.LastUpdated = DateTime.Now;
                SaveRelationship(relation);
            }
        }
    }
    
    #region Private Helper Methods
    
    /// <summary>
    /// Check if two characters (by name) are married or lovers.
    /// Lightweight name-based lookup for world sim use where Character objects may not be available.
    /// </summary>
    public static bool IsMarriedOrLover(string name1, string name2)
    {
        if (string.IsNullOrEmpty(name1) || string.IsNullOrEmpty(name2)) return false;

        var key1 = GetRelationshipKey(name1, name2);
        var key2 = GetRelationshipKey(name2, name1);

        // Check (name1, name2) ordering
        if (_relationships.ContainsKey(key1) && _relationships[key1].ContainsKey(key2))
        {
            var r = _relationships[key1][key2];
            if (!r.Deleted && (r.Relation1 == GameConfig.RelationMarried || r.Relation1 == GameConfig.RelationLove))
                return true;
        }

        // Check reverse ordering
        if (_relationships.ContainsKey(key2) && _relationships[key2].ContainsKey(key1))
        {
            var r = _relationships[key2][key1];
            if (!r.Deleted && (r.Relation2 == GameConfig.RelationMarried || r.Relation2 == GameConfig.RelationLove))
                return true;
        }

        return false;
    }

    /// <summary>
    /// v1.0.4: identity-aware form for callers that hold the NPC (the sleeping-
    /// attack eligibility checks). The name-only overload cannot tell a namesake
    /// from the departed NPC whose record it inherited, and bereavement leaves
    /// that record at Love, so a stranger was being shielded as the player's lover.
    /// </summary>
    public static bool IsMarriedOrLover(Character character, string otherName)
    {
        if (character == null || string.IsNullOrEmpty(otherName)) return false;

        var key1 = GetRelationshipKey(character.Name, otherName);
        var key2 = GetRelationshipKey(otherName, character.Name);

        if (_relationships.TryGetValue(key1, out var group1) && group1.TryGetValue(key2, out var forward)
            && !forward.Deleted && IsSameParty(forward.IdTag1, character)
            && (forward.Relation1 == GameConfig.RelationMarried || forward.Relation1 == GameConfig.RelationLove))
            return true;

        if (_relationships.TryGetValue(key2, out var group2) && group2.TryGetValue(key1, out var reverse)
            && !reverse.Deleted && IsSameParty(reverse.IdTag2, character)
            && (reverse.Relation2 == GameConfig.RelationMarried || reverse.Relation2 == GameConfig.RelationLove))
            return true;

        return false;
    }

    private static string GetRelationshipKey(string name1, string name2)
    {
        return $"{name1}_{name2}";
    }

    /// <summary>
    /// v1.0.4: only a PERMANENT death ends a marriage. IsDead is set by every
    /// death and cleared again by the ~10-minute respawn, so the v1.0.2 heals
    /// that gated on it retired a spouse whenever the player relogged inside
    /// that window -- the spouse then walked back into town as an unmarried
    /// stranger. Missing from a trusted roster still counts as gone (v1.0.2).
    /// </summary>
    private static bool IsPermanentlyGone(NPC? npc)
        => npc == null || npc.IsPermaDead || npc.IsAgedDeath;

    /// <summary>
    /// v1.0.4: records are keyed by display name, so a newcomer who takes a
    /// departed NPC's name inherited that NPC's whole record. Immigrant names
    /// come from a small pool and are only disambiguated against the live
    /// roster, which drops permadead corpses after 7 days, so a player's dead
    /// wife "came back" as a stranger already in love with them. IdTag1/IdTag2
    /// have carried Character.ID since v0.27; an NPC party whose stored id no
    /// longer matches is a different person, and the record is reported as
    /// absent (<paramref name="stale"/> = true so GetOrCreateRelationship can
    /// replace it). Player parties are never id-checked: GameEngine restores a
    /// missing player Id as Name2, so a player's id can legitimately differ
    /// from the one recorded. Empty ids (legacy records) are trusted and get
    /// stamped on the next write.
    /// </summary>
    private static RelationshipRecord? FindRecord(Character character1, Character character2, out bool stale)
    {
        stale = false;
        var key1 = GetRelationshipKey(character1.Name, character2.Name);
        var key2 = GetRelationshipKey(character2.Name, character1.Name);

        // Both orderings can hold a record (ImportAllRelationships restores whichever
        // order was saved), so check both and only call it stale when neither matches
        bool found = false;
        if (_relationships.TryGetValue(key1, out var group1) && group1.TryGetValue(key2, out var forward))
        {
            found = true;
            if (IsSameParty(forward.IdTag1, character1) && IsSameParty(forward.IdTag2, character2))
                return forward;
        }
        if (_relationships.TryGetValue(key2, out var group2) && group2.TryGetValue(key1, out var reverse))
        {
            found = true;
            if (IsSameParty(reverse.IdTag1, character2) && IsSameParty(reverse.IdTag2, character1))
                return reverse;
        }

        stale = found;
        return null;
    }

    private static bool IsSameParty(string storedId, Character current)
    {
        if (current is not NPC) return true;
        if (string.IsNullOrEmpty(storedId) || string.IsNullOrEmpty(current.ID)) return true;
        return storedId == current.ID;
    }
    
    internal static RelationshipRecord GetOrCreateRelationship(Character character1, Character character2)
    {
        var existing = FindRecord(character1, character2, out bool stale);
        if (existing != null)
        {
            // Legacy records predate persisted ids; stamp them so the namesake check can bite next time
            bool oriented = existing.Name1 == character1.Name;
            var first = oriented ? character1 : character2;
            var second = oriented ? character2 : character1;
            if (string.IsNullOrEmpty(existing.IdTag1)) existing.IdTag1 = first.ID ?? "";
            if (string.IsNullOrEmpty(existing.IdTag2)) existing.IdTag2 = second.ID ?? "";
            return existing;
        }

        var key1 = GetRelationshipKey(character1.Name, character2.Name);
        var key2 = GetRelationshipKey(character2.Name, character1.Name);

        if (stale)
        {
            // A namesake of a departed NPC: drop the dead record so the newcomer starts fresh
            if (_relationships.TryGetValue(key1, out var group1)) group1.Remove(key2);
            if (_relationships.TryGetValue(key2, out var group2)) group2.Remove(key1);
        }

        // No existing record — create new one
        if (!_relationships.ContainsKey(key1))
            _relationships[key1] = new Dictionary<string, RelationshipRecord>();

        // Get current in-game day for tracking relationship duration
        int currentGameDay = 1;
        try { currentGameDay = StoryProgressionSystem.Instance.CurrentGameDay; }
        catch { /* StoryProgressionSystem not initialized */ }

        var newRelation = new RelationshipRecord
        {
            Name1 = character1.Name,
            Name2 = character2.Name,
            AI1 = character1.AI,
            AI2 = character2.AI,
            Race1 = character1.Race,
            Race2 = character2.Race,
            Relation1 = GameConfig.RelationNormal,
            Relation2 = GameConfig.RelationNormal,
            IdTag1 = character1.ID,
            IdTag2 = character2.ID,
            CreatedDate = DateTime.Now,
            LastUpdated = DateTime.Now,
            CreatedOnGameDay = currentGameDay  // v0.26: Track in-game day
        };

        _relationships[key1][key2] = newRelation;
        return _relationships[key1][key2];
    }
    
    private static RelationshipRecord GetRelationship(Character character1, Character character2)
    {
        return FindRecord(character1, character2, out _);
    }

    /// <summary>
    /// Get the relationship level from character1 towards character2
    /// Returns RelationNormal (70) if no relationship exists
    /// Lower numbers = better relationship (10 = married, 20 = love, 70 = normal, 110 = hate)
    /// </summary>
    public static int GetRelationshipLevel(Character character1, Character character2)
    {
        var relation = GetRelationship(character1, character2);
        if (relation == null)
            return GameConfig.RelationNormal;

        // Return character1's feeling towards character2
        if (relation.Name1 == character1.Name)
            return relation.Relation1;
        else
            return relation.Relation2;
    }
    
    private static int IncreaseRelation(int currentRelation, bool overrideMaxFeeling)
    {
        return currentRelation switch
        {
            GameConfig.RelationMarried => GameConfig.RelationMarried, // no change
            GameConfig.RelationLove => GameConfig.RelationLove, // no change
            GameConfig.RelationPassion => overrideMaxFeeling ? GameConfig.RelationLove : GameConfig.RelationPassion,
            GameConfig.RelationFriendship => overrideMaxFeeling ? GameConfig.RelationPassion : GameConfig.RelationFriendship,
            GameConfig.RelationTrust => GameConfig.RelationFriendship,
            GameConfig.RelationRespect => GameConfig.RelationTrust,
            GameConfig.RelationNormal => GameConfig.RelationRespect,
            GameConfig.RelationSuspicious => GameConfig.RelationNormal,
            GameConfig.RelationAnger => GameConfig.RelationSuspicious,
            GameConfig.RelationEnemy => GameConfig.RelationAnger,
            GameConfig.RelationHate => GameConfig.RelationEnemy,
            _ => currentRelation
        };
    }
    
    private static int DecreaseRelation(int currentRelation)
    {
        return currentRelation switch
        {
            GameConfig.RelationMarried => GameConfig.RelationMarried, // no change
            GameConfig.RelationLove => GameConfig.RelationPassion,
            GameConfig.RelationPassion => GameConfig.RelationFriendship,
            GameConfig.RelationFriendship => GameConfig.RelationTrust,
            GameConfig.RelationTrust => GameConfig.RelationRespect,
            GameConfig.RelationRespect => GameConfig.RelationNormal,
            GameConfig.RelationNormal => GameConfig.RelationSuspicious,
            GameConfig.RelationSuspicious => GameConfig.RelationAnger,
            GameConfig.RelationAnger => GameConfig.RelationEnemy,
            GameConfig.RelationEnemy => GameConfig.RelationHate,
            GameConfig.RelationHate => GameConfig.RelationHate, // no change
            _ => currentRelation
        };
    }
    
    internal static void SaveRelationship(RelationshipRecord relation)
    {
        // In a full implementation, this would save to a file
        // For now, we keep it in memory
        relation.LastUpdated = DateTime.Now;
    }
    
    private static void SendRelationshipChangeNotification(Character character1, Character character2, int newRelation)
    {
        // In a full implementation, this would send mail notifications
        // For now, we just log the change
        DebugLogger.Instance.LogRelationshipChange(character1.Name, character2.Name, 0, newRelation, "interaction");
    }
    
    private static void HandleChildCustodyAfterDivorce(Character parent1, Character parent2)
    {
        // v0.63.0 slice 4 (audit npc-M2): route custody through FamilySystem
        // so the canonical Child registry is updated (MotherAccess /
        // FatherAccess flags). Pre-fix, this method mutated only the
        // Character.Kids integer counters, leaving FamilySystem.GetChildrenOf
        // out of sync -- parent2's counter said 0 but the registry still
        // returned every shared child. Recompute Character.Kids from the
        // registry afterward so the two stay in sync.
        UsurperRemake.Systems.FamilySystem.Instance?.HandleDivorceCustody(parent1, parent2, parent1);

        // v0.63.0 slice 4 follow-up (reviewer Finding 2 / audit npc-M2): use
        // GetCustodialChildrenOf so Character.Kids reflects current custody
        // (post-HandleDivorceCustody access flags) not lineage. Pre-this-edit
        // both parents over-reported the count because GetChildrenOf returns
        // all biological kids regardless of access.
        int parent1Kids = UsurperRemake.Systems.FamilySystem.Instance?.GetCustodialChildrenOf(parent1).Count ?? 0;
        int parent2Kids = UsurperRemake.Systems.FamilySystem.Instance?.GetCustodialChildrenOf(parent2).Count ?? 0;
        parent1.Kids = parent1Kids;
        parent2.Kids = parent2Kids;

        int totalChildren = parent1Kids + parent2Kids;
        if (totalChildren > 0)
        {
            NewsSystem.Instance?.Newsy(true, Loc.Get(parent1Kids == 1 ? "family.news_custody_awarded_one" : "family.news_custody_awarded_many",
                parent1.Name, parent1Kids, parent2.Name));
        }
    }
    
    private static void ProcessAutomaticDivorce(RelationshipRecord relation)
    {
        // Automatic divorce processing for NPCs
        relation.Relation1 = GameConfig.RelationNormal;
        relation.Relation2 = GameConfig.RelationHate;
        relation.MarriedDays = 0;

    }

    /// <summary>
    /// Calculate NPC proposal acceptance chance based on personality (v0.26)
    /// Base 50% + personality modifiers + charisma modifier
    /// </summary>
    private static int CalculateProposalAcceptance(Character proposer, NPC npc)
    {
        int acceptance = GameConfig.BaseProposalAcceptance; // 50%

        // Personality modifiers from NPC brain
        if (npc.Brain?.Personality != null)
        {
            var personality = npc.Brain.Personality;

            // Romanticism increases acceptance (+0-20%)
            acceptance += (int)(personality.Romanticism * 20);

            // Commitment increases acceptance (+0-15%)
            acceptance += (int)(personality.Commitment * 15);

            // Low commitment (independence) decreases acceptance (-0-10%)
            acceptance -= (int)((1f - personality.Commitment) * 10);

            // Low romanticism (cynicism) decreases acceptance (-0-8%)
            acceptance -= (int)((1f - personality.Romanticism) * 8);
        }

        // Proposer's charisma modifier (+0-15% based on Charisma)
        int charismaBonus = Math.Min(15, (int)(proposer.Charisma / 4));
        acceptance += charismaBonus;

        // Relationship depth bonus (longer relationships = higher acceptance)
        var relation = GetRelationship(proposer, npc);
        if (relation != null)
        {
            // Use in-game days for consistency
            int currentGameDay = 1;
            try { currentGameDay = StoryProgressionSystem.Instance.CurrentGameDay; }
            catch { /* StoryProgressionSystem not initialized */ }

            int daysTogether = currentGameDay - relation.CreatedOnGameDay;
            int loyaltyBonus = Math.Min(15, daysTogether / 2); // +1% per 2 in-game days, max +15%
            acceptance += loyaltyBonus;
        }

        // Clamp to 20-95% (never guaranteed, never impossible if in love)
        return Math.Clamp(acceptance, 20, 95);
    }

    /// <summary>
    /// Get personalized rejection message based on NPC personality (v0.26)
    /// </summary>
    private static string GetProposalRejectionMessage(NPC npc, int acceptanceChance)
    {
        string name = npc.Name2 ?? npc.Name ?? Loc.Get("relationship.they");
        string sex = npc.Sex == CharacterSex.Female ? "f" : "m";

        // Low acceptance = strong rejection; medium = hesitant; high = a close call.
        // v1.2.5: one key per line and gender (the English medium line read "but she eyes"; it is "her eyes" now)
        string level = acceptanceChance < 30 ? "low" : acceptanceChance < 50 ? "mid" : "high";
        return Loc.Get($"relationship.reject_{level}_1.{sex}", name) + "\n" +
               Loc.Get($"relationship.reject_{level}_2") + "\n" +
               Loc.Get($"relationship.reject_{level}_3.{sex}");
    }

    /// <summary>v1.2.5: a marriage or divorce message as screen rows of at most `width` columns.</summary>
    public static List<string> MessageRows(string message, int width = 79) =>
        UsurperRemake.UI.UIHelper.WordWrap(message, width);

    #region Serialization

    /// <summary>
    /// Export all relationships for saving
    /// </summary>
    public static List<UsurperRemake.Systems.RelationshipSaveData> ExportAllRelationships()
    {
        var result = new List<UsurperRemake.Systems.RelationshipSaveData>();

        foreach (var outerPair in _relationships)
        {
            foreach (var innerPair in outerPair.Value)
            {
                var relation = innerPair.Value;
                // Only save non-trivial relationships (not just "Normal" both ways)
                if (relation.Relation1 != GameConfig.RelationNormal ||
                    relation.Relation2 != GameConfig.RelationNormal ||
                    relation.MarriedDays > 0)
                {
                    result.Add(new UsurperRemake.Systems.RelationshipSaveData
                    {
                        Name1 = relation.Name1,
                        Name2 = relation.Name2,
                        IdTag1 = relation.IdTag1,  // Critical for identity tracking
                        IdTag2 = relation.IdTag2,  // Critical for identity tracking
                        Relation1 = relation.Relation1,
                        Relation2 = relation.Relation2,
                        MarriedDays = relation.MarriedDays,
                        Deleted = relation.Deleted,
                        LastUpdated = relation.LastUpdated,
                        CreatedOnGameDay = relation.CreatedOnGameDay,  // In-game day tracking (v0.26)
                        LastPlayerContactDay = relation.LastPlayerContactDay,
                        NeglectLetterSentDay = relation.NeglectLetterSentDay,
                        BannedMarry = relation.BannedMarry,
                        MarriedTimes = relation.MarriedTimes,
                        Kids = relation.Kids,
                        KilledBy1 = relation.KilledBy1,
                        KilledBy2 = relation.KilledBy2
                    });
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Import relationships from save data
    /// </summary>
    public static void ImportAllRelationships(List<UsurperRemake.Systems.RelationshipSaveData> savedRelationships)
    {
        if (savedRelationships == null) return;

        // Clear existing relationships
        _relationships.Clear();

        foreach (var saved in savedRelationships)
        {
            var key1 = GetRelationshipKey(saved.Name1, saved.Name2);
            var key2 = GetRelationshipKey(saved.Name2, saved.Name1);

            if (!_relationships.ContainsKey(key1))
                _relationships[key1] = new Dictionary<string, RelationshipRecord>();

            _relationships[key1][key2] = new RelationshipRecord
            {
                Name1 = saved.Name1,
                Name2 = saved.Name2,
                IdTag1 = saved.IdTag1 ?? "",  // Restore identity tags (critical for tracking)
                IdTag2 = saved.IdTag2 ?? "",  // Restore identity tags (critical for tracking)
                Relation1 = saved.Relation1,
                Relation2 = saved.Relation2,
                MarriedDays = saved.MarriedDays,
                Deleted = saved.Deleted,
                LastUpdated = saved.LastUpdated,
                CreatedOnGameDay = saved.CreatedOnGameDay,  // Restore in-game day tracking (v0.26)
                LastPlayerContactDay = saved.LastPlayerContactDay,
                NeglectLetterSentDay = saved.NeglectLetterSentDay,
                BannedMarry = saved.BannedMarry,
                MarriedTimes = saved.MarriedTimes,
                Kids = saved.Kids,
                KilledBy1 = saved.KilledBy1,
                KilledBy2 = saved.KilledBy2
            };
        }

    }

    #endregion

    #region Neglect (v1.2, design item F)

    /// <summary>One relationship the daily neglect pass looked at.</summary>
    public readonly record struct NeglectEvent(string OtherName, int NeglectDays, bool IsSpouse, bool Changed);

    /// <summary>Days of the player's presence since the last positive contact with <paramref name="other"/>; 0 without a record.</summary>
    public static int GetNeglectDays(Character player, Character other)
    {
        var record = FindRecord(player, other, out _);
        if (record == null || record.Deleted) return 0;
        return Math.Max(0, player.PresentDays - record.LastPlayerContactDay);
    }

    private static void StampPlayerContact(RelationshipRecord relation, Character player, Character other)
    {
        int neglect = Math.Max(0, player.PresentDays - relation.LastPlayerContactDay);
        relation.LastPlayerContactDay = player.PresentDays;
        // Making up after a long silence: one step back toward a good marriage.
        if (neglect > GameConfig.SpouseNeglectGraceDays
            && relation.Relation1 == GameConfig.RelationMarried && relation.Relation2 == GameConfig.RelationMarried)
        {
            var spouse = RomanceTracker.Instance.Spouses.FirstOrDefault(s => s.NPCName == other.Name || (!string.IsNullOrEmpty(other.ID) && s.NPCId == other.ID));
            if (spouse != null) spouse.LoveLevel = Math.Max(1, spouse.LoveLevel - GameConfig.SpouseNeglectLovePenalty);
        }
    }

    /// <summary>
    /// Runs once per present day (from RunBasicDailyReset only; the catch-up path must never call
    /// it). Every NeglectStepDays of silence, an NPC who liked the player better than Normal
    /// cools one step, never below Normal and never to hostility; a spouse stays married but
    /// LoveLevel worsens by SpouseNeglectLovePenalty after the grace period.
    /// </summary>
    public static List<NeglectEvent> ProcessNeglect(Character player)
    {
        var events = new List<NeglectEvent>();
        if (player == null) return events;
        var records = _relationships.Values.SelectMany(g => g.Values)
            .Where(r => !r.Deleted && (r.Name1 == player.Name || r.Name2 == player.Name)).ToList();
        foreach (var record in records)
        {
            bool playerIsFirst = record.Name1 == player.Name;
            string otherName = playerIsFirst ? record.Name2 : record.Name1;
            int neglect = Math.Max(0, player.PresentDays - record.LastPlayerContactDay);
            bool onStep = neglect > 0 && neglect % GameConfig.NeglectStepDays == 0;
            bool isSpouse = record.Relation1 == GameConfig.RelationMarried && record.Relation2 == GameConfig.RelationMarried;
            bool changed = false;
            if (isSpouse)
            {
                if (onStep && neglect > GameConfig.SpouseNeglectGraceDays)
                {
                    string otherId = playerIsFirst ? record.IdTag2 : record.IdTag1;
                    var spouse = RomanceTracker.Instance.Spouses.FirstOrDefault(s => !string.IsNullOrEmpty(otherId) && s.NPCId == otherId)
                        ?? RomanceTracker.Instance.Spouses.FirstOrDefault(s => s.NPCName == otherName);
                    if (spouse != null && spouse.LoveLevel < 100)
                    {
                        spouse.LoveLevel = Math.Min(100, spouse.LoveLevel + GameConfig.SpouseNeglectLovePenalty);
                        changed = true;
                    }
                }
                // v1.2.4: one letter per neglect episode, at the first present day neglect reaches
                // SpouseNeglectLetterDays. The stamp is the day it was sent, so a letter counts for
                // this episode only while it is newer than the last contact; contact starts a new
                // episode, and an old save (stamp 0) has sent none.
                if (neglect >= GameConfig.SpouseNeglectLetterDays && record.NeglectLetterSentDay <= record.LastPlayerContactDay)
                {
                    record.NeglectLetterSentDay = player.PresentDays;
                    MailSystem.SendSpouseNeglectLetter(player, otherName);
                    changed = true;
                }
                // The 28-day leaving scene (design item F: the spouse leaves at the next Home visit,
                // then ProcessDivorce) is deliberately NOT built. Maintainer decision 2026-10-02: ship
                // the 21-day letter only and hold the leaving scene until real players reach those
                // thresholds. It would go here, as a pending flag Home acts on.
            }
            else if (onStep)
            {
                int theirFeeling = playerIsFirst ? record.Relation2 : record.Relation1;
                if (theirFeeling < GameConfig.RelationNormal)
                {
                    int cooled = DecreaseRelation(theirFeeling);
                    if (playerIsFirst) record.Relation2 = cooled; else record.Relation1 = cooled;
                    record.LastUpdated = DateTime.Now;
                    SaveRelationship(record);
                    changed = true;
                }
            }
            events.Add(new NeglectEvent(otherName, neglect, isSpouse, changed));
        }
        return events;
    }

    #endregion

    /// <summary>
    /// Clear all relationships (single-player NG+)
    /// </summary>
    public void Reset()
    {
        _instanceRelationships.Clear();
        _instanceDailyGains.Clear();
    }

    /// <summary>
    /// Clear only relationships involving a specific player (online NG+)
    /// NPC-to-NPC relationships are shared and must be preserved.
    /// </summary>
    public void ResetPlayerRelationships(string playerName)
    {
        var keysToRemove = new List<(string outer, string inner)>();
        foreach (var outerPair in _instanceRelationships)
        {
            foreach (var innerPair in outerPair.Value)
            {
                var record = innerPair.Value;
                if (record.Name1.Equals(playerName, StringComparison.OrdinalIgnoreCase) ||
                    record.Name2.Equals(playerName, StringComparison.OrdinalIgnoreCase))
                {
                    keysToRemove.Add((outerPair.Key, innerPair.Key));
                }
            }
        }
        foreach (var (outer, inner) in keysToRemove)
        {
            _instanceRelationships[outer].Remove(inner);
            if (_instanceRelationships[outer].Count == 0)
                _instanceRelationships.Remove(outer);
        }
    }

    #endregion

    /// <summary>
    /// v0.63.0 slice 1: localized flavor refusal for the incest gate. Mapped
    /// per FamilyRelation. Loc keys live under family.incest_refuse_*.
    /// Adopted relations get a softer "no blood, but not done" line (still
    /// hard-blocks at the gate -- the message just acknowledges the player's
    /// "we're not actually blood" angle).
    /// </summary>
    private static string GetIncestRefusalMessage(UsurperRemake.Systems.FamilySystem.FamilyRelation rel, Character target)
    {
        var name = target?.DisplayName ?? target?.Name ?? "";
        return rel switch
        {
            UsurperRemake.Systems.FamilySystem.FamilyRelation.Self =>
                Loc.Get("family.incest_refuse_self"),
            UsurperRemake.Systems.FamilySystem.FamilyRelation.Parent =>
                Loc.Get("family.incest_refuse_parent", name),
            UsurperRemake.Systems.FamilySystem.FamilyRelation.Child =>
                Loc.Get("family.incest_refuse_child", name),
            UsurperRemake.Systems.FamilySystem.FamilyRelation.Sibling =>
                Loc.Get("family.incest_refuse_sibling", name),
            UsurperRemake.Systems.FamilySystem.FamilyRelation.HalfSibling =>
                Loc.Get("family.incest_refuse_half_sibling", name),
            UsurperRemake.Systems.FamilySystem.FamilyRelation.Grandparent =>
                Loc.Get("family.incest_refuse_grandparent", name),
            UsurperRemake.Systems.FamilySystem.FamilyRelation.Grandchild =>
                Loc.Get("family.incest_refuse_grandchild", name),
            UsurperRemake.Systems.FamilySystem.FamilyRelation.AdoptiveParent =>
                Loc.Get("family.incest_refuse_adoptive_parent", name),
            UsurperRemake.Systems.FamilySystem.FamilyRelation.AdoptiveChild =>
                Loc.Get("family.incest_refuse_adoptive_child", name),
            UsurperRemake.Systems.FamilySystem.FamilyRelation.AdoptiveSibling =>
                Loc.Get("family.incest_refuse_adoptive_sibling", name),
            _ => Loc.Get("family.incest_refuse_generic", name),
        };
    }
}
