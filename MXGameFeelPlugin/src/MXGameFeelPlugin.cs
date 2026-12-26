using System;
using Loupedeck.MXGameFeelPlugin.Engine;
using Loupedeck.MXGameFeelPlugin.Settings;
using Loupedeck.MXGameFeelPlugin.Web;

namespace Loupedeck.MXGameFeelPlugin
{
    public class MXGameFeelPlugin : Plugin
    {
        public override bool UsesApplicationApiOnly => true;
        public override bool HasNoApplication => true;

        public SettingsStore Store { get; private set; } = null!;
        public HapticTestSequencer TestSequencer { get; private set; } = null!;
        public LocalSettingsServer SettingsServer { get; private set; } = null!;

        public string? ActiveGameExe { get; private set; }
        public string? LastFocusedExe { get; private set; }

        private ForegroundWatcher? _watcher;
        private WasapiProcessAudio? _audioEngine;
        private DateTime _lastHapticUtc = DateTime.MinValue;

        public override void Load()
        {
            this.PluginEvents.AddEvent("game_impact_light", "Light Impact", "Subtle hit or feedback");
            this.PluginEvents.AddEvent("game_recoil", "Weapon Recoil", "Crisp shot feedback");
            this.PluginEvents.AddEvent("game_impact_heavy", "Heavy Explosion", "Deep bass impact");
            this.PluginEvents.AddEvent("game_rumble_pulse", "Rumble Pulse", "Sustained rumble tick");
            this.PluginEvents.AddEvent("game_state_clunk", "Mechanical Clunk", "Gear shift or state change");
            this.PluginEvents.AddEvent("game_alert_hit", "Damage Alert", "Shield break or heavy hit");

            Store = new SettingsStore(this.GetPluginDataDirectory());
            TestSequencer = new HapticTestSequencer(RaiseRawEvent);
            SettingsServer = new LocalSettingsServer(this);

            _audioEngine = new WasapiProcessAudio(
                () => Store.ResolveEffective(ActiveGameExe),
                TriggerRateLimitedHaptic);

            _watcher = new ForegroundWatcher();
            _watcher.ActiveAppChanged += OnActiveAppChanged;
            _watcher.Start();
        }

        public override void Unload()
        {
            _watcher?.Dispose();
            _audioEngine?.Dispose();
            SettingsServer?.Dispose();
        }

        private void OnActiveAppChanged(ForegroundAppInfo? app)
        {
            if (app == null) { StopAudioCapture(); return; }

            LastFocusedExe = app.ExeName;

            if (Store.Data.BlacklistedExes.Contains(app.ExeName))
            {
                ActiveGameExe = null;
                StopAudioCapture();
                return;
            }

            // Auto-discover if already known OR running fullscreen/borderless
            bool isKnown = Store.Data.KnownGames.ContainsKey(app.ExeName);
            if (isKnown || app.IsFullscreenLike)
            {
                ActiveGameExe = app.ExeName;
                Store.RegisterOrTouchGame(app.ExeName, app.WindowTitle);
                _audioEngine?.AttachToProcess(app.ProcessId);
            }
            else
            {
                ActiveGameExe = null;
                StopAudioCapture();
            }
        }

        public void StopAudioCapture() => _audioEngine?.Stop();

        public void RaiseRawEvent(string eventName) => this.PluginEvents.RaiseEvent(eventName);

        private void TriggerRateLimitedHaptic(string eventName)
        {
            if (Store.Data.IsMuted) return;

            var eff = Store.ResolveEffective(ActiveGameExe);
            int cooldownMs = eff.Density switch
            {
                HapticDensity.Crisp => 80,
                HapticDensity.Dense => 35,
                _                   => 55
            };

            var now = DateTime.UtcNow;
            if ((now - _lastHapticUtc).TotalMilliseconds < cooldownMs) return;
            _lastHapticUtc = now;

            this.PluginEvents.RaiseEvent(eventName);
        }
    }
}
