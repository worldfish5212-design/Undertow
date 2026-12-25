# Shared Contract (`docs/SPEC.md`)

> Maintained by **Antigravity (Gemini 4 Neon, Director)**. Both **Codex (`gpt-6.2-astra`)** and **Claude Code (`claude-fable-5-2`)** MUST treat this file as the single source of truth and strictly obey Section 2 file ownership boundaries.

## Core v0.0.67.0 / Pack 0.11.1

The Encyclopedia now covers 31 munitions and 12 platforms in English and Chinese. The original 24 missile indices stay fixed. Three optional K-99B shells, IRM-S2U and three sonobuoys follow as display-only entries. Aircraft racks share catalog text. Ship cards include carried stores alongside stock stations.

EO Interceptor shares a centered, deployed Rev15 mesh between combat and the showroom. Missile previews stay stationary and silent. Nuclear effect selection excludes every UT_ definition. Cards use model envelopes, store motion profiles and purchase prices where defined. Otherwise masses, prices and conventional TNT equivalents are nominal catalog figures. Damage and strategic release logic stay separate.

## Core v0.0.66.0 / Pack 0.11.1

Gate Core encyclopedia reads on loader readiness, including aircraft adoption and nuclear cache warmup. This prevents splash-screen preload errors and the Blueprinter flood warning.

## Core 0.0.65.0 / Pack 0.11.1

Choose the closest stock nuclear effect by yield ratio. Preserve unit root scale, authored particle scaling and stock cleanup. Supply kg TNT to MushroomCloud and kt to Shockwave before Start. This prevents map-wide smoke billboards while retaining individual MIRV effects and the shared damage budgets.

## Core 0.0.64 / Pack 0.11.1

Nuclear Option 0.35, Unity 6000.3.28f1. Core only. Prewarm stock nuclear effects and schedule server damage nearest first at 500 m/s, immediately eligible within 250 m, sharing six units and 36 parts per frame. Managed waves share the primary sweep, decals and cloud disruption within 900 m and six seconds when the primary yield is at least 80% of the new yield. Preserve individual burst visuals, damage and submerged coupling. Limit managed decorative building contacts to eight per frame. Show search controls for compatible stores below the active wire strip and fit English and Chinese steering hints to the remaining width.

## Core 0.0.63 / Pack 0.11.1

Target Nuclear Option 0.35 and Unity 6000.3.28f1. Retain the full-resolution Rev15 K-99B template for the session, parse on a worker, stage Unity uploads and load the destroyed railgun on first destruction. Exclude both retired aircraft from the pack and filter stale roster entries. Keep Auto, English and Chinese in one build, including boss controls and campaign objectives. Release requires bundle readback and the V063 live and desktop checks.

## 1. Goal & Scope
- **Feature / Milestone**: **Undertow v0.0.16 Stabilization, Bugfix, Automated Sonar & Sea-Power Targeting, Audio & Wake Overhaul** (pre-requisite polish milestone before advancing to full §7–§9 in-water torpedo physics).
- **Authoritative Design Reference**: `docs/DESIGN_v0.11_REVISION.md` (supersedes conflicting clauses in the 0.10.9 PDF).
- **Target Stack / Engine**:
  - Core 0.0.56 targets Nuclear Option `0.35`, Unity `6000.3.28f1`, BepInEx `5.4.x`, Blueprinter `2.2.0`, Harmony and Mirage.
  - **CRITICAL COMPILER CONSTRAINT**: `build.ps1` compiles `Undertow.Core.dll` and `Undertow.SelfTest.dll` using Windows `.NET Framework 4.x csc.exe` (**C# 5 language level ONLY**). **DO NOT** use C# 6+ syntax (`$"..."` interpolation, `?.` null-conditional, `=>` expression-bodied members, `nameof()`, `out var`, tuples, pattern matching, `using static`). Every `.cs` file MUST compile cleanly via `powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1`.
  - **NO BALANCE SIMULATION SCRIPTS**: The user owns all gameplay balance testing personally. Automated tests in `Undertow.SelfTest` are strictly functional/engineering verification checks.
- **Done Criteria (All 7 User-Reported Bugs + Design v0.11 Polish)**:
  1. **Zero X-ray / inside-out submarines**: `.utmesh` loader (`ModelPack.cs`) automatically detects and corrects inverted triangle winding against vertex normals; `UnitFactory.PackExpected()` searches `BepInEx\plugins` (including `com.nikkorap.blueprinter\addons`) for `Undertow_*.nobp`; missing `.nobp` produces a clear HUD/log diagnostic and `TorpedoRun` falls back cleanly instead of hard-blocking with `"请载入匹配的外观包"`.
  2. **Zero invisible guns / CIWS / stock warship combat AI on submarines (with Unique Boss Exception)**: All 4 regular playable/AI submarines (`UT_Murmur`, `UT_Scylla`, `UT_Warden`, `UT_Maelstrom`) strip/disable donor `Turret`, `Gun`, `MissileLauncher`, `Laser`, `FireControl`, `WeaponStation` (and clear `ship.weaponStations`) in both clone fallback (`UnitFactory.Build`), pack adoption (`UnitFactory.Adopt`), prefab builder (`SubmarinePrefabBuilder.cs`), runtime `SubmarinePlatform.Awake()`, and `StockTargeting.cs` guards — regular submarines NEVER carry CIWS or deck guns. **User-Approved Unique Boss-Class Exception**: The single special-mission unique raid-boss submarine (§24.2–§24.3) is explicitly permitted dedicated retractable armored CIWS mounts (operational only when surfaced / above retraction depth, stowed flush underwater) alongside its area air-defense VLS umbrella.
  3. **All 4 new aircraft visible in Mission Editor when content pack is installed**: Verify `.nobp` discovery & packaging (`dist\Undertow\Undertow_*.nobp` alongside `Undertow.Core.dll` + `models\*.utmesh`) and verify `UT_Angler`, `UT_SH90`, `UT_Gorgon`, `UT_Skua` register properly without duplicate-key collisions.
  4. **Maelstrom twin pump-jet & all 4 submarines underwater wake positioned strictly astern**: Donor `Corvette1` surface foam/spray suppressed underwater (and disabled/repositioned so no foam clouds sit ahead of Maelstrom's twin pump-jets); new `SubmarinePropWake` emits bubbles/cavitation strictly behind each rotor (`Propeller`, `Propeller_2`, ...) along `-Z` in ship space.
  5. **Automated Sea-Power-inspired Sonar, Radar Mast, Periscope & Bathymetric Shadow**:
     - Fix surface ship `TargetSize` (`> 0`) so active sonar reliably pings surface ships.
     - Implement submarine `MastKind.Radar` (28 km ships / 12 km masts, 2 s scan, immediate exact range/bearing/class/IFF) and `MastKind.Periscope` (12 km visual passive range/class/IFF) feeding directly into `c.Own`.
     - Implement continuous SNR-driven automated passive TMA (`SolutionPct 0..100%`, automatic ellipse convergence, automatic class & IFF progression without a hard 180 s + 30° turn wall) and rapid 1-to-2-ping active sonar lock (`BowArray` 12 km SSK / 15 km SSN).
     - Add lightweight 2D bathymetric acoustic shadow check (land blocks `0`, seabed ridge within 15 m attenuates `×0.35`) and toggleable bathymetry depth-zone tinting on `SonarPage` / `TacPlot`.
     - Add dashed ellipse + dashed velocity vector + `外推/COAST` visual cue when a track is coasting on TMA without live updates.
     - Update dipping sonar specs: **Angler 14 km active / 10 km passive** (2 active pings reach max fix accuracy / TQ5), **SH-90 Ibis 10 km active / 8 km passive**; dipping ground-speed degradation: **≤30 km/h full (`1.0`)**, **30–80 km/h smooth flow-noise degradation down to `0.25`**, **>80 km/h overspeed cable warning/cut**.
     - Raise Skua MR-7 personal active buoy limit to **64** (others remain 40; faction remains 120).
     - Set default SSK `BatteryEnduranceMultiplier` to `0.35` (configurable).
  6. **Sea Power-style Click-to-Target Map & Sonar Fire Control + Weapon Guidance Display**:
     - Every torpedo/missile in `InventoryPanel` and fire-control bar displays its bilingual **Guidance Type** from `docs/DESIGN_v0.11_REVISION.md`.
     - Left-clicking an enemy track/target on either the **Sonar Plot (`O`)** or **Native Map (`M`)** locks that target and displays live distance/range/solution; left-clicking empty sea on the **Sonar Plot** or **Native Map** (when a weapon is selected) immediately places a firing point with live range from the submarine (keeping `Alt+F9` as fallback), plus a compact Map Fire-Control bar (`已选型号 [制导方式] · 距离/射程 · 发射/清除`).
     - Tracks with `SolutionPct >= 45%` (or active/radar/periscope fix) are immediately fireable for homing weapons.
  7. **High-Impact Original Audio Suite (Fable 5.2) + Revised Economy & Disconnect Recovery**:
     - Replace soft `sonar_ping.wav` with punchy Sea-Power-inspired original ping + deep variant + echo confirmation + cavitation loop + hull creak + wire/overspeed warning + underwater detonation/implosion, all wired cleanly into runtime.
     - Decouple shipyard commissioning prices (`Scylla $100m`, `Murmur $120m`, `Warden $290m`, `Maelstrom $330m`) from kill score values (`$500m/$650m/$1800m/$2200m`), add faction donation/shipyard funding hook + 35%–50% reduced conventional ammo pricing + Forward Patrol / Carrier Strike Group spawn option alongside Greycape berth + session-scoped disconnect/reconnect recovery (`fleet.json` cross-session carry-over disabled by default unless explicitly opted in).

---

## 2. File Ownership (Do Not Cross Boundaries)
- **Claude Code (`claude-fable-5-2`) — Original Audio & Particle Art**:
  - Allowed write paths:
    - `art/refit/media/` (specifically `art/refit/media/src/`, `art/refit/media/out/`, `art/refit/media/preview/`, `art/refit/media/README.md`, `art/refit/media/check_report.txt`)
  - **FORBIDDEN**: Do NOT edit any `.cs`, `.ps1`, `.csproj`, `unity/`, or `docs/` files. Do NOT copy or sample any file from `Sea Power` or any third-party game — 100% original procedural synthesis!
- **Codex (`gpt-6.2-astra`) — Runtime Logic, UI, Prefab Builder, Build Wiring & Functional Tests**:
  - Allowed write paths:
    - `src/Undertow.Core/`
    - `src/Undertow.SelfTest/`
    - `unity/com.undertow.tools/Editor/SubmarinePrefabBuilder.cs`
    - `build.ps1` (ONLY to add the new embedded resource filenames from Section 3)
  - **FORBIDDEN**: Do NOT edit anything under `art/` or `docs/SPEC.md`. Do NOT write automated balance-simulation scripts.
- **Antigravity (`Gemini 4 Neon`) — Director, Design Docs & Integration**:
  - Owns `docs/SPEC.md`, `docs/DESIGN_v0.11_REVISION.md`, final build/packaging verification, visual/audio QA inspection, and Codex review orchestration.

---

## 3. Code ↔ Art / Audio Interface Contract

### 3.1 Embedded Audio & Particle Asset Paths (Exact Filenames)
All assets live under `art/refit/media/out/` and are embedded into `Undertow.Core.dll` by `build.ps1` with manifest resource prefix `Undertow.Refit.<filename>` (read via `RefitMedia.Read("<filename>")`):

| File (`art/refit/media/out/...`) | Resource Name | Format & Technical Spec | Runtime Consumer (`Codex`) |
| :--- | :--- | :--- | :--- |
| `sonar_ping.wav` | `Undertow.Refit.sonar_ping.wav` | PCM 16-bit, Mono, 44100 Hz, 1.60–1.90 s, peak `-1.5` to `-1.0 dBFS`, 0 clipped samples, zero-crossing start/end | `BoatPingSound` (shallow/shelf), `AnglerDippingRig` |
| `sonar_ping_deep.wav` | `Undertow.Refit.sonar_ping_deep.wav` | PCM 16-bit, Mono, 44100 Hz, 2.20–2.60 s, deeper cavernous reverb tail, peak `-1.5` to `-1.0 dBFS`, 0 clipped | `BoatPingSound` (deep zone >400 m) |
| `sonar_ping_echo.wav` | `Undertow.Refit.sonar_ping_echo.wav` | PCM 16-bit, Mono, 44100 Hz, 0.75–1.00 s, resonant metallic return cue, peak `-3.0` to `-2.0 dBFS`, 0 clipped | `BoatPingSound` / `HelmStation` on active echo hit (pitch shifted ±4% by target radial Doppler) |
| `cavitation_loop.wav` | `Undertow.Refit.cavitation_loop.wav` | PCM 16-bit, Mono, 44100 Hz, 3.00–4.00 s, **seamlessly loopable** (wrap delta < 32 LSB), low-freq turbulent prop rumble + hiss, peak `-4.0 dBFS` | `SubmarineAudio` looping source when `Boat.Cavitating == true` |
| `hull_creak.wav` | `Undertow.Refit.hull_creak.wav` | PCM 16-bit, Mono, 44100 Hz, 1.80–2.40 s, low metallic pressure-hull groan/creak, peak `-3.0 dBFS`, 0 clipped | `SubmarineAudio` periodic cue when `Depth > WorkingDepth` |
| `wire_warn.wav` | `Undertow.Refit.wire_warn.wav` | PCM 16-bit, Mono, 44100 Hz, 0.45–0.65 s, crisp twin-tone tactical alert beep, peak `-3.0 dBFS`, 0 clipped | `SubmarineAudio` on mast overspeed / wire tension / crush warning |
| `underwater_hit.wav` | `Undertow.Refit.underwater_hit.wav` | PCM 16-bit, Mono, 44100 Hz, 2.40–3.00 s, muffled distant underwater pressure thump + collapsing bulkhead crunch, peak `-1.5 dBFS`, 0 clipped | `TorpedoRun` hit resolution & submarine loss cue |
| `prop_bubbles.png` | `Undertow.Refit.prop_bubbles.png` | 512×512 RGBA PNG, 2×2 sprite atlas (256×256 per cell, TL=0, TR=1, BL=2, BR=3), straight alpha with edge color bleed (`RGB 205,236,248`), 0 alpha border seams | `SubmarinePropWake` behind `Propeller` & `Propeller_2` |
| `bubbles.png`, `boost.png`, `cavity.png` | `Undertow.Refit.<name>` | Existing 512×512 2×2 RGBA atlases (keep intact or refine cleanly without breaking existing `StoreWake.cs` UV grid) | `StoreWake.cs` & `SubmarinePropWake` |

### 3.2 Submarine Propeller & Wake Coordinate Conventions
- Unity Left-Handed coordinate system: `+Z` = Bow (forward), `-Z` = Stern (aft), `+Y` = Up, `+X` = Starboard, 1 unit = 1 meter.
- Submarine visible model root is `UT_Model`. Primary rotor transform is `Propeller`; secondary rotor (Maelstrom twin pump-jet) is `Propeller_2` (discovered via `ModelParts.Propeller` & `ModelParts.MorePropellers`).
- Each `SubmarinePropWake` emitter is parented to the boat/model and placed strictly **aft (`-Z`)** of each propeller/duct exit (at least `0.6 m` behind propeller rear mesh bound in local `-Z`), oriented along `-Z` (`localRotation = Quaternion.Euler(0f, 180f, 0f)`), emitting into World space (`ParticleSystemSimulationSpace.World`) so bubbles stream cleanly astern of both Maelstrom pump-jets and never billow over the stern hull.

### 3.3 Track & Sensor Shared Data Contract (`Undertow.Tracks` / `Undertow.Acoustics`)
- `Track` additions (keeping all existing public fields intact for backward compatibility):
  - `public float SolutionPct;` (`0..100`, derived continuously from covariance & active/radar/periscope updates)
  - `public string IdentifiedName;` (e.g. `"Dynamo"`, `"Argus"`, `"Scylla"`, `"Murmur"`, or `""` before `70%` solution)
  - `public TrackIff Iff;` (`Unknown`, `Hostile`, `Friendly`, `Neutral`)
  - `public bool Coasting;` (`true` when `now - Updated > 12.0` s on a track with motion/fix)
  - `public string SensorTag;` (`"PASSIVE"`, `"ACTIVE"`, `"RADAR"`, `"SCOPE"`, `"ESM"`, `"LINK"`)
- `TrackStoreCard` additions:
  - `public readonly string GuidanceZh, GuidanceEn;`
  - Exact strings per `docs/DESIGN_v0.11_REVISION.md` §3.1.
- `UnitFactory.ContentPackLoaded`: `public static bool ContentPackLoaded { get; }` so UI/diagnostics can cleanly report if `Undertow_*.nobp` is missing without breaking fallback firing.

---

## 4. Visual & Audio Direction (for Claude Code `claude-fable-5-2`)
- **Audio Mood**: Cold-War / near-future naval thriller (*Sea Power* / *Red October* / *Cold Waters* sonar room intensity — **100% original procedural synthesis via Python + numpy in `art/refit/media/src/gen_media.py`**).
  - `sonar_ping.wav` MUST feel authoritative, crisp, and metallic: fast `~2 ms` transient strike at `3.15–3.45 kHz` with subtle `~35 Hz` downward chirp and harmonic ping ring (`1.0×`, `1.5×`, `2.02×` partial shimmer), followed by sculpted underwater ocean multipath reflections and resonant decay (~1.75 s), strong loudness (`-1.2 dBFS` peak, ~`-13` to `-15 dBFS` RMS during main burst).
  - `sonar_ping_deep.wav`: slightly lower center frequency (`~2.75–3.05 kHz`), richer deep-ocean reverb tail (~2.4 s).
  - `sonar_ping_echo.wav`: crisp, slightly softer (~`-2.5 dBFS`) metallic return shimmer (~0.85 s) distinguishable immediately from the outgoing ping.
  - `cavitation_loop.wav`: seamless loop (crossfaded / periodic phase) of deep churning propeller turbulence + subtle high-frequency bubble-collapse crackle.
  - `hull_creak.wav`: eerie sub-bass + mid-metallic slow structural groan (plate stress resonance, not cartoon door creak).
  - `wire_warn.wav`: clean naval combat-information-center twin pulse (`1480 Hz` / `1860 Hz`, 2 short crisp bursts).
  - `underwater_hit.wav`: deep sub-50 Hz pressure shockwave thump followed 0.25 s later by tearing metal + muffled collapsing-compartment implosion pops.
- **Particle Art (`prop_bubbles.png`)**:
  - 512×512 RGBA, 2×2 atlas, cool sea-foam cyan-white (`#CDECF8` bleed), fine trailing micro-bubble clusters + soft turbulent wake wisps suitable for submerged twin pump-jet exhaust streams (NOT opaque cartoon snowballs!).
- **Verification Artifacts Required**:
  - Run Blender's Python (`"C:\Program Files\Blender Foundation\Blender 5.2\5.2\python\bin\python.exe"`) to generate all WAV/PNG files.
  - Generate `preview/audio_check.png` (waveforms + spectrograms for all 7 WAVs), `preview/prop_bubbles_sheet.png` (alpha & halo check on dark navy / mid ocean / white backgrounds), and `check_report.txt` listing exact sample rate, duration, peak dBFS, RMS dBFS, clip count (must be 0), and loop-seam LSB delta for `cavitation_loop.wav`.

---

## 5. Technical & Review Checklist (for Codex `gpt-6.2-astra`)
- **Build & C# 5 Safety**:
  - `powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1` must succeed with **0 errors** for both `Undertow.Core.dll` and `Undertow.SelfTest.dll`.
  - Verify `RefitMedia` loads ALL 7 new WAV clips cleanly (handling arbitrary RIFF chunks before `data`, returning non-null `AudioClip` or validated PCM sample counts).
- **Edge Cases & Error Handling**:
  - `.utmesh` winding check must check triangle-by-triangle or per-submesh average dot product against stored normals so already-correct `.utmesh` files are never flipped backward while inverted ones are fixed 100%.
  - Stripping donor weapons on submarines MUST NOT break `Ship.InitializeUnit`, `ShipPart` damage arrays, Mirage `NetworkIdentity` component indices, or `SetGlobalParticles` (null-safe cleanup, no null-reference exceptions on spawn or destruction).
  - Click-to-target on Native Map (`M`) MUST NOT hijack map clicks when the player is NOT seated in Undertow's Helm Station or when no submarine weapon is armed/selected; must remain safe alongside Naval Power.
  - Bathymetric shadow raymarch must gracefully degrade to `1.0` when `ISea.WaterDepth` returns `Infinity` (`FlatSea` / unloaded grid), sample at `<= 250 m` step (aligned with `WaterColumn.Grid` resolution, plus bounded grid land traversal) with strict finite loop bounds to keep frame budget `< 0.1 ms` and never step over narrow islands.
  - Session-scoped disconnect/reconnect (`FleetRegistry`) must keep `SinglePlayer` harbor tests working while preventing cross-match submarine carry-over by default (`CrossSessionFleet` config default `false`).
  - Donation-linked shipyard pricing: inspect `FactionHQ` / `Player` methods cleanly via safe reflection or compile-time reference; if vanilla has a faction fund donation method, integrate with it; otherwise provide a clean in-dock "捐献阵营船厂筹建金 / Fund Shipyard" step that transfers personal `Allocation` to `FactionHQ` / shipyard credit before purchasing at the reduced hull price.
- **Functional Automated Tests Required (NO Balance Scripts)**:
  - Add/update offline/fast checks in `Undertow.SelfTest` (or standalone C# verification test runner invoked via `csc` / SelfTest) verifying:
    1. Outward winding verification on all 4 `dist/Undertow/models/*.utmesh` meshes after `ModelPack` normalization.
    2. Surface ship `TargetSize > 0` and active sonar echo generation on surface ships within 1–2 pings.
    3. Automated passive TMA convergence (`SolutionPct` reaches fireable `>=45%` and identified `>=75%` within expected short time at mid/close range without requiring 180 s).
    4. Submarine Radar Mast (`MastKind.Radar`) and Periscope (`MastKind.Periscope`) instant range/class/IFF fixes into `c.Own`.
    5. Bathymetric acoustic shadow blocks through land (`0.0`) and attenuates over ridges (`0.35`).
    6. Dipping sonar speed curve: `<=30 km/h` -> `1.0`, `55 km/h` -> degraded, `>80 km/h` -> cable warning/cut; Angler `14/10 km` vs Ibis `10/8 km`; Angler 2-ping max precision.
    7. Skua MR-7 personal buoy cap `64` vs others `40` vs faction `120`.
    8. Weapon guidance labels non-empty for all submarine weapons; economy prices & kill-score decoupling match Section 1 / `DESIGN_v0.11_REVISION.md`.
- **Mandatory Codex Review Gate Criteria**:
  - Matches every asset path, resource name, coordinate convention, and public field in Section 3.
  - Zero `[BLOCKER]` correctness, NullReference, C# 5 build, networking safety, or memory-leak issues.


---

## 6. v0.0.17 Playtest Fixes & Tactical Visuals Addendum (Core `0.0.17` / Content `0.10.12`)

> **Orchestration Note**: Codex (`gpt-6.2-astra`) is temporarily at weekly quota; Claude Code (`claude-fable-5-2`) handles both Art/Audio (Track A: `art/refit/media/`) and C# Engineering/Tests/Independent Review (Track B: `src/`, `build.ps1`). Zero Unity `.nobp` rebuild required (`Content 0.10.12` remains valid).

### 6.1 New Procedural Media Contracts (Track A: `art/refit/media/`)
All existing 11 assets (`7 WAV + 4 PNG`) MUST remain byte-identical. Add 4 new 100% original procedural assets in `art/refit/media/out/` (embedded as `Undertow.Refit.<filename>` in `build.ps1`, raising required count from 11 to **15**):
1. `water_splash.png`: 512×512 RGBA8, 2×2 atlas (cells 0–3: upward breach spray jet, frothy foam crown, expanding water-surface spray ring, dissipating sea mist), straight alpha + bleed tint `RGB(220, 240, 248)`, outer border & cell seam alpha strictly `0`.
2. `missile_smoke.png`: 512×512 RGBA8, 2×2 atlas (cells 0–3: billowing rocket exhaust smoke puffs), straight alpha + bleed tint `RGB(232, 236, 240)`, outer border & cell seam alpha strictly `0`, soft volumetric clouds (not opaque hard circles).
3. `torpedo_launch.wav`: PCM 16-bit mono 44100 Hz, 1.35–1.55 s, peak `-2.2` to `-1.8 dBFS`, 0 clipped, zero-crossed ends. Compressed-air impulse ejection + muffled metallic hatch/tube clunk + underwater exit bubble rush.
4. `missile_breach.wav`: PCM 16-bit mono 44100 Hz, 2.30–2.60 s, peak `-1.7` to `-1.3 dBFS`, 0 clipped, zero-crossed ends. Water-surface breach splash roar (0–0.30 s) transitioning cleanly into punchy solid-rocket booster ignition crackle and rising thrust roar.
- Update `art/refit/media/src/gen_media.py`, `art/refit/media/check_report.txt`, `art/refit/media/README.md`, and generate preview sheets `art/refit/media/preview/v017_audio_check.png` and `art/refit/media/preview/v017_vfx_sheet.png`.

### 6.2 Torpedo Tube Launch Axis Fix (`BoatFittings.cs`, `TorpedoRun.cs`, `StoreDrill.cs`)
- **Root Cause**: `BoatFittings.TryGetOpeningDirection()` returned `modelRoot.TransformVector(-p.inset)` (the shutter's outward hull skin normal!), launching Scylla/Maelstrom torpedoes 60° upward and Warden/Murmur torpedoes ~83° sideways perpendicular to the hatch.
- **Contract**:
  - Add `BoatFittings.TryGetTubeLaunchDirection(int slot, out Vector3 worldDir)` reading authored `apertureAxis` if present in `doors.json` (which is `[0, 0, 1]` straight level forward for **Scylla** and **Maelstrom**).
  - For flank-bow tubes without explicit `apertureAxis` (**Murmur** and **Warden**, where `|apertureCenter.x| > 0.5`), compute level forward-canted tube vector in model space: `new Vector3(Mathf.Sign(apertureCenter.x) * Mathf.Sin(12f * Mathf.Deg2Rad), 0f, Mathf.Cos(12f * Mathf.Deg2Rad)).normalized` (`12°` outward to port/starboard, pitch `0°` level!).
  - `TorpedoRun` and `StoreDrill.Boat` MUST use `TryGetTubeLaunchDirection` for all non-VLS tube weapons (and `Vector3.up` for VLS).

### 6.3 Realistic Torpedo & Submarine-Launched Missile Kinematics, Animations & Water-Breach VFX (`TrackStoreCard.cs`, `TorpedoRun.cs`, `StoreWake.cs`, `Content/OrdnanceEffects.cs`)
- **Physical Speeds (replacing the old 5-second placeholder teleport)**:
  - Heavyweight conventional torpedoes (`HT-533`, `WH-650`): cruise `~26–28 m/s` (50–55 kt); ejection speed `6 m/s`, acceleration ramp `3.5 s`, yaw turn rate `22°/s`.
  - Lightweight ASW torpedoes (`LT-324`, `LT-324G`): cruise `~23 m/s` (45 kt); ejection/entry `8 m/s`, acceleration ramp `2.5 s`, yaw turn rate `30°/s`.
  - Supercavitating torpedoes (`ST-533`, `ST-533G`): ejection `8 m/s` (0.8 s) → booster ignition + acceleration ramp `2.2 s` → cruise `~103 m/s` (200 kt), yaw turn rate `14°/s` (`ST-533` straight inertial after brief alignment; `ST-533G` terminal turn).
  - Submarine-launched anti-ship/cruise missiles (`AShM-300T`, `AShM-300`, `AGM-99`): VLS cold-launch underwater ascent `18 m/s` straight up until `y >= seaY` → **Water-Breach Splash Plume VFX** (`water_splash.png` spray column + foam ring) + `missile_breach.wav` → 0.30 s booster ignition (locked to `missile_breach.wav` ignition crackle at `0.295 s`) + bright exhaust (`boost.png`) + billowing contrail (`missile_smoke.png`) → smooth pitch-over (`55°/s`) onto target bearing & ~35 m sea-skimming cruise altitude, accelerating smoothly over `3.5 s` to `~290 m/s` (Mach 0.85) with subtle bank during turns.
  - Rocket-assisted torpedo (`RDT-22`): VLS underwater ascent `18 m/s` → water breach VFX/SFX → rocket boost climb (`~260 m/s`) on ballistic arc (~350–650 m apex) → water entry splash near target (`water_splash.png`) → terminal underwater torpedo run (`24 m/s`).
  - Sub-launched IR SAM (`IRM-S2U`): angled tube exit → rise to surface (`20 m/s`) → water breach VFX/SFX → rapid booster ignition (`boost.png` + `missile_smoke.png`) accelerating to `~550 m/s`, smooth high-G intercept turn (`75°/s`) toward aerial target/point.
  - Depth charge (`DCB-200`): ballistic air drop → water entry splash → sink at `12 m/s`.
- **3D Animations**:
  - Torpedoes: attach compact animated contra-rotating tail propeller spinner (`tail_z`) rotating proportionally to real speed, smooth roll banking into turns (up to `±12°`), tube-mouth launch bubble burst (`torpedo_launch.wav` via `RefitMedia` gain budget + `bubbles.png` burst), continuous speed-scaled bubble/supercavity trail.
  - VLS Missiles: underwater rising bubble column while submerged, sea-surface breach splash + ring VFX at `y == seaY`, active rocket flame flicker + billowing smoke trail while airborne, smooth nose pitch-over and turn banking.
- **Audio Headroom**: ALL new SFX (`torpedo_launch.wav`, `missile_breach.wav`) MUST route through `RefitMedia`'s global gain budget so worst-case combined PCM superposition across pings, echoes, hits, launches, breaches, cavitation, and alerts remains strictly `< 0 dBFS`!

### 6.4 Ordnance & Sonobuoy Detection and Display on Sonar Page (`O`), ASW Page & Vanilla M-Map (`M`) (`Stores/OrdnanceTracker.cs`, `Display/TacticalMapOverlay.cs`, `Display/SonarPage.cs`, `Display/AswPage.cs`, `Stores/MapStorePoint.cs`)
- **Global Active Ordnance Tracking (`OrdnanceTracker`)**:
  - Every live `TorpedoRun` registers itself in `OrdnanceTracker` with real-time world `GlobalPosition`, `Velocity`, `HeadingDeg`, `IsMissile` (vs torpedo), `IsAirborne`, `Side` (`FactionHQ`), `Model`, and `AcousticSource` (for underwater torpedoes: `SourceKind.Torpedo` or dedicated high-noise source ~126 dB conventional / ~152 dB supercavitating so ALL sonars/buoys/ships/subs detect them naturally!).
  - **Torpedo Detection Visibility**: shown to a faction if (a) launched by that faction, OR (b) detected acoustically by any friendly submarine/ship/dipping sonar/sonobuoy (within acoustic detection range & not blocked by land/bathymetry!).
  - **Airborne Missile Radar Detection Visibility**: shown to a faction on the vanilla `M` map if (a) launched by that faction, OR (b) airborne (`Alt > 2 m`) and within radar detection horizon/range of any friendly radar-bearing unit (surface ship with active radar, aircraft with radar, ground radar, or submarine with `MastKind.Radar` exposed above surface; respecting sea-skimming horizon).
- **Sonobuoy Visibility**:
  - Friendly buoys (`BuoyState != Spent`): displayed on **Sonar Page (`O`)**, **ASW Page**, AND **Vanilla M-Map (`M`)** with buoy symbol + code (`P01`/`A02`/`T03`) + pinging ring when active.
  - Enemy buoys: displayed on Sonar Page (`O`), ASW Page, and Vanilla M-Map (`M`) when detected (splash heard acoustically, active buoy ping intercepted acoustically, or close visual/radar detection by friendly unit).
- **Rendering Style**:
  - **Vanilla M-Map (`DynamicMap`, `TacticalMapOverlay`)**: drawn for ANY player whose M-map is open (`DynamicMap.mapMaximized`, clipped strictly to map rectangle!), regardless of whether they are seated in a submarine, flying an aircraft, or spectating a faction:
    - Missiles: sleek angled Nuclear Option-style missile body + bright blue/white exhaust tail (red for hostile, blue/cyan for friendly).
    - Torpedoes: distinct torpedo dart + white/cyan bubble wake tail (red/orange for hostile, cyan for friendly).
    - Sonobuoys: crisp circle + dot + short ID tag (`P01`/`A02`, pulsing outer ring if active pinging).
  - **Sonar Page (`O`) & ASW Page**: draw visible torpedoes (dart + velocity tick + `TORP` label) and friendly/detected enemy buoys (`P01`/`A02`).

### 6.5 Vanilla M-Map Right-Click Weapon Targeting & Non-Overlapping Fire-Control Bar (`MapStorePoint.cs`, `HelmStation.cs`)
- **Root Cause**: Left-clicking unit/airbase icons on `DynamicMap` triggers vanilla `MapIcon.OnPointerClick` (`InputButton.Left` only!), switching spectator camera to that unit or opening Airbase Hangar (`"选择空军基地..."`) and kicking the player out of `HelmStation`.
- **Contract**:
  - Change M-Map submarine target locking & pin placement from **Left-Click** to **Right-Click (`mouseButton 1`) AFTER selecting a weapon** (`station.MapAim && TrackStoreCard.For(station.SelectedStore) != null`).
  - Left-Click & Left-Drag on the M-Map are restored to clean vanilla behavior (panning/inspecting) and remove the broken left-click `SelectFromMap` block.
  - In `HelmStation.MapPointerInputs` transpiler, suppress vanilla `Input.GetMouseButtonDown(1)` waypoint placement ONLY when `HelmStation.Instance && HelmStation.Instance.MapAim && TrackStoreCard.For(HelmStation.Instance.SelectedStore) != null` (so right-clicking to lock a target never drops unwanted white waypoints!).
  - In `MapStorePoint.OverControl`, allow right-clicks that hit `map.mapImage`, `map.iconLayer` children (`UnitMapIcon`), `map.infoLayer`, or `map.airbaseLayer` to resolve cleanly to the underlying enemy target/track or sea point, while still blocking clicks over our own fire-control bar or non-map HUD/menu panels!
  - Relocate the M-Map submarine fire-control bar from the bottom (`Screen.height - 76`, where it collided with `"选择空军基地..."`) to **top-center** (`y = 10`, width `min(760, Screen.width - 260)`, height `66`) with crisp text showing `"选武器后右键点敌目标或海面定距锁定"`.

### 6.6 Warden Periscope Depth Stabilization (`SubmarinePlatform.cs`)
- **Root Cause**: `Warden` has the lowest `ReserveBuoyancy (0.14)` and `VerticalDrag (0.0215)` of all 4 boats; routing active depth-control `ctl` through slow `Hull.Neutral / 12` slew limiting (`0.164 m/s³`) plus sluggish pitch spring (`0.25f * err`) caused 6–12 s phase lag, severe overshoot, and broaching above surface at Periscope Depth (`21.5 m`).
- **Contract**:
  - Keep main ballast `trim` realistic while allowing fast responsiveness near buoyancy changes (tighter `trim` tracking near periscope/surface transition) and decouple active hydroplane/fine control `ctl` slew rate (`ctlFill = Mathf.Max(fill, Hull.Mass * 1.35f)` so control response never starves on low-reserve-buoyancy hulls).
  - Strengthen pitch leveling to critically damped (`0.85f * err - 1.55f * pitchRate`), smoothly taper `pitchCmd` to `0` within `|e| < 4 m` of ordered depth when `!wantSurface`, and add proportional heave damping + soft upward-rate anti-broach clamp when approaching `Spec.PeriscopeDepth - 1.5 m` under a submerged depth order.
  - Verify via offline closed-loop physics simulation regression for all 4 boats (especially Warden diving from surface -> `21.5 m` and climbing from `60 m` -> `21.5 m` at `0 kt`, `10 kt`, and `30 kt`): settles within `±0.4 m` of `21.5 m` with zero broaching (`min Depth >= 16 m` during submerged hold).

### 6.7 Angler Dipping Sonar Cable Anti-Clipping (`AnglerDippingRig.cs`)
- **Root Cause**: `UT_DipExit` is at `(0, -1.00, 0)` inside the cabin (`1.22 m` above belly plane `y = -2.22`). Drawing a straight line from `exit.position` directly to the swayed probe pierced the solid belly skin outside the `±0.26 m` square hatch opening.
- **Contract**:
  - Read `port.bellyExit` (`(0, -2.22, 0)`) and tube aperture limit (`r <= 0.14 m`) from `Undertow.DippingRig.json` (with safe fallback).
  - Route the `LineRenderer` cleanly in 2 continuous segments: `exit.position` → **belly fairlead throat point** (in aircraft local space at `bellyY`, radially clamped to `<= 0.14 m` from `(0, bellyY, 0)` toward the probe) → smooth drooping catenary (6 points) down to `probeEye`.
  - Guarantee mathematically that the cable exit point at the belly plane ALWAYS remains strictly inside the open hatch aperture at all sway, pitch, and roll angles!

### 6.8 Air-Dropped Sonobuoy 3D Model & Drop Animation (`Content/SonobuoyVisual.cs`, `AcousticDriver.Air.cs`)
- Create a clean, cached procedural 3D sonobuoy visual spawned automatically via `BuoyField.OnDrop` (`AcousticDriver.Air.cs`):
  - Multi-part cylindrical A-size canister (~1.0 m tall, dark olive/slate body + high-visibility international orange/yellow flotation collar + whip VHF antenna) + deployable **drogue parachute** (4 shroud lines + bright canopy).
  - **Falling (`BuoyState.Falling`)**: ejects cleanly from aircraft belly/chute anchor (`BuoyPack` / bay / belly offset), carries initial aircraft horizontal velocity that smoothly drags down to the buoy's drop coordinates (`b.X, b.Z`), blossoms the parachute open in ~0.4 s, and descends smoothly to hit `Datum.LocalSeaY` right at `b.WetAt`.
  - **Water Entry Splash**: triggers a crisp `water_splash.png` mini splash burst on sea impact and detaches/hides the parachute.
  - **Floating (`Settling` / `Working`)**: floats upright at sea level with gentle wave bobbing & slight tilt; subtle active ping ring pulse when `BuoyType.Active && b.Pinging`; cleanly despawns on `BuoyState.Spent` or mission shutdown.
- **Version Bump**: Bump `UndertowPlugin.cs` (`BepInPlugin`, `AssemblyVersion`, `AssemblyFileVersion`, `AssemblyInformationalVersion`) to **`0.0.17`** / **`0.0.17.0`**.


---

## 7. v0.0.18 Immersion, Vanilla Missile Handoff, Underwater Camera & Propulsor Upgrade (Core `0.0.18` / Content `0.10.12`)

> **Orchestration Note**: Codex (`gpt-6.2-astra`) remains at quota; Claude Code (`claude-fable-5-2`) handles Track A (`art/refit/media/`) and Track B (`src/`, `build.ps1`) sequentially with strict disjoint write scopes, followed by Director independent code review, visual/audio QA, strict build, and full regression verification. **Zero Unity `.nobp` rebuild required** (`Content 0.10.12` remains valid).

### 7.1 Sea Power-Style Near-Field Active Sonar Audio & Punchy Torpedo Launch Audio (Track A: `art/refit/media/`)
All files remain 100% original procedural DSP in `art/refit/media/src/gen_media.py` (never sampled from external games), PCM 16-bit mono 44100 Hz, zero clipped samples, exact zero-crossed start/end, keeping `RefitMedia` worst-case combined mix headroom strictly `< 0 dBFS`:
1. **`sonar_ping.wav` (Shallow / Shelf Near-Field LFM Active Ping)**:
   - Modeled on the measured acoustic envelope of naval hull-mounted LFM active sonar: **1.00 s sustained linear-FM up-chirp from `3000 Hz` to `3500 Hz`** (`+500 Hz/s`, crisp `8 ms` raised-cosine attack, full sustained acoustic energy across the 1.00 s pulse, `12 ms` release — NOT a short 16 ms bell tap!).
   - **`0.200 s` delayed early multipath slapback reflection** (`-9.5 dB`, gently low-passed ~5.5 kHz) producing the characteristic dual-frequency trailing interference during the sweep and distinct `0.20 s` secondary tail (`3400→3500 Hz`) immediately after pulse shutoff.
   - Lush diffuse underwater ocean reverberation tail (`~0.85 s` decay after slapback) + subtle warm `500–750 Hz` hull/transducer water-coupling thrum (`-22 dB`).
   - Total duration `2.05–2.25 s`, peak `-1.40` to `-1.00 dBFS`, 0 clips.
2. **`sonar_ping_deep.wav` (Deep-Water `> 400 m` LFM Active Ping)**:
   - Deeper naval LFM up-chirp **`2550 Hz` to `3000 Hz`** (`1.05 s` sustained pulse + `0.240 s` early reflection `-10 dB` + deeper `1.20 s` bathyal ocean reverberation tail + low-mid transducer weight).
   - Total duration `2.45–2.70 s`, peak `-1.40` to `-1.00 dBFS`, 0 clips.
3. **`sonar_ping_echo.wav` (Target Hull LFM Return Echo)**:
   - Crisp returning LFM echo **`3080 Hz` to `3420 Hz`** (`0.45 s` compact up-chirp with twin closely spaced hull highlight shimmer and soft water decay), total duration `0.95–1.15 s`, peak `-2.20` to `-1.60 dBFS`, 0 clips.
4. **`torpedo_launch.wav` (Tube Ejection Polish)**:
   - Keep `1.35–1.55 s`, peak `-2.00` to `-1.60 dBFS`, 0 clips, zero-crossed ends — ensure strong, unmistakable compressed-air impulse valve slam (`0.00–0.12 s`) + low-mid metallic tube ejection thump (`80–260 Hz`) + vigorous underwater bubble-slug rush (`0.12–1.35 s`) so it reads clearly even over cabin/ocean rumble.
5. **All other 11 existing files** (`cavitation_loop.wav`, `hull_creak.wav`, `wire_warn.wav`, `underwater_hit.wav`, `missile_breach.wav`, `bubbles.png`, `boost.png`, `cavity.png`, `prop_bubbles.png`, `water_splash.png`, `missile_smoke.png`) MUST remain byte-identical!
6. Update `PINNED_SHA256` in `gen_media.py`, `check_report.txt`, `README.md`, and regenerate `preview/audio_check.png` + `preview/v018_sonar_check.png` (showing time waveform + linear-FM spectrogram of the new `sonar_ping`, `sonar_ping_deep`, `sonar_ping_echo`, and `torpedo_launch` cues).

### 7.2 Warden Pumpjet 3D Model Upgrade & Full-Nozzle Submarine Propeller Bubbles (`Content/BoatPropulsorRefit.cs`, `Content/SubmarinePropWake.cs`, `Content/UnitFactory.cs`)
- **Root Cause**: `Warden`'s `Duct` was an 8-sided coarse octagon and `Propeller` was a 6-sided hub with blocky flat fins. Meanwhile, `SubmarinePropWake` spawned tiny `0.08 m` pinhole emitters floating `0.65 m` behind a `5.36 m` (`Warden`) or `3.78 m` (`Maelstrom`) duct, making the bubble stream look tiny and disconnected from the pumpjet.
- **Contract**:
  - **New `BoatPropulsorRefit.cs`**: Automatically upgrades `UT_Warden`'s `Duct` and `Propeller` meshes at runtime (works with BOTH `Undertow_0.10.12.nobp` and `Warden.utmesh`, zero `.nobp` rebuild!).
    - Measures existing `Duct` (`R_outer ≈ 2.68 m`, `z ∈ [-55.55, -50.50]`) and `Propeller` (`pivot z ≈ -52.35`) bounds so geometry aligns flush with the stern hull.
    - Replaces `Duct` with a **32-segment smooth hydrodynamic airfoil-section ring shroud** (rounded inlet lip, convergent nozzle exit, smooth normals, outward winding verified) preserving BOTH material slots (`submesh 0` main dark duct + `submesh 1` outer hazard warning band) PLUS **11 streamlined cambered radial stator vanes** bridging the inner shroud wall to the central stern tailcone boss.
    - Replaces `Propeller` with a **24-segment smooth parabolic/ogive tailcone spinner hub** + **9 skewed, twisted, cambered hydrofoil rotor blades** fitting inside the shroud with clean radial tip clearance (`~0.94 * innerRadius`). All generated meshes use `hideFlags = HideFlags.HideAndDontSave`.
  - **Upgrade `SubmarinePropWake.cs`**:
    - Measure each propulsor's actual transverse radius `R` from `duct` (or `rotor` if open propeller) `MeshFilter` bounds (`Warden` ~2.3–2.68 m, `Maelstrom` twin ~1.6–1.89 m, `Scylla`/`Murmur` ~2.0–2.2 m).
    - Anchor emitters **right at the nozzle exit plane** (`rearZ + 0.35 m` inside shrouded ducts, `rearZ + 0.15 m` on open propellers — eliminating the disconnected `-0.65 m` gap!).
    - Configure **full-nozzle wash emitter** (`prop_bubbles`): `shape.shapeType = Cone`, `shape.radius = R * 0.66f`, `shape.radiusThickness = 0.65f` (annular swept disc matching blade tips & shroud exit!), `angle = 9f`, `startSpeed = (3.0f, 6.5f)`, `startSize = (0.50f * R, 0.95f * R)` growing `2.1×` over `2.4–3.6 s` lifetime, `maxParticles = 260`, plus a **cavitation/vortex stream** (`cavity`) with `shape.radius = R * 0.42f`, `startSize = (0.45f * R, 0.85f * R)`, `maxParticles = 220`, driven smoothly by real speed and cavitation ratio!

### 7.3 Real Vanilla Missile Handoff for `AShM-300`, `AShM-300T`, `AGM-99`, `IRM-S2U` (`Stores/StockMissileHandoff.cs`, `Stores/TorpedoRun.cs`)
- **Root Cause**: `StoreDrill.VisualPrefab` cloned static mesh renderers from stock `AShM-300` without `Missile`, `VLSBooster`, `FoldingFin`, `AudioSource`, or `Warhead`, leaving the booster permanently stuck on, wings folded, silent flight, and no explosion VFX.
- **Contract**:
  - Submarine VLS/tube cold-launch underwater ascent (`Stage.Ascent`) + sea-surface **Water-Breach Splash Plume VFX** (`OrdnanceEffects.Breach`) + `missile_breach.wav` stays intact for dramatic submerged launch visuals!
  - Immediately upon water breach (`BreachedNow`, `y >= 0`) — or immediately on deck/surface launch for non-submerged platforms — **`StockMissileHandoff.TryHandOff(...)`** resolves the matching vanilla `MissileDefinition` from `Encyclopedia.i.missiles` / `Resources.FindObjectsOfTypeAll<MissileDefinition>()` / `WeaponInfo`:
    - `AShM-300` & `AShM-300T` → stock **`AShM-300`** (which natively carries `VLSBooster` + folding wings + flight audio + `Warhead.Detonate`!).
    - `AGM-99` → stock **`AGM-99`** (if present in vanilla Encyclopedia; fallback to `AShM-300` or kinematic `TorpedoRun`).
    - `IRM-S2U` → stock **`IRM-S2`** (or `IRM-S1` / `AIM-9` IR SAM fallback).
  - Spawns the real vanilla `Missile` on `IsServer` via **`NetworkSceneSingleton<Spawner>.i.SpawnMissile(def, spawnLocalPos, launchRot, launchVel, targetUnit, sender)`** cleanly above sea level (`y = Datum.LocalSeaY + 3.5f`, `launchRot` pitched ~82° vertically toward target bearing for `VLSBooster` missiles or pitched ~55° toward target for non-booster missiles, `launchVel = launchDir * 24f`).
  - Because `sender` is a `Ship` (not `Aircraft` and not `null`), vanilla `VLSBooster.VLSBooster_OnInitialize` keeps `boosterIsAttached = true`, automatically firing the booster, **physically jettisoning the solid rocket booster into the sea**, **unfolding the wings (`DeployFins`)**, playing **full vanilla booster + jet flight + detonation audio**, showing **native vanilla M-map icon + radar tracking + native left-click 3rd-person follow camera (with enemy lost-lock freeze)**, and detonating with **full vanilla `Warhead.Detonate` explosions**!
  - Attach **`SubLaunchGuidanceBridge : MonoBehaviour`** to the spawned vanilla `Missile` to inject the player's exact locked sonar track OR map-pin `GlobalPosition` into `missile.SetAimpoint(goal, vel)` and seeker `knownPos` (via cached `HarmonyLib.AccessTools.Field` on `OpticalSeekerCruiseMissile` / `OpticalSeeker` / `ARHSeeker` / `IRSeeker`) right after `LocalStart()` — and for `AShM-300T`, continuously update midcourse `knownPos` from the launching submarine's sonar `Track` when no vanilla `Unit` target was locked!
  - If `OrdnanceFollowCamera` was currently following the ascending capsule at the moment of breach, seamlessly transfer the camera to the newly spawned vanilla `Missile` via `CameraStateManager.i.SetFollowingUnit(spawnedMissile)`!
  - Cleanly terminate the temporary underwater capsule (`TorpedoRun` marks resolved/handed-off, removes its temporary `OrdnanceEntry` and mesh so there is zero duplicate icon or ghost mesh).
  - For **`RDT-22`** (custom 2-stage rocket torpedo with no vanilla counterpart): add a 3D spatial rocket flight sound during airborne flight (`Stage.Flight`) + real physical collision & vanilla underwater detonation on terminal torpedo impact.
  - Keep safe offline/fallback fallback to kinematic `TorpedoRun` whenever `Spawner.i == null` or the stock `MissileDefinition` cannot be resolved (so all offline regression checks stay 100% green).

### 7.4 Real Physical Hull Collision & Vanilla Detonation VFX for Torpedoes (`Stores/TorpedoRun.cs`, `Content/OrdnanceEffects.cs`)
- **Root Cause**: `TorpedoRun` previously only detonated when reaching within `12 m` of the target ship's center transform, allowing torpedoes to clip 50–100 m inside enemy hulls and deal damage with no explosion VFX.
- **Contract**:
  - Once `armed` (`Stage.Run` / `Stage.Terminal` / `Stage.Sink`, and `Elapsed >= 1.0f` so it never self-hits `sender`):
    - On every step (`prevLocal -> currLocal`), run real physical hit checks using Nuclear Option's collision mask (`~PhysicsLayers.ExclusionZonesMask.value`):
      1. **`Physics.SphereCastAll(prevLocal, 0.45f, stepDir, stepLen, mask)`** + **`Physics.OverlapSphere(currLocal, 0.70f, mask)`**, accepting the nearest collider belonging to an eligible enemy `Unit` (`Eligible(unit)`).
      2. **Under-keel magnetic proximity fuse**: for nearby eligible enemy ships within `maxRadius + 15 m`, compute closest point on active `ShipPart`/`UnitPart` colliders; if within `3.2 m` horizontally/vertically under or beside the hull, trigger detonation cleanly at that closest hull point!
    - Detonate immediately at the **exact outer hull contact point `hitPoint`** (never clipping to the ship's center!), applying damage directly to the physically struck `UnitPart` (falling back to nearest live `UnitPart` to `hitPoint` if needed), respecting existing `SurfaceEscort` / `StoreDrillHistory` countermeasure interception tokens!
  - **Real Explosion VFX (`OrdnanceEffects.DetonateUnderwater(Vector3 localPos, Vector3 normal, bool hitHull)`)**:
    - Cache Nuclear Option's stock `Missile.Warhead.underwaterEffect` and `armorEffect` prefabs safely from loaded `Encyclopedia.i.missiles` (read-only prefab reference).
    - On torpedo impact, instantiate stock `underwaterEffect` at `(hitPoint.x, Datum.LocalSeaY, hitPoint.z)` (towering naval underwater detonation geyser!) AND stock `armorEffect` at `hitPoint` (if `hitHull`), with automatic cleanup (`Destroy(..., 25f)`) and procedural `OrdnanceEffects.Plume(surface, 1.8f, true)` fallback if stock prefabs aren't loaded, PLUS `RefitMedia.PlayHit(hitPoint)`!

### 7.5 Vanilla Free Camera Underwater Unlock (`Platform/UnderwaterFreeCamera.cs`)
- **Root Cause**: `CameraFreeState.UpdateState` clamps `pos.y >= Datum.LocalSeaY + 1.7f` (`IL_039E`), blocking Free Camera from diving underwater even though `CameraStateManager.LateUpdate` already natively supports underwater skybox (`waterSky`) and underwater fog (`fogColor(0, 0.25, 0.35), fogDensity 0.05`) and `CameraFreeState` already linecasts `PhysicsLayers.StaticsMask` for terrain/seabed collision!
- **Contract**:
  - Harmony transpiler on `CameraFreeState.UpdateState(CameraStateManager)` replacing `Datum.get_LocalSeaY()` (specifically the sea-level floor clamp) with `UnderwaterFreeCamera.SeaFloorY()` returning `Datum.LocalSeaY - 1200f`.
  - Existing `PhysicsLayers.StaticsMask` terrain linecast (`hit.point.y + 1.7f`) stays untouched so Free Camera smoothly dives underwater, triggers vanilla underwater lighting/fog naturally, and still stops `1.7 m` above the real seabed without clipping under the map!
  - Installed cleanly in `UndertowPlugin.Awake()`.

### 7.6 M-Map Left-Click Third-Person Weapon Follow Camera & Enemy Lost-Lock Hold (`Display/OrdnanceFollowCamera.cs`, `Display/TacticalMapOverlay.cs`)
- **Contract**:
  - Add **`OrdnanceFollowCamera : CameraBaseState`** (registered singleton plugged into `CameraStateManager.i.SwitchState(...)`):
    - Smooth 3rd-person orbit camera around any active `OrdnanceEntry` (works seamlessly BOTH underwater and above water!).
    - Supports right-drag orbit pan/tilt (`Mouse X` / `Mouse Y`), mouse wheel distance zoom (`6 m` – `120 m`), smooth velocity follow, and clean exit (`Switch View` / `Esc` / `DynamicMap` selecting another unit / `HelmStation` boarding).
    - **Friendly weapon (`entry.Side == localSide`)**: tracks continuously until impact/end; on impact, holds at the detonation position for `2.5 s` (watching the explosion geyser!) before smoothly handing off to `CameraStateManager.i.freeState`.
    - **Enemy weapon (`entry.Side != localSide`)**: matches vanilla `CameraStateManager.FollowCheck()` rules strictly — tracks ONLY while `entry.VisibleTo(localSide, OrdnanceTracker.Now)` is `true`! The instant sonar/radar detection is lost, IMMEDIATELY stops updating from truth position and switches to `CameraStateManager.i.freeState` stationary at the **last detected position**!
    - **Seamless Vanilla Missile Handoff**: if the followed `OrdnanceEntry` hands off to a spawned vanilla `Missile` at water breach, immediately calls `CameraStateManager.i.SetFollowingUnit(spawnedMissile)` so the spectator stays seamlessly locked onto the vanilla missile!
  - In **`TacticalMapOverlay.cs`**:
    - Detect short left-click (`Input.GetMouseButtonDown(0)` / up within `6 px` and `0.45 s`, inside map rectangle, NOT over `MapStorePoint.OverBar()` and NOT when a `CombatHUD` local aircraft pilot is using left-click for cockpit target selection — wait: match vanilla `UnitMapIcon`: when spectating or in submarine helm / free camera, left-clicking within `20 px` of a visible `OrdnanceEntry` enters `OrdnanceFollowCamera`!).
    - Minimize M-Map or keep vanilla behavior consistent (match `UnitMapIcon`: switches camera immediately; right-click weapon aiming remains 100% untouched!).

### 7.7 Remove 3D World Floating Weapon Banners & Boost Near-Field Sonar / Torpedo Launch Audio (`Helm/HelmHud.cs`, `Content/RefitMedia.cs`, `Stores/TorpedoRun.cs`, `Stores/StoreDrill.cs`)
- **Remove 3D Floating Label**: Remove `ShowOwnStore(station.VisibleRun, k)` rendering in `HelmHud.Draw()` so `"AShM-300 · 在途"` / `"ST-533 · 在途"` no longer floats in the 3D third-person viewport (status remains visible in the Helm HUD alert line, Sonar Page, and M-Map).
- **Near-Field Active Sonar Presence (`RefitMedia.cs` `BoatPingSound`)**: Raise `minDistance = 45f`, `maxDistance = 900f` (Logarithmic rolloff) while keeping `spatialBlend = 0f` when seated in the pinging submarine, so both helm operators and close external/free-cam spectators hear the full Sea Power-style near-field LFM ping!
- **Torpedo Tube Launch Audio (`RefitMedia.cs`, `OrdnanceEffects.cs`, `TorpedoRun.cs`, `StoreDrill.cs`)**:
  - Update `RefitMedia.PlayLaunch(Vector3 position, bool ownBoat = false)`: use `spatialBlend = ownBoat ? 0.15f : 1f`, `minDistance = 50f`, `maxDistance = 1200f`, `rolloffMode = AudioRolloffMode.Logarithmic`, `LaunchGain = 0.36f` (verified `< 0 dBFS` within the shared `SpatialBudget = 0.50f`!).
  - In `TorpedoRun.LeaveBoat()`: ALWAYS trigger `OrdnanceEffects.LaunchBurst(origin, direction, ownBoat)` for ALL tube-launched weapons (and underwater VLS cold-launches), removing the overly strict `from.y < -.3f` skip on tubes!
  - In `StoreDrill.Boat()`: ALSO play `RefitMedia.PlayLaunch(start, true)` when discharging countermeasures/decoys from tubes!
- **Version Bump**: Bump `UndertowPlugin.cs` (`BepInPlugin`, `AssemblyVersion`, `AssemblyFileVersion`, `AssemblyInformationalVersion`) to **`0.0.18`** / **`0.0.18.0`**.
- **Verification**: Add `src/Undertow.SelfTest/V018RegressionChecks.cs` and `src/Undertow.SelfTest/run-v018.ps1` covering ALL 7.1–7.7 contracts (strictly engineering/functional checks, zero balance scripts), keeping `run-v016.ps1` and `run-v017.ps1` passing cleanly!

---

## 8. Core `0.0.19` / Content `0.10.12` — Native Physicalized Torpedoes, Built-in Rotor Spin, Running Audio, Strict Cavitation Wake & Sea Power Flank Launch

**Pack policy**: ZERO `.nobp` rebuild required. All fixes ship purely in `Undertow.Core.dll` (`0.0.19` / `0.0.19.0`) + two new embedded looping audio clips (`17/17` `Undertow.Refit.*` resources).

### 8.1 Built-in Torpedo Tail Rotor Extraction & Spin (`Content/OrdnanceEffects.cs`)
- **Root Cause**: `OrdnanceEffects.AttachPropeller` previously bolted two procedural boxy 2-blade cube propellers behind the torpedo's tail nozzle while leaving the torpedo mesh's own built-in bronze blades (`st_ht533` 9-blade shrouded rotor, `st_wh650` 6+5 contra-rotating rotors, `st_lt324`/`st_lt324g` 7-blade shrouded rotor) completely static.
- **Contract**:
  - Replace procedural cube propeller attachment with **`TorpedoRotorExtractor`** (pure connected-component mesh splitter, cached per source `Mesh` with `HideFlags.HideAndDontSave`, testable offline against raw `art/stores/models/build/st_*.json` geometry):
    - Splits disconnected tail blade components (8-vertex, 12-triangle radial plates located in the aft rotor zone, excluding nozzle shroud, fins, body shell, and center hub) out of `<id>_LOD0`:
      - `HT-533` (`st_ht533`): extracts all **9** shrouded bronze blades into one spinning child `UT_Rotor_Fore` centered at `(0, 0, zCenter)` inside the shroud.
      - `WH-650` (`st_wh650`): extracts the **6** forward blades into `UT_Rotor_Fore` and the **5** aft blades into `UT_Rotor_Aft` (spinning contra-rotating at opposite signs!).
      - `LT-324` & `LT-324G` (`st_lt324`, `st_lt324g`): extracts all **7** shrouded bronze blades into `UT_Rotor_Fore` inside the shroud.
      - Rocket-nozzle torpedoes (`ST-533` / `st_riptide`, `ST-533G` / `st_sailfish`, `RDT-22` / `st_rdt22` airborne): **ZERO** extra propellers attached (only `RDT-22` terminal underwater torpedo phase spins if blade components exist, otherwise none — never boxy cubes protruding from a nozzle!).
    - Rebuilds the remaining static hull/shroud `Mesh` (preserving exact vertices, normals, UVs, and submeshes/materials!) so zero duplicate static blades remain inside the shroud.
    - Removes all procedural cube-blade generation (`Cube()`/`Piece()`/`Rotor()`) so extra propellers can NEVER appear behind any torpedo shroud.
    - `OrdnanceSpinner` smoothly ramps rotor angular velocity with torpedo water speed (`RateFor(speed / cruise)`), stops immediately above water or on disable.

### 8.2 Looping Underwater Torpedo Propulsion Audio (`art/refit/media/src/gen_media.py`, `Content/RefitMedia.cs`, `Content/OrdnanceEffects.cs`, `build.ps1`)
- **Assets**: Add two seamless-looping mono 16-bit 44.1 kHz WAV files in `art/refit/media/out/` (leaving all 15 existing WAV/PNG files **byte-identical**):
  1. `torpedo_run.wav` (`3.0 s` exact loop): realistic underwater electric/thermal torpedo drive — shaft fundamental + multi-blade blade-pass harmonics (220–900 Hz) + high-RPM impeller whine + hydrodynamic flow wash, loop boundary discontinuity `< 0.002` linear, peak `< -3 dBFS`, zero clipping.
  2. `torpedo_supercav.wav` (`2.5 s` exact loop): supercavitating rocket torpedo underwater roar — intense broadband gas-cavity hiss (600–6000 Hz) + submerged solid-rocket chamber rumble (80–350 Hz) + cavitation crackle, loop boundary discontinuity `< 0.002` linear, peak `< -3 dBFS`, zero clipping.
- **Embedding**: Update `build.ps1` `$refitMedia` list from `15` → **`17`** (`Undertow.Refit.torpedo_run.wav`, `Undertow.Refit.torpedo_supercav.wav`), update `art/refit/media/check_report.txt`, and render `art/refit/media/preview/v019_torpedo_audio_check.png`.
- **Runtime (`TorpedoAudio : MonoBehaviour`)**:
  - Attached to every live torpedo (`HT-533`, `WH-650`, `LT-324`, `LT-324G`, `RDT-22` underwater terminal phase → `torpedo_run.wav`; `ST-533`, `ST-533G` → `torpedo_supercav.wav`).
  - Configured as 3D spatial looping `AudioSource` (`spatialBlend = 1f`, `rolloffMode = AudioRolloffMode.Logarithmic`, `minDistance = 28f`, `maxDistance = 1100f`, `dopplerLevel = 0.65f`, `loop = true`).
  - Pitch scales `0.78 → 1.18` and volume scales `0.0 → TorpedoRunGain (0.30f)` / `TorpedoSupercavGain (0.34f)` smoothly with `speed / cruise`; automatically mutes above water (`y > -0.2f`) and stops immediately on detonation/disable/destroy.

### 8.3 Native Nuclear Option `Missile` Tech Path for Torpedoes, M-Map Red Attack Line & Instant Camera Exit (`Content/TorpedoUnitFactory.cs`, `Stores/TorpedoEntity.cs`, `Display/MapTooltipBridge.cs`, `Platform/StockTargeting.cs`, `Display/OrdnanceFollowCamera.cs`, `Display/TacticalMapOverlay.cs`)
- **Native `MissileDefinition` Registration (`Content/TorpedoUnitFactory.cs`)**:
  - In `Encyclopedia.AfterLoad` Prefix (same pattern as `SurfaceShipFactory` using `UnitFactory.CloneDefinition<MissileDefinition>`), clone a clean stock `MissileDefinition` donor (preferring `AShM-300` / `AGM-48` / first valid `MissileDefinition`) into **8** independent definitions registered into `Encyclopedia.missiles` (indexed automatically into `Lookup`, `IndexLookup`, and Mirage `NetworkIdentity.PrefabHash`, ZERO `.nobp` rebuild):
    - `UT_Torp_HT533` (`code = "HT-533"`), `UT_Torp_WH650` (`"WH-650"`), `UT_Torp_ST533` (`"ST-533"`), `UT_Torp_ST533G` (`"ST-533G"`), `UT_Torp_LT324` (`"LT-324"`), `UT_Torp_LT324G` (`"LT-324G"`), `UT_Torp_RDT22` (`"RDT-22"`), `UT_Torp_DCB200` (`"DCB-200"`).
  - Strip donor visual meshes, `VLSBooster`, `FoldingFin`, donor particle emitters, donor `AudioSource`s, and donor `MissileSeeker`; zero donor `motors = new Motor[0]`, `flightSound = null`, `blastYield = 0f`, `pierceDamage = 0f`, `impactFuse = false`, `def.radarSize = 0f`, `def.visibleRange = 400f` (submerged stealth enforced in `StockTargeting`).
  - Attach `TorpedoEntity` + real `Rigidbody` (`useGravity = false`, `isKinematic = false`, `collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic`, `interpolation = RigidbodyInterpolation.Interpolate`) + `CapsuleCollider` (`direction = 2`, caliber-matched radius & length) on the stock missile physics layer.
- **Native Follow Camera & Zero Post-Detonation Hold**:
  - Because every live torpedo is a genuine Nuclear Option `Missile` spawned via `Spawner.SpawnMissile(def, ...)`, Nuclear Option's own `DynamicMap` automatically spawns a native `UnitMapIcon`, left-clicking enters native **`CameraOrbitState`** (`CameraStateManager.SetFollowingUnit`, natively underwater-capable with bottom unit inspector bar and native enemy lost-lock freeze!), and on detonation `Missile.Detonate` fires `onDisableUnit` → `CameraStateManager.Cam_OnFollowingUnitDisabled` **immediately exits follow camera with ZERO 2.5 s hold**!
  - Also set `OrdnanceSpectateTracker.ImpactHoldSeconds = 0.0` in `Display/OrdnanceFollowCamera.cs` so any fallback/pre-breach capsule ALSO exits immediately upon destruction with zero 2.5 s hang!
  - In `Display/TacticalMapOverlay.cs`, skip drawing custom torpedo/missile icons for any `OrdnanceEntry` whose `BackedByUnit == true` (so there is NEVER a duplicate icon on top of the native `UnitMapIcon`), while continuing to draw sonobuoys, pre-handoff underwater VLS capsules, and offline fallback entries cleanly, and keeping the submarine Sonar Page (`SonarPage`) display of torpedoes 100% intact!
- **Vanilla M-Map Hover Tooltip + Red Attack Line (`Display/MapTooltipBridge.cs`)**:
  - Harmony Postfix on `MapToolTip.RefreshMissileUnitTooltip(Unit unit)`:
    - Whenever the hovered `Missile` is friendly (`DynamicMap.i.HQ == null || unit.NetworkHQ == DynamicMap.i.HQ`), AND vanilla did not already draw a valid line to a tracked `targetUnit`:
      - Resolve the live aimpoint `GlobalPosition` from `TorpedoEntity.CurrentAimpoint` (for torpedoes) OR `SubLaunchGuidanceBridge.CurrentGoal` (for submarine-launched cruise missiles) OR `missile.aimPoint` (if valid).
      - Compute the exact map-space vector and length using `DynamicMap.i.mapDisplayFactor` and `DynamicMap.i.mapImage.transform.localScale.x` (matching vanilla `RefreshMissileUnitTooltip` IL identically!), set `line1.rectTransform.sizeDelta = new Vector2(1f, mapLocalDist * mapScale)`, `line1.rectTransform.localEulerAngles = new Vector3(0f, 0f, -angle)`, `line1.color = new Color(1f, 0f, 0f, 0.6f)`, `line1.enabled = true`, and populate `listToolTips[3]` with `"ETA {0:F1}s"` (pure helper `MapTooltipBridge.ComputeAttackLine(...)` verified offline!).
- **Underwater Radar/Optical Stealth & Sonar-Only Hostile Tracking (`Platform/StockTargeting.cs`, `Stores/OrdnanceTracker.cs`)**:
  - Extend `StockTargeting.Hidden(Unit)` to return `true` for any `Missile` carrying an underwater `TorpedoEntity` (`GlobalPosition().y < -0.5f`), preventing enemy air/surface radar, visual sights, turrets, CIWS, SAMs, and AI combat planners from seeing or firing on submerged torpedoes.
  - Add a Harmony Prefix on `TargetDetector.DetectTarget(Unit)` returning `false` when `StockTargeting.IsHiddenSubmergedOrdnance(target)` is `true` so stock radars/optics never add submerged torpedoes to `FactionHQ.trackingDatabase`.
  - When `OrdnanceTracker` detects a hostile `TorpedoEntity` via **sonar** (`TorpedoHeard == true`), call `detectingHQ.RpcUpdateTrackingInfo(torpedoUnit.persistentID)` (via `AcousticDriver` side HQ lookup) so the hostile torpedo appears on the enemy's native M-Map (and is left-clickable for native follow camera until sonar lock is lost!) **strictly through sonar detection**.

### 8.4 Real Physical Entity Collisions & Maelstrom 650 mm Tube Rack (`Stores/TorpedoEntity.cs`, `Stores/TubeRack.cs`, `Platform/SubmarinePlatform.cs`, `Stores/TorpedoRun.cs`, `Stores/StoreDrill.cs`, `Helm/InventoryPanel.cs`)
- **Fix Maelstrom 4× `WH-650` Overlap (`HeavyTubes` Rack)**:
  - Parameterize `TubeRack` constructor cleanly with optional `model` and `reloadDuration` (`TubeRack(BoatStores stores, int count, string model = "HT-533", double reloadDuration = 60d)`), keeping existing `TubeRack(BoatStores, int)` signature intact.
  - Add **`SubmarinePlatform.HeavyTubes`** (`TubeRack` initialized when `Spec.HeavyTubes > 0` with `model = "WH-650"`, `reloadDuration = 75d`, advanced alongside `Tubes` with `SilentRunning` multiplier `2/3`, rebuilt on `InstallFleetStores(..., restore: true)`).
  - Route `WH-650` in `TorpedoRun.Submit` AND `StoreDrill.Boat` through `boat.HeavyTubes.TryUse(line, ...)` (returning tube slot `boat.Spec.TorpedoTubes + heavySlot` so `BoatFittings` opens the exact 650 mm tube door `6` or `7`), returning `"650 槽位正在装填"` / `"650 mm tubes are reloading"` when both 650 mm tubes are reloading!
  - Display live `HeavyTubes` Ready/Reloading state & reload rings in `InventoryPanel.DrawTubes` for slots `T7..T8` on `UT_Maelstrom`!
  - Add per-tube minimum launch clearance (`TubeSalvoGuard`: a tube cannot launch again until its reload completes, and a newly launched torpedo never shares the exact same spawn instant/point with another from the same tube).
- **Real Physical Obstacle, Hull & Torpedo-to-Torpedo Collisions (`Stores/TorpedoEntity.cs`)**:
  - Harmony Prefixes on `Missile.LocalStart` (bypass stock null `seeker.Initialize`), `Missile.ServerFixedUpdate` (run `TorpedoEntity.ServerStep(Time.fixedDeltaTime)` instead of aerodynamic flight/lift/drag), and `Missile.Warhead.Detonate` (for `TorpedoEntity`: trigger `OrdnanceEffects.DetonateUnderwater` + `RefitMedia.PlayHit` without double-applying air-missile warhead blast damage).
  - Real `Rigidbody` velocity & orientation driven cleanly in `FixedUpdate` (`rb.velocity`, `rb.MoveRotation`, `Missile.SetAimpoint(goal, targetVel)`), with `Physics.IgnoreCollision` against the launching submarine's colliders for the first `1.8 s` (`LauncherClearSeconds = 1.8f`), restored once clear!
  - Physical collision detection (`OnCollisionEnter` + swept `SphereCastAll` / `OverlapSphere` in `ServerStep`) interacts with **ALL** real physical entities:
    1. **Terrain / Islands / Cliffs / Piers / Seabed (`PhysicsLayers.StaticsMask`)**: physical impact immediately detonates the torpedo at the exact obstacle contact point (`hitTerrain = true`, underwater plume/explosion, zero terrain ghosting!).
    2. **Ships & Submarines (enemy, or accidental obstacle collision after `1.8 s` arming clearance)**: outer-hull physical contact OR `3.2 m` under-keel magnetic proximity fuse against hostile vessels → detonates at exact outer contact point, applies damage via `DepthProtection.BeginUnderwaterWeapon()` + `UnitPart.TakeDamage` (respecting countermeasure diversion/interception tokens).
    3. **Other Torpedoes / Physical Missiles**: colliding with another live `TorpedoEntity` or `Missile` physically detonates BOTH colliding bodies at the mid-water contact point (making overlapping torpedoes physically impossible!).

### 8.5 Strict Cavitation-Only Submarine Propeller Bubbles (`Content/SubmarinePropWake.cs`)
- **Root Cause**: `SubmarinePropWake.LateUpdate()` previously drove `bubbles` from `WakeSpeed` (starting at `1 kn`) and `cavitation` via `InverseLerp(1f, CavitationKnotsNow, SpeedKnots)`, emitting visible propeller bubbles well below cavitation speed even when `AvoidCavitation` ("避免空化") was enabled.
- **Contract**:
  - Add pure offline-testable **`SubmarinePropWake.CavitationFactor(bool inWater, bool cavitating, float speedKnots, float cavitationKnots, float maxSubmergedKnots)`**:
    - Returns **`0f`** strictly whenever `!inWater || !cavitating || Mathf.Abs(speedKnots) <= cavitationKnots`.
    - Only when `Mathf.Abs(speedKnots) > cavitationKnots` (and `cavitating == true`), ramps smoothly `0 → 1` across `(cavitationKnots, Mathf.Max(cavitationKnots + 4f, maxSubmergedKnots))` via `SmoothStep`.
  - In `LateUpdate()`, scale BOTH `bubbles` AND `cavities` strictly by `CavitationFactor(...)` (with a small base threshold `0.15f + 0.85f * factor` ONLY when `factor > 0f`, and exact `0f / 0f` + `StopEmitting` when `factor <= 0f`), guaranteeing **ZERO propeller bubbles** at or below cavitation speed!

### 8.6 ×2 Range Upgrade for Submarine-Launched Cruise Missiles & Torpedoes (`Stores/TrackStoreCard.cs`)
- Double `RangeMetres` across all submarine-launched cruise missiles and torpedoes (with `EnduranceSeconds` scaling automatically):

| Model | Previous Range | Core `0.0.19` Range |
|---|---:|---:|
| `HT-533` | 12,000 m | **24,000 m** |
| `WH-650` | 10,000 m | **20,000 m** |
| `ST-533` | 6,000 m | **12,000 m** |
| `ST-533G` | 7,000 m | **14,000 m** |
| `LT-324` | 4,000 m | **8,000 m** |
| `LT-324G` | 5,000 m | **10,000 m** |
| `RDT-22` | 8,000 m | **16,000 m** |
| `AShM-300` | 9,000 m | **18,000 m** |
| `AShM-300T` | 9,000 m | **18,000 m** |
| `AGM-99` | 8,000 m | **16,000 m** |
| `DCB-200` | 3,000 m | 3,000 m *(unchanged)* |
| `IRM-S2U` | 6,000 m | 6,000 m *(unchanged)* |

### 8.7 Sea Power-Style Flank Torpedo Hatch & Recessed Nose-First Launch (`Content/BoatFittings.cs`, `Stores/TorpedoRun.cs`, `Stores/StoreDrill.cs`)
- **Root Cause**: On Warden and Murmur (`recessSlide` flush flank ports), `HatchSeconds = 0.38 s` and `Pulse` hold `1.55 s` were too brief (shutter closed across the torpedo), AND `LeaveBoat()` spawned the torpedo's **center** at the outer hull skin (`apertureCenter`), popping half of the 6 m torpedo instantaneously outside the hull rather than smoothly sliding nose-first out of the dark open port (as in *Sea Power* reference video).
- **Contract**:
  - Give `"Tube"` doors deliberate *Sea Power*-style timing in `BoatFittings`: **`TubeOpenSeconds = 0.55f`**, **`TubeHoldSeconds = 2.45f`**, **`TubeCloseSeconds = 0.55f`** (keeping `"VLS"` at `0.38 s / 1.55 s / 0.52 s`).
  - Wait **`TorpedoRun.TubeHatchSeconds = 0.58f`** before releasing tube-launched weapons (`VlsHatchSeconds = 0.38f` for VLS) so the flush flank shutter is 100% open inside the hull before the torpedo nose appears!
  - Compute recessed nose-first tube spawn via pure helper **`TorpedoRun.ComputeTubeSpawnPoint(Vector3 apertureWorld, Vector3 boreWorld, float torpedoLengthM)`**:
    - Retracts the spawn center back along `-boreWorld` by `Mathf.Max(0f, torpedoLengthM * 0.5f - 0.30f)` so the **nose sits just inside the dark open port mouth** and smoothly slides nose-first out of the flank tube along the `12°` outward canted bore (inheriting submarine velocity), with the compressed-air bubble burst (`OrdnanceEffects.LaunchBurst`) emitted right at `apertureWorld`!
    - Keep `ExitSpeed` / `ExitSeconds` clean so the torpedo clears the full tube length smoothly before steering onto target bearing, and shutter closes smoothly flush after the tail clears!
    - Apply the same recessed nose-first start to `StoreDrill.Boat` tube cues.

### 8.8 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` (`BepInPlugin`, `AssemblyVersion`, `AssemblyFileVersion`, `AssemblyInformationalVersion`) to **`0.0.19`** / **`0.0.19.0`**.
- Update existing `V016`/`V017`/`V018` assertions only where the spec intentionally upgraded them (`17` embedded resources, `0.0` s impact hold, `×2` ranges, `0.58f` tube hatch wait).
- Add **`src/Undertow.SelfTest/V019RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v019.ps1`** (chaining `run-v016`, `run-v017`, `run-v018`, `run-v019`) verifying ALL 8.1–8.8 engineering contracts offline (strictly zero balance simulation scripts), including testing `TorpedoRotorExtractor` directly on real `art/stores/models/build/st_*.json` meshes!

---

## 9. Core `0.0.20` / Content `0.10.12` — Multi-Stage Rocket-Assisted Torpedoes (Separation + Parachute + Active Sonar), Physicalized VLS Cold-Launch & Playable Strategic Weapons (`Poseidon` + `SLB-36` MIRV)

**Pack policy**: ZERO `.nobp` rebuild required. All four strategic models (`st_poseidon`, `st_slb36`, `st_slb36_marker`, `st_slb36_echo`) and both rocket-assisted torpedo models (`st_ashm300t`, `st_rdt22`, `st_lt324`, `st_lt324g`) are already packed in `Undertow_0.10.12.nobp`. All logic, visual animations, and 4 new procedural WAV assets ship purely in `Undertow.Core.dll` (`0.0.20` / `0.0.20.0`, **`21/21`** embedded `Undertow.Refit.*` resources).

### 9.1 New Procedural Weapon Audio (`art/refit/media/`, `Content/RefitMedia.cs`, `build.ps1`)
Leave all 17 existing files in `art/refit/media/out/` **byte-identical**. Add 4 new original PCM 16-bit 44.1 kHz mono WAV assets (embedded as `Undertow.Refit.<name>`, total **21**):
1. `stage_sep.wav` (`1.10 s` one-shot, peak `-3.5` to `-2.0 dBFS`, 0 clipped, zero-crossed ends): crisp pyrotechnic separation bolt crack + pneumatic push + drogue parachute canopy snap/flutter. Plays on rocket-torpedo booster separation/chute deploy and SLB-36 MIRV bus separation.
2. `torpedo_ping.wav` (`0.55 s` one-shot, peak `-4.0` to `-2.5 dBFS`, 0 clipped, zero-crossed ends): distinct high-frequency (`6.2–7.0 kHz`) rapid active torpedo homing sonar ping chirp (clearly higher & snappier than the submarine's 3.0–3.5 kHz bow sonar).
3. `slbm_boost.wav` (`3.50 s` seamless circular loop, seam `< 0.002` linear, peak `-4.0` to `-2.5 dBFS`, 0 clipped): thunderous strategic solid-rocket motor roar (`45–280 Hz` heavy chamber rumble + crackling high-thrust exhaust plume).
4. `poseidon_drive.wav` (`3.00 s` seamless circular loop, seam `< 0.002` linear, peak `-4.5` to `-3.0 dBFS`, 0 clipped): deep nuclear reactor / giant shrouded pump-jet underwater thrum + high-speed 80-knot hydrodynamic rush.
- Generate diagnostic sheet `art/refit/media/preview/v020_weapons_audio_check.png` and update `art/refit/media/check_report.txt` (all 21 files hashed, 17 prior files verified identical).

### 9.2 Fix Scylla `AShM-300T` & Upgrade Both Rocket-Assisted Torpedoes (`AShM-300T` & `RDT-22`) (`Stores/StockMissileHandoff.cs`, `Content/TorpedoUnitFactory.cs`, `Stores/TrackStoreCard.cs`, `Stores/OrdnanceMotion.cs`, `Content/OrdnanceEffects.cs`, `Stores/TorpedoEntity.cs`, `Stores/TorpedoRun.cs`)
- **Root Cause Fix**: Remove `"AShM-300T"` from `StockMissileHandoff` (only `"AShM-300"`, `"AGM-99"`, `"IRM-S2U"` use stock missile prefabs). Register **`UT_Torp_AShM300T`** (`st_ashm300t`, `6.12 m`, radius `0.27 m`) in `TorpedoUnitFactory` alongside `UT_Torp_RDT22` (`st_rdt22`, `6.30 m`, radius `0.27 m`).
- **Distinct Delivery Profiles (`TrackStoreCard.cs`)**:
  - `AShM-300T` (PALA winged rocket-assisted torpedo, `18,000 m`): `OrdnanceProfile.RocketTorpedoCruise()` (`Kind = RocketTorpedo`, `ApexMin = 160f`, `ApexMax = 260f`, `CruiseSpeed = 260f`, `TerminalSpeed = 24f`, `TerminalYawRate = 30f`, `SeekerRange = 1600f`, `SourceLevel = 126f`).
  - `RDT-22` (BDF ballistic rocket-assisted torpedo, `16,000 m`): `OrdnanceProfile.RocketTorpedo()` (`Kind = RocketTorpedo`, `ApexMin = 400f`, `ApexMax = 650f`, `CruiseSpeed = 260f`, `TerminalSpeed = 24f`, `TerminalYawRate = 30f`, `SeekerRange = 1600f`, `SourceLevel = 126f`).
- **Authentic Multi-Stage Separation + Parachute Descent + Active Sonar Search**:
  - Add **`OrdnanceMotion.Stage.Parachute`** plus `Separated`, `SeparatedNow`, `SeparationPoint`.
  - During `Stage.Flight`, when the rocket-assisted torpedo descends past apogee toward the drop point (`s >= 0.78f` or within `350 m` of drop point while `90 m <= Y <= 280 m`, `PhaseTime > 2.5f`), trigger **Stage Separation** (`Enter(Stage.Parachute)`):
    1. **Physical Booster Separation (`OrdnanceEffects.SpawnSeparatedBooster`)**: Detach the `st_rdt22` / `st_ashm300t` carrier airframe onto an independent tumbling physical `Rigidbody` debris body (gravity + burnout smoke + `RefitMedia.PlayStageSep`), splashing cleanly into the sea (`OrdnanceEffects.Splash`) and auto-destroying after `12 s`.
    2. **Torpedo Payload Swap & Visible Drogue Parachute (`OrdnanceEffects.AttachParachute` + `TorpedoParachute`)**: Replace the live `TorpedoEntity`'s visual with the authentic lightweight torpedo (`st_lt324g` for `RDT-22`, `st_lt324` for `AShM-300T`, extracting its real 7-blade bronze rotor via `TorpedoRotorExtractor`), attach a procedural hemispherical orange-and-white drogue parachute canopy + 8 shroud lines inflating over `0.45 s` with gentle sway, and decelerate smoothly to `-14.5 m/s` vertical descent at `-68°` nose-down water-entry pitch.
    3. **Splash, Chute Cut & Underwater Active Sonar Search (`Stage.Terminal`)**: Upon crossing `Y <= 0`, trigger `OrdnanceEffects.Splash`, cut & detach the parachute onto the water surface (collapses & cleans up after `3 s`), dive smoothly to search depth (`-18 m` or target depth), start the 7-blade bronze rotor + `TorpedoAudio` + bubble wake, and initiate **Active Sonar Search**:
       - Emit active homing sonar pings every `2.5 s` (`RefitMedia.PlayTorpedoPing` 3D audio + acoustic active ping emission into `AcousticWorld`!).
       - While `homing == null`, follow an **expanding circular spiral search pattern** (`TorpedoRun.ActiveSearchWaypoint`, pure offline-testable math: `radius 120 m → 700 m` around the entry datum) with `1600 m` omnidirectional active seeker range acquiring BOTH surface ships AND submerged submarines before homing to physical detonation!

### 9.3 100% Physicalized Submarine VLS Cold-Launch → Water Breach → Mid-Air Ignition → Smooth Pitch-Over (`Stores/SubLaunchColdLaunch.cs`, `Stores/StockMissileHandoff.cs`, `Stores/OrdnanceMotion.cs`, `Stores/TorpedoRun.cs`)
- **Eliminate Fake Underwater Capsule + Post-Breach Swap & Weird Angle Snap**:
  - For stock-backed submarine missiles (**`AShM-300`**, **`AGM-99`**, **`IRM-S2U`**), the instant the submarine hatch clears (`0.38 s` VLS / `0.58 s` tube), **`StockMissileHandoff.TrySpawnColdLaunch(...)`** spawns the **real vanilla `Missile` directly inside the submarine's open VLS cell** (recessed `1.8 m` below the open hatch rim, nose pointing strictly vertical `+Y`, belly oriented cleanly toward the target azimuth!), attaching **`SubLaunchColdLaunch`** + **`SubLaunchGuidanceBridge`**.
  - **`SubLaunchColdLaunch`** installs 3 surgical Harmony Prefixes (strictly gated on `SubLaunchColdLaunch` presence; vanilla surface/air missiles untouched):
    - `VLSBooster.FixedUpdate` Prefix & `Missile.MotorThrust` Prefix: hold booster & main motor ignition OFF (`HoldingIgnition == true`) while underwater and during the post-breach coast.
    - `Missile.ServerFixedUpdate` Prefix: while `ControlsBody == true`, drives the real `Rigidbody` through 3 continuous physical phases (backed by pure offline-testable `ColdLaunchProfile.Step(...)`):
      1. **`UnderwaterAscent`**: `Physics.IgnoreCollision` against the launching submarine registered BEFORE `SetTangible(true)` for `3.0 s`; smooth upward gas-ejection ascent (`~20 m/s` straight `+Y`, carrier drift smoothly damped) with dense rising cold-launch bubble column (`OrdnanceEffects.ColdLaunchColumn`) from the VLS silo mouth to the waves; zero water-surface collision detonation!
      2. **`PostBreachCoast` (`0.38 s`)**: Crossing `Datum.LocalSeaY` triggers large Sea-Power-style water-breach splash column + foam boil (`OrdnanceEffects.Breach(surface, 1.35f)` + `missile_breach.wav`); real gravity (`-9.81 m/s²`) acts smoothly on `rb.velocity` while nose remains cleanly vertical (`90°`) until `~8–12 m` above the waves.
      3. **`IgnitionPitchOver` (`1.8 s`)**: Releases `HoldingIgnition = false` (`VLSBooster.delayTimer = 0f` → mid-air vanilla booster ignition with bright flame, vertical smoke column hitting the sea surface, light & roar; or stock `MotorThrust` for `AGM-99`/`IRM-S2U`), and slews the `Rigidbody` smoothly along a **C¹ smoothstep gravity-turn curve** (`90° → 22°` climb, strictly inside the target vertical plane, ZERO sudden pitch/roll snap!) before handing full control to vanilla `Missile.ServerFixedUpdate` (`VLSBooster` physical burnout separation + native `FoldingFin` wing unfold + `SubLaunchGuidanceBridge` cruise/terminal homing!).
  - Upgrade `OrdnanceMotion` (`RDT-22`, `AShM-300T`, `SLB-36`) identically: real gravity during `Stage.Coast` (`0.38 s` vertical coast above waves) + smooth `1.4 s` C¹ pitch-over authority ramp after ignition so every submarine VLS missile matches the uploaded reference video cleanly!

### 9.4 Playable Strategic Weapons: `Poseidon` (波塞冬, 2 Mt) & `SLB-36` Zenith (3× 150 kt MIRV + 3× Decoys) (`Content/TorpedoUnitFactory.cs`, `Content/NuclearEffects.cs`, `Stores/StrategicPayloadBay.cs`, `Stores/StrategicWeaponRunner.cs`, `Stores/TrackStoreCard.cs`, `Helm/HelmStation.cs`, `Helm/InventoryPanel.cs`, `Stores/MapStorePoint.cs`)
- **Immediate Testability & Config (`StrategicPayloadBay.cs`)**:
  - Change `EnableStrategicPayloads` default from `false` → **`true`**; add `RequireStrategicEscalation` config default **`false`** (`Unlocked = Enabled && (!RequireStrategicEscalation || (MissionManager.i && MissionManager.AllowStrategic()))`). Keep `WardenStrategicPods` default = **`2`** (4× `SLB-36` silos on `UT_Warden`, matching `DESIGN_v0.11_REVISION.md`) and `UT_Maelstrom` with **2 loaded + 2 reserve = 4× `Poseidon`**.
  - Keep `StrategicPayloadBay.TryPreview` (`V` key) 100% functional for legacy UI tests, AND add live combat firing **`StrategicPayloadBay.TryLaunch(int slot, GlobalPosition goal, Unit targetUnit, int trackId, out string zh, out string en)`** accessible seamlessly from **M-Map Fire Control (`MapStorePoint` weapon cycler + right-click aim + `Space`/Fire)** AND **Dedicated Payload / Inventory UI**!
- **4 New Native Strategic `MissileDefinition`s (`TorpedoUnitFactory.cs`)**:
  - `UT_Strat_Poseidon` (`"Poseidon"`, `st_poseidon`, `8.98 m`, radius `0.64 m`, `radarSize = 0f` underwater stealth).
  - `UT_Strat_SLB36` (`"SLB-36"`, `st_slb36`, `7.10 m`, radius `0.65 m`, `radarSize = 2.5f` radar-detectable boosting SLBM).
  - `UT_Strat_SLB36_RV` (`"SLB-36/M"`, `st_slb36_marker`, `1.75 m`, radius `0.29 m`, `radarSize = 0.8f` live nuclear MIRV RV).
  - `UT_Strat_SLB36_Decoy` (`"SLB-36/E"`, `st_slb36_echo`, `1.10 m`, radius `0.32 m`, `radarSize = 1.2f` MIRV penetration decoy).
- **Native Nuclear Detonation & Poseidon Mega-Tsunami VFX (`Content/NuclearEffects.cs`)**:
  - Cache Nuclear Option's real nuclear explosion prefabs (`airEffect` / `waterSurfaceEffect` / `underwaterEffect` with `Shockwave`) from stock nuclear `MissileDefinition`s (`blastYield > 200f`).
  - `NuclearEffects.DetonateNuclear(Vector3 localPos, PersistentID ownerID, float yieldKilotons, bool underwaterTsunami)` instantiates the real vanilla nuclear mushroom cloud + invokes `Shockwave.SetOwner(ownerID, yieldKilotons)` + applies underwater/hull nuclear lethal blast with `DepthProtection.BeginUnderwaterWeapon()`.
  - When `underwaterTsunami == true` (**Poseidon 2 Mt**), spawns **`PoseidonTsunamiEffect`**: a towering multi-tier mega water dome + rapidly expanding white tsunami wave ring (`radius 60 m → 2,400 m` over `18 s`) + coastal mist plume!
- **`Poseidon` (波塞冬, PALA `UT_Maelstrom`) Contract**:
  - Launches from **ANY depth down to `WorkingDepth` (`550 m`)** via Maelstrom bow `Special` / 650 mm tubes (`UT_Hatch_Tube_07`/`08`), recessed nose-first slide-out, auto-reloading from onboard reserves (`90 s` cycle).
  - `RangeMetres = 120000` (`120 km`), deep stealth cruise **`42 kn` (`21.6 m/s`)** at `-120 m` (terrain/seabed following) switching to **`80 kn` (`41.2 m/s`)** terminal sprint inside the last `8 km` (or immediately when target range `< 15 km`), using `poseidon_drive.wav` 3D propulsion audio & heavy bubble wake.
  - Detonates with **`2000 kt` (2 Mt)** nuclear explosion + mega tsunami wave ring at target/coastline **OR immediately upon interception/destruction in transit**!
- **`SLB-36` Zenith (BDF `UT_Warden`) Contract**:
  - Strictly enforces **periscope / shallow launch depth (`Depth <= 35 m`)**; automatically opens `WardenElytra` + `Special_01..04` silo door.
  - `RangeMetres = 120000` (`120 km`); 100% physicalized VLS cold-launch → massive water-breach splash (`1.6×`) → `0.40 s` vertical coast → thunderous strategic boost (`slbm_boost.wav` + huge rocket flame + billowing smoke column) → smooth gravity-turn ballistic climb to high apogee (`2,500 m – 9,500 m` scaled by distance, pure `StrategicTrajectory.ComputeApogee(rangeM)`!).
  - **Post-Apogee MIRV Separation (`~58%` range)**: plays `stage_sep.wav`, detaches tumbling `st_slb36` booster stage, and spawns **3× live `UT_Strat_SLB36_RV`** (`150 kt` nuclear warheads in a `±350 m` triangular spread) + **3× `UT_Strat_SLB36_Decoy`** (`±550 m` penetration decoys) as real native physical `Missile` entities diving at hypersonic reentry speed (`650–850 m/s`) with incandescent orange-white reentry plasma trails!
  - All 6 MIRVs are individually visible on M-Map (with red attack lines & ETA) and individually followable in 3rd-person; enemy SAMs/ABMs can intercept them; **any intercepted live `SLB-36/M` salvage-detonates (`150 kt`) at the intercept point** while decoys fizzle harmlessly!

### 9.5 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.20`** / **`0.0.20.0`**.
- Update `V017`/`V018`/`V019` assertions ONLY where Section 9 intentionally upgraded contracts (`21` embedded resources, `AShM-300T` removed from `StockMissileHandoff` and upgraded to `RocketTorpedo` multi-stage, `12` native `TorpedoUnitFactory` definitions).
- Add **`src/Undertow.SelfTest/V020RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v020.ps1`** (chaining `run-v016` → `run-v017` → `run-v018` → `run-v019` → `run-v020`) verifying ALL 9.1–9.4 engineering contracts offline (strictly zero balance simulation scripts)!

---

## 10. Core `0.0.21` / Content `0.10.12` — Config Auto-Migration for Dedicated Payloads, Tail-Anchored Parachute & Wingless Torpedo Payload, and Tube-Launched Angled-Breach Rocket Torpedoes (Ammo = 8)

**Pack policy**: ZERO `.nobp` rebuild required. All fixes ship purely in `Undertow.Core.dll` (`0.0.21` / `0.0.21.0`, `21/21` embedded `Undertow.Refit.*` resources unchanged).

### 10.1 Automatic Config Migration for Dedicated Payloads (`Stores/StrategicPayloadBay.cs`)
- **Root Cause**: Existing players upgrading from `0.0.19` already had `EnableStrategicPayloads = false` persisted inside `BepInEx/config/com.undertow.core.cfg`; BepInEx `ConfigFile.Bind(..., defaultValue: true)` preserves the existing `false` value on disk, leaving `Poseidon` and `SLB-36` locked as `"未启用 / 本艇未启用专用载荷"` even when the mission escalation threshold is `0`.
- **Fix**: Add `[Rules] ConfigSchemaVersion` (default `0`, internal migration counter). In `StrategicPayloadBay.Bind(ConfigFile config)`: if `schemaVersion.Value < 21`, automatically migrate `optionalContent.Value = true; requireEscalation.Value = false; schemaVersion.Value = 21; config.Save();`. Subsequent manual edits by the user are preserved cleanly once `schemaVersion == 21`.

### 10.2 Tail-Anchored 3D Parachute Rig (`Content/OrdnanceStages.cs` — `TorpedoParachute`)
- **Root Cause**: In `0.0.20`, `TorpedoParachute`'s root transform was placed at the canopy rim (`tail + streamDir * Riser`) while applying `Euler(sway, swing, 0)` around the canopy rim, causing the shroud lines' torpedo-side endpoint to swing wildly sideways away from the torpedo tail; furthermore `MeshTopology.Lines` rendered as fragile 1-pixel lines and `Riser` was unscaled during inflation.
- **Fix**:
  - Anchor `root` directly at the torpedo's exact tail hub (`root.position = torpedo.TransformPoint(new Vector3(0f, 0f, tailZ))`, **`0.000 m` tail anchor error on every frame**).
  - Build all chute geometry in `root` local space starting at `(0, 0, 0)` extending along `+Z` (stream axis away from the tail):
    1. Solid tapered 3D riser bridle strap (`0 → RiserStart = 1.15 m`) locked into `(0, 0, 0)`.
    2. **8 solid double-sided 3D ribbon shroud lines** (real triangles, width `0.028 m`, crisp at all distances — replacing `MeshTopology.Lines`) running cleanly from `(0, 0, RiserStart)` to the 8 canopy gore seams at `(cos(phi)*CanopyRadius, sin(phi)*CanopyRadius, Riser = 4.6 m)`.
    3. 8-gore alternating international orange / off-white hemispherical canopy at `z = Riser` (`CanopyRadius = 1.30 m`, crown at `z = Riser + CanopyRadius * 0.78`).
  - Scale the assembly from `(0, 0, 0)` over `0.45 s` (`localScale = (widthScale, widthScale, lengthScale)`) so the chute visibly deploys out of the tail pack while `(0, 0, 0)` stays locked to the tail.
  - Orient `root.rotation` along `streamDir` (blending `-velocity.normalized` with `-torpedo.forward`) with gentle pendulum sway (`±2.2°`) **pivoting strictly around the tail attachment point `(0, 0, 0)`**.
  - On water entry (`CutAndDetach`), hide the riser/lines and settle the canopy flat on the sea surface over `3.5 s`.

### 10.3 Wingless Torpedo Payload After Parachute Deploy & Underwater (`Stores/TorpedoRun.cs`, `Stores/TorpedoEntity.cs`)
- **Root Cause**: `TorpedoRun.PayloadModel("RDT-22")` returned `"LT-324G"` (`st_lt324g`, which carries the `1.96 m` aircraft glide-wing kit), leaving giant glider wings attached under the parachute and underwater.
- **Fix**:
  - `TorpedoRun.PayloadModel(string carrier)` returns **`"LT-324"`** (`st_lt324`, clean `±0.22 m` wingless 324 mm torpedo with real 7-blade bronze rotor) for **BOTH `"RDT-22"` and `"AShM-300T"`**.
  - Additionally, for air-launched **`"LT-324G"`**, upon water entry (`EnteredWaterNow` / `!wasUnder && under && hasFlown`), automatically shed the aircraft glider-wing kit and swap its underwater visual to clean wingless `st_lt324` (re-attaching 7-blade rotor, wake, and torpedo running audio) so no torpedo ever swims underwater with glider wings.

### 10.4 Tube-Launched Angled-Breach Rocket Torpedoes (`RDT-22` & `AShM-300T`, Ammo = 8) (`Stores/BoatStores.cs`, `Stores/TorpedoRun.cs`, `Stores/StoreDrill.cs`, `Stores/OrdnanceMotion.cs`, `Stores/TrackStoreCard.cs`)
- **Loadout & Tube Launch (`BoatStores.cs`, `TorpedoRun.cs`, `StoreDrill.cs`)**:
  - Move **`RDT-22`** on `UT_Murmur` from `Vertical (2)` → **`Magazine (8)`** and **`AShM-300T`** on `UT_Scylla` from `Vertical (2)` → **`Magazine (8)`**.
  - Include `"RDT-22"` and `"AShM-300T"` in `TorpedoRun.RequiresSharedTube` and `StoreDrill.SharesTubes`, so submarines launch both through their **533 mm torpedo tubes** (horizontal recessed nose-first tube slide-out, compressed-air launch bubble burst + `torpedo_launch.wav`, per-tube `SalvoGuard`, shared 533 mm tube reload). Surface ships (`SurfaceStoreCue` / `FromRelease`) remain untouched.
- **Angled Underwater Climb & Diagonal Water Breach (`OrdnanceMotion.cs`, `TrackStoreCard.cs`)** matching `torpedo.mp4`:
  - `OrdnanceProfile.RocketTorpedo()` & `RocketTorpedoCruise()`: `ExitSpeed = 9f`, `ExitSeconds = 0.85f`, `AscentSpeed = 19f`, `IgniteDelay = 0.22f`.
  - In `OrdnanceMotion.FromTube` for `OrdnanceKind.RocketTorpedo`: set `ascentPitch = 42f` (angled 42° climb instead of vertical 78°/90°!).
  - During `Stage.Tube` (`0.85 s`): slides straight out of the 533 mm torpedo tube level along the tube bore with underwater bubble wake.
  - During `Stage.Ascent`: pitches smoothly from `0° → 42°` (`PitchRate * 0.7f`) while gently slewing yaw (`25 deg/s`) toward the target bearing and accelerating to `19 m/s` underwater with continuous bubble trail.
  - **Diagonal Breach (`Y >= 0`)**: erupts out of the waves at `~42°` with breach splash plume, coasts `0.22 s` (`Stage.Coast`), then ignites its rocket booster right above the water into the lofted arc (`160–260 m` for `AShM-300T`, `400–650 m` for `RDT-22`) → booster separation → tail-anchored parachute (`-62°` pitch, `-14.5 m/s` sink) → splash, cut chute, active sonar search!

### 10.5 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.21`** / **`0.0.21.0`**.
- Update `V017`/`V020`/`StoreTrackRefitTest` only where Section 10 intentionally changed contracts (tube-launched `RDT-22`/`AShM-300T`, wingless `LT-324` payload, 8-round Magazine count).
- Add **`src/Undertow.SelfTest/V021RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v021.ps1`** (chaining `run-v020.ps1` → `run-v021.ps1`) verifying all 10.1–10.4 engineering contracts offline.

---

## 11. Core 0.0.22 & Content 0.10.13 — Launch Clearance Safety, Functional Tsunami, Warden VLS, Yield & Native Nuclear Map Ring, Poseidon Open Rotor, Bulava 3-Stage SLB-36 & 3-Target MIRV Lock

Live playtesting after `0.0.21` exposed nine gameplay, physics, visual, and structural defects across torpedoes, rocket-assisted torpedoes, Poseidon, Warden VLS, and SLB-36. All nine are resolved across `Content 0.10.13` and `Core 0.0.22`.

### 11.1 Geometric + Time-Based Launcher Clearance & Safe Arming (`Stores/TorpedoEntity.cs`, `Stores/OrdnanceMotion.cs`, `Stores/TrackStoreCard.cs`)
- **Root Cause**: `TorpedoEntity.LauncherClearSeconds = 1.8 s` restored launcher collisions and allowed `ObstacleHit.Vessel` hits on `sender` while slow/long weapons (especially `Poseidon`, `8.98 m` long retracted `4.19 m` inside Maelstrom's bow at `ExitSpeed = 5 m/s`) or torpedoes fired from an ascending submarine (`+2.4 m/s`) still physically overlapped their launching submarine's hull collider.
- **Fix**:
  - Raise `OrdnanceProfile.StrategicTorpedo()` `ExitSpeed` from `5f` → **`10f`** (`ExitSeconds = 1.4f`).
  - In `OrdnanceMotion.FromTube`, gently inherit launcher vertical velocity (`drift.y` damped rapidly over `Stage.Tube`) when the submarine is ascending (`carrierVelocity.y > 0`) so rising bow hulls do not scoop up newly ejected torpedoes.
  - Replace fixed `1.8 s` launcher clearance with **both time AND geometric hull clearance**:
    - Minimum time before restoring launcher collider pairs: **`4.0 s`** for conventional weapons (`6.5 s` for `Poseidon`), AND the weapon's tail must be at least **`12 m` outside the launching submarine's hull collider bounds** (`HasClearedLauncherHull`).
    - **Safe warhead arming against launcher (`isLauncher`)**: `ClassifyObstacleHit` returns `ObstacleHit.Ignore` for `isLauncher` until BOTH `secondsSinceLaunch >= LauncherSafeArmSeconds` (`8.0 s`) AND `launcherClearanceMetres >= LauncherSafeArmMetres` (`50.0 m`). No weapon can ever self-detonate on its own launching submarine during exit or ascent.

### 11.2 Rocket-Assisted Torpedo Water-Entry Self-Detonation Fix (`Stores/TorpedoRun.cs`, `Stores/TorpedoEntity.cs`, `Stores/OrdnanceMotion.cs`)
- **Root Cause**: During airborne `Flight` and `Parachute`, `TorpedoRun.Sound()` set `floorY = -Infinity`. On water entry (`Y <= 0`), the `0.5 s` sounding cooldown delayed seabed detection while the payload dove at `-35°` (`15–20 m/s`), slamming into shallow coastal seabed colliders (`ObstacleHit.Terrain` → premature explosion). Additionally, the `CapsuleCollider` stayed `6.30 m` long after separating into `2.80 m` `LT-324`, and friendly salvo siblings descending side-by-side could collide (`ObstacleHit.Ordnance`).
- **Fix**:
  - Force immediate `Sound()` on `motion.EnteredWaterNow` so `floorY` is known on the very first underwater step.
  - Clamp rocket-torpedo water-entry pitch to **`-22°`** (from `-35°`) and clamp `ActiveSearchDepthY` above `floorY + 3.0 m`.
  - Apply a **`1.5 s` post-entry seabed pullout window** (`waterEntryAt`): during those `1.5 s`, suppress premature `ObstacleHit.Terrain` self-detonation and clamp underwater trajectory `Y >= floorY + 2.0 m` while the payload pulls level.
  - Shrink `TorpedoEntity`'s `CapsuleCollider` to `LT-324` calibre (`height = 2.80 m`, `radius = 0.17 m`) inside `SeparateStage()`.
  - Ignore friendly same-HQ torpedo-to-torpedo collisions during parachute descent and the `3.0 s` post-water-entry pullout window.

### 11.3 Restore Warden's 12× Conventional VLS Cruise Missiles (`Stores/BoatStores.cs`, `Stores/StrategicPayloadBay.cs`)
- **Root Cause**: `BoatStores.ForClass("UT_Warden", convertedPods)` subtracted `6 * convertedPods` from `AGM-99`, giving `0` conventional VLS missiles when `WardenStrategicPods = 2`, even though Warden's refitted hull already has **12 dedicated forward VLS hatches** (`UT_Hatch_VLS_01..12`) physically separate from its **4 dedicated aft strategic silos** (`UT_Hatch_Special_01..04`).
- **Fix**: Always load **`stores.Vertical("AGM-99", 12)`** on `UT_Warden` regardless of `convertedPods` (`0..2`).

### 11.4 Accurate Nuclear Yields (`150 kt` SLB-36/M vs `2 Mt` Poseidon) & Vanilla Red Nuclear Blast Ring (`Content/NuclearEffects.cs`, `Content/TorpedoUnitFactory.cs`, `Stores/StrategicWeaponRunner.cs`, `Stores/TorpedoRun.cs`, `Stores/TrackStoreCard.cs`)
- **Yield Differentiation**:
  - Set `StrategicTrajectory.Slb36RvYieldKt = 150f` (`150 kt`, matching Bulava `100–150 kt` class) and keep `PoseidonYieldKt = 2000f` (`2 Mt`). Update `TrackStoreCard` labels (`3×150 kt`, `分导核弹头 150 kt`) and change Poseidon's description from "核动力自主战略鱼雷" to **"自主战略核鱼雷 (2 Mt)"** / **"Autonomous strategic nuclear torpedo (2 Mt)"** (nuclear warhead, not nuclear propulsion).
  - In `TorpedoUnitFactory.Build`, set `blastYield = yieldKt * 1e6f` and `clonedInfo.nuclear = true` on `UT_Strat_Poseidon` (`2000 kt`) and `UT_Strat_SLB36_RV` (`150 kt`).
  - In `NuclearEffects.DetonateNuclear`, use the environment-matched prefab from the nearest stock yield tier (15/50 kt use 20 kt, 150/2000 kt use 250 kt). Preserve the stock root and particle scales. Set `MushroomCloud.yield = yieldKilotons * 1e6f` and call `Shockwave.SetOwner(ownerID, yieldKilotons)` on every wave before `Start`.
- **Native Red Nuclear Blast Exclusion Circle on M-Map**:
  - Implement `StrategicTrajectory.ExclusionZoneRadiusMetres(float yieldKilotons)`: matches Nuclear Option's exact `Missile.CheckExclusionZone()` formula `Mathf.Pow(yieldKilotons * 1e6f, 0.3333f) * 13f * 2f` (`~1,382 m` for `150 kt` SLB-36/M, `~3,276 m` for `2,000 kt` Poseidon).
  - On server launch of `Poseidon`, call `sender.NetworkHQ.AddExclusionZone(body.Missile, goal, ExclusionZoneRadiusMetres(2000f))`.
  - On server launch of `SLB-36`, register `AddExclusionZone(body.Missile, aim_k, ExclusionZoneRadiusMetres(150f))` for each unique planned target (1–3 circles), and when each live `SLB-36/M` detaches from the PBV, register `AddExclusionZone(rvBody.Missile, rvGoal, ExclusionZoneRadiusMetres(150f))` so Nuclear Option displays and auto-cleans its exact native red blast rings.

### 11.5 Real Functional Poseidon Tsunami (Removing Artificial Water Dome & Solid Ring) (`Content/NuclearEffects.cs`)
- **Visual Cleanup**: Completely delete the artificial translucent white `domeMesh` and flat solid `ringMesh` wall from `PoseidonTsunamiEffect`. Rely on Nuclear Option's native underwater nuclear column plus a physically advancing low-profile sea-surface breaker crest of dense multi-ring white spray/foam plumes (`OrdnanceEffects.MegaPlume` + particle foam wall along the wavefront).
- **Functional Tsunami Physics & Damage (`PoseidonTsunamiEffect`)**:
  - Expanding shallow-water tsunami wave propagating from **`StartRadius = 120 m` to `EndRadius = 6,500 m`** over **`Seconds = 48 s`** (phase speed `~135 m/s` tapering with distance), wave crest height decaying from **`48 m` → `10 m`** (`H(r) = 48 * (120 / r)^0.45`, clamped `[10, 48]`), active wave front band width **`±140 m`**.
  - **Surface Ship Hydrodynamic Impact (server-side)**: As the wavefront passes any non-submerged `Ship` (submarines deeper than `35 m` below the surface ride safely under the wave; ships/surfaced subs within the band are struck once per wave pass):
    - Apply realistic radial surge + vertical heave force (`rb.AddForce`) AND roll/capsize torque (`rb.AddTorque`) proportional to `waveHeight(r)` so surface vessels visibly pitch, roll heavily, or capsize.
    - Apply structural wave-slam / flooding hull damage (`part.TakeDamage`) scaled smoothly by `TsunamiShipDamage(r)` (devastating `< 1.8 km`, heavy `1.8–4.0 km`, moderate `4.0–6.5 km`).
  - **Coastal Ground Unit, Building & Parked Aircraft Sweep (server-side)**: Any `GroundVehicle`, `Building`, or landed/low-altitude `Aircraft` whose elevation above sea level is `<= TsunamiRunupMetres(r)` (up to **`35 m` coastal run-up elevation** inside `2.5 km`, tapering to `12 m` at `6.5 km`) suffers radial tsunami sweep velocity/knockback and lethal hydrodynamic impact damage (`TsunamiShoreDamage(r)`). High-altitude flying aircraft (`alt > runup + 20 m`) are unaffected.

### 11.6 Poseidon Open Shroud & Spinning 7-Blade Rotor (`Content 0.10.13`, `art/stores/strategic/`, `build.ps1`)
- Remove the solid rear endplate plug in `art/stores/strategic/concepts/r1/tools/gen_strategic_r1.js` (`x = 8.50`) AND the front-facing plug in `art/stores/strategic/models/tools/build_models.js` (`PATCH.st_poseidon` at `x = 8.47`).
- Shift the trailing root of Poseidon's 3 Y-fins slightly forward (`x = 8.06 / 8.18`) so they support the forward shroud ring cleanly while leaving the aft pump-jet duct (`x = 8.20..8.55`) fully open.
- Add a real **7-blade skewed bronze rotor** (`M.blades(7, 8.38, 0.145, 0.388, 0.14, 34, C.bronze, 'bronze')`) inside the open shroud.
- Embed `art/stores/strategic/models/build/st_poseidon.json` as `Undertow.StoreMesh.st_poseidon.json` in `build.ps1` so `TorpedoRotorExtractor` automatically extracts and spins Poseidon's 7 real bronze blades at runtime via `OrdnanceEffects.AttachPropeller`.

### 11.7 Bulava-Style 3-Stage Separable `SLB-36` 3D Architecture, Multi-Stage Trajectory & 3-Target MIRV Lock (`Content 0.10.13`, `Core 0.0.22`)
- **3D Structural Redesign (`Content 0.10.13`, referencing `准弹道与潜射导弹图解.html` Bulava plate)**:
  - **`st_slb36`** (`L = 10.40 m`, `R = 0.92 m`, fits Warden's `2.29 m` `Special` hatches with radial clearance): exported with 5 clean named child sub-meshes under `st_slb36_LOD0` (plus 1 unified far-distance `st_slb36_LOD1`):
    1. `SLB_Stage1` (`x = 6.85..10.40 m`): Stage 1 solid booster casing, interstage separation collar, 4× longitudinal cable raceways, flared skirt, 4× cold-launch guide pads, recessed TVC rocket nozzle bell.
    2. `SLB_Stage2` (`x = 3.95..6.85 m`): Stage 2 solid sustainer casing, upper interstage ring, BDF `SLB-36 ZENITH` markings, recessed Stage 2 bell nozzle.
    3. `SLB_PBV` (`x = 2.60..3.95 m`): Stage 3 liquid post-boost vehicle (分导母舱) drum, 4× lateral ACS attitude thruster pods, aft vernier bell, forward conical 6-socket payload adapter deck (`r_mount = 0.48 m`).
    4. `SLB_Fairing_L` & `SLB_Fairing_R` (`x = 0.00..2.75 m`): hollow twin clamshell blunt Bulava ogive nose fairing halves enclosing the `0.85 m`-radius internal payload bay.
  - **`st_slb36_marker`** (`L = 1.65 m`, base `r = 0.24 m`, sleek 10° conical ablative RV with graphite tip, heatshield cone, orange collar, copper base separation ring) and **`st_slb36_echo`** (`L = 1.35 m`, base `r = 0.17 m`, slender lightweight penetration decoy cone with dashed orange ring & hollow diamond mark): geometrically sized so **3× markers (`0°, 120°, 240°`) + 3× decoys (`60°, 180°, 300°`) at `r_mount = 0.48 m` physically fit inside the closed fairing on `SLB_PBV`'s deck with `>= 7 cm` inter-body clearance and `>= 11 cm` wall clearance**.
  - Update `StoreVisualBuilder.cs`, `art/stores/strategic/models/tools/build_models.js`, `blender_build.py`, and `blender_qa.py` to support multi-part LOD0 validation (union bounds + summed triangle counts + per-part `qa_check`), and pack **`Undertow_0.10.13.nobp`**.
- **Animated Bulava Multi-Stage Flight & Atmospheric Decoy Filtering (`OrdnanceMotion.cs`, `StrategicWeaponRunner.cs`, `TorpedoEntity.cs`, `TorpedoRun.cs`)**:
  - High ballistic apogee: `Slb36ApogeeMetres(range)` raised to **`8,000–22,000 m`** (`Mathf.Clamp(6500f + range * 0.24f, 8000f, 22000f)`).
  - Stage sequence on `Slb36StageRig`:
    1. Cold launch from Warden silo → surface breach → Stage 1 solid booster ignition (`SLB_Stage1` nozzle plume).
    2. **Stage 1 Separation (`s >= 0.22`)**: `SLB_Stage1` detaches and tumbles aft (`DetachedStageProp`), booster exhaust shifts to `SLB_Stage2` nozzle, `stage_sep.wav` plays.
    3. **Stage 2 Separation & Clamshell Fairing Jettison (`s >= 0.36`)**: `SLB_Stage2` detaches aft; `SLB_Fairing_L` and `SLB_Fairing_R` pop apart laterally (`±X` + slight aft + outward tumble), revealing the 3× `st_slb36_marker` + 3× `st_slb36_echo` physically mounted on `SLB_PBV`'s adapter deck.
    4. **PBV Sequential Aim & MIRV Release (`s >= 0.42`, one release every `0.75 s`: RV1 → Decoy1 → RV2 → Decoy2 → RV3 → Decoy3)**: `SLB_PBV` performs brief ACS attitude slews with cold-gas puffs; each live `SLB-36/M` or `SLB-36/E` spawns at the exact world pose of its mounted payload socket as that socket's dummy mesh hides. Empty `SLB_PBV` retires after the 6th release.
    5. **Atmospheric Reentry Filtering**: Heavy `SLB-36/M` warheads spin-stabilize (`720 deg/s`) and ignite bright plasma sheaths below `8,000 m`, plunging at `650–850 m/s` onto their assigned targets (`150 kt`). Light `SLB-36/E` decoys match velocity in thin air (`> 4,500 m`) but suffer heavy atmospheric drag below `4,500 m` (`750 → 240 m/s`), visibly lagging behind before burning out.
- **Multi-Target Locking (Up to 3 Independent MIRV Targets) (`Stores/MapStorePoint.cs`, `Stores/StrategicWeaponRunner.cs`, `Stores/StrategicPayloadBay.cs`, `Stores/TorpedoRun.cs`, `Helm/HelmStation.cs`)**:
  - Maintain a 3-slot `MirvTargetQueue` (`M1`, `M2`, `M3`) when `SLB-36` is selected:
    - Right-clicking targets or sea points on M-Map appends up to 3 distinct aimpoints/units (right-clicking an already queued target removes it; Clear resets).
    - Automatically integrates with Nuclear Option's native multi-target selection (`DynamicMap.selectedIcons` / `CombatHUD.GetTargetList()`): hostile units multi-locked using vanilla controls populate `M1..M3` (up to 3).
  - Target distribution (`StrategicTrajectory.AssignMirvTargets`):
    - **3 targets**: RV1 → T1, RV2 → T2, RV3 → T3; each decoy paired near one target (`+450 m` offset).
    - **2 targets**: RV1 → T1 (`-180 m`), RV2 → T1 (`+180 m`), RV3 → T2; decoys distributed across T1/T2.
    - **1 target**: classic 3-warhead equilateral triangle (`350 m` spread) + 3 decoys (`550 m`, rotated `60°`).
  - M-Map overlay draws numbered `M1 / M2 / M3` lines & `150 kt` preview circles and updates the fire-control bar (`目标: N/3`).

### 11.8 Version Bump & Regression Verification (`UndertowPlugin.cs`, `build.ps1`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.22`** / **`0.0.22.0`** and `build.ps1` `ExpectedPackVersion` to **`0.10.13`**.
- Embed `Undertow.StoreMesh.st_poseidon.json` in `build.ps1`.
- Add **`src/Undertow.SelfTest/V022RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v022.ps1`** (chaining `run-v021.ps1` → `run-v022.ps1`) verifying all 11.1–11.7 contracts offline.

---

## 12. Core 0.0.23 — Steady-Depth Tube Interlock, Cinematic Curling Tsunami VFX, Exoatmospheric 700 km / 6–7 km/s SLB-36 & PBV Decoy Reentry, Silky Rocket-Torpedo Water Entry

Live playtesting after `0.0.22` verified Poseidon self-hit elimination, Poseidon 7-blade spinning rotor, functional tsunami damage on ships & coastal facilities, and rocket-assisted torpedo water-entry stability. Six remaining visual, trajectory, and handling refinements are implemented in `Core 0.0.23`.

### 12.1 Steady-Depth Torpedo Tube Launch Interlock (`Platform/SubmarinePlatform.cs`, `Stores/TorpedoRun.cs`, `Stores/StrategicPayloadBay.cs`)
- **Root Cause**: Even with geometric clearance preventing detonation, firing tube-launched torpedoes while a submarine is actively diving or surfacing still causes visual hull clipping.
- **Fix**:
  - Expose `VerticalSpeedMps` on `SubmarinePlatform` (`Ship.rb.velocity.y`, `0` if unavailable).
  - Add pure helper `TorpedoRun.CanFireTubeAtDepthMotion(float depthM, float orderedDepthM, float verticalSpeedMps, bool crashDive, bool emergencyBlow, bool surfaced)`:
    - Rejects tube launches (`!vertical`, covering `HT-533`, `WH-650`, `ST-533`, `ST-533G`, `IRM-S2U`, `RDT-22`, `AShM-300T`, and bow-tube `Poseidon`) whenever `crashDive || emergencyBlow || Mathf.Abs(verticalSpeedMps) > 0.35f || (!surfaced && Mathf.Abs(orderedDepthM - depthM) > 1.5f)`.
    - Returns a clear localized notice (`"潜艇正在上浮或下潜，请稳深后再发射鱼雷"` / `"Hold steady depth before firing torpedo tubes"`) and retains stock. Vertical VLS/silo weapons (`AGM-99`, `AShM-300`, `SLB-36`) and surface ships are unaffected.

### 12.2 Silky Rocket-Assisted Torpedo Water-Entry Transition (`Stores/OrdnanceMotion.cs`, `Stores/TorpedoRun.cs`)
- **Root Cause**: `OrdnanceMotion.Descend` hard-snapped `PitchDeg` from `-62°` to `-22°` on the single frame `Y <= 0`, causing a visible unnatural kink right at splashdown.
- **Fix**:
  - On `Y <= 0` in `OrdnanceMotion.Descend`, **preserve exact entry `PitchDeg` (`~-62°`) and `YawDeg`** with zero angular discontinuity.
  - Enter `Stage.Terminal` with a two-phase hydrodynamic pullout: brief water-entry deceleration (`14.5 → 9.5 m/s` over `0.45 s`), then organic rudder pullout (`PitchRate` ramping smoothly via C1 curve up to `38 deg/s` over `0.35 s`) pulling level from `-62° → 0°` over `~1.8 s` while accelerating to `24 m/s`. Maintain the `1.5 s` shallow-seabed floor-clamp pullout safety window.

### 12.3 Cinematic Multi-Layer Curling Ocean Tsunami VFX (`Content/TsunamiWaveVisual.cs`, `Content/NuclearEffects.cs`)
- **Root Cause**: Sparse point-sampled `MegaPlume` puffs left the expanding tsunami wave front nearly invisible across open ocean.
- **Fix**: Build a dedicated 4-layer procedural ocean-wave visual (`TsunamiWaveVisual`) synced directly to `PoseidonTsunamiEffect`'s physical wave radius `120 m → 6,500 m` and crest height `48 m → 10 m`:
  1. **Sculpted Curling Ocean-Wave Wall Mesh** (`128` radial segments × `12` cross-section profile ribs): steep concave leading bore face curling into a breaking crest lip, broad rear water swell tapering smoothly back into sea level, animated organic radial height/phase undulation, rendered with URP Lit (`_Smoothness = 0.78`) using runtime-generated seamless turbulent water albedo + tangent normal map scrolling radially forward, shading smoothly from deep ocean teal-blue (`#0E4D64`) through translucent turquoise crest (`#2E8EA6`) to frothy whitewater lip (`#EEF7FA`).
  2. **Continuous 360° Ring-Emitter Whitewater Breaker Curtain**: GPU `ParticleSystem` emitting overlapping `18–55 m` billowing white spray & tumbling foam plumes (`water_splash.png` / `bubbles.png`) around the entire expanding crest lip and wave foot.
  3. **Trailing Turbulent Whitewater Foam Apron**: flush sea-surface streaky foam carpet (`120–350 m` behind the crest, alpha fading smoothly to `0` at its trailing edge).
  4. **Shoreline & Impact Crashing-Surf Plumes**: extra `30–60 m` crashing breaker bursts wherever the wave strikes ships or shallow coastline (`WaterColumn.DepthAt < 18 m`).

### 12.4 Exoatmospheric `550–700 km` SLB-36 Ballistic Arc, Faster-Than-PBV MIRV Separation, `6–7 km/s` Reentry & PBV Reentry Decoy (`Stores/OrdnanceMotion.cs`, `Stores/StrategicWeaponRunner.cs`, `Stores/TorpedoEntity.cs`, `Stores/TorpedoRun.cs`, `Stores/TrackStoreCard.cs`, `Content/Slb36StageRig.cs`)
- **Exoatmospheric Apogee (`550–700 km`)**:
  - `StrategicTrajectory.Slb36ApogeeMetres(rangeM)` raised to **`Mathf.Clamp(520000f + (float)rangeM * 2.5f, 550000f, 700000f)`** (`700,000 m` at `≥ 72 km` range).
  - Replace horizontal-only slope steering in `OrdnanceMotion.Boost` & `Reenter` with **arc-parameterized ballistic kinematics (`u ∈ [0, 1]`)** so steep exoatmospheric arcs (`H = 700 km` over `15–120 km` map ranges) execute smooth, overshoot-free turns across apogee (`~3 deg/s` peak pitch rate).
  - Stage milestones along arc parameter `u`: Stage 1 sep at `u = 0.045` (`~115 km`), Stage 2 + clamshell fairing jettison at `u = 0.14` (`~335 km`), PBV sequential dispensing starting at `u = 0.30` (`~580–620 km`, `0.90 s` interval).
- **Faster-Than-PBV Separation & `6–7 km/s` Hypersonic Reentry**:
  - PBV cruises through exoatmospheric dispensing at **`~6,050 m/s`** (applying subtle `-20 m/s` retrograde vernier recoil per release).
  - Each released `SLB-36/M` warhead inherits `PBV_Speed + 75 m/s` (`~6,125 m/s`, immediately pulling smoothly **ahead** of the PBV nose along a `C¹`-continuous quadratic Bezier ballistic arc!) and accelerates under gravity to **`6,400–6,950 m/s`** (`6.4–6.95 km/s`) on reentry.
  - Light `SLB-36/E` decoys also separate **ahead** of the PBV (`PBV_Speed + 45 m/s`), hold hypersonic speed in vacuum (`> 35 km`), and decelerate sharply under thick atmospheric drag below **`35,000 m`** (`→ 450 m/s`).
  - Raise `TorpedoEntity.DriveBody` and `measuredSpeed` velocity caps from `2,200 / 2,000 m/s` → **`10,000 m/s`**, raise ballistic `EnduranceSeconds` to **`600 s`**, and ignite descending reentry plasma trails below **`45,000 m`**.
- **Empty `SLB_PBV` Reentry as a 4th Decoy (No Mid-Air Self-Destruct)**:
  - After all 6 payloads (`3 RVs + 3 decoys`) are dispensed, instead of retiring/self-destructing in space, `SLB_PBV` transitions directly into `Stage.BallisticReentry` (`isDecoy = true`), continuing over the `700 km` apogee and tumbling (`40 deg/s`) down toward an offset aimpoint near the target centroid as a high-RCS (`2.5`) atmospheric decoy that flares, decelerates below `45 km`, draws SAM fire, and fizzles on impact (zero nuclear blast).

### 12.5 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.23`** / **`0.0.23.0`**.
- Add **`src/Undertow.SelfTest/V023RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v023.ps1`** (chaining `run-v022.ps1` → `run-v023.ps1`) verifying all 12.1–12.4 contracts offline.

---

## 13. Core 0.0.24 — Rolling Multi-Train Tsunami Wave Animation, 10 km Map-Scale SLB-36 Apogee with 6.4–6.84 km/s Hypersonic Dive & Zero-Teleport MIRV Spawn Sync

Playtesting `0.0.23` confirmed all prior issues resolved except three targeted refinements:

### 13.1 Rolling, Breaking Multi-Train Ocean Tsunami Animation (`Content/TsunamiWaveVisual.cs`, `Content/NuclearEffects.cs`)
- **Root Cause**: A single static-silhouette wave wall mesh with sparse 360°-diluted spray dots read visually as a rigid expanding solid ring.
- **Fix**:
  - **Multi-Train Concentric Swells (3 Waves)**: Render a primary breaking tsunami bore (`R`) followed by a secondary rolling swell (`R - 115 m`, `0.52×` height) and tertiary trailing swell (`R - 235 m`, `0.26×` height), with a much broader, gentler ocean-matched rear swell (`180–260 m` wide) and soft ocean lighting so the base blends seamlessly into Nuclear Option's sea without a hard dark pipe edge.
  - **Traveling Breaking / Collapsing / Re-Forming Crest Cycles (`BreakingWavePhase`)**: Modulate each radial sector's cross-section dynamically with traveling wave harmonics so different sectors around the perimeter continuously swell, pitch forward into a plunging barrel, collapse downward into turbulent whitewater, and re-build — eliminating rigid uniform extrusion.
  - **Cascading Dual-Scroll Whitewater Foam Curtain**: Two counter-phased alpha-feathered whitewater foam layers cascading forward over the curling lip and plunging into the leading trough.
  - **Camera-Arc Dense Volumetric Tumbling Surf Emitters**: Alongside the 360° background mist ring, dynamically orient two dense GPU `ParticleSystem` arc emitters along the `±55°` sector facing `Camera.main`, emitting large overlapping tumbling billowing spray & crashing-surf clouds (`25–75 m`, angular spin `±90 deg/s`) that pitch over the wave lip, fall down the face, and break up any rigid mesh edge from every viewing angle.

### 13.2 Map-Scale `~10 km` SLB-36 Apogee with `6,400–6,840 m/s` Hypersonic Terminal Dive (`Stores/StrategicWeaponRunner.cs`, `Stores/OrdnanceMotion.cs`, `Stores/TrackStoreCard.cs`)
- **Apogee**: Set `StrategicTrajectory.Slb36ApogeeMetres(double rangeM)` to **`Mathf.Clamp(8500f + (float)rangeM * 0.038f, 8500f, 12000f)`** (`~9.0 km` at 12 km, **`~10.0 km`** at 40 km, `~11.5 km` at 80 km, `12.0 km` max), well matched to Nuclear Option's map scale (`~32–48 s` total flight time).
- **Stage Timing & Speeds**:
  - Stage 1 (`u = 0.00..0.14`, `0..4.8 km`): ramps `20 → 950 m/s` → Stage 1 separation.
  - Stage 2 (`u = 0.14..0.30`, `4.8..8.4 km`): ramps `950 → 1,850 m/s` → Stage 2 separation & clamshell fairing jettison.
  - PBV dispensing (`u = 0.30..0.58`, gliding smoothly across the `~10 km` apex at **`1,850 m/s`**, `0.75 s` interval, `-12 m/s` vernier recoil per release).
  - **Live `SLB-36/M` warheads**: separate smoothly ahead of PBV at `PBV_Speed + 65 m/s` (`~1,915 m/s`), then accelerate aggressively down their reentry dive to reach **`6,400–6,840 m/s` (`6.4–6.84 km/s`)** terminal impact speed with glowing plasma sheath below `8,500 m`.
  - **Light `SLB-36/E` decoys**: separate smoothly ahead of PBV at `PBV_Speed + 45 m/s`, accelerate to `~3,200 m/s` above `4,500 m`, then brake under thick atmospheric drag below `4,500 m` down to `420 m/s`.
  - **Empty `SLB_PBV` decoy**: enters tumbling (`40°/s`) decoy reentry right after all 6 payloads depart, flaring below `8,500 m` and braking below `5,500 m` to `300 m/s`, fizzling cleanly on impact (zero yield).

### 13.3 Zero-Teleport Frame-Synchronized MIRV Ejection (`Stores/StrategicWeaponRunner.cs`, `Stores/TorpedoRun.cs`, `Stores/TorpedoEntity.cs`)
- **Root Cause**: `SlotLaunch` read `worldPos` from `Slb36StageRig` (whose interpolated `transform.position` lagged `1–2` physics frames behind `bus.Position`), AND spawning a new `Missile` on the PBV's `FixedUpdate` left a 1-frame PhysX integration offset relative to `PBV.rb.position`, causing freshly ejected warheads to snap behind the PBV for 1–2 seconds before overtaking it.
- **Fix**:
  - Use `Slb36StageRig.EjectPayloadSlot` strictly for hiding the mounted dummy cone, puff, sound, and PBV recoil wobble — ALWAYS compute the simulated ejection position `at` in the PBV's exact simulated `bus.Position` frame (`bus.Position + right * mount.x + up * mount.y + forward * mount.z`), advanced by `+(velocity - bus.Velocity) * dt` so it matches the post-step PBV frame.
  - Spawn the MIRV `Rigidbody` at `spawnLocal = Local(at) - velocity * dt` and explicitly initialize `rb.position = spawnLocal` and `rb.velocity = velocity` immediately in `TorpedoRun.TrySpawnBody` / `TorpedoEntity.Launch`, so at Render Frame 0 the warhead starts on the exact PBV socket (`0.00 m` offset), after PhysX Step 0 it is cleanly `+push * dt` ahead of the PBV nose, and on Step 1+ its axial distance ahead of the PBV grows strictly monotonically with zero backward teleport!

### 13.4 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.24`** / **`0.0.24.0`**.
- Add **`src/Undertow.SelfTest/V024RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v024.ps1`** (chaining `run-v023.ps1` → `run-v024.ps1`) verifying all 13.1–13.3 contracts offline.

---

## 14. Core 0.0.25 — Balanced `~70 km` SLB-36 Ballistic Arc & `9,000–10,000 km/h` Interceptable Terminal Reentry, Clean Submarine Hulls for `Poseidon` & `WH-650`

Playtesting `0.0.24` confirmed rolling tsunami waves and zero-teleport MIRV separation are working cleanly. Three final tuning & 3D mesh cleanups are applied in `Core 0.0.25`:

### 14.1 `~70 km` Near-Space SLB-36 Apogee & `9,000–10,000 km/h` (`2,500–2,780 m/s`) Interceptable Terminal Reentry (`Stores/StrategicWeaponRunner.cs`, `Stores/OrdnanceMotion.cs`, `Stores/TrackStoreCard.cs`)
- **Apogee**: Set `StrategicTrajectory.Slb36ApogeeMetres(double rangeM)` to **`Mathf.Clamp(58000f + (float)rangeM * 0.22f, 60000f, 75000f)`** (`~60.6 km` at 12 km, `~66.8 km` at 40 km, **`~71.2–75.0 km`** at 60–80 km — clearly clearing the blue atmosphere into an unmistakable steep ballistic arc while completing flight in `~75–95 s`).
- **Balanced Interceptable Reentry Speed (`9,000–10,000 km/h` = `2,500–2,780 m/s`)**:
  - Stage 1 (`u = 0.00..0.10`): accelerates `20 → 1,350 m/s` → Stage 1 separation (`~25 km`).
  - Stage 2 (`u = 0.10..0.24`): accelerates `1,350 → 2,250 m/s` → Stage 2 separation & clamshell fairing jettison (`~51 km`).
  - PBV dispensing (`u = 0.28..0.52`): glides across the `~70 km` apex at **`2,250 m/s`** (`~8,100 km/h`, `-14 m/s` vernier recoil per release → `2,250 → 2,166 m/s`), ejecting each `SLB-36/M` (`+65 m/s` ahead) and `SLB-36/E` (`+45 m/s` ahead) frame-synchronized with zero backward teleport.
  - **Live `SLB-36/M` warheads**: accelerate smoothly along their reentry dive to **`2,500–2,780 m/s` (`9,000–10,000 km/h`)** (`Slb36ReentryMinMps = 2500f`, `Slb36ReentryMaxMps = 2780f`, `Slb36ReentrySpeedMps = 2640f`), giving high-tier SAM defenses a real tactical interception window against the saturated MIRV + decoy cloud while igniting descending reentry plasma below **`28,000 m`**.
  - **Light `SLB-36/E` decoys**: maintain RV-matching speed above `14,000 m`, then brake under atmospheric drag below **`14,000 m`** down to `380 m/s`.
  - **Empty `SLB_PBV` decoy**: continues tumbling (`40°/s`) from `~70 km` into the target zone as a 4th high-RCS decoy, flaring below `28,000 m`, braking below `18,000 m` down to `280 m/s`, and fizzling on impact (zero nuclear yield).
  - Set ballistic `EnduranceSeconds = 360f`.

### 14.2 Remove Aircraft Suspension Lugs / Dorsal Spine on `Poseidon` & `WH-650` (`art/stores/`, `build.ps1`, `Content/StrategicRuntimeMeshBuilder.cs`, `Stores/StoreDrill.cs`)
- **`st_poseidon`**: Remove the dorsal suspension spine rail and twin aircraft bomb-rack lugs in `art/stores/strategic/concepts/r1/tools/gen_strategic_r1.js` (line 65); regenerate via Node + Blender 5.2 QA (`all_ok: true`), preserving the open shroud and 7-blade bronze rotor (`TorpedoRotorExtractor`).
- **`st_wh650`**: Remove the dorsal lug/ribbed plate assembly in `art/stores/concepts/r3/tools/gen_stores_r3.js` (line 99); regenerate `art/stores/models/` via Node + Blender 5.2 QA (`all_ok: true`), preserving WH-650's 650 mm cylindrical body, fins, and 6+5 contra-rotating bronze rotors (`TorpedoRotorExtractor`).
- **Runtime Delivery (`Undertow.Core.dll`)**: Embed `st_wh650_albedo.png` and `st_wh650_mask.png` alongside the updated `st_wh650.json` in `build.ps1`, and route `StoreDrill.VisualPrefab("WH-650")` through `StrategicRuntimeMeshBuilder.GetOrBuild("st_wh650", packPrefab)` so BOTH clean lug-free `Poseidon` and `WH-650` appear immediately in-game on top of `Undertow_0.10.12.nobp`!

### 14.3 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.25`** / **`0.0.25.0`**.
- Add **`src/Undertow.SelfTest/V025RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v025.ps1`** (chaining `run-v024.ps1` → `run-v025.ps1`) verifying all 14.1–14.2 contracts offline.

---

## 15. Core 0.0.26 — Physical Compartment Flooding, Buoyancy Tug-of-War, HPA Emergency Blow, Damage-Control Loop & Forced-Surfacing Assists (§7–§8)

With all weapons, propulsion, trajectory, and 3D store assets stabilized and playtest-approved through `Core 0.0.25`, `Core 0.0.26` delivers Priority #1 of the next-phase roadmap: replacing binary damage/sinking with a physically grounded 3-compartment pressure-hull flooding, buoyancy tug-of-war, damage-control, and forced-surfacing gameplay loop.

### 15.1 3-Compartment Pressure-Hull Flooding, Hydrostatic Pressure & Trim Torque (`Platform/SubmarineFlooding.cs`, `Platform/SubmarinePlatform.cs`)
- **Compartment Topology**: Map the submarine's 3 real pressure-hull `ShipPart` sections cleanly (`Bow` = `bow`/`bow1`, capacity weight `0.28`, longitudinal arm `+0.34 L`; `Midships` = `Root`/`ship.name`, weight `0.44`, arm `0.00`; `Stern` = `stern`/`stern1`, weight `0.28`, arm `-0.34 L`). The external `sail` is monitored separately and does NOT flood the pressure hull.
- **Hit-to-Breach & Over-Depth Weeping**:
  - Each compartment tracks `HealthFraction` (`1..0`), `Breach` (`0..1`), `Water` (`0..1`), and `Destroyed`.
  - Taking battle damage opens hull breach area proportional to the HP drop (`+1.6 × ΔHP_frac`, clamped `0..1`); losing/detaching a pressure-hull part jumps its `Breach` to `0.90` with an unpatchable floor of `0.35`.
  - **Reduced Structural Depth Rating (`EffectiveWorkingDepth`)**: Damaged pressure hull shrinks safe operating depth smoothly: `EffectiveWorkingDepth = WorkingDepth × lerp(1.0, 0.58, HullDamageFraction)`. Operating deeper than `EffectiveWorkingDepth` opens progressive pressure weeping leaks (`+0.012 × excessFraction / s`) across compartments and accelerates `HullStress`.
- **Bernoulli Hydrostatic Ingress**:
  - Seawater ingress scales with the square root of pressure head:
    - Reference depth `60 m`: `P(d) = sqrt(max(0, d - 1.5) / 60)` when submerged; on the surface (`d <= surfacedDraft + 0.8 m`) drops to `0.12×` residual freeboard wash.
    - Base ingress rate at `Breach = 1.0`, `Depth = 60 m`: `0.032 / s` (`~2×` faster at `240 m`, `~0.47×` at `15 m` periscope depth — creating strong tactical incentive to climb shallow immediately after taking a hit).
- **Buoyancy Tug-of-War & Asymmetric Longitudinal Trim Torque**:
  - `TotalFloodFraction = 0.28 * Bow.Water + 0.44 * Mid.Water + 0.28 * Stern.Water`.
  - Reserve buoyancy scale `ReserveScale = max(Hull.Neutral, Hull.Weight * 0.12)`.
  - **Flooding Weight Force**: `FloodWeightNewtons = 2.0 * TotalFloodFraction * ReserveScale` applied downward at `rb.worldCenterOfMass`.
    - `TotalFloodFraction <= 0.36`: normal ballast & planes maintain depth; Emergency Blow rapidly broaches the boat.
    - `0.36 < TotalFloodFraction <= 0.50`: sluggish climb; heavy negative trim.
    - `0.50 < TotalFloodFraction <= 0.63`: overwhelms normal reserve buoyancy (`FloodWeight > Neutral`); boat sinks unless **Emergency Blow** (HPA over-pressure) fires!
    - `TotalFloodFraction > 0.63` (or `> 0.50` after HPA exhaustion): `Unrecoverable = true` → `Foundering = true` (`effectiveFloat < Weight`), sinking uncontrollably toward crush depth.
  - **Asymmetric Trim Torque**: `FloodTrimTorqueNm = 0.028 * Hull.Weight * Spec.LengthM * (Stern.Water - Bow.Water)` (same convention as `DepthKeeper.Torque`: negative pushes bow down when Bow floods; positive lifts bow when Stern floods, tuned below `0.030 * Weight * Length` plane authority to produce dramatic 10–25° nose-heavy lists without accidental capsizing).
- **HPA Emergency Blow Air Bank (`BlowAirFraction`, `0..1`)**:
  - Drains over **`28 s`** (`1/28 / s`) during submerged `EmergencyBlow`; delivers up to **`+0.26 × ReserveScale`** bonus over-pressure upward buoyancy reserve (tapered smoothly below `12%` air and tapered at the surface so the hull never levitates out of the water) plus **`+0.018 / s`** compressed-air dewatering boost and **`+18 dB`** acoustic roar.
  - Recharges at **`1/55 / s`** (`~55 s` empty→full) whenever `airAvailable` (surfaced OR snorkelling at periscope depth) and not blowing.

### 15.2 Damage Control, Bilge Pumping & Acoustic Trade-Off (`Platform/SubmarineFlooding.cs`, `Platform/PowerPlant.cs`, `Platform/SubmarinePlatform.cs`)
- **Pump Modes (`DamageControlPumpMode`)**:
  - **`Silent` (`0`)**: Pumps secured (`0 / s` dewatering, **`+0 dB`** noise); crew quietly shores breaches at `0.7×` base speed.
  - **`Auto` (`1`, default)**: Standard bilge pumping (`0.011 / s` base dewatering, **`+6 dB`** noise only while actively pumping water), crew shores breaches at `1.0×` (`0.010 / s` base, reduced under high depth pressure by `1 / (1 + 0.5 * P(d))`).
  - **`Boost` (`2`)**: Emergency high-pressure bilge pumping (`0.024 / s` base dewatering, **`+14 dB`** noise while actively pumping, **`+2.5 %/min`** extra battery draw on conventional boats), crew shores breaches at `1.5×`.
- **Back-Pressure & Compartment Priority (`FocusCompartment`: `-1 = Auto/Worst`, `0 = Bow`, `1 = Midships`, `2 = Stern`)**:
  - Bilge dewatering scales with hydrostatic back-pressure `1 / (1 + depth / 180 m)` (draining much faster near the surface).
  - Focused compartment (or auto-selected worst leaking/flooded compartment) receives **`1.6×`** shoring speed and **`1.5×`** pumping share (`0.7×` to non-focused).
- **Forced-Surfacing Assist Credit Fix (`Platform/SubmarinePlatform.cs`, `Stores/SubmarineAssists.cs`)**:
  - Preserve the existing 5-argument `ForcedSurface(...)` and 2-argument `AssistWindow.Surface(...)` behavior (`V016` backward compatibility: dry voluntary Emergency Blow stays excluded).
  - Add flooding-aware overloads: when hostile battle damage opens active compartment flooding (`FloodingEmergency = true`), surfacing via Emergency Blow or climbing to shallow water to survive DOES trigger `ForcedSurface` and credits the `≥ 50%` forced-surface kill share in `SubmarineAssists` at `sum >= 0.12f` hull damage (so lightweight ASW torpedoes that force a boat to blow tanks and broach properly earn their assist!).

### 15.3 Flooding / Blow Procedural Audio & 3D Leak / Surface Oil-Slick Visuals (`art/refit/media/`, `Content/RefitMedia.cs`, `Content/SubmarineAudio.cs`, `Content/SubmarineFloodingVisual.cs`)
- **New Embedded Refit Audio (`21 → 23` resources in `build.ps1`)**:
  - `flood_rush.wav` (`3.000 s` seamless PCM16 mono 44.1 kHz): pressurized seawater inrush + bulkhead turbulence loop (`--only-v026` in `gen_media.py`; all 21 prior assets remain byte-identical to their pinned SHA-256).
  - `blow_vent.wav` (`3.000 s` seamless PCM16 mono 44.1 kHz): roaring high-pressure ballast air-vent hiss & low-end tank blow loop.
  - Wired into `Content/SubmarineAudio.cs`: cabin flooding rush loop scales smoothly with ingress rate; HPA blow vent roars while `EmergencyBlow && BlowAirFraction > 0.01`; `hull_creak.wav` triggers below `EffectiveWorkingDepth` or during heavy flooding (`TotalFloodFraction > 0.20`).
- **3D Visual Cues (`Content/SubmarineFloodingVisual.cs`)**:
  - **Compartment Leak Bubble Plumes**: 3 hull-mounted rising trapped-air bubble streams (`Bow` / `Midships` / `Stern`) scaled by each compartment's active `Breach` and `Water`.
  - **Sea-Surface Oil-Slick & Bubble-Boil Trail**: World-space floating dark iridescent oil-slick + foaming bubble-boil patch pinned cleanly to `Datum.LocalSeaY` directly above any breached/leaking submarine (unparented and cleaned up on `OnDestroy` so hull roll/pitch never tilts it and `HideDonorLook` never hides it), giving overhead ASW aircraft and surface ships a realistic hunting cue.
  - **Emergency Blow Ballast Vent Plumes**: Port and starboard pressurized white air-bubble curtains venting from the main ballast hull vents during `EmergencyBlow` while HPA air remains.

### 15.4 Helm HUD Damage-Control Strip & Hotkeys (`Helm/HelmSettings.cs`, `Helm/HelmStation.cs`, `Helm/HelmHud.cs`)
- Add `HelmAction.DamageControlPump` (default **`X`**, cycles `Auto → Boost → Silent`) and `HelmAction.DamageControlFocus` (default **`T`**, cycles `Auto → Bow → Midships → Stern`).
- Add a compact bilingual Damage-Control strip inside the Helm HUD:
  - 3 compartment cells (`[艏 BOW]` `[中 MID]` `[艉 STERN]`) showing flood/breach status, color-coded (`On` / `Warn` / `Bad`), with `[*]` indicating crew focus (clickable when pointer is free or cycled via `T`).
  - Compact HPA Air Bank bar (`高压气 / HPA %`), net buoyancy balance readout, and `PumpMode` toggle cell (`静默 0dB` / `常规 +6dB` / `全力 +14dB`, clickable or cycled via `X`).
  - Alert bar surfaces `EffectiveWorkingDepth` exceedance, active flooding, HPA depletion, and forced-surfacing warnings while keeping `HelmOrders` / `HelmReplyV2` wire layout backward-compatible.

### 15.5 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.26`** / **`0.0.26.0`** (update `V025RegressionChecks.cs` version gate to `>= 0.0.25`).
- Add **`src/Undertow.SelfTest/V026RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v026.ps1`** (chaining `run-v025.ps1` → `run-v026.ps1`) verifying all 15.1–15.4 contracts offline (`V0.0.16–V0.0.26` 100% pass).

---

## 16. Core 0.0.27 — Physicalized Layered Underwater Countermeasures (§9 Soft-Kill Decoys & Hard-Kill Anti-Torpedoes)

With physical compartment flooding, buoyancy tug-of-war, and damage control playtest-approved in `Core 0.0.26`, `Core 0.0.27` delivers Priority #2: decisively replacing the old 0-metre placeholder shield (`CancelOne` / `TryCancelHt533`) with physicalized 3D layered underwater countermeasures across all 6 authored store models (`NM-2`, `SD-5`, `TD-1`, `MD-6`, `ATT-16`, `ATR-10`).

### 16.1 Layered Countermeasure Specifications & Seeker-Type Differentiation (`Stores/CountermeasureSpecs.cs`, `Stores/CountermeasureLogic.cs`)
- **Torpedo Seeker Taxonomy (`TorpedoSeekerKind`)**:
  - `Passive` (`LT-324`): listens for acoustic radiation; strongly seduced by broadband noise curtains (`NM-2`) and acoustic decoys (`SD-5`, `TD-1`, `MD-6`).
  - `ActivePassive` (`HT-533`, `LT-324G`, `RDT-22`, `AShM-300T`, `ST-533G`, `Poseidon`): uses active pings + passive reception; resists stationary bubbles (`NM-2` moderate `0.45`) better than passive-only seekers, strongly seduced by mobile/towed acoustic transponders (`SD-5` `0.90`, `TD-1` `0.88`, `MD-6` `0.85`). Active wire guidance (`HT-533` with live parent track) applies a `0.65×` resistance multiplier against soft decoys.
  - `WakeHoming` (`WH-650`): tracks ship bubble wakes; **immune (`0.00`)** to stationary `NM-2`, minimally affected by small `SD-5` (`0.15`), moderately disrupted by stern-towed `TD-1` (`0.42`) and artificial cross-wake `MD-6` (`0.55`).
  - `Inertial` (`ST-533`): unguided supercavitating straight runner; **100% immune (`0.00`)** to all soft-kill decoys — only stoppable by evasion or Layer-2 hard-kill interceptors!
- **Layer 1 — Soft-Kill Acoustic & Wake-Breaking Decoys**:
  1. **`NM-2` (喧声弹 / Clamor Noise Maker)**: Ejected laterally (`4 m/s`), sinks slowly (`0.15 m/s`) hovering near launch depth for **`90 s`**; broadband chemical bubble/noise jammer (`154 dB`, jamming radius **`450 m`**; `Passive 0.80`, `ActivePassive 0.45`, `WakeHoming 0.00`, `Inertial 0.00`).
  2. **`SD-5` (幻影机动诱饵 / Phantom Mobile Submarine Decoy)**: Self-propelled underwater decoy running at **`12 kn` (`6.2 m/s`)** along an evasive `±45°` diverging serpentine track for **`150 s`**; active echo transponder (`148 dB`, attraction radius **`950 m`**; `Passive 0.85`, `ActivePassive 0.90`, `WakeHoming 0.15`, `Inertial 0.00`).
  3. **`TD-1` (塞壬拖曳诱饵 / Siren Towed Surface-Ship Decoy)**: Streamed from ASW ship stern (`UT_Fathom`, `UT_DynamoS`) on a visible tow cable **`260 m`** astern at **`-12 m`** depth for **`240 s`**; amplified warship acoustic emitter (`158 dB`, attraction radius **`1,100 m`**; `Passive 0.88`, `ActivePassive 0.88`, `WakeHoming 0.42`, `Inertial 0.00`).
  4. **`MD-6` (模仿机动诱饵 / Mimic Mobile Surface-Ship Decoy)**: Launched off surface-ship beam lockers, runs outward at **`14 kn` (`7.2 m/s`)** at **`-10 m`** depth for **`120 s`**, laying a noisy cross-wake bubble stream (`155 dB`, attraction radius **`900 m`**; `Passive 0.85`, `ActivePassive 0.85`, `WakeHoming 0.55`, `Inertial 0.00`).
- **Layer 2 — Hard-Kill Anti-Torpedo Interceptors (`6,000 m` Detect / `2,500 m` Intercept Envelope)**:
  5. **`ATT-16` (哨兵反鱼雷鱼雷 / Picket Anti-Torpedo Torpedo)**: Carried by `UT_Warden` (`4`), `UT_Fathom` (`8`), `UT_DynamoS` (`8`). Auto-detects hostile torpedoes at **`6,000 m`** and launches once threat closes inside **`2,500 m`** (max 1 active interceptor per threat, `10 s` re-engage cooldown). Flies physically at **`42 m/s`** (`65°/s` yaw, `35°/s` pitch) using pure 3D lead-intercept guidance (`ComputeInterceptLead`), detonating at **`18 m`** proximity blast radius against ALL underwater torpedoes (including `WH-650`, `ST-533`/`ST-533G`, and `Poseidon`).
  6. **`ATR-10` (栅栏反鱼雷火箭深弹 / Palisade Anti-Torpedo Rocket Barrage)**: Carried by `UT_DynamoS` (`40` rockets). Launches a rapid **4-rocket ballistic salvo** (`0.22 s` spacing, `350–2,500 m` intercept zone) from deck launchers at **`185 m/s`** (`45–160 m` apex) onto the torpedo's predicted lead point, plunges into the sea, sinks at **`24 m/s`** to the torpedo's depth, and detonates a **`24 m`** underwater shock kill zone capable of saturating even `103 m/s` supercavitating torpedoes!

### 16.2 Physicalized Entity Simulation, Seeker Seduction & Hard-Kill Interception (`Stores/CountermeasureEntity.cs`, `Stores/TorpedoDefenseController.cs`, `Stores/TorpedoRun.cs`)
- **Replace 0 m Placeholder Magic**: Remove instant hit-deletion (`CancelOne` / `TryCancelHt533`) from `TorpedoRun.ArriveAt()`. Keep `StoreDrillHistory` properties intact for legacy test compilation compatibility while routing live `StoreDrill.Boat` / `Surface` and `TorpedoDefenseController` launches to real physicalized `CountermeasureEntity` instances.
- **Physical Seeker Seduction**: During `TorpedoRun.Guide()` / `Acquire()`, live torpedoes evaluate both real enemy vessels and live enemy soft decoys (`CountermeasureEntity.Live`) via `CountermeasureLogic.EvaluateSeekerSeduction(...)`. When a decoy wins lock, the torpedo physically steers onto the decoy (`homingDecoy`) and detonates harmlessly on contact (`15 m`, destroying the decoy and marking `Intercepted = true`, `StoppedByModel = decoy.Model`, `Diverted = true`) — or runs out of fuel chasing it away!
- **Physical Mid-Water Hard-Kill**: When `ATT-16` or `ATR-10` reaches kill fuse radius (`18 m` / `24 m`) of a live hostile `TorpedoRun`, it calls `TorpedoRun.InterceptByHardKill(...)`: conventional torpedoes detonate cleanly in mid-water (`OrdnanceEffects.DetonateUnderwater`, `Hit = false`, `Intercepted = true`, `StoppedByModel = "ATT-16" / "ATR-10"`), while strategic nuclear `Poseidon` triggers its salvage nuclear detonation at the distant intercept coordinates.
- **Automatic & Manual Layered Defense (`TorpedoDefenseController.cs`)**:
  - Automatically attached to `SurfaceEscort` (`UT_Fathom`, `UT_DynamoS`) and `SubmarinePlatform` (`UT_Murmur`, `UT_Scylla`, `UT_Warden`, `UT_Maelstrom`).
  - Surface ships automatically stream `TD-1` (`<= 4 km`), launch `MD-6`/`NM-2` soft decoys (`<= 3.5 km` / `<= 1.8 km`), and engage with `ATR-10` / `ATT-16` hard-kill interceptors inside **`2.5 km`**.
  - `UT_Warden` supports toggleable **Auto Hard-Kill `ATT-16` Point-Defense** (default ON, auto-intercepts inside `2.5 km`), while AI submarines also automatically deploy `SD-5`/`NM-2` and `ATT-16` when threatened!

### 16.3 Acoustic/Map Display, Procedural Audio, 3D VFX & Helm Controls (`OrdnanceTracker.cs`, `TacPlot.cs`, `TacticalMapOverlay.cs`, `art/refit/media/`, `SubmarineAudio.cs`, `Helm/`)
- **Sonar & M-Key Map Visibility**: Live physicalized decoys and interceptors register as `OrdnanceEntry` items (`IsCountermeasure = true`, `IsDecoy`) with real `AcousticSource` emission so friendly displays show deployed decoys (`NM-2`/`SD-5`/`TD-1`/`MD-6` + towed cable line) and interceptors (`ATT-16`/`ATR-10`), while enemy sonars genuinely hear loud decoys (`148–158 dB`)!
- **New Embedded Procedural Audio (`23 → 25` `Undertow.Refit.*` resources in `build.ps1`)**:
  - `decoy_eject.wav` (`1.200 s` PCM16 mono 44.1 kHz): pneumatic countermeasure mortar ejection + chemical bubble burst (`--only-v027` in `gen_media.py`; all 23 prior files remain byte-identical to their pins).
  - `torpedo_warn.wav` (`1.000 s` PCM16 mono 44.1 kHz): crisp dual-tone submarine torpedo-warning alarm pulse played by `SubmarineAudio` whenever a hostile torpedo is tracked within `6 km` (faster cadence inside `2.5 km`).
- **3D Visuals**: Authored prefabs (`st_nm2`, `st_sd5`, `st_td1`, `st_md6`, `st_att16`, `st_atr10`) paired with chemical bubble clouds (`NM-2`), acoustic bubble wakes (`SD-5`/`MD-6`/`ATT-16`), rendered stern tow cable (`TD-1` `LineRenderer`), and deck rocket plumes + water-entry splashes (`ATR-10`).
- **Helm Hotkeys & HUD**:
  - `HelmAction.DeployDecoy` (default **`N`**): instant soft-kill decoy eject (`SD-5` priority, `Shift+N` specifically pops `NM-2`, auto-fallback to available stock).
  - `HelmAction.CountermeasureMode` (default **`6` / `Alpha6`**): on `UT_Warden`, toggles automatic `ATT-16` hard-kill point defense (`自动拦截 / 手动`) and immediately engages any hostile torpedo within `2.5 km`!
  - Helm HUD displays an urgent torpedo-warning banner (`鱼雷来袭！方位 XXX° · X.X km · 按 N 释放诱饵`) whenever a hostile torpedo closes within `6 km`, plus compact countermeasure counts (`SD-5 / NM-2 / ATT-16`) with direct click-to-deploy support.

### 16.4 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.27`** / **`0.0.27.0`** (relax `V026RegressionChecks.cs` version gate to `>= 0.0.26`).
- Add **`src/Undertow.SelfTest/V027RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v027.ps1`** (chaining `run-v026.ps1` → `run-v027.ps1`) verifying all 16.1–16.3 contracts offline (`V0.0.16–V0.0.27` 100% pass).

---

## 17. Core 0.0.28 — Fathom Hull Cleanup, Animated Stern/324/Angled Decoy Launchers, Native Map Icons & WASD Camera Exit, Submerged Underwater Blast VFX

Playtesting `Core 0.0.27` surfaced seven targeted visual, launcher, map-icon, camera, and explosion-VFX polish items:

### 17.1 Hide Leftover Donor Side Armor Plates on `UT_Fathom` (`Content/SurfaceHullSkin.cs`)
- On `UT_Fathom` (`Frigate1` donor), hide every original donor `MeshRenderer` that is NOT part of the kept mounted turrets (`mounts[]` subtrees: main gun + port/starboard CIWS) and NOT the animated `frigate1_hangarDoor`, eliminating the two beige stock `Frigate1` side armor/bulwark plates protruding from both flanks.

### 17.2 Stern `TD-1` Transom Tow Origin, Animated `tow_doors` & `324` Bay Shutters, and Redesigned Angled Side-Firing `NM-2` / `MD-6` Launchers (`Content/SurfaceFittings.cs`, `Stores/SurfaceStoreCue.cs`, `Content/SurfaceEscort.cs`, `Stores/CountermeasureEntity.cs`)
- **`TD-1` Transom Origin & Cable Lead-Out**: Anchor `TD-1` strictly at the stern transom hatch (`ut_fathom_LOD0_fit_tow_doors` / `ut_dynamos_LOD0_fit_tow_doors` `minZ` transom face, falling back to `Anchor_Stern`, never mid-hull `maxRadius * 0.85`), and route the first `2.5 m` of tow cable straight aft (`-ship.forward`) out the stern transom hatch so the cable never clips sideways through the port hull.
- **Animated Surface Fittings (`Content/SurfaceFittings.cs`)**:
  - **Stern `tow_doors` Hatch**: Hinged transom door swings open (`85°`) when `TD-1` deploys and stays open until `TD-1` finishes/retires.
  - **Side `324` Bay Shutters (`ATT-16` / `LT-324`)**: Animated sliding/hinged bay shutter + dark recessed triple-324-tube interior on both port/starboard `fit_slot324` bays of `UT_Fathom` and `UT_DynamoS`; pulses open cleanly whenever `ATT-16` or `LT-324` launches (and pulses `boat.Fittings` on `UT_Warden`).
  - **Redesigned Angled Side-Firing `NM-2` & `MD-6` Launcher Pods**: Hide the vertical upward-facing static `fit_lockers` boxes on `UT_Fathom` and `UT_DynamoS` and mount faceted armored **outboard-angled (`35°` / `28°` elevation aimed `±X`) side-firing launcher pods** (`NM-2` 4-tube angled mortar bank + `MD-6` twin angled canister dispenser) with hinged outboard blast covers that flip open + emit a propellant smoke puff on lateral launch.

### 17.3 Native Map Small Arrow Icons, Red Targeting Vectors & WASD-Detachable Follow Camera (`Content/TorpedoUnitFactory.cs`, `Stores/TorpedoEntity.cs`, `Stores/CountermeasureEntity.cs`, `Display/OrdnanceFollowCamera.cs`)
- Register all 6 countermeasures (`NM-2`, `SD-5`, `TD-1`, `MD-6`, `ATT-16`, `ATR-10`) in `TorpedoUnitFactory.All` (`UT_CM_NM2` .. `UT_CM_ATR10`) and spawn a native `Missile` body (`TorpedoEntity`) for each live `CountermeasureEntity` (calling `body.Aim(aimGlobal, aimVel, targetUnit)`), automatically delivering:
  - Nuclear Option's native small arrow map icon + `SPD / ALT / HDG / ETA` hover telemetry + **red targeting/attack vector line** on the M-key map.
  - Native left-click third-person follow camera that exits immediately on `W/A/S/D`.
- Also update `OrdnanceFollowCamera.UpdateState` to exit smoothly into `cam.freeState` moving in the pressed `W/A/S/D` direction so no custom fallback camera can ever trap a player in spectate mode.

### 17.4 Multi-Layer Submerged Underwater Explosion VFX (`Content/OrdnanceEffects.cs`, `Stores/CountermeasureEntity.cs`)
- Upgrade `OrdnanceEffects.DetonateUnderwater(Vector3 localPos, Vector3 normal, bool hitHull)` so BOTH torpedo-vs-target impacts AND `ATT-16`/`ATR-10` mid-water torpedo interceptions spawn a dramatic **3D submerged underwater blast** right at `localPos` (flash sphere + transient `PointLight`, rapidly expanding hydro-shockwave bubble shell, billowing dark/white underwater gas cavity + upward-boiling silver bubble column) in addition to the depth-scaled sea-surface water geyser and `RefitMedia.PlayHit` audio.

### 17.5 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.28`** / **`0.0.28.0`** and add **`V028RegressionChecks.cs`** + **`run-v028.ps1`** verifying all 17.1–17.4 contracts offline (`V0.0.16–V0.0.28` 100% pass).

---

## 18. Core 0.0.29 — Autonomous Submarine AI & ASW Surface Ship / Aircraft Tactical AI (Priority #3)

With physical flooding (`0.0.26`), layered physicalized countermeasures (`0.0.27`), and surface-ship / native-icon / blast-VFX polish (`0.0.28`) complete, `Core 0.0.29` delivers Priority #3: autonomous tactical AI for unmanned submarines, ASW surface escorts, and AI-flown ASW aircraft — strictly sensor-honest (operating exclusively through real acoustic tracks, MAD marks, and real debited ordnance/buoy stock, with zero AI wallhacking).

### 18.1 Pure Tactical AI Decision Engine (`AI/TacticalAiLogic.cs`)
- **Submarine AI States (`SubAiState`)**: `FloodSurvival` > `EvadeTorpedo` > `SnorkelCharge` > `StalkEngage` > `TransitPatrol`.
  - **Thermal-Layer & Depth Discipline**: Cruises below the layer (`layerDepth + 20 m`, clamped `45 m .. min(EffectiveWorkingDepth * 0.72, SeabedLimit - 12 m)`) while patrolling/hiding; climbs above layer when stalking surface vessels; slows & holds steady depth (`CanFireTubeAtDepthMotion`) before firing tubes; automatically snorkels at periscope depth (`<= 8 kn`) when conventional battery drops below `32%` until `85%`, immediately aborting snorkel and diving if an enemy ship/aircraft closes within `12 km`.
  - **TMA-Gated Engagement**: Evaluates only the submarine's own `AcousticCarrier.Own` tracks requiring `TrackDesignator.CanFireTrack(track)` and matching weapon range; selects `WH-650` / `HT-533` / `ST-533(G)` / `RDT-22` / `AShM-300T` / `AGM-99` / `AShM-300` by target class & depth (max `2` live salvos per target, `35 s` salvo cooldown; never fires strategic nuclear payloads `Poseidon`/`SLB-36` autonomously).
  - **Torpedo Evasion**: On `Defense.ThreatCount > 0`, turns `90°` perpendicular (knuckle turn), shifts depth `±45 m` within safe limits, bursts to `AheadFlank`, and triggers `SD-5` / `NM-2` decoys.
  - **Flood Survival**: On `TotalFloodFraction >= 0.20` or active breach or `NetBuoyancyFraction < 0.25`, sets `PumpMode = Boost` (or `Auto` if battery `< 18%`), orders immediate climb to shallow/surface (`0 m`), and fires `EmergencyBlow` if `NetBuoyancyFraction < 0.08` or `TotalFloodFraction >= 0.34` while HPA air remains.
- **ASW Surface Ship AI (`AswSurfaceAiLogic`)**:
  - Reads faction shared `TrackPicture` for hostile submarine contacts (`ProbableSubmarine` / `PossibleSubmarine` with `CanFireTrack`); activates hull active sonar inside `14 km` (silencing after `60 s` without contact); launches real debited `RDT-22` (`UT_Fathom`, `2.0–16.0 km`) or `AShM-300T` (`UT_DynamoS`, `2.0–16.0 km`) standoff rocket torpedoes and `LT-324` (`0.4–6.5 km`) deck torpedoes (animating `SurfaceFittings` `324` bay shutters!).
- **ASW Aircraft AI (`AswAircraftAiLogic`)**:
  - Active ONLY on AI-flown aircraft (`!aircraft.Player && !aircraft.NetworkplayerRef.Valid()`), yielding immediately if a player occupies the cockpit.
  - **Sonobuoy Patterns**: Drops spaced passive buoys (`>= 3.2 km` spacing, `22 s` interval, `Height <= MaxDropHeight`, `waterDepth > 25 m`) near hostile submarine datums (`<= 18 km`) or along ocean patrol legs, switching to active pinging buoys inside `5 km` of a contact while respecting personal & faction buoy caps.
  - **Helicopter Dipping Sonar (`UT_Angler`, `UT_SH90`)**: Lowers dipping sonar automatically when hovering/slowing (`GroundKnots <= 0.80 * limit`, `Height <= 55 m`, `waterDepth > 25 m`) within `14 km` of a submarine datum, pings actively within `10 km`, and retracts cleanly BEFORE exceeding `85%` of cable-cut speed.
  - **Air-Drop ASW Prosecution**: Drops real mounted `LT-324G` (`1.0–8.5 km`), `LT-324` (`0.4–5.0 km`), or `DCB-200` (`<= 900 m`) against confirmed hostile submarine tracks (`ProbableSubmarine` + `CanFireTrack` or fresh MAD mark within `1.2 km`), with per-target `30 s` cooldown and max `2` live drops.

### 18.2 Live Server-Side AI Controllers (`AI/SubmarineTacticalAI.cs`, `AI/AswSurfaceAI.cs`, `AI/AswAircraftAI.cs`)
- `SubmarinePlatform` adds `AiHelm` (independent of human `ManualHelm` — switches off stock `ShipAI` while active and yields instantaneously the moment a player takes the helm via `SetManualHelm(true)`!).
- `TorpedoRun` adds clean host-side `TryLaunchForAI(...)`, `BeginSurfaceLaunch(...)`, and `BeginAirLaunch(...)` entry points reusing the exact real tube racks, `BoatStores` / `SurfaceEscort` / `AirStoreFittings` stock debits, native `Missile` bodies, and launcher animations.
- `SubmarineTacticalAI` attaches in `SubmarinePlatform.Awake()`, `AswSurfaceAI` in `SurfaceEscort.OnEnable()`, and `AswAircraftAI` on AI `AirKit` registration in `AcousticDriver.Air.cs`.

### 18.3 Version Bump & Regression Verification (`UndertowPlugin.cs`, `src/Undertow.SelfTest/`)
- Bump `UndertowPlugin.cs` to **`0.0.29`** / **`0.0.29.0`** (relax `V028RegressionChecks.cs` version gate to `>= 0.0.28`).
- Add **`src/Undertow.SelfTest/V029RegressionChecks.cs`** and **`src/Undertow.SelfTest/run-v029.ps1`** (chaining `run-v028.ps1` → `run-v029.ps1`) verifying all 18.1–18.2 contracts offline (`V0.0.16–V0.0.29` 100% pass).

---

## 19. Core 0.0.30 — Comprehensive Playtest Audit Fix Suite (Models, Hangars, Radar Stealth, `C` Unlock, Sonar Audio, Loadout Buoys, Weapon-Wheel `LT-324`, Wire-Guided Steering & Autonomous Search ASW AI)

### 19.1 Pass 1 — Visual Models, Hangar Interiors, Angler Tail Lights, `MD-6` AUV Redesign, Separated Booster Slicing & Articulated `ATR-10` Turrets
- **Fathom & Dynamo-S Bleed-Through & Wreck Consistency (`SurfaceHullSkin.cs`, `SurfaceHullSections.cs`, `SurfaceFittings.cs`)**:
  - Hide ALL non-turret, non-`hangarDoor` stock donor `MeshRenderer` AND `SkinnedMeshRenderer` on BOTH `UT_Fathom` (`Frigate1`) and `UT_DynamoS` (`Destroyer1`), eliminating midships/foredeck stock mesh bleed-through (re-checked cleanly for late-spawned donor renderers).
  - Hide legacy static `*_fit_lockers`, `*_fit_slot324`, `*_fit_atr10` across ALL `Section_*` damage prefabs and parent articulated `SurfaceFittings` pods/doors/turrets directly to their owning live `ShipPart`s so damaged/sinking wrecks keep the new fittings and never revert to old vertical boxes.
- **Hangar Interiors (`SurfaceHullSkin.cs`, `SurfaceFittings.cs`)**:
  - Carve/clear hull bulkhead triangles intruding into `Frigate1`/`Destroyer1` `LandingPad` hangar space and install a double-sided enclosed steel hangar interior (deck, bulkheads, overhead ceiling, warm bay lighting) so aircraft selection previews cleanly inside the bay with zero wall clipping or roof see-through.
- **Angler Floating Tail Lights (`Content/AircraftUnits.cs`)**:
  - Disable/strip leftover donor `UtilityHelo1` floating tail navigation lights/flares (`Light`, `LensFlare`, `SpriteRenderer`, emissive nav-light children) outside Angler's Fenestron tailboom.
- **`MD-6` Hydrodynamic AUV Redesign (`art/stores/`, `build.ps1`, `StrategicRuntimeMeshBuilder.cs`)**:
  - Redesign `st_md6` in `gen_stores_r3.js` into a streamlined cylindrical AUV decoy with acoustic transducer nose dome, cruciform tail fins, and an open-shroud rotating bronze propeller; rebuild via Node + Blender 5.2 QA (`all_ok: true`), embed `st_md6.json` / `st_md6_albedo.png` / `st_md6_mask.png`, rebuild at runtime via `StrategicRuntimeMeshBuilder`, and spin its rotor underwater.
- **Booster-Only Separation for `RDT-22` & `AShM-300T` (`Content/OrdnanceEffects.cs`, `build.ps1`)**:
  - Slice off the forward torpedo section ahead of the interstage joint and cap the front bulkhead when spawning the falling separated booster (`SpawnSeparatedBooster`), so falling boosters never retain an attached torpedo.
- **Articulated `ATR-10` Turrets & Anti-Shallow-Submarine Role (`SurfaceFittings.cs`, `CountermeasureEntity.cs`, `AswSurfaceAI.cs`)**:
  - Replace static `fit_atr10` blocks on `UT_DynamoS` with twin articulated yaw-slewing + pitch-elevating 12-tube rocket turrets that train onto target bearing/elevation before firing; allow `ATR-10` salvos to also engage shallow hostile submarines (`Depth <= 60 m`, `350–2,500 m`) with real depth-charge hull damage & flooding.

### 19.2 Pass 2 — Submerged Radar Stealth, `C` Unlock Fix, Full Active Sonar Audio, Upfront Loadout Sonobuoys & Native Weapon-Wheel Airborne `LT-324`
- **Submerged Radar Stealth (`Platform/StockTargeting.cs`)**:
  - Gate `TargetDetector.DetectTarget` (and `Radar.RadarCheck` / `FactionHQ` tracking cleanup on submerge) using `Hidden(target)` so submerged submarines (`!StockTargetable` with no exposed mast) are strictly invisible to ALL stock radars and optical sensors, purging stale enemy HQ radar locks upon submerging.
- **`C` Key Deselect Fix (`Platform/StockTargeting.cs`, `Display/AswStation.cs`, `Helm/`)**:
  - Ensure pressing `C` (stock `Deselect` / `ClearTarget`) ALWAYS cleanly releases any locked submarine target in aircraft and map views.
- **Complete Active Sonar Ping Audio (`Acoustics/AcousticDriver.cs`, `Content/RefitMedia.cs`, `Stores/TorpedoEntity.cs`, `Stores/TorpedoRun.cs`)**:
  - Emit audible active pings for `SensorKind.DippingSonar` (`UT_Angler` / `UT_SH90`, near-2D in own cockpit / 3D spatial otherwise), `SensorKind.HullSonar` & `SensorKind.Vds` (`UT_Fathom` / `UT_DynamoS`), and ALL active-homing `LT-324` / `LT-324G` / `HT-533` torpedo legs (`torpedo_ping.wav`).
- **Upfront Native Loadout Sonobuoys (`Display/BuoyServiceMenu.cs`, `Acoustics/BuoyIssue.cs`, `Content/AircraftUnits.cs`)**:
  - Remove the overlapping floating `OnGUI` `"浮标地勤"` banner; integrate upfront-priced sonobuoy packs directly into Nuclear Option's native aircraft loadout selection (paid at takeoff; zero mid-air per-drop billing).
- **Native Weapon-Wheel Airborne `LT-324` / `LT-324G` / `DCB-200` Launch (`Content/AirStoreFittings.cs`, `Display/AswStation.cs`, `Stores/TorpedoRun.cs`)**:
  - Wire native weapon-wheel selection + native Fire trigger (with sonar-chart track lock or map pin) to launch real physicalized `LT-324` / `LT-324G` / `DCB-200` weapons directly from the selected aircraft hardpoint/bay.

### 19.3 Pass 3 — Real-Time Wire-Guided Torpedo Steering & Wire-Break Physics + Autonomous Search/Radar-Fused ASW AI + `0.0.30` Release
- **Real-Time Wire-Guided Steering (`Stores/TorpedoWireGuide.cs`, `Stores/TorpedoRun.cs`, `Display/TacticalMapOverlay.cs`, `Helm/HelmSonar.cs`)**:
  - Select own live wire-guided torpedo (`HT-533`) on M-key map or sonar chart to live-steer its heading/waypoint (right-click) and depth (`Shallow/Mid/Deep/Auto` or `Shift+R/F`) in real time; realistic wire snap (`wire_warn.wav`) on high speed (`> 18 kn` / Flank), hard turns (`> 4.5°/s` or `> 75°`), rapid dive/climb (`> 2.2 m/s`, `CrashDive`, `EmergencyBlow`), or `> 20 km` payout — dropping to autonomous seeker-only homing!
- **Autonomous Search & Radar-Fused ASW AI + Range Parity (`AI/TacticalAiLogic.cs`, `AI/AswSurfaceAI.cs`, `AI/AswAircraftAI.cs`)**:
  - Fuse `FactionHQ.trackingDatabase` radar-spotted submarines into BOTH `AswSurfaceAI` and `AswAircraftAI`; match ship `RDT-22` (`16 km`) and `AShM-300T` (`18 km`) ranges with submarines; add proactive open-ocean sonobuoy search barriers, periodic active ship sonar search sweeps, and AI navigation/vectoring toward submarine datums for ships and helicopters/MPA.
- **Version Bump & Regression (`UndertowPlugin.cs`, `V030RegressionChecks.cs`, `run-v030.ps1`)**:
  - Bump to **`0.0.30`** / **`0.0.30.0`** and verify full `V0.0.16 → V0.0.30` offline regression chain (`EXIT=0`).

## 20. Core 0.0.31 — Surface Hull Audit Fix, Spacebar Air Torpedo Fix, Tsunami Scenery Demolition, Native M-Map Sonar Integration & Priority #4 Coastal Facilities (VLF + SOSUS)

### 20.1 Pass 1 — Surface Hull Regression Fix & Audit Gate + Airborne Spacebar Release + Tsunami Decorative Building Demolition
- **Surface Hull Fallback Fix & Mandatory Hierarchy Audit (`Content/SurfaceHullSkin.cs`, `Content/SurfaceShipFactory.cs`)**:
  - Root cause from `Player-prev.log` (`Could not identify stock exterior`): `SurfaceHullSkin.NotDonor` checked `IsOwnName(t.name)` BEFORE `if (t == transform) break;`, causing ship roots named `UT_Fathom(Clone)` / `UT_DynamoS(Clone)` (prefix `UT_`) to classify every donor mesh as Undertow's own and roll back to vanilla `Frigate1`/`Destroyer1`.
  - Fix loop termination order + extract pure `SurfaceHullSkin.IsOwnRelativePath(string[] ancestorNamesFromNodeToRoot)` + add mandatory hierarchy audit gate in `V031RegressionChecks` verifying `UT_Fathom(Clone)` and `UT_DynamoS(Clone)` root hierarchies never treat donor meshes as Undertow pieces.
- **Airborne `LT-324` / `LT-324G` / `DCB-200` Native Spacebar Release (`Content/AirStoreWeapon.cs`, `Content/AirStoreFittings.cs`)**:
  - Root cause from `WeaponManager.Fire()` IL: non-zero `fireInterval` routes Spacebar fire to `WeaponStation.LaunchMount(...)` (not `WeaponStation.Fire(...)`), which `StationLaunch_Prefix` was suppressing without calling `Release(...)`.
  - Patch `WeaponManager.Fire()` (`Priority.First` prefix), `WeaponStation.LaunchMount`, and `WeaponStation.Fire` so Spacebar always invokes `AirStoreWeapon.Release(...)`, syncs live ammo cleanly (`AccountAmmo()`), and fires cleanly at locked sonar tracks, map pins, or blind ahead over water.
- **Tsunami Demolition of Decorative Map Buildings & Scenery (`Content/TsunamiBuildingSweep.cs`, `Content/NuclearEffects.cs`)**:
  - Include `Scenery` units in `PoseidonTsunamiEffect.Sweep(...)` AND sweep all cached `MapBuildingSet` / `MapBuilding` instances (skyscrapers, airport terminals, residential blocks, coastal props) as the wave crest sweeps ashore, invoking `TakeShockwave` and `TakeDamage` with rate-limited coastal surf plumes so decorative buildings collapse with native destroyed prefabs.

### 20.2 Pass 2 — Native M-Key Map Sonar Integration & Performance Cleanup (`Display/TacticalMapSonarLayer.cs`, `Display/TacticalMapOverlay.cs`, `Display/TacPlot.cs`, `Helm/HelmSonar.cs`, `Display/AswStation.cs`)
- Disable the heavy floating `512×416` `RenderTexture` `SonarPage`/`AswPage` boxes and `TacPlot.DepthZones` bathymetry grid by default (`false`, still toggleable via config/hotkey for compatibility).
- Integrate full faction acoustic tracks, submarine/ship sonar detections, clean decluttered bearing/ellipse overlays, and direct click-to-lock targeting (for BOTH submarines and ASW aircraft `LT-324`/`LT-324G`/`DCB-200`) plus compact ASW/sonar controls directly inside the native M-Key Map (`DynamicMap`).

### 20.3 Pass 3 — Priority #4 Coastal Facilities (`VLF` + `SOSUS`) & Core `0.0.31` Release
- **VLF Communications Station (`UT_VlfStation`)**: One-way deep-water faction picture downlink to friendly submarines (`<= 40 m` keel depth, `<= 80 m` with towed array deployed, `180 km` healthy range, `15 s` healthy / `30 s` degraded broadcast cadence; degrades with building HP and goes offline when destroyed, requiring periscope Comms mast).
- **SOSUS Seabed Array Terminal (`UT_ArrayTerminal`)**: Deploys 3 passive offshore seabed hydrophone nodes (`SensorKind.SeabedArray`, `32 km` passive range, `0 dB` self-noise, `5.5 km` offshore × `±4 km` aperture) feeding hostile detections into faction `SidePictures` (and relaying via VLF) with M-Map cable/node visualization; degrades (`3 -> 2 -> 1 -> 0` active nodes) as the coastal terminal takes damage or is destroyed.
- Bump to **`0.0.31`** / **`0.0.31.0`** and verify full `V0.0.16 → V0.0.31` offline regression chain (`EXIT=0`).

## 21. Core 0.0.32 — Complete Surface Ship Hull/Hangar Reconstruction, 3D Sonar HUD Target Markers & Native CCIP Depth Charge Family

### 21.1 Pass 1 — Eradicate Residual Donor Ship Meshes & Rebuild Spacious, Lit Hangar Bays (`UT_Fathom` & `UT_DynamoS`)
- **Bulletproof Donor Suppression (`Content/SurfaceHullSkin.cs`)**:
  - Set BOTH `forceRenderingOff = true` AND `enabled = false` AND `ShadowCastingMode.Off` on all hidden donor renderers (including unnamed donor renderers), and enforce continuously every `0.75 s` throughout the ship's lifetime with detached-part sweeps.
- **Enlarged, Properly-Lit Recessed Hangar Bays & Clean Superstructure Envelope (`art/surface/models/tools/ship_geometry.js`, `Content/SurfaceHullCarve.cs`, `Content/SurfaceFittings.Hull.cs`)**:
  - Update `ut_fathom` (`10.2 m × 6.0 m × 17.0 m` clear bay; `3,002 / 1,380 / 1,061` tris) and `ut_dynamos` (`13.2 m × 6.8 m × 18.0 m` clear bay; `2,722 / 1,230 / 720` tris) in `ship_geometry.js` (verified via Blender 5.2 QA, 0 obstructing triangles inside either bay), ensuring spacious clearance for `SH-52 Angler`, `SH-90 Ibis`, and `SAH-46 Chicane` with deck pods seated firmly on solid deckhouse plating.
  - Replace non-readable `.nobp` hull meshes and updated surface atlases unconditionally at runtime from embedded `Undertow.SurfaceMesh.ut_fathom/ut_dynamos.json` and `Undertow.SurfaceArt.ut_fathom/ut_dynamos_albedo/_mask.png`.
  - Keep dual warm hangar floodlights (`range = 28 m`, `intensity = 2.6`) lit whenever the camera is inside or viewing the flight deck/hangar (`<= 36 m` or in `AircraftSelectionMenu`), and rename cloned `Airbase` display names (`Fathom Class ASW Frigate` / `Dynamo-S Class ASW Destroyer`).

### 21.2 Pass 2 — 3D In-World Sonar HUD Target Markers, Direct Lock (`T`) & Native `HUDBombingState` CCIP/CCRP Bomb Sight
- **3D Sonar HUD Markers & Direct Target Lock (`Display/SonarHudMarkers.cs`, `Platform/StockTargeting.cs`, `Display/AswStation.cs`)**:
  - When friendly sonar holds a range-estimated hostile submarine track (`SidePictures[side]`, `SemiMajor <= 4,500 m`, non-wedge), project a native hostile 3D HUD marker onto the sea surface at the **sonar-estimated position `(track.X, 0, track.Z)`** (100% sensor-honest, never leaking hidden truth or unidentified hull codes!), supporting direct **`T`-key native locking** (and `C`-key unlock) synchronized with `AswStation`, across ANY friendly player aircraft (with or without an `AirKit`), while keeping stock radars, SAMs, CIWS, and non-ASW AI strictly blind to submerged boats.
- **Native CCIP / CCRP Depth-Charge Sight (`Content/AirStoreWeapon.cs`, `Stores/OrdnanceMotion.cs`)**:
  - Set `WeaponInfo.bomb = true`, real `massPerRound`, and `weaponPrefab` pointing to registered native `Missile` depth-charge prefabs so Nuclear Option's native `HUDBombingState` renders live **CCIP sea-surface impact pippers + fall lines** AND **CCRP release countdown + alignment bars** against locked sonar submarines! Snap `HUDBombingState.ccipImpactPoint` to `OrdnanceMotion.PredictBallisticWaterImpact` (eliminating stock coarse-step high-altitude bias for `0.00 m` splash-to-pipper alignment at 50 m–4,000 m), releasing directly from the store's pylon (`storeLocal`) with zero visual pop.

### 21.3 Pass 3 — Multi-Yield Depth Charge Family (`DCB-200` / `DCB-500` / `DCB-1500` / `DCB-C6`), Hydrostatic 3D Shockwaves & Broad Aircraft Loadout Expansion
- **Three New Blender-Validated Depth Charges + Upgraded Hydrostatic 3D Shock (`art/stores/models/`, `Stores/DepthChargeShock.cs`, `Content/AswLoadoutExpander.cs`)**:
  - **`DCB-200`** (`200 kg`, `24 HP`, `55 m` lethal / `100 m` flood, `180 m` max depth, `12 m/s` sink, `1.0×` VFX): helicopters, light attackers, MPA.
  - **`DCB-500`** (`500 kg`, NEW Blender-QA'd 3D model `st_dcb500` `940/404` tris, `48 HP`, `95 m` lethal / `165 m` flood, `260 m` max depth, `15 m/s` sink, `1.5×` VFX): attackers, multirole fighters, MPA, bombers.
  - **`DCB-1500`** (`1,500 kg`, NEW Blender-QA'd 3D model `st_dcb1500` `1,320/530` tris, `95 HP`, `165 m` lethal / `265 m` flood, `380 m` max depth, `18 m/s` sink, `2.4×` VFX): heavy bombers (`SFB-81`), heavy MPA (`UT_Skua`, `UT_Gorgon`, `EW-25`), heavy strike pylons.
  - **`DCB-C6`** (`520 kg`, NEW Blender-QA'd 3D model `st_dcbc6` `700/370` tris, 6-submunition cluster depth-charge dispenser fanning into a `130 m × 55 m` carpet at staggered `35 / 75 / 120 m` fuse depths): fighters, attackers, MPA & bombers.
  - True 3D spherical hydrostatic shockwave (`DepthChargeShock.EvaluateWave`), proximity fuzing, pressure-hull shock breaches (`SubmarineFlooding.InflictBreach`), scaled underwater plumes (`OrdnanceEffects.DepthChargeEffect`), and dynamic runtime `WeaponMount` expansion (`13` standard mounts with real 3D visible racks) across all eligible stock & mod helicopters, attackers, fighters, MPA, and heavy bombers via `Encyclopedia.AfterLoad` (filtered out of non-ASW stock AI random loadouts).
- Bump to **`0.0.32`** / **`0.0.32.0`** and verify full `V0.0.16 → V0.0.32` offline regression chain (`936` V032 checks + `100` IL audits, `EXIT=0`).

---

## 22. Core 0.0.33 — Surface Hull/Hangar/Door Reconstruction, Zero-Impulse Air Release, Smooth Hydrodynamic Entry, Minimap Sonar, Skua/Angler Buoy & Rotary Animations & Priority #5 (Harbor Strategic Reload, Disconnect AI Recovery & Multiplayer Audit)

> **Dual-Agent Orchestration**:
> - **Codex (`gpt-6.2-astra` — highest ChatGPT-supported Astra slug)**: ALL C# gameplay logic, physics, UI/minimap, networking, regression checks (`src/Undertow.Core/`, `src/Undertow.SelfTest/`, `build.ps1`), AND mandatory multi-round adversarial read-only code review gate (`-Mode review` -> **VERDICT: PASS, 0 `[BLOCKER]`s**).
> - **Claude Code (`opus`)**: ALL 3D ship geometry/atlases (`art/surface/models/` + Blender 5.2 QA), continuous solid-curtain flush hangar door visuals (`Content/SurfaceHangarDoor.cs`), and aircraft buoy-chute / `UT_Skua` 3-drum rotary launcher 3D visuals & animations (`Content/BuoyLauncherRig.cs` — strictly disjoint write scope from Codex!).
> - **Antigravity (Director)**: Maintains `docs/SPEC.md`, integrates passes, inspects Blender 5.2 visual renders, runs independent build + full `V0.0.16 -> V0.0.33` regression chain + Codex review gate.
> - **Compiler & Platform Constraints**: Strict C# 5 (`csc.exe /langversion:5`, zero C# 6+ syntax), Windows PowerShell 5.1, no Unity batchmode (`$ExpectedPackVersion = '0.10.12'`), no balance simulation scripts, `TacticalMapOverlay` NEVER references `HelmStation`.

### 22.1 Track A (Claude Code Opus 5.5 — 3D Art & Animations)
1. **Redesigned `UT_Dynamo-S` & `UT_Fathom` Superstructures & Lengthened Hangars (`art/surface/models/tools/ship_geometry.js`, `build_ships.js`, `blender_qa.py`)**:
   - **`UT_Dynamo-S`**:
     - Lengthen clear hangar bay forward from `18.0 m` to **`23.0 m`** (`13.2 × 6.8 × 23.0 m`, `NATIVE.ut_dynamos.bay = [6.6, 6.8, 23.0]`) so `SAH-46`, `SH-90`, and `SH-52` fit completely inside with generous nose clearance ahead of `Hangar.spawnTransform`.
     - Raise and compact the R3 bridge crown & tail ramp forward (`C`, `D`, `yc`, `vls`) so the bridge tail ramp (`D`) terminates strictly forward of the `AShM-300T` VLS coaming front edge (`vls - 7.1 m`) with **zero overlap on any VLS cell**, while keeping the hangar bay strictly aft of the VLS well and cleanly enclosing the upper superstructure envelope!
   - **`UT_Fathom`**:
     - Lengthen clear hangar bay forward from `17.0 m` to **`22.5 m`** (`10.2 × 6.0 × 22.5 m`, `NATIVE.ut_fathom.bay = [5.1, 6.0, 22.5]`) so `SAH-46` and `SH-52` fit completely inside with nose clearance.
     - Redesign/unify the midships-to-hangar superstructure envelope smoothly across the lengthened hull top so there are no gaps, all fittings (`slot324`, `MD-6`, `NM-2`, `CIWS_02`, flight control) sit cleanly on solid plating, and the whole exterior has sleek cohesive naval lines.
   - Rebuild both ships via `node art/surface/models/tools/run_all.js`, verify Blender 5.2 QA (`all_ok: true`, 0 degenerate faces, 0 inside-out islands, 0 obstructing triangles inside either enlarged bay, VLS strictly clear of bridge ramp), and save multi-angle preview renders.
2. **Flush Animated Sectional Hangar Door (`Content/SurfaceHangarDoor.cs` + `Content/SurfaceFittings.Hull.cs`)**:
   - Replace the donor's narrower/tilted `hangarDoor` mesh on BOTH `UT_Fathom` and `UT_Dynamo-S` with a custom flush overhead sectional rolling door (`UT_HangarDoor`) sized identically to our portal opening (`width = 2 * half`, `height = height`, flush at `z = 0.08 m` inside the portal jambs with ribbed naval steel slats and bottom hazard stripe).
   - Smoothly tracks the native `Hangar` / `HangarDoor` open fraction (`0..1`), rolling vertically up into the overhead header lintel when opening and sealing 100% flush with the portal frame when closed.
3. **`UT_Skua` 3-Drum Rotary Sonobuoy Launcher & `UT_Angler` Side-Chute Launch Animations (`Content/BuoyLauncherRig.cs`)**:
   - **`UT_Skua` (`Skua MR-7`)**:
     - Builds 3 recessed belly rotary launcher drums (`UT_RotaryDrum_0..2`, 10-cell circular carousel drums showing loaded buoy caps) + articulated belly shutter flaps (`UT_RotaryShutter_0..2`) aligned to `art/skua/design.json`'s `BuoyPort` belly coordinates (`s = 14.56 / 15.30 / 16.04`).
     - Supports both **single-drum cycling** (alternating across drums `0 -> 1 -> 2`) and **3-drum rapid rotary burst/salvo**; on each launch: shutter smoothly swings open (`0.22 s`), active drum indexes **`36°`** smoothly (`0.28 s`), fires a compressed-air puff (`OrdnanceEffects.MuzzlePuff`) + soft pneumatic sound, and hands the exact nozzle world position + downward ejection impulse (`-5.0 m/s` local `-Y`) to `SonobuoyVisual` before closing smoothly after `1.8 s` idle.
   - **`UT_Angler` (`SH-52 Angler`)**:
     - Builds an articulated port-side lower-fuselage buoy dispenser hatch/chute (`UT_AnglerBuoyChute`) aligned to `Int_BuoyTubes` with visible launch tubes; swings open (`0.18 s`), emits a downward/outboard pneumatic puff, ejects the buoy visibly clear of the port fuselage (`-4.5 m/s` down + `-1.2 m/s` port), and closes cleanly after `1.4 s` idle.
   - Pure offline-testable kinematics helpers (`RotaryDrumIndexAngle`, `ShutterOpenFraction`, `EjectionSlideOffset`) on `BuoyLauncherRig`.

### 22.2 Track B (Codex `gpt-6.2-astra` — Core Bugfixes, Physics, Minimap & Priority #5)
1. **Root Donor Mesh Suppression & Disconnect RPC Guard (`Content/SurfaceHullSkin.cs`, `Content/SurfaceHullCarve.cs`, `Platform/StockTargeting.cs`)**:
   - Fix `SurfaceHullSkin` so the ship root GameObject's own `MeshRenderer` (`renderer.transform == transform`, i.e., `UT_DynamoS [destroyer1_hull]` and `UT_Fathom [frigate1_hull]`) is **ALWAYS suppressed** (never exempted by `objectName.StartsWith("UT_")`), and suppress donor `hangarDoor` renderers so the new flush `UT_HangarDoor` takes over cleanly.
   - Update `SurfaceHullSkin.HangarBayDimensions` to match Track A (`UT_Fathom`: `5.1 × 6.0 × 22.5 m`, `UT_DynamoS`: `6.6 × 6.8 × 23.0 m`).
   - Guard `StockTargeting.PruneSelected` (`pilot.SetPrimaryTarget(null)`) when client/network is shutting down so it never throws `Server RPC can only be called when client is active`.
2. **Zero-Impulse Airborne Store Release (`Content/TorpedoUnitFactory.cs`, `Stores/TorpedoEntity.cs`, `Stores/TorpedoRun.cs`)**:
   - Set `CapsuleCollider.enabled = false` on prefabs built by `TorpedoUnitFactory.Build` so `Spawner.SpawnMissile` never spawns a live solid collider inside a wing/pylon/bay.
   - Collect ALL colliders across BOTH `launcher.GetComponentsInChildren<Collider>(true)` AND every detached `UnitPart` in `launcher.partLookup` AND spawned mounts under `Aircraft.weaponManager`, applying `Physics.IgnoreCollision` to all of them BEFORE enabling anything.
   - For airborne drops (`sender is Aircraft`): keep `rb.detectCollisions = false` and `body.enabled = false` during the initial `AirClearColliderSeconds = 0.75 s` clearance window (and until outside hull), and NEVER re-enable collisions against the launching `Aircraft`!
3. **Smooth Hydrodynamic Depth-Charge Water Entry (`Stores/OrdnanceMotion.cs`)**:
   - In `Stage.Sink`, decelerate velocity smoothly along the underwater path (`hydroDrag` blending horizontal momentum smoothly over `~1.8–2.5 s` and vertical speed smoothly toward `-Profile.SinkSpeed` without snapping), aligning nose pitch smoothly along the actual underwater velocity vector (`<= 38 deg/s`) from oblique entry angle down to `-90°` vertical sink.
4. **Bottom-Left Minimap Tactical & Sonar Display (`Display/TacticalMapOverlay.cs`, `Display/TacticalMapSonarLayer.cs`)**:
   - Render sonar tracks, uncertainty ellipses, bearing rays, torpedoes, missiles, sonobuoys, countermeasures, VLF/SOSUS, and guidance wires on **BOTH** the maximized M-Key map AND the minimized bottom-left HUD minimap (`!DynamicMap.mapMaximized && mapImage.activeInHierarchy && mapBackground.enabled`), resolving the active parent `Canvas`, clipping strictly inside the minimap rect, keeping labels compact, hiding the large M-Map ASW bar, and never hijacking clicks when minimized.
5. **Wire `BuoyLauncherRig` & `Skua` Rotary Trigger (`Content/SonobuoyVisual.cs`, `Acoustics/AcousticDriver.Air.cs`, `Display/AswStation.cs`)**:
   - On buoy drop (`AcousticDriver.Air.cs`), notify `BuoyLauncherRig.NotifyDrop(aircraft, buoy, out nozzleWorld, out ejectVelocity)` and pass `(nozzleWorld, ejectVelocity)` into `SonobuoyVisual.DroppedFromChute(...)` so buoys visibly shoot straight out of `Skua`'s active rotary drum tube and `Angler`'s port chute!
   - Add a `Skua` rotary salvo option (3-buoy staggered line across all 3 rotary drums on `Alt+8` / M-Map button) alongside single-buoy rotary drum cycling!
6. **Priority #5 — Harbor Strategic Reload, Disconnect AI Takeover & Reconnect, and Multiplayer Audit**:
   - **5A — Harbor Strategic Reload (`Stores/HarborLoadout.cs`, `Stores/StrategicPayloadBay.cs`, `Helm/HarborStation.cs`, `Helm/HelmNetwork.cs`)**:
     - Price `"Poseidon"` (`$18.0m`) and `"SLB-36"` (`$22.0m`) in `HarborOrder.Price`, add `StrategicPayloadBay.CanReloadAtHarbor(...)` & `ReloadAtHarbor(int count)` (reloading missing `Maelstrom` Poseidon pods+reserves and `Warden` SLB-36 cells only while surfaced at a friendly berth `<= 3 kt`, respecting `MissionManager.AllowStrategic()` when `RequireStrategicEscalation` is enabled), add harbor UI controls, and wire server-authoritative Mirage `StrategicReloadRequest` / `StrategicReloadReply`.
   - **5B — Player Disconnect AI Takeover & Reconnect Recovery (`Stores/DisconnectRecovery.cs`, `Stores/FleetRegistry.cs`, `Stores/FleetDock.cs`, `Helm/HelmNetwork.cs`, `Helm/HelmStation.cs`, `AI/SubmarineTacticalAI.cs`)**:
     - Pure state machine `DisconnectRecovery` (`Manned` -> `AiEscortPatrol` -> `ReturnedToDock` / `Destroyed`).
     - When a player disconnects while manning their submarine, cleanly vacate the helm seat, assign `SubmarineTacticalAI` defensive patrol takeover (never firing strategic weapons!), and after configurable `DisconnectReturnToDockSeconds` (`300 s` default, when intact and > 8 km from hostiles) snapshot full stores/battery/AIP into `FleetRegistry` and safely return the hull to dock.
     - On reconnect within the same session: player can **directly take over their live AI-crewed submarine** (via Harbor Fleet Menu `Board` or M-Map quick-board) OR **re-deploy from dock** with preserved stores/battery/AIP at zero re-buy cost!
   - **5C — Multiplayer Synchronization, Remote Wire Control, Remote Rotary Salvo & Remote Airborne Release (`Helm/HelmNetwork.cs`, `Helm/FleetNetwork.cs`, `Helm/AirReleaseNetwork.cs`, `Helm/StrategicReloadNetwork.cs`, `Helm/HelmFireControlNetwork.cs`, `Content/AirStoreWeapon.cs`, `Display/WireGuideHud.cs`)**:
     - Add server-authoritative `AirReleaseRequest` / `AirReleaseReply` (all 6 airborne models `LT-324` / `LT-324G` / `DCB-200` / `DCB-500` / `DCB-1500` / `DCB-C6` with authenticated pilot identity), `BuoyDropRequest` / `BuoyDropReply` (single drop & `UT_Skua` server-staggered 3-buoy rotary salvo), and `SubmarineWireOrder` / `WireGuideState` (remote helm guidance wires on both M-Map & HUD minimap, depth-only flag preserving seeker locks, monotonic `WireRunId` supporting non-entity fallback runs).
     - Audit all Mirage message serializers/handlers (`HelmRequestV2/ReplyV2`, `StrategicReloadRequest/Reply`, `AirReleaseRequest/Reply`, `BuoyDropRequest/Reply`, `SubmarineWireOrder/WireGuideState`, `FleetRequest/Reply`, `ChartOrder/Page`, `WireAlarm`, `MastSignal`, `AirDatum`) for peer connection/authentication/scene readiness, faction/ownership authority, finite/clamped bounds, and symmetric handler registration/disposal.
7. **Version Bump (`0.0.33` / `0.0.33.0`) + `V033RegressionChecks.cs` & `run-v033.ps1` + Mandatory Codex Review Gate**:
   - Bump `UndertowPlugin.cs` to `0.0.33` / `0.0.33.0`, relax `V032RegressionChecks.cs` to `>= 0.0.32`, rebuild damaged/detached surface hull sections from the carved `0.0.33` embedded meshes across all 15 Fathom + 18 Dynamo-S sections at all 3 LODs (suppressing stale pack fracture caps), write comprehensive `V033RegressionChecks.cs` (`4,032` checks incl. `250` Mono.Cecil IL audits) + `run-v033.ps1` (full `V0.0.16 -> V0.0.33` 18-suite chain), and pass the multi-round Codex `-Mode review` gate (**VERDICT: PASS, 0 `[BLOCKER]`s**).

















---

## 23. Core 0.0.34 — Fathom Superstructure & Rotating Radar, Angler 5x5 Buoy Rack & Cockpit Overhaul, Skua Cockpit Overhaul, Submarine AI VLF/Land/Strategic Doctrine, and DCB-N15 Tactical Nuclear Depth Bomb

Core `0.0.34` (`0.0.34.0`) freezes content pack `Undertow_0.10.12.nobp` and embeds updated surface hull meshes/anchors, new `st_dcbn15` store art, and new Blender 5.2 QA'd runtime cockpit assemblies directly into `Undertow.Core.dll`.

### 23.1 Track A — 3D Art, Models, Cockpits & Animations (Claude Code Opus 5.5)

1. **`UT_Fathom` Redesigned Elevated Bridge, Smooth Hangar Transition & Mast Radar (`art/surface/models/tools/ship_geometry.js` + `run_all.js`)**:
   - Raise `UT_Fathom`'s forward `01` deckhouse & bridge (`y1` rising cleanly above the `22.5 m` hangar roof at `~15.8 m` -> bridge roof `~17.2–17.8 m`, smoothly stepped midships/funnel casing connecting the bridge house to the hangar block with zero abrupt cliff drop!).
   - Place `Anchor_MainGun`, `Anchor_CIWS_01` (forward elevated bridge pedestal), and `Anchor_CIWS_02` (flat raised aft hangar-roof pedestal, clear of roof plating with full firing clearance) cleanly on the redesigned superstructure geometry so zero turrets are ever buried.
   - Remove the static sea-search radar bar from `superstructure` and export a dedicated `Anchor_RadarSpin` at the top mast pedestal plate so `SurfaceFittings` mounts and continuously rotates the live sea-search radar array.
   - Rebuild `art/surface/models/build/ut_fathom.json`, `out/ut_fathom/ut_fathom_albedo.png`, `out/ut_fathom/ut_fathom_mask.png` via `node art/surface/models/tools/run_all.js`, passing Blender 5.2 QA (`all_ok: true`, zero degenerate/inside-out faces, zero bay obstructions) with fresh multi-angle preview renders.

2. **`st_dcbn15` (`DCB-N15`) 3D Store Model (`art/stores/models/tools/build_models.js` + `run_all.js`)**:
   - Author `st_dcbn15` (`DCB-N15`, 15 kt tactical nuclear depth bomb; length `~2.55 m`, radius `0.24 m`) in `art/stores/models/tools/build_models.js`: streamlined hydro-entry nose cone, reinforced dark-slate cylindrical pressure casing with twin structural clamp rings, dorsal suspension lugs, drag-retarder tail cone with cruciform fins + annular stabilizer shroud, and distinctive high-contrast amber-yellow + crimson warning stencil rings (`DCB-N15 / 15 KT`).
   - Run `node art/stores/models/tools/run_all.js` to generate `art/stores/models/build/st_dcbn15.json`, `out/st_dcbn15/st_dcbn15_albedo.png`, `out/st_dcbn15/st_dcbn15_mask.png`, `out/st_dcbn15/st_dcbn15_icon.png`, updated `manifest.json`, and Blender 5.2 QA (`all_ok: true`) + preview renders.

3. **`UT_Angler` & `UT_Skua` Cockpit Interior Overhaul (`art/cockpits/` + `src/Undertow.Core/Content/CockpitInteriorSkin.cs`)**:
   - Author dedicated Blender 5.2 QA'd runtime cockpit assemblies in `art/cockpits/`:
     - **`ut_angler_cockpit`** (styled after stock `UH-90`/`SH-90` glass helicopter cockpit): matte-charcoal sculpted wrap-around glareshield & glare coaming, 6 recessed beveled MFDs + lower dual attitude indicators + center gear/caution switch block, angled backlit MCDU keypad center console, twin slotted throttle quadrant, sculpted HOTAS cyclic grips with red/black hat switches (`Ctrl_Cyclic_L`, `Ctrl_Cyclic_R`), side collective levers (`Ctrl_Collective_L`, `Ctrl_Collective_R`), ribbed cockpit floor deck, olive-cushioned armored crew seats, yellow A-pillar grab handles, and rear cockpit bulkhead.
     - **`ut_skua_cockpit`** (styled after stock `EW-25`/`MP-25` wide twin-seat maritime jet cockpit): wide matte-charcoal sculpted jet glareshield, 4 large upper beveled MFDs + lower attitude & dual-engine MFDs + vertical side annunciator strips + central gear/caution panel, slotted dual-throttle pedestal (`Ctrl_Throttle_L`, `Ctrl_Throttle_R`), sculpted fighter-style center sticks (`Ctrl_Stick_L`, `Ctrl_Stick_R`), yellow-and-black striped ejection seat side guard rails, contoured side consoles with rotary knobs & red guarded switches, crew seats, and rear flight-deck bulkhead.
   - Export `art/cockpits/build/ut_angler_cockpit.json`, `art/cockpits/build/ut_skua_cockpit.json` (plus `out/<id>/<id>_albedo.png` & `_mask.png` and Blender 5.2 pilot-eye & 3/4 QA renders with `all_ok: true`).
   - JSON schema includes `lods[0].parts` (in Unity aircraft model space relative to aircraft design origin), optional `pivot` per movable `Ctrl_*` part, and `screens[]` (`name`, `kind`, `center`, `normal`, `up`, `w`, `h`).
   - New `src/Undertow.Core/Content/CockpitInteriorSkin.cs`: loads embedded `Undertow.CockpitMesh.<id>.json` + `Undertow.CockpitArt.<id>_albedo/mask.png`, replaces ONLY the 1st-person cockpit-view `UT_Interior` and old cockpit-view stick/collective/yoke/throttle renderers (leaving `Exterior/UT_Interior` intact!), realigns live `UT_Tac_*` displays cleanly into the new MFD bezels, builds live MFD screen quads bound to `CockpitDisplays.cs`, and animates sticks/collectives/throttles smoothly from `aircraft.GetInputs()`.

4. **`UT_Angler` Refined 5x5 Side Sonobuoy Rack & Individual-Cell Ejection (`src/Undertow.Core/Content/BuoyLauncherRig.cs`)**:
   - Completely remove the light-grey rectangular `UT_AnglerBuoyChute` slab that covered `UT_Angler`'s port 5×5 `Int_BuoyTubes` rack.
   - Align a sleek low-profile dark-charcoal stealth bezel frame + 25 recessed beveled launch-tube collars flush with `UT_Angler`'s port-side 5×5 matrix (`s = 4.6, y = -1.0364, z = 2.05` -> `(-1.0364, -0.81, +1.00)` relative to `origin [5.6, 0, 2.86]`, angled flush with hull normal).
   - Render 25 individual color-coded sonobuoy canister caps seated inside the tubes matching live remaining onboard stock via `SyncAnglerLoad(int passiveCount, int activeCount, int btCount)` (orange = Passive, cyan = Active, amber = BT; empty cells show dark hollow recessed bores; rearming visibly refills cells).
   - On each drop, identify the fired cell, clear its seated cap, and animate a physical pneumatic canister sliding cleanly outboard-downward out of that exact tube bore (`0.22 s` travel stroke + compressed-air puff + `RefitMedia.PlayDecoyEject`) before handing off to `SonobuoyVisual`.

### 23.2 Track B — Logic, Systems, AI, Physics & QA Integration (Codex `gpt-6.3-astra`)

1. **`UT_Fathom` Runtime Anchor Sync & Rotating Sea-Search Radar (`Content/SurfaceHullCarve.cs`, `Content/SurfaceHullSkin.cs`, `Content/SurfaceFittings.cs`, `Content/SurfaceFittings.Hull.cs`)**:
   - Add `SyncAnchorsFromExport` in `SurfaceHullCarve.cs` (called right after `RebuildHullFromExport` in `SurfaceHullSkin.Apply`) to read `"anchors"` from `Undertow.SurfaceMesh.<artId>.json` (mirroring FBX `x -> -x` into Unity model space) and update weapon/fitting anchors (`Anchor_MainGun`, `Anchor_CIWS_01..04`, `Anchor_RadarSpin`, creating `Anchor_RadarSpin` if absent in the frozen `.nobp` prefab!) so `CIWS_01` and `CIWS_02` always seat cleanly on the redesigned superstructure roof pedestals and are NEVER buried.
   - Build and smoothly rotate `UT_Fathom`'s top sea-search radar array (`UT_RadarSpinBar`, `20 RPM` / `120 deg/s` about local `+Y`) on `Anchor_RadarSpin` in `SurfaceFittings.cs`, with pure offline helper `ComputeRadarSpinDeg(float timeSec, float rpm)`.

2. **`C`-Key Deselect for Friendly Torpedoes (`Platform/StockTargeting.cs`, `Display/WireGuideHud.cs`)**:
   - Extend `StockTargeting.CancelAfter` (and pure `DeselectPlan`) so pressing stock Cancel/Deselect (`C`) releases any left-clicked friendly torpedo or unit selected on `DynamicMap.selectedIcons` AND clears `HelmStation.SelectedWireRun` / `HelmNetwork.SelectedRemoteWire`.

3. **Eradicate `UT_Angler` Retracted Nose Wheels Inside Cockpit (`Content/FlightGearMotion.cs`, `Content/AircraftMotion.cs`)**:
   - Track non-door landing-gear strut/wheel renderers under each `FlightGearMotion` `Assembly.Rig`. Once retracted past `StowedHideFraction` (`0.55f` for `Nose`, `0.78f` for `Main`), suppress those wheel/strut renderers (`forceRenderingOff = true`, preserving damage-system ownership of `enabled`) so stowed nose wheels NEVER clip up through `UT_Angler`'s cockpit floor/pedestal in flight; restore them smoothly as gear extends below the threshold unless the owning section is fragmented or detached. Pure offline predicate `ShouldHideStowedGear(bool isNose, float foldFraction)`.

4. **Submarine Tactical AI Doctrine Upgrade (`AI/TacticalAiLogic.cs`, `AI/SubmarineTacticalAI.cs`, `Stores/TorpedoRun.cs`)**:
   - Expand `SubAiState` with:
     - `HuntSearch`: actively steer toward enemy ship contacts (own picture, VLF/side picture, or expanding spiral/sector search when picture is cold) rather than passive loitering.
     - `VlfCommsSync`: when no nearby enemy ship is currently detected (especially after finishing local ship targets) and `VlfSyncIntervalSec` (`90 s`) has elapsed while a friendly VLF station is alive, ascend to periscope depth, raise `MastKind.Comms` for `VlfSyncHoldSec` (`12 s`) to receive updated battlefield intel (`VlfDownlink`), then dive back into `HuntSearch`.
     - `LandAttackVls`: when NO enemy ship target is in range and NO immediate threat is nearby (`!NearestEnemyClose && ThreatCount == 0`), and a high-value enemy shore facility (airbase/runway, radar/SAM site, VLF/SOSUS terminal, depot) lies within conventional VLS cruise missile range (`AShM-300` / `AGM-99`), climb to periscope launch depth and fire a disciplined salvo before diving back.
     - `StrategicStrike`: **STRICTLY FOR NATIVE AI `UT_Warden` AND `UT_Maelstrom` ONLY** (NEVER for player-owned `DisconnectRecovery.IsAiEscortPatrol` boats!) once stock Strategic Escalation Threshold is reached (`MissionManager.AllowStrategic()` & `StrategicPayloadBay.Unlocked`):
       * `UT_Warden` (SSBN): selects up to 3 high-value enemy strategic targets (airbases, radar complexes, naval concentrations/fleets) within `SLB-36` range, climbs to periscope depth, and launches `SLB-36` MIRV salvos via `StrategicWeaponRunner` / `TorpedoRun`.
       * `UT_Maelstrom` (SSGN): selects enemy naval task forces at sea OR enemy coastal key facilities within `PoseidonCoastMaxDistanceM` (`3.5 km`) of navigable deep water (`>= 30 m`), and launches `Poseidon` from deep submerged depth.
   - All target prioritization, state selection, VLF sync cadence, VLS land-attack eligibility, and strategic escalation/ownership gating live as pure deterministic functions in `TacticalAiLogic.cs` (offline-tested in `V034RegressionChecks.cs`).

5. **NEW Tactical Nuclear Depth Bomb `DCB-N15` (`15 kt`, Strategic Threshold Gated)**:
   - Register `"DCB-N15"` across `DepthChargeShock.cs`, `TrackStoreCard.cs`, `HarborLoadout.cs`, `StoreDrill.cs`, `TorpedoRun.DepthCharge.cs`, `TorpedoUnitFactory.cs`, `AirStoreWeapon.cs`, `AirStoreFittings.cs`, `AswLoadoutExpander.cs`, `AirReleaseNetwork.cs`, `StrategicRuntimeMeshBuilder.cs`, `TacticalMapSonarLayer.cs`, and `AircraftStorePrices.cs`.
   - Specs: `15 kt` yield, `850 kg` mass, `\$6.5M` unit cost, `WeaponInfo.nuclear = true`, `WeaponInfo.bomb = true`, gated by `MissionManager.AllowStrategic()` (cannot be released before strategic nuclear threshold is reached!), safe-escape fuse delay (`>= 8.0 s` post-entry; target burst depth `180 m` default, deep water `>= 42 m`: `min(180 m, 0.85 * seabedDepth)` inside `[35 m, 260 m]`, shallow coastal water `[12 m, 42 m)`: clamped `[10 m, seabedDepth - 2 m]`, ultra-shallow `< 12 m`: `seabedDepth - 2 m` for `seabed >= 4 m` or `0.5 * seabedDepth` for `< 4 m`, always strictly above actual sounded seabed), lethal crush radius **`1,100 m`**, heavy breach radius **`2,100 m`**.
   - On detonation: calls `NuclearEffects.DetonateNuclear(at, ownerID, 15f, false, serverDamage)` for authentic Nuclear Option underwater nuclear plume/flash/shockwave (no Poseidon tsunami) + applies deep hydrostatic shock damage across all submarines/vessels within `2,100 m` (guaranteed kill inside `1,100 m`).
   - Displays native-style red nuclear danger ring (`1.1 km` lethal radius) on M-Key map & HUD minimap while in flight/sinking.
   - Equipped on `UT_Skua` (`2×`), `UT_Gorgon` (`2×`), `SFB-81` (`4×`), and heavy strike fighters (`KR-67` / `FS-20`, `1–2×`), supporting stock CCIP/CCRP bombing reticle, stock weapon wheel & spacebar release, and server-authoritative multiplayer release via `AirReleaseNetwork`.

6. **Wave 2 Integration, Green-Phosphor MFD Styling & V0.0.34 Verification**:
   - Upgrade `CockpitDisplays.cs` palette to authentic Nuclear Option bright green-phosphor glass avionics (matching Images 5–8) and bind its live `RenderTexture`s into `CockpitInteriorSkin`.
   - Wire `BuoyLauncherRig.SyncAnglerLoad(...)` from `AcousticDriver.Air.cs` so `UT_Angler`'s 5×5 visible buoy caps track exact live ammo and refill on rearm.
   - Update `build.ps1` to embed `st_dcbn15` (mesh + albedo + mask + icon via manifest) and `ut_angler_cockpit` / `ut_skua_cockpit` (mesh + albedo + mask) with manifest count assertions.
   - Bump `UndertowPlugin.cs` to `0.0.34` / `0.0.34.0`, relax `V033RegressionChecks.cs` to `>= 0.0.33`, add `V034RegressionChecks.cs` + `tools/run-v034.ps1` (running full `V0.0.16 -> V0.0.34` 19-suite chain), and pass the mandatory **Codex `gpt-6.3-astra` Code + Art Review Gate (`-Mode review` with Blender 5.2 renders attached, `VERDICT: PASS`, 0 `[BLOCKER]`s)**.


---

## 24. Core `0.0.35` (`0.0.35.0`) — Loadout/Aircraft Cleanup, Submarine VLF Fog-of-War, Airbase Strategic AI, FX Fixes & Boss Submarine Concept Competition

### 24.1 Core `0.0.35` Runtime Fixes

**Multiplayer requires Core `0.0.35` on the host and every client.** Stock `Encyclopedia.AfterLoad()` adds `WeaponMount` definitions immediately before `Faction` in the shared `IndexLookup`. The four new 25-tube packs shift every serialized `Faction` index by **+4** relative to `0.0.34`. Mixed sessions are unsupported. Helm protocol 35 and the `uthelm35` and `utfleet35` capabilities gate Undertow services. They cannot validate stock faction indices during game connection.

1. **`UT_Angler` Donor Loadout Cleanup & Full 25-Tube Sonobuoy Packs (`Content/AirStoreFittings.cs`, `Acoustics/BuoyPacks.cs`, `Acoustics/AirSensors.cs`, `Content/BuoyPackMounts.cs`, `Content/AircraftUnits.cs`)**:
   - Hide/prune leftover donor utility-helicopter hardpoint sets on `UT_Angler` (`Rescue cabin`, `Cargo` / `货舱`, `Cargo (Fore)` / `货舱（前）`, `Cargo (Aft)` / `货舱（后）`, `Sling` / `Sling Hook` / `吊索挂钩`) from `AircraftSelectionMenu` weapon selectors AND sanitize `UT_Angler` loadouts on assign/save/spawn so those slots remain empty while preserving `hardpointSets` array indices for save/network compatibility.
   - Align `UT_Angler`'s sonobuoy capacity with its physical 5×5 port rack (`Buoys = 25`, matching `BuoyLauncherRig.AnglerCellCount = 25`), and expand `BuoyPacks` so `UT_Angler` offers full 25-tube sonobuoy packs (`SB-Mix ×25` [18P / 5A / 2T], `SB-P ×25` [23P / 2T], `SB-A ×25` [23A / 2T], `SB-Hunt ×25` [12P / 11A / 2T]) in addition to `SB-P ×8`, `SB-A ×8`, `SB-Mix ×16`. Ensure `UT_Angler`'s 5×5 visible rack caps sync to the player's actual equipped pack count (including `0` when no buoy pack is equipped, and all 25 caps when a 25-tube pack is equipped).

2. **`UT_Skua` Donor Laser/Vector-Engine Cleanup & Twin-Engine Exhaust Relocation (`Content/AirStoreFittings.cs`, `Content/AircraftUnits.cs`, `Content/AircraftMotion.cs`)**:
   - Remove donor `EW-25` laser / directed-energy turret and thrust-vectoring engine mounts from `UT_Skua`'s selectable loadout options & weapon selectors, sanitize loadouts on spawn/assign, and disable `Turbojet` thrust-vectoring (`thrustVectoringMaxAirspeed = 0f`, lock `vectorTransforms` straight aft along fuselage).
   - Relocate `UT_Skua`'s `JetNozzle` exhausts (`thrustTransform`, `heatHaze`, `glow`, `afterburners`) onto `UT_Skua`'s actual twin wing-mounted engine nacelles (`art/skua/design.json` `Nozzle`: `s = 11.0..11.2, x = ±3.5, z = 2.9` relative to Skua's design origin / `UT_Engine_L` & `UT_Engine_R` nozzles).

3. **Remove Legacy Debug Aircraft Store UI (`Display/AirStoreDisplay.cs`)**:
   - Remove the legacy `机载挂载 [F6+Alt]` button and `F6+Alt` / `F7+Alt` / `F8+Alt` practice-card overlay window (`投放练习标记 -1`, `靶卡`) from live gameplay so pilots use only the native weapon wheel, CCIP/CCRP sight, and M-Key map. Keep remote weapon-aim polling cleanly without rendering any debug button/panel.

4. **Submarine Player M-Key Map VLF Fog-of-War (`Display/SubmarineMapFog.cs`, `Display/TacticalMapSonarLayer.cs`, `Helm/HelmStation.cs`)**:
   - While a player is at the submarine helm (`HelmStation.AtHelm`), filter stock `DynamicMap.mapIcons` on both the maximized M-Key map and HUD minimap:
     - **Always visible**: own submarine, own launched weapons/countermeasures (`OrdnanceTracker` own-boat items), and own faction's static airbases / VLF / SOSUS facilities.
     - **Visible ONLY with live VLF comms or exposed comms/surface mast**: shared friendly units and HQ radar-detected enemy units appear ONLY while the boat is surfaced, has an exposed comms/radar/periscope mast, has an active VLF downlink (`VlfLinkState.Connected` / `Degraded`), or is within a bounded `45 s` post-sync snapshot window after receiving a VLF downlink.
     - **Deep radio silence**: when submerged deep with no active VLF link and no fresh sync window, hide all other stock `UnitMapIcon`s so the submarine captain relies strictly on their boat's own acoustic picture (`carrier.Own`), accompanied by a crisp map/HUD indicator (`深潜无线电静默 · 仅本艇声呐` vs `VLF 甚低频同步在线`).

5. **Block Submarine Player M-Key Map Left-Click Camera Jump (`Display/SubmarineMapFog.cs`, `Platform/StockTargeting.cs`, `Helm/HelmStation.cs`)**:
   - While `HelmStation.AtHelm` is true, intercept `UnitMapIcon.ClickIcon` and `CameraStateManager.SetFollowingUnit` so left-clicking any detected friendly or enemy unit icon on the M-Key map NEVER hijacks the camera away from the submarine to spectate that unit. Keep wire-guided friendly torpedo selection (`WireGuideHud`) and right-click weapon aiming intact; releasing the helm (`H`) restores normal spectator camera following.

6. **Submarine AI Strategic Nuclear Strikes on Enemy Airbases (`AI/SubmarineTacticalAI.cs`, `AI/TacticalAiLogic.cs`)**:
   - Extend `PickStrategicAims` (and `PickLandVlsTarget` for nearby static airbases) to evaluate hostile static land `Airbase` installations via `FactionRegistry.GetAllHQs()` -> `hq != myHq` -> `hq.GetAirbases()` (excluding `ab.disabled` and ship-attached `Airbase`s — static land airbases are fixed map geography visible to all factions from mission start, keeping `TargetUnit = null`!).
   - Assign hostile main airbases priority `100` (so `UT_Warden` `SLB-36` MIRV salvos prioritize enemy airbases alongside radar sites and fleets, and `UT_Maelstrom` `Poseidon` strikes coastal enemy airbases within `3.5 km` of navigable deep water as well as enemy fleets).

7. **Fix Depth Charge Underwater Explosion Surface FX & Oil Slicks Floating in Mid-Air (`Content/OrdnanceEffects.cs`, `Content/SubmarineFloodingVisual.cs`)**:
   - Parent `SubmarineFloodingVisual`'s `UT_SubFloodSurface` holder and `OrdnanceEffects`'s `UT_Fx_WaterPlume` / `UT_Fx_SubmergedBlast` to `Datum.origin` and use `ParticleSystemSimulationSpace.Custom` (`customSimulationSpace = Datum.origin`) so Unity floating-origin vertical shifts NEVER leave 22-second oil slicks, surface boils, or water plumes stranded in mid-air.
   - Pin all water-surface plumes/rings strictly to `Datum.LocalSeaY` (`y = 0` global), skip surface water plumes over dry land, and bound `SubmergedBlast` cavity/bubble/murk upward travel so underwater blast particles never rise above the sea surface into mid-air.

8. **Remove `UT_SH90` (`SH-90 Ibis`) & `UT_Gorgon` (`MP-25 Gorgon`); Share `UT_Angler` & `UT_Skua` Across Both `BDF` and `PALA` (`Content/AircraftUnits.cs`, `Content/SurfaceEscort.cs`, `Content/SurfaceShipFactory.cs`, `Acoustics/AirSensors.cs`, `AI/TacticalAiLogic.cs`)**:
   - Retire `UT_SH90` and `UT_Gorgon` from player selection, mission-editor / hangar / airbase rosters, `AircraftUnits.Known`, and AI spawns WITHOUT removing definitions from `Encyclopedia.aircraft` (preserving Mirage network indices against the frozen `Undertow_0.10.12.nobp` content pack!). Add both to every faction's `restrictedAircraft` and strip them from all `Hangar.availableAircraft` / `Airbase.availableAircraft` / `AircraftSelectionMenu` / `AircraftInventoryMenu` lists.
   - Share **both `UT_Angler` and `UT_Skua`** across **both `BDF` and `PALA`** airbases/hangars (adding them wherever donor `UH-90`/`EW-25` or retired `UT_SH90`/`UT_Gorgon` are offered), and switch `UT_DynamoS`'s shipboard hangar helicopter from `"UT_SH90"` to `"UT_Angler"`.

### 24.2 Boss-Class Playable Unique Submarine — 2×2 Head-to-Head Concept Proposals & 3-View Blueprints (Design Review Phase — No In-Game Boss Implementation Yet!)

Before writing any boss-submarine C# or production mesh code, BOTH **Claude Code Opus 5.5** and **Codex `gpt-6.3-astra`** each produce **both** aesthetic tracks (4 full concept designs + 4 Blender 5.2 procedural 3D 3-view + 3/4 isometric blueprint sheets) for direct side-by-side comparison by the user:

- **Track A — *Nuclear Option* Authentic Hard-Military Style** (faceted stealth-industrial near-future naval design matching `Hyperion`, `Dynamo`, `UT_Warden`, `UT_Maelstrom`):
  - **Opus 5.5 Proposal A (`UT_Dominion` / X-01 「统御」)**: `docs/boss_proposal_opus_nuclear_option.md` + `art/boss_concepts/opus_nuclear_option/build_boss_a.py` -> `art/boss_concepts/opus_nuclear_option/boss_a_3view.png`
  - **Codex `gpt-6.3-astra` Proposal A (`TYPHON 671` 「堤丰」)**: `docs/boss_proposal_codex_nuclear_option.md` + `art/boss_concepts/codex_nuclear_option/build_boss_codex_a.py` -> `art/boss_concepts/codex_nuclear_option/boss_codex_a_3view.png`

- **Track B — Pure Fictional Original High-Concept Style** (unconstrained submersible super-dreadnought / abyssal fortress with monumental boss presence):
  - **Opus 5.5 Proposal B**: `docs/boss_proposal_opus_fictional.md` + `art/boss_concepts/opus_fictional/build_boss_opus_b.py` -> `art/boss_concepts/opus_fictional/boss_opus_b_3view.png`
  - **Codex `gpt-6.3-astra` Proposal B (`NAOS` 「渊阙」)**: `docs/boss_proposal_codex_fictional.md` + `art/boss_concepts/codex_fictional/build_boss_b.py` -> `art/boss_concepts/codex_fictional/boss_b_3view.png`

- **Required Boss-Class Capabilities (All 4 Proposals)**: Playable unique raid-boss submarine for a special mission where an entire opposing faction coordinates to sink it; full layered AAW air-defense architecture (including nuclear-warhead long-range radar SAM VLS cells), strategic nuclear strike capability, heavy anti-ship & anti-submarine warfare suite, multi-axis CIWS point-defense domes, high visual dread/scale, plus clear multi-stage counterplay & destructible subsystem weak points.

- **Mandatory Codex `gpt-6.3-astra` Art & Engineering Critique**:
  - Codex `gpt-6.3-astra` reviews BOTH Core `0.0.35` code (`VERDICT: PASS`, 0 `[BLOCKER]`s) AND Opus 5.5's two Boss Submarine designs & 3-view blueprint sheets (`boss_a_3view.png` and `boss_opus_b_3view.png`), providing constructive architectural/gameplay feedback for the user alongside all four blueprints.

### 24.3 Joint Boss-Class Underwater Arsenal Ship — Three-Way Council & Ultra-Detailed 3-View Blueprints (Design Review Phase)

Following user review of the 2×2 showdown, the user approved the §1 CIWS exception for the unique boss submarine and commissioned a **joint ultra-detailed underwater arsenal ship** collaboratively designed by **Antigravity (Director) + Codex `gpt-6.3-astra` + Claude Code Opus 5.5**:
- **Visual Reference**: `art/boss_concepts/joint_arsenal/reference_battleship.jpg` (tumblehome reverse-raked knife-prow stealth hull, vivid crimson/oxide-red lower hull + crisp white boot-top waterline, low twin-peaked integrated saddle-back stealth citadel with recessed warm bridge visor, terraced superfiring angular stealth turret housings, aft flush helipad/mission deck).
- **Synthesis Goals**:
  1. Combine `UT_Dominion X-01`'s streamlined *Nuclear Option*-authentic hydrodynamic proportions with `TYPHON 671`'s heavy arsenal density — pushed to **ultra-detailed naval-architecture fidelity**.
  2. Eliminate boxy silhouettes and flat torpedo "doors": model genuine **recessed hydrodynamic circular/oval torpedo tube muzzles** inside beveled flow channels with acoustic fairings.
  3. Integrate high-density terraced flush VLS decks (Area AAW incl. escalation-gated nuclear SAMs, shoulder heavy anti-ship/land-attack cruise VLS, twin-row aft strategic nuclear silos), retractable stealth-cowled rotary CIWS turrets (echoing the reference battleship's superfiring stealth turrets), flank hard-kill anti-torpedo/decoy clusters, twin/triple shrouded pump-jets with visible stators & bronze rotors, and rich realistic naval scale details (multi-zone hull plating, ballast flood louvers, draft marks, recessed dive planes, escape trunks, aft UUV/helipad markings).
- **Deliverables (Design Review Phase — No In-Game Boss C# Yet)**:
  - Unified Joint Master Spec: `docs/boss_joint_arsenal_submarine.md`
  - Ultra-Detailed Blender 5.2 Procedural Script & Renders (`art/boss_concepts/joint_arsenal/build_joint_boss.py`):
    * `joint_boss_3view.png` (high-res 4-panel technical 3-view + 3/4 hero sheet with DWL waterline, 10 m grid, scale bars & full callouts)
    * `joint_boss_details.png` (4-panel ultra-close-up mechanical detail sheet: Bow Hydro-Torpedo Muzzles & Fore VLS, Twin-Peak Stealth Citadel & AESA, Midships Stealth CIWS & Strategic Silo Collars, Stern Helipad & Shrouded Pump-Jets)
    * `view_iso.png`, `view_iso_aft.png`, `meta.json`
  - Mandatory Codex `gpt-6.3-astra` visual + geometry QA sign-off.

---

## 25. Core `0.0.36` (`0.0.36.0`) — ATT-16 Rotor Spin, Submarine AI Dead-Ship Guard, ASW Ship VLS Hatches, Vanilla Missile/`Piledriver` Audio & FX Reuse, and Joint Ultra-Detailed 3D Overhaul (`Undertow_0.10.12.nobp`)

### 25.1 Core `0.0.36` Runtime Fixes (`src/Undertow.Core/`, `src/Undertow.SelfTest/`, `build.ps1`)

1. **`ATT-16` Tail Rotor Spin & Full Bladed-Store Rotor Audit (`build.ps1`, `Content/TorpedoRotorExtractor.cs`, `Content/OrdnanceEffects.cs`, `Stores/CountermeasureEntity.cs`)**:
   - Embed `art/stores/models/build/st_att16.json` as `Undertow.StoreMesh.st_att16.json` (and verify EVERY bladed weapon/countermeasure: `st_ht533`, `st_wh650`, `st_lt324`, `st_lt324g`, `st_att16`, `st_md6`, `st_sd5`, `st_poseidon`, `st_riptide`, `st_sailfish`) so `TorpedoRotorExtractor` extracts the shrouded 6-blade bronze rotor of `ATT-16` cleanly on LOD0 and `OrdnanceSpinner` spins it continuously while `ATT-16` runs underwater (`CountermeasureEntity` calls `spinner.SetSpeed(SpeedMps, Spec.SpeedMps)`).
   - Update `TorpedoRotorExtractor` thresholds cleanly (`MaxBladeTris` / shroud-inner blade heuristics) if needed so ultra-detailed curved/skewed multi-blade rotors (`>= 6` blades, sculpted roots/tips) are ALWAYS extracted cleanly and verified offline across every bladed store export in `V036RegressionChecks`.

2. **Submarine AI Dead / Destroyed / Sinking Ship Guard (`AI/SubmarineTacticalAI.cs`, `Acoustics/AcousticDriver.cs`, `Tracks/TrackPicture.cs`, `Stores/TorpedoRun.cs`)**:
   - **Root Cause**: When a surface ship is destroyed (`ship.disabled == true` or despawned/sinking), `AcousticDriver.Scan()` removes its `AcousticSource`, but its `Track` stayed alive in `TrackPicture` for `ForgetAfter = 1800 s` (30 minutes) with `SolutionPct >= 45%`, so `TrackDesignator.CanFireTrack(t)` stayed `true` and `SubmarineTacticalAI` kept firing salvo after salvo of torpedoes at already-destroyed/sunk ships!
   - **Required Fix**:
     * In `AcousticDriver.Scan()`, whenever a carrier `c` dies/disables (`c.Unit == null || c.Unit.disabled`), immediately notify/drop its tracks (`TruthSourceId == c.Source.Id`) from `SidePictures` and every submarine's `Own` picture (or expire them cleanly via `TrackPicture.DropTruthSource(int truthSourceId)`) — AND also verify `IsShipDeadOrDisabled(Ship)` checks `ship == null || ship.disabled || ship.Networkdisabled` (plus sinking/destroyed critical parts when `ship.disabled` triggers `onDisableUnit` immediately).
     * In `SubmarineTacticalAI`, NEVER engage or keep firing at a coasting ghost track (`t.Coasting` with stale updates exceeding an active-attack coast window, e.g. `> 20 s` without fresh sensor return) OR any track whose resolved backing unit is destroyed/disabled (`AcousticDriver.IsTrackUnitAlive(t)` returns false when its truth unit is dead/disabled/missing from active carriers!).
     * In `TorpedoRun.TryLaunchForAI(...)`, add a final server-side dead-target guard rejecting launches whose target track maps to a disabled/destroyed unit.

3. **`UT_Fathom` & `UT_DynamoS` Animated VLS Cell Hatches for ASW Rocket-Assisted Torpedoes (`Content/SurfaceFittings.cs`, `Content/SurfaceFittings.Hull.cs`, `Stores/SurfaceStoreCue.cs`, `Stores/TorpedoRun.cs`, `AI/AswSurfaceAI.cs`)**:
   - Add `BuildVlsHatches()` in `SurfaceFittings` covering `vls_rdt22` (`UT_Fathom` 8-cell forward ASW VLS) and `vls_ashm300t` (`UT_DynamoS` 8-cell aft/midships ASW VLS):
     * Hide or cleanly dress the static closed `*_fit_vls_rdt22` / `*_fit_vls_ashm300t` cell lids and mount real hinged multi-cell armored VLS blast hatches (individual cells per salvo sequence index `sequence % cellCount`, dark recessed vertical cell shafts, hinged armored blast lids opening `88°` over `0.22 s`, holding `1.6 s`, closing over `0.45 s`) rehomed to their owning live `ShipPart` (`frigate1_hull_FF` / `Hull_hangarRoof` or `Hull_CruiseMissileBattery3`) so damaged sections keep their animated VLS hatches!
     * Expose `SurfaceFittings.PulseVls(string model, int cellIndex, out Vector3 muzzleWorld)` and wire `TorpedoRun.BeginSurfaceLaunch` / `SurfaceStoreCue` / `AswSurfaceAI` to pulse the corresponding VLS cell hatch open and launch the `RDT-22` or `AShM-300T` directly out of that live open VLS cell with a vertical launch exhaust puff!

4. **Vanilla Missile & Vanilla `Piledriver` (`撼地者`) Propulsion Audio, Exhaust Flame & Trail VFX Reuse (`Content/OrdnanceEffects.cs`, `Content/StockMissileFx.cs`, `Content/RefitMedia.cs`, `Stores/TorpedoRun.cs`, `Stores/StrategicWeaponRunner.cs`, `build.ps1`)**:
   - Create a clean runtime **`StockMissileFx`** donor cache inspecting `Encyclopedia.i.missiles` (and `Resources.FindObjectsOfTypeAll<MissileDefinition>()`):
     * **Rocket-Assisted Torpedoes (`RDT-22`, `AShM-300T`, `ATR-10`)**: Clone the actual vanilla missile (`AShM-300` / `VLSBooster` / `Tusko-B` / `AGM-68` fallback) motor `AudioSource` clip & 3D rolloff, exhaust flame `ParticleSystem[]` + nozzle `Light[]`, and `TrailEmitter[]` smoke/contrail effects onto `MissileTrail`!
     * **`SLB-36` (SLBM)**: Resolve vanilla **`Piledriver`** (`Piledriver TBM` / `撼地者 TBM`, matching `"Piledriver"` / `"Piledriver TBM"` / `"BallisticMissile"` in `Encyclopedia.i.missiles`) and clone its actual heavy ballistic rocket propulsion `AudioSource` clip (`motors[0].audioSources` / `startupSource`), ballistic exhaust flame `ParticleSystem[]` + `Light[]`, and high-altitude contrail `TrailEmitter[]` onto `SLB-36`'s `MissileTrail` (tracking nozzle position across Stage 1 -> Stage 2 separation via `MoveNozzle(tailZ)`, and leaving its world-space contrail cleanly on detach)!
     * **Space Savings**: Retire the heavy bespoke **`slbm_boost.wav`** (`308,744` bytes!) from `build.ps1` / `Undertow.Refit.*` (plus retire bespoke `boost.png` / `missile_smoke.png` wherever replaced by vanilla missile/Piledriver particle systems, keeping lightweight procedural fallbacks only if vanilla prefabs are absent offline, and updating `V020`–`V035` manifest-count checks cleanly so `Undertow.Core.dll` genuinely shrinks while all offline suites remain `100% PASS`!).

---

### 25.2 Joint Ultra-Detailed 3D Overhaul — Rational Engineering & Game-Ready Quality Gate (`Undertow_0.10.12.nobp`)

All 8 major platforms and all 24 custom weapons/stores are upgraded to high-detail, physically rational naval/aerospace geometry (zero floating greebles, crisp beveled seams, realistic hardware, clean normals/UVs, `0` non-manifold/degenerate/inside-out faces, game-friendly LOD0/LOD1/LOD2 hierarchy):

1. **All 24 Custom Weapons, Missiles, Torpedoes, Decoys & Depth Charges (`Codex gpt-6.3-astra`)**:
   - `art/stores/models/` (**20 stores**: `st_lt324`, `st_lt324g`, `st_ht533`, `st_wh650`, `st_riptide`, `st_sailfish`, `st_rdt22`, `st_ashm300t`, `st_dcb200`, `st_att16`, `st_atr10`, `st_irms2u`, `st_sd5`, `st_nm2`, `st_td1`, `st_md6`, `st_dcb500`, `st_dcb1500`, `st_dcbc6`, `st_dcbn15`) and `art/stores/strategic/` (**4 stores**: `st_poseidon`, `st_slb36`, `st_slb36_marker`, `st_slb36_echo`).
   - Target **`~2,000–5,000` tris LOD0** (+ clean LOD1) per store: sculpted acoustic/optical nose domes & transducer faceplates, panel break rings, dorsal/ventral umbilical raceways, chamfered control fins & actuator roots, recessed lug/rail interfaces (ZERO aircraft lugs on sub-launched `Poseidon`/`WH-650`!), multi-blade skewed bronze rotors inside beveled shrouds (100% `TorpedoRotorExtractor` verified!), detailed rocket exhaust bells & interstage clamp bands (`BoosterMeshSlicer` & `Slb36StageRig` exact Z/part preservation!). Passes `blender_qa.py` (`all_ok: true`).

2. **Two ASW Surface Ships — `UT_Fathom` & `UT_DynamoS` (`Claude Code Opus 5.5` + `Codex gpt-6.3-astra` + `Antigravity`)**:
   - `art/surface/models/tools/ship_geometry.js` + `build_ships.js` -> target **`~16,000–28,000` tris LOD0** (`~7k–10k` LOD1, `~2.5k–3.5k` LOD2) while preserving 100% of `blender_qa.py` invariants (`native_alignment`, unobstructed hangar box, exact 3 weapon seat planes, `Anchor_*` empties, `_fit_*` groups, 4K albedo/mask atlas, `DamageSectionBuilder` compatibility).
   - Rational naval upgrades: recessed bridge windows with armored brows & exterior bridge wings, multi-tier mast yards + SATCOM radomes + IFF/ESM arrays + EO/IR directors, detailed 3D VLS cell coamings/plenums/hatches (`vls_rdt22` / `vls_ashm300t`), louvered engine intake/exhaust stacks, RHIB boat alcoves & davits, deck bollards/chocks/capstans/anchor pockets/hawsepipes, helipad perimeter safety nets/lighting/deck tie-downs, hull strakes/rub-rails/bilge keels/shaft struts/sculpted 5-blade bronze twin screws & rudders.

3. **Four Submarines — `UT_Maelstrom`, `UT_Scylla`, `UT_Warden`, `UT_Murmur` (`Claude Code Opus 5.5` + `Codex gpt-6.3-astra` + `Antigravity`)**:
   - `art/tools/faceted.js`, `build_faceted.py`, `paint.js`, `art/<class>/design.json` + `refit.json` -> target **`~16,000–30,000` tris LOD0** (+ clean LOD1/LOD2, preserving exact LOA/beam/draft, all `UT_*` moving pivots, `Warden_elytra`, `doors.json` / `art/refit/boats/manifest.js`, colliders, and `DamageSectionBuilder`).
   - Rational submarine upgrades: refined multi-station hydrodynamic hull transitions & sonar brow/chin fairings, deep-recessed hydrodynamic circular/oval torpedo tube muzzles & acoustic collars, 3D beveled VLS hatches & blast plenums + heavy strategic silo lock rings/hydraulic hinges (`Warden`), detailed sail cockpit recesses + bridge window frames + access hatches + multi-sensor mast stacks + conformal flank arrays, 3D ballast flood louvers + limber slots + sacrificial zinc anodes + escape trunk coamings + deck cleats/capstans + towed-array tube fairings, and sculpted high-segment shrouded NACA pump-jets (internal pre-swirl stators + skewed bronze rotor blades on `Maelstrom` & `Warden`) and sculpted 7-blade skewed bronze propellers (`Scylla` & `Murmur`).

4. **Two ASW Aircraft — `UT_Angler` & `UT_Skua` (`Claude Code Opus 5.5` + `Codex gpt-6.3-astra` + `Antigravity`)**:
   - `art/angler/design.json`, `art/skua/design.json`, `art/tools/aircraft.js`, `build_aircraft.py` -> target **`~16,000–26,000` tris LOD0** (+ clean LOD1/LOD2, preserving all donor frame snaps, `UT_DipHatch` / `AnglerDippingRig`, `BuoyLauncherRig`, `CabinDoorSlide`, `rig.json` landing gear animation tracks, `CockpitInteriorSkin`, Skua twin exhaust alignment, and weapon hardpoint clearances).
   - Rational aerospace upgrades:
     * **`UT_Angler`**: refined contoured nose & windshield framing + wiper arms + wire-strike cutters + pitot/AOA probes, sculpted side sponsons + stepped intakes + IR exhaust suppressors + dorsal gearbox cowling cooling louvers, articulated main rotor hub/swashplate/pitch links/blade cuffs + refined multi-blade ducted Fenestron tail fan + tail rotor guard, detailed EO/FLIR chin turret + dipping sonar ventral well fairing + external antenna farm + oleo landing gear struts/scissors/brake calipers.
     * **`UT_Skua`**: refined fuselage nose/radome & multi-pane cockpit frame + wipers/probes, high-resolution twin turbofan nacelles with sculpted inlet lip/spinner/20+ fan blades/stator vanes/exhaust cone & thrust reverser cascades, wing flap track fairings + actuator canoes + wingtip ESM/ECM pods + nav/strobe housings, dorsal SATCOM fairing + ventral search radome + detailed MAD stinger boom & root fairing + articulated twin-wheel nose & main landing gear oleos/retraction braces/bay doors.

5. **Runtime deployment with Core 0.0.36.0**

   The release keeps `Undertow_0.10.12.nobp`. An Editor rebake of 0.10.13 remains deferred. Run Blender 5.2 in factory background mode with `art/tools/export_runtime_refit.py` to read the 18 existing FBXs. Then run `build.ps1` and `tools/run-v036.ps1`. The isolated game scenario is `refit` with Blueprinter enabled.

### 25.3 Runtime model data and verification

`models/<Class>.utrefit` contains GZip-wrapped UTRF v1. The reader also accepts unwrapped data. Integers are little-endian, table counts and UTF-8 byte lengths are signed 32-bit, and swatches are sRGB. Boats use the gamma equivalent of the linear metadata. Aircraft use the builder's 2.3 daylight divisor on nonmetallic exterior paint. Each entry stores its FBX pivot, local positions, split normals, UVs and triangle lists per material. The baked Y-up FBX data needs one X reflection and one winding reversal. Blender's original coordinates map to `(-x,z,-y)`.

Boat adoption preserves the pack's textured materials, adds five `UTD_` renderers to LOD0 per boat and keeps Warden's authored duct and rotor. Aircraft adoption reuses the existing rig, glazing and cockpit. Only the exterior renderers change. The original FBX totals include protected objects, so V036 checks both the complete source counts and the smaller exterior payloads.

| Platform | LOD0 | LOD1 | LOD2 |
|---|---:|---:|---:|
| Maelstrom | 27869 | 5919 | 3053 |
| Scylla | 19370 | 4706 | 2136 |
| Warden | 27244 | 4606 | 2656 |
| Murmur | 17366 | 3222 | 1480 |
| Angler exterior | 16540 | 6666 | 2916 |
| Angler complete FBX | 22455 | 6688 | 2938 |
| Skua exterior | 18092 | 8804 | 3416 |
| Skua complete FBX | 24873 | 8826 | 3438 |
| Fathom | 16559 | 7233 | 3176 |
| DynamoS | 16870 | 6878 | 2396 |

The 24 store models use both LODs from the three signed manifests. `StoreDrill` resolves ST-533 and ST-533G as `st_riptide` and `st_sailfish`. V036 compares all 48 counts, all 48 atlas scanline hashes and the eight rotor splits. The surface hulls use the existing hangar carve and section checks.

GZip reduces the 28 embedded mesh JSON files from 29,101,580 to 2,940,864 bytes. `MeshResource.Open` handles both raw and compressed resources. To keep the DLL below 40 MB, `StoreAtlasPack` losslessly packages 23 staged albedos as GZip-wrapped UTP1 under their original resource names. `StoreAtlas` restores PNGs with the original RGBA scanlines for Unity. The N15 PNG retains its exact encoded bytes for V034. This saves another 14,206,958 bytes. The DLL measures 36,901,888 bytes, down from 49,413,120.

## 26. Core `0.0.37` (`0.0.37.0`) — Air defence, sail hatches and surface hull breakup

### 26.1 Native air-defence contacts

`TorpedoUnitFactory` clones private WeaponInfo assets per model. Separate flight and quiet copies keep simultaneous wet and airborne rounds independent. The following values are threat metadata, separate from physical blast yield.

| Body in flight | blastDamage | nuclear | definition.value | RCS |
|---|---:|---|---:|---:|
| SLB-36 stages 1/2, PBV and empty bus | 2500 | true | 60 | 2.5 |
| SLB-36/M | 2500 | true | 35 | 0.8 |
| SLB-36/E | 2500 | true | 35 | 1.2 |
| RDT-22 and AShM-300T | 650 | false | 18 | 0.6 |
| ATR-10 | 550 | false | 18 | 0.25 |

- The authority prefers a valid hostile lock, then the nearest live enemy non-missile unit within 2,500 m of the aimpoint. This assignment serves stock defence and does not steer the Undertow trajectory. A defensive-only turret still requires its own persistent ID as the target.
- Each physics step publishes speed, terrain/sea clearance and RCS. Add an IR source during flight. On splashdown remove it, clear the native target, set RCS and radar altitude to zero and restore quiet info. A wet round keeps its map aimpoint. Poseidon's physical yield remains 2 Mt. DCB-N15 retains its bomb-sight classification.
- Stock `Missile.InterceptPriority` checks a 500 blastDamage threshold and a separate target-value/pK versus interceptor-cost calculation. Preserve positive scores and use a 0.05 minimum fallback for otherwise rejected active Undertow air threats. Return zero for submerged stores. Exclude wet bodies from `CombatAI.AnalyzeTarget` even during HQ track retention.
- Stock radar discovery, range, line of sight, speed, armour, attack saturation and intercept viability still apply. This game build computes the altitude floor as minAltitude × distance / maxRange. RAM-45 has a 20 km ceiling. No automatic HQ track injection or guaranteed intercept is implied.
- `Missile.TakeDamage` reaches `Missile.Detonate` on a kill. Latch the run before the disabled flag changes. Reuse the replicated warhead path, with a server fallback when there is no local client. Resolve a live SLB-36/M or a bus still carrying at least one live RV as **one 150 kt airburst**. Releasing slot 4 (the fifth release) removes the last live RV. The remaining PBV and all SLB-36/E bodies have zero yield. Rocket torpedoes and ATR-10 break up without underwater scoring.

### 26.2 Sail-roof wells

Maelstrom and Warden carry four masts each. Scylla and Murmur also have a snorkel. Use `Undertow.Fittings.json` → boat → `mastWells` entries with `mast`, model-space `center`, `width`, `length`, `roofY` and `wellDepth`. For a missing entry derive the aperture from the housed mast and mast-house mesh bounds. Keep the dark bottom below an authored bore and use a shallow coaming on a legacy roof.

`MastHatchState.Step` advances the opposed 95° leaves in 0.45 s. Above a 0.01 raise command, extend only after 85% opening. On lowering, start closure at or below 2% travel. Carry residual step time across thresholds. The same physical rise controls detection and animation. The five upper bits of the observer-filtered mast signal carry orders, leaving the three-bit helm exposure field unchanged.

### 26.3 Cut surfaces and part ownership

Rebuild every LOD from the carved hull. Partition it by ordered longitudinal, vertical and transverse planes from the native section boxes. Interpolate each shared cut point once, including normals and UVs. Tile a seam by the parts on both sides. Use the cut-point envelope to close discontinuities from disconnected plating and the hangar cutout.

Each opposing `Cap_<neighbor>` uses the surface family in `Undertow.Breakup.json`, a torn rim, a recessed layered face, ribs and a closed back. Slot 0 uses the live donor's `ship_structure` material or a dark breakup interior. Slot 1 uses hull plating. Register each cap with its own section LOD and the seam visibility list. Keep caps hidden between intact parts on one island. Reveal them on separation, destruction or loss of a neighbor.

Each piece owns every generated shell and cap mesh. Before rebuilding and on release, clear the child lifetime reference and explicitly destroy the mesh, including on views that have never been active. The active ship skin calls `Restore` from `OnDestroy`, which releases the sections. A detached wreck that is showing keeps its child lifetime components until the wreck itself is destroyed.

### 26.4 Sixteen ready cells per escort

The existing 16-round magazines feed 16 distinct square hinged lids. Fathom uses four columns and four rows over `vls_rdt22`. Dynamo-S uses two columns and eight rows around the exhaust spine over `vls_ashm300t`. Cell indices wrap modulo 16. The 88° opening, 0.22 s motion, 1.6 s hold and 0.45 s closing remain synchronized with the moving muzzle.

| Ship | Steel | Body paint | Trim | Accent |
|---|---|---|---|---|
| Fathom / BDF | #868D94 | #7A828A | #3B4148 | hazard marking |
| Dynamo-S / PALA | #7A8086 | #6E747B | #363A3F | #9A2B26 |

### 26.5 Verification and scope

`tools/run-v037.ps1` chains V016–V037. Use `-Only` for V037. The offline suite reads the installed weapon data, checks the managed priority model and clone isolation, exercises mast reversals, checks both grids and tests both cap directions on every exported LOD for finite coordinates, closed oriented edges and positive volume.

The offline gate also checks the compiled skin-to-release path, disposal before the missing-view guard, ownership reset and mesh destruction. Run the Unity `refit` scenario in the isolated Blueprinter profile. Require every step to complete without exceptions or timeouts and zero BepInEx error lines.

- **Intact despawn.** Spawn `UT_Fathom` and `UT_DynamoS` twice each. Check the active skin, hidden views and generated mesh inventory before server removal. After Unity processes destruction, every captured shell and cap reference must compare equal to null.
- **Physical separation.** On fresh ships, retain the reversible damage checks and detach `frigate1_bow` and `Hull_RearL` through `ShipPart.Detach`. Refresh the sections. Require a separate rigidbody and unequal live islands. Both opposing 3D caps must switch from hidden to visible with triangles and `ship_structure`. Verify cleanup of the ship and wreck meshes.
- **Stock air defence.** Feed live faction A bodies through the production flight and network spawn path against a faction B `Destroyer1`. Require radar visibility, a current HQ track and positive StratoLance R9 opportunity from `CombatAI.AnalyzeTarget` for SLB-36, SLB-36/M, SLB-36/E, RDT-22 and AShM-300T. Observe a stock turret acquire the airborne RDT-22. Match a vanilla `SAM_Radar2` from the destroyer's missile registration event to the live registry, launcher definition, owner and target ID. The test never assigns the defender a target or commands it to fire.
- **Water and damage.** Advance a separate RDT-22 flight to dry drogue descent, then let the live body cross the surface. Require underwater terminal motion, zero RCS, a cleared target and zero intercept priority. Independently deliver lethal `Missile.TakeDamage` and repeat it. Require one resolved interception and exactly one host effect per body, nuclear for SLB-36/M and non-nuclear breakup for SLB-36/E and RDT-22.

The isolated host verifies launch and damage handling separately, without requiring the fired projectile to collide. Verify delivery of one replicated burst to each remote client in multiplayer. Retain the four-boat mast and hatch clearance checks. K-99B remains a design-only proposal in [the systems design](K99B_Codex_Systems_Design.md).

## 27. Core 0.0.38.0 — Escort armament, ATR-10 propulsion, Angler rack and strategic AI

Nuclear Option 0.34.6. The plugin and informational version are `0.0.38`. Assembly and file versions are `0.0.38.0`. The C# 5 code retains the existing network protocol.

### 27.1 Surface escorts and rocket effects

The independent Fathom and Dynamo-S clones disable all stock missile launchers, including inactive children, radar VLS, IR racks and anti-ship launchers. Filter serialized turret stations before initialization, reject later missile registration and firing, and audit the live ship on enable and initialization. Parked aircraft keep their own equipment. The original Frigate1 and Destroyer1 definitions stay intact.

| Variant | Native main gun | Native close defence | Native missile stations |
|---|---|---|---:|
| UT_Fathom | Gun127mm_Guided_Naval | 2 × Gun20mm_CIWS | 0 |
| UT_DynamoS | Railgun1 | 4 × Gun30mm_SPAAG | 0 |

Undertow owns the ASW and countermeasure stores. On the simulating peer and observers, ATR-10 uses the `RocketPod` profile. Resolve a complete flame, smoke trail and motor sound from stock rocket definitions, preferring `Rocket_MLRS1`, `Rocket2` and `Rocket1` among equivalent donors. Search motor arrays and prefab components. Fall back to the rocket-torpedo profile only when no usable stock rocket exists. Water entry cuts the motor.

### 27.2 Angler

The moving 5 × 5 rack owns the cheek display. In rack coordinates the rails span −0.45 to +0.45 m along Z. Each lip occupies 0.45–0.60 m in absolute Z and ±0.52 m in Y. Lips close the rail ends. The plate meets the open sleeve bases at X = −10 mm, 10 mm behind the caps and bores. The skirt reaches 44 mm inboard from the rack origin, 6 mm into the nominal wall. Preserve the existing pitch, cap colors, independent sleeve kick and moving canister handoff.

### 27.3 Strategic effects and authority

Check bathymetry and the static ground under each burst. Only a low burst over water uses the sea surface. On land keep the air effect at the impact position with at least 2 m of terrain clearance. A dedicated server resolves an armed body if the local detonation callback never ran. A host consumes the same event once. Preserve the launcher's persistent ID. Each live SLB-36/M carries 150 kt. Echoes and the spent bus produce no nuclear yield.

In addition to the stock effect, the authoritative peer snapshots live non-missile units in range and damages attached parts directly. This path is independent of the stock overlap buffer. Buildings receive the recent explosion before damage. Apply the underwater damage exemption in a balanced scope. The direct game damage is 25,000 HP through radius R = 120 × cube root of yield in kt, then follows an inverse-square curve normalized to zero at 3.5 R. DCB-N15 retains its separate pressure calculation.

### 27.4 AI and flight

Flooding, evasion and charging keep priority. Once the mission permits strategic use, a loaded native Warden or Maelstrom with an authorized aim considers it before a conventional track. During the 75 s salvo cooldown the normal stalking decision resumes. Keep R2-03 sources limited to friendly HQ observations, eligible own or side acoustic tracks and static enemy airbases. Private boats and recovery escorts remain excluded.

Poseidon requires a 4,000 m minimum AI standoff. Search all 12 bearings through the final 5,500 m coastal ring for at least 15 m of water. Hold a safe current submerged depth of at least 18 m while settling, then recheck the tube interlock at launch.

SLB-36 accelerates to 820 m/s over 34 s and to 1,650 m/s over the next 28 s. The two ramps run continuously while the visual separation cues remain at 10% and 24% of arc progress. The PBV trims toward 1,750 m/s until release begins at 28%, then sheds 14 m/s per body. Preserve forward ejection, 60–75 km apogee, 420 s endurance and the 60–82 km reentry peak corridor.

Core 0.0.51 supersedes the earlier SLB-36 speed tables. Live slots 0, 2 and 4 launch at PBV speed +65 m/s and ease to 1,832, 1,806 and 1,780 m/s respectively. The three decoys launch at PBV speed +210 m/s and ease to 2,240 m/s. Both profiles use smoothstep over 12% to 85% of the reentry curve. Below 14 km the decoys slow to 2,180 m/s at sea level. The empty bus trails them and slows below 18 km to 280 m/s.

### 27.5 Verification and design scope

Run `tools/run-v038.ps1` after compilation for V016–V038, or add `-Only` for V038. Offline checks cover decision states, sampled trajectories, damage, geometry, donor selection and compiled connections. Live acceptance includes both escort inventories against their donors, rocket playback on host and observer, an Angler close-up throughout a drop, and one authoritative burst on a crowded coastal airbase. Check land and sea at the same elevation.

The clean Blueprinter single-host scenarios enforce these regression checks.

- `surfacecatalogue` always checks registered guns, inactive empty launchers, zero native missile stations and the shared `UT_Angler` hangar entry. Both stock control ships must retain loaded, registered missile stations.
- `refit` seeds an airborne RDT-22 at 22 km for the §26.5 R9 check. The former 11.5 km start also allowed AAM1 (15 km maximum) to intercept first. The fixture changes only the initial flight position. Require a live stock `SAM_Radar2` targeting that body. The subsequent lethal damage check is independent of the stock shot.
- Check both live escort inventories, the `Rocket_MLRS1` flame, trail and audio, and all four rail-to-lip seams on a spawned Angler. Under temporary mission escalation, run one Maelstrom AI decision and verify the Poseidon inventory debit and underwater body. Sample a live Warden SLB-36 during its 34 s first ramp. The offline suite checks the full trajectory.
- Run the 150 kt SLB-36/M burst last. Record positive building-part HP before the call and verify destruction immediately afterward, before a later physics update could supply the damage.

[K-99B Rev 11](K99B_Codex_Systems_Design.md) remains a design document. It defines the 128/128/96 cell split and 42-round trainable reserve, two railgun ammunition modes, armored MANTA bays, vulnerable deployed autoloader and four animated cooling walls. This release registers no K-99B unit.

## Core 0.0.52

- During K-99B emergency fortress retraction, `k99b_mech_emergency_stow.wav` replaces the normal door, elevator and barrel cues. The valve release leads into hydraulic travel, elevator seating and three staggered hatch impacts. At 110 frames per second the pressure seal closes at frame 1 (2.445 s from full deployment). The hull resonance and vent decay finish at 3.20 s, even if rapid mode clears at closure. Host and replicas seek from the larger of the assembly and deploy frames on partial starts and resumes. Reversal, a mid-travel stall or a return to normal speed interrupts the cue. Rapid deployment stays silent.

- AI-controlled K-99B compares the estimated impact time of every observed inbound nuclear missile, ballistic body, bomb and glide bomb with its escape time. It uses the stock yield in kilotons, 150 kt for SLB-36 and 20 kt for a nuclear flag without usable yield. The estimate includes parallel emergency stow, rail return before assembly descent, acceleration, the longer of diving to 45 m (limited by the seabed) and clearing 125% of the heavy hull's crush radius (at least 150 m), and a four-second margin.
- If every nuclear contact leaves enough time, K-99B crash-dives toward 210 m within the seabed limit and turns away from the earliest arrival at flank speed. At 15 m immersion or deeper it continues evasive action even on short notice. If lowering the masts cuts the link, it finishes the timed sprint on the last bearing without tracking hidden units. Ordinary evasion and quiet relocation keep their silent running orders.
- While surfaced or shallower than 15 m, one late contact or insufficient water overrides the normal emergency dive. K-99B cancels descent, orders the surface and keeps or restores the fortress. Each inbound nuclear target gets first access to R9 and NL98 from 1.2 to 50 km and short-range IR from 0.2 to 5 km. Each class can open one distinct hatch per target and must wait until its round passes halfway or loses the target before trying again. A startup hold covers the first 0.2 seconds for radar missiles and 1.5 seconds for IR. Six hatches may be busy at once. Conventional targets retain single-class selection and shared radar pacing. All four CIWS, four lasers and both RAM stations prioritize visible inbound nuclear threats within their usual limits. RAM accepts nuclear bombs while retaining the conventional bomb exclusion.

- Single-player and multiplayer use the same helm ranks as the dock. Conventional boats require rank 3, nuclear boats rank 4, and K-99B rank 5. Harbor Practice starts at rank 3, so Murmur is immediately available and Warden unlocks at rank 4.
- There is no commander vote. Each player may helm one eligible allied boat, subject to private ownership. The server enforces one captain per boat across host and remote seats. Switching, leaving, disconnecting or timing out releases the previous boat. Reliable occupancy updates contain only the recipient's own faction. The chooser shows a captain or the missing rank on locked rows.
- Missions 3 and 4 place a southeast-facing Primeva array on Island9. Mission 4 adds an east-facing array on the southwestern chain's eastern cape. The two missions register six and twelve seabed nodes respectively.
- In Mission 4 the K-99B starts at (−79000, −90, 2000) on a far-west abyssal patrol. All six major BDF targets are within its 200 km in-game range. BDF sees an unknown large target. Island7 and the rear VLF site on SW Airbase island provide redundant coverage at receiver depth (40 m on hull, 80 m with wire). The deep opening leg is below reception depth.

## Core 0.0.53

The hangar binds Skua and Angler store visuals when the local preview is assigned. Each loadout change aligns the top of each external store with its pylon anchor before the next frame. Skua keeps internal stores hidden with the bay closed (door fraction at or below 0.025). In flight the native hardpoints still control release and door timing.

All nine chute packs and both VL-49 ventral packs have dedicated English weapon descriptions. Hovering or selecting a pack shows its composition, sonar tactics and map depth controls in the native information panel. Empty restores the aircraft description. The separate purchase footer is gone. The two ventral choices read `SB-P ×20` and `SB-A ×20`. Prices, mount keys and network order are unchanged.

Core `0.0.53.0` replaces six K-99B one-shots with 100% field recordings. The other 18 audio masters retain their v052 SHA-256 hashes. Run [`audio/k99b_audition/codex63_combat_v053/build_realistic_combat_v053.py`](../audio/k99b_audition/codex63_combat_v053/build_realistic_combat_v053.py) with `--verify` to compare the approved WAVs with two independent renders in memory. The release build copies the approved bytes from `audio/k99b_audition/codex63/`.

The [source ledger](../audio/k99b_audition/codex63_combat_v053/verification.json) covers 52 recordings verified against local hashes and license metadata (42 CC0, 4 NOAA public domain, 1 NASA public domain and 5 other public domain). The [mix notes](../audio/k99b_audition/codex63_combat_v053/SOURCES_AND_MIX_NOTES.md) list 171 recorded layers and six convolution impulse responses taken from recorded decays, one per cue. There are no synthetic oscillators, generated noise or other synthetic sound layers.

All six masters use 48 kHz mono PCM16 with a canonical 44-byte RIFF/WAVE header. Each has a zero PCM sum, silent first and last samples, zero clipped samples and a final 100 ms RMS below -50 dBFS. Sample peaks round to -1.250 dBFS. Loudness is integrated BS.1770.

| Master | Seconds | RMS (dBFS) | LUFS | Peak (dBFS) | SHA-256 |
|---|---:|---:|---:|---:|---|
| `boss_death_tear.wav` | 4.800 | -15.73213 | -16.78633 | -1.24998 | `7acde3c235b564f516501ded1cc501e89b4c51a8696df9ec007e29cf116c5022` |
| `boss_death_cookoff.wav` | 5.200 | -18.01478 | -19.02950 | -1.24998 | `0a2eddb94ca3f07684376fb5700694839318aff57cf4b95006ff51a38985b70b` |
| `boss_death_implosion.wav` | 4.800 | -19.94607 | -19.29243 | -1.24998 | `9fc5118396ec112033ddfdce243bc753ff55a0df4efa3290a31b4da400adc328` |
| `railgun_ap_penetrate.wav` | 2.400 | -19.27660 | -18.32627 | -1.24998 | `e50e02f6fdaebf390a14dad3b8e74586a2e8b737745aeb23321b33bc59463791` |
| `railgun_flak_airburst.wav` | 2.200 | -20.17439 | -21.47826 | -1.24998 | `22bca803ee25f8429ae6580f53199ed293454e330ae4b5de6cbb34de237018b5` |
| `railgun_flak_shred.wav` | 2.200 | -21.15833 | -17.99932 | -1.24998 | `5f0d82b1c295663c7529968bea00402728babfe81672bb549c5b501f8547f8c8` |

Cue timings are relative to the start of each WAV.

- The hull tear starts at death. Cook-off starts 0.36 s later, with seven staggered fronts at 0.050, 0.763, 1.347, 2.129, 2.823, 3.418 and 3.929 s.
- The implosion starts once the wreck is at least 4.5 s old and 108 m deep. The collapse begins at 0.248 s, followed by two quieter underwater bubble rebounds at 0.947 and 1.634 s. About 74% of the signal energy lies below 160 Hz.
- The AP punch leads into two bulkhead slams at 0.122 and 0.279 s. Flak pairs a sharp open-air burst and recorded thunder decay with a separate shred cue containing 23 individual fragment impacts over the first 0.657 s.
- [K99BAudio.cs](../src/Undertow.Core/Boss/K99BAudio.cs) uses linear rolloff over 180–4500 m for all three death cues and 180–2500 m for all three impact cues. Both groups use unity gain and zero Doppler.

## Core 0.0.54

Milestone 1 keeps the signed `Undertow_0.10.12.nobp` and the 24 approved audio masters. Blueprinter reports the bundle's original 0.34.6 target. [Pack035](../src/Undertow.Core/Content/Pack035.cs) resolves the renamed physics material, stock impact and turbine clips and consolidated cargo references in memory for Undertow. It restores missing joint anchors, directional engine audio and terrain warning references from the installed airframes. Pack submarines bind their rearmer to the owning ship. The port retains the existing weapon registration sequence and JSON keys.

The 0.35 loadout path uses `Loadout.Mount`, saved mount types and player defaults. The port also handles component-based depots, stock map icon lookup, Unity 6 rigidbody velocity and the new part break events. The parameterless `Unit.ReportKilled()` forwards to `ReportKilled(KillCause)`. Only the latter contains the faction score, funds and player reward calls. Missile interception now tests `Missile.blastYield` against 400. The existing airborne priority floor still handles conventional bodies with zero native priority.

The surface and facility bundles carry a separate URP/Lit shader with the same name as the player's shader. The bundled variant ignored exponential fog. At model attachment the opaque materials switch to the player's shader and retain their atlas properties, keywords and draw queues. The rendered check compares Dynamo-S and Destroyer1 at the same range and measures Greycape against a clear frame using a visibility mask. The other hulls, aircraft and shore facilities also undergo a live shader identity and support check.

The stock nuclear prefabs draw emissive fireball, mushroom and shock meshes outside the particle filter. [NuclearView](../src/Undertow.Core/Display/NuclearView.cs) tracks the shared 1, 20 and 250 kt effects used by stock weapons and Undertow detonations. For submerged views it suppresses the terrestrial renderers and draws a diffuse pulse with exponential RGB transmission along the underwater segment. The coefficients are 0.16, 0.034 and 0.028 per metre. The camera pass restores prior renderer flags and leaves damage, ownership, audio and the stock effect timeline intact.

Use Windows PowerShell for `tests/build-v054.ps1` and `tests/run-v054.ps1`. The desktop CLR runner uses private execution copies for Unity native initializers and default editor interface methods. Builds and native API checks use the isolated 0.35 assemblies. Use `tests/run-live-v054.ps1` with the individual Defense, K99B, Abyssal, Escalation, Skua, Angler, Optics and Payloads cases. Optics measures each stock blast. Payloads calls the shared detonation path at the SLB-36, K-99B, DCB-N15 and Poseidon yields with server damage disabled. Each comparison samples the effect from 35 m above water, 30 m below water and 35 m above water again in one simulation step. For the scaled airbursts the test selects the clearest above-water view of the orange cloud before locking the bearing and range. The two underwater detonations produce white steam, so the test checks bright plume attenuation and absence of orange leakage. Both tests require all native blast renderers to be masked during the submerged view and restored afterward. Validate the inventories and receipts with `tests/verify-v054.ps1 -Targeted`. Review the two Optics proofs and the Escalation dock proof under `tests/results/v054_live/targeted` before the full campaign run.

## Core 0.0.55

This milestone targets Nuclear Option 0.35, Unity 6000.3.28f1 and Blueprinter 2.2.0. The WeaponMount registration sequence, jsonKeys, audio and non-Core release files retain the 0.0.54 layout.

### Fire control and damage

* Fathom retains the frigate's native guided 127 mm gun, turret, sensors and intercept solver. Disable artillery and high trajectories on this gun. At each server trigger tick require a valid hostile track and a muzzle within 15 degrees of the predicted lead. Refresh the shell target or cancel the queued fire.
* Automatic K-99B defense continues at a human helm while navigation, the railgun and torpedoes remain under player control. Give each inbound weapon a first interceptor before repeat assignments. Open different hatches at 0.21 s intervals. Each target persistent ID and layer has its own reservation and live half-distance hold. A lost or destroyed interceptor releases its hold. Safe minima are 1,800 m for R9, 900 m for NL98 and 350 m for IR. Retain the nuclear threat override and all ten local defense mounts.
* Allow a settled K-99B to launch at the water-column-limited depth order within 3 m, 0.8 m/s and 3 degrees. Protect the launching hull at the tube mouth. Crash dives and emergency blow remain interlocked.
* An armed penetration above the local armor threshold applies structural loss of yield divided by 3,000, capped at 32%, with a breach at the struck section. Stock AShM-300 has 300 pierce and 300 yield. Partial blast exposure, compartment damage and underwater shock remain distinct. The controlled spine impact test requires survival through seven hits and sinking on hit 9, 10 or 11.
* Destroyed CIWS, laser and RAM mounts use donor part damage and effects. Stop emitters when the mount is hidden underwater. A living boat services the railgun and fire-control radar independently while fully stowed. Positive HP recovers at 2.5% of maximum per second. Zero HP stays offline until 600 cumulative stowed seconds, then returns to full health. Deployment pauses progress. The console shows progress and time remaining in the selected language.

### Multiplayer

The host sends sequenced reliable Mirage SeaFrame messages to authenticated compatible peers. Retain the existing helm, fleet and aircraft request paths. The server owns movement, inventory, target observations and damage.

* Send K-99B surface and targetability flags every 125 ms. Friendly and observed replicas receive global position, depth and heading. Unobserved enemies receive only the visibility flags. Resolve against the receiving datum and align live radar observations with the corrected hull.
* Rebuild the allied buoy field after releases and mode changes and every 750 ms. Scope snapshots to the receiving HQ network ID. The tactical map and minimap share the resulting buoy and contact picture.
* Publish depth-charge position, depth, model, yield and hit status for every resolved burst. Clients render the conventional or nuclear effect once without applying a second shock. Cluster submunitions resolve individually.

### Verification

Run tests/build-v055.ps1 and tests/run-v055.ps1 using the Windows .NET Framework V055Runner.exe. Build the live fixture with tests/build-live-v055.ps1. Run tests/run-live-v055.ps1 separately for Defense, K99B, Abyssal, Escalation, Skua, Angler and V055 with -Run targeted. The V055 fixture uses stock shell flight, controlled depth poses, explicit elapsed repair time and native missile penetration and detonation at controlled impact points. Use tests/run-mp-v055.ps1 for the local UDP host and guest. Check the release and scenario receipts with tests/verify-v055.ps1 -Targeted. Review the three V055 images before starting a full campaign.

## Core 0.0.56

### Skua flight and instruments

* Use Skua's private aircraft parameters, segmented wing panels, flap incidence, elevator area, fuselage drag and duct thrust curve. Retain native forces at the individual aerodynamic surfaces, the damage model, the original gear geometry and the actual carried mass. Test rotation at 150?185 km/h and a 450?700 m roll at full fuel with twelve DCB-200s, four LT-324Gs and SB-Mix 64.
* Keep Skua and Angler tactical sheets and live quads in the UT_CockpitSkin frame through visibility changes. The stock damage section can adopt the donor interior after the first cockpit frame. Restoring a local pose relative to the new parent displaced the sheets by the section offset. Switch View runs in CameraStateManager.LateUpdate. Refresh visibility with Aircraft.SetCockpitRenderers and measure both local and panel-relative drift after each return.
* Embed the white 512 px UT_SkuaMap.png silhouette and assign the Skua map, friendly and hostile sprites. Leave EW1 and its sprite unchanged.

### Airborne ASW

* Only the authoritative local simulation may task uncrewed aircraft. Check player and network ownership again at flight control. Use the side's shared acoustic picture, including line bearings, fixed arrays, escorts, deployed buoys, dipping sonar and MAD. Reject friendly, neutral, expired, expendable and weapon tracks. Separate rough positions from fire-control solutions. Quantize active echo depth to five metres.
* Patrol over water and screen allied groups. Skua and equipped VL-49s lay barriers with real cassette inventory. Use bathy observations and stagger active receivers across the layer. Restore the absent Angler turbine power-altitude curve using the 0.35 UtilityHelo1 donor. Angler sprints between stations and winches its sonar only in a low, slow hover. Listen before transmitting on search dips. Recover before leaving.
* Apply release geometry, target motion, measured depth and carried stock at the attack pass. LT-324G uses a limited glide and terminal plunge. Predict DCB splash with the same drag and velocity used by its ballistic flight. Retain the existing host burst and client effects path. Repeated direct lightweight torpedo hits on a submerged conventional hull can overwhelm pumps through compartment and adjacent bulkhead breaches. Preserve the separate fortress damage model and the existing foundering criteria.

### Verification

Use tests/build-v056.ps1 and tests/run-v056.ps1 with the native Windows CLR runner. Run tests/run-live-v056.ps1 separately for Skua, Angler, Tarantula, Mission, Defense, Abyssal, Escalation and V056 with -Run targeted. V056 starts independent D3D11 worlds for the heavy runway departure, light climb and each hunt. The light check uses empty racks and 35% fuel. Measure established climb from seconds 10?20 after liftoff and report the initial ten seconds separately. The runway test supplies pilot controls and records native wheel loads and rigidbody motion. The hunt fixtures only place the aircraft and order the hostile submarine to dive and proceed. They supply no track or attack order. The map readback enlarges the live unit sprites in its margin. The pursuit camera includes test telemetry from the buoy field, track and seeker. Check tests/verify-v056.ps1 -Targeted and review all three images before any full campaign.

## Core 0.0.57.0 - Part damage and K-99B breakup

Nuclear Option 0.35, Unity 6000.3.28f1, Blueprinter 2.2.0. The live signed hulls each have four ShipParts and a separate Radar UnitPart. The root is the midships pressure section. The other children are named `bow`, `stern` and `sail`. The loose donor aliases are `bow1`, `stern1` and `sideL`. Planes, shutters, propellers, ducts and mast fittings have no separate HP in these four 0.35 prefabs.

### Release assets

All paths below are relative to `dist/Undertow/models`. Numbers include mutually exclusive variants. Each standard boat has three additional closed shell sections of 1,728 triangles each. They carry undamaged hull spans when a neighbouring section leaves the continuous mesh.

| GLB | Bytes | Total triangles | Bow | Midships | Stern | Sail | Radar |
|---|---:|---:|---:|---:|---:|---:|---:|
| `Murmur_BattleDamage_v057.glb` | 2,782,312 | 33,568 | 8,060 | 4,532 | 11,044 | 4,260 | 488 |
| `Scylla_BattleDamage_v057.glb` | 2,788,544 | 33,616 | 8,108 | 4,532 | 11,044 | 4,260 | 488 |
| `Warden_BattleDamage_v057.glb` | 2,821,796 | 33,744 | 7,900 | 4,532 | 11,380 | 4,260 | 488 |
| `Maelstrom_BattleDamage_v057.glb` | 2,877,700 | 34,768 | 8,268 | 4,532 | 12,036 | 4,260 | 488 |

`K99B/K99B_BattleDamage_v057.glb` contains 97,256 triangles in 7,502,140 bytes.

| Node | Triangles |
|---|---:|
| `torp_bow` | 1,104 |
| `torp_waist` | 736 |
| `cm_port` | 920 |
| `cm_stbd` | 920 |
| `tow_array` | 1,652 |
| `sail_fcr` | 736 |
| `WP_Autoloader` | 2,828 |
| `railgun_cooling` | 3,328 |
| `bow` | 4,956 |
| `sail` | 1,972 |
| `sail_aesa` | 5,952 |
| `port_fore_sam` | 6,468 |
| `spine` | 4,956 |
| `tactical_vls` | 9,144 |
| `aft_sam` | 17,472 |
| `flank_sam_port` | 8,680 |
| `flank_sam_stbd` | 8,792 |
| `pd_grid` | 480 |
| `ballast_port` | 3,304 |
| `ballast_stbd` | 3,304 |
| `twin_stern` | 4,712 |
| `drone_catapult_L` | 2,420 |
| `drone_catapult_R` | 2,420 |

`K99B/K99B_Wreck_TornHull_v057.glb` contains 51,820 triangles in 4,487,368 bytes.

| Node | Triangles |
|---|---:|
| `TornFore` | 12,118 |
| `CrushFore` | 12,118 |
| `TornAft` | 12,088 |
| `CrushAft` | 12,088 |
| `Blowout` | 3,368 |
| `Spall` | 40 |

### Ownership, coordinates and lifecycle

* `HullFracture.Bind` adds the observer on the four classes. It reads the local result of native part HP and break messages on either peer. The signed exterior keeps its partial HP paint. At zero HP or joint loss the observer hides the affected renderer set and mounts the replacement in the section's original local frame. The existing native rigidbodies and joints own detached motion. Only an attached part may return to the intact visual on repair. The emitter chooses rising bubbles below the surface and a short flame and smoke burst in air.
* Rev15 defines a 244 m hull, 44 m beam and 21.6 m vertical span. The model frame uses metres, +Z forward, +Y up and +X starboard. `bow`, `spine` and `twin_stern` cover forward pressure hull, centre hull and aft hull with both shrouded pumpjets. `WP_Autoloader` is the magazine and hoist visual. A hit to this existing weak point still routes to lance or spine HP. The magazine visual also responds to lance loss. The stock ten mount wrecks and existing railgun GLB retain their own damage and repair paths.
* The five VLS groups cover 352 Rev15 cell positions and 124 hatch joints, including the two angled flank groups. Catapult sides use the two existing bay HP values. The sail, AESA and broken director follow the sail lift. Stowed FCR service keeps the broken pedestal at 599 seconds and restores the working skinned assembly at 600. Renderer copies and their triangle masks are per ship. Shared GLBs and original joint transforms stay immutable.
* At death the controller retires the assembled exterior, starts the tear cue and pitches two sealed halves apart. At 0.36 seconds the magazine opens and ejects spinning, gravity-driven steel. The existing 4.5 second minimum and 108 m depth gate trigger the crushed pair, shock and bubble cloud. The reliable boss death message appends elapsed seconds and the crush latch after the original two flags. Living snapshots retain the zone, mount, bay and repair fields and their ordering. No new weapon registrations or unit keys are required.
* The six GLBs share the native URP/Lit binding path, embedded repeating steel texture and per-material roughness and metallic factors. `M_K99B_Wreck_Embers` uses the emission keyword. The assemblies use the host origin, stacked tiling UVs, and separate islands for fittings, broken steel, ejecta and multiple mount stations. Internal faces and buried reinforcement are intentional. Projection outside the pristine bounds is expected for curled metal and broken rotor tips.

### Rebuild and evidence

Run Blender 5.2 in background mode with `--factory-startup --python-exit-code 1 -P art/damage/submarines_v057/forge.py -- --check fleet`. Repeat with `zones` and `wreck`. Omit `--check` to author the respective release GLBs. Blender reads the original UTMS and UTRF hulls and the Rev15 GLB and setup data. The QA reports retain per-node bounds, triangles, warning details and isolated island counts. A 0.1 m tolerance applies to mounting bounds and fitted end stations. It does not constrain torn silhouettes.

Build with `tests/build-v057.ps1`, then run `tests/run-v057.ps1` on the Windows .NET Framework CLR. The release contains 43 files, including 36 prior non-Core files and six damage packs. Check all 24 audio hashes including both embedded loops. Use `tests/run-live-v057.ps1 -Run targeted -Unit <name>` for Defense, K99B, Abyssal, Escalation, Skua, Angler, V055, V056 and V057. The V056 suite uses four isolated worlds. Use `tests/run-mp-v057.ps1` for local UDP peer evidence and `tests/verify-v057.ps1 -Targeted` for the release and rendered receipts.

The three review images in `tests/results/v057_live/targeted/V057` are `v057_sub_parts_battle_damage.png`, `v057_k99b_zone_damage.png` and `v057_k99b_torn_wreck.png`. The inspection fixture elevates the hulls for visibility, separates the Warden bow and uses four simultaneous camera views for each part sheet. A separate native Murmur hit exercises the actual break path. The staged images do not measure normal waterline height. Hold campaign acceptance and deployment for Antigravity review.


---

## 39. Core 0.0.58 — HUD/Aero/MouseAimFlight/C-75 & Bomber Torpedoes, Vanilla-Grade Aircraft StatusDisplay Blueprints, Realistic Submarine Wrecks & Unity 6.3 `.nobp` Rebuild

> **Multi-Agent Orchestration & Disjoint Write Scopes**
> - **Antigravity (Director)**: Maintains `docs/SPEC.md`, installs Unity `6000.3.28f1` (`8f082d2fe476`), integrates Track A + Track B + Track C deliverables, inspects Blender/D3D11 visual proofs, runs final QA, Steam deploy, GitHub `v0.0.58.0` release, NOMNOM PR update, and greenlights the 10 s `SLB-36` trailer PoC.
> - **Claude Code Opus 5.5 (`-Model opus`) — Track A (Art & 3D)**: Strictly owns `art/hud_damage/` and `art/damage/submarines_v058/` (outputs staged in `art/hud_damage/` and `art/damage/submarines_v058/out/`). NEVER edits `src/` or `tests/`.
> - **Codex GPT 6.3 Astra (`-Model gpt-6.3-astra`) — Track B (Core Code & Integration) + Track C (`.nobp` Rebuild)**: Owns `src/Undertow.Core/`, `tests/`, `build.ps1`, and `resources/` (copies approved Track A PNGs/GLBs during integration). NEVER edits `art/hud_damage/` or `art/damage/submarines_v058/`.

### 39.1 Track B — HUD, Flight Model, `MouseAimFlight` F5 Compatibility, Bomber/`C-75` Heavy Torpedo Racks & `StatusDisplay`/`GlbLoader` Infrastructure
1. **Remove Redundant Bottom-Right Chinese Sonar Hint Strip (`Display/AswStation.cs`)**:
   - Remove the bottom-right `CompactStrip` (`声呐 无锁定 · 浮标 8/8 · 按 M 打开声呐海图`) when the floating page is closed. Keep all M-map & minimap sonar indicators, weapon-wheel buoy firing, and `C` unlock behavior untouched.
2. **Eliminate `0.35` `NOZZLE 0` Vector-Thrust HUD & `[VeryLongAndVeryCoolAppName]` Placeholder on `UT_Skua`**:
   - In `Nuclear Option 0.35`, `PhysicalNozzleGauge` (under `NuclearOption.PhysicalHUD`) drives the 3D cockpit HUD `NOZZLE 0` indicator independently of legacy `NozzleGauge`. Hide/retire BOTH `NozzleGauge` and `PhysicalNozzleGauge` on `UT_Skua` without breaking sibling HUD gauges or throwing exceptions.
   - Audit `UT_Skua`'s `0.35` `Physical3D` HUD apps and cleanly remove or suppress the donor EW-25 placeholder widget displaying `[VeryLongAndVeryCoolAppName]` (never leaving placeholder text on Skua's HUD).
3. **`MouseAimFlight` (`F5` Third-Person `HUDMode.LegacyCanvas`) Compatibility on `UT_Skua`**:
   - Reference clone: `C:\Users\daizx\.gemini\antigravity\brain\cefe8b2c-d7af-4cd1-8776-ca6e1d138c4f\scratch\MouseAimFlight\plugin\src\MouseAimController.cs`.
   - When `MouseAimFlight` activates `F5` third-person view, it calls `HUDModeManager.SetMode(HUDMode.LegacyCanvas)` and enables `FlightHud`. On `UT_Skua`, `LegacyCanvas` currently drops fuel arc, throttle arc, airspeed/AoA/Mach/G, and climb/altitude/radar-alt readouts, leaving only compass + pitch ladder + center ring.
   - Root-cause and fix `UT_Skua` so switching between `HUDMode.Physical3D` and `HUDMode.LegacyCanvas` renders the COMPLETE vanilla `FlightHud` (fuel, throttle, airspeed, AoA, Mach, G, climb rate, altitude, radar alt, compass, pitch ladder, FPM, weapon HUD) with zero missing widgets, zero exceptions, and zero `NOZZLE` gauge leak.
4. **Skua MR-7 Aerodynamics & High-Subsonic Speed Tuning (`Content/SkuaFlight.cs`)**:
   - Raise takeoff rotation speed (`Vr`) from too-floaty `157 km/h` to a realistic 23 t twin-turbofan MPA **`220–245 km/h`** (`p.takeoffSpeed ≈ 63–68 m/s`, reducing excessive low-speed wing-area inflation while keeping clean runway takeoff well inside Ignus runways).
   - Substantially improve twin-turbofan acceleration & climb thrust and tune clean high-speed drag so full-throttle level top speed reaches **`~940–965 km/h`** (high-subsonic `Mach ~0.78–0.85` MPA envelope, matching in-game `km/h` HUD).
5. **Heavy ASW Torpedo Loadouts for Vanilla Bombers & `Nuclear Option 0.35` `C-75`**:
   - Inspect live `0.35` `Encyclopedia.aircraft` to identify all vanilla bombers (e.g. `SFB-81 Darkreach` and any other bomber aircraft) AND the brand-new `0.35` **`C-75`** aircraft (exact `jsonKey`, bomb bay / pylon hardpoint sets, local transforms, and clearance envelopes).
   - Author multi-torpedo rack/frame mounts (`LT-324` & `LT-324G`) for:
     - Vanilla bombers' internal bomb bays & wing stations (large torpedo capacity fitting cleanly inside bays/pylons);
     - New **`C-75`** bomb-carrying bays/hardpoints, including a **bespoke physical multi-torpedo rack frame visual** so `C-75` carries a large salvo of ASW torpedoes with zero floating/clipping in hangar preview and in flight, zero-impulse release, full native weapon-wheel & M-map sonar targeting support, and deterministic `OrderedRegisteredMountKeys()` ordering for multiplayer sync.
6. **Vanilla-Standardized Native `StatusDisplay` Integration for BOTH `UT_Skua` and `UT_Angler` (`Content/SkuaInstruments.cs` / `Content/AircraftStatusBlueprint.cs`)**:
   - Delete the old top-right opaque-gray-box `SkuaOutline` completely.
   - Plug BOTH `UT_Skua` and `UT_Angler` directly into Nuclear Option's **native `StatusDisplay`** at the vanilla **bottom-right** anchor, keeping vanilla's exact **transparent background, hidden-when-undamaged, auto-show-on-damage fade behavior**, and per-part live damage tinting (`PartStatusDisplay`) using the `512×512` crisp architectural wireframe PNGs authored in Track A (`art/hud_damage/skua/` and `art/hud_damage/angler/`).
7. **`K99BGlbLoader.cs` & `K99BBattleDamage.cs` Shared Rev15 PBR + Smooth `Torn → Crush` Upgrade**:
   - Remove the old `1 texture / 256×256 / no tangent` limitation in `K99BGlbLoader.cs` for damage/wreck GLBs:
     - Support **shared Rev15 exterior PBR material binding** by material name (preserving original 2K hull/armor/deck/alloy/decal maps & tangents without duplicating GPU memory, with safe reference lifecycle so destroying a wreck never frees live Rev15 textures), AND multi-texture PBR cutaway materials (`albedo` + linear `normal` + glTF `metallicRoughness` → URP smoothness, bound via `Pack035.BindFog`).
     - Support smooth **`0.35–0.7 s` client-side topological vertex morph** from `TornFore`/`TornAft` to `CrushFore`/`CrushAft` when `CrushFore`/`CrushAft` share vertex counts with `TornFore`/`TornAft` (falling back safely if mismatched), keeping existing multiplayer death sync & shallow-water non-crush rules intact.
     - Keep `Blowout` visible/continuous across `Torn → Crush` without abrupt disappearance, and remove underwater glowing `M_K99B_Wreck_Embers` glow below surface.

### 39.2 Track A — Shared Art & 3D Asset Contracts (Opus 5.5)
1. **Vanilla-Grade Technical Wireframe `StatusDisplay` Blueprints (`art/hud_damage/`)**:
   - Style reference: vanilla Nuclear Option bottom-right damage diagram (crisp white `#FFFFFF` architectural line-art on **100% transparent background** — NO gray backing rectangle! — rich internal structural ribs, wing spars, engine nacelles, flaps, control surfaces, cockpit glass frames, radomes/MAD/rotors matching each aircraft's true 3D proportions).
   - Output `512×512` RGBA PNGs (alpha-premultiplied-clean, crisp anti-aliased 1.5–2.5 px white lines, nose pointing straight UP `+Y`, centered cleanly inside a `460×460` safe box):
     - **`art/hud_damage/skua/`**:
       - `UT_Skua_Status_Base.png`
       - `UT_Skua_Part_nose.png`, `UT_Skua_Part_fuselage_F.png`, `UT_Skua_Part_fuselage_C.png`, `UT_Skua_Part_fuselage_R.png`, `UT_Skua_Part_wing_in_L.png`, `UT_Skua_Part_wing_in_R.png`, `UT_Skua_Part_wing_out_L.png`, `UT_Skua_Part_wing_out_R.png`, `UT_Skua_Part_engine_L.png`, `UT_Skua_Part_engine_R.png`, `UT_Skua_Part_tail.png`
     - **`art/hud_damage/angler/`**:
       - `UT_Angler_Status_Base.png`
       - `UT_Angler_Part_nose.png`, `UT_Angler_Part_fuselage_C.png`, `UT_Angler_Part_engine_L.png`, `UT_Angler_Part_engine_R.png`, `UT_Angler_Part_rotor.png`, `UT_Angler_Part_tail_boom.png`, `UT_Angler_Part_tail_rotor.png`
   - Include a composite preview sheet `art/hud_damage/preview_blueprints.png` showing both blueprints over dark & sky backgrounds + simulated yellow/red part damage tinting for Antigravity visual review.
2. **Realistic K-99B Sinking Wreck + Converged K-99B 22-Zone & 4-Submarine Damage (`art/damage/submarines_v058/`)**:
   - **Rule: "90% recognizable naval hull, 10% realistic localized catastrophe." ZERO pineapple spikes, ZERO deck `rim` circle arrays, ZERO whole-hull sine-wave crumpling, ZERO flat-faceted resampled cylinders!**
   - Outputs in `art/damage/submarines_v058/out/` (exact same node contracts as `v057`, `<50,000` tris per mesh, smooth auto-normals 30°, full tangents, valid UVs, passing Blender 5.2 QA):
     - **`K99B_Wreck_TornHull_v058.glb`** (nodes: `TornFore`, `CrushFore`, `TornAft`, `CrushAft`, `Blowout`, `Spall`):
       - Cut directly from `dist/Undertow/models/K99B/K99B_Rev15_Undertow.glb` real hull/deck/sail/VLS/stern/propulsor/railgun geometry using Blender `bisect_plane`/`Boolean Exact`, keeping original Rev15 material names & UVs on all exterior surfaces.
       - Break cross-section (`8–15 m` deep readable naval cutaway): peeled anechoic tiles with red-oxide primer, `8–14` thick curved bent hull plates along welded seams (NO spiky triangles!), ballast tank webs, inner pressure hull + T-section circular ring frames (`~1.2 m` pitch), buckled transverse watertight bulkhead, bent decks, gravity-draped catenary pipes/cables, tilted fractured VLS tubes at the break, snapped railgun barrel segment + half-stowed barbette. High-readability interior materials (off-white bulkhead, zinc-green primer, yellow/red service piping, bare steel torn edges — NO glowing underwater Embers!).
       - **`CrushFore` / `CrushAft`** MUST have the **exact same topology & vertex count** as `TornFore` / `TornAft` (enabling smooth morph!) with localized `sin²(πu)` hydrostatic inter-frame dishing ("hungry horse" buckling between rigid ring frames) in 2–3 flooded bays + 1 collapsed 3–4 lobe compartment, keeping `65%–75%` of exterior silhouette and rigid stern propulsors/bow crisp and recognizable.
     - **`K99B_BattleDamage_v058.glb`** (exact same 23 zone node names as `v057`): eliminate the ~372 VLS cover spikes, catapult spike rows, and uniform cooler spikes; replace with realistic dented/blown-open hatches, bent rails, shattered panels, torn conduit bays, and chipped propulsor blades.
     - **`Murmur_BattleDamage_v058.glb`, `Scylla_BattleDamage_v058.glb`, `Warden_BattleDamage_v058.glb`, `Maelstrom_BattleDamage_v058.glb`** (exact same 8 node names each: 5 parts + 3 `_seal`): slice real submarine hull shells with smooth auto-normals, reduce breach edges from 26 spikes to 5–9 realistic curled steel hull plates with internal ring frames, preserve recognizable damaged sail silhouette and bent/chipped propeller blades.
   - Render multi-angle Blender proof sheets in `art/damage/submarines_v058/renders/` (including K-99B 100 m silhouette, 15 m double-hull cutaway close-up, `Torn` vs `Crush` side-by-side, K-99B VLS/zone close-up, and 4-submarine montage) for Antigravity visual inspection!

### 39.3 Track C — Unity `6000.3.28f1` `.nobp` Rebuild & 10 s Trailer PoC
- After `Unity 6000.3.28f1` (`8f082d2fe476`) installs, build an isolated `UndertowContent035` project, re-import Nuclear Option `0.35` Managed assemblies (`gameVersion = "0.35.0"`) and placeholder assets, verify minimal pack loading in `Blueprinter 2.2.0` with **zero Outdated Mods popup**, and rebuild `Undertow_0.11.0.nobp`.
- After `Core 0.0.58.0` passes full D3D11 + multiplayer QA and deploys/releases, build the isolated `Undertow.TrailerDirector` prototype and render a **10-second `1440p60` / `1080p60` MP4 proof-of-concept** of `Warden SLB-36` underwater `0.3x` breach → ignition → near-space PBV MIRV separation with frame-locked `48 kHz` audio sync for user review.

## Core 0.0.62 - Loadouts and underwater search

- The Angler and Skua hide blocked or empty donor rows in both LoadoutSelector and the Mission Editor AircraftOptions panel. Hardpoint sets, selectors and saved mounts retain their original one-to-one indices.
- Air-dropped LT-324 and LT-324G on both sides and BDF rocket payloads start in ExpandingSpiral. PALA RDT-22 and AShM-300T payloads start in SovietSerpentine. The M-map search button switches subsequent releases. Position feedback advances waypoints, avoids shallow coastal segments and restarts the pattern at lost contact.
- The spiral starts at 180 m and expands 480 m per turn without a radius cap. The snake starts 450 m ahead and sweeps a 1,200 m corridor with 520 m between legs. Underwater budgets are 16 km for LT-324, 20 km for LT-324G and 420 seconds after rocket payload entry, independent of rocket flight.

## Core 0.0.61 — Airborne ASW contract

- Aircraft LT-324 and LT-324G clear external stations for 0.50 s or heavy bays for 0.92 s. A forward LT-324G aim beyond 700 m enables glide until 85 m altitude, 180 m remaining or overshoot. The shared tail chute inflates in 0.45 s, settles at 14.5 m/s and −62°, and releases at sea level. Water entry brakes to 9.5 m/s, protects pullout for 2.2 s and accelerates to 23 m/s. Same-side airborne lightweight releases ignore one another throughout the run. Opposing interceptors and hulls remain physical targets.
- Water entry starts the 16/20 km distance and endurance budgets. Without a lock, airborne payloads search for 240 s and rocket payloads for 180 s. The omnidirectional seeker follows an expanding spiral to 1,100 m and pursues contacts while fuel lasts.
- AI patrols investigate acoustic cues up to 150 s old. Torpedo bearings guide localization until a course supports backtracking. A torpedo contact never becomes a confirmed submarine by itself. One crew covers a weak cue and up to two cover a high priority cue. Localization uses 8 s spacing in time, 1,600 m between ordinary drops and 1,250 m between active transmitters. Skua can descend to 48 m for MAD. Angler can lay buoys before dipping.
- One speculative lightweight per track requires a fresh, unambiguous non-wedge estimate within 1,600 m equivalent radius. A 180 s guard covers the releasing crew and nearby crews within 2 km of the datum. Player control always takes priority.
- Build and validate with tests/build-v061.ps1, tests/verify-v061.ps1 and tests/run-live-v061.ps1 -Run LT-324, LT-324G, angler, skua and pair in separate runs. Only verify-v061.ps1 -Release promotes the matching tested binary. The embedded assets and 0.11.0 bundle are reused unchanged.
