using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Loupedeck.MXGameFeelPlugin.Settings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum SensitivityLevel { Low, Medium, High }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum HapticDensity { Crisp, Balanced, Dense }

    public class HapticPreset
    {
        public string Id { get; set; } = "balanced";
        public string Name { get; set; } = "Balanced";
        public string Description { get; set; } = "Everyday mix of shots & booms";
        public string IconKey { get; set; } = "balanced";
        public bool IsBuiltIn { get; set; } = false;

        // 2D Trigger Zones (Hz: 20..10000, Threshold: 0.05..0.95)
        public int LightMinHz { get; set; } = 160;
        public int LightMaxHz { get; set; } = 2400;
        public float LightThreshold { get; set; } = 0.36f;

        public int HeavyMinHz { get; set; } = 25;
        public int HeavyMaxHz { get; set; } = 140;
        public float HeavyThreshold { get; set; } = 0.50f;

        // Rapid-fire Peak Re-Arm + Music Rejection + Cooldown
        public float SpikeRatio { get; set; } = 1.35f;
        public float ReArmDrop { get; set; } = 0.22f;
        public int CooldownMs { get; set; } = 45;

        public string LightWaveform { get; set; } = "sharp_collision";
        public string HeavyWaveform { get; set; } = "damp_collision";

        public HapticPreset Clone() => new()
        {
            Id = Id,
            Name = Name,
            Description = Description,
            IconKey = IconKey,
            IsBuiltIn = IsBuiltIn,
            LightMinHz = LightMinHz,
            LightMaxHz = LightMaxHz,
            LightThreshold = LightThreshold,
            HeavyMinHz = HeavyMinHz,
            HeavyMaxHz = HeavyMaxHz,
            HeavyThreshold = HeavyThreshold,
            SpikeRatio = SpikeRatio,
            ReArmDrop = ReArmDrop,
            CooldownMs = CooldownMs,
            LightWaveform = LightWaveform,
            HeavyWaveform = HeavyWaveform
        };

        public void ClampInPlace()
        {
            LightMinHz = Math.Clamp(LightMinHz, 20, 9000);
            LightMaxHz = Math.Clamp(LightMaxHz, Math.Min(10000, Math.Max(LightMinHz + 20, (int)Math.Round(LightMinHz * 1.22))), 10000);
            LightThreshold = Math.Clamp(LightThreshold, 0.05f, 0.95f);

            HeavyMinHz = Math.Clamp(HeavyMinHz, 20, 9000);
            HeavyMaxHz = Math.Clamp(HeavyMaxHz, Math.Min(10000, Math.Max(HeavyMinHz + 20, (int)Math.Round(HeavyMinHz * 1.22))), 10000);
            HeavyThreshold = Math.Clamp(HeavyThreshold, 0.05f, 0.95f);

            SpikeRatio = Math.Clamp(SpikeRatio, 1.02f, 3.00f);
            ReArmDrop = Math.Clamp(ReArmDrop, 0.08f, 0.50f);
            CooldownMs = Math.Clamp(CooldownMs, 20, 200);

            if (string.IsNullOrWhiteSpace(LightWaveform)) LightWaveform = "sharp_collision";
            if (string.IsNullOrWhiteSpace(HeavyWaveform)) HeavyWaveform = "damp_collision";
            if (string.IsNullOrWhiteSpace(IconKey)) IconKey = "balanced";
        }

        public bool MatchesValues(HapticPreset other) =>
            LightMinHz == other.LightMinHz &&
            LightMaxHz == other.LightMaxHz &&
            Math.Abs(LightThreshold - other.LightThreshold) < 0.005f &&
            HeavyMinHz == other.HeavyMinHz &&
            HeavyMaxHz == other.HeavyMaxHz &&
            Math.Abs(HeavyThreshold - other.HeavyThreshold) < 0.005f &&
            Math.Abs(SpikeRatio - other.SpikeRatio) < 0.005f &&
            Math.Abs(ReArmDrop - other.ReArmDrop) < 0.005f &&
            CooldownMs == other.CooldownMs &&
            string.Equals(LightWaveform, other.LightWaveform, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(HeavyWaveform, other.HeavyWaveform, StringComparison.OrdinalIgnoreCase);
    }

    public class HapticConfig
    {
        public string? PresetId { get; set; }
        public SensitivityLevel? Sensitivity { get; set; }
        public HapticDensity? Density { get; set; }

        // Optional per-scope 2D overrides (null = follow active preset)
        public int? LightMinHz { get; set; }
        public int? LightMaxHz { get; set; }
        public float? LightThreshold { get; set; }
        public int? HeavyMinHz { get; set; }
        public int? HeavyMaxHz { get; set; }
        public float? HeavyThreshold { get; set; }
        public float? SpikeRatio { get; set; }
        public float? ReArmDrop { get; set; }
        public int? CooldownMs { get; set; }
        public string? LightWaveform { get; set; }
        public string? HeavyWaveform { get; set; }

        [JsonPropertyName("Profile")]
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LegacyProfile
        {
            get => null;
            set
            {
                if (!string.IsNullOrWhiteSpace(value) && string.IsNullOrWhiteSpace(PresetId))
                    PresetId = value.Trim().ToLowerInvariant();
            }
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasAdvancedTweaks =>
            LightMinHz.HasValue || LightMaxHz.HasValue || LightThreshold.HasValue ||
            HeavyMinHz.HasValue || HeavyMaxHz.HasValue || HeavyThreshold.HasValue ||
            SpikeRatio.HasValue || ReArmDrop.HasValue || CooldownMs.HasValue ||
            !string.IsNullOrWhiteSpace(LightWaveform) || !string.IsNullOrWhiteSpace(HeavyWaveform);

        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasAnyOverride =>
            !string.IsNullOrWhiteSpace(PresetId) ||
            Sensitivity.HasValue || Density.HasValue || HasAdvancedTweaks;

        public void ClearAdvancedTweaks()
        {
            LightMinHz = null;
            LightMaxHz = null;
            LightThreshold = null;
            HeavyMinHz = null;
            HeavyMaxHz = null;
            HeavyThreshold = null;
            SpikeRatio = null;
            ReArmDrop = null;
            CooldownMs = null;
            LightWaveform = null;
            HeavyWaveform = null;
        }
    }

    public class EffectiveDspSettings
    {
        public string PresetId { get; set; } = "balanced";
        public string PresetName { get; set; } = "Balanced";
        public string IconKey { get; set; } = "balanced";
        public SensitivityLevel Sensitivity { get; set; } = SensitivityLevel.Medium;
        public HapticDensity Density { get; set; } = HapticDensity.Balanced;

        public int LightMinHz { get; set; } = 160;
        public int LightMaxHz { get; set; } = 2400;
        public float LightThreshold { get; set; } = 0.36f;

        public int HeavyMinHz { get; set; } = 25;
        public int HeavyMaxHz { get; set; } = 140;
        public float HeavyThreshold { get; set; } = 0.50f;

        public float SpikeRatio { get; set; } = 1.35f;
        public float ReArmDrop { get; set; } = 0.22f;
        public int CooldownMs { get; set; } = 45;

        public string LightWaveform { get; set; } = "sharp_collision";
        public string HeavyWaveform { get; set; } = "damp_collision";
        public bool HasAdvancedTweaks { get; set; }
    }

    public class WhitelistedGameEntry
    {
        public string ExeName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public DateTime LastPlayedUtc { get; set; } = DateTime.UtcNow;
        public HapticConfig Overrides { get; set; } = new();
    }

    public class PersistedSettings
    {
        public int SchemaVersion { get; set; } = 2;
        public bool IsMuted { get; set; } = false;
        public HapticConfig GlobalDefaults { get; set; } = new()
        {
            PresetId = "balanced",
            Sensitivity = SensitivityLevel.Medium,
            Density = HapticDensity.Balanced
        };
        public Dictionary<string, HapticPreset> Presets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, WhitelistedGameEntry> WhitelistedGames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public class SettingsStore
    {
        private readonly string _filePath;
        private readonly object _lock = new();
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static readonly string[] BuiltInOrder = { "balanced", "fps", "racing", "rpg", "subtle" };

        public static Dictionary<string, HapticPreset> CreateBuiltInDefaults() =>
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["balanced"] = new HapticPreset
                {
                    Id = "balanced", Name = "Balanced", Description = "Everyday mix of shots & booms",
                    IconKey = "balanced", IsBuiltIn = true,
                    LightMinHz = 160, LightMaxHz = 2400, LightThreshold = 0.36f,
                    HeavyMinHz = 25, HeavyMaxHz = 140, HeavyThreshold = 0.50f,
                    SpikeRatio = 1.35f, ReArmDrop = 0.22f, CooldownMs = 45,
                    LightWaveform = "sharp_collision", HeavyWaveform = "damp_collision"
                },
                ["fps"] = new HapticPreset
                {
                    Id = "fps", Name = "FPS", Description = "Rapid gunfire + sub-bass booms",
                    IconKey = "fps", IsBuiltIn = true,
                    LightMinHz = 300, LightMaxHz = 4200, LightThreshold = 0.30f,
                    HeavyMinHz = 25, HeavyMaxHz = 130, HeavyThreshold = 0.52f,
                    SpikeRatio = 1.28f, ReArmDrop = 0.16f, CooldownMs = 32,
                    LightWaveform = "sharp_collision", HeavyWaveform = "angry_alert"
                },
                ["racing"] = new HapticPreset
                {
                    Id = "racing", Name = "Racing", Description = "Engine rumble, curbs & crashes",
                    IconKey = "racing", IsBuiltIn = true,
                    LightMinHz = 70, LightMaxHz = 650, LightThreshold = 0.32f,
                    HeavyMinHz = 20, HeavyMaxHz = 110, HeavyThreshold = 0.56f,
                    SpikeRatio = 1.12f, ReArmDrop = 0.15f, CooldownMs = 42,
                    LightWaveform = "knock", HeavyWaveform = "damp_collision"
                },
                ["rpg"] = new HapticPreset
                {
                    Id = "rpg", Name = "RPG", Description = "Weighty spells & boss slams",
                    IconKey = "rpg", IsBuiltIn = true,
                    LightMinHz = 180, LightMaxHz = 1800, LightThreshold = 0.40f,
                    HeavyMinHz = 25, HeavyMaxHz = 150, HeavyThreshold = 0.48f,
                    SpikeRatio = 1.45f, ReArmDrop = 0.24f, CooldownMs = 65,
                    LightWaveform = "damp_state_change", HeavyWaveform = "damp_collision"
                },
                ["subtle"] = new HapticPreset
                {
                    Id = "subtle", Name = "Subtle", Description = "Gentle taps for late-night play",
                    IconKey = "subtle", IsBuiltIn = true,
                    LightMinHz = 200, LightMaxHz = 2000, LightThreshold = 0.54f,
                    HeavyMinHz = 25, HeavyMaxHz = 120, HeavyThreshold = 0.68f,
                    SpikeRatio = 1.65f, ReArmDrop = 0.28f, CooldownMs = 85,
                    LightWaveform = "subtle_collision", HeavyWaveform = "damp_state_change"
                }
            };

        public PersistedSettings Data { get; private set; } = new();
        public HapticConfig SessionOverrides { get; } = new();

        public SettingsStore(string dataDirectory)
        {
            Directory.CreateDirectory(dataDirectory);
            _filePath = Path.Combine(dataDirectory, "settings.json");
            Load();
        }

        public static string NormalizeExe(string? exeName)
        {
            if (string.IsNullOrWhiteSpace(exeName)) return "";
            var trimmed = exeName.Trim();
            if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed[..^4];
            return trimmed;
        }

        public static float GetSensitivityShift(SensitivityLevel sens) => sens switch
        {
            SensitivityLevel.Low  =>  0.12f,
            SensitivityLevel.High => -0.10f,
            _                     =>  0.00f
        };

        public static float GetDensityScale(HapticDensity dens) => dens switch
        {
            HapticDensity.Crisp => 1.35f,
            HapticDensity.Dense => 0.65f,
            _                   => 1.00f
        };

        public void Load()
        {
            lock (_lock)
            {
                bool migrateFromV1 = false;
                if (File.Exists(_filePath))
                {
                    try
                    {
                        var json = File.ReadAllText(_filePath);
                        var loaded = JsonSerializer.Deserialize<PersistedSettings>(json, JsonOpts);
                        if (loaded != null)
                        {
                            migrateFromV1 = loaded.SchemaVersion < 2;
                            loaded.WhitelistedGames = new Dictionary<string, WhitelistedGameEntry>(
                                loaded.WhitelistedGames ?? new(), StringComparer.OrdinalIgnoreCase);
                            loaded.Presets = new Dictionary<string, HapticPreset>(
                                loaded.Presets ?? new(), StringComparer.OrdinalIgnoreCase);
                            Data = loaded;
                        }
                    }
                    catch { }
                }

                if (migrateFromV1)
                {
                    var defaults = CreateBuiltInDefaults();
                    foreach (var kv in defaults) Data.Presets[kv.Key] = kv.Value;
                    Data.GlobalDefaults.ClearAdvancedTweaks();
                    foreach (var g in Data.WhitelistedGames.Values) g.Overrides.ClearAdvancedTweaks();
                    Data.SchemaVersion = 2;
                }

                EnsureBuiltInPresetsLocked();
                Data.GlobalDefaults.PresetId = EnsureValidPresetIdLocked(Data.GlobalDefaults.PresetId);
                Data.GlobalDefaults.Sensitivity ??= SensitivityLevel.Medium;
                Data.GlobalDefaults.Density     ??= HapticDensity.Balanced;
                Save();
            }
        }

        private void EnsureBuiltInPresetsLocked()
        {
            var defaults = CreateBuiltInDefaults();
            foreach (var kv in defaults)
            {
                if (!Data.Presets.TryGetValue(kv.Key, out var existing))
                {
                    Data.Presets[kv.Key] = kv.Value;
                }
                else
                {
                    existing.Id = kv.Key;
                    existing.IsBuiltIn = true;
                    existing.IconKey = kv.Value.IconKey;
                    if (string.IsNullOrWhiteSpace(existing.Name)) existing.Name = kv.Value.Name;
                    if (string.IsNullOrWhiteSpace(existing.Description)) existing.Description = kv.Value.Description;
                    existing.ClampInPlace();
                }
            }
            foreach (var p in Data.Presets.Values) p.ClampInPlace();
        }

        private string EnsureValidPresetIdLocked(string? presetId)
        {
            if (!string.IsNullOrWhiteSpace(presetId) && Data.Presets.ContainsKey(presetId))
                return Data.Presets[presetId].Id;
            return "balanced";
        }

        public void Save()
        {
            lock (_lock)
            {
                File.WriteAllText(_filePath, JsonSerializer.Serialize(Data, JsonOpts));
            }
        }

        public List<HapticPreset> GetOrderedPresets()
        {
            lock (_lock)
            {
                var list = new List<HapticPreset>();
                foreach (var id in BuiltInOrder)
                {
                    if (Data.Presets.TryGetValue(id, out var p)) list.Add(p.Clone());
                }
                foreach (var p in Data.Presets.Values
                    .Where(x => !x.IsBuiltIn)
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(p.Clone());
                }
                return list;
            }
        }

        public bool IsBuiltInModified(string id)
        {
            lock (_lock)
            {
                var defaults = CreateBuiltInDefaults();
                if (!defaults.TryGetValue(id, out var def)) return false;
                if (!Data.Presets.TryGetValue(id, out var cur)) return false;
                return !cur.MatchesValues(def);
            }
        }

        public HapticPreset SavePreset(HapticPreset incoming)
        {
            lock (_lock)
            {
                var id = string.IsNullOrWhiteSpace(incoming.Id)
                    ? "custom_" + Guid.NewGuid().ToString("N")[..8]
                    : incoming.Id.Trim();

                var defaults = CreateBuiltInDefaults();
                bool isBuiltIn = defaults.ContainsKey(id);

                if (!Data.Presets.TryGetValue(id, out var target))
                {
                    target = new HapticPreset { Id = id, IsBuiltIn = isBuiltIn };
                    Data.Presets[id] = target;
                }

                target.IsBuiltIn = isBuiltIn;
                target.Name = isBuiltIn
                    ? defaults[id].Name
                    : (string.IsNullOrWhiteSpace(incoming.Name) ? "Custom Preset" : incoming.Name.Trim());
                target.Description = string.IsNullOrWhiteSpace(incoming.Description)
                    ? (isBuiltIn ? defaults[id].Description : "Custom 2D EQ recipe")
                    : incoming.Description.Trim();
                target.IconKey = isBuiltIn ? defaults[id].IconKey : (incoming.IconKey ?? "balanced");

                target.LightMinHz     = incoming.LightMinHz;
                target.LightMaxHz     = incoming.LightMaxHz;
                target.LightThreshold = incoming.LightThreshold;
                target.HeavyMinHz     = incoming.HeavyMinHz;
                target.HeavyMaxHz     = incoming.HeavyMaxHz;
                target.HeavyThreshold = incoming.HeavyThreshold;
                target.SpikeRatio     = incoming.SpikeRatio;
                target.ReArmDrop      = incoming.ReArmDrop;
                target.CooldownMs     = incoming.CooldownMs;
                target.LightWaveform  = incoming.LightWaveform;
                target.HeavyWaveform  = incoming.HeavyWaveform;
                target.ClampInPlace();

                Save();
                return target.Clone();
            }
        }

        public HapticPreset DuplicatePreset(string sourceId, string? newName, string? description)
        {
            lock (_lock)
            {
                var srcKey = EnsureValidPresetIdLocked(sourceId);
                var copy = Data.Presets[srcKey].Clone();
                copy.Id = "custom_" + Guid.NewGuid().ToString("N")[..8];
                copy.IsBuiltIn = false;
                copy.Name = string.IsNullOrWhiteSpace(newName) ? $"{copy.Name} Copy" : newName.Trim();
                if (!string.IsNullOrWhiteSpace(description)) copy.Description = description.Trim();
                copy.ClampInPlace();
                Data.Presets[copy.Id] = copy;
                Save();
                return copy.Clone();
            }
        }

        public bool ResetBuiltInPreset(string id)
        {
            lock (_lock)
            {
                var defaults = CreateBuiltInDefaults();
                if (!defaults.TryGetValue(id, out var def)) return false;
                Data.Presets[id] = def.Clone();
                Save();
                return true;
            }
        }

        public bool DeleteCustomPreset(string id)
        {
            lock (_lock)
            {
                if (!Data.Presets.TryGetValue(id, out var p) || p.IsBuiltIn) return false;
                Data.Presets.Remove(id);

                if (string.Equals(Data.GlobalDefaults.PresetId, id, StringComparison.OrdinalIgnoreCase))
                    Data.GlobalDefaults.PresetId = "balanced";
                if (string.Equals(SessionOverrides.PresetId, id, StringComparison.OrdinalIgnoreCase))
                    SessionOverrides.PresetId = null;

                foreach (var g in Data.WhitelistedGames.Values)
                {
                    if (string.Equals(g.Overrides.PresetId, id, StringComparison.OrdinalIgnoreCase))
                        g.Overrides.PresetId = null;
                }

                Save();
                return true;
            }
        }

        public void UpdateGlobalDefaults(HapticConfig next)
        {
            lock (_lock)
            {
                Data.GlobalDefaults.PresetId    = EnsureValidPresetIdLocked(next.PresetId ?? Data.GlobalDefaults.PresetId);
                Data.GlobalDefaults.Sensitivity = next.Sensitivity ?? Data.GlobalDefaults.Sensitivity ?? SensitivityLevel.Medium;
                Data.GlobalDefaults.Density     = next.Density     ?? Data.GlobalDefaults.Density     ?? HapticDensity.Balanced;

                Data.GlobalDefaults.LightMinHz     = next.LightMinHz;
                Data.GlobalDefaults.LightMaxHz     = next.LightMaxHz;
                Data.GlobalDefaults.LightThreshold = next.LightThreshold;
                Data.GlobalDefaults.HeavyMinHz     = next.HeavyMinHz;
                Data.GlobalDefaults.HeavyMaxHz     = next.HeavyMaxHz;
                Data.GlobalDefaults.HeavyThreshold = next.HeavyThreshold;
                Data.GlobalDefaults.SpikeRatio     = next.SpikeRatio;
                Data.GlobalDefaults.ReArmDrop      = next.ReArmDrop;
                Data.GlobalDefaults.CooldownMs     = next.CooldownMs;
                Data.GlobalDefaults.LightWaveform  = next.LightWaveform;
                Data.GlobalDefaults.HeavyWaveform  = next.HeavyWaveform;
                Save();
            }
        }

        public bool IsWhitelisted(string? exeName)
        {
            var key = NormalizeExe(exeName);
            if (string.IsNullOrWhiteSpace(key)) return false;
            lock (_lock) return Data.WhitelistedGames.ContainsKey(key);
        }

        public WhitelistedGameEntry AddToWhitelist(string exeName, string? windowTitle)
        {
            var key = NormalizeExe(exeName);
            lock (_lock)
            {
                if (!Data.WhitelistedGames.TryGetValue(key, out var entry))
                {
                    entry = new WhitelistedGameEntry
                    {
                        ExeName = key,
                        DisplayName = string.IsNullOrWhiteSpace(windowTitle) ? key : windowTitle.Trim(),
                        LastPlayedUtc = DateTime.UtcNow
                    };
                    Data.WhitelistedGames[key] = entry;
                }
                else
                {
                    entry.LastPlayedUtc = DateTime.UtcNow;
                    if (!string.IsNullOrWhiteSpace(windowTitle))
                        entry.DisplayName = windowTitle.Trim();
                }
                Save();
                return entry;
            }
        }

        public bool RemoveFromWhitelist(string? exeName)
        {
            var key = NormalizeExe(exeName);
            if (string.IsNullOrWhiteSpace(key)) return false;
            lock (_lock)
            {
                var removed = Data.WhitelistedGames.Remove(key);
                if (removed) Save();
                return removed;
            }
        }

        public void TouchWhitelistedGame(string exeName, string? windowTitle)
        {
            var key = NormalizeExe(exeName);
            lock (_lock)
            {
                if (Data.WhitelistedGames.TryGetValue(key, out var entry))
                {
                    entry.LastPlayedUtc = DateTime.UtcNow;
                    if (!string.IsNullOrWhiteSpace(windowTitle))
                        entry.DisplayName = windowTitle.Trim();
                    Save();
                }
            }
        }

        public EffectiveDspSettings ResolveEffectiveDsp(string? activeExe)
        {
            lock (_lock)
            {
                WhitelistedGameEntry? game = null;
                var key = NormalizeExe(activeExe);
                if (!string.IsNullOrWhiteSpace(key))
                    Data.WhitelistedGames.TryGetValue(key, out game);

                var presetId = EnsureValidPresetIdLocked(
                    SessionOverrides.PresetId ?? game?.Overrides.PresetId ?? Data.GlobalDefaults.PresetId);
                var preset = Data.Presets[presetId];

                var sens = SessionOverrides.Sensitivity ?? game?.Overrides.Sensitivity ?? Data.GlobalDefaults.Sensitivity ?? SensitivityLevel.Medium;
                var dens = SessionOverrides.Density ?? game?.Overrides.Density ?? Data.GlobalDefaults.Density ?? HapticDensity.Balanced;

                float sensShift = GetSensitivityShift(sens);
                float densScale = GetDensityScale(dens);

                int? lMinOv   = SessionOverrides.LightMinHz     ?? game?.Overrides.LightMinHz     ?? Data.GlobalDefaults.LightMinHz;
                int? lMaxOv   = SessionOverrides.LightMaxHz     ?? game?.Overrides.LightMaxHz     ?? Data.GlobalDefaults.LightMaxHz;
                float? lThrOv = SessionOverrides.LightThreshold ?? game?.Overrides.LightThreshold ?? Data.GlobalDefaults.LightThreshold;

                int? hMinOv   = SessionOverrides.HeavyMinHz     ?? game?.Overrides.HeavyMinHz     ?? Data.GlobalDefaults.HeavyMinHz;
                int? hMaxOv   = SessionOverrides.HeavyMaxHz     ?? game?.Overrides.HeavyMaxHz     ?? Data.GlobalDefaults.HeavyMaxHz;
                float? hThrOv = SessionOverrides.HeavyThreshold ?? game?.Overrides.HeavyThreshold ?? Data.GlobalDefaults.HeavyThreshold;

                float? spkOv  = SessionOverrides.SpikeRatio     ?? game?.Overrides.SpikeRatio     ?? Data.GlobalDefaults.SpikeRatio;
                float? armOv  = SessionOverrides.ReArmDrop      ?? game?.Overrides.ReArmDrop      ?? Data.GlobalDefaults.ReArmDrop;
                int? cdOv     = SessionOverrides.CooldownMs     ?? game?.Overrides.CooldownMs     ?? Data.GlobalDefaults.CooldownMs;
                string? lwOv  = SessionOverrides.LightWaveform  ?? game?.Overrides.LightWaveform  ?? Data.GlobalDefaults.LightWaveform;
                string? hwOv  = SessionOverrides.HeavyWaveform  ?? game?.Overrides.HeavyWaveform  ?? Data.GlobalDefaults.HeavyWaveform;

                int lightMin = Math.Clamp(lMinOv ?? preset.LightMinHz, 20, 9000);
                int lightMax = Math.Clamp(lMaxOv ?? preset.LightMaxHz, Math.Min(10000, lightMin + 20), 10000);
                float lightThr = Math.Clamp(lThrOv ?? (preset.LightThreshold + sensShift), 0.05f, 0.95f);

                int heavyMin = Math.Clamp(hMinOv ?? preset.HeavyMinHz, 20, 9000);
                int heavyMax = Math.Clamp(hMaxOv ?? preset.HeavyMaxHz, Math.Min(10000, heavyMin + 20), 10000);
                float heavyThr = Math.Clamp(hThrOv ?? (preset.HeavyThreshold + sensShift), 0.05f, 0.95f);

                return new EffectiveDspSettings
                {
                    PresetId = preset.Id,
                    PresetName = preset.Name,
                    IconKey = preset.IconKey,
                    Sensitivity = sens,
                    Density = dens,
                    LightMinHz = lightMin,
                    LightMaxHz = lightMax,
                    LightThreshold = lightThr,
                    HeavyMinHz = heavyMin,
                    HeavyMaxHz = heavyMax,
                    HeavyThreshold = heavyThr,
                    SpikeRatio = Math.Clamp(spkOv ?? preset.SpikeRatio, 1.02f, 3.00f),
                    ReArmDrop = Math.Clamp(armOv ?? preset.ReArmDrop, 0.08f, 0.50f),
                    CooldownMs = Math.Clamp(cdOv ?? (int)Math.Round(preset.CooldownMs * densScale), 20, 200),
                    LightWaveform = string.IsNullOrWhiteSpace(lwOv) ? preset.LightWaveform : lwOv,
                    HeavyWaveform = string.IsNullOrWhiteSpace(hwOv) ? preset.HeavyWaveform : hwOv,
                    HasAdvancedTweaks =
                        lMinOv.HasValue || lMaxOv.HasValue || lThrOv.HasValue ||
                        hMinOv.HasValue || hMaxOv.HasValue || hThrOv.HasValue ||
                        spkOv.HasValue || armOv.HasValue || cdOv.HasValue ||
                        !string.IsNullOrWhiteSpace(lwOv) || !string.IsNullOrWhiteSpace(hwOv)
                };
            }
        }

        public void SaveCurrentForGame(string? activeExe)
        {
            var key = NormalizeExe(activeExe);
            if (string.IsNullOrWhiteSpace(key)) return;
            lock (_lock)
            {
                if (!Data.WhitelistedGames.TryGetValue(key, out var game))
                    game = AddToWhitelist(key, key);

                var eff = ResolveEffectiveDsp(key);
                game.Overrides.PresetId    = eff.PresetId;
                game.Overrides.Sensitivity = eff.Sensitivity;
                game.Overrides.Density     = eff.Density;

                if (SessionOverrides.LightMinHz.HasValue)     game.Overrides.LightMinHz     = SessionOverrides.LightMinHz;
                if (SessionOverrides.LightMaxHz.HasValue)     game.Overrides.LightMaxHz     = SessionOverrides.LightMaxHz;
                if (SessionOverrides.LightThreshold.HasValue) game.Overrides.LightThreshold = SessionOverrides.LightThreshold;
                if (SessionOverrides.HeavyMinHz.HasValue)     game.Overrides.HeavyMinHz     = SessionOverrides.HeavyMinHz;
                if (SessionOverrides.HeavyMaxHz.HasValue)     game.Overrides.HeavyMaxHz     = SessionOverrides.HeavyMaxHz;
                if (SessionOverrides.HeavyThreshold.HasValue) game.Overrides.HeavyThreshold = SessionOverrides.HeavyThreshold;
                if (SessionOverrides.SpikeRatio.HasValue)     game.Overrides.SpikeRatio     = SessionOverrides.SpikeRatio;
                if (SessionOverrides.ReArmDrop.HasValue)      game.Overrides.ReArmDrop      = SessionOverrides.ReArmDrop;
                if (SessionOverrides.CooldownMs.HasValue)     game.Overrides.CooldownMs     = SessionOverrides.CooldownMs;
                if (!string.IsNullOrWhiteSpace(SessionOverrides.LightWaveform)) game.Overrides.LightWaveform = SessionOverrides.LightWaveform;
                if (!string.IsNullOrWhiteSpace(SessionOverrides.HeavyWaveform)) game.Overrides.HeavyWaveform = SessionOverrides.HeavyWaveform;

                ClearSessionOverrides();
                Save();
            }
        }

        public void SaveCurrentAsDefault(string? activeExe)
        {
            lock (_lock)
            {
                var eff = ResolveEffectiveDsp(activeExe);
                Data.GlobalDefaults.PresetId    = eff.PresetId;
                Data.GlobalDefaults.Sensitivity = eff.Sensitivity;
                Data.GlobalDefaults.Density     = eff.Density;
                ClearSessionOverrides();
                Save();
            }
        }

        public void ClearGameSettings(string? activeExe)
        {
            var key = NormalizeExe(activeExe);
            lock (_lock)
            {
                if (!string.IsNullOrWhiteSpace(key) && Data.WhitelistedGames.TryGetValue(key, out var game))
                {
                    game.Overrides = new HapticConfig();
                }
                ClearSessionOverrides();
                Save();
            }
        }

        public void ClearTweaks(string? scopeExe)
        {
            lock (_lock)
            {
                if (string.IsNullOrWhiteSpace(scopeExe) || scopeExe == "__global__")
                {
                    Data.GlobalDefaults.ClearAdvancedTweaks();
                }
                else
                {
                    var key = NormalizeExe(scopeExe);
                    if (Data.WhitelistedGames.TryGetValue(key, out var game))
                        game.Overrides.ClearAdvancedTweaks();
                }
                Save();
            }
        }

        public void ClearSessionOverrides()
        {
            SessionOverrides.PresetId = null;
            SessionOverrides.Sensitivity = null;
            SessionOverrides.Density = null;
            SessionOverrides.ClearAdvancedTweaks();
        }
    }
}
