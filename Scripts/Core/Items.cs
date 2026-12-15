using System.Linq;
using UsurperRemake.Utils;
using UsurperRemake.Systems;
using System;
using System.Collections.Generic;

/// <summary>
/// Item system based on Pascal ORec structure from INIT.PAS
/// Maintains perfect compatibility with original Usurper item system
/// </summary>
public class Item
{
    // From Pascal ORec structure
    public string Name { get; set; } = "";              // objects name
    public ObjType Type { get; set; }                   // type of object (head, body, weapon, etc.)
    public long Value { get; set; }                     // object value (cost/price)
    public int HP { get; set; }                         // can object increase/decrease hps
    public int Stamina { get; set; }                    // ..stamina
    public int Agility { get; set; }                    // ..agility  
    public int Charisma { get; set; }                   // ..charisma
    public int Dexterity { get; set; }                  // ..dexterity
    public int Wisdom { get; set; }                     // ..wisdom
    public int Mana { get; set; }                       // ..mana
    public int Armor { get; set; }                      // ..can object increase armor value
    public int Attack { get; set; }                     // ..can object increase attack value
    public int BlockChance { get; set; }                // An extension of the original Pascal source, for compatibility with Equipment
    public int ShieldBonus { get; set; }                // An extension of the original pascal source, for compatibility with Equipment
    public string Owned { get; set; } = "";             // owned by (character name)
    public bool OnlyOne { get; set; }                   // only one object of its kind?
    public Cures Cure { get; set; }                     // can the object heal?
    public bool Shop { get; set; }                      // is the object available in shoppe
    public bool Dungeon { get; set; }                   // can you find item in dungeons
    public bool Cursed { get; set; }                    // is the item cursed?
    public int MinLevel { get; set; }                   // min level to be found in dungeons
    public int MaxLevel { get; set; }                   // max level to be found in dungeons

    // issue #112: rarity must survive the equip <-> unequip round trip. Before this, the only
    // place rarity lived was Equipment.Rarity; unequipping produced an Item (no rarity), so
    // re-equipping reconstructed it as Common. That reset re-enabled the reforge rarity-upgrade
    // boost every cycle (reforge -> unequip -> re-equip -> reforge...), letting weapon power and
    // value compound into the billions. Carrying rarity here closes that loop.
    public EquipmentRarity Rarity { get; set; } = EquipmentRarity.Common;

    /// <summary>
    /// v1.1: the English template name this item was generated from ("Reinforced Helm"),
    /// stored at creation because the display Name is localized at generation time and
    /// cannot be parsed back. Empty for hand-authored and legacy items. Set membership
    /// for gear set bonuses keys on this, never on Name.
    /// </summary>
    public string Family { get; set; } = "";
    
    // Descriptions (from Pascal: array[1..5] of s70)
    public List<string> Description { get; set; }       // normal description
    public List<string> DetailedDescription { get; set; } // detailed description
    
    public int Strength { get; set; }                   // can object increase/decrease strength
    public int Defence { get; set; }                    // can object increase/decrease defence
    public int StrengthNeeded { get; set; }             // strength needed to wear object
    public bool RequiresGood { get; set; }              // character needs to be good to use
    public bool RequiresEvil { get; set; }              // character needs to be evil to use
    
    // Class restrictions (from Pascal: array[1..global_maxclasses] of boolean)
    public List<bool> ClassRestrictions { get; set; }   // which classes can use this item
    
    // Additional properties for enhanced functionality
    public int ItemID { get; set; }                     // Unique item identifier
    public DateTime CreatedDate { get; set; }           // When item was created
    public string Creator { get; set; } = "";           // Who created the item (for player-made items)
    public bool IsArtifact { get; set; } = false;       // Special unique artifacts
    
    // Magic properties
    public MagicEnhancement MagicProperties { get; set; } = new MagicEnhancement();
    public MagicItemType MagicType { get; set; } = MagicItemType.None;
    public bool IsIdentified { get; set; } = true; // Most items start identified
    public bool IsCursed { get; set; } = false;
    public bool OnlyForGood { get; set; } = false; // Good alignment required
    public bool OnlyForEvil { get; set; } = false; // Evil alignment required

    // Loot enchantment effects (v0.40.5) - tracks actual enchantment types from LootGenerator
    // Each entry is (SpecialEffect enum as int, value)
    public List<(int EffectType, int Value)> LootEffects { get; set; } = new();

    /// <summary>
    /// v1.1.7: the enchant markers of the Equipment this Item was converted from (`[E:n]` count and
    /// `[ES:kinds]`). They lived only in Equipment.Description, which no converter carried, so an
    /// item in the backpack (or any unequipped item) forgot how often it had been enchanted: the
    /// five-enchant limit and the one-of-each-kind rule reset on every conversion.
    /// </summary>
    public string EnchantMarkers { get; set; } = "";

    /// <summary>v1.2.5: the pre-enchant form of the Equipment this Item was converted from (Equipment.EnchantBase).</summary>
    public string EnchantBase { get; set; } = "";
    
    /// <summary>
    /// Constructor for creating items
    /// </summary>
    public Item()
    {
        Description = new List<string>(new string[5]);
        DetailedDescription = new List<string>(new string[5]);
        ClassRestrictions = new List<bool>(new bool[GameConfig.MaxClasses]);
        CreatedDate = DateTime.Now;
    }
    
    /// <summary>
    /// Ensure MinLevel reflects the weapon/armor power tier — mirrors
    /// Equipment.EnforceMinLevelFromPower so loot drops show the real
    /// requirement at display time instead of a clamped-down value that
    /// gets bumped up later at equip time (v0.57.9 Lumina report: staff
    /// showed "Requires Level 80" on drop but rejected at 100 on equip).
    /// </summary>
    /// <summary>
    /// v1.1.7: bound every numeric stat to the corruption limits in GameConfig. Signed, so a cursed
    /// item keeps its penalties. Duplicate loot effects of one kind are merged before bounding, so a
    /// list of many small entries cannot sum past the limit. Idempotent; returns true when anything
    /// changed, with a description for the audit log.
    /// </summary>
    public bool ClampStats() => ClampStats(out _);

    public bool ClampStats(out string changes) => ClampStats(true, out changes);

    /// <summary>v1.1.7: the same bounds, reporting only. Nothing on this item or anything it shares is changed.</summary>
    public bool ExceedsBounds(out string over) => ClampStats(false, out over);

    private bool ClampStats(bool apply, out string changes)
    {
        var log = new List<string>();
        int P(string n, int v, int max) { int c = Math.Clamp(v, -max, max); if (c != v) log.Add($"{n} {v:N0}->{c:N0}"); return apply ? c : v; }
        Attack = P("attack", Attack, GameConfig.MaxItemPower);
        Armor = P("armor", Armor, GameConfig.MaxItemPower);
        ShieldBonus = P("shield", ShieldBonus, GameConfig.MaxItemPower);
        BlockChance = P("block", BlockChance, GameConfig.MaxItemPercent);
        Strength = P("str", Strength, GameConfig.MaxItemStatBonus);
        Defence = P("def", Defence, GameConfig.MaxItemStatBonus);
        Dexterity = P("dex", Dexterity, GameConfig.MaxItemStatBonus);
        Wisdom = P("wis", Wisdom, GameConfig.MaxItemStatBonus);
        Charisma = P("cha", Charisma, GameConfig.MaxItemStatBonus);
        Agility = P("agi", Agility, GameConfig.MaxItemStatBonus);
        Stamina = P("sta", Stamina, GameConfig.MaxItemStatBonus);
        HP = P("hp", HP, GameConfig.MaxItemVitalBonus);
        Mana = P("mana", Mana, GameConfig.MaxItemVitalBonus);
        if (MagicProperties != null)
        {
            // MagicProperties is shared by a memberwise clone, so a reporting pass must not touch it
            MagicProperties.Mana = P("magic.mana", MagicProperties.Mana, GameConfig.MaxItemVitalBonus);
            MagicProperties.Wisdom = P("magic.wis", MagicProperties.Wisdom, GameConfig.MaxItemStatBonus);
            MagicProperties.Dexterity = P("magic.dex", MagicProperties.Dexterity, GameConfig.MaxItemStatBonus);
            MagicProperties.MagicResistance = P("magic.resist", MagicProperties.MagicResistance, GameConfig.MaxItemPercent);
        }
        long value = Math.Clamp(Value, 0, GameConfig.MaxItemValue);
        if (value != Value) { log.Add($"value {Value:N0}->{value:N0}"); if (apply) Value = value; }

        if (LootEffects != null && LootEffects.Count > 0)
        {
            var merged = new List<(int EffectType, int Value)>();
            foreach (var group in LootEffects.GroupBy(e => e.EffectType))
            {
                long sum = group.Sum(e => (long)e.Value);
                int max = ItemLimits.LootEffectLimit(group.Key);
                int bounded = (int)Math.Clamp(sum, -max, max);
                if (group.Count() > 1 || bounded != sum) { if (bounded != sum) log.Add($"effect{group.Key} {sum:N0}->{bounded:N0}"); }
                merged.Add((group.Key, bounded));
            }
            if (apply && (merged.Count != LootEffects.Count || log.Any(l => l.StartsWith("effect"))))
                LootEffects = merged;
        }
        changes = string.Join(", ", log);
        return log.Count > 0;
    }

    public void EnforceMinLevelFromPower()
    {
        int power = Math.Max(Attack, Armor);
        if (power <= 15) return; // Starter gear has no restriction
        int powerFloor = Math.Min(100, Math.Max(1, power / 10));
        if (MinLevel < powerFloor)
            MinLevel = powerFloor;
    }

    /// <summary>
    /// Check if a character can use this item
    /// </summary>
    public bool CanUse(Character character)
    {
        // Check strength requirement
        if (character.Strength < StrengthNeeded)
            return false;
            
        // Check alignment requirements
        if (RequiresGood && character.Chivalry <= 0)
            return false;
            
        if (RequiresEvil && character.Darkness <= 0)
            return false;
            
        // Check class restrictions (all-false = unrestricted, i.e. no class limits set)
        var classIndex = (int)character.Class;
        if (ClassRestrictions.Any(r => r) && classIndex < ClassRestrictions.Count && !ClassRestrictions[classIndex])
            return false;
            
        // Check level requirements (for dungeon items)
        if (MinLevel > 0 && character.Level < MinLevel)
            return false;
            
        return true;
    }
    
    /// <summary>
    /// Apply item effects to character when equipped
    /// </summary>
    public void ApplyEffects(Character character)
    {
        // Track if character was at full HP/Mana before applying bonuses
        bool wasAtFullHP = character.HP >= character.MaxHP;
        bool wasAtFullMana = character.Mana >= character.MaxMana;

        character.MaxHP += HP;
        character.MaxMana += Mana;

        // Only increase current HP/Mana if they were at full, or just cap to new max
        if (wasAtFullHP && HP > 0)
            character.HP = character.MaxHP;
        else
            character.HP = Math.Min(character.HP, character.MaxHP);

        if (wasAtFullMana && Mana > 0)
            character.Mana = character.MaxMana;
        else
            character.Mana = Math.Min(character.Mana, character.MaxMana);

        character.Stamina += Stamina;
        character.Agility += Agility;
        character.Charisma += Charisma;
        character.Dexterity += Dexterity;
        character.Wisdom += Wisdom;
        character.Strength += Strength;
        character.Defence += Defence;
        character.ArmPow += Armor;
        character.WeapPow += Attack;
    }
    
    /// <summary>
    /// Remove item effects from character when unequipped
    /// </summary>
    public void RemoveEffects(Character character)
    {
        // Floor at 1/0 like the modern Equipment path -- an unclamped subtract can
        // drive the pools negative when effects were never applied symmetrically.
        character.MaxHP = Math.Max(1, character.MaxHP - HP);
        character.HP = Math.Min(character.HP, character.MaxHP);
        character.Stamina -= Stamina;
        character.Agility -= Agility;
        character.Charisma -= Charisma;
        character.Dexterity -= Dexterity;
        character.Wisdom -= Wisdom;
        character.MaxMana = Math.Max(0, character.MaxMana - Mana);
        character.Mana = Math.Min(character.Mana, character.MaxMana);
        character.Strength -= Strength;
        character.Defence -= Defence;
        character.ArmPow -= Armor;
        character.WeapPow -= Attack;
    }
    
    /// <summary>
    /// Get item's display name with condition
    /// </summary>
    public string GetDisplayName()
    {
        // v1.2.5: the name in the reader's language (ItemNames); Name itself stays as stored.
        var name = ItemNames.Display(Name);
        
        if (Cursed)
            name += $" ({Loc.Get("item.rarity.cursed")})";
            
        // 1.3.10 (P14): no condition label; item durability is gone (nothing ever wore an item down)

        if (IsArtifact)
            name += " *";
            
        return name;
    }
    
    /// <summary>
    /// Get full item description for examination
    /// </summary>
    public string GetFullDescription()
    {
        var desc = string.Join("\n", Description.Where(d => !string.IsNullOrEmpty(d)).Select(d => LootGenerator.DescriptionLine(d)));   // v1.2.5
        
        if (!string.IsNullOrEmpty(desc))
        {
            desc += "\n\n";
        }
        
        // Add stat information
        var stats = new List<string>();
        
        if (Attack != 0) stats.Add($"{Loc.Get("ui.stat_attack")}: {Attack:+#;-#;0}");
        if (Armor != 0) stats.Add($"{Loc.Get("ui.stat_ac")}: {Armor:+#;-#;0}");
        if (Strength != 0) stats.Add($"{Loc.Get("ui.stat_strength")}: {Strength:+#;-#;0}");
        if (Defence != 0) stats.Add($"{Loc.Get("ui.stat_defense")}: {Defence:+#;-#;0}");
        if (HP != 0) stats.Add($"{Loc.Get("ui.stat_hp")}: {HP:+#;-#;0}");
        if (Mana != 0) stats.Add($"{Loc.Get("ui.stat_mana")}: {Mana:+#;-#;0}");
        if (Stamina != 0) stats.Add($"{Loc.Get("ui.stat_stamina")}: {Stamina:+#;-#;0}");
        if (Agility != 0) stats.Add($"{Loc.Get("ui.stat_agility")}: {Agility:+#;-#;0}");
        if (Dexterity != 0) stats.Add($"{Loc.Get("ui.stat_dexterity")}: {Dexterity:+#;-#;0}");
        if (Charisma != 0) stats.Add($"{Loc.Get("ui.stat_charisma")}: {Charisma:+#;-#;0}");
        if (Wisdom != 0) stats.Add($"{Loc.Get("ui.stat_wisdom")}: {Wisdom:+#;-#;0}");

        // v0.62.1 stat-order consistency.
        stats.Sort(System.StringComparer.Ordinal);
        if (stats.Count > 0)
        {
            desc += string.Join(", ", stats) + "\n";
        }
        
        // Add requirements
        var requirements = new List<string>();
        if (StrengthNeeded > 0) requirements.Add($"{Loc.Get("ui.stat_str")}: {StrengthNeeded}");
        if (RequiresGood) requirements.Add(Loc.Get("ui.requires_good"));
        if (RequiresEvil) requirements.Add(Loc.Get("ui.requires_evil"));

        if (requirements.Count > 0)
        {
            desc += Loc.Get("ui.requires_label") + " " + string.Join(", ", requirements) + "\n";
        }
        
        // Add special properties
        if (OnlyOne) desc += "Unique item\n";
        if (Cursed) desc += "This item is cursed!\n";
        if (Cure != Cures.Nothing) desc += $"Cures: {Cure}\n";
        
        return desc.Trim();
    }

    // Compatibility aliases expected by newer location/shop code
    /// <summary>
    /// Newer modules use <c>IsShopItem</c>; map it to the legacy <c>Shop</c> flag.
    /// </summary>
    public bool IsShopItem
    {
        get => Shop;
        set => Shop = value;
    }

    /// <summary>
    /// Some shop calculations refer to <c>StrengthRequired</c> – this is equivalent to the
    /// original <c>StrengthNeeded</c> field (kept for Pascal compatibility).
    /// Using <see langword="long"/> keeps the same signature as the simplified <c>Item</c> shim.
    /// </summary>
    public long StrengthRequired
    {
        get => StrengthNeeded;
        set => StrengthNeeded = (int)value;
    }

    /// <summary>
    /// Quick shallow-copy helper used by shop/quest code to duplicate items.
    /// </summary>
    public Item Clone() => (Item) MemberwiseClone();
}

/// <summary>
/// Classic weapon from Pascal WeapRec structure
/// </summary>
public class ClassicWeapon
{
    public string Name { get; set; } = "";              // name of weapon
    public long Value { get; set; }                     // value
    public long Power { get; set; }                     // power
    
    public ClassicWeapon(string name, long value, long power)
    {
        Name = name;
        Value = value;
        Power = power;
    }
}

/// <summary>
/// Classic armor from Pascal ArmRec structure  
/// </summary>
public class ClassicArmor
{
    public string Name { get; set; } = "";              // name of armor
    public long Value { get; set; }                     // value
    public long Power { get; set; }                     // power
    
    public ClassicArmor(string name, long value, long power)
    {
        Name = name;
        Value = value; 
        Power = power;
    }
}

/// <summary>
/// Item manager for handling all game items
/// </summary>
public static class ItemManager
{
    private static Dictionary<int, Item> gameItems = new Dictionary<int, Item>();
    // 1.3.14: the classic weapon and armour tables are shared by every session; they are built once, by the
    // static constructor below, and only read after.
    private static readonly Dictionary<int, ClassicWeapon> classicWeapons;
    private static readonly Dictionary<int, ClassicArmor> classicArmor;

    // From Pascal INIT.PAS: weapon[x].name, value, pow. The names are stored on items picked up from
    // a monster (CombatEngine) and stay English; ItemNames shows them in the reader's language.
    private static readonly (string name, long value, long power)[] ClassicWeaponTable =
    {
        ("Fists", 0, 1),
        ("Stick", 10, 2),
        ("Dagger", 25, 3),
        ("Club", 50, 4),
        ("Short Sword", 100, 5),
        ("Mace", 200, 6),
        ("Long Sword", 400, 7),
        ("Broad Sword", 800, 8),
        ("Battle Axe", 1500, 9),
        ("Two-Handed Sword", 3000, 10),
        ("War Hammer", 5000, 11),
        ("Halberd", 8000, 12),
        ("Bastard Sword", 12000, 13),
        ("Great Sword", 18000, 14),
        ("Executioner's Axe", 25000, 15),
        // ... continue for all 35 weapons from Pascal
    };

    // Expanded armor list from basic to legendary (50 total); names stored and shown as above.
    private static readonly (string name, long value, long power)[] ClassicArmorTable =
    {
        // Basic armors (AC 0-5)
        ("Skin", 0, 0),
        ("Cloth Rags", 25, 1),
        ("Padded Cloth", 50, 2),
        ("Leather Tunic", 100, 3),
        ("Hardened Leather", 200, 4),
        ("Studded Leather", 400, 5),

        // Light mail (AC 6-10)
        ("Ring Mail", 750, 6),
        ("Scale Mail", 1200, 7),
        ("Chain Shirt", 2000, 8),
        ("Chain Mail", 3200, 9),
        ("Reinforced Chain", 5000, 10),

        // Medium armor (AC 11-15)
        ("Splint Mail", 7500, 11),
        ("Banded Mail", 11000, 12),
        ("Bronze Plate", 16000, 13),
        ("Steel Plate", 22000, 14),
        ("Plate Mail", 30000, 15),

        // Heavy armor (AC 16-20)
        ("Field Plate", 40000, 16),
        ("Full Plate", 52000, 17),
        ("Master Plate", 66000, 18),
        ("Knight's Plate", 82000, 19),
        ("Royal Plate", 100000, 20),

        // Enchanted armor (AC 21-25)
        ("Plate of Valor", 125000, 21),
        ("Blessed Plate", 155000, 22),
        ("Plate of Honor", 190000, 23),
        ("Sacred Plate", 230000, 24),
        ("Holy Plate", 275000, 25),

        // Dark armors (AC 26-30)
        ("Shadow Plate", 330000, 26),
        ("Demon Plate", 390000, 27),
        ("Cursed Plate", 460000, 28),
        ("Infernal Plate", 540000, 29),
        ("Abyssal Armor", 630000, 30),

        // Dragon armors (AC 31-35)
        ("Dragon Scale", 730000, 31),
        ("Wyrm Scale", 840000, 32),
        ("Ancient Dragon Hide", 960000, 33),
        ("Great Wyrm Armor", 1100000, 34),
        ("Elder Dragon Plate", 1250000, 35),

        // Celestial armors (AC 36-40)
        ("Celestial Armor", 1420000, 36),
        ("Heavenly Plate", 1600000, 37),
        ("Angelic Armor", 1800000, 38),
        ("Seraphim Plate", 2050000, 39),
        ("Divine Protection", 2300000, 40),

        // Legendary armors (AC 41-45)
        ("Titan Armor", 2600000, 41),
        ("Godforged Plate", 2950000, 42),
        ("Eternal Guardian", 3350000, 43),
        ("Mythril Armor", 3800000, 44),
        ("Adamantine Plate", 4300000, 45),

        // Ultimate armors (AC 46-50)
        ("Supreme Protection", 4900000, 46),
        ("Armor of the Ancients", 5600000, 47),
        ("Immortal's Shell", 6400000, 48),
        ("Armor of Eternity", 7300000, 49),
        ("Ultimate Defense", 8500000, 50)
    };

    /// <summary>v1.2.5: the classic weapon and armour names, for ItemNames.</summary>
    internal static IEnumerable<string> ClassicTemplateNames =>
        ClassicWeaponTable.Select(w => w.name).Concat(ClassicArmorTable.Select(a => a.name));
    
    /// <summary>
    /// 1.3.14: runs after every static field initializer above (they run in text order, then this body), so the
    /// two tables are read here only once they exist.
    /// </summary>
    static ItemManager()
    {
        classicWeapons = BuildClassicWeapons();
        classicArmor = BuildClassicArmor();
    }

    /// <summary>
    /// From the Pascal Init_Items procedure. 1.3.14: the tables are built once by the static constructor and this
    /// writes nothing. Kept so GameEngine.InitializeGame and the tests still have their one call.
    /// </summary>
    public static void InitializeItems()
    {
        // v1.2.5: the four supreme being items (IDs 1001 to 1004) were removed: nothing read them
    }

    /// <summary>
    /// The classic weapons from the Pascal weapon array, keyed from 0 (0 is Fists).
    /// </summary>
    private static Dictionary<int, ClassicWeapon> BuildClassicWeapons()
    {
        // From Pascal INIT.PAS weapon initialization
        // weapon[x].name := 'Weapon Name'; weapon[x].value := cost; weapon[x].pow := damage;
        var table = new Dictionary<int, ClassicWeapon>(ClassicWeaponTable.Length);
        for (int i = 0; i < ClassicWeaponTable.Length; i++)
        {
            table[i] = new ClassicWeapon(ClassicWeaponTable[i].name, ClassicWeaponTable[i].value, ClassicWeaponTable[i].power);
        }
        return table;
    }

    /// <summary>
    /// The classic armour from the Pascal armor array, extended to 50, keyed from 1.
    /// </summary>
    private static Dictionary<int, ClassicArmor> BuildClassicArmor()
    {
        var table = new Dictionary<int, ClassicArmor>(ClassicArmorTable.Length);
        for (int i = 0; i < ClassicArmorTable.Length; i++)
        {
            table[i + 1] = new ClassicArmor(ClassicArmorTable[i].name, ClassicArmorTable[i].value, ClassicArmorTable[i].power);
        }
        return table;
    }

    /// <summary>
    /// Get item by ID
    /// </summary>
    public static Item? GetItem(int itemId)
    {
        return gameItems.ContainsKey(itemId) ? gameItems[itemId] : null;
    }
    
    /// <summary>
    /// Get classic weapon by index (Pascal compatible)
    /// </summary>
    public static ClassicWeapon? GetClassicWeapon(int index)
    {
        return classicWeapons.ContainsKey(index) ? classicWeapons[index] : null;
    }
    
    /// <summary>
    /// Get classic armor by index (Pascal compatible)
    /// </summary>
    public static ClassicArmor? GetClassicArmor(int index)
    {
        return classicArmor.ContainsKey(index) ? classicArmor[index] : null;
    }
    
    /// <summary>
    /// Get all items of a specific type
    /// </summary>
    public static List<Item> GetItemsByType(ObjType type)
    {
        return gameItems.Values.Where(item => item.Type == type).ToList();
    }
    
    /// <summary>
    /// Create a new item (for dynamic item creation)
    /// </summary>
    public static Item CreateItem(string name, ObjType type, long value)
    {
        var item = new Item
        {
            ItemID = gameItems.Count + 10000, // Avoid conflicts with static items
            Name = name,
            Type = type,
            Value = value,
            CreatedDate = DateTime.Now
        };
        
        gameItems[item.ItemID] = item;
        return item;
    }
    
    // Shop-related methods for weapon and armor shops
    
    /// <summary>
    /// Get weapon by ID (for weapon shop)
    /// </summary>
    public static ClassicWeapon? GetWeapon(int weaponId)
    {
        return classicWeapons.ContainsKey(weaponId) ? classicWeapons[weaponId] : null;
    }
    
    /// <summary>
    /// Get armor by ID (for armor shop)  
    /// </summary>
    public static ClassicArmor? GetArmor(int armorId)
    {
        return classicArmor.ContainsKey(armorId) ? classicArmor[armorId] : null;
    }
    
    /// <summary>
    /// Get all weapons available in shops
    /// </summary>
    public static List<ClassicWeapon> GetShopWeapons()
    {
        return classicWeapons.Values.OrderBy(w => w.Value).ToList();
    }
    
    /// <summary>
    /// Get all armors available in shops
    /// </summary>
    public static List<ClassicArmor> GetShopArmors()
    {
        return classicArmor.Values.OrderBy(a => a.Value).ToList();
    }
    
    /// <summary>
    /// Get armors by equipment type (simplified for classic mode)
    /// </summary>
    public static List<ClassicArmor> GetArmorsByType(ObjType armorType)
    {
        // In classic mode, all armors are body armor
        return GetShopArmors();
    }
    
    /// <summary>
    /// Get best affordable weapon for player
    /// </summary>
    public static ClassicWeapon? GetBestAffordableWeapon(long maxGold, Character player)
    {
        return classicWeapons.Values
            .Where(w => w.Value <= maxGold)
            .OrderByDescending(w => w.Power)
            .ThenByDescending(w => w.Value)
            .FirstOrDefault();
    }
    
    /// <summary>
    /// Get best affordable armor for specific slot
    /// </summary>
    public static ClassicArmor? GetBestAffordableArmor(ObjType armorType, long maxGold, Character player)
    {
        return classicArmor.Values
            .Where(a => a.Value <= maxGold)
            .OrderByDescending(a => a.Power)
            .ThenByDescending(a => a.Value)
            .FirstOrDefault();
    }
}

/// <summary>
/// Magic item types for shop categorization
/// </summary>
public enum MagicItemType
{
    None = 0,
    Neck = 10,      // Amulets, necklaces
    Fingers = 5,    // Rings  
    Waist = 9       // Belts, girdles
}

/// <summary>
/// Disease cure types for magic items
/// </summary>
public enum CureType
{
    None = 0,
    All,        // Cures all diseases
    Blindness,  // Cures blindness
    Plague,     // Cures plague
    Smallpox,   // Cures smallpox
    Measles,    // Cures measles
    Leprosy     // Cures leprosy
}

/// <summary>
/// Magic enhancement properties for items
/// </summary>
public class MagicEnhancement
{
    public int Mana { get; set; }           // Mana bonus/penalty
    public int Wisdom { get; set; }         // Wisdom bonus/penalty
    public int Dexterity { get; set; }      // Dexterity bonus/penalty
    public int MagicResistance { get; set; } // Resistance to spells
    public CureType DiseaseImmunity { get; set; } // Disease protection
    public bool AntiMagic { get; set; }     // Blocks all magic
    public bool SpellReflection { get; set; } // Reflects spells back

    public MagicEnhancement()
    {
        DiseaseImmunity = CureType.None;
    }
}

/// <summary>
/// Modern equipment item with slot types, weapon handedness, and full stat bonuses
/// Used by the new equipment system for armor pieces, weapons, and accessories
/// </summary>
public class Equipment
{
    // Identity
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    // Classification
    public EquipmentSlot Slot { get; set; } = EquipmentSlot.None;
    // Old pack conversions could store a one-handed Short Bow. A bow always needs both hands,
    // including when it comes from a saved dynamic item or an already equipped player's slot.
    private WeaponHandedness handedness;
    public WeaponHandedness Handedness
    {
        get => WeaponType == WeaponType.Bow ? WeaponHandedness.TwoHanded : handedness;
        set => handedness = value;
    }
    public WeaponType WeaponType { get; set; } = WeaponType.None;
    public ArmorType ArmorType { get; set; } = ArmorType.None;
    public ArmorWeightClass WeightClass { get; set; } = ArmorWeightClass.None;
    public EquipmentRarity Rarity { get; set; } = EquipmentRarity.Common;
    /// <summary>v1.1: English template name this piece was generated from; see Item.Family.</summary>
    public string Family { get; set; } = "";
    /// <summary>v1.2.5: the item as it was before its first Magic Shop enchant (EnchantBaseRecord as JSON),
    /// "" when it carries no record. Enchant removal restores it; see RecordEnchantBase.</summary>
    public string EnchantBase { get; set; } = "";

    // Economics
    public long Value { get; set; }         // Buy price
    public long SellValue => Value / 2;     // Sell price (50%)

    // Combat stats
    public int WeaponPower { get; set; }    // Damage bonus (for weapons)
    public int ArmorClass { get; set; }     // AC bonus (for armor)
    public int ShieldBonus { get; set; }    // Block AC bonus (for shields)
    public int BlockChance { get; set; }    // % chance to block (shields)

    // Primary stat bonuses
    public int StrengthBonus { get; set; }
    public int DexterityBonus { get; set; }
    public int ConstitutionBonus { get; set; }
    public int IntelligenceBonus { get; set; }
    public int WisdomBonus { get; set; }
    public int CharismaBonus { get; set; }

    // Secondary stat bonuses
    public int MaxHPBonus { get; set; }
    public int MaxManaBonus { get; set; }
    public int DefenceBonus { get; set; }   // Flat defence bonus
    public int StaminaBonus { get; set; }
    public int AgilityBonus { get; set; }

    // Special properties
    public int CriticalChanceBonus { get; set; }    // % bonus to crit
    public int CriticalDamageBonus { get; set; }    // % bonus to crit damage
    public int MagicResistance { get; set; }        // % magic damage reduction
    public int PoisonDamage { get; set; }           // Poison on hit
    public int LifeSteal { get; set; }              // % damage as healing

    // Restrictions
    public int MinLevel { get; set; } = 1;
    public int StrengthRequired { get; set; }
    public bool RequiresGood { get; set; }          // Good alignment only
    public bool RequiresEvil { get; set; }          // Evil alignment only
    public List<CharacterClass> ClassRestrictions { get; set; } = new();

    // Status
    public bool IsCursed { get; set; }
    public bool IsIdentified { get; set; } = true;
    public bool IsUnique { get; set; }              // Only one can exist

    // Elemental enchant flags (v0.30.9+)
    public bool HasFireEnchant { get; set; }
    public bool HasFrostEnchant { get; set; }
    public bool HasLightningEnchant { get; set; }  // Chance to stun
    public bool HasPoisonEnchant { get; set; }     // Poison DoT
    public bool HasHolyEnchant { get; set; }       // Bonus vs undead
    public bool HasShadowEnchant { get; set; }     // Bonus vs living

    // Proc-based enchantments (v0.40.5) - from loot effects
    public int ManaSteal { get; set; }             // % mana restore on hit
    public int ArmorPiercing { get; set; }         // % armor ignore
    public int Thorns { get; set; }                // % damage reflected to attacker
    public int HPRegen { get; set; }               // HP restored per combat round
    public int ManaRegen { get; set; }             // Mana restored per combat round

    // World boss exclusive loot effects (v0.54.0)
    public bool HasBossSlayer { get; set; }        // +10% damage vs bosses
    public bool HasTitanResolve { get; set; }      // +5% max HP, once however many items carry it

    /// <summary>
    /// Create a new equipment item
    /// </summary>
    public Equipment() { }

    /// <summary>
    /// Create equipment with basic properties
    /// </summary>
    public static Equipment Create(int id, string name, EquipmentSlot slot, long value)
    {
        return new Equipment
        {
            Id = id,
            Name = name,
            Slot = slot,
            Value = value
        };
    }

    /// <summary>
    /// Create a weapon
    /// </summary>
    public static Equipment CreateWeapon(int id, string name, WeaponHandedness handedness,
        WeaponType weaponType, int power, long value, EquipmentRarity rarity = EquipmentRarity.Common)
    {
        return new Equipment
        {
            Id = id,
            Name = name,
            Slot = handedness == WeaponHandedness.OffHandOnly ? EquipmentSlot.OffHand : EquipmentSlot.MainHand,
            Handedness = handedness,
            WeaponType = weaponType,
            WeaponPower = power,
            Value = value,
            Rarity = rarity,
            MinLevel = GetMinLevelForRarity(rarity)
        };
    }

    /// <summary>
    /// Create a shield
    /// </summary>
    public static Equipment CreateShield(int id, string name, int shieldBonus, int blockChance,
        long value, EquipmentRarity rarity = EquipmentRarity.Common)
    {
        return new Equipment
        {
            Id = id,
            Name = name,
            Slot = EquipmentSlot.OffHand,
            Handedness = WeaponHandedness.OffHandOnly,
            WeaponType = WeaponType.Shield,
            ShieldBonus = shieldBonus,
            BlockChance = blockChance,
            Value = value,
            Rarity = rarity,
            MinLevel = GetMinLevelForRarity(rarity)
        };
    }

    /// <summary>
    /// Create armor for a specific slot
    /// </summary>
    public static Equipment CreateArmor(int id, string name, EquipmentSlot slot,
        ArmorType armorType, int ac, long value, EquipmentRarity rarity = EquipmentRarity.Common)
    {
        return new Equipment
        {
            Id = id,
            Name = name,
            Slot = slot,
            ArmorType = armorType,
            ArmorClass = ac,
            Value = value,
            Rarity = rarity,
            MinLevel = GetMinLevelForRarity(rarity)
        };
    }

    /// <summary>
    /// Create an accessory (ring, amulet)
    /// </summary>
    public static Equipment CreateAccessory(int id, string name, EquipmentSlot slot,
        long value, EquipmentRarity rarity = EquipmentRarity.Common)
    {
        return new Equipment
        {
            Id = id,
            Name = name,
            Slot = slot,
            Value = value,
            Rarity = rarity,
            MinLevel = GetMinLevelForRarity(rarity)
        };
    }

    /// <summary>
    /// Get minimum level requirement based on equipment rarity.
    /// Epic items require level 45, Legendary items require level 65.
    /// </summary>
    private static int GetMinLevelForRarity(EquipmentRarity rarity)
    {
        return rarity switch
        {
            EquipmentRarity.Epic => 45,
            EquipmentRarity.Legendary => 65,
            _ => 1  // Common, Uncommon, Rare have no level requirement
        };
    }

    /// <summary>
    /// Calculate a minimum level requirement based on item power.
    /// Prevents low-level players from equipping absurdly powerful gear
    /// regardless of how they acquired it (auction house, trading, etc.)
    /// Formula: MinLevel = max(1, power / 10) where power = max(WeaponPower, ArmorClass)
    /// </summary>
    public static int CalculateMinLevelFromPower(Equipment equip)
    {
        int power = Math.Max(equip.WeaponPower, equip.ArmorClass);
        if (power <= 15) return 1; // Starter gear has no restriction
        return Math.Min(100, Math.Max(1, power / 10));
    }

    /// <summary>
    /// Ensure MinLevel is at least as high as the power-based floor.
    /// Call this after creating Equipment to prevent overpowered gear at low levels.
    /// </summary>
    /// <summary>v1.1.7: the Equipment twin of Item.ClampStats. Signed, idempotent, true when anything changed.</summary>
    public bool ClampStats() => ClampStats(out _);

    public bool ClampStats(out string changes) => ClampStats(true, out changes);

    /// <summary>v1.1.7: the same bounds, reporting only.</summary>
    public bool ExceedsBounds(out string over) => ClampStats(false, out over);

    private bool ClampStats(bool apply, out string changes)
    {
        var log = new List<string>();
        int P(string n, int v, int max) { int c = Math.Clamp(v, -max, max); if (c != v) log.Add($"{n} {v:N0}->{c:N0}"); return apply ? c : v; }
        WeaponPower = P("power", WeaponPower, GameConfig.MaxItemPower);
        ArmorClass = P("ac", ArmorClass, GameConfig.MaxItemPower);
        ShieldBonus = P("shield", ShieldBonus, GameConfig.MaxItemPower);
        BlockChance = P("block", BlockChance, GameConfig.MaxItemPercent);
        StrengthBonus = P("str", StrengthBonus, GameConfig.MaxItemStatBonus);
        DexterityBonus = P("dex", DexterityBonus, GameConfig.MaxItemStatBonus);
        ConstitutionBonus = P("con", ConstitutionBonus, GameConfig.MaxItemStatBonus);
        IntelligenceBonus = P("int", IntelligenceBonus, GameConfig.MaxItemStatBonus);
        WisdomBonus = P("wis", WisdomBonus, GameConfig.MaxItemStatBonus);
        CharismaBonus = P("cha", CharismaBonus, GameConfig.MaxItemStatBonus);
        DefenceBonus = P("def", DefenceBonus, GameConfig.MaxItemStatBonus);
        StaminaBonus = P("sta", StaminaBonus, GameConfig.MaxItemStatBonus);
        AgilityBonus = P("agi", AgilityBonus, GameConfig.MaxItemStatBonus);
        MaxHPBonus = P("hp", MaxHPBonus, GameConfig.MaxItemVitalBonus);
        MaxManaBonus = P("mana", MaxManaBonus, GameConfig.MaxItemVitalBonus);
        CriticalChanceBonus = P("crit", CriticalChanceBonus, GameConfig.MaxItemPercent);
        CriticalDamageBonus = P("critdmg", CriticalDamageBonus, GameConfig.MaxItemStatBonus);
        MagicResistance = P("resist", MagicResistance, GameConfig.MaxItemPercent);
        PoisonDamage = P("poison", PoisonDamage, GameConfig.MaxItemStatBonus);
        LifeSteal = P("lifesteal", LifeSteal, GameConfig.MaxItemPercent);
        ManaSteal = P("manasteal", ManaSteal, GameConfig.MaxItemPercent);
        ArmorPiercing = P("pierce", ArmorPiercing, GameConfig.MaxItemPercent);
        Thorns = P("thorns", Thorns, GameConfig.MaxItemPercent);
        HPRegen = P("hpregen", HPRegen, GameConfig.MaxItemStatBonus);
        ManaRegen = P("manaregen", ManaRegen, GameConfig.MaxItemStatBonus);
        long value = Math.Clamp(Value, 0, GameConfig.MaxItemValue);
        if (value != Value) { log.Add($"value {Value:N0}->{value:N0}"); if (apply) Value = value; }
        changes = string.Join(", ", log);
        return log.Count > 0;
    }

    public void EnforceMinLevelFromPower()
    {
        int powerMinLevel = CalculateMinLevelFromPower(this);
        MinLevel = Math.Max(MinLevel, powerMinLevel);
    }

    /// <summary>
    /// Apply equipment bonuses to a character
    /// </summary>
    public void ApplyToCharacter(Character character)
    {
        if (character == null) return;

        // Combat stats
        character.WeapPow += WeaponPower;
        character.ArmPow += ArmorClass + ShieldBonus;

        // Primary stats
        character.Strength += StrengthBonus;
        character.Dexterity += DexterityBonus;
        character.Constitution += ConstitutionBonus;
        character.Intelligence += IntelligenceBonus;
        character.Wisdom += WisdomBonus;
        character.Charisma += CharismaBonus;

        // Secondary stats
        character.MaxHP += MaxHPBonus;
        character.MaxMana += MaxManaBonus;
        character.Defence += DefenceBonus;
        character.Stamina += StaminaBonus;
        character.Agility += AgilityBonus;

        // Keep HP/Mana within bounds
        character.HP = Math.Min(character.HP, character.MaxHP);
        character.Mana = Math.Min(character.Mana, character.MaxMana);
    }

    /// <summary>
    /// Remove equipment bonuses from a character
    /// </summary>
    public void RemoveFromCharacter(Character character)
    {
        if (character == null) return;

        // Combat stats (guard against underflow)
        character.WeapPow = Math.Max(0, character.WeapPow - WeaponPower);
        character.ArmPow = Math.Max(0, character.ArmPow - ArmorClass - ShieldBonus);

        // Primary stats (guard against underflow - stats shouldn't go below 1)
        character.Strength = Math.Max(1, character.Strength - StrengthBonus);
        character.Dexterity = Math.Max(1, character.Dexterity - DexterityBonus);
        character.Constitution = Math.Max(1, character.Constitution - ConstitutionBonus);
        character.Intelligence = Math.Max(1, character.Intelligence - IntelligenceBonus);
        character.Wisdom = Math.Max(1, character.Wisdom - WisdomBonus);
        character.Charisma = Math.Max(1, character.Charisma - CharismaBonus);

        // Secondary stats (guard against underflow)
        character.MaxHP = Math.Max(1, character.MaxHP - MaxHPBonus);
        character.MaxMana = Math.Max(0, character.MaxMana - MaxManaBonus);
        character.Defence = Math.Max(0, character.Defence - DefenceBonus);
        character.Stamina = Math.Max(0, character.Stamina - StaminaBonus);
        character.Agility = Math.Max(0, character.Agility - AgilityBonus);

        // Keep HP/Mana within bounds
        character.HP = Math.Min(character.HP, character.MaxHP);
        character.Mana = Math.Min(character.Mana, character.MaxMana);
    }

    /// <summary>1.3.1: the main hand weapon types a Mystic Shaman may hold. The one list for the equip check,
    /// the loot rule (LootGenerator.CanClassUseLootItem) and the weapon shop marks.</summary>
    public static bool MysticShamanMainHandAllows(WeaponType type) =>
        type == WeaponType.Sword || type == WeaponType.Axe || type == WeaponType.Mace ||
        type == WeaponType.Hammer || type == WeaponType.Flail || type == WeaponType.Maul;

    /// <summary>1.3.1: true when this is a main hand weapon the Mystic Shaman's own rule refuses that class.</summary>
    public bool MysticShamanMainHandRefuses(CharacterClass characterClass) =>
        characterClass == CharacterClass.MysticShaman && Slot == EquipmentSlot.MainHand &&
        WeaponType != WeaponType.None && !MysticShamanMainHandAllows(WeaponType);

    /// <summary>
    /// Check if character meets requirements to equip this item
    /// </summary>
    public bool CanEquip(Character character, out string reason)
    {
        reason = "";

        if (character.Level < MinLevel)
        {
            reason = Loc.Get("ui.requires_level", MinLevel);
            return false;
        }

        if (character.Strength < StrengthRequired)
        {
            reason = Loc.Get("ui.requires_strength", StrengthRequired);
            return false;
        }

        // v0.57.0 — Balanced characters (both > 100, diff < 100) can equip both Good-aligned AND
        // Evil-aligned items. Plan intent: walking both paths earns you access to both sides' gear.
        bool isBalanced = UsurperRemake.Systems.AlignmentSystem.Instance.IsBalanced(character);
        if (RequiresGood && !isBalanced && character.Chivalry <= character.Darkness)
        {
            reason = Loc.Get("ui.requires_good");
            return false;
        }

        if (RequiresEvil && !isBalanced && character.Darkness <= character.Chivalry)
        {
            reason = Loc.Get("ui.requires_evil");
            return false;
        }

        // Prestige classes bypass all class and armor weight restrictions.
        // 1.3.1: the five prestige classes only (GameConfig.IsPrestigeClass). The Mystic Shaman is the last
        // class value and was counted as one, so its lists, its main hand rule and its weight limit never ran.
        bool isPrestige = GameConfig.IsPrestigeClass(character.Class);
        if (!isPrestige && ClassRestrictions.Count > 0 && !ClassRestrictions.Contains(character.Class))
        {
            reason = Loc.Get("ui.cannot_use_class", GameConfig.GetLocalizedClassName(character.Class));
            return false;
        }

        // Mystic Shaman weapon restrictions: swords, axes, maces, mauls only.
        // Bows, staves, greatswords, greataxes, polearms, daggers, rapiers, scimitars, instruments are forbidden.
        if (!isPrestige && MysticShamanMainHandRefuses(character.Class))
        {
            reason = Loc.Get("ui.cannot_use_class", GameConfig.GetLocalizedClassName(character.Class));
            return false;
        }

        // Companion weapon restrictions — each companion can only equip weapons matching their role
        if (character.IsCompanion && character.CompanionId != null &&
            Slot == EquipmentSlot.MainHand && WeaponType != WeaponType.None)
        {
            bool companionAllowed = character.CompanionId switch
            {
                UsurperRemake.Systems.CompanionId.Aldric => // Tank: swords, axes, maces, hammers, flails, mauls
                    WeaponType is WeaponType.Sword or WeaponType.Axe or WeaponType.Mace
                    or WeaponType.Hammer or WeaponType.Flail or WeaponType.Maul
                    or WeaponType.Greatsword or WeaponType.Greataxe,
                UsurperRemake.Systems.CompanionId.Mira => // Healer: maces, staves, hammers
                    WeaponType is WeaponType.Mace or WeaponType.Staff or WeaponType.Hammer
                    or WeaponType.Flail,
                UsurperRemake.Systems.CompanionId.Lyris => // Ranger: bows, swords, daggers
                    WeaponType is WeaponType.Bow or WeaponType.Sword or WeaponType.Dagger,
                UsurperRemake.Systems.CompanionId.Vex => // Assassin: daggers, swords, rapiers
                    WeaponType is WeaponType.Dagger or WeaponType.Sword or WeaponType.Rapier,
                UsurperRemake.Systems.CompanionId.Melodia => // Bard: instruments, rapiers, daggers
                    WeaponType is WeaponType.Instrument or WeaponType.Rapier or WeaponType.Dagger,
                _ => true
            };
            if (!companionAllowed)
            {
                reason = Loc.Get("ui.cannot_use_weapon_type", character.DisplayName);
                return false;
            }
        }

        // Armor weight class restrictions
        if (!isPrestige && WeightClass != ArmorWeightClass.None)
        {
            var maxWeight = GameConfig.GetMaxArmorWeight(character.Class);
            if ((int)WeightClass > (int)maxWeight)
            {
                reason = character.IsCompanion
                    ? Loc.Get("equip.companion_weight", character.DisplayName, Loc.Get($"equip.weight.{WeightClass.ToString().ToLowerInvariant()}"))
                    : Loc.Get("ui.cannot_wear_weight", WeightClass);
                return false;
            }
            if (WeightClass == ArmorWeightClass.Heavy && GameConfig.IsSmallRace(character.Race))
            {
                reason = Loc.Get("ui.race_too_small_heavy");
                return false;
            }
            // Heavy armor STR requirement (auto-calculated if not explicitly set)
            if (WeightClass == ArmorWeightClass.Heavy && StrengthRequired == 0)
            {
                int autoStrReq = 15 + MinLevel / 5;
                if (character.Strength < autoStrReq)
                {
                    reason = Loc.Get("ui.requires_str_heavy", autoStrReq);
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Get display string with stats
    /// </summary>
    public string GetDisplayString()
    {
        var stats = new List<string>();

        if (WeaponPower > 0) stats.Add($"{Loc.Get("ui.stat_pow")}: {WeaponPower}");
        if (ArmorClass > 0) stats.Add($"{Loc.Get("ui.stat_ac")}: {ArmorClass}");
        if (ShieldBonus > 0) stats.Add($"{Loc.Get("ui.stat_block")}: +{ShieldBonus}");

        if (StrengthBonus != 0) stats.Add($"{Loc.Get("ui.stat_str")}: {StrengthBonus:+#;-#;0}");
        if (DexterityBonus != 0) stats.Add($"{Loc.Get("ui.stat_dex")}: {DexterityBonus:+#;-#;0}");
        if (AgilityBonus != 0) stats.Add($"{Loc.Get("ui.stat_agi")}: {AgilityBonus:+#;-#;0}");
        if (ConstitutionBonus != 0) stats.Add($"{Loc.Get("ui.stat_con")}: {ConstitutionBonus:+#;-#;0}");
        if (IntelligenceBonus != 0) stats.Add($"{Loc.Get("ui.stat_int")}: {IntelligenceBonus:+#;-#;0}");
        if (WisdomBonus != 0) stats.Add($"{Loc.Get("ui.stat_wis")}: {WisdomBonus:+#;-#;0}");
        if (CharismaBonus != 0) stats.Add($"{Loc.Get("ui.stat_cha")}: {CharismaBonus:+#;-#;0}");
        if (MaxHPBonus != 0) stats.Add($"{Loc.Get("ui.stat_hp")}: {MaxHPBonus:+#;-#;0}");
        if (MaxManaBonus != 0) stats.Add($"{Loc.Get("ui.stat_mana")}: {MaxManaBonus:+#;-#;0}");
        if (DefenceBonus != 0) stats.Add($"{Loc.Get("ui.stat_def")}: {DefenceBonus:+#;-#;0}");
        if (StaminaBonus != 0) stats.Add($"{Loc.Get("ui.stat_sta")}: {StaminaBonus:+#;-#;0}");

        // v0.62.1 stat-order consistency.
        stats.Sort(System.StringComparer.Ordinal);
        return stats.Count > 0 ? string.Join(", ", stats) : Loc.Get("ui.no_bonuses");
    }

    /// <summary>
    /// Get color for rarity display
    /// </summary>
    public string GetRarityColor() => ColorFor(Rarity);

    /// <summary>
    /// v1.1: the one rarity colour table. LootGenerator, the inventory screen, /gear and
    /// the Black Market each had their own copy and two of them disagreed (Rare was blue
    /// and Artifact bright red in /gear).
    /// </summary>
    public static string ColorFor(EquipmentRarity rarity) => rarity switch
    {
        EquipmentRarity.Common => "white",
        EquipmentRarity.Uncommon => "green",
        EquipmentRarity.Rare => "cyan",
        EquipmentRarity.Epic => "magenta",
        EquipmentRarity.Legendary => "yellow",
        EquipmentRarity.Artifact => "bright_yellow",
        _ => "white"
    };

    /// <summary>
    /// Create a deep copy of this equipment item (for enchanting system)
    /// </summary>
    public Equipment Clone()
    {
        return new Equipment
        {
            // Identity (Id intentionally NOT copied - will be assigned by RegisterDynamic)
            Name = this.Name,
            Description = this.Description,
            // Classification
            Slot = this.Slot,
            Handedness = this.Handedness,
            WeaponType = this.WeaponType,
            ArmorType = this.ArmorType,
            WeightClass = this.WeightClass,
            Rarity = this.Rarity,
            Family = this.Family, // v1.1: an enchanted or reforged copy stays in its set
            EnchantBase = this.EnchantBase, // v1.2.5: an enchanted copy keeps its pre-enchant form
            // Economics
            Value = this.Value,
            // Combat stats
            WeaponPower = this.WeaponPower,
            ArmorClass = this.ArmorClass,
            ShieldBonus = this.ShieldBonus,
            BlockChance = this.BlockChance,
            // Primary stat bonuses
            StrengthBonus = this.StrengthBonus,
            DexterityBonus = this.DexterityBonus,
            ConstitutionBonus = this.ConstitutionBonus,
            IntelligenceBonus = this.IntelligenceBonus,
            WisdomBonus = this.WisdomBonus,
            CharismaBonus = this.CharismaBonus,
            // Secondary stat bonuses
            MaxHPBonus = this.MaxHPBonus,
            MaxManaBonus = this.MaxManaBonus,
            DefenceBonus = this.DefenceBonus,
            StaminaBonus = this.StaminaBonus,
            AgilityBonus = this.AgilityBonus,
            // Special properties
            CriticalChanceBonus = this.CriticalChanceBonus,
            CriticalDamageBonus = this.CriticalDamageBonus,
            MagicResistance = this.MagicResistance,
            PoisonDamage = this.PoisonDamage,
            LifeSteal = this.LifeSteal,
            // Restrictions
            MinLevel = this.MinLevel,
            StrengthRequired = this.StrengthRequired,
            RequiresGood = this.RequiresGood,
            RequiresEvil = this.RequiresEvil,
            ClassRestrictions = new List<CharacterClass>(this.ClassRestrictions),
            // Status
            IsCursed = this.IsCursed,
            IsIdentified = this.IsIdentified,
            IsUnique = false, // Enchanted copies are never unique
            // Elemental enchant flags (v0.30.9+). Bug fix v0.60.0: previously
            // missing from Clone(). When the Magic Shop enchanted a looted
            // weapon (which uses Clone() internally), the elemental flags
            // silently dropped. Player report (Lumina, Lv.39 Wavecaller):
            // Piercing Bardiche with Fire + Frost + ArmorPen 48% lost all
            // three after adding Lifedrinker. Cloning now preserves them.
            HasFireEnchant = this.HasFireEnchant,
            HasFrostEnchant = this.HasFrostEnchant,
            HasLightningEnchant = this.HasLightningEnchant,
            HasPoisonEnchant = this.HasPoisonEnchant,
            HasHolyEnchant = this.HasHolyEnchant,
            HasShadowEnchant = this.HasShadowEnchant,
            // Proc-based enchantments (v0.40.5), also missing from Clone()
            // before v0.60.0. Same bug class as the elemental flags.
            ManaSteal = this.ManaSteal,
            ArmorPiercing = this.ArmorPiercing,
            Thorns = this.Thorns,
            HPRegen = this.HPRegen,
            ManaRegen = this.ManaRegen,
            // World boss exclusive loot effects (v0.54.0)
            HasBossSlayer = this.HasBossSlayer,
            HasTitanResolve = this.HasTitanResolve,
        };
    }

    /// <summary>
    /// Get the number of enchantments applied to this item.
    /// Tracked via [E:N] marker in the Description field.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex EnchantMarkerRegex = new(@"\[E:\d+\]|\[ES:[a-z,]+\]");

    private static readonly System.Text.RegularExpressions.Regex EffectLineRegex = new(@"\s*\[EL:([^\]]*)\]");

    /// <summary>1.3.7: the effect line a loot item shows ("Fire Damage +5, Life Steal +3", stored in English), carried in
    /// Description as an [EL:...] marker so it needs no new save field. Empty when none.</summary>
    public string GetEffectLine()
    {
        if (string.IsNullOrEmpty(Description)) return "";
        var m = EffectLineRegex.Match(Description);
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>1.3.7: set (or with an empty line, clear) the carried effect line; every other part of Description stays.</summary>
    public void SetEffectLine(string? line)
    {
        string clean = EffectLineRegex.Replace(Description ?? "", "").Trim();
        if (string.IsNullOrEmpty(line) || line.Contains(']')) { Description = clean; return; }
        Description = (clean + " [EL:" + line + "]").Trim();
    }

    /// <summary>v1.1.7: just the enchant markers of this equipment, for carrying through an Item.</summary>
    public string ExtractEnchantMarkers() =>
        string.IsNullOrEmpty(Description) ? "" : string.Join(" ", EnchantMarkerRegex.Matches(Description).Select(m => m.Value));

    /// <summary>v1.1.7: restore carried markers onto a rebuilt equipment (no duplicates if already present).</summary>
    public void RestoreEnchantMarkers(string markers)
    {
        if (string.IsNullOrEmpty(markers)) return;
        string clean = EnchantMarkerRegex.Replace(Description ?? "", "").Trim();
        Description = (clean + " " + string.Join(" ", EnchantMarkerRegex.Matches(markers).Select(m => m.Value))).Trim();
    }

    /// <summary>
    /// v1.1.7: drop both enchant markers, the count and the kinds. Paid removal strips an item back
    /// to nothing, so the kinds must go with the count: while the markers were lost on every
    /// conversion this did not show, but they persist now, and a stale kind list would bar a player
    /// from ever re-applying a kind they had paid to remove.
    /// </summary>
    public void ClearEnchantMarkers()
    {
        if (string.IsNullOrEmpty(Description)) return;
        Description = EnchantMarkerRegex.Replace(Description, "").Replace("  ", " ").Trim();
    }

    /// <summary>v1.1.7: keep at most this many kinds, so a lost enchant frees its kind again.</summary>
    public void TrimEnchantedKindsTo(int count)
    {
        var kinds = GetEnchantedKinds();
        if (kinds.Count <= Math.Max(0, count)) return;
        var kept = kinds.Take(Math.Max(0, count)).ToList();
        string marker = kept.Count > 0 ? $"[ES:{string.Join(",", kept)}]" : "";
        Description = System.Text.RegularExpressions.Regex.Replace(Description ?? "", @"\s*\[ES:[a-z,]+\]", marker.Length > 0 ? " " + marker : "").Trim();
    }

    public int GetEnchantmentCount()
    {
        if (string.IsNullOrEmpty(Description)) return 0;
        var match = System.Text.RegularExpressions.Regex.Match(Description, @"\[E:(\d+)\]");
        return match.Success ? int.Parse(match.Groups[1].Value) : 0;
    }

    /// <summary>
    /// Increment the enchantment counter in the Description field.
    /// </summary>
    public void IncrementEnchantmentCount()
    {
        int current = GetEnchantmentCount();
        string marker = $"[E:{current + 1}]";
        if (current > 0)
            Description = System.Text.RegularExpressions.Regex.Replace(Description, @"\[E:\d+\]", marker);
        else
            Description = string.IsNullOrEmpty(Description) ? marker : Description + " " + marker;
    }

    /// <summary>
    /// Per-stat / per-named-enchant uniqueness tracker. Stored as a sibling marker
    /// `[ES:code1,code2,...]` in Description alongside the existing `[E:N]` count.
    /// Used by the Magic Shop to refuse a second enchant of the same kind on the
    /// same piece -- without this, a player could stack +6 Dex twice or 5x Divine
    /// Blessing on one item. Codes are short lowercase shorthand:
    ///   Stat enchants: pow, str, dex, def, wis, arm, con, int, cha, agi, sta
    ///   Named enchants: bless, ocean, ward, pred, life, fire, frost
    ///   God counters (1.3.5, weapon only, one per weapon): sunbane, stonebane, godbane
    /// </summary>
    public List<string> GetEnchantedKinds()
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(Description)) return list;
        var m = System.Text.RegularExpressions.Regex.Match(Description, @"\[ES:([a-z,]+)\]");
        if (!m.Success) return list;
        foreach (var code in m.Groups[1].Value.Split(','))
        {
            var trimmed = code.Trim();
            if (!string.IsNullOrEmpty(trimmed)) list.Add(trimmed);
        }
        return list;
    }

    /// <summary>
    /// Append an enchant-kind code to the `[ES:...]` marker. Creates the marker
    /// if it doesn't yet exist. No-op if the code is already present.
    /// </summary>
    public void AddEnchantedKind(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return;
        code = code.Trim().ToLowerInvariant();
        var existing = GetEnchantedKinds();
        if (existing.Contains(code)) return;
        existing.Add(code);
        string newMarker = $"[ES:{string.Join(",", existing)}]";
        if (string.IsNullOrEmpty(Description))
        {
            Description = newMarker;
        }
        else if (System.Text.RegularExpressions.Regex.IsMatch(Description, @"\[ES:[a-z,]+\]"))
        {
            Description = System.Text.RegularExpressions.Regex.Replace(
                Description, @"\[ES:[a-z,]+\]", newMarker);
        }
        else
        {
            Description = Description + " " + newMarker;
        }
    }

    /// <summary>v1.2.5: what a Magic Shop enchant can change on an item: the name, the value, the stats the enchant
    /// tiers raise, and the fire and frost flags. Stored as JSON in Equipment.EnchantBase.</summary>
    public sealed class EnchantBaseRecord
    {
        public string Name { get; set; } = "";
        public long Value { get; set; }
        public int WeaponPower { get; set; }
        public int ArmorClass { get; set; }
        public int StrengthBonus { get; set; }
        public int DexterityBonus { get; set; }
        public int ConstitutionBonus { get; set; }
        public int IntelligenceBonus { get; set; }
        public int WisdomBonus { get; set; }
        public int CharismaBonus { get; set; }
        public int DefenceBonus { get; set; }
        public int StaminaBonus { get; set; }
        public int AgilityBonus { get; set; }
        public int CriticalChanceBonus { get; set; }
        public int CriticalDamageBonus { get; set; }
        public int MagicResistance { get; set; }
        public int LifeSteal { get; set; }
        public bool HasFireEnchant { get; set; }
        public bool HasFrostEnchant { get; set; }
    }

    /// <summary>v1.2.5: this item's enchantable fields as a record.</summary>
    public EnchantBaseRecord ToEnchantBaseRecord() => new()
    {
        Name = Name, Value = Value, WeaponPower = WeaponPower, ArmorClass = ArmorClass,
        StrengthBonus = StrengthBonus, DexterityBonus = DexterityBonus, ConstitutionBonus = ConstitutionBonus,
        IntelligenceBonus = IntelligenceBonus, WisdomBonus = WisdomBonus, CharismaBonus = CharismaBonus,
        DefenceBonus = DefenceBonus, StaminaBonus = StaminaBonus, AgilityBonus = AgilityBonus,
        CriticalChanceBonus = CriticalChanceBonus, CriticalDamageBonus = CriticalDamageBonus,
        MagicResistance = MagicResistance, LifeSteal = LifeSteal, HasFireEnchant = HasFireEnchant, HasFrostEnchant = HasFrostEnchant,
    };

    /// <summary>v1.2.5: set this item's enchantable fields to the record's.</summary>
    public void ApplyEnchantBaseRecord(EnchantBaseRecord r)
    {
        Name = r.Name; Value = r.Value; WeaponPower = r.WeaponPower; ArmorClass = r.ArmorClass;
        StrengthBonus = r.StrengthBonus; DexterityBonus = r.DexterityBonus; ConstitutionBonus = r.ConstitutionBonus;
        IntelligenceBonus = r.IntelligenceBonus; WisdomBonus = r.WisdomBonus; CharismaBonus = r.CharismaBonus;
        DefenceBonus = r.DefenceBonus; StaminaBonus = r.StaminaBonus; AgilityBonus = r.AgilityBonus;
        CriticalChanceBonus = r.CriticalChanceBonus; CriticalDamageBonus = r.CriticalDamageBonus;
        MagicResistance = r.MagicResistance; LifeSteal = r.LifeSteal; HasFireEnchant = r.HasFireEnchant; HasFrostEnchant = r.HasFrostEnchant;
    }

    /// <summary>v1.2.5: before the first enchant (no enchant count yet, no record), keep the item as it is now,
    /// so removal can return it to exactly this. An item enchanted before 1.2.5 has a count and no record and
    /// gets none here: its later enchants would otherwise be counted as its base.</summary>
    public void RecordEnchantBase()
    {
        if (!string.IsNullOrEmpty(EnchantBase) || GetEnchantmentCount() > 0) return;
        EnchantBase = System.Text.Json.JsonSerializer.Serialize(ToEnchantBaseRecord());
    }

    /// <summary>v1.2.5: the recorded pre-enchant form, or null when there is none (or it does not parse).</summary>
    public EnchantBaseRecord? GetEnchantBase()
    {
        if (string.IsNullOrEmpty(EnchantBase)) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<EnchantBaseRecord>(EnchantBase); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>v1.2.5: after a change to an enchanted item that is not an enchant (a reforge), move the recorded
    /// base by the same change, so removal later keeps that change and takes off only the enchants. Each number
    /// moves by (now - before), never above the item's new value and never below the smaller of its old base and
    /// zero; a flag or the name that changed takes its new state. No record, nothing to do.</summary>
    public void ShiftEnchantBase(Equipment before)
    {
        var record = GetEnchantBase();
        if (record == null) return;
        var was = before.ToEnchantBaseRecord();
        var now = ToEnchantBaseRecord();
        foreach (var prop in typeof(EnchantBaseRecord).GetProperties())
        {
            if (prop.PropertyType == typeof(int))
            {
                int b = (int)prop.GetValue(record)!, w = (int)prop.GetValue(was)!, n = (int)prop.GetValue(now)!;
                long moved = (long)b + n - w;
                prop.SetValue(record, (int)Math.Clamp(moved, Math.Min(b, 0), Math.Max(n, Math.Min(b, 0))));
            }
            else if (prop.PropertyType == typeof(long))
            {
                long b = (long)prop.GetValue(record)!, w = (long)prop.GetValue(was)!, n = (long)prop.GetValue(now)!;
                prop.SetValue(record, Math.Clamp(b + n - w, Math.Min(b, 0), Math.Max(n, Math.Min(b, 0))));
            }
            else if (!Equals(prop.GetValue(was), prop.GetValue(now)))
                prop.SetValue(record, prop.GetValue(now));
        }
        EnchantBase = System.Text.Json.JsonSerializer.Serialize(record);
    }

    #region Fluent Setters (for builder pattern)

    // Primary stat bonuses
    public Equipment WithStrength(int bonus) { StrengthBonus = bonus; return this; }
    public Equipment WithDexterity(int bonus) { DexterityBonus = bonus; return this; }
    public Equipment WithConstitution(int bonus) { ConstitutionBonus = bonus; return this; }
    public Equipment WithIntelligence(int bonus) { IntelligenceBonus = bonus; return this; }
    public Equipment WithWisdom(int bonus) { WisdomBonus = bonus; return this; }
    public Equipment WithCharisma(int bonus) { CharismaBonus = bonus; return this; }

    // Secondary stat bonuses
    public Equipment WithMaxHP(int bonus) { MaxHPBonus = bonus; return this; }
    public Equipment WithMaxMana(int bonus) { MaxManaBonus = bonus; return this; }
    public Equipment WithDefence(int bonus) { DefenceBonus = bonus; return this; }
    public Equipment WithStamina(int bonus) { StaminaBonus = bonus; return this; }
    public Equipment WithAgility(int bonus) { AgilityBonus = bonus; return this; }

    // Special properties
    public Equipment WithCritChance(int bonus) { CriticalChanceBonus = bonus; return this; }
    public Equipment WithCritDamage(int bonus) { CriticalDamageBonus = bonus; return this; }
    public Equipment WithMagicResist(int percent) { MagicResistance = percent; return this; }
    public Equipment WithPoison(int damage) { PoisonDamage = damage; return this; }
    public Equipment WithLifeSteal(int percent) { LifeSteal = percent; return this; }

    // Requirements
    public Equipment RequiresLevel(int level) { MinLevel = level; return this; }
    public Equipment RequiresStr(int str) { StrengthRequired = str; return this; }
    public Equipment RequiresGoodAlignment() { RequiresGood = true; return this; }
    public Equipment RequiresEvilAlignment() { RequiresEvil = true; return this; }
    public Equipment ForClasses(params CharacterClass[] classes) { ClassRestrictions.AddRange(classes); return this; }

    // Status flags
    public Equipment AsCursed() { IsCursed = true; return this; }
    public Equipment AsUnique() { IsUnique = true; return this; }
    public Equipment Unidentified() { IsIdentified = false; return this; }
    public Equipment WithDescription(string desc) { Description = desc; return this; }

    #endregion
} 

/// <summary>v1.1.7: which bound applies to a loot effect, by its kind.</summary>
public static class ItemLimits
{
    public static int LootEffectLimit(int effectType)
    {
        switch ((LootGenerator.SpecialEffect)effectType)
        {
            case LootGenerator.SpecialEffect.LifeSteal:
            case LootGenerator.SpecialEffect.ManaSteal:
            case LootGenerator.SpecialEffect.CriticalStrike:
            case LootGenerator.SpecialEffect.ArmorPiercing:
            case LootGenerator.SpecialEffect.FireResist:
            case LootGenerator.SpecialEffect.IceResist:
            case LootGenerator.SpecialEffect.LightningResist:
            case LootGenerator.SpecialEffect.PoisonResist:
            case LootGenerator.SpecialEffect.MagicResist:
            case LootGenerator.SpecialEffect.Thorns:
            case LootGenerator.SpecialEffect.BlockChance:
            case LootGenerator.SpecialEffect.BossSlayer:
            case LootGenerator.SpecialEffect.TitanResolve:
                return GameConfig.MaxItemPercent;
            case LootGenerator.SpecialEffect.MaxHP:
            case LootGenerator.SpecialEffect.MaxMana:
                return GameConfig.MaxItemVitalBonus;
            default:
                return GameConfig.MaxItemStatBonus;
        }
    }

    // Whose save is being restored on this async flow, so a heal deep inside a converter can name
    // the account in the local audit log. AsyncLocal: sessions in the online server do not share it.
    private static readonly System.Threading.AsyncLocal<string?> _owner = new();

    /// <summary>Name the account for every heal until the returned scope is disposed.</summary>
    public static IDisposable OwnerScope(string owner) { var prev = _owner.Value; _owner.Value = owner; return new Scope(prev); }
    private sealed class Scope : IDisposable { private readonly string? _prev; public Scope(string? prev) { _prev = prev; } public void Dispose() { _owner.Value = _prev; } }

    /// <summary>Items clamped since the process started; the tests and the save-time audit read it.</summary>
    public static long HealedCount => System.Threading.Interlocked.Read(ref _healed);
    private static long _healed;

    /// <summary>Clamp and, when something changed, write one GOLD_AUDIT line naming where the item was and whose it is. Local log only.</summary>
    public static bool Heal(global::Item? item, string where)
    {
        if (item == null || !item.ClampStats(out var changes)) return false;
        System.Threading.Interlocked.Increment(ref _healed);
        UsurperRemake.Systems.DebugLogger.Instance.LogInfo("GOLD_AUDIT", $"ITEM CLAMPED ({where}) owner='{_owner.Value ?? ""}' item='{item.Name}': {changes}");
        return true;
    }

    public static bool Heal(Equipment? equip, string where)
    {
        if (equip == null || !equip.ClampStats(out var changes)) return false;
        System.Threading.Interlocked.Increment(ref _healed);
        UsurperRemake.Systems.DebugLogger.Instance.LogInfo("GOLD_AUDIT", $"ITEM CLAMPED ({where}) owner='{_owner.Value ?? ""}' item='{equip.Name}': {changes}");
        return true;
    }
}
