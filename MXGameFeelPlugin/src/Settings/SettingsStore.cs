using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Loupedeck.MXGameFeelPlugin.Settings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum SensitivityLevel { Low, Medium, High }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum HapticProfile { Balanced, FPS, Racing, RPG, Subtle }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum EngineMode { Auto, TelemetryOnly, AudioOnly }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum HapticDensity { Crisp, Balanced, Dense }

    public class HapticConfig
    {
        public SensitivityLevel? Sensitivity { get; set; }
        public HapticProfile? Profile { get; set; }
        public EngineMode? Engine { get; set; }
        public HapticDensity? Density { get; set; }

        public bool HasAnyOverride =>
            Sensitivity.HasValue || Profile.HasValue || Engine.HasValue || Density.HasValue;
    }

    public class KnownGameEntry
    {
        public string ExeName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public DateTime LastPlayedUtc { get; set; } = DateTime.UtcNow;
        public HapticConfig Overrides { get; set; } = new();
    }

    public class PersistedSettings
    {
        public bool IsMuted { get; set; } = false;
        public HapticConfig GlobalDefaults { get; set; } = new()
        {
            Sensitivity = SensitivityLevel.Medium,
            Profile = HapticProfile.Balanced,
            Engine = EngineMode.Auto,
            Density = HapticDensity.Balanced
        };
        public Dictionary<string, KnownGameEntry> KnownGames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> BlacklistedExes { get; set; } = new(StringComparer.OrdinalIgnoreCase)
        {
            "chrome", "msedge", "firefox", "discord", "spotify", "explorer", "vlc",
            "obs64", "code", "devenv", "powershell", "windowsterminal", "logioptionsplus_ui"
        };
    }

    public class SettingsStore
    {
        private readonly string _filePath;
        private readonly object _lock = new();
        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

        public PersistedSettings Data { get; private set; } = new();
        public HapticConfig SessionOverrides { get; } = new();

        public SettingsStore(string dataDirectory)
        {
            Directory.CreateDirectory(dataDirectory);
            _filePath = Path.Combine(dataDirectory, "settings.json");
            Load();
        }

        public void Load()
        {
            lock (_lock)
            {
                if (!File.Exists(_filePath)) return;
                try
                {
                    var json = File.ReadAllText(_filePath);
                    var loaded = JsonSerializer.Deserialize<PersistedSettings>(json);
                    if (loaded != null)
                    {
                        loaded.KnownGames = new Dictionary<string, KnownGameEntry>(loaded.KnownGames, StringComparer.OrdinalIgnoreCase);
                        loaded.BlacklistedExes = new HashSet<string>(loaded.BlacklistedExes, StringComparer.OrdinalIgnoreCase);
                        Data = loaded;
                    }
                }
                catch { /* Keep defaults if corrupt */ }
            }
        }

        public void Save()
        {
            lock (_lock)
            {
                File.WriteAllText(_filePath, JsonSerializer.Serialize(Data, JsonOpts));
            }
        }

        public KnownGameEntry RegisterOrTouchGame(string exeName, string windowTitle)
        {
            lock (_lock)
            {
                if (!Data.KnownGames.TryGetValue(exeName, out var entry))
                {
                    entry = new KnownGameEntry
                    {
                        ExeName = exeName,
                        DisplayName = string.IsNullOrWhiteSpace(windowTitle) ? exeName : windowTitle,
                        LastPlayedUtc = DateTime.UtcNow
                    };
                    Data.KnownGames[exeName] = entry;
                }
                else
                {
                    entry.LastPlayedUtc = DateTime.UtcNow;
                    if (!string.IsNullOrWhiteSpace(windowTitle))
                        entry.DisplayName = windowTitle;
                }
                Save();
                return entry;
            }
        }

        public HapticConfig ResolveEffective(string? activeExe)
        {
            lock (_lock)
            {
                KnownGameEntry? game = null;
                if (!string.IsNullOrWhiteSpace(activeExe))
                    Data.KnownGames.TryGetValue(activeExe, out game);

                return new HapticConfig
                {
                    Sensitivity = SessionOverrides.Sensitivity ?? game?.Overrides.Sensitivity ?? Data.GlobalDefaults.Sensitivity ?? SensitivityLevel.Medium,
                    Profile     = SessionOverrides.Profile     ?? game?.Overrides.Profile     ?? Data.GlobalDefaults.Profile     ?? HapticProfile.Balanced,
                    Engine      = SessionOverrides.Engine      ?? game?.Overrides.Engine      ?? Data.GlobalDefaults.Engine      ?? EngineMode.Auto,
                    Density     = SessionOverrides.Density     ?? game?.Overrides.Density     ?? Data.GlobalDefaults.Density     ?? HapticDensity.Balanced
                };
            }
        }

        public void SaveCurrentForGame(string? activeExe)
        {
            if (string.IsNullOrWhiteSpace(activeExe)) return;
            lock (_lock)
            {
                if (!Data.KnownGames.TryGetValue(activeExe, out var game))
                    game = RegisterOrTouchGame(activeExe, activeExe);

                var effective = ResolveEffective(activeExe);
                game.Overrides.Sensitivity = effective.Sensitivity;
                game.Overrides.Profile     = effective.Profile;
                game.Overrides.Engine      = effective.Engine;
                game.Overrides.Density     = effective.Density;
                ClearSessionOverrides();
                Save();
            }
        }

        public void SaveCurrentAsDefault(string? activeExe)
        {
            lock (_lock)
            {
                var effective = ResolveEffective(activeExe);
                Data.GlobalDefaults.Sensitivity = effective.Sensitivity;
                Data.GlobalDefaults.Profile     = effective.Profile;
                Data.GlobalDefaults.Engine      = effective.Engine;
                Data.GlobalDefaults.Density     = effective.Density;
                ClearSessionOverrides();
                Save();
            }
        }

        public void ClearGameSettings(string? activeExe)
        {
            lock (_lock)
            {
                if (!string.IsNullOrWhiteSpace(activeExe) && Data.KnownGames.TryGetValue(activeExe, out var game))
                {
                    game.Overrides = new HapticConfig();
                }
                ClearSessionOverrides();
                Save();
            }
        }

        public void ClearSessionOverrides()
        {
            SessionOverrides.Sensitivity = null;
            SessionOverrides.Profile = null;
            SessionOverrides.Engine = null;
            SessionOverrides.Density = null;
        }

        public bool BlacklistExe(string? exeName)
        {
            if (string.IsNullOrWhiteSpace(exeName)) return false;
            lock (_lock)
            {
                var added = Data.BlacklistedExes.Add(exeName);
                Data.KnownGames.Remove(exeName);
                Save();
                return added;
            }
        }
    }
}
