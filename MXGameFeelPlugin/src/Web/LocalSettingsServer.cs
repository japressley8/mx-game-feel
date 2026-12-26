using System;
using System.Diagnostics;
using System.IO;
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
                    await WriteTextAsync(res, HtmlPage, "text/html");
                    return;
                }
                if (path == "/api/state" && req.HttpMethod == "GET")
                {
                    var activeExe = _plugin.ActiveGameExe;
                    var state = new
                    {
                        activeGameExe = activeExe,
                        isMuted = _plugin.Store.Data.IsMuted,
                        vigemInstalled = File.Exists(@"C:\Windows\System32\drivers\ViGEmBus.sys"),
                        globalDefaults = _plugin.Store.Data.GlobalDefaults,
                        sessionOverrides = _plugin.Store.SessionOverrides,
                        effective = _plugin.Store.ResolveEffective(activeExe),
                        knownGames = _plugin.Store.Data.KnownGames.Values,
                        blacklist = _plugin.Store.Data.BlacklistedExes
                    };
                    await WriteTextAsync(res, JsonSerializer.Serialize(state), "application/json");
                    return;
                }
                if (path == "/api/test" && req.HttpMethod == "POST")
                {
                    var id = req.QueryString["id"] ?? "gunshot";
                    await _plugin.TestSequencer.PlayAsync(id);
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/session/save-game" && req.HttpMethod == "POST")
                {
                    _plugin.Store.SaveCurrentForGame(_plugin.ActiveGameExe);
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/session/save-default" && req.HttpMethod == "POST")
                {
                    _plugin.Store.SaveCurrentAsDefault(_plugin.ActiveGameExe);
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/session/clear" && req.HttpMethod == "POST")
                {
                    _plugin.Store.ClearSessionOverrides();
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/game/update" && req.HttpMethod == "POST")
                {
                    using var reader = new StreamReader(req.InputStream);
                    var payload = JsonSerializer.Deserialize<GameUpdateDto>(await reader.ReadToEndAsync());
                    if (payload != null && _plugin.Store.Data.KnownGames.TryGetValue(payload.ExeName, out var entry))
                    {
                        entry.Overrides = payload.Overrides ?? new HapticConfig();
                        _plugin.Store.Save();
                    }
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/game/clear" && req.HttpMethod == "POST")
                {
                    var exe = req.QueryString["exe"];
                    _plugin.Store.ClearGameSettings(exe);
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/blacklist/add" && req.HttpMethod == "POST")
                {
                    _plugin.Store.BlacklistExe(req.QueryString["exe"]);
                    await WriteTextAsync(res, "{\"ok\":true}", "application/json");
                    return;
                }
                if (path == "/api/blacklist/remove" && req.HttpMethod == "POST")
                {
                    var exe = req.QueryString["exe"];
                    if (!string.IsNullOrWhiteSpace(exe))
                    {
                        _plugin.Store.Data.BlacklistedExes.Remove(exe);
                        _plugin.Store.Save();
                    }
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

        private const string HtmlPage = @"<!DOCTYPE html>
<html>
<head>
<meta charset='utf-8'/>
<title>MX Game Feel — Settings</title>
<style>
  body { font-family: system-ui, sans-serif; background:#121318; color:#e7e9ee; max-width:960px; margin:24px auto; padding:0 16px; }
  .card { background:#1c1e26; border:1px solid #2b2f3c; border-radius:10px; padding:16px 20px; margin-bottom:18px; }
  h1, h2 { margin-top:0; }
  button { background:#2d6cdf; color:#fff; border:none; border-radius:6px; padding:8px 12px; cursor:pointer; margin:4px 4px 4px 0; }
  button.sec { background:#323747; }
  button.danger { background:#b93838; }
  select { background:#121318; color:#e7e9ee; border:1px solid #3a4052; border-radius:5px; padding:5px; }
  table { width:100%; border-collapse:collapse; margin-top:8px; }
  th, td { text-align:left; padding:8px 6px; border-bottom:1px solid #2b2f3c; font-size:14px; }
  .badge { display:inline-block; padding:2px 8px; border-radius:12px; font-size:12px; background:#2b2f3c; margin-left:8px; }
  .ok { background:#1f6f43; }
  .note { color:#9ca3b5; font-size:13px; }
  a { color:#6ea8fe; }
</style>
</head>
<body>
  <h1>MX Game Feel — Settings</h1>

  <div class='card'>
    <h2>Active Session Overrides <span id='active-game' class='badge'>No active game</span></h2>
    <p class='note'>Quick toggles on your mouse take priority over per-game and default settings for live testing.</p>
    <div id='session-info'>Loading...</div>
    <div style='margin-top:10px'>
      <button onclick='post(""/api/session/save-game"")'>Save Current Settings for Game</button>
      <button onclick='post(""/api/session/save-default"")'>Save Current Settings as Default</button>
      <button class='sec' onclick='post(""/api/session/clear"")'>Clear Session Overrides</button>
    </div>
  </div>

  <div class='card'>
    <h2>Test Haptic Pulses</h2>
    <button onclick='post(""/api/test?id=gunshot"")'>Gunshot</button>
    <button onclick='post(""/api/test?id=burst"")'>3-Round Burst</button>
    <button onclick='post(""/api/test?id=grenade"")'>Grenade Explosion</button>
    <button onclick='post(""/api/test?id=car_shift"")'>Car Gear Shift</button>
    <button onclick='post(""/api/test?id=damage"")'>Damage / Hit</button>
  </div>

  <div class='card'>
    <h2>Known Games (Auto-Discovered)</h2>
    <table>
      <thead><tr><th>Game</th><th>Sensitivity</th><th>Profile</th><th>Engine</th><th>Density</th><th>Actions</th></tr></thead>
      <tbody id='games-body'></tbody>
    </table>
  </div>

  <div class='card'>
    <h2>Optional: Native Controller Rumble Driver <span id='vigem-badge' class='badge'>Checking...</span></h2>
    <p>
      Want native gamepad rumble in supported mixed-input games? Install the optional
      <strong>ViGEmBus (v1.22.0)</strong> virtual controller driver. Once installed, MX Game Feel
      detects it automatically—no extra setup required.
    </p>
    <p class='note'>
      MX Game Feel works out of the box using Telemetry and Per-App Audio with zero extra drivers.
      ViGEmBus is an archived, Microsoft-signed open-source driver; as with any kernel driver, some
      strict anti-cheat systems may detect its presence.
    </p>
    <a href='https://github.com/nefarius/ViGEmBus/releases' target='_blank' rel='noopener'>
      Download ViGEmBus v1.22.0 from Official GitHub Releases &nearr;
    </a>
  </div>

  <div class='card'>
    <h2>Blacklisted Apps</h2>
    <div id='blacklist-box'></div>
  </div>

<script>
const opts = {
  Sensitivity: ['', 'Low', 'Medium', 'High'],
  Profile: ['', 'Balanced', 'FPS', 'Racing', 'RPG', 'Subtle'],
  Engine: ['', 'Auto', 'TelemetryOnly', 'AudioOnly'],
  Density: ['', 'Crisp', 'Balanced', 'Dense']
};

async function post(url, body) {
  await fetch(url, { method:'POST', headers: body ? {'Content-Type':'application/json'} : {}, body: body ? JSON.stringify(body) : undefined });
  if (!url.includes('/api/test')) await refresh();
}

function makeSelect(field, val, exe, currentOverrides) {
  const s = document.createElement('select');
  opts[field].forEach(o => {
    const el = document.createElement('option');
    el.value = o; el.textContent = o || '(Global)';
    if ((val || '') === o) el.selected = true;
    s.appendChild(el);
  });
  s.onchange = () => {
    const next = { ...currentOverrides, [field]: s.value || null };
    post('/api/game/update', { ExeName: exe, Overrides: next });
  };
  return s;
}

async function refresh() {
  const st = await (await fetch('/api/state')).json();
  document.getElementById('active-game').textContent = st.activeGameExe ? ('Active: ' + st.activeGameExe) : 'No active game';
  const b = document.getElementById('vigem-badge');
  b.textContent = st.vigemInstalled ? 'Installed' : 'Not Installed';
  b.className = 'badge' + (st.vigemInstalled ? ' ok' : '');

  const eff = st.effective;
  document.getElementById('session-info').textContent =
    `Effective → Sensitivity: ${eff.Sensitivity} | Profile: ${eff.Profile} | Engine: ${eff.Engine} | Density: ${eff.Density}`;

  const tb = document.getElementById('games-body');
  tb.innerHTML = '';
  st.knownGames.forEach(g => {
    const tr = document.createElement('tr');
    tr.innerHTML = `<td><strong>${g.DisplayName}</strong><div class='note'>${g.ExeName}.exe</div></td>`;
    ['Sensitivity', 'Profile', 'Engine', 'Density'].forEach(f => {
      const td = document.createElement('td');
      td.appendChild(makeSelect(f, g.Overrides[f], g.ExeName, g.Overrides));
      tr.appendChild(td);
    });
    const act = document.createElement('td');
    act.innerHTML = `<button class='sec' onclick='post(""/api/game/clear?exe=${encodeURIComponent(g.ExeName)}"")'>Clear</button>` +
                    `<button class='danger' onclick='post(""/api/blacklist/add?exe=${encodeURIComponent(g.ExeName)}"")'>Ignore</button>`;
    tr.appendChild(act);
    tb.appendChild(tr);
  });

  const bl = document.getElementById('blacklist-box');
  bl.innerHTML = st.blacklist.map(x =>
    `<span class='badge'>${x}.exe <a href='#' style='color:#ff8a8a;margin-left:4px' onclick='post(""/api/blacklist/remove?exe=${encodeURIComponent(x)}"");return false'>&times;</a></span>`
  ).join(' ');
}
refresh();
</script>
</body>
</html>";
    }
}
