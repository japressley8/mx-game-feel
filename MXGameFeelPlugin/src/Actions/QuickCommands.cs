using System;
using System.Collections.Concurrent;
using System.IO;
using Loupedeck.MXGameFeelPlugin.Settings;

namespace Loupedeck.MXGameFeelPlugin.Actions
{
    public abstract class IconCommandBase : PluginDynamicCommand
    {
        private static readonly ConcurrentDictionary<string, BitmapImage?> IconCache = new();
        private readonly string _fallbackIcon;
        private bool _subscribed;

        protected IconCommandBase(string displayName, string description, string fallbackIcon)
            : base(displayName, description, "MX Game Feel")
        {
            _fallbackIcon = fallbackIcon;
        }

        protected virtual string GetIconName(MXGameFeelPlugin plugin) => _fallbackIcon;

        private static BitmapImage? LoadEmbeddedIcon(string iconName)
        {
            return IconCache.GetOrAdd(iconName, name =>
            {
                var asm = typeof(MXGameFeelPlugin).Assembly;
                string suffix = $".{name}.png";
                string? resName = Array.Find(
                    asm.GetManifestResourceNames(),
                    r => r.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
                if (resName == null) return null;

                using var stream = asm.GetManifestResourceStream(resName);
                if (stream == null) return null;

                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                return BitmapImage.FromArray(ms.ToArray());
            });
        }

        protected override BitmapImage GetCommandImage(string actionParameter, PluginImageSize imageSize)
        {
            string iconName = _fallbackIcon;
            if (this.Plugin is MXGameFeelPlugin p)
            {
                if (!_subscribed)
                {
                    _subscribed = true;
                    p.UiStateChanged += () => this.ActionImageChanged();
                }
                iconName = GetIconName(p);
            }

            var img = LoadEmbeddedIcon(iconName);
            if (img != null) return img;

            return base.GetCommandImage(actionParameter, imageSize);
        }
    }

    public class ToggleMuteCommand : IconCommandBase
    {
        public ToggleMuteCommand() : base("Mute", "Toggle MX Game Feel haptics on or off", "mute_on") { }

        protected override string GetIconName(MXGameFeelPlugin p) =>
            p.Store.Data.IsMuted ? "mute_off" : "mute_on";

        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            string prev = p.Store.Data.IsMuted ? "Muted" : "On";
            p.Store.Data.IsMuted = !p.Store.Data.IsMuted;
            string next = p.Store.Data.IsMuted ? "Muted" : "On";
            p.Store.Save();
            this.ActionImageChanged();
            p.NotifyStateChanged();
            p.Toast.Show($"Haptics: {prev} → {next}");
            if (!p.Store.Data.IsMuted) p.RaiseRawEvent("game_impact_light");
        }
    }

    public class CycleSensitivityCommand : IconCommandBase
    {
        public CycleSensitivityCommand() : base("Sensitivity", "Cycle Low / Medium / High audio sensitivity", "sens_med") { }

        protected override string GetIconName(MXGameFeelPlugin p) =>
            p.Store.ResolveEffectiveDsp(p.ActiveGameExe).Sensitivity switch
            {
                SensitivityLevel.Low  => "sens_low",
                SensitivityLevel.High => "sens_high",
                _                     => "sens_med"
            };

        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var prev = p.Store.ResolveEffectiveDsp(p.ActiveGameExe).Sensitivity;
            var next = (SensitivityLevel)(((int)prev + 1) % 3);
            p.Store.SessionOverrides.Sensitivity = next;
            this.ActionImageChanged();
            p.NotifyStateChanged();
            p.Toast.Show($"Sensitivity: {prev} → {next}");
            p.RaiseRawEvent("game_impact_light");
        }
    }

    public class CycleProfileCommand : IconCommandBase
    {
        public CycleProfileCommand() : base("Profile", "Cycle built-in and custom haptic presets", "prof_balanced") { }

        protected override string GetIconName(MXGameFeelPlugin p) =>
            p.Store.ResolveEffectiveDsp(p.ActiveGameExe).IconKey.ToLowerInvariant() switch
            {
                "fps"    => "prof_fps",
                "racing" => "prof_racing",
                "rpg"    => "prof_rpg",
                "subtle" => "prof_subtle",
                _        => "prof_balanced"
            };

        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var presets = p.Store.GetOrderedPresets();
            if (presets.Count == 0) return;

            var cur = p.Store.ResolveEffectiveDsp(p.ActiveGameExe);
            int idx = presets.FindIndex(x => string.Equals(x.Id, cur.PresetId, StringComparison.OrdinalIgnoreCase));
            var next = presets[(idx + 1) % presets.Count];

            p.Store.SessionOverrides.PresetId = next.Id;
            this.ActionImageChanged();
            p.NotifyStateChanged();
            p.Toast.Show($"Preset: {cur.PresetName} → {next.Name}");
            p.RaiseRawEvent("game_state_clunk");
        }
    }

    public class CycleDensityCommand : IconCommandBase
    {
        public CycleDensityCommand() : base("Density", "Cycle Crisp / Balanced / Dense cooldown", "dens_balanced") { }

        protected override string GetIconName(MXGameFeelPlugin p) =>
            p.Store.ResolveEffectiveDsp(p.ActiveGameExe).Density switch
            {
                HapticDensity.Crisp => "dens_crisp",
                HapticDensity.Dense => "dens_dense",
                _                   => "dens_balanced"
            };

        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var prev = p.Store.ResolveEffectiveDsp(p.ActiveGameExe).Density;
            var next = (HapticDensity)(((int)prev + 1) % 3);
            p.Store.SessionOverrides.Density = next;
            this.ActionImageChanged();
            p.NotifyStateChanged();
            p.Toast.Show($"Density: {prev} → {next}");
            p.RaiseRawEvent("game_impact_light");
        }
    }

    public class SaveForGameCommand : IconCommandBase
    {
        public SaveForGameCommand() : base("Save Game", "Save current settings to the active whitelisted game", "save_game") { }

        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var game = p.ActiveGameExe;
            if (string.IsNullOrWhiteSpace(game))
            {
                p.Toast.Show("Save Game: Whitelist app first");
                return;
            }
            p.Store.SaveCurrentForGame(game);
            p.NotifyStateChanged();
            p.Toast.Show($"Saved profile → {game}");
            p.RaiseRawEvent("game_state_clunk");
        }
    }

    public class SaveAsDefaultCommand : IconCommandBase
    {
        public SaveAsDefaultCommand() : base("Save Default", "Save current settings as global default", "save_default") { }

        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            p.Store.SaveCurrentAsDefault(p.ActiveGameExe);
            p.NotifyStateChanged();
            p.Toast.Show("Saved → Global Default");
            p.RaiseRawEvent("game_state_clunk");
        }
    }

    public class ClearGameSettingsCommand : IconCommandBase
    {
        public ClearGameSettingsCommand() : base("Clear Game", "Reset active game to global defaults", "clear_game") { }

        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var game = p.ActiveGameExe ?? "Session";
            p.Store.ClearGameSettings(p.ActiveGameExe);
            p.NotifyStateChanged();
            p.Toast.Show($"Reset {game} → Default");
            p.RaiseRawEvent("game_impact_light");
        }
    }

    public class ToggleWhitelistAppCommand : IconCommandBase
    {
        public ToggleWhitelistAppCommand() : base("Whitelist App", "Add or remove the focused app from the haptics whitelist", "whitelist_add") { }

        protected override string GetIconName(MXGameFeelPlugin p) =>
            p.Store.IsWhitelisted(p.LastFocusedExe) ? "whitelist_remove" : "whitelist_add";

        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            p.ToggleWhitelistForFocusedApp();
            this.ActionImageChanged();
        }
    }

    public class OpenSettingsUiCommand : IconCommandBase
    {
        public OpenSettingsUiCommand() : base("Settings", "Open MX Game Feel settings & test pulses", "open_settings") { }

        protected override void RunCommand(string actionParameter)
        {
            ((MXGameFeelPlugin)Plugin).SettingsServer.OpenInBrowser();
        }
    }
}
