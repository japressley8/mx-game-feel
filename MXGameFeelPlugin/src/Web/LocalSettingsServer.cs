using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Loupedeck.MXGameFeelPlugin.Settings;

namespace Loupedeck.MXGameFeelPlugin.Web
{
    public sealed class LocalSettingsServer : IDisposable
    {
        private const string UrlPrefix = "http://127.0.0.1:48921/";
        private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

        private readonly MXGameFeelPlugin _plugin;
        private HttpListener? _listener;
        private CancellationTokenSource? _cts;

        public LocalSettingsServer(MXGameFeelPlugin plugin) => _plugin = plugin;

        public void OpenInBrowser()
        {
            EnsureStarted();
            Process.Start(new ProcessStartInfo(UrlPrefix) { UseShellExecute = true });
        }

        private void EnsureStarted()
        {
            if (_listener is { IsListening: true }) return;
            _cts = new CancellationTokenSource();
            _listener = new HttpListener();
            _listener.Prefixes.Add(UrlPrefix);
            _listener.Start();
            Task.Run(() => ServeLoopAsync(_cts.Token));
        }

        private async Task ServeLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener is { IsListening: true })
            {
                try
                {
                    var ctx = await _listener.GetContextAsync();
                    _ = Task.Run(() => HandleRequestAsync(ctx), ct);
                }
                catch { break; }
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            var path = req.Url?.AbsolutePath ?? "/";

            try
            {
                if (path == "/" && req.HttpMethod == "GET")
                {
                    await WriteTextAsync(res, HtmlPage, "text/html; charset=utf-8");
                    return;
                }
                if (path == "/api/eq" && req.HttpMethod == "GET")
                {
                    long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    var eq = new
                    {
                        b = _plugin.CopyEqBands(),
                        l = MathF.Round(_plugin.LastLightLevel, 3),
                        h = MathF.Round(_plugin.LastHeavyLevel, 3),
                        lf = _plugin.IsLightFlashing,
                        hf = _plugin.IsHeavyFlashing,
                        mf = _plugin.IsMusicFiltered,
                        t = _plugin.TriggerCount,
                        st = _plugin.AudioStatus,
                        now = nowMs,
                        p = _plugin.GetRecentPulses(nowMs)
                    };
                    await WriteTextAsync(res, JsonSerializer.Serialize(eq), "application/json");
                    return;
                }
                if (path == "/api/state" && req.HttpMethod == "GET")
                {
                    var activeExe = _plugin.ActiveGameExe;
                    var ordered = _plugin.Store.GetOrderedPresets();
                    var presetDtos = ordered.Select(p => new
                    {
                        p.Id, p.Name, p.Description, p.IconKey, p.IsBuiltIn,
                        p.LightMinHz, p.LightMaxHz, p.LightThreshold,
                        p.HeavyMinHz, p.HeavyMaxHz, p.HeavyThreshold,
                        p.SpikeRatio, p.ReArmDrop, p.CooldownMs,
                        p.LightWaveform, p.HeavyWaveform,
                        isModified = p.IsBuiltIn && _plugin.Store.IsBuiltInModified(p.Id)
                    });

                    var state = new
                    {
                        activeGameExe = activeExe,
                        isMuted = _plugin.Store.Data.IsMuted,
                        lastFocusedExe = _plugin.LastFocusedExe,
                        audioStatus = _plugin.AudioStatus,
                        triggerCount = _plugin.TriggerCount,
                        hasSessionOverrides = _plugin.Store.SessionOverrides.HasAnyOverride,
                        globalDefaults = _plugin.Store.Data.GlobalDefaults,
                        sessionOverrides = _plugin.Store.SessionOverrides,
                        effectiveDsp = _plugin.Store.ResolveEffectiveDsp(activeExe),
                        presets = presetDtos,
                        whitelistedGames = _plugin.Store.Data.WhitelistedGames.Values,
                        recentApps = _plugin.GetRecentNonWhitelistedApps()
                    };
                    await WriteTextAsync(res, JsonSerializer.Serialize(state), "application/json");
                    return;
                }
                if (path == "/api/mute" && req.HttpMethod == "POST")
                {
                    if (bool.TryParse(req.QueryString["muted"], out var muted))
                    {
                        _plugin.Store.Data.IsMuted = muted;
                        _plugin.Store.Save();
                        _plugin.NotifyStateChanged();
                    }
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/test" && req.HttpMethod == "POST")
                {
                    var id = req.QueryString["id"] ?? "gunshot";
                    await _plugin.TestSequencer.PlayAsync(id);
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/test-waveform" && req.HttpMethod == "POST")
                {
                    var wf = req.QueryString["wf"] ?? "sharp_collision";
                    _plugin.RaiseRawWaveform(wf);
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/global/update" && req.HttpMethod == "POST")
                {
                    using var reader = new StreamReader(req.InputStream);
                    var cfg = JsonSerializer.Deserialize<HapticConfig>(await reader.ReadToEndAsync(), JsonOpts);
                    if (cfg != null)
                    {
                        _plugin.Store.UpdateGlobalDefaults(cfg);
                        _plugin.NotifyStateChanged();
                    }
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/session/save-game" && req.HttpMethod == "POST")
                {
                    _plugin.Store.SaveCurrentForGame(_plugin.ActiveGameExe);
                    _plugin.NotifyStateChanged();
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/session/save-default" && req.HttpMethod == "POST")
                {
                    _plugin.Store.SaveCurrentAsDefault(_plugin.ActiveGameExe);
                    _plugin.NotifyStateChanged();
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/session/clear" && req.HttpMethod == "POST")
                {
                    _plugin.Store.ClearSessionOverrides();
                    _plugin.NotifyStateChanged();
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/game/update" && req.HttpMethod == "POST")
                {
                    using var reader = new StreamReader(req.InputStream);
                    var payload = JsonSerializer.Deserialize<GameUpdateDto>(await reader.ReadToEndAsync(), JsonOpts);
                    if (payload != null && _plugin.Store.Data.WhitelistedGames.TryGetValue(payload.ExeName, out var entry))
                    {
                        entry.Overrides = payload.Overrides ?? new HapticConfig();
                        _plugin.Store.Save();
                        _plugin.NotifyStateChanged();
                    }
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/game/clear" && req.HttpMethod == "POST")
                {
                    _plugin.Store.ClearGameSettings(req.QueryString["exe"]);
                    _plugin.NotifyStateChanged();
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/tweaks/clear" && req.HttpMethod == "POST")
                {
                    _plugin.Store.ClearTweaks(req.QueryString["scope"]);
                    _plugin.NotifyStateChanged();
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/presets/save" && req.HttpMethod == "POST")
                {
                    using var reader = new StreamReader(req.InputStream);
                    var preset = JsonSerializer.Deserialize<HapticPreset>(await reader.ReadToEndAsync(), JsonOpts);
                    if (preset != null)
                    {
                        var saved = _plugin.Store.SavePreset(preset);
                        _plugin.NotifyStateChanged();
                        await WriteTextAsync(res, JsonSerializer.Serialize(new { ok = true, preset = saved }), "application/json");
                        return;
                    }
                    await WriteTextAsync(res, "{\"ok\":false}", "application/json");
                    return;
                }
                if (path == "/api/presets/duplicate" && req.HttpMethod == "POST")
                {
                    using var reader = new StreamReader(req.InputStream);
                    var dto = JsonSerializer.Deserialize<DuplicatePresetDto>(await reader.ReadToEndAsync(), JsonOpts);
                    var created = _plugin.Store.DuplicatePreset(dto?.SourceId ?? "balanced", dto?.Name, dto?.Description);
                    _plugin.NotifyStateChanged();
                    await WriteTextAsync(res, JsonSerializer.Serialize(new { ok = true, preset = created }), "application/json");
                    return;
                }
                if (path == "/api/presets/reset" && req.HttpMethod == "POST")
                {
                    var id = req.QueryString["id"] ?? "";
                    _plugin.Store.ResetBuiltInPreset(id);
                    _plugin.NotifyStateChanged();
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/presets/delete" && req.HttpMethod == "POST")
                {
                    var id = req.QueryString["id"] ?? "";
                    _plugin.Store.DeleteCustomPreset(id);
                    _plugin.NotifyStateChanged();
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/whitelist/add" && req.HttpMethod == "POST")
                {
                    _plugin.WhitelistAppFromWeb(req.QueryString["exe"], req.QueryString["title"]);
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/whitelist/remove" && req.HttpMethod == "POST")
                {
                    _plugin.RemoveWhitelistFromWeb(req.QueryString["exe"]);
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }

                res.StatusCode = 404;
                res.Close();
            }
            catch
            {
                res.StatusCode = 500;
                res.Close();
            }
        }

        private static async Task WriteTextAsync(HttpListenerResponse res, string content, string contentType)
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            res.ContentType = contentType;
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes);
            res.Close();
        }

        public void Dispose()
        {
            _cts?.Cancel();
            try { _listener?.Stop(); } catch { }
        }

        private sealed class GameUpdateDto
        {
            public string ExeName { get; set; } = "";
            public HapticConfig? Overrides { get; set; }
        }

        private sealed class DuplicatePresetDto
        {
            public string SourceId { get; set; } = "balanced";
            public string? Name { get; set; }
            public string? Description { get; set; }
        }

        private const string HtmlPage = """"
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width,initial-scale=1"/>
<title>MX Game Feel — 2D EQ Haptics</title>
<script>
  (function(){
    var saved = localStorage.getItem('mx_gf_theme') || 'auto';
    var prefersDark = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
    document.documentElement.setAttribute('data-theme', saved === 'auto' ? (prefersDark ? 'dark' : 'light') : saved);
  })();
</script>
<style>
  :root {
    --bg: #f4f5f7;
    --sidebar: #ffffff;
    --card: #ffffff;
    --surface: #f0f2f5;
    --surface-hover: #e6e9ef;
    --border: #e3e6ec;
    --border-strong: #cfd5df;
    --text: #181a20;
    --muted: #5f6674;
    --subtle: #8991a0;
    --accent: #7b5cff;
    --accent-soft: rgba(123, 92, 255, 0.12);
    --accent-border: rgba(123, 92, 255, 0.36);
    --cyan: #0099d6;
    --cyan-soft: rgba(0, 153, 214, 0.14);
    --amber: #d97706;
    --amber-soft: rgba(217, 119, 6, 0.13);
    --green: #14965a;
    --green-soft: rgba(20, 150, 90, 0.13);
    --rose: #c93347;
    --rose-bg: #fef2f3;
    --rose-border: #f8c9cf;
    --tile-bg: #1b1d24;
    --eq-bg: #12141b;
    --shadow: 0 1px 2px rgba(16, 20, 28, 0.05), 0 4px 16px rgba(16, 20, 28, 0.04);
    --radius: 14px;
  }

  [data-theme="dark"] {
    --bg: #111216;
    --sidebar: #16181f;
    --card: #1b1d25;
    --surface: #232631;
    --surface-hover: #2c303e;
    --border: #2a2e3b;
    --border-strong: #3b4052;
    --text: #f2f4f8;
    --muted: #9aa2b1;
    --subtle: #6e7687;
    --accent: #9b82ff;
    --accent-soft: rgba(155, 130, 255, 0.16);
    --accent-border: rgba(155, 130, 255, 0.44);
    --cyan: #00b8fc;
    --cyan-soft: rgba(0, 184, 252, 0.16);
    --amber: #f59e0b;
    --amber-soft: rgba(245, 158, 11, 0.16);
    --green: #34d399;
    --green-soft: rgba(52, 211, 153, 0.15);
    --rose: #ff7b89;
    --rose-bg: rgba(201, 51, 71, 0.14);
    --rose-border: rgba(255, 123, 137, 0.34);
    --tile-bg: #1b1d24;
    --eq-bg: #0e1016;
    --shadow: 0 2px 10px rgba(0, 0, 0, 0.30);
  }

  * { box-sizing: border-box; }
  html, body { margin: 0; padding: 0; height: 100%; background: var(--bg); color: var(--text); font-family: 'Segoe UI', system-ui, -apple-system, sans-serif; -webkit-font-smoothing: antialiased; }

  .app { display: grid; grid-template-columns: 248px 1fr; min-height: 100vh; }
  @media (max-width: 860px) { .app { grid-template-columns: 1fr; } .sidebar { border-right: none; border-bottom: 1px solid var(--border); } }

  .sidebar { background: var(--sidebar); border-right: 1px solid var(--border); padding: 20px 14px; display: flex; flex-direction: column; gap: 18px; position: sticky; top: 0; height: 100vh; }
  @media (max-width: 860px) { .sidebar { position: static; height: auto; } }

  .brand { display: flex; align-items: center; gap: 12px; padding: 4px 8px; }
  .brand-tile { width: 40px; height: 40px; border-radius: 50%; background: var(--tile-bg); display: grid; place-items: center; flex-shrink: 0; border: 1px solid rgba(255,255,255,0.08); }
  .brand-tile svg { width: 22px; height: 22px; stroke: #ffffff; fill: none; stroke-width: 1.75; stroke-linecap: round; stroke-linejoin: round; }
  .brand-title { font-size: 15px; font-weight: 700; letter-spacing: -0.01em; line-height: 1.2; }
  .brand-sub { font-size: 11.5px; color: var(--muted); }

  .nav { display: flex; flex-direction: column; gap: 4px; }
  .nav-btn { display: flex; align-items: center; gap: 10px; width: 100%; padding: 10px 12px; border: none; border-radius: 10px; background: transparent; color: var(--muted); font-size: 13.5px; font-weight: 600; cursor: pointer; text-align: left; transition: background 120ms, color 120ms; }
  .nav-btn:hover { background: var(--surface); color: var(--text); }
  .nav-btn.active { background: var(--accent-soft); color: var(--accent); }
  .nav-btn svg { width: 18px; height: 18px; stroke: currentColor; fill: none; stroke-width: 1.85; stroke-linecap: round; stroke-linejoin: round; flex-shrink: 0; }

  .sidebar-footer { margin-top: auto; display: flex; flex-direction: column; gap: 12px; padding-top: 14px; border-top: 1px solid var(--border); }
  .footer-card { background: var(--surface); border: 1px solid var(--border); border-radius: 12px; padding: 11px 12px; }
  .switch-row { display: flex; align-items: center; justify-content: space-between; gap: 10px; }
  .switch-label { font-size: 13px; font-weight: 600; }
  .switch-sub { font-size: 11px; color: var(--muted); margin-top: 2px; }

  .switch { position: relative; width: 42px; height: 24px; flex-shrink: 0; }
  .switch input { opacity: 0; width: 0; height: 0; }
  .slider { position: absolute; inset: 0; background: var(--border-strong); border-radius: 999px; cursor: pointer; transition: 160ms; }
  .slider:before { content: ""; position: absolute; width: 18px; height: 18px; left: 3px; top: 3px; border-radius: 50%; background: #ffffff; transition: 160ms; box-shadow: 0 1px 3px rgba(0,0,0,0.25); }
  .switch input:checked + .slider { background: var(--accent); }
  .switch input:checked + .slider:before { transform: translateX(18px); }

  .theme-seg { display: grid; grid-template-columns: repeat(3, 1fr); gap: 4px; background: var(--surface); padding: 4px; border-radius: 10px; border: 1px solid var(--border); }
  .theme-btn { border: none; background: transparent; color: var(--muted); font-size: 11.5px; font-weight: 600; padding: 6px 4px; border-radius: 7px; cursor: pointer; transition: 120ms; }
  .theme-btn.active { background: var(--card); color: var(--text); box-shadow: 0 1px 3px rgba(0,0,0,0.12); }
  .theme-caption { font-size: 11px; color: var(--muted); margin-bottom: 6px; font-weight: 600; letter-spacing: 0.03em; text-transform: uppercase; }

  .main { padding: 24px 32px 54px; max-width: 1100px; width: 100%; }
  @media (max-width: 860px) { .main { padding: 18px 16px 36px; } }

  .banner { display: none; align-items: center; justify-content: space-between; gap: 14px; padding: 12px 16px; border-radius: 12px; margin-bottom: 16px; font-size: 13px; border: 1px solid transparent; flex-wrap: wrap; }
  .banner.show { display: flex; }
  .banner-rose { background: var(--rose-bg); border-color: var(--rose-border); color: var(--rose); }
  .banner-accent { background: var(--accent-soft); border-color: var(--accent-border); color: var(--text); }
  .banner-left { display: flex; align-items: center; gap: 10px; }
  .banner-actions { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }

  .profile-bar { background: var(--card); border: 1px solid var(--border); border-radius: var(--radius); padding: 12px 16px; margin-bottom: 16px; box-shadow: var(--shadow); }
  .profile-bar-top { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin-bottom: 10px; flex-wrap: wrap; }
  .profile-bar-label { font-size: 11.5px; font-weight: 700; text-transform: uppercase; letter-spacing: 0.05em; color: var(--muted); }
  .profile-pills { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }

  .pill { display: inline-flex; align-items: center; gap: 7px; padding: 7px 13px; border-radius: 999px; border: 1px solid var(--border); background: var(--surface); color: var(--text); font-size: 13px; font-weight: 600; cursor: pointer; transition: 120ms; }
  .pill:hover { background: var(--surface-hover); }
  .pill.active { background: var(--text); color: var(--card); border-color: var(--text); }
  .pill-add { background: transparent; border: 1.5px dashed var(--accent-border); color: var(--accent); }
  .pill-add:hover { background: var(--accent-soft); border-style: solid; }
  .live-dot { width: 7px; height: 7px; border-radius: 50%; background: var(--green); box-shadow: 0 0 0 3px var(--green-soft); }

  .scope-bar { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin-top: 12px; padding-top: 12px; border-top: 1px solid var(--border); flex-wrap: wrap; }
  .scope-info { font-size: 13px; color: var(--muted); }
  .scope-info strong { color: var(--text); }

  .section-title { font-size: 20px; font-weight: 700; letter-spacing: -0.02em; margin: 0 0 4px 0; }
  .section-sub { font-size: 13px; color: var(--muted); margin: 0 0 16px 0; }

  .grid-3 { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 14px; margin-bottom: 16px; }
  @media (max-width: 900px) { .grid-3 { grid-template-columns: 1fr; } }

  .card { background: var(--card); border: 1px solid var(--border); border-radius: var(--radius); padding: 18px 20px; box-shadow: var(--shadow); margin-bottom: 16px; }
  .grid-3 .card { margin-bottom: 0; padding: 15px 16px; }

  .card-info-blurb { background: var(--cyan-soft); border-color: rgba(0, 184, 252, 0.28); display: flex; flex-direction: column; justify-content: space-between; }
  .blurb-body { font-size: 12px; line-height: 1.5; color: var(--text); }
  .blurb-path { display: inline-block; margin-top: 6px; padding: 3px 8px; border-radius: 7px; background: var(--card); border: 1px solid var(--border); font-size: 11px; font-weight: 700; color: var(--text); }

  .card-head { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; margin-bottom: 12px; flex-wrap: wrap; }
  .card-title-wrap { display: flex; align-items: center; gap: 11px; }
  .icon-tile { width: 36px; height: 36px; border-radius: 50%; background: var(--tile-bg); display: grid; place-items: center; flex-shrink: 0; }
  .icon-tile svg { width: 20px; height: 20px; stroke: #ffffff; fill: none; stroke-width: 1.75; stroke-linecap: round; stroke-linejoin: round; }
  .card-title { font-size: 14.5px; font-weight: 700; line-height: 1.25; }
  .card-desc { font-size: 12px; color: var(--muted); margin-top: 2px; }

  .badge { display: inline-flex; align-items: center; gap: 5px; padding: 3px 9px; border-radius: 999px; font-size: 11px; font-weight: 600; background: var(--surface); color: var(--muted); border: 1px solid var(--border); white-space: nowrap; }
  .badge-custom { background: var(--accent-soft); color: var(--accent); border-color: var(--accent-border); cursor: pointer; }
  .badge-custom:hover { filter: brightness(0.95); }
  .badge-ok { background: var(--green-soft); color: var(--green); border-color: transparent; }
  .badge-amber { background: var(--amber-soft); color: var(--amber); border-color: transparent; }
  .badge-cyan { background: var(--cyan-soft); color: var(--cyan); border-color: transparent; }

  /* Preset Cards */
  .preset-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(168px, 1fr)); gap: 10px; }
  .preset-card { display: flex; flex-direction: column; gap: 8px; padding: 13px; border-radius: 12px; border: 1.5px solid var(--border); background: var(--surface); color: var(--text); cursor: pointer; text-align: left; transition: 130ms; }
  .preset-card:hover { border-color: var(--border-strong); background: var(--surface-hover); }
  .preset-card.active { border-color: var(--accent); background: var(--accent-soft); }
  .preset-card-top { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
  .preset-name { font-size: 13.5px; font-weight: 700; line-height: 1.2; }
  .preset-role { font-size: 11px; color: var(--muted); line-height: 1.3; min-height: 28px; }

  .dna-rows { display: flex; flex-direction: column; gap: 4px; margin-top: 2px; }
  .dna-row { display: grid; grid-template-columns: 44px 1fr; align-items: center; gap: 6px; font-size: 10px; color: var(--muted); font-weight: 600; }
  .dna-track { height: 5px; border-radius: 999px; background: var(--border); overflow: hidden; }
  .dna-fill { height: 100%; border-radius: 999px; background: var(--cyan); }
  .dna-fill.pace { background: var(--accent); }

  .preset-new { align-items: center; justify-content: center; text-align: center; border-style: dashed; border-color: var(--accent-border); background: transparent; color: var(--accent); min-height: 146px; }
  .preset-new:hover { background: var(--accent-soft); border-style: solid; }

  .preset-toolbar { display: flex; align-items: center; justify-content: space-between; gap: 10px; margin-top: 12px; padding-top: 12px; border-top: 1px solid var(--border); flex-wrap: wrap; }

  /* HERO 2D EQ CARD */
  .eq-hero { border-color: var(--accent-border); }
  .eq-controls { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .mini-seg { display: inline-flex; gap: 3px; background: var(--surface); padding: 3px; border-radius: 9px; border: 1px solid var(--border); }
  .mini-seg-btn { border: none; background: transparent; color: var(--muted); font-size: 11.5px; font-weight: 600; padding: 5px 9px; border-radius: 6px; cursor: pointer; transition: 120ms; }
  .mini-seg-btn.active { background: var(--card); color: var(--text); box-shadow: 0 1px 3px rgba(0,0,0,0.14); }

  .eq-stage { position: relative; border-radius: 12px; background: var(--eq-bg); border: 1.5px solid var(--border-strong); overflow: hidden; user-select: none; touch-action: none; }
  #eq-canvas { display: block; width: 100%; height: 245px; }
  .eq-drag-badge { position: absolute; top: 10px; right: 12px; padding: 4px 10px; border-radius: 8px; background: rgba(15, 17, 24, 0.86); border: 1px solid rgba(255,255,255,0.14); color: #f4f6fa; font-size: 11.5px; font-weight: 700; pointer-events: none; opacity: 0; transition: opacity 100ms; }
  .eq-drag-badge.show { opacity: 1; }

  .timeline-wrap { margin-top: 10px; background: var(--eq-bg); border: 1px solid var(--border); border-radius: 10px; padding: 7px 12px; display: flex; align-items: center; gap: 12px; }
  .timeline-label { font-size: 10.5px; font-weight: 700; text-transform: uppercase; letter-spacing: 0.05em; color: #9aa2b1; white-space: nowrap; }
  #timeline-canvas { display: block; flex: 1; height: 26px; width: 100%; }

  .zone-footer { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin-top: 12px; flex-wrap: wrap; }
  .flash-row { display: flex; align-items: center; gap: 7px; flex-wrap: wrap; }
  .flash-pill { padding: 4px 10px; border-radius: 999px; font-size: 11px; font-weight: 700; letter-spacing: 0.04em; background: var(--surface); color: var(--subtle); border: 1px solid var(--border); transition: 80ms; }
  .flash-pill.lit-light { background: var(--cyan); color: #09131a; border-color: var(--cyan); box-shadow: 0 0 12px rgba(0, 184, 252, 0.48); }
  .flash-pill.lit-heavy { background: var(--accent); color: #ffffff; border-color: var(--accent); box-shadow: 0 0 12px rgba(155, 130, 255, 0.48); }
  .flash-pill.lit-filter { background: var(--amber); color: #1a1102; border-color: var(--amber); }

  .recipe-chips { display: flex; align-items: center; gap: 7px; flex-wrap: wrap; }
  .chip { padding: 4px 9px; border-radius: 8px; background: var(--surface); border: 1px solid var(--border); font-size: 11.5px; color: var(--muted); font-weight: 600; }
  .chip strong { color: var(--text); }

  /* Segmented Controls */
  .seg { display: grid; gap: 5px; background: var(--surface); padding: 4px; border-radius: 10px; border: 1px solid var(--border); }
  .seg-3 { grid-template-columns: repeat(3, 1fr); }
  .seg-btn { border: none; background: transparent; color: var(--muted); font-size: 12px; font-weight: 600; padding: 7px 4px; border-radius: 7px; cursor: pointer; transition: 120ms; }
  .seg-btn:hover { color: var(--text); }
  .seg-btn.active { background: var(--card); color: var(--text); box-shadow: 0 1px 4px rgba(0,0,0,0.12); }

  /* Collapsible Advanced Drawer */
  .drawer-toggle { width: 100%; display: flex; align-items: center; justify-content: space-between; gap: 12px; background: transparent; border: none; color: var(--text); padding: 0; cursor: pointer; text-align: left; }
  .drawer-chevron { font-size: 14px; color: var(--muted); transition: transform 160ms; }
  .drawer-open .drawer-chevron { transform: rotate(180deg); }
  .drawer-body { display: none; margin-top: 16px; padding-top: 16px; border-top: 1px solid var(--border); }
  .drawer-open .drawer-body { display: block; }

  .adv-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 14px; margin-bottom: 14px; }
  @media (max-width: 780px) { .adv-grid { grid-template-columns: 1fr; } }
  .adv-box { background: var(--surface); border: 1px solid var(--border); border-radius: 12px; padding: 13px 14px; }
  .adv-top { display: flex; align-items: center; justify-content: space-between; gap: 8px; margin-bottom: 4px; }
  .adv-label { font-size: 12.5px; font-weight: 700; }
  .adv-val { font-size: 12.5px; font-weight: 700; color: var(--accent); }
  .adv-hint { font-size: 11px; color: var(--muted); margin-bottom: 10px; line-height: 1.35; }
  input[type="range"] { width: 100%; accent-color: var(--accent); cursor: pointer; }
  .range-ends { display: flex; justify-content: space-between; font-size: 10.5px; color: var(--subtle); margin-top: 3px; }

  .wf-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 14px; margin-bottom: 14px; }
  @media (max-width: 680px) { .wf-grid { grid-template-columns: 1fr; } }
  .wf-row { display: flex; gap: 8px; align-items: center; margin-top: 8px; }
  select { flex: 1; background: var(--card); color: var(--text); border: 1px solid var(--border-strong); border-radius: 9px; padding: 8px 10px; font-size: 12.5px; font-weight: 600; outline: none; }
  select:focus { border-color: var(--accent); }

  .btn { display: inline-flex; align-items: center; justify-content: center; gap: 6px; padding: 7px 13px; border-radius: 9px; border: 1px solid transparent; font-size: 12.5px; font-weight: 600; cursor: pointer; transition: 120ms; }
  .btn-primary { background: var(--accent); color: #ffffff; }
  .btn-primary:hover { filter: brightness(1.06); }
  .btn-sec { background: var(--surface); color: var(--text); border-color: var(--border); }
  .btn-sec:hover { background: var(--surface-hover); }
  .btn-danger { background: var(--rose-bg); color: var(--rose); border-color: var(--rose-border); }
  .btn-danger:hover { filter: brightness(0.96); }

  /* Test Studio */
  .studio-grid { display: grid; grid-template-columns: 280px 1fr; gap: 18px; align-items: stretch; }
  @media (max-width: 780px) { .studio-grid { grid-template-columns: 1fr; } }
  .mouse-stage { background: var(--surface); border: 1px solid var(--border); border-radius: 14px; display: flex; flex-direction: column; align-items: center; justify-content: center; padding: 24px; position: relative; overflow: hidden; min-height: 280px; }
  .ripple { position: absolute; width: 46px; height: 46px; border-radius: 50%; border: 2.5px solid var(--accent); opacity: 0; pointer-events: none; }
  .ripple.fire { animation: rippleOut 520ms cubic-bezier(0.16, 1, 0.3, 1); }
  @keyframes rippleOut { 0% { transform: scale(0.5); opacity: 0.9; } 100% { transform: scale(4.2); opacity: 0; } }
  .pulse-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px; }
  @media (max-width: 560px) { .pulse-grid { grid-template-columns: 1fr; } }
  .pulse-btn { display: flex; flex-direction: column; align-items: flex-start; gap: 4px; padding: 14px 16px; border-radius: 12px; border: 1px solid var(--border); background: var(--surface); color: var(--text); cursor: pointer; text-align: left; transition: 120ms; }
  .pulse-btn:hover { border-color: var(--accent); background: var(--accent-soft); }
  .pulse-btn strong { font-size: 13.5px; }
  .pulse-btn span { font-size: 12px; color: var(--muted); }

  /* Diagnostics */
  .stat-row { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; margin-top: 12px; }
  @media (max-width: 680px) { .stat-row { grid-template-columns: repeat(2, 1fr); } }
  .stat-box { background: var(--surface); border: 1px solid var(--border); border-radius: 10px; padding: 10px 12px; }
  .stat-k { font-size: 11px; color: var(--muted); text-transform: uppercase; letter-spacing: 0.04em; font-weight: 600; }
  .stat-v { font-size: 15px; font-weight: 700; margin-top: 4px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }

  .ring-preview-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(112px, 1fr)); gap: 12px; margin-top: 12px; }
  .ring-item { display: flex; flex-direction: column; align-items: center; gap: 7px; padding: 12px 8px; background: var(--surface); border: 1px solid var(--border); border-radius: 12px; font-size: 11.5px; font-weight: 600; color: var(--muted); text-align: center; }

  /* Modals */
  .modal-backdrop { position: fixed; inset: 0; background: rgba(10, 12, 18, 0.56); backdrop-filter: blur(4px); display: none; align-items: center; justify-content: center; padding: 16px; z-index: 100; }
  .modal-backdrop.open { display: flex; }
  .modal { background: var(--card); border: 1px solid var(--border); border-radius: 16px; width: 100%; max-width: 480px; padding: 20px 22px; box-shadow: 0 20px 50px rgba(0,0,0,0.35); }
  .modal-head { display: flex; align-items: center; justify-content: space-between; margin-bottom: 14px; }
  .modal-list { display: flex; flex-direction: column; gap: 8px; max-height: 240px; overflow-y: auto; margin-bottom: 14px; }
  .recent-item { display: flex; align-items: center; justify-content: space-between; gap: 10px; padding: 10px 12px; background: var(--surface); border: 1px solid var(--border); border-radius: 10px; }
  .input-row { display: flex; gap: 8px; }
  .field-group { display: flex; flex-direction: column; gap: 6px; margin-bottom: 12px; }
  .field-group label { font-size: 12px; font-weight: 600; color: var(--muted); }
  input[type="text"] { width: 100%; background: var(--surface); color: var(--text); border: 1px solid var(--border-strong); border-radius: 9px; padding: 8px 11px; font-size: 13px; outline: none; }
  input[type="text"]:focus { border-color: var(--accent); }

  .tab-panel { display: none; }
  .tab-panel.active { display: block; }
</style>
</head>
<body>
<div class="app">
  <aside class="sidebar">
    <div class="brand">
      <div class="brand-tile">
        <svg viewBox="0 0 24 24">
          <rect x="8" y="4.5" width="8" height="15" rx="4"/>
          <line x1="12" y1="7.5" x2="12" y2="10"/>
          <path d="M5.2 8.5a5.5 5.5 0 0 0 0 7"/>
          <path d="M18.8 8.5a5.5 5.5 0 0 1 0 7"/>
        </svg>
      </div>
      <div>
        <div class="brand-title">MX Game Feel</div>
        <div class="brand-sub">MX Master 4 · 2D EQ</div>
      </div>
    </div>

    <nav class="nav">
      <button class="nav-btn active" data-tab="haptics">
        <svg viewBox="0 0 24 24"><line x1="4" y1="6.5" x2="7.5" y2="6.5"/><line x1="11.5" y1="6.5" x2="20" y2="6.5"/><circle cx="9.5" cy="6.5" r="2"/><line x1="4" y1="12" x2="13.5" y2="12"/><line x1="17.5" y1="12" x2="20" y2="12"/><circle cx="15.5" cy="12" r="2"/><line x1="4" y1="17.5" x2="8.5" y2="17.5"/><line x1="12.5" y1="17.5" x2="20" y2="17.5"/><circle cx="10.5" cy="17.5" r="2"/></svg>
        Haptics &amp; Games
      </button>
      <button class="nav-btn" data-tab="studio">
        <svg viewBox="0 0 24 24"><polygon points="5 3 19 12 5 21 5 3"/></svg>
        Test Studio
      </button>
      <button class="nav-btn" data-tab="diagnostics">
        <svg viewBox="0 0 24 24"><path d="M2 12h4l3-7 4 14 3-7h6"/></svg>
        Diagnostics
      </button>
    </nav>

    <div class="sidebar-footer">
      <div class="footer-card">
        <div class="switch-row">
          <div>
            <div class="switch-label">Master Haptics</div>
            <div class="switch-sub" id="mute-sub">Active for whitelisted apps</div>
          </div>
          <label class="switch">
            <input type="checkbox" id="master-toggle" checked/>
            <span class="slider"></span>
          </label>
        </div>
      </div>

      <div>
        <div class="theme-caption">Appearance</div>
        <div class="theme-seg">
          <button class="theme-btn" data-theme-btn="auto">Auto</button>
          <button class="theme-btn" data-theme-btn="light">Light</button>
          <button class="theme-btn" data-theme-btn="dark">Dark</button>
        </div>
      </div>
    </div>
  </aside>

  <main class="main">
    <div id="muted-banner" class="banner banner-rose">
      <div class="banner-left">
        <strong>Haptics Muted</strong>
        <span>Game audio capture is paused until you re-enable Master Haptics.</span>
      </div>
      <div class="banner-actions">
        <button class="btn btn-danger" id="btn-unmute">Unmute</button>
      </div>
    </div>

    <div id="session-banner" class="banner banner-accent">
      <div class="banner-left">
        <strong>Actions Ring Session Override Active</strong>
        <span id="session-summary">Temporary tweaks are active for this session.</span>
      </div>
      <div class="banner-actions">
        <button class="btn btn-primary" id="btn-save-game">Save for Game</button>
        <button class="btn btn-sec" id="btn-save-default">Save as Default</button>
        <button class="btn btn-sec" id="btn-clear-session">Clear</button>
      </div>
    </div>

    <!-- TAB 1: HAPTICS & GAMES -->
    <section id="tab-haptics" class="tab-panel active">
      <h1 class="section-title">Haptics &amp; 2D EQ Presets</h1>
      <p class="section-sub">Pick a preset recipe, then drag the Cyan (Light) and Purple (Heavy) 2D boxes directly across frequency and volume.</p>

      <!-- Per-App Scope Rail -->
      <div class="profile-bar">
        <div class="profile-bar-top">
          <span class="profile-bar-label">App Profile Scope</span>
          <span class="badge" id="active-badge">No whitelisted game active</span>
        </div>
        <div class="profile-pills" id="profile-pills"></div>
        <div id="scope-actions" class="scope-bar" style="display:none">
          <div class="scope-info" id="scope-info"></div>
          <div style="display:flex;gap:8px;flex-wrap:wrap">
            <button class="btn btn-sec" id="btn-reset-game">Reset All to Global</button>
            <button class="btn btn-danger" id="btn-remove-game">Remove from Whitelist</button>
          </div>
        </div>
      </div>

      <!-- Preset Selector Card -->
      <div class="card">
        <div class="card-head">
          <div class="card-title-wrap">
            <div class="icon-tile" id="ico-preset"></div>
            <div>
              <div class="card-title">Haptic Preset</div>
              <div class="card-desc">Sets 2D frequency zones, volume floors, rapid-fire re-arm, cooldown &amp; waveforms</div>
            </div>
          </div>
          <div id="badge-PresetId"></div>
        </div>

        <div class="preset-grid" id="preset-grid"></div>

        <div class="preset-toolbar">
          <div class="card-desc" id="preset-meta-line">Selected preset details</div>
          <div style="display:flex;gap:8px;flex-wrap:wrap">
            <button class="btn btn-sec" id="btn-dup-preset">Duplicate</button>
            <button class="btn btn-sec" id="btn-edit-preset-meta" style="display:none">Rename</button>
            <button class="btn btn-sec" id="btn-reset-builtin" style="display:none">Reset Built-in Default</button>
            <button class="btn btn-danger" id="btn-delete-preset" style="display:none">Delete Custom</button>
          </div>
        </div>
      </div>

      <!-- HERO CARD: LIVE 60FPS 2D EQ & DRAGGABLE FREQUENCY/VOLUME ZONES -->
      <div class="card eq-hero">
        <div class="card-head">
          <div>
            <div class="card-title">Live 2D EQ &amp; Trigger Zones <span class="badge badge-cyan" style="margin-left:6px">60 fps · Drag Boxes</span></div>
            <div class="card-desc">Drag inside a box to move in 2D, or pull its edges/corners to resize Hz range &amp; volume threshold.</div>
          </div>
          <div class="eq-controls">
            <div class="mini-seg" id="edit-target-seg" style="display:none">
              <button class="mini-seg-btn active" data-edit-target="game">Game-Only Tweak</button>
              <button class="mini-seg-btn" data-edit-target="preset">Edit Preset</button>
            </div>
          </div>
        </div>

        <div class="eq-stage">
          <canvas id="eq-canvas"></canvas>
          <div class="eq-drag-badge" id="eq-drag-badge"></div>
        </div>

        <div class="timeline-wrap">
          <span class="timeline-label">Haptic Pulse Timeline (3s)</span>
          <canvas id="timeline-canvas"></canvas>
        </div>

        <div class="zone-footer">
          <div class="flash-row">
            <span class="flash-pill" id="pill-light">LIGHT</span>
            <span class="flash-pill" id="pill-heavy">HEAVY</span>
            <span class="flash-pill" id="pill-filter">MUSIC FILTERED</span>
          </div>
          <div class="recipe-chips" id="recipe-chips"></div>
        </div>
      </div>

      <!-- Quick Feel Row + Logi Options+ Intensity Blurb -->
      <div class="grid-3">
        <div class="card">
          <div class="card-head">
            <div class="card-title-wrap">
              <div class="icon-tile" id="ico-sensitivity"></div>
              <div>
                <div class="card-title">Sensitivity</div>
                <div class="card-desc">Shifts L/H floor</div>
              </div>
            </div>
            <div id="badge-Sensitivity"></div>
          </div>
          <div class="seg seg-3" id="ctrl-Sensitivity"></div>
        </div>

        <div class="card">
          <div class="card-head">
            <div class="card-title-wrap">
              <div class="icon-tile" id="ico-density"></div>
              <div>
                <div class="card-title">Density</div>
                <div class="card-desc">Scales cooldown</div>
              </div>
            </div>
            <div id="badge-Density"></div>
          </div>
          <div class="seg seg-3" id="ctrl-Density"></div>
        </div>

        <div class="card card-info-blurb">
          <div class="card-head" style="margin-bottom:8px">
            <div class="card-title-wrap">
              <div class="icon-tile">
                <svg viewBox="0 0 24 24">
                  <rect x="8" y="4.5" width="8" height="15" rx="4"/>
                  <line x1="12" y1="7.5" x2="12" y2="10"/>
                  <path d="M5.2 8.5a5.5 5.5 0 0 0 0 7"/>
                  <path d="M18.8 8.5a5.5 5.5 0 0 1 0 7"/>
                </svg>
              </div>
              <div>
                <div class="card-title">Haptic Intensity</div>
                <div class="card-desc">Controlled in Logi Options+</div>
              </div>
            </div>
          </div>
          <div class="blurb-body">
            Adjust overall vibration strength natively in the Logi Options+ app:
            <div class="blurb-path">MX Master 4 &rarr; Haptic Feedback</div>
          </div>
        </div>
      </div>

      <!-- Collapsible Advanced Tuning Drawer -->
      <div class="card" id="adv-card">
        <button class="drawer-toggle" id="btn-adv-toggle">
          <div class="card-title-wrap">
            <div class="icon-tile">
              <svg viewBox="0 0 24 24"><line x1="4" y1="6.5" x2="7.5" y2="6.5"/><line x1="11.5" y1="6.5" x2="20" y2="6.5"/><circle cx="9.5" cy="6.5" r="2"/><line x1="4" y1="12" x2="13.5" y2="12"/><line x1="17.5" y1="12" x2="20" y2="12"/><circle cx="15.5" cy="12" r="2"/><line x1="4" y1="17.5" x2="8.5" y2="17.5"/><line x1="12.5" y1="17.5" x2="20" y2="17.5"/><circle cx="10.5" cy="17.5" r="2"/></svg>
            </div>
            <div>
              <div class="card-title">Advanced Trigger Tuning <span id="adv-status-badge"></span></div>
              <div class="card-desc">Rapid-fire re-arm drop, music flux rejection, exact cooldown &amp; custom waveforms</div>
            </div>
          </div>
          <span class="drawer-chevron">&#9662;</span>
        </button>

        <div class="drawer-body">
          <div class="adv-grid">
            <div class="adv-box">
              <div class="adv-top">
                <span class="adv-label">Rapid-Fire Re-Arm Drop</span>
                <span class="adv-val" id="val-rearm">22%</span>
              </div>
              <div class="adv-hint">How much volume must dip between shots to re-arm. Lower = faster machine gun tracking.</div>
              <input type="range" id="rng-rearm" min="8" max="45" step="1"/>
              <div class="range-ends"><span>8% (Hyper Auto)</span><span>45% (Single Shots)</span></div>
            </div>

            <div class="adv-box">
              <div class="adv-top">
                <span class="adv-label">Music &amp; Chatter Filter</span>
                <span class="adv-val" id="val-spike">1.35x</span>
              </div>
              <div class="adv-hint">Required jump above valley/floor. Higher ignores steady music; lower feels engine rumble.</div>
              <input type="range" id="rng-spike" min="1.05" max="2.60" step="0.05"/>
              <div class="range-ends"><span>1.05x (Rumble)</span><span>2.60x (Strict)</span></div>
            </div>

            <div class="adv-box">
              <div class="adv-top">
                <span class="adv-label">Pulse Cooldown</span>
                <span class="adv-val" id="val-cooldown">45 ms</span>
              </div>
              <div class="adv-hint">Minimum milliseconds between Light pulses (32 ms supports up to 1,800 RPM!).</div>
              <input type="range" id="rng-cooldown" min="20" max="200" step="2"/>
              <div class="range-ends"><span>20 ms (Rapid)</span><span>200 ms (Crisp)</span></div>
            </div>
          </div>

          <div class="wf-grid">
            <div class="adv-box">
              <div class="adv-top">
                <span class="adv-label" style="color:var(--cyan)">Light Trigger Waveform</span>
              </div>
              <div class="wf-row">
                <select id="sel-wf-light"></select>
                <button class="btn btn-sec" id="btn-prev-light" title="Feel this waveform on your MX Master 4">&#9654;</button>
              </div>
            </div>

            <div class="adv-box">
              <div class="adv-top">
                <span class="adv-label" style="color:var(--accent)">Heavy Trigger Waveform</span>
              </div>
              <div class="wf-row">
                <select id="sel-wf-heavy"></select>
                <button class="btn btn-sec" id="btn-prev-heavy" title="Feel this waveform on your MX Master 4">&#9654;</button>
              </div>
            </div>
          </div>

          <div style="display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap">
            <span class="card-desc" id="adv-edit-mode-hint">Changes apply directly to the selected preset.</span>
            <button class="btn btn-sec" id="btn-clear-tweaks" style="display:none">Clear Game Tweaks (Match Preset)</button>
          </div>
        </div>
      </div>
    </section>

    <!-- TAB 2: TEST STUDIO -->
    <section id="tab-studio" class="tab-panel">
      <h1 class="section-title">Haptic Test Studio</h1>
      <p class="section-sub">Preview native game waveforms directly on your MX Master 4. Adjust motor strength in Logi Options+ &rarr; Haptic Feedback.</p>

      <div class="card">
        <div class="studio-grid">
          <div class="mouse-stage" id="mouse-stage">
            <div class="ripple" id="ripple-a"></div>
            <div class="ripple" id="ripple-b"></div>
            <div class="icon-tile" style="width:74px;height:74px;position:relative;z-index:2">
              <svg viewBox="0 0 24 24" style="width:40px;height:40px">
                <rect x="8" y="4.5" width="8" height="15" rx="4"/>
                <line x1="12" y1="7.5" x2="12" y2="10"/>
                <path d="M5.2 8.5a5.5 5.5 0 0 0 0 7"/>
                <path d="M2.8 6.5a8.5 8.5 0 0 0 0 11"/>
                <path d="M18.8 8.5a5.5 5.5 0 0 1 0 7"/>
                <path d="M21.2 6.5a8.5 8.5 0 0 1 0 11"/>
              </svg>
            </div>
            <div id="studio-status" style="margin-top:14px;font-size:13px;font-weight:600;color:var(--muted);position:relative;z-index:2">Click any waveform to fire</div>
          </div>

          <div class="pulse-grid">
            <button class="pulse-btn" data-test="gunshot">
              <strong>Single Gunshot</strong>
              <span>Crisp recoil snap on trigger pull</span>
            </button>
            <button class="pulse-btn" data-test="burst">
              <strong>3-Round Burst</strong>
              <span>Rapid staggered automatic fire</span>
            </button>
            <button class="pulse-btn" data-test="grenade">
              <strong>Grenade Explosion</strong>
              <span>Heavy bass shockwave &amp; decay</span>
            </button>
            <button class="pulse-btn" data-test="car_shift">
              <strong>Car Gear Shift</strong>
              <span>Mechanical clunk + engine kick</span>
            </button>
            <button class="pulse-btn" data-test="damage" style="grid-column: 1 / -1">
              <strong>Damage / Shield Break</strong>
              <span>Sharp alert impact for incoming hits</span>
            </button>
          </div>
        </div>
      </div>
    </section>

    <!-- TAB 3: DIAGNOSTICS -->
    <section id="tab-diagnostics" class="tab-panel">
      <h1 class="section-title">Live 2D FFT Diagnostics</h1>
      <p class="section-sub">1024-point WASAPI Process Loopback FFT running at 187.5 Hz independently of Windows master volume.</p>

      <div class="card">
        <div class="card-head">
          <div>
            <div class="card-title">Engine Diagnostics</div>
            <div class="card-desc">Real-time 2D zone energy and trigger counters</div>
          </div>
          <span class="badge" id="audio-status">Idle</span>
        </div>

        <div class="stat-row">
          <div class="stat-box"><div class="stat-k">Focused Window</div><div class="stat-v" id="st-focused">none</div></div>
          <div class="stat-box"><div class="stat-k">Whitelisted Active</div><div class="stat-v" id="st-active">none</div></div>
          <div class="stat-box"><div class="stat-k">Light / Heavy Zone</div><div class="stat-v" id="st-zones">0% / 0%</div></div>
          <div class="stat-box"><div class="stat-k">Haptics Fired</div><div class="stat-v" id="st-triggers">0</div></div>
        </div>
      </div>

      <div class="card">
        <div class="card-title">Actions Ring Dark Tile Fill Icon Pack</div>
        <div class="card-desc">Embedded #1B1D24 tiles ensure high contrast on both light idle bubbles and black hover bubbles.</div>
        <div class="ring-preview-grid" id="ring-preview"></div>
      </div>
    </section>
  </main>
</div>

<!-- Add Whitelisted Game Modal -->
<div class="modal-backdrop" id="add-modal">
  <div class="modal">
    <div class="modal-head">
      <div>
        <div class="card-title">Add Game to Whitelist</div>
        <div class="card-desc">Select a recently focused app or enter an executable name.</div>
      </div>
      <button class="btn btn-sec" id="btn-close-modal" style="padding:5px 10px">&times;</button>
    </div>
    <div class="modal-list" id="modal-recent-list"></div>
    <div class="input-row">
      <input type="text" id="manual-exe" placeholder="Executable name (e.g. Discovery.exe)"/>
      <button class="btn btn-primary" id="btn-manual-add">Add</button>
    </div>
  </div>
</div>

<!-- Create / Rename Preset Modal -->
<div class="modal-backdrop" id="preset-modal">
  <div class="modal">
    <div class="modal-head">
      <div>
        <div class="card-title" id="pm-title">Create New Preset</div>
        <div class="card-desc" id="pm-desc">Start from an existing 2D recipe and customize it freely.</div>
      </div>
      <button class="btn btn-sec" id="btn-close-pm" style="padding:5px 10px">&times;</button>
    </div>

    <div class="field-group">
      <label for="pm-name">Preset Name</label>
      <input type="text" id="pm-name" placeholder="e.g. The Finals — Rapid Fire"/>
    </div>
    <div class="field-group">
      <label for="pm-role">Short Description</label>
      <input type="text" id="pm-role" placeholder="e.g. Crisp SMG recoil + deep destruction"/>
    </div>
    <div class="field-group" id="pm-base-wrap">
      <label for="pm-base">Clone Starting Recipe From</label>
      <select id="pm-base"></select>
    </div>

    <div style="display:flex;justify-content:flex-end;gap:8px;margin-top:14px">
      <button class="btn btn-sec" id="btn-cancel-pm">Cancel</button>
      <button class="btn btn-primary" id="btn-save-pm">Save Preset</button>
    </div>
  </div>
</div>

<script>
const MIN_HZ = 20;
const MAX_HZ = 10000;
const BAND_COUNT = 48;
const LOG_MIN = Math.log10(MIN_HZ);
const LOG_MAX = Math.log10(MAX_HZ);

// Auto browser/OS theme
const mqDark = window.matchMedia('(prefers-color-scheme: dark)');
let themeMode = localStorage.getItem('mx_gf_theme') || 'auto';
function applyTheme() {
  const resolved = themeMode === 'auto' ? (mqDark.matches ? 'dark' : 'light') : themeMode;
  document.documentElement.setAttribute('data-theme', resolved);
  document.querySelectorAll('[data-theme-btn]').forEach(b => b.classList.toggle('active', b.dataset.themeBtn === themeMode));
}
document.querySelectorAll('[data-theme-btn]').forEach(btn => {
  btn.addEventListener('click', () => {
    themeMode = btn.dataset.themeBtn;
    localStorage.setItem('mx_gf_theme', themeMode);
    applyTheme();
  });
});
if (mqDark.addEventListener) mqDark.addEventListener('change', () => { if (themeMode === 'auto') applyTheme(); });
applyTheme();

document.querySelectorAll('.nav-btn').forEach(btn => {
  btn.addEventListener('click', () => {
    const target = btn.dataset.tab;
    document.querySelectorAll('.nav-btn').forEach(b => b.classList.toggle('active', b === btn));
    document.querySelectorAll('.tab-panel').forEach(p => p.classList.toggle('active', p.id === 'tab-' + target));
  });
});

document.getElementById('btn-adv-toggle').addEventListener('click', () => {
  document.getElementById('adv-card').classList.toggle('drawer-open');
});

const SVG = {
  sens_Low: `<svg viewBox="0 0 24 24"><path d="M3 16.5c2 0 3-3 4.5-3s2 5.5 3.5 5.5 2.5-12.5 4-12.5 2 10 3.5 10c1 0 1.5-2 2.5-2"/><path d="M3 7.5h2.5 M8 7.5h2.5 M13 7.5h2.5 M18 7.5h3"/></svg>`,
  sens_Medium: `<svg viewBox="0 0 24 24"><path d="M3 16.5c2 0 3-3 4.5-3s2 5.5 3.5 5.5 2.5-12.5 4-12.5 2 10 3.5 10c1 0 1.5-2 2.5-2"/><path d="M3 11.5h2.5 M8 11.5h2.5 M13 11.5h2.5 M18 11.5h3"/></svg>`,
  sens_High: `<svg viewBox="0 0 24 24"><path d="M3 16.5c2 0 3-3 4.5-3s2 5.5 3.5 5.5 2.5-12.5 4-12.5 2 10 3.5 10c1 0 1.5-2 2.5-2"/><path d="M3 15.5h2.5 M8 15.5h2.5 M13 15.5h2.5 M18 15.5h3"/></svg>`,
  dens_Crisp: `<svg viewBox="0 0 24 24"><path d="M3.5 12 C6 5.5, 9.5 5.5, 12 12 C14.5 18.5, 18 18.5, 20.5 12"/></svg>`,
  dens_Balanced: `<svg viewBox="0 0 24 24"><path d="M3 12 C4.5 6, 6 6, 7.5 12 C9 18, 10.5 18, 12 12 C13.5 6, 15 6, 16.5 12 C18 18, 19.5 18, 21 12"/></svg>`,
  dens_Dense: `<svg viewBox="0 0 24 24"><path d="M3 12 C4 5.5, 5 5.5, 6 12 C7 18.5, 8 18.5, 9 12 C10 5.5, 11 5.5, 12 12 C13 18.5, 14 18.5, 15 12 C16 5.5, 17 5.5, 18 12 C19 18.5, 20 18.5, 21 12"/></svg>`,
  prof_balanced: `<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="8.5"/><path d="M6.5 12h2.2l1.8-3.8 3 7.6 1.8-3.8h2.2"/></svg>`,
  prof_fps: `<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="6.5"/><line x1="12" y1="3" x2="12" y2="7"/><line x1="12" y1="17" x2="12" y2="21"/><line x1="3" y1="12" x2="7" y2="12"/><line x1="17" y1="12" x2="21" y2="12"/><circle cx="12" cy="12" r="1.2" fill="#ffffff" stroke="none"/></svg>`,
  prof_racing: `<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="8.5"/><circle cx="12" cy="12" r="2.2"/><line x1="4" y1="10.5" x2="9.8" y2="11.5"/><line x1="20" y1="10.5" x2="14.2" y2="11.5"/><line x1="12" y1="14.2" x2="12" y2="20.5"/></svg>`,
  prof_rpg: `<svg viewBox="0 0 24 24"><path d="M12 3.5l7 3v5.5c0 4.6-3 7.8-7 9-4-1.2-7-4.4-7-9V6.5l7-3z"/><path d="M12 7.5v9"/><path d="M8.5 11h7"/></svg>`,
  prof_subtle: `<svg viewBox="0 0 24 24"><path d="M19.5 4.5c-4.5 0-8.5 2-11 5.5L5 19l9-3.5c3.5-2.5 5.5-6.5 5.5-11z"/><path d="M5 19L15 9"/><path d="M11 13h4.5"/></svg>`,
  whitelist: `<svg viewBox="0 0 24 24"><path d="M11 18.5H5.5a2 2 0 0 1-2-2V6.5a2 2 0 0 1 2-2h13a2 2 0 0 1 2 2V11"/><line x1="3.5" y1="9" x2="20.5" y2="9"/><circle cx="17" cy="17" r="4"/><path d="M15.3 17.1l1.2 1.2 2.3-2.5"/></svg>`,
  save_game: `<svg viewBox="0 0 24 24"><path d="M12.5 16.5H7.5a4.5 4.5 0 0 1 0-9h9a4.5 4.5 0 0 1 4.4 3.6"/><line x1="7.5" y1="12" x2="10.5" y2="12"/><line x1="9" y1="10.5" x2="9" y2="13.5"/><circle cx="15" cy="10.8" r="0.9" fill="#ffffff" stroke="none"/><path d="M15 17l2 2 4-4"/></svg>`,
  save_default: `<svg viewBox="0 0 24 24"><path d="M10.2 19H5.5a2 2 0 0 1-2-2V5.5a2 2 0 0 1 2-2H15l3.5 3.5v2.8"/><path d="M7 3.5v4.5h6.5V3.5"/><path d="M7 19v-5.5h3.5"/><circle cx="16.5" cy="16.5" r="5.2"/><line x1="11.3" y1="16.5" x2="21.7" y2="16.5"/><ellipse cx="16.5" cy="16.5" rx="2.4" ry="5.2"/></svg>`,
  clear_game: `<svg viewBox="0 0 24 24"><path d="M12.5 16.5H7.5a4.5 4.5 0 0 1 0-9h9a4.5 4.5 0 0 1 4.2 3"/><line x1="7.5" y1="12" x2="10.5" y2="12"/><line x1="9" y1="10.5" x2="9" y2="13.5"/><path d="M20.5 16.5a3.5 3.5 0 1 1-1-2.5"/><polyline points="19.5 11.5 19.5 14 17 14"/></svg>`,
  mute: `<svg viewBox="0 0 24 24"><rect x="8" y="4.5" width="8" height="15" rx="4"/><line x1="12" y1="7.5" x2="12" y2="10"/><path d="M5.2 8.5a5.5 5.5 0 0 0 0 7"/><path d="M18.8 8.5a5.5 5.5 0 0 1 0 7"/></svg>`
};

const LIGHT_WAVEFORMS = [
  { id: 'subtle_collision', label: 'Subtle Tap (subtle_collision)' },
  { id: 'sharp_collision', label: 'Crisp Recoil (sharp_collision)' },
  { id: 'knock', label: 'Solid Knock (knock)' },
  { id: 'sharp_state_change', label: 'Mechanical Click (sharp_state_change)' },
  { id: 'damp_state_change', label: 'Soft Thud (damp_state_change)' },
  { id: 'damp_collision', label: 'Deep Boom (damp_collision)' },
  { id: 'angry_alert', label: 'Sharp Alert (angry_alert)' }
];
const HEAVY_WAVEFORMS = [...LIGHT_WAVEFORMS, { id: 'overdrive', label: 'Double-Thump Overdrive (damp + knock)' }];
const WF_SHORT = {
  subtle_collision: 'Subtle Tap', sharp_collision: 'Crisp Recoil', knock: 'Knock',
  sharp_state_change: 'Clunk', damp_state_change: 'Soft Thud', damp_collision: 'Deep Boom',
  angry_alert: 'Alert Hit', overdrive: 'Overdrive'
};

function populateSelect(el, list) {
  el.innerHTML = '';
  list.forEach(item => {
    const o = document.createElement('option');
    o.value = item.id;
    o.textContent = item.label;
    el.appendChild(o);
  });
}
populateSelect(document.getElementById('sel-wf-light'), LIGHT_WAVEFORMS);
populateSelect(document.getElementById('sel-wf-heavy'), HEAVY_WAVEFORMS);

function clamp(v, lo, hi) { return Math.max(lo, Math.min(hi, v)); }
function fmtHz(hz) { return hz >= 1000 ? (hz / 1000).toFixed(1).replace(/\.0$/, '') + 'k' : Math.round(hz) + ''; }
function sensShiftOf(s) { return s === 'Low' ? 0.12 : (s === 'High' ? -0.10 : 0.0); }
function densScaleOf(d) { return d === 'Crisp' ? 1.35 : (d === 'Dense' ? 0.65 : 1.0); }

let appState = null;
let selectedScope = '__global__';
let editTarget = 'game';
let lastStructSig = '';
let presetModalMode = 'create';

// Live EQ buffers
let liveBands = new Float32Array(BAND_COUNT);
let peakCaps = new Float32Array(BAND_COUNT);
let livePulses = [];
let liveServerNow = Date.now();
let liveFlash = { lf: false, hf: false, mf: false };
let eqFetchInFlight = false;

// Dragging state for 2D boxes
let dragCtx = null;
let dragZones = null;

async function post(url, body) {
  const res = await fetch(url, {
    method: 'POST',
    headers: body ? { 'Content-Type': 'application/json' } : {},
    body: body ? JSON.stringify(body) : undefined
  });
  let data = null;
  try { data = await res.json(); } catch {}
  await fetchState(true);
  return data;
}

function getSelectedGame() {
  if (!appState || selectedScope === '__global__') return null;
  return appState.whitelistedGames.find(g => g.ExeName.toLowerCase() === selectedScope.toLowerCase()) || null;
}

function getPresetById(id) {
  if (!appState || !appState.presets.length) return null;
  return appState.presets.find(p => p.Id.toLowerCase() === (id || '').toLowerCase()) || appState.presets[0];
}

function resolveScopeBasic(field) {
  const g = getSelectedGame();
  const gVal = appState.globalDefaults[field];
  if (!g) return { value: gVal, isCustom: false };
  const oVal = g.Overrides ? g.Overrides[field] : null;
  return { value: oVal || gVal, isCustom: Boolean(oVal) };
}

function computeScopeDsp() {
  const g = getSelectedGame();
  const presetInfo = resolveScopeBasic('PresetId');
  const preset = getPresetById(presetInfo.value);
  const sens = resolveScopeBasic('Sensitivity').value || 'Medium';
  const dens = resolveScopeBasic('Density').value || 'Balanced';

  const gOv = g ? (g.Overrides || {}) : {};
  const gl = appState.globalDefaults || {};
  const pick = k => (g ? (gOv[k] ?? gl[k] ?? null) : (gl[k] ?? null));

  const sShift = sensShiftOf(sens);
  const dScale = densScaleOf(dens);

  const lightMinHz = clamp(pick('LightMinHz') ?? preset.LightMinHz, 20, 9000);
  const lightMaxHz = clamp(pick('LightMaxHz') ?? preset.LightMaxHz, Math.min(10000, lightMinHz + 20), 10000);
  const lightThreshold = clamp(pick('LightThreshold') ?? (preset.LightThreshold + sShift), 0.05, 0.95);

  const heavyMinHz = clamp(pick('HeavyMinHz') ?? preset.HeavyMinHz, 20, 9000);
  const heavyMaxHz = clamp(pick('HeavyMaxHz') ?? preset.HeavyMaxHz, Math.min(10000, heavyMinHz + 20), 10000);
  const heavyThreshold = clamp(pick('HeavyThreshold') ?? (preset.HeavyThreshold + sShift), 0.05, 0.95);

  const spikeRatio = clamp(pick('SpikeRatio') ?? preset.SpikeRatio, 1.02, 3.00);
  const reArmDrop = clamp(pick('ReArmDrop') ?? preset.ReArmDrop, 0.08, 0.50);
  const cooldownMs = clamp(pick('CooldownMs') ?? Math.round(preset.CooldownMs * dScale), 20, 200);
  const lightWaveform = pick('LightWaveform') || preset.LightWaveform;
  const heavyWaveform = pick('HeavyWaveform') || preset.HeavyWaveform;

  const hasGameTweaks = Boolean(g && (
    gOv.LightMinHz != null || gOv.LightMaxHz != null || gOv.LightThreshold != null ||
    gOv.HeavyMinHz != null || gOv.HeavyMaxHz != null || gOv.HeavyThreshold != null ||
    gOv.SpikeRatio != null || gOv.ReArmDrop != null || gOv.CooldownMs != null ||
    gOv.LightWaveform || gOv.HeavyWaveform
  ));

  return {
    preset, sens, dens, sShift, dScale,
    lightMinHz, lightMaxHz, lightThreshold,
    heavyMinHz, heavyMaxHz, heavyThreshold,
    spikeRatio, reArmDrop, cooldownMs,
    lightWaveform, heavyWaveform, hasGameTweaks
  };
}

function isEditingPresetDirectly() {
  return selectedScope === '__global__' || editTarget === 'preset';
}

async function setBasicField(field, val) {
  const g = getSelectedGame();
  if (!g) {
    const next = { ...appState.globalDefaults, [field]: val };
    await post('/api/global/update', next);
  } else {
    const next = { ...(g.Overrides || {}), [field]: val };
    await post('/api/game/update', { ExeName: g.ExeName, Overrides: next });
  }
}

async function applyAdvancedChange(patch) {
  const dsp = computeScopeDsp();
  if (isEditingPresetDirectly()) {
    const p = { ...dsp.preset };
    if (patch.LightMinHz != null) p.LightMinHz = Math.round(patch.LightMinHz);
    if (patch.LightMaxHz != null) p.LightMaxHz = Math.round(patch.LightMaxHz);
    if (patch.LightThreshold != null) p.LightThreshold = clamp(patch.LightThreshold - dsp.sShift, 0.05, 0.95);
    if (patch.HeavyMinHz != null) p.HeavyMinHz = Math.round(patch.HeavyMinHz);
    if (patch.HeavyMaxHz != null) p.HeavyMaxHz = Math.round(patch.HeavyMaxHz);
    if (patch.HeavyThreshold != null) p.HeavyThreshold = clamp(patch.HeavyThreshold - dsp.sShift, 0.05, 0.95);
    if (patch.SpikeRatio != null) p.SpikeRatio = patch.SpikeRatio;
    if (patch.ReArmDrop != null) p.ReArmDrop = patch.ReArmDrop;
    if (patch.CooldownMs != null) p.CooldownMs = clamp(Math.round(patch.CooldownMs / dsp.dScale), 20, 200);
    if (patch.LightWaveform != null) p.LightWaveform = patch.LightWaveform;
    if (patch.HeavyWaveform != null) p.HeavyWaveform = patch.HeavyWaveform;

    if (selectedScope === '__global__') {
      const cleaned = {
        ...appState.globalDefaults,
        LightMinHz: null, LightMaxHz: null, LightThreshold: null,
        HeavyMinHz: null, HeavyMaxHz: null, HeavyThreshold: null,
        SpikeRatio: null, ReArmDrop: null, CooldownMs: null,
        LightWaveform: null, HeavyWaveform: null
      };
      await fetch('/api/global/update', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(cleaned) });
    }
    await post('/api/presets/save', p);
  } else {
    const g = getSelectedGame();
    if (!g) return;
    const next = { ...(g.Overrides || {}), ...patch };
    await post('/api/game/update', { ExeName: g.ExeName, Overrides: next });
  }
}

function renderRecipeChips(z, dsp) {
  document.getElementById('recipe-chips').innerHTML =
    `<span class="chip"><strong style="color:var(--cyan)">L:</strong> ${fmtHz(z.lMin)}–${fmtHz(z.lMax)} Hz @ ${Math.round(z.lThr * 100)}%</span>` +
    `<span class="chip"><strong style="color:var(--accent)">H:</strong> ${fmtHz(z.hMin)}–${fmtHz(z.hMax)} Hz @ ${Math.round(z.hThr * 100)}%</span>` +
    `<span class="chip">Re-Arm: <strong>${Math.round(dsp.reArmDrop * 100)}%</strong></span>` +
    `<span class="chip">Cooldown: <strong>${dsp.cooldownMs} ms</strong></span>` +
    `<span class="chip"><strong>${WF_SHORT[dsp.lightWaveform] || dsp.lightWaveform}</strong> / <strong>${WF_SHORT[dsp.heavyWaveform] || dsp.heavyWaveform}</strong></span>`;
}

function renderFieldBadge(field, isCustom) {
  const host = document.getElementById('badge-' + field);
  host.innerHTML = '';
  if (selectedScope === '__global__') {
    const sp = document.createElement('span');
    sp.className = 'badge';
    sp.textContent = 'Global';
    host.appendChild(sp);
  } else if (isCustom) {
    const btn = document.createElement('button');
    btn.className = 'badge badge-custom';
    btn.title = 'Click to inherit Global Default';
    btn.textContent = 'Custom \u00d7';
    btn.addEventListener('click', () => setBasicField(field, null));
    host.appendChild(btn);
  } else {
    const sp = document.createElement('span');
    sp.className = 'badge';
    sp.textContent = 'Inherited';
    host.appendChild(sp);
  }
}

function renderStructure() {
  if (!appState) return;
  if (selectedScope !== '__global__' && !getSelectedGame()) selectedScope = '__global__';

  document.getElementById('master-toggle').checked = !appState.isMuted;
  document.getElementById('mute-sub').textContent = appState.isMuted ? 'Paused globally' : 'Active for whitelisted apps';
  document.getElementById('muted-banner').classList.toggle('show', appState.isMuted);

  const sessBanner = document.getElementById('session-banner');
  sessBanner.classList.toggle('show', Boolean(appState.hasSessionOverrides));
  if (appState.hasSessionOverrides) {
    const eff = appState.effectiveDsp;
    document.getElementById('session-summary').textContent =
      `Effective: ${eff.PresetName} \u00b7 ${eff.Sensitivity} Sens \u00b7 ${eff.Density}`;
  }

  const activeBadge = document.getElementById('active-badge');
  if (appState.activeGameExe) {
    activeBadge.textContent = 'Live: ' + appState.activeGameExe + '.exe';
    activeBadge.className = 'badge badge-ok';
  } else {
    activeBadge.textContent = 'No whitelisted game active';
    activeBadge.className = 'badge';
  }

  const pillsEl = document.getElementById('profile-pills');
  pillsEl.innerHTML = '';

  const globalPill = document.createElement('button');
  globalPill.className = 'pill' + (selectedScope === '__global__' ? ' active' : '');
  globalPill.textContent = 'All Games (Global)';
  globalPill.addEventListener('click', () => { selectedScope = '__global__'; renderStructure(); });
  pillsEl.appendChild(globalPill);

  appState.whitelistedGames.forEach(g => {
    const p = document.createElement('button');
    const isSel = selectedScope.toLowerCase() === g.ExeName.toLowerCase();
    const isLive = appState.activeGameExe && appState.activeGameExe.toLowerCase() === g.ExeName.toLowerCase();
    p.className = 'pill' + (isSel ? ' active' : '');
    if (isLive) {
      const dot = document.createElement('span');
      dot.className = 'live-dot';
      p.appendChild(dot);
    }
    const txt = document.createElement('span');
    txt.textContent = g.DisplayName || g.ExeName;
    p.appendChild(txt);
    p.addEventListener('click', () => { selectedScope = g.ExeName; renderStructure(); });
    pillsEl.appendChild(p);
  });

  const addPill = document.createElement('button');
  addPill.className = 'pill pill-add';
  addPill.textContent = '+ ADD GAME';
  addPill.addEventListener('click', openAddModal);
  pillsEl.appendChild(addPill);

  const selGame = getSelectedGame();
  const scopeActions = document.getElementById('scope-actions');
  if (selGame) {
    scopeActions.style.display = 'flex';
    const infoEl = document.getElementById('scope-info');
    infoEl.innerHTML = '';
    const strong = document.createElement('strong');
    strong.textContent = selGame.DisplayName || selGame.ExeName;
    infoEl.appendChild(strong);
    infoEl.appendChild(document.createTextNode(` (${selGame.ExeName}.exe)`));
  } else {
    scopeActions.style.display = 'none';
  }

  document.getElementById('edit-target-seg').style.display = selGame ? 'inline-flex' : 'none';
  document.querySelectorAll('[data-edit-target]').forEach(b => b.classList.toggle('active', b.dataset.editTarget === editTarget));

  const dsp = computeScopeDsp();
  const presetInfo = resolveScopeBasic('PresetId');

  document.getElementById('ico-preset').innerHTML = SVG['prof_' + dsp.preset.IconKey] || SVG.prof_balanced;
  renderFieldBadge('PresetId', presetInfo.isCustom);

  const pGrid = document.getElementById('preset-grid');
  pGrid.innerHTML = '';
  appState.presets.forEach(p => {
    const isSel = p.Id.toLowerCase() === dsp.preset.Id.toLowerCase();
    const midLog = (Math.log10(p.LightMinHz) + Math.log10(p.LightMaxHz)) * 0.5;
    const snapPct = clamp(Math.round(((midLog - LOG_MIN) / (LOG_MAX - LOG_MIN)) * 100), 10, 100);
    const pacePct = clamp(Math.round(((200 - p.CooldownMs) / (200 - 20)) * 100), 10, 100);

    const card = document.createElement('button');
    card.className = 'preset-card' + (isSel ? ' active' : '');
    let tagHtml = '';
    if (!p.IsBuiltIn) tagHtml = `<span class="badge badge-cyan">Custom</span>`;
    else if (p.isModified) tagHtml = `<span class="badge badge-amber">Modified</span>`;

    card.innerHTML =
      `<div class="preset-card-top"><div class="icon-tile">${SVG['prof_' + p.IconKey] || SVG.prof_balanced}</div>${tagHtml}</div>` +
      `<div class="preset-name"></div>` +
      `<div class="preset-role"></div>` +
      `<div class="dna-rows">` +
        `<div class="dna-row"><span>Band</span><div class="dna-track"><div class="dna-fill" style="width:${snapPct}%"></div></div></div>` +
        `<div class="dna-row"><span>Pace</span><div class="dna-track"><div class="dna-fill pace" style="width:${pacePct}%"></div></div></div>` +
      `</div>`;
    card.querySelector('.preset-name').textContent = p.Name;
    card.querySelector('.preset-role').textContent = p.Description;
    card.addEventListener('click', () => setBasicField('PresetId', p.Id));
    pGrid.appendChild(card);
  });

  const newCard = document.createElement('button');
  newCard.className = 'preset-card preset-new';
  newCard.innerHTML = `<div style="font-size:24px;font-weight:700;line-height:1">+</div><div class="preset-name">New Preset</div><div class="card-desc">Clone &amp; customize</div>`;
  newCard.addEventListener('click', () => openPresetModal('create'));
  pGrid.appendChild(newCard);

  document.getElementById('preset-meta-line').textContent =
    `${dsp.preset.Name} — ${dsp.preset.Description}` + (dsp.preset.isModified ? ' (Modified from factory default)' : '');
  document.getElementById('btn-edit-preset-meta').style.display = dsp.preset.IsBuiltIn ? 'none' : 'inline-flex';
  document.getElementById('btn-reset-builtin').style.display = (dsp.preset.IsBuiltIn && dsp.preset.isModified) ? 'inline-flex' : 'none';
  document.getElementById('btn-delete-preset').style.display = dsp.preset.IsBuiltIn ? 'none' : 'inline-flex';

  if (!dragCtx) {
    renderRecipeChips({
      lMin: dsp.lightMinHz, lMax: dsp.lightMaxHz, lThr: dsp.lightThreshold,
      hMin: dsp.heavyMinHz, hMax: dsp.heavyMaxHz, hThr: dsp.heavyThreshold
    }, dsp);
  }

  // Basic Feel Controls (Sensitivity & Density)
  const sensState = resolveScopeBasic('Sensitivity');
  document.getElementById('ico-sensitivity').innerHTML = SVG['sens_' + sensState.value] || SVG.sens_Medium;
  renderFieldBadge('Sensitivity', sensState.isCustom);
  const sensCtrl = document.getElementById('ctrl-Sensitivity');
  sensCtrl.innerHTML = '';
  ['Low', 'Medium', 'High'].forEach(v => {
    const b = document.createElement('button');
    b.className = 'seg-btn' + (sensState.value === v ? ' active' : '');
    b.textContent = v;
    b.addEventListener('click', () => setBasicField('Sensitivity', v));
    sensCtrl.appendChild(b);
  });

  const densState = resolveScopeBasic('Density');
  document.getElementById('ico-density').innerHTML = SVG['dens_' + densState.value] || SVG.dens_Balanced;
  renderFieldBadge('Density', densState.isCustom);
  const densCtrl = document.getElementById('ctrl-Density');
  densCtrl.innerHTML = '';
  ['Crisp', 'Balanced', 'Dense'].forEach(v => {
    const b = document.createElement('button');
    b.className = 'seg-btn' + (densState.value === v ? ' active' : '');
    b.textContent = v;
    b.addEventListener('click', () => setBasicField('Density', v));
    densCtrl.appendChild(b);
  });

  // Advanced Drawer
  const reArmPct = Math.round(dsp.reArmDrop * 100);
  document.getElementById('rng-rearm').value = reArmPct;
  document.getElementById('val-rearm').textContent = reArmPct + '%';
  document.getElementById('rng-spike').value = dsp.spikeRatio.toFixed(2);
  document.getElementById('val-spike').textContent = dsp.spikeRatio.toFixed(2) + 'x';
  document.getElementById('rng-cooldown').value = dsp.cooldownMs;
  document.getElementById('val-cooldown').textContent = dsp.cooldownMs + ' ms';
  document.getElementById('sel-wf-light').value = dsp.lightWaveform;
  document.getElementById('sel-wf-heavy').value = dsp.heavyWaveform;

  const advBadge = document.getElementById('adv-status-badge');
  advBadge.innerHTML = dsp.hasGameTweaks
    ? `<span class="badge badge-custom" style="margin-left:6px">Game Tweaked</span>`
    : (dsp.preset.isModified ? `<span class="badge badge-amber" style="margin-left:6px">Preset Modified</span>` : '');
  document.getElementById('btn-clear-tweaks').style.display = dsp.hasGameTweaks ? 'inline-flex' : 'none';
  document.getElementById('adv-edit-mode-hint').textContent = isEditingPresetDirectly()
    ? `Editing preset "${dsp.preset.Name}" directly for all games using it.`
    : `Saving 2D tweaks only for ${selGame.DisplayName || selGame.ExeName} (leaving "${dsp.preset.Name}" untouched).`;

  document.getElementById('st-focused').textContent = appState.lastFocusedExe ? (appState.lastFocusedExe + '.exe') : 'none';
  document.getElementById('st-active').textContent = appState.activeGameExe ? (appState.activeGameExe + '.exe') : 'none';

  if (document.getElementById('add-modal').classList.contains('open')) renderRecentModalList();
}

// ============================================================================
// 2D EQ Canvas Rendering + Direct 2D Dragging (Edges, Corners, Interior)
// ============================================================================
const eqCanvas = document.getElementById('eq-canvas');
const eqCtx = eqCanvas.getContext('2d');
const tlCanvas = document.getElementById('timeline-canvas');
const tlCtx = tlCanvas.getContext('2d');
const dragBadge = document.getElementById('eq-drag-badge');

const PAD = { left: 36, right: 14, top: 14, bottom: 26 };

function getPlotRect() {
  const w = eqCanvas.clientWidth || 720;
  const h = eqCanvas.clientHeight || 245;
  return { x: PAD.left, y: PAD.top, w: Math.max(100, w - PAD.left - PAD.right), h: Math.max(80, h - PAD.top - PAD.bottom), cw: w, ch: h };
}

function hzToX(hz, pr) {
  const frac = (Math.log10(clamp(hz, MIN_HZ, MAX_HZ)) - LOG_MIN) / (LOG_MAX - LOG_MIN);
  return pr.x + frac * pr.w;
}
function xToHz(x, pr) {
  const frac = clamp((x - pr.x) / pr.w, 0, 1);
  return Math.round(Math.pow(10, LOG_MIN + frac * (LOG_MAX - LOG_MIN)));
}
function thrToY(thr, pr) {
  return pr.y + (1 - clamp(thr, 0, 1)) * pr.h;
}
function yToThr(y, pr) {
  return clamp(1 - (y - pr.y) / pr.h, 0.05, 0.95);
}

function getActiveZones() {
  if (dragZones) return dragZones;
  if (!appState) return { lMin: 160, lMax: 2400, lThr: 0.36, hMin: 25, hMax: 140, hThr: 0.50 };
  const dsp = computeScopeDsp();
  return {
    lMin: dsp.lightMinHz, lMax: dsp.lightMaxHz, lThr: dsp.lightThreshold,
    hMin: dsp.heavyMinHz, hMax: dsp.heavyMaxHz, hThr: dsp.heavyThreshold
  };
}

function hitTestZone(mx, my, z, pr) {
  const zones = [
    { id: 'heavy', minHz: z.hMin, maxHz: z.hMax, thr: z.hThr },
    { id: 'light', minHz: z.lMin, maxHz: z.lMax, thr: z.lThr }
  ];
  const E = 9;
  for (const item of zones) {
    const x1 = hzToX(item.minHz, pr);
    const x2 = hzToX(item.maxHz, pr);
    const yTop = pr.y;
    const yBot = thrToY(item.thr, pr);

    const nearL = Math.abs(mx - x1) <= E && my >= yTop - E && my <= yBot + E;
    const nearR = Math.abs(mx - x2) <= E && my >= yTop - E && my <= yBot + E;
    const nearB = Math.abs(my - yBot) <= E && mx >= x1 - E && mx <= x2 + E;

    if (nearL && nearB) return { zone: item.id, mode: 'bl', cursor: 'nesw-resize' };
    if (nearR && nearB) return { zone: item.id, mode: 'br', cursor: 'nwse-resize' };
    if (nearB) return { zone: item.id, mode: 'bottom', cursor: 'ns-resize' };
    if (nearL) return { zone: item.id, mode: 'left', cursor: 'ew-resize' };
    if (nearR) return { zone: item.id, mode: 'right', cursor: 'ew-resize' };
    if (mx >= x1 && mx <= x2 && my >= yTop && my <= yBot) return { zone: item.id, mode: 'move', cursor: 'grab' };
  }
  return null;
}

eqCanvas.addEventListener('pointerdown', e => {
  if (!appState) return;
  const rect = eqCanvas.getBoundingClientRect();
  const mx = e.clientX - rect.left;
  const my = e.clientY - rect.top;
  const pr = getPlotRect();
  const z = getActiveZones();
  const hit = hitTestZone(mx, my, z, pr);
  if (!hit) return;

  dragZones = { ...z };
  dragCtx = {
    ...hit,
    startX: mx,
    startY: my,
    orig: { ...z },
    origLogSpan: hit.zone === 'light'
      ? (Math.log10(z.lMax) - Math.log10(z.lMin))
      : (Math.log10(z.hMax) - Math.log10(z.hMin))
  };
  eqCanvas.setPointerCapture(e.pointerId);
  eqCanvas.style.cursor = hit.mode === 'move' ? 'grabbing' : hit.cursor;
});

eqCanvas.addEventListener('pointermove', e => {
  const rect = eqCanvas.getBoundingClientRect();
  const mx = e.clientX - rect.left;
  const my = e.clientY - rect.top;
  const pr = getPlotRect();

  if (!dragCtx) {
    const hit = hitTestZone(mx, my, getActiveZones(), pr);
    eqCanvas.style.cursor = hit ? hit.cursor : 'default';
    return;
  }

  const isL = dragCtx.zone === 'light';
  const kMin = isL ? 'lMin' : 'hMin';
  const kMax = isL ? 'lMax' : 'hMax';
  const kThr = isL ? 'lThr' : 'hThr';

  const curHz = xToHz(mx, pr);
  const curThr = Math.round(yToThr(my, pr) * 100) / 100;

  if (dragCtx.mode === 'move') {
    const dLog = ((mx - dragCtx.startX) / pr.w) * (LOG_MAX - LOG_MIN);
    const dThr = -((my - dragCtx.startY) / pr.h);
    let newLogMin = Math.log10(dragCtx.orig[kMin]) + dLog;
    let newLogMax = newLogMin + dragCtx.origLogSpan;
    if (newLogMin < LOG_MIN) { newLogMin = LOG_MIN; newLogMax = LOG_MIN + dragCtx.origLogSpan; }
    if (newLogMax > LOG_MAX) { newLogMax = LOG_MAX; newLogMin = LOG_MAX - dragCtx.origLogSpan; }
    dragZones[kMin] = Math.round(Math.pow(10, newLogMin));
    dragZones[kMax] = Math.round(Math.pow(10, newLogMax));
    dragZones[kThr] = clamp(Math.round((dragCtx.orig[kThr] + dThr) * 100) / 100, 0.05, 0.95);
  } else {
    if (dragCtx.mode === 'left' || dragCtx.mode === 'bl') {
      dragZones[kMin] = clamp(curHz, MIN_HZ, Math.round(dragZones[kMax] * 0.80));
    }
    if (dragCtx.mode === 'right' || dragCtx.mode === 'br') {
      dragZones[kMax] = clamp(curHz, Math.round(dragZones[kMin] * 1.25), MAX_HZ);
    }
    if (dragCtx.mode === 'bottom' || dragCtx.mode === 'bl' || dragCtx.mode === 'br') {
      dragZones[kThr] = curThr;
    }
  }

  dragBadge.textContent = `${isL ? 'L · LIGHT' : 'H · HEAVY'}: ${fmtHz(dragZones[kMin])}–${fmtHz(dragZones[kMax])} Hz @ ${Math.round(dragZones[kThr] * 100)}%`;
  dragBadge.classList.add('show');
  if (appState) renderRecipeChips(dragZones, computeScopeDsp());
});

async function endDrag() {
  if (!dragCtx || !dragZones) return;
  const z = { ...dragZones };
  const which = dragCtx.zone;
  dragCtx = null;
  dragZones = null;
  dragBadge.classList.remove('show');
  eqCanvas.style.cursor = 'default';

  if (which === 'light') {
    await applyAdvancedChange({ LightMinHz: z.lMin, LightMaxHz: z.lMax, LightThreshold: z.lThr });
  } else {
    await applyAdvancedChange({ HeavyMinHz: z.hMin, HeavyMaxHz: z.hMax, HeavyThreshold: z.hThr });
  }
}
eqCanvas.addEventListener('pointerup', endDrag);
eqCanvas.addEventListener('pointercancel', endDrag);

function draw2DEq() {
  const dpr = window.devicePixelRatio || 1;
  const pr = getPlotRect();
  if (eqCanvas.width !== Math.round(pr.cw * dpr) || eqCanvas.height !== Math.round(pr.ch * dpr)) {
    eqCanvas.width = Math.round(pr.cw * dpr);
    eqCanvas.height = Math.round(pr.ch * dpr);
  }
  eqCtx.setTransform(dpr, 0, 0, dpr, 0, 0);
  eqCtx.clearRect(0, 0, pr.cw, pr.ch);

  eqCtx.font = '600 10px "Segoe UI", system-ui, sans-serif';
  eqCtx.textAlign = 'right';
  eqCtx.textBaseline = 'middle';
  [25, 50, 75, 100].forEach(pct => {
    const y = thrToY(pct / 100, pr);
    eqCtx.strokeStyle = 'rgba(255,255,255,0.07)';
    eqCtx.lineWidth = 1;
    eqCtx.beginPath();
    eqCtx.moveTo(pr.x, y);
    eqCtx.lineTo(pr.x + pr.w, y);
    eqCtx.stroke();
    eqCtx.fillStyle = '#7c8496';
    eqCtx.fillText(pct + '%', pr.x - 6, y);
  });

  eqCtx.textAlign = 'center';
  eqCtx.textBaseline = 'top';
  [30, 60, 120, 250, 500, 1000, 2000, 4000, 8000].forEach(hz => {
    const x = hzToX(hz, pr);
    eqCtx.strokeStyle = 'rgba(255,255,255,0.06)';
    eqCtx.beginPath();
    eqCtx.moveTo(x, pr.y);
    eqCtx.lineTo(x, pr.y + pr.h);
    eqCtx.stroke();
    eqCtx.fillStyle = '#7c8496';
    eqCtx.fillText(fmtHz(hz), x, pr.y + pr.h + 7);
  });

  const z = getActiveZones();
  const barGap = 2;
  const slotW = pr.w / BAND_COUNT;
  const barW = Math.max(2, slotW - barGap);

  for (let i = 0; i < BAND_COUNT; i++) {
    const v = clamp(liveBands[i], 0, 1);
    if (v >= peakCaps[i]) peakCaps[i] = v;
    else peakCaps[i] = Math.max(v, peakCaps[i] - 0.012);

    const hz = MIN_HZ * Math.pow(MAX_HZ / MIN_HZ, (i + 0.5) / BAND_COUNT);
    const inH = hz >= z.hMin && hz <= z.hMax && v >= z.hThr;
    const inL = hz >= z.lMin && hz <= z.lMax && v >= z.lThr;

    const x = pr.x + i * slotW + barGap * 0.5;
    const h = v * pr.h;
    const y = pr.y + pr.h - h;

    if (inH) eqCtx.fillStyle = '#9b82ff';
    else if (inL) eqCtx.fillStyle = '#00b8fc';
    else eqCtx.fillStyle = 'rgba(138, 152, 178, 0.42)';

    eqCtx.fillRect(x, y, barW, h);

    const py = pr.y + pr.h - peakCaps[i] * pr.h;
    eqCtx.fillStyle = inH ? '#d8ccff' : (inL ? '#8ce2ff' : 'rgba(255,255,255,0.30)');
    eqCtx.fillRect(x, Math.max(pr.y, py - 2), barW, 2);
  }

  const drawZoneBox = (label, minHz, maxHz, thr, stroke, fill, lit) => {
    const x1 = hzToX(minHz, pr);
    const x2 = hzToX(maxHz, pr);
    const yTop = pr.y;
    const yBot = thrToY(thr, pr);
    const bw = Math.max(10, x2 - x1);
    const bh = Math.max(10, yBot - yTop);

    eqCtx.fillStyle = lit ? fill.replace('0.14', '0.28') : fill;
    eqCtx.fillRect(x1, yTop, bw, bh);

    eqCtx.strokeStyle = stroke;
    eqCtx.lineWidth = lit ? 2.5 : 1.75;
    eqCtx.strokeRect(x1, yTop, bw, bh);

    eqCtx.fillStyle = stroke;
    eqCtx.fillRect(x1, yBot - 2, bw, 4);

    eqCtx.beginPath();
    eqCtx.arc(x1, yBot, 4.5, 0, Math.PI * 2);
    eqCtx.arc(x2, yBot, 4.5, 0, Math.PI * 2);
    eqCtx.fill();

    const tag = `${label} · ${fmtHz(minHz)}–${fmtHz(maxHz)}`;
    eqCtx.font = '700 10.5px "Segoe UI", system-ui, sans-serif';
    const tw = eqCtx.measureText(tag).width + 12;
    eqCtx.fillStyle = 'rgba(12, 14, 20, 0.85)';
    eqCtx.fillRect(x1 + 5, yTop + 5, Math.min(tw, bw - 8), 18);
    eqCtx.fillStyle = stroke;
    eqCtx.textAlign = 'left';
    eqCtx.textBaseline = 'middle';
    eqCtx.fillText(tag, x1 + 10, yTop + 14);
  };

  drawZoneBox('L · LIGHT', z.lMin, z.lMax, z.lThr, '#00b8fc', 'rgba(0, 184, 252, 0.14)', liveFlash.lf);
  drawZoneBox('H · HEAVY', z.hMin, z.hMax, z.hThr, '#9b82ff', 'rgba(155, 130, 255, 0.14)', liveFlash.hf);

  document.getElementById('pill-light').classList.toggle('lit-light', liveFlash.lf);
  document.getElementById('pill-heavy').classList.toggle('lit-heavy', liveFlash.hf);
  document.getElementById('pill-filter').classList.toggle('lit-filter', liveFlash.mf);
}

function drawTimeline() {
  const dpr = window.devicePixelRatio || 1;
  const w = tlCanvas.clientWidth || 500;
  const h = tlCanvas.clientHeight || 26;
  if (tlCanvas.width !== Math.round(w * dpr) || tlCanvas.height !== Math.round(h * dpr)) {
    tlCanvas.width = Math.round(w * dpr);
    tlCanvas.height = Math.round(h * dpr);
  }
  tlCtx.setTransform(dpr, 0, 0, dpr, 0, 0);
  tlCtx.clearRect(0, 0, w, h);

  tlCtx.strokeStyle = 'rgba(255,255,255,0.09)';
  tlCtx.beginPath();
  tlCtx.moveTo(0, h / 2);
  tlCtx.lineTo(w, h / 2);
  tlCtx.stroke();

  const spanMs = 3000;
  for (const p of livePulses) {
    const age = liveServerNow - p.t;
    if (age < 0 || age > spanMs) continue;
    const x = w * (1 - age / spanMs);
    const y = p.h ? h * 0.32 : h * 0.68;
    tlCtx.fillStyle = p.h ? '#9b82ff' : '#00b8fc';
    tlCtx.beginPath();
    tlCtx.arc(x, y, p.h ? 4.5 : 3.4, 0, Math.PI * 2);
    tlCtx.fill();
  }
}

async function pollEqOnce() {
  if (eqFetchInFlight || document.hidden) return;
  eqFetchInFlight = true;
  try {
    const res = await fetch('/api/eq');
    if (res.ok) {
      const eq = await res.json();
      if (Array.isArray(eq.b)) {
        for (let i = 0; i < BAND_COUNT && i < eq.b.length; i++) liveBands[i] = eq.b[i] / 100;
      }
      livePulses = eq.p || [];
      liveServerNow = eq.now || Date.now();
      liveFlash = { lf: Boolean(eq.lf), hf: Boolean(eq.hf), mf: Boolean(eq.mf) };

      document.getElementById('audio-status').textContent = eq.st || 'Idle';
      document.getElementById('st-zones').textContent = `${Math.round((eq.l || 0) * 100)}% / ${Math.round((eq.h || 0) * 100)}%`;
      document.getElementById('st-triggers').textContent = String(eq.t || 0);
    }
  } catch {}
  finally { eqFetchInFlight = false; }
}

function frameLoop() {
  pollEqOnce();
  draw2DEq();
  drawTimeline();
  requestAnimationFrame(frameLoop);
}
requestAnimationFrame(frameLoop);

document.querySelectorAll('[data-edit-target]').forEach(btn => {
  btn.addEventListener('click', () => { editTarget = btn.dataset.editTarget; renderStructure(); });
});

// Advanced slider & waveform handlers
document.getElementById('rng-rearm').addEventListener('input', e => {
  document.getElementById('val-rearm').textContent = e.target.value + '%';
});
document.getElementById('rng-rearm').addEventListener('change', e => applyAdvancedChange({ ReArmDrop: parseInt(e.target.value, 10) / 100 }));

document.getElementById('rng-spike').addEventListener('input', e => {
  document.getElementById('val-spike').textContent = parseFloat(e.target.value).toFixed(2) + 'x';
});
document.getElementById('rng-spike').addEventListener('change', e => applyAdvancedChange({ SpikeRatio: parseFloat(e.target.value) }));

document.getElementById('rng-cooldown').addEventListener('input', e => {
  document.getElementById('val-cooldown').textContent = e.target.value + ' ms';
});
document.getElementById('rng-cooldown').addEventListener('change', e => applyAdvancedChange({ CooldownMs: parseInt(e.target.value, 10) }));

document.getElementById('sel-wf-light').addEventListener('change', e => applyAdvancedChange({ LightWaveform: e.target.value }));
document.getElementById('sel-wf-heavy').addEventListener('change', e => applyAdvancedChange({ HeavyWaveform: e.target.value }));

document.getElementById('btn-prev-light').addEventListener('click', () => {
  fetch('/api/test-waveform?wf=' + encodeURIComponent(document.getElementById('sel-wf-light').value), { method: 'POST' });
});
document.getElementById('btn-prev-heavy').addEventListener('click', () => {
  fetch('/api/test-waveform?wf=' + encodeURIComponent(document.getElementById('sel-wf-heavy').value), { method: 'POST' });
});
document.getElementById('btn-clear-tweaks').addEventListener('click', () => {
  post('/api/tweaks/clear?scope=' + encodeURIComponent(selectedScope));
});

// Preset modal
function openPresetModal(mode) {
  if (!appState) return;
  presetModalMode = mode;
  const dsp = computeScopeDsp();
  const baseSel = document.getElementById('pm-base');
  baseSel.innerHTML = '';
  appState.presets.forEach(p => {
    const o = document.createElement('option');
    o.value = p.Id;
    o.textContent = p.Name;
    if (p.Id === dsp.preset.Id) o.selected = true;
    baseSel.appendChild(o);
  });

  if (mode === 'rename') {
    document.getElementById('pm-title').textContent = 'Rename Custom Preset';
    document.getElementById('pm-desc').textContent = 'Update the name and description for this custom preset.';
    document.getElementById('pm-name').value = dsp.preset.Name;
    document.getElementById('pm-role').value = dsp.preset.Description;
    document.getElementById('pm-base-wrap').style.display = 'none';
  } else {
    document.getElementById('pm-title').textContent = 'Create New Preset';
    document.getElementById('pm-desc').textContent = 'Clone any existing 2D recipe into a new editable custom preset.';
    document.getElementById('pm-name').value = dsp.preset.Name + ' Custom';
    document.getElementById('pm-role').value = dsp.preset.Description;
    document.getElementById('pm-base-wrap').style.display = 'flex';
  }
  document.getElementById('preset-modal').classList.add('open');
  document.getElementById('pm-name').focus();
  document.getElementById('pm-name').select();
}
function closePresetModal() { document.getElementById('preset-modal').classList.remove('open'); }

document.getElementById('btn-dup-preset').addEventListener('click', () => openPresetModal('create'));
document.getElementById('btn-edit-preset-meta').addEventListener('click', () => openPresetModal('rename'));
document.getElementById('btn-close-pm').addEventListener('click', closePresetModal);
document.getElementById('btn-cancel-pm').addEventListener('click', closePresetModal);
document.getElementById('preset-modal').addEventListener('click', e => { if (e.target.id === 'preset-modal') closePresetModal(); });

document.getElementById('btn-save-pm').addEventListener('click', async () => {
  const name = document.getElementById('pm-name').value.trim();
  const desc = document.getElementById('pm-role').value.trim();
  if (!name) return;

  if (presetModalMode === 'rename') {
    const dsp = computeScopeDsp();
    await post('/api/presets/save', { ...dsp.preset, Name: name, Description: desc || dsp.preset.Description });
  } else {
    const srcId = document.getElementById('pm-base').value;
    const res = await post('/api/presets/duplicate', { SourceId: srcId, Name: name, Description: desc });
    if (res && res.preset && res.preset.Id) await setBasicField('PresetId', res.preset.Id);
  }
  closePresetModal();
});

document.getElementById('btn-reset-builtin').addEventListener('click', () => {
  const dsp = computeScopeDsp();
  post('/api/presets/reset?id=' + encodeURIComponent(dsp.preset.Id));
});
document.getElementById('btn-delete-preset').addEventListener('click', () => {
  const dsp = computeScopeDsp();
  if (!dsp.preset.IsBuiltIn) post('/api/presets/delete?id=' + encodeURIComponent(dsp.preset.Id));
});

// Add Game modal
function renderRecentModalList() {
  const list = document.getElementById('modal-recent-list');
  list.innerHTML = '';
  if (!appState || !appState.recentApps.length) {
    const empty = document.createElement('div');
    empty.className = 'card-desc';
    empty.textContent = 'No recent non-whitelisted apps detected yet. Focus a game once or add its .exe below.';
    list.appendChild(empty);
    return;
  }
  appState.recentApps.forEach(a => {
    const row = document.createElement('div');
    row.className = 'recent-item';
    const info = document.createElement('div');
    const name = document.createElement('div');
    name.style.fontWeight = '600';
    name.style.fontSize = '13px';
    name.textContent = a.DisplayName || a.ExeName;
    const sub = document.createElement('div');
    sub.className = 'card-desc';
    sub.textContent = a.ExeName + '.exe';
    info.appendChild(name);
    info.appendChild(sub);

    const btn = document.createElement('button');
    btn.className = 'btn btn-primary';
    btn.textContent = '+ Whitelist';
    btn.addEventListener('click', async () => {
      await post(`/api/whitelist/add?exe=${encodeURIComponent(a.ExeName)}&title=${encodeURIComponent(a.DisplayName || a.ExeName)}`);
      selectedScope = a.ExeName;
      closeAddModal();
      renderStructure();
    });

    row.appendChild(info);
    row.appendChild(btn);
    list.appendChild(row);
  });
}

function openAddModal() { renderRecentModalList(); document.getElementById('add-modal').classList.add('open'); document.getElementById('manual-exe').focus(); }
function closeAddModal() { document.getElementById('add-modal').classList.remove('open'); }

document.getElementById('master-toggle').addEventListener('change', e => post('/api/mute?muted=' + (!e.target.checked)));
document.getElementById('btn-unmute').addEventListener('click', () => post('/api/mute?muted=false'));
document.getElementById('btn-save-game').addEventListener('click', () => post('/api/session/save-game'));
document.getElementById('btn-save-default').addEventListener('click', () => post('/api/session/save-default'));
document.getElementById('btn-clear-session').addEventListener('click', () => post('/api/session/clear'));
document.getElementById('btn-reset-game').addEventListener('click', () => {
  const g = getSelectedGame();
  if (g) post('/api/game/clear?exe=' + encodeURIComponent(g.ExeName));
});
document.getElementById('btn-remove-game').addEventListener('click', async () => {
  const g = getSelectedGame();
  if (!g) return;
  await post('/api/whitelist/remove?exe=' + encodeURIComponent(g.ExeName));
  selectedScope = '__global__';
  renderStructure();
});
document.getElementById('btn-close-modal').addEventListener('click', closeAddModal);
document.getElementById('add-modal').addEventListener('click', e => { if (e.target.id === 'add-modal') closeAddModal(); });
document.getElementById('btn-manual-add').addEventListener('click', async () => {
  const inp = document.getElementById('manual-exe');
  const val = inp.value.trim();
  if (!val) return;
  inp.value = '';
  const clean = val.replace(/\.exe$/i, '');
  await post('/api/whitelist/add?exe=' + encodeURIComponent(clean));
  selectedScope = clean;
  closeAddModal();
  renderStructure();
});
document.getElementById('manual-exe').addEventListener('keydown', e => { if (e.key === 'Enter') document.getElementById('btn-manual-add').click(); });

document.querySelectorAll('[data-test]').forEach(btn => {
  btn.addEventListener('click', async () => {
    const id = btn.dataset.test;
    const label = btn.querySelector('strong').textContent;
    document.getElementById('studio-status').textContent = 'Firing: ' + label;

    const rA = document.getElementById('ripple-a');
    const rB = document.getElementById('ripple-b');
    rA.classList.remove('fire'); rB.classList.remove('fire');
    void rA.offsetWidth;
    rA.classList.add('fire');
    if (id === 'burst' || id === 'grenade') {
      setTimeout(() => { void rB.offsetWidth; rB.classList.add('fire'); }, 130);
    }
    await fetch('/api/test?id=' + encodeURIComponent(id), { method: 'POST' });
  });
});

const ringIcons = [
  ['Mute', SVG.mute], ['Sensitivity', SVG.sens_Medium],
  ['Density', SVG.dens_Balanced], ['Preset', SVG.prof_fps],
  ['Whitelist App', SVG.whitelist], ['Save Game', SVG.save_game],
  ['Save Default', SVG.save_default], ['Clear Game', SVG.clear_game]
];
document.getElementById('ring-preview').innerHTML = ringIcons.map(([label, svg]) =>
  `<div class="ring-item"><div class="icon-tile">${svg}</div><span>${label}</span></div>`
).join('');

async function fetchState(force) {
  try {
    const st = await (await fetch('/api/state')).json();
    appState = st;
    const sig = JSON.stringify({
      m: st.isMuted, a: st.activeGameExe, f: st.lastFocusedExe,
      h: st.hasSessionOverrides, g: st.globalDefaults, s: st.sessionOverrides,
      p: st.presets, w: st.whitelistedGames, r: st.recentApps
    });
    if (!dragCtx && (force || sig !== lastStructSig)) {
      lastStructSig = sig;
      renderStructure();
    }
  } catch {}
}

fetchState(true);
setInterval(() => fetchState(false), 600);
</script>
</body>
</html>
"""";
    }
}
