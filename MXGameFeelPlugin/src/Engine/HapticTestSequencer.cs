using System;
using System.Threading.Tasks;

namespace Loupedeck.MXGameFeelPlugin.Engine
{
    public sealed class HapticTestSequencer
    {
        private readonly Action<string> _raiseRawEvent;
        public HapticTestSequencer(Action<string> raiseRawEvent) => _raiseRawEvent = raiseRawEvent;

        public async Task PlayAsync(string presetId)
        {
            (string Evt, int DelayMs)[] steps = presetId switch
            {
                "gunshot"   => new[] { ("game_recoil", 0) },
                "burst"     => new[] { ("game_recoil", 0), ("game_recoil", 75), ("game_recoil", 75) },
                "grenade"   => new[] { ("game_impact_heavy", 0), ("game_rumble_pulse", 45), ("game_impact_heavy", 65), ("game_impact_light", 80) },
                "car_shift" => new[] { ("game_state_clunk", 0), ("game_impact_light", 55) },
                "damage"    => new[] { ("game_alert_hit", 0), ("game_impact_heavy", 90) },
                _           => Array.Empty<(string, int)>()
            };

            foreach (var (evt, delay) in steps)
            {
                if (delay > 0) await Task.Delay(delay);
                _raiseRawEvent(evt);
            }
        }
    }
}
