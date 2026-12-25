using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mirage;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>One Undertow torpedo (or strategic body) as a native Nuclear Option missile definition.</summary>
    internal sealed class TorpedoUnitSpec
    {
        internal readonly string Key, Model;
        /// <summary>Calibre radius and overall length, m.</summary>
        internal readonly float Radius, Length;
        /// <summary>
        /// Radar cross-section the stock air-defence radars see (docs/SPEC.md 9.4): 0 for anything that runs under
        /// water (it is never painted), positive for what flies (a rocket torpedo's booster, the SLB-36 and its bodies).
        /// </summary>
        internal readonly float RadarSize;
        internal MissileDefinition Definition;
        internal WeaponInfo FlightInfo, QuietInfo;
        internal bool StrategicAir { get { return RadarSize > 0f && Model.StartsWith("SLB-36", StringComparison.Ordinal); } }
        internal float AirValue { get { return StrategicAir ? (Model == "SLB-36" ? 60f : 35f) : 18f; } }
        internal TorpedoUnitSpec(string key, string model, float radius, float length)
            : this(key, model, radius, length, 0f) { }
        internal TorpedoUnitSpec(string key, string model, float radius, float length, float radarSize)
        { Key = key; Model = model; Radius = radius; Length = length; RadarSize = radarSize; }
    }

    /// <summary>
    /// Registers every Undertow torpedo as its own native <see cref="MissileDefinition"/> (docs/SPEC.md 8.3), cloned
    /// from an installed stock missile and stripped down to a physical body: no motors, fins, seeker, sounds,
    /// particles or donor model, a real rigidbody and a calibre-sized capsule collider, and a
    /// <see cref="Undertow.Stores.TorpedoEntity"/> that carries the torpedo's own model and is flown by Undertow.
    /// Being a genuine Missile it gets the stock map icon, tooltip, follow camera and network spawn without a new
    /// content pack.
    /// </summary>
    internal static class TorpedoUnitFactory
    {
        internal static readonly TorpedoUnitSpec[] All =
        {
            new TorpedoUnitSpec("UT_Torp_HT533", "HT-533", 0.27f, 6.0f),
            new TorpedoUnitSpec("UT_Torp_WH650", "WH-650", 0.33f, 8.2f),
            new TorpedoUnitSpec("UT_Torp_ST533", "ST-533", 0.27f, 6.0f),
            new TorpedoUnitSpec("UT_Torp_ST533G", "ST-533G", 0.27f, 6.0f),
            new TorpedoUnitSpec("UT_Torp_LT324", "LT-324", 0.17f, 2.8f),
            new TorpedoUnitSpec("UT_Torp_LT324G", "LT-324G", 0.17f, 2.8f),
            new TorpedoUnitSpec("UT_Torp_RDT22", "RDT-22", 0.27f, 6.30f, 0.6f),
            new TorpedoUnitSpec("UT_Torp_DCB200", "DCB-200", 0.20f, 1.2f),
            // 0.0.20 (docs/SPEC.md 9.2, 9.4): Scylla's rocket torpedo on its own body, and the four strategic bodies
            new TorpedoUnitSpec("UT_Torp_AShM300T", "AShM-300T", 0.27f, 6.12f, 0.6f),
            new TorpedoUnitSpec("UT_Strat_Poseidon", "Poseidon", 0.64f, 8.98f, 0f),
            new TorpedoUnitSpec("UT_Strat_SLB36", "SLB-36", 0.92f, 10.40f, 2.5f),
            new TorpedoUnitSpec("UT_Strat_SLB36_RV", "SLB-36/M", 0.24f, 1.65f, 0.8f),
            new TorpedoUnitSpec("UT_Strat_SLB36_Decoy", "SLB-36/E", 0.17f, 1.35f, 1.2f),
            // 0.0.28: the six countermeasures on native bodies (the stock map arrow, tooltip, red aim line and follow
            // camera); flown by their CountermeasureEntity with the collider off
            new TorpedoUnitSpec("UT_CM_NM2", "NM-2", 0.12f, 1.4f, 0f),
            new TorpedoUnitSpec("UT_CM_SD5", "SD-5", 0.14f, 2.2f, 0f),
            new TorpedoUnitSpec("UT_CM_TD1", "TD-1", 0.16f, 2.4f, 0f),
            new TorpedoUnitSpec("UT_CM_MD6", "MD-6", 0.16f, 2.6f, 0f),
            new TorpedoUnitSpec("UT_CM_ATT16", "ATT-16", 0.16f, 2.6f, 0f),
            new TorpedoUnitSpec("UT_CM_ATR10", "ATR-10", 0.11f, 1.8f, 0.25f),
            // Pass 3A-1: the depth-charge family on its own bodies (appended: earlier indices are fixed)
            new TorpedoUnitSpec("UT_Torp_DCB500", "DCB-500", 0.18f, 2.10f),
            new TorpedoUnitSpec("UT_Torp_DCB1500", "DCB-1500", 0.28f, 2.95f),
            new TorpedoUnitSpec("UT_Torp_DCBC6", "DCB-C6", 0.21f, 2.28f),
            new TorpedoUnitSpec("UT_Torp_DCBN15", "DCB-N15", 0.24f, 2.55f)
        };
        /// <summary>Stock missiles to clone, best first; any missile with a prefab will do after these.</summary>
        internal static readonly string[] Donors = { "AShM-300", "AShM1", "AGM-48", "AGM48" };
        internal const float BodyMass = 1500f;

        private static bool installed;
        private static FieldInfo motorsField, foldingFinsField, flightSoundField, seekerField, proxyFuseField,
            impactFuseField, blastYieldField, pierceDamageField, massField, infoField, finAreaField, dragCurveField;

        internal static void Install(Harmony harmony)
        {
            if (installed || harmony == null) return;
            MethodInfo afterLoad = AccessTools.Method(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes);
            if (afterLoad == null) throw new MissingMemberException("Encyclopedia.AfterLoad");
            motorsField = AccessTools.Field(typeof(Missile), "motors");
            foldingFinsField = AccessTools.Field(typeof(Missile), "foldingFins");
            flightSoundField = AccessTools.Field(typeof(Missile), "flightSound");
            seekerField = AccessTools.Field(typeof(Missile), "seeker");
            proxyFuseField = AccessTools.Field(typeof(Missile), "proxyFuse");
            impactFuseField = AccessTools.Field(typeof(Missile), "impactFuse");
            blastYieldField = AccessTools.Field(typeof(Missile), "blastYield");
            pierceDamageField = AccessTools.Field(typeof(Missile), "pierceDamage");
            massField = AccessTools.Field(typeof(Missile), "mass");
            infoField = AccessTools.Field(typeof(Missile), "info");
            finAreaField = AccessTools.Field(typeof(Missile), "finArea");
            dragCurveField = AccessTools.Field(typeof(Missile), "dragCurve");
            if (infoField == null || motorsField == null || foldingFinsField == null || blastYieldField == null)
                throw new MissingMemberException("Nuclear Option Missile contract has changed");
            var prefix = new HarmonyMethod(typeof(TorpedoUnitFactory), "Register");
            prefix.priority = Priority.Last;
            harmony.Patch(afterLoad, prefix);
            installed = true;
        }

        internal static TorpedoUnitSpec SpecFor(string model)
        {
            if (model == null) return null;
            for (int i = 0; i < All.Length; i++) if (All[i].Model == model) return All[i];
            return null;
        }

        internal static string KeyFor(string model)
        {
            TorpedoUnitSpec spec = SpecFor(model);
            return spec != null ? spec.Key : null;
        }

        /// <summary>Overall length of the model, m; 0 for one that is not a torpedo.</summary>
        internal static float LengthFor(string model)
        {
            TorpedoUnitSpec spec = SpecFor(model);
            return spec != null ? spec.Length : 0f;
        }

        internal static float RadiusFor(string model)
        {
            TorpedoUnitSpec spec = SpecFor(model);
            return spec != null ? spec.Radius : 0f;
        }

        /// <summary>The registered native definition, or null (offline, or before the encyclopedia has loaded).</summary>
        internal static MissileDefinition DefinitionFor(string model)
        {
            TorpedoUnitSpec spec = SpecFor(model);
            return spec != null && spec.Definition && spec.Definition.unitPrefab ? spec.Definition : null;
        }

        /// <summary>The native body's prefab of a model (its Missile is what the stock bomb sight reads), or null.</summary>
        internal static GameObject PrefabFor(string model)
        {
            MissileDefinition def = DefinitionFor(model);
            return def != null ? def.unitPrefab : null;
        }

        /// <summary>Core 0.0.32: the mass of an airborne depth charge, kg (the native bomb sight's massPerRound).</summary>
        public static float DepthChargeMassKg(string model)
        {
            switch (model)
            {
                case "DCB-200": return 200f;
                case "DCB-500": return 500f;
                case "DCB-1500": return 1500f;
                case "DCB-C6": return 520f;
                case "DCB-N15": return 850f;
                default: return 200f;
            }
        }

        /// <summary>Core 0.0.32: a depth charge's drag coefficient (its body's constant drag curve).</summary>
        public static float DepthChargeDragCoef(string model)
        {
            return 0.25f;
        }

        /// <summary>Core 0.0.32: a depth charge's reference (fin) area, m².</summary>
        public static float DepthChargeFinArea(string model)
        {
            switch (model)
            {
                case "DCB-200": return 0.08f;
                case "DCB-500": return 0.11f;
                case "DCB-1500": return 0.16f;
                case "DCB-C6": return 0.13f;
                case "DCB-N15": return 0.14f;
                default: return 0.08f;
            }
        }

        private static bool Named(MissileDefinition def, string want)
        {
            return def && (string.Equals(def.jsonKey, want, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(def.unitName, want, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(def.name, want, StringComparison.OrdinalIgnoreCase));
        }

        private static bool Usable(MissileDefinition def)
        {
            return def && def.unitPrefab && def.unitPrefab.GetComponent<Missile>() && !NuclearEffects.IsUndertow(def.jsonKey);
        }

        private static MissileDefinition Donor(List<MissileDefinition> missiles)
        {
            for (int d = 0; d < Donors.Length; d++)
                for (int i = 0; i < missiles.Count; i++)
                    if (Usable(missiles[i]) && Named(missiles[i], Donors[d])) return missiles[i];
            for (int i = 0; i < missiles.Count; i++)
                if (Usable(missiles[i])) return missiles[i];
            return null;
        }

        // The encyclopedia indexes the added definitions for lookup, saves and the network prefab table itself.
        private static bool SubmarineBossEnabled() {return System.IO.File.Exists(System.IO.Path.Combine(Boss.K99BManifest.Folder,Boss.K99BManifest.Glb));}
        private static void Register(Encyclopedia __instance)
        {
            try
            {
                if (!__instance || __instance.missiles == null) return;
                MissileDefinition donor = Donor(__instance.missiles);
                if (!donor) { UndertowPlugin.Log.LogWarning("Undertow: no stock missile to carry the torpedoes"); return; }
                bool boss = SubmarineBossEnabled();
                if(boss && !__instance.missiles.Exists(x=>x && x.jsonKey==Boss.K99BInterceptorDrone.Key))
                {
                    if(!Boss.K99BInterceptorDrone.Definition)
                        Boss.K99BInterceptorDrone.Definition=Build(new TorpedoUnitSpec(Boss.K99BInterceptorDrone.Key,"EO Interceptor",.55f,6.2f,.7f),donor);
                    __instance.missiles.Add(Boss.K99BInterceptorDrone.Definition);
                }
                foreach (TorpedoUnitSpec spec in All)
                {
                    MissileDefinition existing = __instance.missiles.Find(d => d && d.jsonKey == spec.Key);
                    if (existing) { spec.Definition = existing; continue; }
                    if (!spec.Definition || !spec.Definition.unitPrefab) spec.Definition = Build(spec, donor);
                    __instance.missiles.Add(spec.Definition);
                    UndertowPlugin.Log.LogInfo("Undertow: registered native body " + spec.Key + " (" + spec.Model + ") from " + donor.jsonKey);
                }
                // Append only. Never insert preview definitions between networked bodies.
                foreach (var entry in EncyclopediaCatalog.Weapons)
                {
                    if (!entry.Showcase || (!boss && entry.Key.StartsWith("UT_K99B_", StringComparison.Ordinal))) continue;
                    if (__instance.missiles.Exists(d => d && d.jsonKey == entry.Key)) continue;
                    if (entry.Model == "IRM-S2U") entry.BindIrm(StockIrm(__instance));
                    var preview = new TorpedoUnitSpec(entry.Key,entry.Model,entry.Width*.5f,entry.Length,entry.RadarSize);
                    __instance.missiles.Add(Build(preview,donor));
                }
            }
            catch (Exception e) { UndertowPlugin.Log.LogError("Undertow torpedo registration: " + e); }
        }

        static Missile StockIrm(Encyclopedia enc)
        {
            foreach (var def in enc.missiles)
            {
                if (!Usable(def)) continue;
                var missile = def.unitPrefab.GetComponent<Missile>();
                var info = missile.GetWeaponInfo();
                if (Named(def,"IRM-S2") || info && (info.shortName=="IRM-S2" || info.weaponName=="IRM-S2"))
                    return missile;
            }
            return null;
        }

        // Only the clone is writable. Keep one immutable pair per definition so a wet round
        // never changes a sibling still flying from the same launcher.
        internal static WeaponInfo CloneInfo(TorpedoUnitSpec spec, WeaponInfo source, bool flying,
            Func<WeaponInfo, WeaponInfo> clone)
        {
            WeaponInfo copy = clone(source);
            if (ReferenceEquals(copy, source)) throw new InvalidOperationException("Shared weapon info");
            bool air = flying && spec.RadarSize > 0f;
            copy.weaponName = copy.shortName = spec.Model;
            copy.blastDamage = !air ? 0f : spec.StrategicAir ? 2500f : spec.Model == "ATR-10" ? 550f : 650f;
            if (Undertow.Stores.DepthChargeShock.IsNuclearDepthBomb(spec.Model)) copy.strategic = false;
            copy.nuclear = (air && spec.StrategicAir) || Undertow.Stores.DepthChargeShock.IsNuclearDepthBomb(spec.Model);
            if (air) copy.pK = Math.Max(1f, copy.pK);
            if (AirStoreFittings.IsDepthCharge(spec.Model))
            {
                copy.bomb = true;
                copy.muzzleVelocity = 0f;
            }
            var entry = EncyclopediaCatalog.ByModel[spec.Model];
            copy.description = entry.DescEn;
            copy.massPerRound = entry.MassKg;
            copy.costPerRound = entry.CostMillions;
            copy.targetRequirements.maxRange = entry.RangeMetres;
            if (entry.Showcase)
            {
                copy.pK = copy.blastDamage = 0;
                copy.effectiveness = default(RoleIdentity);
                copy.weaponPrefab = null;
                copy.missile = false;
            }
            return copy;
        }

        private static WeaponInfo CopyAsset(WeaponInfo donor)
        {
            var copy = UnityEngine.Object.Instantiate(donor);
            copy.hideFlags = HideFlags.HideAndDontSave;
            return copy;
        }

        internal static void BindInfo(Missile missile, TorpedoUnitSpec spec, bool flying)
        {
            infoField.SetValue(missile, flying ? spec.FlightInfo : spec.QuietInfo);
        }

        private static MissileDefinition Build(TorpedoUnitSpec spec, MissileDefinition donor)
        {
            MissileDefinition def = UnitFactory.CloneDefinition<MissileDefinition>(spec.Key, donor);
            var entry = EncyclopediaCatalog.ByKey[spec.Key];
            def.description = entry.DescEn;
            def.length = entry.Length;
            def.width = entry.Width;
            def.height = entry.Height;
            def.mass = entry.MassKg;
            def.value = entry.CostMillions;
            def.spawnOffset = Vector3.up * entry.SpawnOffset;
            def.ShowInEncyclopedia = true;
            AccessTools.Field(typeof(UnitDefinition),"disabled").SetValue(def,false);
            AccessTools.Field(typeof(UnitDefinition),"isEventContent").SetValue(def,false);
            def.unitName = spec.Model;
            def.code = spec.Model;
            def.radarSize = spec.RadarSize;
            def.visibleRange = spec.RadarSize > 0f ? 4000f : 400f;
            def.mapIconSize = donor.mapIconSize > 0f ? donor.mapIconSize : 16f;
            GameObject prefab = def.unitPrefab;
            Strip(prefab);
            Missile missile = prefab.GetComponent<Missile>();
            missile.unitName = spec.Model;
            missile.maxRadius = spec.Length * 0.5f;
            // Physical yield is independent of the air-defence signature (including decoys).
            bool nuclearDepth = Undertow.Stores.DepthChargeShock.IsNuclearDepthBomb(spec.Model);
            bool nuclear = Undertow.Stores.StrategicTrajectory.IsNuclear(spec.Model) || nuclearDepth;
            float yieldKt = nuclearDepth ? Undertow.Stores.DepthChargeShock.NuclearYieldKt : Undertow.Stores.StrategicTrajectory.YieldKilotons(spec.Model);
            bool charge = AirStoreFittings.IsDepthCharge(spec.Model);
            WeaponInfo donorInfo = infoField.GetValue(missile) as WeaponInfo;
            if (!donorInfo) throw new InvalidOperationException("No WeaponInfo on " + donor.jsonKey);
            spec.QuietInfo = CloneInfo(spec, donorInfo, false, CopyAsset);
            spec.QuietInfo.name = spec.Key + "_Quiet";
            if (spec.RadarSize > 0f)
            {
                spec.FlightInfo = CloneInfo(spec, donorInfo, true, CopyAsset);
                spec.FlightInfo.name = spec.Key + "_WeaponInfo";
            }
            missile.RCS = spec.RadarSize;
            BindInfo(missile, spec, spec.RadarSize > 0f);
            Set(motorsField, missile, Array.CreateInstance(motorsField.FieldType.GetElementType(), 0));
            Set(foldingFinsField, missile, Array.CreateInstance(foldingFinsField.FieldType.GetElementType(), 0));
            Set(flightSoundField, missile, null);
            Set(seekerField, missile, null);
            Set(proxyFuseField, missile, null);
            Set(impactFuseField, missile, false);
            Set(blastYieldField, missile, entry.Showcase ? 0f : nuclear ? yieldKt * 1e6f : 0f);
            Set(pierceDamageField, missile, 0f);
            Set(massField, missile, entry.MassKg);
            if (charge)
            {
                // Core 0.0.32: the body the bomb sight reads (GetDragCoef / GetFinArea) is the depth charge's own
                Set(finAreaField, missile, DepthChargeFinArea(spec.Model));
                Set(dragCurveField, missile, AnimationCurve.Constant(0f, 1f, DepthChargeDragCoef(spec.Model)));
            }
            missile.boosterIsAttached = false;

            Rigidbody rb = prefab.GetComponent<Rigidbody>() ?? prefab.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = false;
            rb.detectCollisions = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.linearDamping = 0f;
            rb.angularDamping = 0f;
            rb.mass = entry.MassKg;

            CapsuleCollider body = prefab.AddComponent<CapsuleCollider>();
            body.enabled = false;
            body.direction = 2;
            body.radius = spec.Radius;
            body.height = spec.Length;
            body.center = Vector3.zero;
            body.isTrigger = false;

            if (entry.Showcase)
            {
                rb.isKinematic = true;
                prefab.AddComponent<EncyclopediaShowcase>();
                return def;
            }
            if(spec.Key==Boss.K99BInterceptorDrone.Key)
            {
                prefab.AddComponent<Boss.K99BInterceptorDrone>();
                return def;
            }
            Undertow.Stores.TorpedoEntity entity = prefab.AddComponent<Undertow.Stores.TorpedoEntity>();
            entity.ModelKey = spec.Model;
            return def;
        }

        private static void Set(FieldInfo field, object target, object value)
        {
            if (field == null) return;
            try { field.SetValue(target, value); }
            catch (Exception) { }
        }

        private static bool Networked(GameObject go)
        {
            return go.GetComponentsInChildren<NetworkIdentity>(true).Length > 0 ||
                go.GetComponentsInChildren<NetworkBehaviour>(true).Length > 0 ||
                go.GetComponentsInChildren<Missile>(true).Length > 0;
        }

        /// <summary>Everything the donor showed, sounded, sought or flew with goes; its networking stays.</summary>
        private static void Strip(GameObject prefab)
        {
            var doomed = new List<GameObject>();
            foreach (Transform child in prefab.transform)
                if (!Networked(child.gameObject)) doomed.Add(child.gameObject);
            for (int i = 0; i < doomed.Count; i++) UnityEngine.Object.DestroyImmediate(doomed[i]);
            Remove<VLSBooster>(prefab);
            Remove<MissileSeeker>(prefab);
            Remove<ParticleSystem>(prefab);
            Remove<TrailRenderer>(prefab);
            Remove<LineRenderer>(prefab);
            Remove<Renderer>(prefab);
            Remove<MeshFilter>(prefab);
            Remove<AudioSource>(prefab);
            Remove<Light>(prefab);
            Remove<LODGroup>(prefab);
            Remove<Collider>(prefab);
        }

        private static void Remove<T>(GameObject prefab) where T : Component
        {
            foreach (T item in prefab.GetComponentsInChildren<T>(true))
            {
                try { UnityEngine.Object.DestroyImmediate(item); }
                catch (Exception) { }
            }
        }
    }
}
