# Undertow / 暗流

**Undertow** is a full underwater and anti-submarine warfare (ASW) expansion mod for **Nuclear Option** (`0.35`, BepInEx 5 + Blueprinter `2.2.0+`).

It introduces playable & AI submarines, dedicated ASW surface escorts and maritime patrol aircraft, a passive/active underwater acoustics & sonar picture integrated into the native M-key map, coastal VLF communications and SOSUS seabed listening arrays, physicalized torpedoes, depth charges, rocket-assisted torpedoes, SLBMs, strategic nuclear torpedoes with tsunami effects, layered underwater countermeasures, a unique flagship boss submarine (**K-99B Abyssal Lance**), and four built-in single-player/multiplayer missions on Ignus Archipelago.

---

## Key Features

- **Playable & AI Submarines**:
  - **BDF**: `Murmur` (conventional SSK, Rank 3), `Warden` (nuclear SSN/SSBN with `SLB-36` MIRV SLBM, Rank 4)
  - **PALA**: `Scylla` (conventional SSK, Rank 3), `Maelstrom` (nuclear SSGN with `Poseidon` 2 Mt nuclear torpedo & tsunami, Rank 4)
  - **Unique Mission / Editor Flagship**: **K-99B "Abyssal Lance" (`UT_K99B`)** (Rank 5) — submersible heavy arsenal flagship with a 200 km spine-mounted folding railgun (`AP` / `Flak` / 50 kt nuclear rounds), 352-cell layered SAM battery (`R9` / `NL98` / `SAM_IR1`), CIWS/laser/RAM point defence, electro-optical interceptor drone catapults, acoustic denial pulse, realistic 110 fps emergency crash-dive fortress retraction audio, and nuclear-threat evacuation vs. all-SAM-types layered intercept AI.
- **Dedicated ASW Surface & Air Units**:
  - Surface ships: **Fathom** (BDF ASW frigate) and **Dynamo-S** (PALA ASW destroyer) with hull/towed sonar, rocket-assisted torpedoes, anti-torpedo rockets, and helicopter hangars.
  - Aircraft (shared across both factions): **SH-52 Angler** (carrier-capable ASW helicopter with dipping sonar & sonobuoy rack) and **Skua MR-7** (land-runway high-subsonic maritime patrol aircraft with rotary sonobuoy launchers & MAD), plus VL-49 sonobuoy integration, heavy depth charges (`DCB-200`, `DCB-500`, `DCB-1500`, `DCB-C6`, nuclear `DCB-N15`), parachute-retarded dual-pattern active-search light torpedoes (`LT-324` 16 km / `LT-324G` 20 km; expanding spiral default & Soviet serpentine toggle), and multi-tier ASW racks for **C-75 Mercator** (up to 240 torpedoes or 672 depth charges), **SFB-81 Darkreach** (up to 20), and **AB-4 Alkyon** (up to 10).
- **Underwater Acoustics, VLF & SOSUS**:
  - Bathymetry-aware passive/active sonar, thermocline layer, cavitation & silent running, wire-guided torpedo control, physicalized countermeasures (`ATT-16`, `MD-6`, `NM-2`, `TD-1`, `ATR-10`), underwater nuclear shock coupling, and underwater atmosphere/visibility optics.
  - Coastal **VLF Communications Stations** (`UT_VlfStation`) and **SOSUS Seabed Arrays** (`UT_ArrayTerminal`) integrated with the M-key map & minimap.
- **Multiplayer & Dockyard Support**:
  - Requires **both host and clients** to run the same Undertow version (`isClientOrServer: Both`); host-advertised capabilities (`/uthelm35`, `/utfleet35`) strictly gate all mod features so clients never gain advantages on unmodded servers.
  - **Free rank-gated submarine helm (`H`)**: any player meeting the hull's rank requirement (Conventional Rank 3 / Nuclear Rank 4 / K-99B Rank 5) can helm any unoccupied allied submarine; server-authoritative exclusive locks prevent hijacking another player's submarine while allowing multiple players to command separate submarines simultaneously.
  - **Greycape Dockyard (`UT_Greycape`)** commissioning, strategic rearming, and disconnect AI takeover recovery.
- **4 Built-In Campaign Missions (EN / ZH)**:
  1. `Undertow 01 - Silent Hunt` (ASW introduction)
  2. `Undertow 02 - Undertow Strike` (Submarine strike)
  3. `Undertow 03 - Escalation: Undertow` (Full-scale air-sea-subsea war)
  4. `Undertow 04 - Operation: Abyssal Lance` (Storm raid featuring hidden deep-ocean K-99B)

---

## Installation

### Recommended: Nuclear Option Mod Manager (NOMM)
1. Install **BepInEx 5** and **Blueprinter `2.2.0+`** (`com.nikkorap.blueprinter`) via NOMM.
2. Search for **Undertow** (`Undertow.Core`) in NOMM and click **Install**.

### Manual Installation
1. Install **BepInEx 5** and **Blueprinter `2.2.0+`** into your Nuclear Option directory.
2. Download **`Undertow.zip`** from the [Releases](https://github.com/worldfish5212-design/Undertow/releases) page.
3. Extract `Undertow.zip` into `Nuclear Option/BepInEx/plugins/Undertow/` so `Undertow.Core.dll`, `Undertow_0.11.1.nobp`, `models/`, and `audio/` sit inside that folder.

---

## Building `Undertow.Core.dll` from Source

No IDE or external SDK is required on Windows — `build-core.ps1` uses the Windows .NET Framework 4.x C# compiler (`csc.exe`):

```powershell
powershell -ExecutionPolicy Bypass -File .\build-core.ps1 -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option"
```

- All plugin C# source code lives in `src/Undertow.Core/` with zero obfuscation.
- Unity Editor content-pipeline builders live in `unity/com.undertow.tools/Editor/` (`SurfaceVisualBuilder.cs`, `DamageSectionBuilder.cs`, `SectionGeometry.cs`, `FractureEnd.cs`, `AircraftStorePrices.cs`, etc.), and the standalone procedural surface-ship & fracture-cap generators live in `art/surface/models/tools/`, `art/surface/damage_sections.json`, and `art/breakup/`. Running `node tools/build_ships.js` inside `art/surface/models/` reproduces the original Fathom and Dynamo-S hull geometry and 4K texture atlases from scratch with zero third-party packages and zero stock game files.
- Mission definitions live in `missions/`, embedded icons/atlases/refit assets live in `resources/`, reproducible audio synthesis scripts live in `audio/scripts/`, and design documentation lives in `docs/SPEC.md`. When editing a mission containing Undertow custom units or facilities in the mission editor, Undertow writes a small sidecar file `<mission>.undertow.json` next to the mission file to preserve mod-specific metadata that the stock mission serializer drops.
- Large binary runtime assets (`Undertow_0.11.1.nobp`, K-99B & submarine damage `.glb` models, `.utmesh`/`.utrefit` meshes, and `.wav` masters) are packaged in the versioned **`Undertow.zip`** GitHub Release archive alongside the compiled `Undertow.Core.dll` (`manifests/release-v064.json` pins SHA-256 hashes for all 43 files).
- **Language (`Auto` / `English` / `Chinese`)**: All UI panels, K-99B fire-control console, mission objectives/briefings, tactical map overlays, and loading hints automatically render in **100% English** on non-Chinese systems and **Chinese** on Chinese systems (configurable via `Language` in `BepInEx/config/com.undertow.core.cfg`).

---

## AI Assistance Declaration

In full compliance with the **NOMNOM Mod Submission Acceptance Policy (Clause 1.2)**:

- **`isAiAssisted`: `True`**
- Substantial portions of the C# plugin codebase, Blender/procedural 3D models and textures, procedural audio synthesis scripts, mission layouts, automated regression tests, and documentation were authored and assembled with AI assistance (Antigravity / Gemini, OpenAI Codex, and Claude Code) under human design direction, playtesting, and review.
- No ripped or redistributed Shockfront Studios game files are included in this repository or release package; custom runtime units use Blueprinter and runtime Unity APIs.

---

## Credits & License

- Depends on [Blueprinter](https://github.com/nikkorap/NOBlueprinter-Releases) by **nikkorap** (declared as a NOMNOM dependency; not bundled).
- Source code and mod resources in this repository are released under the **MIT License** — see [LICENSE](LICENSE).
