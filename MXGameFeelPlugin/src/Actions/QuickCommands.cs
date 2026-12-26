using System;
using Loupedeck.MXGameFeelPlugin.Settings;

namespace Loupedeck.MXGameFeelPlugin.Actions
{
    public class ToggleMuteCommand : PluginDynamicCommand
    {
        public ToggleMuteCommand() : base("Mute / Unmute Haptics", "Toggle MX Game Feel haptics on or off", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            p.Store.Data.IsMuted = !p.Store.Data.IsMuted;
            p.Store.Save();
            if (!p.Store.Data.IsMuted) p.RaiseRawEvent("game_impact_light");
        }
    }

    public class CycleSensitivityCommand : PluginDynamicCommand
    {
        public CycleSensitivityCommand() : base("Cycle Sensitivity (Session)", "Temporarily cycle Low/Medium/High sensitivity", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var cur = p.Store.ResolveEffective(p.ActiveGameExe).Sensitivity ?? SensitivityLevel.Medium;
            p.Store.SessionOverrides.Sensitivity = (SensitivityLevel)(((int)cur + 1) % 3);
            p.RaiseRawEvent("game_impact_light");
        }
    }

    public class CycleProfileCommand : PluginDynamicCommand
    {
        public CycleProfileCommand() : base("Cycle Haptic Profile (Session)", "Temporarily cycle Balanced/FPS/Racing/RPG/Subtle", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var cur = p.Store.ResolveEffective(p.ActiveGameExe).Profile ?? HapticProfile.Balanced;
            p.Store.SessionOverrides.Profile = (HapticProfile)(((int)cur + 1) % 5);
            p.RaiseRawEvent("game_state_clunk");
        }
    }

    public class CycleEngineModeCommand : PluginDynamicCommand
    {
        public CycleEngineModeCommand() : base("Cycle Engine Mode (Session)", "Temporarily cycle Auto/TelemetryOnly/AudioOnly", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var cur = p.Store.ResolveEffective(p.ActiveGameExe).Engine ?? EngineMode.Auto;
            p.Store.SessionOverrides.Engine = (EngineMode)(((int)cur + 1) % 3);
            p.RaiseRawEvent("game_state_clunk");
        }
    }

    public class CycleDensityCommand : PluginDynamicCommand
    {
        public CycleDensityCommand() : base("Cycle Haptic Density (Session)", "Temporarily cycle Crisp/Balanced/Dense cooldown", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var cur = p.Store.ResolveEffective(p.ActiveGameExe).Density ?? HapticDensity.Balanced;
            p.Store.SessionOverrides.Density = (HapticDensity)(((int)cur + 1) % 3);
            p.RaiseRawEvent("game_impact_light");
        }
    }

    public class SaveForGameCommand : PluginDynamicCommand
    {
        public SaveForGameCommand() : base("Save Current Settings for Game", "Persist active quick-toggle overrides to the current game", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            p.Store.SaveCurrentForGame(p.ActiveGameExe);
            p.RaiseRawEvent("game_state_clunk");
        }
    }

    public class SaveAsDefaultCommand : PluginDynamicCommand
    {
        public SaveAsDefaultCommand() : base("Save Current Settings as Default", "Persist active settings as global defaults for all games", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            p.Store.SaveCurrentAsDefault(p.ActiveGameExe);
            p.RaiseRawEvent("game_state_clunk");
        }
    }

    public class ClearGameSettingsCommand : PluginDynamicCommand
    {
        public ClearGameSettingsCommand() : base("Clear Game Settings", "Reset the active game to inherit global defaults", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            p.Store.ClearGameSettings(p.ActiveGameExe);
            p.RaiseRawEvent("game_impact_light");
        }
    }

    public class IgnoreCurrentAppCommand : PluginDynamicCommand
    {
        public IgnoreCurrentAppCommand() : base("Ignore Current App", "Add the focused app's .exe to the blacklist", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            var p = (MXGameFeelPlugin)Plugin;
            var exe = p.LastFocusedExe;
            if (p.Store.BlacklistExe(exe))
            {
                p.StopAudioCapture();
                p.RaiseRawEvent("game_impact_light");
            }
        }
    }

    public class OpenSettingsUiCommand : PluginDynamicCommand
    {
        public OpenSettingsUiCommand() : base("Open MX Game Feel Settings", "Open the local browser settings and test pulse page", "MX Game Feel") { }
        protected override void RunCommand(string actionParameter)
        {
            ((MXGameFeelPlugin)Plugin).SettingsServer.OpenInBrowser();
        }
    }
}
