using System;
using System.IO;
using System.Text.Json;
using UsurperRemake.BBS;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// Manages persistent SysOp configuration settings for BBS door mode.
    /// Settings are saved per-BBS in the save directory.
    /// </summary>
    public class SysOpConfigSystem
    {
        private static SysOpConfigSystem? _instance;
        public static SysOpConfigSystem Instance => _instance ??= new SysOpConfigSystem();

        private const string ConfigFileName = "sysop_config.json";
        private SysOpConfig _config = new();
        private bool _isLoaded = false;

        /// <summary>
        /// Load SysOp configuration from file. Called on game startup.
        /// </summary>
        public void LoadConfig()
        {
            if (_isLoaded) return;

            // v0.60.7: in MUD / online mode, the file-based SysOpConfig is
            // bypassed entirely. The MUD process uses the SQLite-backed
            // ServerSettingsRegistry via `server_config` as its single source
            // of truth (admin-tunable from the web dashboard). Loading the
            // file would overwrite values that the registry has already
            // applied to GameConfig at backend init time -- e.g. an empty
            // MessageOfTheDay in the file blanking out a MOTD set via the
            // web admin. The file system stays for BBS sysops who don't have
            // a SQLite backend or a web admin UI.
            if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
            {
                _isLoaded = true;
                DebugLogger.Instance.LogInfo("SYSOP_CONFIG",
                    "Online/MUD mode: skipping SysOpConfig file load. ServerSettingsRegistry is authoritative.");
                return;
            }

            try
            {
                var configPath = GetConfigPath();
                if (File.Exists(configPath))
                {
                    var json = File.ReadAllText(configPath);
                    var loaded = JsonSerializer.Deserialize<SysOpConfig>(json);
                    if (loaded != null)
                    {
                        _config = loaded;
                        ApplyConfigToGameConfig();
                        DebugLogger.Instance.LogInfo("SYSOP_CONFIG", $"Loaded config from {configPath}");
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("SYSOP_CONFIG", $"Failed to load config: {ex.Message}");
            }

            _isLoaded = true;
        }

        /// <summary>
        /// 1.3.20: save one console setting. Online (a BBS door, a Simple process or the game server), a setting with a
        /// server setting key goes to server_config, which every node and every later launch reads; settings without
        /// a key, and every setting offline, go through SaveConfig as before (a file offline, nothing online).
        /// </summary>
        public void SaveSetting(string key)
        {
            if (DoorMode.IsOnlineMode && SaveSystem.Instance?.Backend is SqlSaveBackend db && ServerSettingsRegistry.Get(key) is { } setting)
            {
                db.SetServerConfig(key, setting.CurrentValue(), DoorMode.SessionInfo?.UserName ?? DoorMode.OnlineUsername ?? "sysop");
                return;
            }
            SaveConfig();
        }

        /// <summary>
        /// Save current configuration to file.
        /// </summary>
        public void SaveConfig()
        {
            // v0.60.7: see LoadConfig comment. MUD mode persists settings via
            // the SQLite server_config table (web admin -> SetServerConfig);
            // writing them ALSO to the file would create a split source of
            // truth that resurfaces every restart.
            if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                return;

            try
            {
                // Sync from GameConfig before saving
                SyncFromGameConfig();

                var configPath = GetConfigPath();
                var directory = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var options = new JsonSerializerOptions { WriteIndented = true };
                var json = JsonSerializer.Serialize(_config, options);
                File.WriteAllText(configPath, json);

                DebugLogger.Instance.LogInfo("SYSOP_CONFIG", $"Saved config to {configPath}");
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("SYSOP_CONFIG", $"Failed to save config: {ex.Message}");
            }
        }

        /// <summary>
        /// Apply loaded config values to GameConfig static properties
        /// Validates values and clamps them to safe ranges
        /// </summary>
        private void ApplyConfigToGameConfig()
        {
            // Validate and apply each setting with safe bounds
            GameConfig.MessageOfTheDay = _config.MessageOfTheDay ?? "";

            // Turns: 1-9999 (same as UI validation)
            GameConfig.DefaultDailyTurns = Math.Clamp(_config.DefaultDailyTurns, 1, 9999);

            // Multipliers: 0.1-10.0 (same as UI validation)
            GameConfig.XPMultiplier = Math.Clamp(_config.XPMultiplier, 0.1f, 10.0f);
            GameConfig.GoldMultiplier = Math.Clamp(_config.GoldMultiplier, 0.1f, 10.0f);
            GameConfig.MonsterHPMultiplier = Math.Clamp(_config.MonsterHPMultiplier, 0.1f, 10.0f);
            GameConfig.MonsterDamageMultiplier = Math.Clamp(_config.MonsterDamageMultiplier, 0.1f, 10.0f);

            // MaxDungeonLevel: 1-100 (can't exceed story content)
            GameConfig.MaxDungeonLevel = Math.Clamp(_config.MaxDungeonLevel, 1, GameConfig.LastStoryFloor);

            // SysOp security level: 1-255 (0 would let everyone in)
            DoorMode.SysOpSecurityLevel = Math.Clamp(_config.SysOpSecurityLevel, 1, 255);

            // Idle timeout: 1-60 minutes (default 15)
            DoorMode.IdleTimeoutMinutes = Math.Clamp(_config.IdleTimeoutMinutes, GameConfig.MinBBSIdleTimeoutMinutes, GameConfig.MaxBBSIdleTimeoutMinutes);

            // Feature toggles
            GameConfig.DisableOnlinePlay = _config.DisableOnlinePlay;
            // Accessibility: only restore from config if CLI flag did not already enable it
            // In MUD mode, SR is per-player (from save data) — don't load server-wide default
            if (!GameConfig.ScreenReaderMode && !UsurperRemake.BBS.DoorMode.IsOnlineMode)
                GameConfig.ScreenReaderMode = _config.ScreenReaderMode;

            // Online server
            GameConfig.OnlineServerAddress = string.IsNullOrWhiteSpace(_config.OnlineServerAddress)
                ? "play.usurper-reborn.net"
                : _config.OnlineServerAddress.Trim();
            GameConfig.OnlineServerPort = Math.Clamp(_config.OnlineServerPort, 1, 65535);

            // Default color theme
            if (Enum.TryParse<ColorThemeType>(_config.DefaultColorTheme, true, out var theme))
                GameConfig.DefaultColorTheme = theme;
            else
                GameConfig.DefaultColorTheme = ColorThemeType.Default;

            // Log if any values were clamped
            bool wasClamped = false;
            if (_config.DefaultDailyTurns < 1 || _config.DefaultDailyTurns > 9999) wasClamped = true;
            if (_config.XPMultiplier < 0.1f || _config.XPMultiplier > 10.0f) wasClamped = true;
            if (_config.GoldMultiplier < 0.1f || _config.GoldMultiplier > 10.0f) wasClamped = true;
            if (_config.MonsterHPMultiplier < 0.1f || _config.MonsterHPMultiplier > 10.0f) wasClamped = true;
            if (_config.MonsterDamageMultiplier < 0.1f || _config.MonsterDamageMultiplier > 10.0f) wasClamped = true;
            if (_config.MaxDungeonLevel < 1 || _config.MaxDungeonLevel > GameConfig.LastStoryFloor) wasClamped = true;
            if (_config.SysOpSecurityLevel < 1 || _config.SysOpSecurityLevel > 255) wasClamped = true;

            if (wasClamped)
            {
                DebugLogger.Instance.LogWarning("SYSOP_CONFIG", "Some config values were outside valid ranges and have been clamped");
            }
        }

        /// <summary>
        /// Sync current GameConfig values to internal config before saving
        /// </summary>
        private void SyncFromGameConfig()
        {
            _config.MessageOfTheDay = GameConfig.MessageOfTheDay;
            _config.DefaultDailyTurns = GameConfig.DefaultDailyTurns;
            _config.XPMultiplier = GameConfig.XPMultiplier;
            _config.GoldMultiplier = GameConfig.GoldMultiplier;
            _config.MonsterHPMultiplier = GameConfig.MonsterHPMultiplier;
            _config.MonsterDamageMultiplier = GameConfig.MonsterDamageMultiplier;
            _config.MaxDungeonLevel = GameConfig.MaxDungeonLevel;
            _config.SysOpSecurityLevel = DoorMode.SysOpSecurityLevel;
            _config.IdleTimeoutMinutes = DoorMode.IdleTimeoutMinutes;
            _config.DefaultColorTheme = GameConfig.DefaultColorTheme.ToString();
            _config.DisableOnlinePlay = GameConfig.DisableOnlinePlay;
            _config.ScreenReaderMode = GameConfig.ScreenReaderMode;
            _config.OnlineServerAddress = GameConfig.OnlineServerAddress;
            _config.OnlineServerPort = GameConfig.OnlineServerPort;
        }

        /// <summary>
        /// Get the path to the config file (in the BBS-specific save directory)
        /// </summary>
        private string GetConfigPath()
        {
            var saveDir = SaveSystem.Instance.GetSaveDirectory();
            return Path.Combine(saveDir, ConfigFileName);
        }

        /// <summary>
        /// Reset config to defaults
        /// </summary>
        public void ResetToDefaults()
        {
            _config = new SysOpConfig();
            ApplyConfigToGameConfig();
            SaveConfig();
        }
    }

    /// <summary>
    /// Serializable configuration data for SysOp settings
    /// </summary>
    public class SysOpConfig
    {
        public string MessageOfTheDay { get; set; } = "Thanks for playing Usurper Reborn! Report bugs with the in-game ! command.";
        public int DefaultDailyTurns { get; set; } = 325;
        public float XPMultiplier { get; set; } = 1.0f;
        public float GoldMultiplier { get; set; } = 1.0f;
        public float MonsterHPMultiplier { get; set; } = 1.0f;
        public float MonsterDamageMultiplier { get; set; } = 1.0f;
        public int MaxDungeonLevel { get; set; } = GameConfig.LastStoryFloor;

        // SysOp settings
        public int SysOpSecurityLevel { get; set; } = 100;
        public int IdleTimeoutMinutes { get; set; } = GameConfig.DefaultBBSIdleTimeoutMinutes;
        public string DefaultColorTheme { get; set; } = "Default";

        // Feature toggles
        public bool DisableOnlinePlay { get; set; } = false;
        // Accessibility
        public bool ScreenReaderMode { get; set; } = false;

        // Online server
        public string OnlineServerAddress { get; set; } = "play.usurper-reborn.net";
        public int OnlineServerPort { get; set; } = 4000;

        // Metadata
        public DateTime LastModified { get; set; } = DateTime.UtcNow;
        public string LastModifiedBy { get; set; } = "";
    }
}
