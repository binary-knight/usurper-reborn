using UsurperRemake.Utils;
using UsurperRemake.Systems;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

/// <summary>
/// Team/Gang Warfare System - Complete implementation based on Pascal GANGWARS.PAS, TCORNER.PAS, AUTOGANG.PAS
/// Handles team creation, management, combat, territory control, and all team-related functionality
/// Direct Pascal compatibility with exact function preservation
/// </summary>
public partial class TeamSystem
{
    private NewsSystem newsSystem;
    // MailSystem is static - no need to instantiate
    private CombatEngine combatEngine;
    private RelationshipSystem relationshipSystem;
    
    // Pascal constants from INIT.PAS
    private const int MaxTeamMembers = GameConfig.MaxTeamMembers; // global_maxteammembers (1.3.18: 10)
    private const string TeamRecordFile = GameConfig.DataDir + "TEAMREC.DAT";
    private const string TeamRecordText = GameConfig.DataDir + "TEAMREC.TXT";
    
    // Team battle headers from AUTOGANG.PAS (v1.2.5: Loc keys, in the writer's language)
    private static readonly string[] GangWarHeaderKeys =
    {
        "team.war_header_1",
        "team.war_header_2",
        "team.war_header_3",
        "team.war_header_4",
        "team.war_header_5",
        "team.war_header_6"
    };

    private static string RandomGangWarHeader() => Loc.Get(GangWarHeaderKeys[Random.Shared.Next(GangWarHeaderKeys.Length)]);

    // v1.2.5: names in news and mail keep the news colours around them
    private static string PlayerName(string name) => $"{GameConfig.NewsColorPlayer}{name}{GameConfig.NewsColorDefault}";
    private static string TeamName(string team) => $"{GameConfig.NewsColorHighlight}{team}{GameConfig.NewsColorDefault}";
    private static string LoserName(string team) => $"{GameConfig.NewsColorDeath}{team}{GameConfig.NewsColorDefault}";
    
    public TeamSystem()
    {
        newsSystem = NewsSystem.Instance;
        combatEngine = new CombatEngine();
        relationshipSystem = RelationshipSystem.Instance;
    }
    
    #region Pascal Function Implementation - TCORNER.PAS
    
    /// <summary>
    /// Create a new team - Pascal TCORNER.PAS team creation functionality
    /// </summary>
    public bool CreateTeam(Character player, string teamName, string password)
    {
        if (string.IsNullOrEmpty(teamName) || teamName.Length > 40)
            return false;
            
        if (string.IsNullOrEmpty(password) || password.Length > 20)
            return false;
            
        if (!string.IsNullOrEmpty(player.Team))
            return false; // Already in a team
            
        // Check if team name already exists
        if (DoesTeamExist(teamName))
            return false;
            
        // Set team properties
        player.Team = teamName;
        player.TeamPW = password;
        player.CTurf = false; // No town control initially
        player.TeamRec = 0;   // No record yet
        
        // News announcement
        newsSystem.WriteTeamNews(Loc.Get("team.news_formed_header"),
            Loc.Get("team.news_gang_formed", PlayerName(player.Name2), TeamName(teamName)));
            
        return true;
    }
    
    /// <summary>
    /// Join existing team - Pascal TCORNER.PAS team joining functionality
    /// </summary>
    public bool JoinTeam(Character player, string teamName, string password)
    {
        if (!string.IsNullOrEmpty(player.Team))
            return false; // Already in a team
            
        // Find team leader to verify password
        var teamLeader = GetTeamLeader(teamName);
        if (teamLeader == null)
            return false;
            
        if (teamLeader.TeamPW != password)
            return false; // Wrong password
            
        // Check if team is full
        if (GetTeamMemberCount(teamName) >= MaxTeamMembers)
            return false;
            
        // Transfer team status from leader to new member
        TransferTeamStatus(teamLeader, player);
        
        // News announcement
        newsSystem.WriteTeamNews(Loc.Get("street_encounter.gang.news_header"),
            Loc.Get("street_encounter.gang.news_joined", PlayerName(player.Name2), TeamName(teamName)));
            
        // Notify team members
        NotifyTeamMembers(teamName, Loc.Get("team.notify_joined", player.Name2), player.Name2);
        
        return true;
    }
    
    /// <summary>
    /// Quit team - Pascal TCORNER.PAS team quitting functionality  
    /// </summary>
    public bool QuitTeam(Character player)
    {
        if (string.IsNullOrEmpty(player.Team))
            return false;
            
        string oldTeam = player.Team;
        bool hadTurf = player.CTurf;
        
        // Remove player from team
        player.Team = "";
        player.TeamPW = "";
        player.CTurf = false;
        player.TeamRec = 0;
        player.GymOwner = 0;
        
        // Check if team still has members
        int remainingMembers = GetTeamMemberCount(oldTeam);
        
        if (remainingMembers == 0)
        {
            // Team dissolved — clean up city control
            if (hadTurf)
            {
                CityControlSystem.Instance.RemoveCityControl(oldTeam);
            }

            newsSystem.WriteTeamNews(Loc.Get("team.news_dissolved_header"),
                Loc.Get("team.news_dissolved", TeamName(oldTeam)));
        }
        else
        {
            // Notify remaining team members
            NotifyTeamMembers(oldTeam, Loc.Get("team.notify_left", player.Name2), player.Name2);

            newsSystem.WriteTeamNews(Loc.Get("team.news_deserter_header"),
                Loc.Get("team.news_deserter", PlayerName(player.Name2), TeamName(oldTeam)));
        }
        
        return true;
    }
    
    /// <summary>
    /// Sack team member - Pascal TCORNER.PAS member removal functionality
    /// </summary>
    public bool SackTeamMember(Character leader, string memberName)
    {
        if (string.IsNullOrEmpty(leader.Team))
            return false;
            
        var member = GetCharacterByName(memberName);
        if (member == null || member.Team != leader.Team)
            return false;
            
        if (member.Name2 == leader.Name2)
            return false; // Can't sack yourself
            
        string teamName = member.Team;
        bool memberHadTurf = member.CTurf;

        // Remove member
        member.Team = "";
        member.TeamPW = "";
        member.CTurf = false;
        member.TeamRec = 0;
        member.GymOwner = 0;

        // If sacked member had CTurf, check if remaining members still have it
        // If no one else has CTurf, the team loses city control
        if (memberHadTurf)
        {
            var remainingMembers = GetTeamMembers(teamName);
            bool anyoneHasTurf = remainingMembers.Any(m => m.CTurf);
            if (!anyoneHasTurf && remainingMembers.Count > 0)
            {
                // No remaining member has CTurf — city control is lost
                CityControlSystem.Instance.RemoveCityControl(teamName);
            }
            else if (remainingMembers.Count == 0)
            {
                CityControlSystem.Instance.RemoveCityControl(teamName);
            }
        }

        // Mail the sacked member
        MailSystem.SendMail(member.Name2, Loc.Get("team.mail_subject_team"),
            Loc.Get("team.mail_sacked", GameConfig.NewsColorDeath, GameConfig.NewsColorDefault, PlayerName(leader.Name2)));
        
        // Notify team members
        NotifyTeamMembers(teamName, Loc.Get("team.notify_sacked", leader.Name2, memberName), leader.Name2);
        
        // News announcement
        newsSystem.WriteTeamNews(Loc.Get("team.news_turbulence_header"),
            Loc.Get("team.news_gang_sacked", PlayerName(leader.Name2), PlayerName(memberName), TeamName(teamName)));
        
        return true;
    }
    
    /// <summary>
    /// Send message to team - Pascal TCORNER.PAS team communication
    /// </summary>
    public void SendTeamMessage(Character player, string message)
    {
        if (string.IsNullOrEmpty(player.Team))
            return;
            
        var teamMembers = GetTeamMembers(player.Team);
        foreach (var member in teamMembers)
        {
            if (member.Name2 != player.Name2)
            {
                MailSystem.SendMail(member.Name2, Loc.Get("team.mail_subject_message"),
                    Loc.Get("team.mail_from", PlayerName(player.Name2), message));
            }
        }
    }
    
    #endregion
    
    #region Pascal Function Implementation - GANGWARS.PAS
    
    /// <summary>
    /// Main gang wars function - Direct implementation of Pascal GANGWARS.PAS Gang_Wars procedure
    /// </summary>
    public async Task<bool> GangWars(Character attacker, string opponentTeam, bool turfWar)
    {
        if (string.IsNullOrEmpty(attacker.Team))
            return false;
            
        if (attacker.TFights <= 0)
            return false;
            
        // Check if opponent team can fight
        var opponentMembers = GetActiveCombatMembers(opponentTeam);
        if (opponentMembers.Count == 0)
            return false;
            
        // Load attacking team members
        var attackingMembers = GetActiveCombatMembers(attacker.Team);
        if (attackingMembers.Count == 0)
            return false;
            
        attacker.TFights--;
        
        // Territory control check
        if (turfWar)
        {
            var turfController = GetTurfController();
            if (turfController == null)
            {
                // Easy takeover - no one controls town
                await EasyTownTakeover(attacker, opponentTeam);
                return true;
            }
            
            opponentTeam = turfController.Team;
            opponentMembers = GetActiveCombatMembers(opponentTeam);
            
            if (opponentMembers.Count == 0)
            {
                // Defenders are dead/imprisoned
                await EasyTownTakeover(attacker, opponentTeam);
                return true;
            }
        }
        
        // Prepare for battle
        var attackerTeam = PrepareTeamForBattle(attackingMembers, attacker.Team);
        var defenderTeam = PrepareTeamForBattle(opponentMembers, opponentTeam);
        
        // Battle announcement
        string header = RandomGangWarHeader();
        newsSystem.WriteTeamNews(header,
            Loc.Get("team.news_challenged", TeamName(attacker.Team), TeamName(opponentTeam)));
        
        // Conduct team battle
        var battleResult = await ConductTeamBattle(attackerTeam, defenderTeam, turfWar);
        
        // Process battle results
        await ProcessBattleResults(battleResult, attacker, opponentTeam, turfWar);
        
        return true;
    }
    
    /// <summary>
    /// Easy town takeover when defenders can't fight - Pascal GANGWARS.PAS functionality
    /// </summary>
    private async Task EasyTownTakeover(Character attacker, string opponentTeam)
    {
        // Set territory control
        SetRemoveTurfFlags(attacker, opponentTeam, 1); // 1 = mail about easy takeover
        
        newsSystem.WriteTeamNews(Loc.Get("team.news_takeover_header"),
            Loc.Get("team.news_takeover", TeamName(attacker.Team)));
            
        newsSystem.Newsy(Loc.Get("team.news_takeover_led", PlayerName(attacker.Name2), LoserName(opponentTeam)),
            false, GameConfig.NewsCategory.General);
    }
    
    /// <summary>
    /// Set/Remove turf flags - Pascal GANGWARS.PAS SetRemove_TurfFlags procedure
    /// </summary>
    private void SetRemoveTurfFlags(Character winner, string loserTeam, int mailType)
    {
        // Set winner's team flags (only if alive and not imprisoned)
        bool winnerPermaDead = winner is NPC npcWinner && npcWinner.IsDead;
        if (winner.IsAlive && !winnerPermaDead && winner.DaysInPrison <= 0)
        {
            winner.CTurf = true;
            winner.TeamRec = 0; // Reset record counter
        }

        var winningTeam = GetTeamMembers(winner.Team);
        foreach (var member in winningTeam)
        {
            if (member.Name2 != winner.Name2)
            {
                bool memberPermaDead = member is NPC npcW && npcW.IsDead;
                // Only grant CTurf to alive, non-imprisoned members
                if (member.IsAlive && !memberPermaDead && member.DaysInPrison <= 0)
                {
                    member.CTurf = true;
                    member.TeamRec = 0;
                }

                // Only mail alive members
                if (member.IsAlive && !memberPermaDead)
                {
                    string mailSubject = Loc.Get("team.mail_subject_town_control");
                    string mailMessage = mailType == 1
                        ? Loc.Get("team.mail_won_easy", winner.Name2)
                        : Loc.Get("team.mail_won_contested", winner.Name2, loserTeam);

                    MailSystem.SendMail(member.Name2, mailSubject, mailMessage);
                }
            }
        }

        // Remove loser's team flags
        var losingTeam = GetTeamMembers(loserTeam);
        foreach (var member in losingTeam)
        {
            member.CTurf = false;

            // Only mail alive members
            bool loserPermaDead = member is NPC npcL && npcL.IsDead;
            if (member.IsAlive && !loserPermaDead)
            {
                string lossSubject = LoserName(Loc.Get("team.mail_subject_lost_control"));
                string lossMessage = mailType == 1
                    ? Loc.Get("team.mail_lost_easy", winner.Name2)
                    : Loc.Get("team.mail_lost_contested", winner.Name2);

                MailSystem.SendMail(member.Name2, lossSubject, lossMessage);
            }
        }
    }
    
    #endregion
    
    #region Pascal Function Implementation - AUTOGANG.PAS
    
    /// <summary>
    /// Automated gang warfare - Pascal AUTOGANG.PAS Auto_Gangwar procedure
    /// </summary>
    public async Task AutoGangWar(string gang1, string gang2)
    {
        var team1Members = GetActiveCombatMembers(gang1);
        var team2Members = GetActiveCombatMembers(gang2);
        
        if (team1Members.Count == 0 || team2Members.Count == 0)
            return;
            
        // Check for turf war
        bool turfWar = team1Members.Any(m => m.CTurf) || team2Members.Any(m => m.CTurf);
        
        // Battle announcement
        string header = RandomGangWarHeader();
        string announcement = Loc.Get("team.news_auto_challenged", TeamName(gang1), TeamName(gang2));
        string turfMessage = turfWar ? Loc.Get("team.news_turf_challenge") : "";
        
        newsSystem.Newsy($"{header}: {announcement} {turfMessage}", false, GameConfig.NewsCategory.General);
        
        // Conduct automated battle
        var team1Prepared = PrepareTeamForBattle(team1Members, gang1);
        var team2Prepared = PrepareTeamForBattle(team2Members, gang2);
        
        var battleResult = await ConductAutomatedTeamBattle(team1Prepared, team2Prepared, turfWar);
        
        // Process results
        await ProcessAutoBattleResults(battleResult, gang1, gang2, turfWar);
    }
    
    #endregion
    
    #region Team Battle System
    
    /// <summary>
    /// Prepare team for battle - load and organize members
    /// </summary>
    private List<Character> PrepareTeamForBattle(List<Character> members, string teamName)
    {
        var preparedTeam = new List<Character>();
        
        foreach (var member in members.Take(MaxTeamMembers))
        {
            // Reset HP for battle
            member.HP = member.MaxHP;
            
            // Check inventory and equipment
            CheckInventory(member);
            
            preparedTeam.Add(member);
        }
        
        // Shuffle team for varied battles (Pascal shuffling logic)
        ShuffleTeam(preparedTeam);
        
        return preparedTeam;
    }
    
    /// <summary>
    /// Conduct team vs team battle
    /// </summary>
    private async Task<TeamBattleResult> ConductTeamBattle(List<Character> team1, List<Character> team2, bool turfWar)
    {
        var result = new TeamBattleResult
        {
            Team1 = team1[0].Team,
            Team2 = team2[0].Team,
            TurfWar = turfWar,
            Rounds = new List<BattleRound>()
        };
        
        int round = 1;
        
        while (HasAliveMembersBoth(team1, team2) && round <= 10)
        {
            var roundResult = await ConductBattleRound(team1, team2, round);
            result.Rounds.Add(roundResult);
            
            // Check for battle end conditions
            if (!HasAliveMembers(team1))
            {
                result.Winner = team2[0].Team;
                result.Loser = team1[0].Team;
                break;
            }
            else if (!HasAliveMembers(team2))
            {
                result.Winner = team1[0].Team;
                result.Loser = team2[0].Team;
                break;
            }
            
            round++;
        }
        
        // If no clear winner after max rounds, determine by remaining HP
        if (string.IsNullOrEmpty(result.Winner))
        {
            long team1HP = team1.Sum(m => Math.Max(0, m.HP));
            long team2HP = team2.Sum(m => Math.Max(0, m.HP));
            
            if (team1HP > team2HP)
            {
                result.Winner = team1[0].Team;
                result.Loser = team2[0].Team;
            }
            else
            {
                result.Winner = team2[0].Team;
                result.Loser = team1[0].Team;
            }
        }
        
        return result;
    }
    
    /// <summary>
    /// Conduct single battle round between teams
    /// </summary>
    private async Task<BattleRound> ConductBattleRound(List<Character> team1, List<Character> team2, int roundNumber)
    {
        var round = new BattleRound { RoundNumber = roundNumber, Battles = new List<SingleBattle>() };
        
        // Pair up fighters for this round
        var pairs = CreateBattlePairs(team1, team2);
        
        foreach (var pair in pairs)
        {
            if (pair.Fighter1.HP > 0 && pair.Fighter2.HP > 0)
            {
                var battle = await combatEngine.ConductPlayerVsPlayerCombat(pair.Fighter1, pair.Fighter2, false);
                
                round.Battles.Add(new SingleBattle
                {
                    Fighter1 = pair.Fighter1.Name2,
                    Fighter2 = pair.Fighter2.Name2,
                    Winner = battle.Winner?.Name2 ?? "Draw",
                    Damage1 = (int)Math.Max(0, pair.Fighter1.MaxHP - pair.Fighter1.HP),
                    Damage2 = (int)Math.Max(0, pair.Fighter2.MaxHP - pair.Fighter2.HP)
                });
                
                // Update kill statistics
                if (pair.Fighter1.HP <= 0)
                {
                    relationshipSystem.UpdateKillStats(pair.Fighter2, pair.Fighter1);
                }
                else if (pair.Fighter2.HP <= 0)
                {
                    relationshipSystem.UpdateKillStats(pair.Fighter1, pair.Fighter2);
                }
            }
        }
        
        return round;
    }
    
    #endregion
    
    #region Utility Functions
    
    /// <summary>
    /// Get team members who can participate in combat
    /// </summary>
    private List<Character> GetActiveCombatMembers(string teamName)
    {
        var allCharacters = GetAllCharacters();
        return allCharacters.Where(c =>
            c.Team == teamName &&
            c.HP > 0 &&
            c.IsAlive &&
            !(c is NPC npcCheck && npcCheck.IsDead) &&
            c.Allowed &&
            c.Location != GameConfig.OfflineLocationPrison &&
            c.DaysInPrison <= 0 &&
            !c.Deleted).ToList();
    }
    
    /// <summary>
    /// Get character controlling the turf/town
    /// </summary>
    private Character GetTurfController()
    {
        var allCharacters = GetAllCharacters();
        return allCharacters.FirstOrDefault(c => c.CTurf && !string.IsNullOrEmpty(c.Team)
            && c.IsAlive && !(c is NPC npc && npc.IsDead) && c.DaysInPrison <= 0);
    }
    
    /// <summary>
    /// Check if team exists
    /// </summary>
    private bool DoesTeamExist(string teamName)
    {
        var allCharacters = GetAllCharacters();
        return allCharacters.Any(c => c.Team == teamName && !c.Deleted);
    }
    
    /// <summary>
    /// Get team leader (first active member found)
    /// </summary>
    private Character GetTeamLeader(string teamName)
    {
        var allCharacters = GetAllCharacters();
        return allCharacters.FirstOrDefault(c => c.Team == teamName && !c.Deleted);
    }
    
    /// <summary>
    /// Get team member count
    /// </summary>
    private int GetTeamMemberCount(string teamName)
    {
        var allCharacters = GetAllCharacters();
        return allCharacters.Count(c => c.Team == teamName && !c.Deleted);
    }
    
    /// <summary>
    /// Get all team members
    /// </summary>
    private List<Character> GetTeamMembers(string teamName)
    {
        var allCharacters = GetAllCharacters();
        return allCharacters.Where(c => c.Team == teamName && !c.Deleted).ToList();
    }
    
    /// <summary>
    /// Transfer team status from one member to another - Pascal TCORNER.PAS functionality
    /// New joiners inherit CTurf only if their team currently controls the city.
    /// TeamRec starts at 0 for new members.
    /// </summary>
    private void TransferTeamStatus(Character from, Character to)
    {
        to.Team = from.Team;
        to.TeamPW = from.TeamPW;
        // Only grant CTurf if the team actually controls the city right now
        var controllingTeam = CityControlSystem.Instance.GetControllingTeam();
        to.CTurf = !string.IsNullOrEmpty(controllingTeam) && controllingTeam == from.Team;
        to.TeamRec = 0;
    }
    
    /// <summary>
    /// Notify team members of events
    /// </summary>
    private void NotifyTeamMembers(string teamName, string message, string excludePlayer = "")
    {
        var teamMembers = GetTeamMembers(teamName);
        foreach (var member in teamMembers)
        {
            if (member.Name2 != excludePlayer)
            {
                // Send online message if possible, otherwise mail
                MailSystem.SendMail(member.Name2, Loc.Get("team.mail_subject_update"), message);
            }
        }
    }
    
    /// <summary>
    /// Shuffle team for varied battles - Pascal shuffling logic from GANGWARS.PAS
    /// </summary>
    private void ShuffleTeam(List<Character> team)
    {
        for (int i = 0; i < team.Count * 2; i++)
        {
            int x = Random.Shared.Next(team.Count);
            int y = Random.Shared.Next(team.Count);
            if (x != y && x < team.Count && y < team.Count)
            {
                (team[x], team[y]) = (team[y], team[x]);
            }
        }
    }
    
    /// <summary>
    /// Check character inventory for battle - Pascal functionality
    /// Ensures equipment bonuses are properly applied before combat
    /// </summary>
    private void CheckInventory(Character character)
    {
        // Recalculate stats to ensure equipment bonuses are applied
        // This mirrors the Pascal check_inventory that recalculates WeapPow/ArmPow
        character.RecalculateStats();
    }
    
    /// <summary>
    /// Get character by name
    /// </summary>
    private Character GetCharacterByName(string name)
    {
        var allCharacters = GetAllCharacters();
        return allCharacters.FirstOrDefault(c => c.Name2 == name && !c.Deleted);
    }
    
    /// <summary>
    /// Get all characters in the game (NPCs from NPCSpawnSystem + any players)
    /// </summary>
    private List<Character> GetAllCharacters()
    {
        var characters = new List<Character>();

        // Get all active NPCs from NPCSpawnSystem
        var npcs = NPCSpawnSystem.Instance?.ActiveNPCs;
        if (npcs != null)
        {
            characters.AddRange(npcs);
        }


        return characters;
    }
    
    /// <summary>
    /// Check if team has alive members
    /// </summary>
    private bool HasAliveMembers(List<Character> team)
    {
        return team.Any(m => m.HP > 0);
    }
    
    /// <summary>
    /// Check if both teams have alive members
    /// </summary>
    private bool HasAliveMembersBoth(List<Character> team1, List<Character> team2)
    {
        return HasAliveMembers(team1) && HasAliveMembers(team2);
    }
    
    /// <summary>
    /// Create battle pairs for round
    /// </summary>
    private List<BattlePair> CreateBattlePairs(List<Character> team1, List<Character> team2)
    {
        var pairs = new List<BattlePair>();
        var aliveTeam1 = team1.Where(m => m.HP > 0).ToList();
        var aliveTeam2 = team2.Where(m => m.HP > 0).ToList();
        
        int maxPairs = Math.Min(aliveTeam1.Count, aliveTeam2.Count);
        
        for (int i = 0; i < maxPairs; i++)
        {
            pairs.Add(new BattlePair
            {
                Fighter1 = aliveTeam1[i],
                Fighter2 = aliveTeam2[i]
            });
        }
        
        return pairs;
    }
    
    /// <summary>
    /// Conduct automated team battle (for NPC vs NPC)
    /// </summary>
    private async Task<TeamBattleResult> ConductAutomatedTeamBattle(List<Character> team1, List<Character> team2, bool turfWar)
    {
        // Simplified automated battle for NPCs
        var result = new TeamBattleResult
        {
            Team1 = team1[0].Team,
            Team2 = team2[0].Team,
            TurfWar = turfWar
        };

        // Determine winner based on team power
        long team1Power = team1.Sum(m => m.Level + m.Strength + m.Defence);
        long team2Power = team2.Sum(m => m.Level + m.Strength + m.Defence);

        // Add some randomness
        team1Power += Random.Shared.Next(-50, 51);
        team2Power += Random.Shared.Next(-50, 51);
        
        if (team1Power > team2Power)
        {
            result.Winner = team1[0].Team;
            result.Loser = team2[0].Team;
        }
        else
        {
            result.Winner = team2[0].Team;
            result.Loser = team1[0].Team;
        }
        
        return result;
    }
    
    /// <summary>
    /// Process battle results
    /// </summary>
    private async Task ProcessBattleResults(TeamBattleResult result, Character attacker, string defenderTeam, bool turfWar)
    {
        if (result.Winner == attacker.Team)
        {
            // Attacker won
            newsSystem.WriteTeamNews(Loc.Get("team.news_victory_header"),
                Loc.Get("team.news_defeated", TeamName(result.Winner), LoserName(result.Loser)));
            
            if (turfWar)
            {
                SetRemoveTurfFlags(attacker, defenderTeam, 2); // 2 = mail about contested takeover
            }
        }
        else
        {
            // Attacker lost
            newsSystem.WriteTeamNews(Loc.Get("team.news_repelled_header"),
                Loc.Get("team.news_defended", TeamName(result.Winner), LoserName(result.Loser)));
        }
    }
    
    /// <summary>
    /// Process automated battle results
    /// </summary>
    private async Task ProcessAutoBattleResults(TeamBattleResult result, string gang1, string gang2, bool turfWar)
    {
        newsSystem.WriteTeamNews(Loc.Get("team.news_auto_header"),
            Loc.Get("team.news_auto_defeated", TeamName(result.Winner), LoserName(result.Loser)));
        
        if (turfWar)
        {
            // Handle turf transfer in automated battles
            var winningTeam = GetTeamMembers(result.Winner);
            var losingTeam = GetTeamMembers(result.Loser);

            foreach (var member in winningTeam)
            {
                // Only grant CTurf to alive, non-imprisoned members
                bool isPermaDead = member is NPC npcAuto && npcAuto.IsDead;
                if (member.IsAlive && !isPermaDead && member.DaysInPrison <= 0)
                {
                    member.CTurf = true;
                    member.TeamRec = 0;
                }
            }

            foreach (var member in losingTeam)
            {
                member.CTurf = false;
            }
        }
    }
    
    #endregion
    
    #region Data Structures
    
    public class TeamBattleResult
    {
        public string Team1 { get; set; }
        public string Team2 { get; set; }
        public string Winner { get; set; }
        public string Loser { get; set; }
        public bool TurfWar { get; set; }
        public List<BattleRound> Rounds { get; set; } = new List<BattleRound>();
    }
    
    public class BattleRound
    {
        public int RoundNumber { get; set; }
        public List<SingleBattle> Battles { get; set; } = new List<SingleBattle>();
    }
    
    public class SingleBattle
    {
        public string Fighter1 { get; set; }
        public string Fighter2 { get; set; }
        public string Winner { get; set; }
        public int Damage1 { get; set; }
        public int Damage2 { get; set; }
    }
    
    public class BattlePair
    {
        public Character Fighter1 { get; set; }
        public Character Fighter2 { get; set; }
    }

    #endregion

    #region Recruitment (v0.57.11)

    /// <summary>
    /// Classifies the relationship-band a potential recruit falls into,
    /// relative to the recruiting player. Drives both the price multiplier
    /// and the UI presentation (tag, sort order, refusal flavor).
    /// </summary>
    public enum RecruitmentBand
    {
        /// <summary>Hidden from recruitment entirely (lover/spouse/FWB/ex).</summary>
        Hidden,
        /// <summary>v0.63.0 slice 3b C3: adult biological child of the player. Deepest discount, dedicated tag, blood-ties-thicker-than-friendship band.</summary>
        Family,
        /// <summary>Discounted price (≤ Friendship / Trust / Respect).</summary>
        Friend,
        /// <summary>Baseline price (= Normal).</summary>
        Neutral,
        /// <summary>Surcharge price (≤ Suspicious / Anger).</summary>
        Rival,
        /// <summary>Refuses to join at any price (Enemy / Hate).</summary>
        Refused
    }

    /// <summary>
    /// v0.57.11: maps a recruit's relationship to the player into a band +
    /// multiplier pair. The 5 spec bands (Friend / Neutral / Rival) collapse
    /// eight numeric relationship tiers plus the `RomanceTracker` partner-filter
    /// into presentation-layer buckets the UI can render cleanly.
    ///
    /// Romantic partners (spouse / lover / FWB / ex, via `RomanceTracker`) return
    /// `(Hidden, 1.0)` regardless of numeric relationship score. The caller is
    /// expected to drop Hidden entries before rendering.
    /// </summary>
    public static (RecruitmentBand band, double multiplier) GetRecruitmentBand(Character player, NPC npc)
    {
        // Partner filter: romantic relationships take NPCs out of the recruitable
        // pool entirely, regardless of their numeric relationship score. Matches
        // the spec — lovers / spouses / FWB / ex are life-partners, not hirelings.
        var romanceType = RomanceTracker.Instance.GetRelationType(npc.ID);
        if (romanceType == RomanceRelationType.Spouse
         || romanceType == RomanceRelationType.Lover
         || romanceType == RomanceRelationType.FWB
         || romanceType == RomanceRelationType.Ex)
        {
            return (RecruitmentBand.Hidden, 1.0);
        }

        // v0.63.0 slice 3b C3: adult-child filter. If the candidate is one of
        // the player's grown biological children, they go into the Family
        // band with the deepest discount (GameConfig.AdultChildRecruitmentDiscount).
        // Blood ties beat friendship ties. Family band takes precedence over the
        // numeric relationship score, since an adult child you're temporarily
        // estranged from (low score) should still get the family discount.
        if (FamilySystem.Instance?.IsAdultChildOf(npc, player) ?? false)
        {
            return (RecruitmentBand.Family, GameConfig.AdultChildRecruitmentDiscount);
        }

        // v0.63.1 family-grudge filter: an NPC whose parent / sibling / child
        // the player killed refuses to join their team regardless of friendship
        // score. Runs AFTER the adult-child gate (own kid would never carry a
        // grudge against parent in this scope -- own-kid case is handled by
        // Family band above and InteractWithNPC's recognition path).
        if (FamilySystem.HasGrudgeAgainst(npc, player))
        {
            return (RecruitmentBand.Refused, 1.0);
        }

        // Score-based bands. Lower score = better relationship. See
        // GameConfig.Relation* constants for the numeric thresholds.
        int score = RelationshipSystem.GetRelationshipStatus(player, npc);

        if (score <= GameConfig.RelationFriendship) return (RecruitmentBand.Friend, GameConfig.RecruitPriceFriendship);
        if (score <= GameConfig.RelationTrust)      return (RecruitmentBand.Friend, GameConfig.RecruitPriceTrust);
        if (score <= GameConfig.RelationRespect)    return (RecruitmentBand.Friend, GameConfig.RecruitPriceRespect);
        if (score <= GameConfig.RelationNormal)     return (RecruitmentBand.Neutral, GameConfig.RecruitPriceNormal);
        if (score <= GameConfig.RelationSuspicious) return (RecruitmentBand.Rival, GameConfig.RecruitPriceSuspicious);
        if (score <= GameConfig.RelationAnger)      return (RecruitmentBand.Rival, GameConfig.RecruitPriceAnger);

        // Enemy (100) and Hate (110) both refuse per design decision.
        return (RecruitmentBand.Refused, 1.0);
    }

    /// <summary>
    /// v0.57.11: computes the base recruitment cost from level + stats, matching
    /// the original formula at <c>TeamCornerLocation.CalculateRecruitmentCost</c>.
    /// Extracted into <c>TeamSystem</c> so it's testable and shared between the
    /// list render and the search-confirmation paths.
    /// </summary>
    public static long GetRecruitmentBaseCost(NPC npc, Character recruiter)
    {
        long baseCost = GetRecruitmentLevelCost(npc.Level)
                      + (npc.Strength + npc.Defence + npc.Agility) * 20;

        // Level-gap modifier: overlevelled NPCs cost more, underlevelled NPCs
        // cost less. Applied BEFORE the relationship multiplier so social
        // standing layers on top. v1.2.8: the surcharge is graded (5% per level
        // above the recruiter, capped at x1.5), in whole percent so no price is
        // lost to a rounding of 1.15 or 1.35.
        if (npc.Level > recruiter.Level)
            baseCost = baseCost * GetRecruitmentAboveLevelPercent(npc.Level, recruiter.Level) / 100;
        else if (npc.Level < recruiter.Level - 5)
            baseCost = (long)(baseCost * 0.7);

        return Math.Max(100, baseCost);
    }

    /// <summary>
    /// v1.2.8: the per-level part of the hire price, the lower of level * 2000 and level * level * 80.
    /// The two are equal at level 25, so the price is unchanged from level 25 up.
    /// </summary>
    public static long GetRecruitmentLevelCost(int level)
    {
        long linear = (long)level * GameConfig.NpcRecruitmentCostPerLevel;
        long square = (long)level * level * GameConfig.NpcRecruitmentCostPerLevelSquared;
        return Math.Min(linear, square);
    }

    /// <summary>
    /// v1.2.8: the price of an NPC above the recruiter's level, in percent of the base price: 5% per
    /// level above, capped at 150 (10 or more levels above). 100 when the NPC is not above.
    /// </summary>
    public static int GetRecruitmentAboveLevelPercent(int npcLevel, int recruiterLevel)
    {
        long above = (long)npcLevel - recruiterLevel;
        if (above <= 0) return 100;
        return (int)Math.Min(GameConfig.RecruitAboveLevelMaxPercent,
                             100 + above * GameConfig.RecruitAboveLevelPercentPerLevel);
    }

    /// <summary>
    /// v1.2.8: the daily wage of a team NPC, the lower of level * 100 and level * level * 4, never
    /// below 1 gold (levels 1 to 3 pay 4, 16 and 36). Equal to level * 100 from level 25 up. The hire
    /// list, the line shown after hiring and the daily charge all read this one method.
    /// </summary>
    public static long GetDailyWage(int level)
    {
        if (level <= 0) return 0;
        long linear = (long)level * GameConfig.NpcDailyWagePerLevel;
        long square = (long)level * level * GameConfig.NpcDailyWagePerLevelSquared;
        return Math.Max(1, Math.Min(linear, square));
    }

    /// <summary>v1.2.8: the daily wage of this team NPC (see <see cref="GetDailyWage(int)"/>).</summary>
    public static long GetDailyWage(NPC npc) => GetDailyWage(npc.Level);

    /// <summary>
    /// 1.3.2 wiki depth: the wage and companion team constants the party guides print, as a new dictionary
    /// keyed by the constant names. Read only by the wiki export and its tests; nothing in play reads it.
    /// </summary>
    internal static SortedDictionary<string, object?> WikiPartyConstants() => new()
    {
        [nameof(GameConfig.NpcDailyWagePerLevel)] = GameConfig.NpcDailyWagePerLevel,
        [nameof(GameConfig.NpcDailyWagePerLevelSquared)] = GameConfig.NpcDailyWagePerLevelSquared,
        [nameof(GameConfig.TeamBetrayalPointsPerEvent)] = GameConfig.TeamBetrayalPointsPerEvent,
        [nameof(GameConfig.TeamBetrayalWarningPoints)] = GameConfig.TeamBetrayalWarningPoints,
        [nameof(GameConfig.TeamBetrayalKindnessMinGain)] = GameConfig.TeamBetrayalKindnessMinGain,
        [nameof(GameConfig.TeamBetrayalRejoinLoyalty)] = GameConfig.TeamBetrayalRejoinLoyalty,
    };

    /// <summary>
    /// v0.57.11: final recruitment cost (base × relationship multiplier). Returns
    /// -1 when the NPC refuses at any price (Enemy / Hate / romantic partner).
    /// Callers should check `band` separately and render refusal / hidden states
    /// via <see cref="GetRecruitmentBand"/> — this helper's "-1 means refused"
    /// return is a terse signal for cost-only consumers.
    /// </summary>
    public static long GetRecruitmentCost(Character player, NPC npc)
    {
        var (band, mult) = GetRecruitmentBand(player, npc);
        if (band == RecruitmentBand.Refused || band == RecruitmentBand.Hidden)
            return -1;
        long baseCost = GetRecruitmentBaseCost(npc, player);
        return Math.Max(100, (long)(baseCost * mult));
    }

    /// <summary>
    /// v0.57.11: centralized filter deciding whether an NPC is a valid
    /// recruitment candidate for the paginated list. Mirror logic also lives
    /// in the name-search path — but search shows hidden/refused NPCs anyway
    /// with a dedicated refusal message, so search calls <see cref="GetRecruitmentBand"/>
    /// directly rather than this filter. Both paths use the same band mapping.
    ///
    /// Rules applied here:
    ///   - NPC must be alive (HP > 0) and not permadead.
    ///   - NPC must not already be on a team.
    ///   - NPC cannot be a "special" scripted character (Seth Able, etc.).
    ///   - NPC cannot be in prison.
    ///   - NPC cannot be a romantic partner (filtered via band = Hidden).
    ///
    /// Hate/Enemy (`band == Refused`) NPCs DO appear in the list, tagged
    /// "(won't join)" in the UI — the player gets narrative signal that a
    /// specific NPC has it in for them. They just can't actually hire them.
    /// That's a design call — if we wanted to hide refused NPCs too, change
    /// this filter to also exclude `band == Refused`.
    /// </summary>
    /// <summary>
    /// v1.2.8 (H2): the town locations the Team Corner hire list and its name search read. A recruit pool
    /// arrival is placed in one of them (NPCSpawnSystem.GenerateImmigrantNPC).
    /// </summary>
    public static readonly string[] RecruitTownLocations =
        { "Main Street", "Auction House", "Inn", "Temple", "Church", "Weapon Shop", "Armor Shop", "Castle", "Bank", "Team Corner" };

    public static bool IsRecruitable(Character player, NPC npc, out RecruitmentBand band)
    {
        band = RecruitmentBand.Neutral;
        if (npc == null) return false;
        if (!npc.IsAlive) return false;
        if (npc.IsDead) return false;
        if (!string.IsNullOrEmpty(npc.Team)) return false;
        if (npc.IsSpecialNPC) return false;        // v0.57.11: Seth Able etc. — not recruitable
        if (npc.DaysInPrison > 0) return false;    // v0.57.11: prisoners aren't available
        // v0.60.0: gods/immortals are not recruitable. Player report (Spudder,
        // Lv.22 Voidreaver): "God characters showing up in team after rolling
        // new character, can be used in dungeons." Immortal players (those who
        // ascended) live in the world as IsImmortal=true characters; they are
        // meant to be venerated, not hired. The recruitment menu was missing
        // this filter, so gods passed through to the team picker like any NPC.
        if (npc.IsImmortal) return false;

        (band, _) = GetRecruitmentBand(player, npc);
        return band != RecruitmentBand.Hidden;     // refused bands still render, with a tag
    }

    #endregion
}
