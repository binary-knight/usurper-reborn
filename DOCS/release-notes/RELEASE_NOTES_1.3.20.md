# Usurper Reborn v1.3.20

## Changelist

### The dungeon

• Added party cover in ordinary rooms from floor 20, where a guard in armor at 70% health or more, or a fighter who defends, shields the party (#293)
• Adjusted dungeon protection to go by the armor the party wears; a guard below the floor's armor target takes more damage (#293)
• Adjusted solo regular rooms to give monsters 130% health from floor 11 and 160% by floor 27, so solo fights on floors 11 to 30 last longer; XP, prices and loot are unchanged (#293)
• Adjusted the help for parties of two to four fighters to end at floor 30, and solo attack scaling to end by floor 44 (#293)
• Adjusted room rules to apply to quest targets, companion scenes, fights with strangers, failed bribes and the rescue encounter (#293)
• Adjusted group size to count active human allies, and eligible Barracks militia once (#293)
• Adjusted floor bosses from floor 70, so their packs get a tenth of the extra room pressure, the boss gets 50% more health, and extra actions start in round four (#293)
• Fixed cover and Empathic Link being settled after a companion's sacrifice instead of before (#293)

### Old Gods

• Adjusted later god fights so a tank in any party slot shields area damage, and ally Clerics can dispel enrage and temporary immunity (#293)
• Adjusted burn and poison in later god fights to count from 60% of max health (#293)
• Adjusted Veloura and Thorgrim's health, and Terravok's attack timing and blasts after enrage (#293)
• Adjusted Aurelion for a single hero; the Deep Temple stays a solo trial, Defend clears his Doom and auto-combat pauses for it (#293)
• Fixed Doom and corruption carrying over between attempts at a god (#293)

### BBS doors and servers

• Adjusted the % key on the character screen to open one console by one rule; in a BBS door the SysOp Console goes by the drop file's security level (#295)
• Added --admin for naming admin accounts in an --online process (#295)
• Fixed door console settings lasting only one session; online, the message of the day, the four multipliers, the idle timeout and online play are kept for every node (#295)
• Fixed the game server's admin console losing message of the day and multiplier changes on a restart (#295)
• Adjusted --idle-timeout on the command line to beat the saved value; the console shows the value in force (#295)
• Fixed --help for Synchronet and Mystic setups, and added --idle-timeout and --admin to it (#295)
• Fixed updatecheck.sh failing on a host without every service; it skips and names the missing ones (#295)
• Improved the BBS door setup guide to match the game (#294)
