# MX Game Feel

Low-latency, audio-driven haptic feedback for the **Logitech MX Master 4** — packaged as a standalone Logi Actions SDK plugin (`.lplug4`).

> **Zero drivers. Anti-cheat safe. 100% local.** MX Game Feel captures audio solely from apps you explicitly whitelist using Windows WASAPI Process Loopback and translates sharp transients and sub-bass impacts into native MX Master 4 haptic waveforms.

---

## Features

- **System-Volume Independent Per-Process Capture:** Uses native Windows WASAPI Process Loopback (`VAD\Process_Loopback`) so game haptics stay crisp even when your speakers or headphones are turned down or muted.
- **Anti-Cheat Safe by Design:** Zero kernel drivers, zero DLL injection, and zero memory reading. Window focus detection uses `PROCESS_QUERY_LIMITED_INFORMATION` only.
- **1024-pt 48-Band FFT 2D EQ (187.5 Hz):** Runs a 5.33 ms hop Radix-2 Cooley-Tukey FFT across 48 logarithmically spaced perceptual bands (20 Hz–10 kHz).
- **Independent Light & Heavy 2D Trigger Zones:** Drag and resize the **Light (Cyan)** and **Heavy (Purple)** frequency × volume boxes directly on the live 60 fps canvas.
- **Rapid-Fire Peak Re-Arm & Band-Flux DSP:** Tracks valley-to-peak dips between automatic weapon bursts (supporting cooldowns down to 20 ms) while filtering out steady background music and voice chatter.
- **Preset-First Architecture:** Ships with **5 built-in presets** (`Balanced`, `FPS`, `Racing`, `RPG`, `Subtle`) plus **unlimited custom presets**, Global Defaults, Per-Game overrides, and temporary Actions Ring session overrides.
- **Default-Deny App Whitelist:** Audio capture stays idle until you whitelist an app via the Settings UI or toggle it live from the Actions Ring.
- **Actions Ring Quick Controls & Dark Tile Fill Icons:** 9 one-tap commands styled with a cohesive monochrome Dark Tile Fill (`#1B1D24`) icon pack and non-activating Win32 game-safe toasts.
- **Local Settings Studio (`http://127.0.0.1:48921/`):** Logi Options+ cohesive interface with live 60 fps 2D EQ, 3-second Haptic Pulse Timeline, Haptic Test Studio, Live Diagnostics, and Auto / Light / Dark browser themeing.
- **Native Motor Strength Control:** Overall vibration strength is adjusted natively in **`Logi Options+ → MX Master 4 → Haptic Feedback`**.

---

## Requirements

- **OS:** Windows 10 (build 20348 or newer) or Windows 11
- **Hardware:** Logitech MX Master 4
- **Software:** Logi Options+ with Logi Plugin Service **6.4+**

---

## Installation

1. Download **`MXGameFeelPlugin.lplug4`** from the [GitHub Releases](https://github.com/japressley8/mx-game-feel/releases) page (or install from the Logi Options+ Marketplace once published).
2. Double-click `MXGameFeelPlugin.lplug4` to install it into Logi Options+.
3. Confirm haptic feedback strength is enabled in **`Logi Options+ → MX Master 4 → Haptic Feedback`**.
4. Add **MX Game Feel** actions (especially **Whitelist App**, **Profile**, **Mute**, and **Settings**) to your Actions Ring.
5. Focus your game and trigger **Whitelist App** (or open **Settings → + Add Game**) to enable audio-driven haptics for that app.

---

## Actions Ring Quick Controls

| Command | Description |
| --- | --- |
| **Mute** | Toggle MX Game Feel haptics on or off globally. |
| **Whitelist App** | Smart toggle to add or remove the currently focused app from the default-deny whitelist. |
| **Profile** | Cycle through built-in (`Balanced`, `FPS`, `Racing`, `RPG`, `Subtle`) and custom haptic presets. |
| **Sensitivity** | Cycle `Low` / `Medium` / `High` audio trigger thresholds. |
| **Density** | Cycle `Crisp` / `Balanced` / `Dense` cooldown scaling. |
| **Save Game** | Persist temporary Actions Ring session tweaks to the active whitelisted game. |
| **Save Default** | Persist temporary session tweaks as Global Defaults. |
| **Clear Game** | Reset the active whitelisted game back to Global Defaults. |
| **Settings** | Launch the local Settings Studio in your default browser (`http://127.0.0.1:48921/`). |

---

## How to Tune the 2D EQ

1. Open **Settings** from your Actions Ring to launch `http://127.0.0.1:48921/`.
2. Select a scope in **App Profile Scope**: **All Games (Global)** or any whitelisted game.
3. Choose a starting **Haptic Preset** (`Balanced`, `FPS`, `Racing`, `RPG`, or `Subtle`), or click **+ New Preset** / **Duplicate** to create your own recipe.
4. On the **Live 2D EQ & Trigger Zones** canvas:
   - **Drag inside** the Cyan (**Light**) or Purple (**Heavy**) box to move it across frequency (Hz) and volume threshold (%).
   - **Drag any edge or corner** to resize its frequency range or volume floor.
   - Watch the **3-second Haptic Pulse Timeline** and status pills (`LIGHT`, `HEAVY`, `MUSIC FILTERED`) while audio plays.
5. Adjust **Sensitivity** (shifts both thresholds) and **Density** (scales pulse cooldown) for quick feel tweaks.
6. Expand **Advanced Trigger Tuning** to dial in:
   - **Rapid-Fire Re-Arm Drop** (8%–45%): how much volume must dip between shots to re-arm.
   - **Music & Chatter Filter** (1.05×–2.60×): required transient jump above the local valley/floor.
   - **Pulse Cooldown** (20 ms–200 ms): minimum spacing between Light pulses.
   - **Light & Heavy Waveforms:** preview and assign any of the 7 native Logi haptic waveforms (plus **Double-Thump Overdrive** for Heavy impacts).
7. Use the **Haptic Test Studio** tab to fire sample pulses (`Single Gunshot`, `3-Round Burst`, `Grenade Explosion`, `Car Gear Shift`, `Damage / Shield Break`) directly on your MX Master 4.

> **Tip:** To adjust overall physical motor strength, go to **`Logi Options+ → MX Master 4 → Haptic Feedback`**.

---

## Building from Source

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- `LogiPluginTool` (`logiplugintool` global tool)

### Build, Pack & Verify

```powershell
dotnet clean "MXGameFeelPlugin\src\MXGameFeelPlugin.csproj" -c Release
dotnet build "MXGameFeelPlugin\src\MXGameFeelPlugin.csproj" -c Release
logiplugintool pack "MXGameFeelPlugin\bin\Release" "dist\MXGameFeelPlugin.lplug4"
logiplugintool verify "dist\MXGameFeelPlugin.lplug4"
```

---

## Privacy & Security

- **100% Local Processing:** All FFT analysis, preset storage, and UI serving happen locally on your machine.
- **Zero External Network Calls:** The plugin never contacts external servers or sends analytics.
- **Loopback-Only Settings Server:** The Settings Studio binds exclusively to `http://127.0.0.1:48921/` and starts on demand when you click **Settings**.
- **Default-Deny Audio Capture:** No app audio is captured unless you explicitly whitelist that executable.

---

## License

Released under the [MIT License](LICENSE). Copyright © 2026 Jacob Pressley.
