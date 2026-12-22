using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// The strategic weapons' detonations (docs/SPEC.md 9.4) through Nuclear Option's own nuclear warhead: its air,
    /// water-surface and underwater effect prefabs (mushroom cloud, flash, vapour, decal, thunder) are taken from the
    /// stock missile with the largest yield, and the <c>Shockwave</c> inside them is given the owner and the yield so
    /// the game handles surface effects. Submerged hulls receive one server-side event instead of per-part damage.
    /// Poseidon retains its original direct blast and <see cref="PoseidonTsunamiEffect"/>.
    /// </summary>
    internal static class NuclearEffects
    {
        private static GameObject airFx, surfaceFx, underwaterFx;
        private static float stockYield;
        private static bool searched;
        internal static int Detonations, Tsunamis, HullsStruck, ShockwaveFallbacks, ShoreStruck;

        /// <summary>A stock effect drawn <paramref name="scale"/> times its own size, its particles scaled with it.</summary>
        private static void ScaleEffect(GameObject effect, float scale)
        {
            effect.transform.localScale = Vector3.one * scale;
            foreach (ParticleSystem ps in effect.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (!ps) continue;
                ParticleSystem.MainModule psMain = ps.main;
                psMain.scalingMode = ParticleSystemScalingMode.Hierarchy;
            }
        }

        /// <summary>Radius inside which a hull is destroyed outright, m: 120 m × the cube root of the yield in kilotons.</summary>
        internal static float LethalRadiusMetres(float yieldKilotons)
        {
            return 120f * Mathf.Pow(Mathf.Max(0f, yieldKilotons), 1f / 3f);
        }

        private const float BlastRadiusFactor = 3.5f;

        internal static float BlastDamageRadiusMetres(float yieldKilotons)
        {
            return BlastRadiusFactor * LethalRadiusMetres(yieldKilotons);
        }

        internal static float NuclearBlastDamageAt(float distanceM, float yieldKilotons)
        {
            if (!(distanceM >= 0f) || !(yieldKilotons > 0f) || float.IsInfinity(yieldKilotons)) return 0f;
            float r = LethalRadiusMetres(yieldKilotons);
            if (distanceM <= r) return 25000f;
            if (distanceM >= BlastRadiusFactor * r) return 0f;
            // Normalize inverse square to meet the plateau and reach zero at the outer edge.
            float ratio = r / distanceM;
            const float edge = 1f / (BlastRadiusFactor * BlastRadiusFactor);
            return Mathf.Max(0f, 25000f * (ratio * ratio - edge) / (1f - edge));
        }

        internal static bool WaterAtImpact(bool ready, float depth, float terrainY, float sea)
        {
            if (!float.IsNaN(terrainY) && terrainY >= sea - .5f) return false;
            if (ready && !float.IsNaN(depth) && !float.IsInfinity(depth)) return depth > .5f;
            return terrainY < sea - .5f;
        }

        private static bool IsOverWater(Vector3 localPos, float sea, out float terrainY)
        {
            terrainY = float.NaN;
            // Match BathymetryBuilder: find the ground below bridges and other static props.
            Vector3 top = new Vector3(localPos.x, sea + 10000f, localPos.z);
            foreach (RaycastHit hit in Physics.RaycastAll(top, Vector3.down, 20000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                if (float.IsNaN(terrainY) || hit.point.y < terrainY) terrainY = hit.point.y;
            bool ready = Ocean.WaterColumn.Ready;
            return WaterAtImpact(ready, ready ? Ocean.WaterColumn.DepthAtLocal(localPos) : 0f, terrainY, sea);
        }

        internal static float BurstHeight(float y, float sea, bool atSea, float terrainY)
        {
            if (atSea) return sea;
            return !float.IsNaN(terrainY) && y < terrainY + 2f ? terrainY + 2f : y;
        }

        /// <summary>
        /// How much larger the stock effect is drawn for a yield (pure): the cube root of the yield over the stock
        /// prefab's own (its blastYield, kg of TNT, or kt when small; 250 kt when unknown), held to 0.65-2.2.
        /// 150 kt and 2000 kt differ by about 2.4 times in radius.
        /// </summary>
        internal static float VisualScaleForYield(float yieldKilotons, float stockYieldKg)
        {
            float stockYieldKt = stockYieldKg <= 0f ? 250f : stockYieldKg > 1000f ? stockYieldKg * 1e-6f : Mathf.Max(1f, stockYieldKg);
            if (!(stockYieldKt > 0f)) stockYieldKt = 250f;
            return Mathf.Clamp(Mathf.Pow(Mathf.Max(1f, yieldKilotons) / stockYieldKt, 1f / 3f), 0.65f, 2.2f);
        }

        private static GameObject FirstOf(GameObject a, GameObject b, GameObject c)
        {
            if (a) return a;
            if (b) return b;
            return c ? c : null;
        }

        internal static void WarmCache()
        {
            if (searched && airFx) return;
            var enc = Encyclopedia.i;
            if (enc != null && enc.missiles != null && enc.missiles.Count > 0) Cache();
        }

        private static void Cache()
        {
            if (searched && (airFx || surfaceFx || underwaterFx)) return;
            searched = true;
            try
            {
                FieldInfo warheadField = AccessTools.Field(typeof(Missile), "warhead");
                FieldInfo yieldField = AccessTools.Field(typeof(Missile), "blastYield");
                if (warheadField == null || yieldField == null) return;
                Type wh = warheadField.FieldType;
                FieldInfo air = AccessTools.Field(wh, "airEffect"), water = AccessTools.Field(wh, "waterSurfaceEffect"),
                    under = AccessTools.Field(wh, "underwaterEffect");
                var candidates = new List<Missile>();
                Encyclopedia enc = Encyclopedia.i;
                if (enc != null && enc.missiles != null)
                    foreach (MissileDefinition def in enc.missiles)
                        if (def && def.unitPrefab) { Missile m = def.unitPrefab.GetComponent<Missile>(); if (m) candidates.Add(m); }
                if (candidates.Count == 0)
                    foreach (Missile m in Resources.FindObjectsOfTypeAll<Missile>()) if (m) candidates.Add(m);
                Missile best = null;
                float bestYield = 200f;
                foreach (Missile m in candidates)
                {
                    // our own bodies carry a nuclear yield too (TorpedoUnitFactory), but not the stock effects
                    if (!m || m.GetComponent<Undertow.Stores.TorpedoEntity>()) continue;
                    float y;
                    try { y = (float)yieldField.GetValue(m); }
                    catch (Exception) { continue; }
                    if (y <= bestYield) continue;
                    object w = warheadField.GetValue(m);
                    if (w == null || air == null || !(air.GetValue(w) as GameObject)) continue;
                    bestYield = y;
                    best = m;
                }
                if (!best) return;
                object warhead = warheadField.GetValue(best);
                airFx = air != null ? air.GetValue(warhead) as GameObject : null;
                surfaceFx = water != null ? water.GetValue(warhead) as GameObject : null;
                underwaterFx = under != null ? under.GetValue(warhead) as GameObject : null;
                stockYield = bestYield;
                if (UndertowPlugin.Log != null)
                    UndertowPlugin.Log.LogInfo("Undertow: nuclear effects from " + best.name + " (" + (bestYield * 1e-6f).ToString("0.###") + " kt stock)");
            }
            catch (Exception ex) { Warn(ex); }
        }

        /// <summary>Whether this peer runs the server (hull damage is applied there only).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool ServerActive()
        {
            try
            {
                if (!NetworkManagerNuclearOption.IsLoaded) return true;
                NetworkManagerNuclearOption net = NetworkManagerNuclearOption.i;
                return net != null && net.Server != null && net.Server.Active;
            }
            catch (Exception ex) { Warn(ex); return false; }
        }

        internal static void DetonateNuclear(Vector3 localPos, PersistentID ownerID, float yieldKilotons, bool underwaterTsunami)
        {
            DetonateNuclear(localPos, ownerID, yieldKilotons, underwaterTsunami, ServerActive());
        }

        /// <summary>
        /// A nuclear detonation at <paramref name="localPos"/> (Unity space). Under or on the sea it bursts at the
        /// surface; above it, where it is (an air burst, or the salvage of an intercepted warhead).
        /// </summary>
        internal static void DetonateNuclear(Vector3 localPos, PersistentID ownerID, float yieldKilotons, bool underwaterTsunami, bool serverDamage)
        {
            Detonations++;
            float sea = Datum.origin ? Datum.LocalSeaY : 0f;
            float terrainY = float.NaN;
            bool atSea = false;
            try { atSea = IsOverWater(localPos, sea, out terrainY) && localPos.y <= sea + 30f; }
            catch (Exception ex) { Warn(ex); }
            Vector3 at = new Vector3(localPos.x, BurstHeight(localPos.y, sea, atSea, terrainY), localPos.z);
            Transform parent = Datum.origin;
            try
            {
                Cache();
                bool suppress = Coalesce(at, yieldKilotons);
                // one stock effect, the one for where it goes off: under the sea, on it, or in the air
                GameObject prefab;
                if (atSea && localPos.y < sea - 5f) prefab = FirstOf(underwaterFx, surfaceFx, airFx);
                else if (atSea) prefab = FirstOf(surfaceFx, airFx, null);
                else prefab = airFx;
                GameObject main = null;
                if (prefab)
                {
                    main = UnityEngine.Object.Instantiate(prefab, parent);
                    main.transform.SetPositionAndRotation(at, Quaternion.identity);
                    UnityEngine.Object.Destroy(main, 90f);
                    // every overpressure wave in it carries the owner and this weapon's own yield
                    Shockwave[] waves = main.GetComponentsInChildren<Shockwave>(true);
                    foreach (Shockwave wave in waves)
                        if (wave) { SubmarineShock.Manage(wave, suppress); wave.SetOwner(ownerID, yieldKilotons); }
                    // and the effect is drawn at this yield's size, not the stock warhead's
                    float vScale = VisualScaleForYield(yieldKilotons, stockYield);
                    ScaleEffect(main, vScale);
                    // an underwater (or surface) prefab without its own overpressure wave: the air burst's goes off
                    // with it, so the game's own shockwave and its thunder are never missing, and never doubled
                    if (waves.Length == 0 && airFx && prefab != airFx)
                    {
                        GameObject wavefx = UnityEngine.Object.Instantiate(airFx, parent);
                        wavefx.transform.SetPositionAndRotation(at, Quaternion.identity);
                        UnityEngine.Object.Destroy(wavefx, 90f);
                        ScaleEffect(wavefx, vScale);
                        foreach (Shockwave w in wavefx.GetComponentsInChildren<Shockwave>(true))
                            if (w) { SubmarineShock.Manage(w, suppress); w.SetOwner(ownerID, yieldKilotons); }
                        ShockwaveFallbacks++;
                    }
                }
                if (!main) OrdnanceEffects.MegaPlume(at, Mathf.Clamp(Mathf.Pow(yieldKilotons, 1f / 3f), 3f, 14f));
            }
            catch (Exception ex) { Warn(ex); }
            try
            {
                if (underwaterTsunami && atSea) PoseidonTsunamiEffect.Spawn(new Vector3(at.x, sea, at.z), ownerID, yieldKilotons, serverDamage);
                else if (atSea) OrdnanceEffects.MegaPlume(new Vector3(at.x, sea, at.z), Mathf.Clamp(.6f * Mathf.Pow(yieldKilotons, 1f / 3f), 2f, 8f));
            }
            catch (Exception ex) { Warn(ex); }
            // Managed waves suppress native submarine contacts at every depth.
            if (serverDamage) StrikeBlastUnits(atSea ? localPos : at, ownerID, yieldKilotons, underwaterTsunami);
        }

        internal static int Coalesced;
        private struct Recent
        {
            public Vector3 Position;
            public float Time, Yield;
            public Transform Origin;
        }
        private static readonly List<Recent> recent = new List<Recent>();

        internal static bool ShouldSuppressOverlappingShockwave(float distance, float age, float previousKt, float kt)
        {
            return age >= 0 && age <= 6f && distance <= 900f && previousKt >= .8f * kt;
        }

        private static bool Coalesce(Vector3 at, float kt)
        {
            Vector3 pos = at - Datum.originPosition;
            float now = Time.time;
            for (int i = recent.Count - 1; i >= 0; --i)
            {
                Recent r = recent[i];
                float age = now - r.Time;
                if (r.Origin != Datum.origin || age > 6 || age < 0) recent.RemoveAt(i);
                else if (ShouldSuppressOverlappingShockwave(Vector3.Distance(r.Position, pos), age, r.Yield, kt))
                {
                    Coalesced++;
                    return true;
                }
            }
            // Only a primary has a sweep to share. Do not chain suppression across a map.
            recent.Add(new Recent { Position = pos, Time = now, Yield = kt, Origin = Datum.origin });
            return false;
        }

        internal sealed class BlastWaveDamageRunner<T>
        {
            private struct Target { public T Value; public float Distance; public int Order; }
            private readonly List<Target> targets = new List<Target>();
            private int next, part, count;
            internal void Add(T value, float distance)
            {
                targets.Add(new Target { Value = value, Distance = distance, Order = targets.Count });
            }
            internal void Sort()
            {
                targets.Sort((a,b) => a.Distance == b.Distance ? a.Order.CompareTo(b.Order) : a.Distance.CompareTo(b.Distance));
            }
            internal bool Advance(float elapsed, ref int units, ref int parts, Func<T,bool> alive,
                Func<T,int> begin, Action<int> strike)
            {
                float front = Mathf.Max(250f, elapsed * 500f);
                while (next < targets.Count && units > 0 && parts > 0)
                {
                    Target t = targets[next];
                    if (t.Distance > front) break;
                    if (alive(t.Value))
                    {
                        --units;
                        if (part == 0) count = begin(t.Value);
                        while (part < count && parts > 0)
                        {
                            --parts;
                            strike(part++);
                        }
                        if (part < count) break;
                    }
                    ++next;
                    part = 0;
                }
                return next == targets.Count;
            }
        }

        private sealed class Blast
        {
            internal readonly BlastWaveDamageRunner<Unit> Runner = new BlastWaveDamageRunner<Unit>();
            internal readonly Transform Origin = Datum.origin;
            internal readonly float Start = Time.time;
            internal Vector3 Position;
            internal float Kt;
            internal PersistentID Owner;
            internal bool Underwater;
            private readonly List<UnitPart> parts = new List<UnitPart>();
            private Vector3 At { get { return Position + Datum.originPosition; } }

            internal int Begin(Unit unit)
            {
                parts.Clear();
                try
                {
                    Ship ship = unit as Ship;
                    var boat = Platform.SubmarineRegistry.PlatformOf(ship);
                    if (SubmarineShock.Submerged(boat, Underwater))
                    {
                        SubmarineShock.Deliver(boat, At, Kt, Owner);
                        return 0;
                    }
                    if (ship && ship.parts != null) parts.AddRange(ship.parts);
                    else
                    {
                        var registered = unit.GetAllParts();
                        if (registered != null) parts.AddRange(registered);
                    }
                    if (parts.Count == 0)
                        foreach (UnitPart candidate in unit.GetComponentsInChildren<UnitPart>(true))
                            if (candidate && candidate.parentUnit == unit) parts.Add(candidate);
                    if (ship) HullsStruck++;
                    Building building = unit as Building;
                    if (building) building.RegisterRecentExplosion(At.ToGlobalPosition(), Kt);
                }
                catch (Exception ex) { Warn(ex); }
                return parts.Count;
            }

            internal void Strike(int index)
            {
                try
                {
                    UnitPart part = parts[index];
                    if (!part || part.IsDetached() || part.hitPoints <= 0f) return;
                    float damage = NuclearBlastDamageAt(Vector3.Distance(part.transform.position, At), Kt);
                    if (damage > 0f) part.TakeDamage(0f, damage, 1f, 0f, damage, Owner);
                }
                catch (Exception ex) { Warn(ex); }
            }
        }

        private static readonly List<Blast> blasts = new List<Blast>();
        private static int frame = -1, unitsLeft, partsLeft;
        private static bool advancing;
        private static void StrikeBlastUnits(Vector3 at, PersistentID ownerID, float kt, bool underwater)
        {
            if (UnitRegistry.allUnits == null || !(kt > 0)) return;
            float radius = BlastDamageRadiusMetres(kt);
            var blast = new Blast { Position = at - Datum.originPosition, Owner = ownerID, Kt = kt, Underwater = underwater };
            foreach (Unit unit in UnitRegistry.allUnits)
            {
                if (!unit || unit.disabled || unit is Missile) continue;
                float distance = Vector3.Distance(unit.transform.position, at);
                if (distance <= radius) blast.Runner.Add(unit, distance);
            }
            blast.Runner.Sort();
            blasts.Add(blast);
            TickBlasts();
        }

        internal static void TickBlasts()
        {
            // A part callback can detonate a second weapon. Resume it on the next tick.
            if (advancing || blasts.Count == 0) return;
            if (frame != Time.frameCount)
            {
                frame = Time.frameCount;
                unitsLeft = 6;
                partsLeft = 36;
            }
            advancing = true;
            Platform.DepthProtection.BeginUnderwaterWeapon();
            try
            {
                for (int i = blasts.Count - 1; i >= 0; --i)
                {
                    Blast b = blasts[i];
                    if (b.Origin != Datum.origin || b.Runner.Advance(Time.time - b.Start, ref unitsLeft, ref partsLeft,
                        u => u && !u.disabled, b.Begin, b.Strike)) blasts.RemoveAt(i);
                }
            }
            finally
            {
                advancing = false;
                Platform.DepthProtection.EndUnderwaterWeapon();
            }
        }

        private static bool warned;
        private static void Warn(Exception ex)
        {
            if (warned) return;
            warned = true;
            if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow nuclear effects: " + ex.Message);
        }
    }

    /// <summary>
    /// The 2 Mt Poseidon's sea (docs/SPEC.md 9.4): no painted dome, but the game's own underwater plume and a real
    /// wave. Its crest races out from 120 m to 6.5 km in 48 s, falling from 48 m to 10 m, drawn by
    /// <see cref="TsunamiWaveVisual"/> on the crest's own radius and height (a curling bore of sea water, spray off its
    /// crest, the boil at its foot and a foam apron behind), with surf plumes where it breaks on hulls, the shore and
    /// shoal water; on the server everything it passes over is struck once: surface ships are
    /// surged, heaved and rolled (boats deeper than 35 m ride it out underneath), and what stands on the shore below
    /// the run-up (35 m inside 2.5 km, 12 m at the edge) is swept and damaged. The numbers are pure and checked offline.
    /// </summary>
    public sealed class PoseidonTsunamiEffect : MonoBehaviour
    {
        internal const float Seconds = 48f;
        internal const float StartRadius = 120f, EndRadius = 6500f;
        internal const float StartCrest = 48f, EndCrest = 10f;
        /// <summary>The struck band reaches this far either side of the crest's travel in one frame, m.</summary>
        internal const float BandHalfWidth = 140f;
        /// <summary>A hull deeper than this under the sea rides the wave out underneath, m.</summary>
        internal const float SubmergedSafeDepthM = 35f;
        internal const float MaxRunupMetres = 35f, MinRunupMetres = 12f;
        /// <summary>The full run-up holds out to this distance, m.</summary>
        internal const float FullRunupRadius = 2500f;
        internal const float ShipDamageNear = 18000f, ShipDamageFar = 1400f;
        internal const float ShoreDamageNear = 16000f, ShoreDamageFar = 1200f;
        internal const float SurgeNearMps = 14f, SurgeFarMps = 3.5f;
        /// <summary>A coastal aircraft is caught only on the ground or this slow, m/s.</summary>
        internal const float AircraftCaughtBelowMps = 65f;

        private readonly HashSet<Unit> struckUnits = new HashSet<Unit>();
        private PersistentID ownerID;
        private bool serverDamage;
        private float age, prevRadius, nextFoam, scale = 1f;
        private int foamCycle;
        private TsunamiWaveVisual visual;

        /// <summary>How often the advancing ring is sounded for shoal water to break on, s, and at how many points.</summary>
        internal const float SurfSampleSeconds = .45f;
        internal const int SurfSamples = 12;
        /// <summary>Water shallower than this (and not dry land) breaks into surf as the crest passes, m.</summary>
        internal const float SurfMaxDepthM = 18f, SurfMinDepthM = .2f;

        /// <summary>The size of the crashing surf where the crest strikes a hull or the shore (pure).</summary>
        internal static float ImpactPlumeScale(float crest)
        {
            return Mathf.Clamp(crest * .14f, 2.2f, 6.0f);
        }

        /// <summary>The size of a breaker on shoal water (pure): taller than the impact surf.</summary>
        internal static float ShoreSurfScale(float crest)
        {
            return Mathf.Clamp(crest * .18f, 2.6f, 7.5f);
        }

        /// <summary>Whether the sea this deep breaks into surf (pure): shoal water under 18 m, not dry land.</summary>
        internal static bool BreaksAsSurf(float depthM)
        {
            return depthM < SurfMaxDepthM && depthM > SurfMinDepthM;
        }

        internal int StruckCount { get { return struckUnits.Count; } }

        /// <summary>The crest's radius at <paramref name="t"/> s (pure): fast at first, easing out; 120 m to 6500 m over 48 s.</summary>
        internal static float WaveRadiusAt(float t)
        {
            float u = Mathf.Clamp01(t / Seconds);
            float eased = 1f - Mathf.Pow(1f - u, 1.6f);
            return Mathf.Lerp(StartRadius, EndRadius, eased);
        }

        /// <summary>The crest's height at <paramref name="t"/> s (pure): 48 m falling smoothly to 10 m.</summary>
        internal static float CrestHeightAt(float t)
        {
            float u = Mathf.Clamp01(t / Seconds);
            return Mathf.Lerp(StartCrest, EndCrest, Mathf.Pow(u, .7f));
        }

        /// <summary>How far out the wave has come, 0 at the start radius to 1 at the end (pure).</summary>
        private static float Reach(float radiusM)
        {
            return Mathf.Clamp01((radiusM - StartRadius) / (EndRadius - StartRadius));
        }

        /// <summary>The falling-off of the wave's force with distance (pure): steep near the burst, flattening out.</summary>
        private static float Decay(float radiusM)
        {
            float f = Reach(radiusM);
            return 1f - (1f - f) * (1f - f);
        }

        /// <summary>
        /// How high above the sea the wave runs up the shore at a distance (pure): 35 m out to 2.5 km, easing down to
        /// 12 m at 6.5 km, nothing beyond.
        /// </summary>
        internal static float RunupElevationAt(float radiusM)
        {
            if (radiusM > EndRadius) return 0f;
            if (radiusM <= FullRunupRadius) return MaxRunupMetres;
            float u = Mathf.Clamp01((radiusM - FullRunupRadius) / (EndRadius - FullRunupRadius));
            return Mathf.Lerp(MaxRunupMetres, MinRunupMetres, u * u * (3f - 2f * u));
        }

        /// <summary>
        /// The impact damage a hull takes as the crest passes (pure): 18000 near the burst to 1400 at the edge, less
        /// the deeper it is (to 30 % at 35 m); nothing deeper than 35 m or past 6.5 km.
        /// </summary>
        internal static float ShipDamageAt(float radiusM, float depthBelowSeaM)
        {
            if (radiusM > EndRadius || depthBelowSeaM > SubmergedSafeDepthM) return 0f;
            float damage = Mathf.Lerp(ShipDamageNear, ShipDamageFar, Decay(radiusM));
            return damage * (1f - Mathf.Clamp01(depthBelowSeaM / SubmergedSafeDepthM) * 0.7f);
        }

        /// <summary>
        /// The impact damage on the shore (pure): 16000 near the burst to 1200 at the edge, falling to 45 % at the top of
        /// the run-up; nothing above the run-up or past 6.5 km.
        /// </summary>
        internal static float ShoreDamageAt(float radiusM, float altitudeAboveSeaM)
        {
            float runup = RunupElevationAt(radiusM);
            if (radiusM > EndRadius || altitudeAboveSeaM > runup) return 0f;
            float damage = Mathf.Lerp(ShoreDamageNear, ShoreDamageFar, Decay(radiusM));
            return damage * (1f - 0.55f * Mathf.Clamp01(Mathf.Max(0f, altitudeAboveSeaM) / Mathf.Max(1f, runup)));
        }

        /// <summary>The outward surge the crest gives what it strikes, m/s (pure): 14 near the burst to 3.5 at 6.5 km, 0 beyond.</summary>
        internal static float ShipImpulseSpeed(float radiusM)
        {
            if (radiusM > EndRadius) return 0f;
            return Mathf.Lerp(SurgeNearMps, SurgeFarMps, Decay(radiusM));
        }

        /// <summary>Whether a unit at horizontal distance <paramref name="d"/> lies in this frame's band of the crest's travel (pure).</summary>
        internal static bool InBand(float d, float prevRadius, float currRadius)
        {
            return d >= prevRadius - BandHalfWidth && d <= currRadius + BandHalfWidth;
        }

        /// <summary>The wave without an owner (no attributed damage); kept for older callers.</summary>
        internal static PoseidonTsunamiEffect Spawn(Vector3 surface, float yieldKilotons)
        {
            return Spawn(surface, default(PersistentID), yieldKilotons, NuclearEffects.ServerActive());
        }

        internal static PoseidonTsunamiEffect Spawn(Vector3 surface, PersistentID ownerID, float yieldKilotons, bool serverDamage)
        {
            NuclearEffects.Tsunamis++;
            var go = new GameObject("UT_PoseidonTsunami");
            go.transform.SetParent(Datum.origin, true);
            go.transform.position = surface;
            var fx = go.AddComponent<PoseidonTsunamiEffect>();
            fx.scale = Mathf.Clamp(Mathf.Pow(Mathf.Max(1f, yieldKilotons) / 2000f, 1f / 3f), .4f, 1.5f);
            fx.ownerID = ownerID;
            fx.serverDamage = serverDamage;
            fx.prevRadius = 0f;
            Destroy(go, Seconds + 5f);
            // the wave itself, on the crest's radius and height from its first frame
            try { fx.visual = TsunamiWaveVisual.Attach(go.transform, WaveRadiusAt(0f) * fx.scale, CrestHeightAt(0f) * fx.scale, fx.scale); }
            catch (Exception ex) { Warn(ex); }
            // the spray columns at the burst itself, over the game's own underwater plume
            OrdnanceEffects.MegaPlume(surface, 14f * fx.scale);
            for (int i = 0; i < 6; i++)
            {
                float a = i * 60f * Mathf.Deg2Rad;
                OrdnanceEffects.MegaPlume(surface + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * 90f * fx.scale, 9f * fx.scale);
            }
            return fx;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || age > Seconds) return;
            age += dt;
            float t = Mathf.Min(age, Seconds);
            float currRadius = WaveRadiusAt(t) * scale;
            float crest = CrestHeightAt(t) * scale;
            Breakers(currRadius, crest, t);
            if (serverDamage && UnitRegistry.allUnits != null)
            {
                // Core 0.0.31: the map's buildings are gathered once, on the first host sweep tick
                if (buildingSweep == null) buildingSweep = TsunamiBuildingSweep.Create();
                Sweep(prevRadius, currRadius, crest);
            }
            prevRadius = currRadius;
        }

        /// <summary>The map's own decorative buildings (MapBuilding, not units) under the run-up (Core 0.0.31).</summary>
        private TsunamiBuildingSweep buildingSweep;

        /// <summary>
        /// The wave drawn where the crest is this frame, and every 0.45 s the advancing ring sounded at 12 points: where
        /// it runs into shoal water (under 18 m, not dry land) the sea breaks into towering surf.
        /// </summary>
        private void Breakers(float radius, float crest, float t)
        {
            if (visual)
            {
                try { visual.UpdateWave(radius, crest, t, scale); }
                catch (Exception ex) { Warn(ex); }
            }
            if (t < nextFoam) return;
            nextFoam = t + SurfSampleSeconds;
            if (!Ocean.WaterColumn.Ready) return;
            Vector3 centre = transform.position;
            float sea = Datum.origin ? Datum.LocalSeaY : centre.y;
            Camera eye = Camera.main;
            Vector3 view = eye ? eye.transform.position : centre;
            float surf = ShoreSurfScale(crest);
            // turned half a step and a little more every round, so the whole ring is sounded
            float turn = (.5f * (foamCycle & 1) + .137f * foamCycle) / SurfSamples;
            for (int i = 0; i < SurfSamples; i++)
            {
                float a = (i / (float)SurfSamples + turn) * Mathf.PI * 2f;
                Vector3 at = new Vector3(centre.x + Mathf.Sin(a) * radius, sea, centre.z + Mathf.Cos(a) * radius);
                // only what can be seen: the far side of a 6 km ring is left to the imagination
                if ((at - view).sqrMagnitude > 14000f * 14000f) continue;
                GlobalPosition gp = GlobalPositionExtensions.ToGlobalPosition(at);
                float depth = Ocean.WaterColumn.DepthAt(gp.x, gp.z);
                if (BreaksAsSurf(depth)) OrdnanceEffects.MegaPlume(at, surf);
            }
            foamCycle++;
        }

        /// <summary>Everything the crest passed over this frame is struck, once.</summary>
        private void Sweep(float prevR, float currR, float crest)
        {
            Vector3 centre = transform.position;
            float sea = Datum.origin ? Datum.LocalSeaY : centre.y;
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; i < units.Count; i++)
            {
                Unit unit = units[i];
                if (!unit || unit.disabled || !unit.gameObject.activeInHierarchy || struckUnits.Contains(unit)) continue;
                bool ship = unit is Ship;
                // Core 0.0.31: Scenery units too (bridges, terminals, landmarks)
                if (!ship && !(unit is GroundVehicle) && !(unit is Building) && !(unit is Aircraft) && !(unit is Scenery)) continue;
                Vector3 p = unit.transform.position;
                float dx = p.x - centre.x, dz = p.z - centre.z;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (!InBand(d, prevR, currR)) continue;
                Vector3 radial = d > 1f ? new Vector3(dx / d, 0f, dz / d) : Vector3.forward;
                float dn = d / Mathf.Max(.01f, scale);
                try
                {
                    if (ship) StrikeShip(unit, p, sea, radial, dn, crest);
                    else StrikeShore(unit, p, sea, radial, dn, crest);
                }
                catch (Exception ex) { Warn(ex); }
            }
            // Core 0.0.31: city blocks, terminals, apartments and harbour structures (MapBuilding, not in allUnits)
            if (buildingSweep == null) buildingSweep = TsunamiBuildingSweep.Create();
            try { buildingSweep.Sweep(centre, sea, prevR, currR, crest, scale, ownerID); }
            catch (Exception ex) { Warn(ex); }
        }

        private void StrikeShip(Unit unit, Vector3 p, float sea, Vector3 radial, float d, float crest)
        {
            float depthBelowSea = sea - p.y;
            // a boat deep enough lets the wave go over it
            if (depthBelowSea > SubmergedSafeDepthM) return;
            struckUnits.Add(unit);
            // the crest crashing over the hull
            OrdnanceEffects.MegaPlume(new Vector3(p.x, sea, p.z), ImpactPlumeScale(crest));
            Rigidbody rb = unit.rb;
            if (rb && !rb.isKinematic)
            {
                float surge = ShipImpulseSpeed(d);
                rb.AddForce(radial * surge * 0.45f + Vector3.up * Mathf.Clamp(crest * 0.14f, 1f, 5f), ForceMode.VelocityChange);
                // the near side is lifted first: it pitches, rolls or goes over away from the burst
                float heel = Mathf.Clamp(crest * 0.012f, 0.08f, 0.45f) * Mathf.Clamp(Mathf.Sqrt(2.0e6f / Mathf.Max(1e5f, rb.mass)), 0.35f, 1.6f);
                rb.AddTorque(Vector3.Cross(Vector3.up, radial) * heel, ForceMode.VelocityChange);
            }
            float dmg = ShipDamageAt(d, Mathf.Max(0f, depthBelowSea));
            NuclearEffects.HullsStruck++;
            if (dmg <= 0f) return;
            Platform.DepthProtection.BeginUnderwaterWeapon();
            try { DamageParts(unit, dmg); }
            finally { Platform.DepthProtection.EndUnderwaterWeapon(); }
        }

        private void StrikeShore(Unit unit, Vector3 p, float sea, Vector3 radial, float d, float crest)
        {
            float altAboveSea = p.y - sea;
            float runup = RunupElevationAt(d);
            if (altAboveSea > runup) return;
            Rigidbody rb = unit.rb;
            // an aircraft is caught on the ground or taxiing along the coast, not in flight
            if (unit is Aircraft && rb && rb.linearVelocity.magnitude >= AircraftCaughtBelowMps) return;
            struckUnits.Add(unit);
            // the surf breaking over it where it stands
            if (!(unit is Aircraft)) OrdnanceEffects.MegaPlume(new Vector3(p.x, Mathf.Max(sea, p.y), p.z), ImpactPlumeScale(crest));
            if (rb && !rb.isKinematic)
                rb.AddForce(radial * ShipImpulseSpeed(d) * 0.6f + Vector3.up * 1.2f, ForceMode.VelocityChange);
            float dmg = ShoreDamageAt(d, altAboveSea);
            NuclearEffects.ShoreStruck++;
            if (dmg > 0f) DamageParts(unit, dmg);
            // a bridge, terminal or landmark goes down with every part struck (DamageParts walks GetAllParts)
            if (unit is Scenery) TsunamiBuildingSweep.SceneryStruck++;
        }

        private void DamageParts(Unit unit, float dmg)
        {
            Ship ship = unit as Ship;
            if (ship && ship.parts != null)
            {
                foreach (UnitPart part in ship.parts) Damage(part, dmg);
                return;
            }
            List<UnitPart> parts = unit.GetAllParts();
            if (parts == null) return;
            for (int i = 0; i < parts.Count; i++) Damage(parts[i], dmg);
        }

        private void Damage(UnitPart part, float dmg)
        {
            if (!part || part.IsDetached() || part.hitPoints <= 0f) return;
            try { part.TakeDamage(0f, dmg, 0.5f, 0f, dmg, ownerID); }
            catch (Exception ex) { Warn(ex); }
        }

        private static bool warned;
        private static void Warn(Exception ex)
        {
            if (warned) return;
            warned = true;
            if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow tsunami: " + ex.Message);
        }
    }
}
