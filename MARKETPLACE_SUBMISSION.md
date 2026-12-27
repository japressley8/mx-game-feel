# MX Game Feel — Logi Options+ Marketplace Submission Kit

Ready-to-paste copy, metadata, capture checklist, and QA notes for submitting **MX Game Feel v1.0.0** to the Logitech Developer Portal / Logi Options+ Marketplace.

---

## 1. Plugin Metadata

| Field | Value |
| --- | --- |
| **Display Name** | `MX Game Feel` |
| **Package Name** | `MXGameFeel` |
| **Version** | `1.0.0` |
| **Package File** | `dist\MXGameFeelPlugin.lplug4` |
| **Author** | `Jacob Pressley` |
| **License** | `MIT` (`https://opensource.org/licenses/MIT`) |
| **Minimum Logi Plugin Service** | `6.4` |
| **Platform** | Windows (Windows 10 build 20348+ / Windows 11) |
| **Supported Devices** | `LoupedeckCtFamily` (Actions Ring & compatible haptic devices incl. MX Master 4) |
| **Has Haptic Mapping** | `true` (7 mapped haptic events) |
| **Homepage URL** | `https://github.com/japressley8/mx-game-feel` |
| **Support URL** | `https://github.com/japressley8/mx-game-feel/issues` |

---

## 2. Store Listing Copy

### Short Tagline (106 chars)
> Low-latency, audio-driven haptic feedback for MX Master 4 with a 48-band 2D EQ and Actions Ring controls.

### Full Store Description
> Bring tactile, audio-driven immersion to your **Logitech MX Master 4** with **MX Game Feel** — a standalone, zero-driver plugin powered by real-time Windows WASAPI Process Loopback audio analysis.
>
> **Feel Every Shot, Impact, and Engine Shift**
> MX Game Feel analyzes audio exclusively from apps you choose to whitelist using a 1024-point, 48-band FFT running at 187.5 Hz — completely independent of your Windows master volume. Sharp transients and deep sub-bass spikes are mapped cleanly to native MX Master 4 haptic waveforms with Rapid-Fire Peak Re-Arm and Band-Flux filtering so steady music and voice chat stay quiet.
>
> **Visual 2D EQ & Preset-First Workflow**
> Open the local Settings Studio (`http://127.0.0.1:48921/`) directly from your Actions Ring to drag and resize independent **Light (Cyan)** and **Heavy (Purple)** frequency × volume trigger zones across a live 60 fps spectrum analyzer and 3-second Haptic Pulse Timeline. Start with 5 tuned built-in presets (**Balanced**, **FPS**, **Racing**, **RPG**, **Subtle**) or create unlimited custom presets with optional per-game overrides.
>
> **Anti-Cheat Safe & 100% Private**
> No kernel drivers, no DLL injection, no background installers, and zero external network calls. Audio capture is strictly default-deny — nothing is analyzed until you add an app to your whitelist.
>
> *Adjust overall physical motor strength natively in Logi Options+ → MX Master 4 → Haptic Feedback.*

### Key Feature Bullets
- **Standalone `.lplug4` — Zero Drivers:** Pure .NET 10 Logi Actions SDK plugin using native Windows WASAPI Process Loopback.
- **System-Volume Independent:** Crisp game haptics even when speaker or headphone volume is lowered or muted.
- **48-Band 2D EQ & Live Pulse Timeline:** Drag and resize Light (Cyan) and Heavy (Purple) Hz × volume zones at 60 fps.
- **Rapid-Fire Peak Re-Arm & Music Filtering:** Tracks automatic bursts cleanly while rejecting steady background music and chatter.
- **Preset-First Architecture:** 5 built-in presets (`Balanced`, `FPS`, `Racing`, `RPG`, `Subtle`) + unlimited custom presets and per-game overrides.
- **Default-Deny App Whitelist:** Zero capture until you explicitly whitelist an app from the UI or the Actions Ring smart toggle.
- **Actions Ring Ready:** 9 commands with Dark Tile Fill (`#1B1D24`) monochrome icons and non-activating Win32 game-safe toasts.
- **Local Settings Studio:** Auto / Light / Dark browser themeing, Haptic Test Studio, and live FFT diagnostics on `http://127.0.0.1:48921/`.

---

## 3. How to Use (End-User Copy)

1. Install **MX Game Feel** in Logi Options+ and confirm motor strength is enabled under **`Logi Options+ → MX Master 4 → Haptic Feedback`**.
2. Add MX Game Feel actions (**Whitelist App**, **Profile**, **Mute**, **Sensitivity**, **Density**, **Settings**) to your Actions Ring.
3. Focus a game or app and tap **Whitelist App** (a game-safe corner toast confirms it is whitelisted).
4. Tap **Profile** to cycle between `Balanced`, `FPS`, `Racing`, `RPG`, `Subtle`, and any custom presets.
5. Tap **Settings** to open the local 2D EQ Studio (`http://127.0.0.1:48921/`), drag Light/Heavy trigger zones, preview waveforms in **Test Studio**, or save custom presets.

---

## 4. Screenshot & Demo Clip Capture Checklist

Capture clean `16:9` (e.g., `1920×1080` or `1280×720`) visuals before submitting:

- [ ] **Hero — Dark Mode 2D EQ UI:** Live 48-band spectrum with Cyan Light & Purple Heavy trigger boxes visible, 3-second Haptic Pulse Timeline showing active hits, and a whitelisted app pill active.
- [ ] **Light Mode 2D EQ UI:** Same view switched to Light theme to showcase Auto browser theme cohesion with Logi Options+.
- [ ] **Preset Manager & Advanced Drawer:** All 5 built-in preset cards (`Balanced`, `FPS`, `Racing`, `RPG`, `Subtle`) + a custom preset card, with the Advanced Trigger Tuning drawer expanded showing Rapid-Fire Re-Arm, Music Filter, Cooldown, and Waveform pickers.
- [ ] **Haptic Test Studio:** Test Studio tab showing the animated mouse ripple stage and all 5 sample waveform buttons.
- [ ] **Actions Ring + Dark Tile Fill Icons:** On-screen Actions Ring showing crisp monochrome Dark Tile Fill (`#1B1D24`) MX Game Feel icons on idle/hover bubbles (plus optional corner toast preview).
- [ ] **Optional Demo Clip (15–30s MP4/GIF):** Side-by-side clip dragging a 2D trigger box in real time while the Haptic Pulse Timeline logs live bursts.

---

## 5. QA Reviewer Notes

- **Standalone Package:** Single `.lplug4` bundle compiled against .NET 10 and `LogiPluginApi` 6.x. Requires no separate installer or helper daemon.
- **Zero Kernel Drivers / Zero Injection:** Uses standard documented Windows APIs only (`ActivateAudioInterfaceAsync` with `VAD\Process_Loopback` and `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)`). Safe for anti-cheat protected titles.
- **Zero External Network Calls:** The plugin performs no outbound HTTP/telemetry requests.
- **Localhost-Only Settings Server:** Binds strictly to `http://127.0.0.1:48921/` and starts on demand only when the user invokes the **Settings** command.
- **Default-Deny Capture:** Fresh installs have an empty whitelist; audio capture remains `Idle` until the user explicitly adds an app.
- **OS Requirement:** Windows 10 build 20348+ or Windows 11 (required by Windows WASAPI Process Loopback).
- **Haptic Mapping (`HasHapticMapping: true`):** Declares 7 events in `DefaultEventSource.yaml` mapped in `events\extra\eventMapping.yaml`:
  - `game_impact_light` → `subtle_collision`
  - `game_recoil` → `sharp_collision`
  - `game_impact_heavy` → `damp_collision`
  - `game_rumble_pulse` → `knock`
  - `game_state_clunk` → `sharp_state_change`
  - `game_state_damp` → `damp_state_change`
  - `game_alert_hit` → `angry_alert`
- **Quick QA Verification Steps:**
  1. Install `MXGameFeelPlugin.lplug4` and verify `MX Game Feel` appears with the Dark Tile Fill mouse-with-haptic-waves `256×256` icon.
  2. Invoke the **Settings** action to confirm `http://127.0.0.1:48921/` opens cleanly in both Light and Dark browser themes.
  3. Open **Test Studio** and click **Single Gunshot** or **Grenade Explosion** to verify immediate MX Master 4 haptic feedback.
  4. Optionally whitelist any local audio app via **+ Add Game** (or the **Whitelist App** Actions Ring toggle) and confirm the live 48-band 2D EQ animates and triggers pulses while audio plays.
