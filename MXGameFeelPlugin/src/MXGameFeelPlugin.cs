using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Loupedeck.MXGameFeelPlugin.Engine;
using Loupedeck.MXGameFeelPlugin.Settings;
using Loupedeck.MXGameFeelPlugin.Web;

namespace Loupedeck.MXGameFeelPlugin
{
    public record RecentAppEntry(string ExeName, string DisplayName, uint LastPid);
    public record PulseLogEntry(long t, bool h);

    public class MXGameFeelPlugin : Plugin
    {
        public override bool UsesApplicationApiOnly => true;
        public override bool HasNoApplication => true;

        private static readonly HashSet<string> OverlayExes = new(StringComparer.OrdinalIgnoreCase)
        {
            "logioptionsplus_agent", "logioptionsplus_ui", "logioptionsplus_appbroker",
            "logipluginservice", "logioverlay", "logioptionsmgr",
            "shellexperiencehost", "startmenuexperiencehost", "searchhost", "applicationframehost"
        };

        private readonly object _recentLock = new();
        private readonly List<RecentAppEntry> _recentApps = new();

        private readonly object _pulseLock = new();
        private readonly Queue<PulseLogEntry> _recentPulses = new();

        public SettingsStore Store { get; private set; } = null!;
        public HapticTestSequencer TestSequencer { get; private set; } = null!;
        public LocalSettingsServer SettingsServer { get; private set; } = null!;
        public ToastOverlay Toast { get; private set; } = null!;

        public event Action? UiStateChanged;
        public void NotifyStateChanged()
        {
            SyncAudioForActiveApp();
            UiStateChanged?.Invoke();
        }

        public string? ActiveGameExe { get; private set; }
        public ForegroundAppInfo? LastFocusedApp { get; private set; }
        public string? LastFocusedExe => LastFocusedApp?.ExeName;

        public string AudioStatus => _audioEngine?.Status ?? "Not Started";
        public float LastLightLevel => _audioEngine?.LastLightLevel ?? 0f;
        public float LastHeavyLevel => _audioEngine?.LastHeavyLevel ?? 0f;
        public int TriggerCount => _audioEngine?.TriggerCount ?? 0;
        public bool IsLightFlashing => _audioEngine?.IsLightFlashing ?? false;
        public bool IsHeavyFlashing => _audioEngine?.IsHeavyFlashing ?? false;
        public bool IsMusicFiltered => _audioEngine?.IsMusicFiltered ?? false;
        public int[] CopyEqBands() => _audioEngine?.CopyVisualBands() ?? new int[WasapiProcessAudio.BandCount];

        public List<PulseLogEntry> GetRecentPulses(long nowMs)
        {
            lock (_pulseLock)
            {
                while (_recentPulses.Count > 0 && nowMs - _recentPulses.Peek().t > 3500)
                    _recentPulses.Dequeue();
                return _recentPulses.ToList();
            }
        }

        private ForegroundWatcher? _watcher;
        private WasapiProcessAudio? _audioEngine;
        private DateTime _lastLightUtc = DateTime.MinValue;
        private DateTime _lastHeavyUtc = DateTime.MinValue;

        public override void Load()
        {
            this.PluginEvents.AddEvent("game_impact_light", "Light Impact", "Subtle hit or feedback");
            this.PluginEvents.AddEvent("game_recoil", "Weapon Recoil", "Crisp shot feedback");
            this.PluginEvents.AddEvent("game_impact_heavy", "Heavy Explosion", "Deep bass impact");
            this.PluginEvents.AddEvent("game_rumble_pulse", "Rumble Pulse", "Sustained rumble tick");
            this.PluginEvents.AddEvent("game_state_clunk", "Mechanical Clunk", "Gear shift or state change");
            this.PluginEvents.AddEvent("game_state_damp", "Soft Thud", "Damped low-intensity impact");
            this.PluginEvents.AddEvent("game_alert_hit", "Damage Alert", "Shield break or heavy hit");

            Store = new SettingsStore(this.GetPluginDataDirectory());
            TestSequencer = new HapticTestSequencer(RaiseRawEvent);
            SettingsServer = new LocalSettingsServer(this);
            Toast = new ToastOverlay();

            _audioEngine = new WasapiProcessAudio(
                () => Store.ResolveEffectiveDsp(ActiveGameExe),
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
            Toast?.Dispose();
        }

        public List<RecentAppEntry> GetRecentNonWhitelistedApps()
        {
            lock (_recentLock)
            {
                return _recentApps
                    .Where(a => !Store.IsWhitelisted(a.ExeName))
                    .ToList();
            }
        }

        private void RecordRecentApp(ForegroundAppInfo app)
        {
            lock (_recentLock)
            {
                _recentApps.RemoveAll(a => string.Equals(a.ExeName, app.ExeName, StringComparison.OrdinalIgnoreCase));
                var title = string.IsNullOrWhiteSpace(app.WindowTitle) ? app.ExeName : app.WindowTitle;
                _recentApps.Insert(0, new RecentAppEntry(app.ExeName, title, app.ProcessId));
                if (_recentApps.Count > 8) _recentApps.RemoveAt(_recentApps.Count - 1);
            }
        }

        private void OnActiveAppChanged(ForegroundAppInfo? app)
        {
            if (app == null || string.IsNullOrWhiteSpace(app.ExeName)) return;
            if (OverlayExes.Contains(app.ExeName)) return;

            LastFocusedApp = app;
            RecordRecentApp(app);

            if (Store.IsWhitelisted(app.ExeName))
            {
                ActiveGameExe = app.ExeName;
                Store.TouchWhitelistedGame(app.ExeName, app.WindowTitle);
            }
            else
            {
                ActiveGameExe = null;
            }

            NotifyStateChanged();
        }

        private void SyncAudioForActiveApp()
        {
            var app = LastFocusedApp;
            bool isWhitelistedFocused = !string.IsNullOrWhiteSpace(ActiveGameExe)
                                        && app != null
                                        && string.Equals(app.ExeName, ActiveGameExe, StringComparison.OrdinalIgnoreCase);

            if (!isWhitelistedFocused || Store.Data.IsMuted)
            {
                _audioEngine?.Stop();
                return;
            }

            _audioEngine?.AttachToProcess(app!.ProcessId);
        }

        public void ToggleWhitelistForFocusedApp()
        {
            var app = LastFocusedApp;
            if (app == null || string.IsNullOrWhiteSpace(app.ExeName))
            {
                Toast.Show("Whitelist: No app focused");
                return;
            }

            if (Store.IsWhitelisted(app.ExeName))
            {
                Store.RemoveFromWhitelist(app.ExeName);
                ActiveGameExe = null;
                NotifyStateChanged();
                Toast.Show($"Removed → {app.ExeName}");
                RaiseRawEvent("game_impact_light");
            }
            else
            {
                Store.AddToWhitelist(app.ExeName, app.WindowTitle);
                ActiveGameExe = app.ExeName;
                NotifyStateChanged();
                Toast.Show($"Whitelisted → {app.ExeName}");
                RaiseRawEvent("game_state_clunk");
            }
        }

        public void WhitelistAppFromWeb(string? exeName, string? displayName)
        {
            var clean = SettingsStore.NormalizeExe(exeName);
            if (string.IsNullOrWhiteSpace(clean)) return;

            Store.AddToWhitelist(clean, displayName);
            if (LastFocusedApp != null && string.Equals(LastFocusedApp.ExeName, clean, StringComparison.OrdinalIgnoreCase))
            {
                ActiveGameExe = clean;
            }
            NotifyStateChanged();
        }

        public void RemoveWhitelistFromWeb(string? exeName)
        {
            var clean = SettingsStore.NormalizeExe(exeName);
            if (string.IsNullOrWhiteSpace(clean)) return;

            Store.RemoveFromWhitelist(clean);
            if (string.Equals(ActiveGameExe, clean, StringComparison.OrdinalIgnoreCase))
            {
                ActiveGameExe = null;
            }
            NotifyStateChanged();
        }

        public void StopAudioCapture() => _audioEngine?.Stop();

        public void RaiseRawEvent(string eventName) => this.PluginEvents.RaiseEvent(eventName);

        public static string WaveformToEventName(string waveform) => (waveform ?? "").ToLowerInvariant() switch
        {
            "subtle_collision"   => "game_impact_light",
            "sharp_collision"    => "game_recoil",
            "damp_collision"     => "game_impact_heavy",
            "knock"              => "game_rumble_pulse",
            "sharp_state_change" => "game_state_clunk",
            "damp_state_change"  => "game_state_damp",
            "angry_alert"        => "game_alert_hit",
            _                    => "game_recoil"
        };

        private void RaiseDoubleThumpOverdrive()
        {
            this.PluginEvents.RaiseEvent("game_impact_heavy");
            _ = Task.Run(async () =>
            {
                await Task.Delay(35);
                this.PluginEvents.RaiseEvent("game_rumble_pulse");
            });
        }

        public void RaiseRawWaveform(string waveform)
        {
            if (string.Equals(waveform, "overdrive", StringComparison.OrdinalIgnoreCase))
            {
                RaiseDoubleThumpOverdrive();
                return;
            }
            this.PluginEvents.RaiseEvent(WaveformToEventName(waveform));
        }

        private void TriggerRateLimitedHaptic(string waveform, bool isHeavy)
        {
            if (Store.Data.IsMuted) return;

            var dsp = Store.ResolveEffectiveDsp(ActiveGameExe);
            var now = DateTime.UtcNow;

            if (isHeavy)
            {
                if ((now - _lastHeavyUtc).TotalMilliseconds < Math.Max(40, dsp.CooldownMs)) return;
                _lastHeavyUtc = now;
            }
            else
            {
                if ((now - _lastLightUtc).TotalMilliseconds < dsp.CooldownMs) return;
                if ((now - _lastHeavyUtc).TotalMilliseconds < 35) return;
                _lastLightUtc = now;
            }

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            lock (_pulseLock)
            {
                _recentPulses.Enqueue(new PulseLogEntry(nowMs, isHeavy));
                while (_recentPulses.Count > 120) _recentPulses.Dequeue();
            }

            RaiseRawWaveform(waveform);
        }
    }
}
