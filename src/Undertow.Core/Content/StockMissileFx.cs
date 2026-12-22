using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Undertow.Content
{
    internal enum StockFxProfile { RocketTorpedo, BallisticPiledriver, RocketPod }

    /// <summary>Read-only references to a stock prefab. Never spawn a donor unit or run its motor scripts.</summary>
    internal sealed class StockMissileFx
    {
        private static readonly Dictionary<StockFxProfile, StockMissileFx> donors = new Dictionary<StockFxProfile, StockMissileFx>();
        private static readonly string[] rockets = { "AShM-300", "AShM1", "Tusko-B", "AGM-68", "AGM-48" };
        private static readonly string[] podRockets = {
            "Rocket_MLRS1", "MLRS Rocket", "Rocket2", "Rocket1", "Kingpin", "Lynchpin", "Lynx", "AGR-", "70mm rocket", "RocketPod"
        };
        private static bool warned;
        private GameObject prefab;
        private ParticleSystem[] flames;
        private TrailEmitter[] trails;
        private AudioSource[] sounds;
        private AudioSource startup;
        private Light[] lights;
        private bool preferred;
        internal string DonorName { get; private set; }
        internal bool Complete { get { return preferred; } }
        internal int LightCount { get { return lights == null ? 0 : Array.FindAll(lights, l => l).Length; } }

        // Prioritise a named Piledriver and its first motor. Among conventional
        // donors choose complete effects before using the name as a tie breaker.
        internal static int DonorScore(StockFxProfile profile, int rank, bool first, int quality)
        {
            if (profile == StockFxProfile.BallisticPiledriver)
                return (rank == 0 ? 40 : 0) + (first ? 20 : 0) + quality;
            if (profile == StockFxProfile.RocketPod)
                return quality * 32 - rank * 2 + (first ? 1 : 0);
            return quality * 10 + (rockets.Length - rank) * 2 + (first ? 0 : 1);
        }

        internal static int CandidateRank(StockFxProfile profile, string name)
        {
            if (String.IsNullOrEmpty(name)) return -1;
            if (profile == StockFxProfile.BallisticPiledriver)
            {
                // Includes Piledriver TBM, TBM (HE) and TBM (20kt).
                if (Contains(name, "Piledriver") || Contains(name, "\u64bc\u5730\u8005")) return 0;
                return Contains(name, "BallisticMissile") ? 1 : -1;
            }
            if (profile == StockFxProfile.RocketPod)
            {
                for (int i = 0; i < podRockets.Length; i++)
                    if (Contains(name, podRockets[i])) return i;
                return String.Equals(name, "AGR", StringComparison.OrdinalIgnoreCase) ? 7 : -1;
            }
            if (Contains(name, "AShM-300T")) return -1;
            for (int i = 0; i < rockets.Length; i++)
                if (Contains(name, rockets[i])) return i;
            return -1;
        }

        private static bool Contains(string text, string key)
        {
            return text.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void Warn(Exception ex)
        {
            if (warned || UndertowPlugin.Log == null) return;
            warned = true;
            UndertowPlugin.Log.LogWarning("Undertow stock propulsion effects: " + ex.Message);
        }

        private static T Read<T>(object owner, string name) where T : class
        {
            if (owner == null) return null;
            var field = AccessTools.Field(owner.GetType(), name);
            return field == null ? null : field.GetValue(owner) as T;
        }

        private static bool Any<T>(T[] array) where T : Object
        {
            return array != null && Array.Exists(array, delegate(T item) { return item != null; });
        }

        private static void Search(IEnumerable<MissileDefinition> definitions, StockFxProfile profile,
            ref StockMissileFx best, ref int bestScore)
        {
            if (definitions == null) return;
            foreach (MissileDefinition definition in definitions)
            {
                if (!definition || !definition.unitPrefab) continue;
                try
                {
                    GameObject root = definition.unitPrefab;
                    Missile missile = root.GetComponentInChildren<Missile>(true);
                    WeaponInfo info = Read<WeaponInfo>(missile, "info");
                    int rank = Int32.MaxValue;
                    foreach (string key in new[] { definition.unitName, definition.jsonKey, definition.name, root.name, definition.code,
                        info ? info.name : null, info ? info.weaponName : null, info ? info.shortName : null })
                    {
                        int r = CandidateRank(profile, key);
                        if (r >= 0) rank = Math.Min(rank, r);
                    }
                    if (rank == Int32.MaxValue) continue;
                    Array motors = Read<Array>(missile, "motors");
                    object first = motors != null && motors.Length > 0 ? motors.GetValue(0) : null;
                    VLSBooster booster = root.GetComponentInChildren<VLSBooster>(true);
                    bool heavy = profile == StockFxProfile.BallisticPiledriver;
                    // Some small rockets keep emitters directly on the prefab.
                    var sources = new List<object> { first, booster };
                    if (profile == StockFxProfile.RocketPod)
                    {
                        if (motors != null) for (int i = 1; i < motors.Length; i++) sources.Add(motors.GetValue(i));
                        sources.Add(root);
                    }
                    foreach (object motor in sources)
                    {
                        if (motor == null || (motor is VLSBooster && !booster)) continue;
                        var fx = new StockMissileFx { prefab = root };
                        if (motor != (object)root)
                        {
                            fx.flames = Read<ParticleSystem[]>(motor, "particleSystems");
                            fx.sounds = Read<AudioSource[]>(motor, "audioSources");
                            fx.lights = Read<Light[]>(motor, "lights");
                            fx.trails = Read<TrailEmitter[]>(motor, "trailEmitters");
                            if (motor == first) fx.startup = Read<AudioSource>(motor, "startupSource");
                        }
                        if (profile == StockFxProfile.RocketPod)
                        {
                            if (!Any(fx.flames)) fx.flames = root.GetComponentsInChildren<ParticleSystem>(true);
                            if (!Any(fx.trails)) fx.trails = root.GetComponentsInChildren<TrailEmitter>(true);
                            if (fx.sounds == null || !Array.Exists(fx.sounds, s => s && s.clip))
                                fx.sounds = root.GetComponentsInChildren<AudioSource>(true);
                        }
                        bool audio = fx.sounds != null && Array.Exists(fx.sounds, s => s && s.clip);
                        int quality = (audio ? 4 : 0) + (Any(fx.flames) ? 3 : 0) + (Any(fx.trails) ? 2 : 0);
                        if (quality == 0) continue;
                        fx.DonorName = definition.unitName + " / " + root.name + (motor is VLSBooster ? " VLSBooster" : " motor");
                        fx.preferred = quality == 9 && (!heavy || (rank == 0 && motor == first));
                        int score = DonorScore(profile, rank, motor == first, quality);
                        if (score > bestScore) { bestScore = score; best = fx; }
                    }
                }
                catch (Exception ex) { Warn(ex); }
            }
        }

        internal static StockMissileFx ResolveDonor(StockFxProfile profile)
        {
            StockMissileFx found;
            if (donors.TryGetValue(profile, out found) && found.prefab) return found;
            found = null;
            int score = Int32.MinValue;
            try
            {
                var enc = GameEncyclopedia.Current;
                if (enc) Search(enc.missiles, profile, ref found, ref score);
            }
            catch (Exception ex) { Warn(ex); }
            if (found == null || !found.preferred)
            {
                try { Search(Resources.FindObjectsOfTypeAll<MissileDefinition>(), profile, ref found, ref score); }
                catch (Exception ex) { Warn(ex); }
            }
            if (found == null && profile == StockFxProfile.RocketPod)
                return ResolveDonor(StockFxProfile.RocketTorpedo);
            if (found != null)
            {
                donors[profile] = found;
                if (found.LightCount == 0 && UndertowPlugin.Log != null)
                    UndertowPlugin.Log.LogInfo("Undertow stock FX donor " + found.DonorName + " has no motor lights");
            }
            return found;
        }

        private static AudioSource CopySound(Transform pivot, AudioSource source, bool oneShot)
        {
            if (!source || !source.clip) return null;
            AudioSource sound = pivot.gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            sound.clip = source.clip;
            sound.outputAudioMixerGroup = source.outputAudioMixerGroup;
            sound.loop = !oneShot && source.loop;
            sound.pitch = source.pitch;
            sound.volume = source.volume;
            sound.spatialBlend = source.spatialBlend;
            sound.dopplerLevel = source.dopplerLevel;
            sound.spread = source.spread;
            sound.minDistance = source.minDistance;
            sound.maxDistance = source.maxDistance;
            sound.rolloffMode = source.rolloffMode;
            if (source.rolloffMode == AudioRolloffMode.Custom)
                sound.SetCustomCurve(AudioSourceCurveType.CustomRolloff, source.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
            return sound;
        }

        // Clone only a visual node under an inactive parent. Discard children and behaviours before activation.
        // In particular a TrailEmitter's rb and emitTransform belong to the original missile.
        private T CloneNode<T>(Transform pivot, T source) where T : Component
        {
            if (source.GetComponent<Unit>() || source.GetComponent<Rigidbody>() || source.GetComponent<VLSBooster>())
                throw new InvalidOperationException("Effect shares a gameplay root: " + source.name);
            T copy = Object.Instantiate(source, pivot, false);
            GameObject node = copy.gameObject;
            try
            {
                node.SetActive(false);
                Transform t = node.transform;
                for (int i = t.childCount - 1; i >= 0; --i) Object.DestroyImmediate(t.GetChild(i).gameObject);
                foreach (Component c in node.GetComponents<Component>())
                {
                    if (!c || c == copy || c is Transform || (copy is ParticleSystem && c is ParticleSystemRenderer)) continue;
                    Object.DestroyImmediate(c);
                }
                // A component dependency may have prevented removal. Keep such a node inactive.
                if (node.GetComponent<MonoBehaviour>()) throw new InvalidOperationException("Unexpected script on " + source.name);
                t.localPosition = Vector3.zero;
                t.localRotation = Quaternion.Inverse(prefab.transform.rotation) * source.transform.rotation;
                node.SetActive(true);
                return copy;
            }
            catch { Object.Destroy(node); throw; }
        }

        private ParticleSystem Particles(Transform pivot, ParticleSystem source, bool smoke, float spacing)
        {
            var ps = CloneNode(pivot, source);
            ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            if (renderer) renderer.enabled = true;
            var main = ps.main;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.None;
            if (smoke || main.simulationSpace != ParticleSystemSimulationSpace.Local) OrdnanceEffects.UseSeaFrame(ps);
            if (spacing > 0f)
            {
                // The stock script emits one segment per distance travelled. Unity can do this directly
                // on both network bodies and transform-driven props, without borrowing a rigidbody.
                main.loop = true;
                var emission = ps.emission;
                emission.enabled = true;
                emission.rateOverTime = 0f;
                emission.rateOverDistance = 1f / Mathf.Max(.25f, spacing);
            }
            return ps;
        }

        private static bool SmokeNode(Component node)
        {
            return Contains(node.name, "trail") || Contains(node.name, "smoke") || Contains(node.name, "contrail");
        }

        internal void Attach(MissileTrail target, Transform pivot)
        {
            var seen = new HashSet<ParticleSystem>();
            if (!target.VisualOnly && sounds != null)
                foreach (AudioSource s in sounds)
                    if (s && s != startup) Try(delegate { target.AddSound(CopySound(pivot, s, false)); });
            if (!target.VisualOnly && startup) Try(delegate { target.AddSound(CopySound(pivot, startup, true)); });
            if (lights != null)
                foreach (Light light in lights)
                    if (light) Try(delegate { target.AddLight(CloneNode(pivot, light)); });
            if (trails != null)
                foreach (TrailEmitter trail in trails)
                {
                    if (!trail) continue;
                    Try(delegate {
                        ParticleSystem cloud = Read<ParticleSystem>(trail, "trailSystem");
                        if (!cloud || !seen.Add(cloud)) return;
                        var length = AccessTools.Field(typeof(TrailEmitter), "segmentLength");
                        float step = length == null ? 0f : (float)length.GetValue(trail);
                        target.AddParticles(Particles(pivot, cloud, true, step > 0f ? step : 3f), true);
                    });
                }
            if (flames != null)
                foreach (ParticleSystem root in flames)
                {
                    if (!root) continue;
                    foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>(true))
                        if (seen.Add(ps)) Try(delegate {
                            bool smoke = SmokeNode(ps);
                            target.AddParticles(Particles(pivot, ps, smoke, 0f), smoke);
                        });
                }
            if (target.HasSmoke) return;
            foreach (ParticleSystem ps in prefab.GetComponentsInChildren<ParticleSystem>(true))
                if (SmokeNode(ps) && seen.Add(ps))
                    Try(delegate { target.AddParticles(Particles(pivot, ps, true, 0f), true); });
            foreach (TrailRenderer renderer in prefab.GetComponentsInChildren<TrailRenderer>(true))
                Try(delegate { target.AddRibbon(CloneNode(pivot, renderer)); });
        }

        private static void Try(Action copy)
        {
            try { copy(); }
            catch (Exception ex) { Warn(ex); }
        }

        internal static ParticleSystem Burnout(StockFxProfile profile, Transform parent, Vector3 at, float rate)
        {
            StockMissileFx fx = ResolveDonor(profile);
            if (fx != null && fx.trails != null)
                foreach (TrailEmitter emitter in fx.trails)
                {
                    if (!emitter) continue;
                    var pivot = new GameObject("UT_Burnout");
                    pivot.SetActive(false);
                    pivot.transform.SetParent(parent, false);
                    pivot.transform.localPosition = at;
                    try
                    {
                        var source = Read<ParticleSystem>(emitter, "trailSystem");
                        if (source)
                        {
                            var ps = fx.Particles(pivot.transform, source, true, 1f);
                            var emission = ps.emission;
                            emission.rateOverDistance = 0f;
                            emission.rateOverTime = rate;
                            pivot.SetActive(true);
                            return ps;
                        }
                    }
                    catch (Exception ex) { Warn(ex); }
                    Object.Destroy(pivot);
                }
            return StoreWake.Emitter(parent, "missile_smoke", at, 1.5f, 2.4f, rate);
        }
    }
}
