// Undertow - what moves on the pack's aircraft that the stock code does not move for us.

using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// Most of what moves on our aircraft is moved by the game itself: the prefab builder
    /// (unity/com.undertow.tools/Editor/AircraftPrefabBuilder.cs) hangs our wheels, landing gear, rotor head, control
    /// surfaces, doors and folding pieces on the donor's own mechanisms. Two things are left for this component, which
    /// is put on every aircraft of ours when it starts:
    ///
    /// The rotor's blur. Our rotor (the object UT_MainRotor, turned by the donor's rotor shaft) has rigid blades; at
    /// speed they are hidden and a faint disc with a smear for each blade is shown in their place.
    ///
    /// Fans. Every object named UT_Spin_... is turned about its own forward axis: a tail fan with the rotor, engine
    /// fans with the engines.
    /// </summary>
    public class AircraftMotion : MonoBehaviour
    {
        private const string OurPrefix = "UT_", RotorName = "UT_MainRotor", BladeMark = "_Blade", SpinPrefix = "UT_Spin_";
        /// <summary>Rotor speeds, degrees a second: where the blades give way to the disc, and where they come back.</summary>
        private const float BlurOn = 700f, BlurOff = 480f;
        /// <summary>The fastest a fan is shown turning, degrees a second (faster only flickers from frame to frame).</summary>
        private const float FanTop = 470f;

        private class Fan
        {
            public Transform Pivot;
            public Quaternion Rest;
            public float Angle;
            public bool WithRotor;
            public IEngine Engine;
        }

        private static bool failed;
        private static Material discMaterial;
        private static bool discMaterialSought;

        private Aircraft aircraft;
        private float nextLook;
        private int looks;
        private bool searching = true;

        private Transform rotor;
        private readonly List<Renderer> blades = new List<Renderer>();
        private readonly List<float> bladeAzimuths = new List<float>();
        private readonly List<RotorBlade> anglerBlades = new List<RotorBlade>();
        private static readonly FieldInfo NativeBlades = AccessTools.Field(typeof(RotorShaft), "rotors");
        private static readonly FieldInfo FullBladeLength = AccessTools.Field(typeof(SwashRotor), "originalLength");
        private UnitPart mainRotorPart;
        private bool rotorFailed;
        private GameObject disc;
        private float lastAzimuth, rotorRate;
        private bool haveAzimuth, blurred;
        private readonly List<Fan> fans = new List<Fan>();
        private readonly FlightGearMotion gearVisual = new FlightGearMotion();
        public float WheelFold(string station) { return gearVisual.Position(station); }
        private bool badgeSettled;
        private float nextBadge;
        private static ConfigEntry<KeyboardShortcut> cabinDoorKey;
        private Transform cabinDoor;
        private CabinDoorSlide doorSlide;
        private sealed class RotorBlade
        {
            internal SwashRotor Native;
            internal SwashRotor Paired;
            internal UnitPart Shaft;
            internal Transform Model;
            internal float FullLength, PairedLength;
            internal bool Missing;
        }
        public bool CabinDoorAvailable { get { return cabinDoor != null && doorSlide != null; } }

        /// <summary>Operate this aircraft's rescue door. An older pack without travel markers keeps the door fixed.</summary>
        public bool ToggleCabinDoor()
        {
            if (!CabinDoorAvailable) return false;
            doorSlide.WantOpen = !doorSlide.WantOpen;
            return true;
        }

        internal static void BindCabinDoorKey(ConfigFile config)
        {
            cabinDoorKey = config.Bind("Aircraft keys", "AnglerCabinDoor", new KeyboardShortcut(KeyCode.K, KeyCode.LeftAlt),
                "Toggle the Angler's rescue cabin door on models with an opening doorway.");
        }

        /// <summary>The rotor's speed as last measured, degrees a second (for tests).</summary>
        public float RotorRate { get { return rotorRate; } }
        /// <summary>True while the blades are hidden and the disc is shown (for tests).</summary>
        public bool Blurred { get { return blurred; } }
        public int FanCount { get { return fans.Count; } }

        // design.json uses [station aft, starboard, height], origin [10.4,0,2.27].
        // The frozen UT_Engine_L/R mesh rims are at station 11.2, behind the rotating fans.
        public static void SkuaNozzleLocalPositions(out Vector3 leftNozzle, out Vector3 rightNozzle)
        {
            leftNozzle = new Vector3(-3.5f, .63f, -.8f);
            rightNozzle = new Vector3(3.5f, .63f, -.8f);
        }

        internal static void FixSkuaEngines(Transform root)
        {
            // Medusa's gas generators have no direct outlets. Swivel distributes their
            // thrust over four JetNozzles. Keep that calculation, retire only the pivots.
            foreach (DuctedThrustSystem duct in root.GetComponentsInChildren<DuctedThrustSystem>(true))
            {
                duct.angle = 0f;
                AccessTools.Field(typeof(DuctedThrustSystem), "minSpeedForForward").SetValue(duct, 0f);
                // swivelLimit is also a divisor in the stock flight controller.
                FieldInfo pivots = AccessTools.Field(typeof(DuctedThrustSystem), "swivelTransforms");
                pivots.SetValue(duct, Array.CreateInstance(pivots.FieldType.GetElementType(), 0));
            }
            foreach (Turbojet jet in root.GetComponentsInChildren<Turbojet>(true))
            {
                AccessTools.Field(typeof(Turbojet), "thrustVectoringMaxAirspeed").SetValue(jet, 0f);
                AccessTools.Field(typeof(Turbojet), "thrustVectoring").SetValue(jet, Vector3.zero);
                AccessTools.Field(typeof(Turbojet), "nozzleAngles").SetValue(jet, Vector3.zero);
                AccessTools.Field(typeof(Turbojet), "vectoringTransforms").SetValue(jet, new Transform[0]);
            }

            Vector3 left, right;
            SkuaNozzleLocalPositions(out left, out right);
            foreach (JetNozzle nozzle in root.GetComponentsInChildren<JetNozzle>(true))
            {
                Transform outlet = nozzle.transform;
                Transform thrust = (Transform)AccessTools.Field(typeof(JetNozzle), "thrustTransform").GetValue(nozzle);
                if (!thrust || !thrust.IsChildOf(outlet)) continue;
                bool port = root.InverseTransformPoint(outlet.position).x < 0f;
                // FL/RL and FR/RR carry thrustAudio on the outlet. Moving that whole
                // hierarchy keeps the audio, glow and any afterburner children together.
                outlet.SetPositionAndRotation(root.TransformPoint(port ? left : right), root.rotation);
                thrust.localPosition = Vector3.zero;
                thrust.localRotation = Quaternion.identity; // force along +Z, exhaust along -Z
                foreach (ParticleSystem particles in thrust.GetComponentsInChildren<ParticleSystem>(true))
                {
                    // Both heat_haze and backblast have donor offsets (including a lateral RL offset).
                    particles.transform.localPosition = Vector3.zero;
                    particles.transform.rotation = root.rotation * Quaternion.Euler(0f, 180f, 0f);
                }
                AccessTools.Field(typeof(JetNozzle), "vectorTransforms").SetValue(nozzle, new Transform[0]);
                AccessTools.Field(typeof(JetNozzle), "pitchThrust").SetValue(nozzle, 0f);
                AccessTools.Field(typeof(JetNozzle), "rollThrust").SetValue(nozzle, 0f);
            }
        }

        // The donor also commands 45 degrees below its minimum forward speed.
        // Axis 1 at full travel is straight ahead. Leave Swivel's thrust split running.
        private static bool ChooseNozzleMode(Aircraft ___aircraft, ControlInputs ___inputs)
        {
            if (!___aircraft || !___aircraft.definition || ___aircraft.definition.jsonKey != "UT_Skua") return true;
            if (___inputs != null) ___inputs.customAxis1 = 1f;
            return false;
        }

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod postfix = new HarmonyMethod(typeof(AircraftMotion), "Started_Postfix");
            int patched = 0;
            foreach (string name in new[] { "OnStartClient", "OnStartServer" })
            {
                MethodInfo m = AccessTools.Method(typeof(Aircraft), name, Type.EmptyTypes);
                if (m == null) continue;
                harmony.Patch(m, null, postfix);
                patched++;
            }
            if (patched == 0) throw new MissingMethodException("Aircraft.OnStartClient() / OnStartServer()");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(UnitPart), "SpawnFragments"), null,
                new HarmonyMethod(typeof(AircraftMotion), "Fragments_Postfix"));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetCockpitRenderers"),
                postfix: new HarmonyMethod(typeof(CockpitInteriorSkin), "CockpitVisibility"));
            AirStoreFittings.Install(harmony);
            harmony.Patch(AccessTools.Method(typeof(DuctedThrustSystem), "ChooseOperatingMode"),
                prefix: new HarmonyMethod(typeof(AircraftMotion), "ChooseNozzleMode"));
        }

        private static void Fragments_Postfix(UnitPart __instance)
        {
            var look = __instance.GetComponent<AirframePartLook>();
            if (look) look.NativeFragments();
        }

        // ReSharper disable once InconsistentNaming
        private static readonly FieldInfo VaporEmitters=AccessTools.Field(typeof(VaporEffect),"emitters");
        internal static bool CondensationName(string name)
        {
            return name!=null && (name.IndexOf("vapor",StringComparison.OrdinalIgnoreCase)>=0 ||
                name.IndexOf("vapour",StringComparison.OrdinalIgnoreCase)>=0 ||
                name.IndexOf("vortex",StringComparison.OrdinalIgnoreCase)>=0 ||
                name.IndexOf("contrail",StringComparison.OrdinalIgnoreCase)>=0 ||
                name.IndexOf("condens",StringComparison.OrdinalIgnoreCase)>=0);
        }
        static void SilenceVapor(ParticleSystem ps)
        {
            if(!ps) return;
            var main=ps.main;main.playOnAwake=false;
            var emission=ps.emission;emission.enabled=false;
            if(ps.gameObject.activeInHierarchy) ps.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
            var r=ps.GetComponent<ParticleSystemRenderer>();
            if(r) r.forceRenderingOff=true;
        }
        internal static void StripSkuaVapor(GameObject root)
        {
            // Explicit Emit bypasses emission.enabled. Retire the driver and all of its
            // referenced systems, including generically named emitters outside its subtree.
            foreach(var effect in root.GetComponentsInChildren<VaporEffect>(true))
            {
                effect.enabled=false;
                var emitters=VaporEmitters==null?null:VaporEmitters.GetValue(effect) as VaporEmitter[];
                if(emitters==null) continue;
                foreach(var e in emitters)
                    if(e!=null && e.particles && e.particles.transform.IsChildOf(root.transform)) SilenceVapor(e.particles);
                VaporEmitters.SetValue(effect,new VaporEmitter[0]);
            }
            foreach(var ps in root.GetComponentsInChildren<ParticleSystem>(true))
                for(var t=ps.transform;t && t!=root.transform;t=t.parent)
                    if(CondensationName(t.name)) {SilenceVapor(ps);break;}
        }

        private static void Started_Postfix(Aircraft __instance)
        {
            try
            {
                if (__instance == null || __instance.definition == null) return;
                string key = __instance.definition.jsonKey;
                if (key == "UT_Skua") {StripSkuaVapor(__instance.gameObject);FixSkuaEngines(__instance.transform);}
                if(key=="UT_Angler")
                {
                    if(!__instance.GetComponent<AnglerCrewClearance>())
                        __instance.gameObject.AddComponent<AnglerCrewClearance>().Bind(__instance);
                    foreach(var turbine in __instance.GetComponentsInChildren<TurbineEngine>(true))
                        if(turbine.aircraft==__instance)
                            AccessTools.Method(typeof(TurbineEngine),"EvaluateMaxPower").Invoke(turbine,null);
                }
                AirStoreFittings.Ensure(__instance,key);
                AircraftDamageVisual.Ensure(__instance, key);
                AircraftUnits.CleanDonorTailLights(__instance);
                BuoyLauncherRig.Ensure(__instance);
                if (failed) return;
                if (key == null || !key.StartsWith(OurPrefix, StringComparison.Ordinal) || __instance.GetComponent<AircraftMotion>() != null) return;
                __instance.gameObject.AddComponent<AircraftMotion>().aircraft = __instance;
                // (the live cockpit displays of an interior of our own: Content/CockpitDisplays.cs)
                if (__instance.GetComponent<CockpitDisplays>() == null) __instance.gameObject.AddComponent<CockpitDisplays>().aircraft = __instance;
                if (key == "UT_Angler" || key == "UT_Skua") CockpitInteriorSkin.Ensure(__instance);
            }
            catch (Exception ex)
            {
                failed = true;
                UndertowPlugin.Log.LogError("Undertow: the moving pieces of our aircraft could not be set up (rotors stay sharp, fans still): " + ex);
            }
        }

        private void Update()
        {
            if (failed || aircraft == null) return;
            try
            {
                if (!badgeSettled && Time.time >= nextBadge)
                {
                    // the paint's badge places wait for the aircraft to have a side, then take that faction's badge
                    nextBadge = Time.time + 0.5f;
                    var sections=aircraft.GetComponent<AircraftDamageVisual>();
                    badgeSettled = FactionBadge.Apply(aircraft.transform,sections?sections.BadgeSockets:null);
                }
                if (searching && Time.time >= nextLook) Look();
                else if (!searching && rotor == null && fans.Count == 0 && cabinDoor == null && gearVisual.Count==0 && badgeSettled) enabled = false;
                if (rotor != null) TurnRotor();
                if (fans.Count > 0) TurnFans();
                if (cabinDoor != null)
                {
                    Aircraft local;
                    if (Time.timeScale > 0f && cabinDoorKey != null && cabinDoorKey.Value.IsDown() && !Helm.HelmStation.Typing()
                        && GameManager.GetLocalAircraft(out local) && local == aircraft)
                        ToggleCabinDoor();
                    cabinDoor.localPosition = doorSlide.Step(Time.deltaTime);
                }
            }
            catch (Exception ex)
            {
                failed = true;
                UndertowPlugin.Log.LogError("Undertow: the moving pieces of our aircraft stopped (rotors stay sharp, fans still): " + ex);
            }
        }

        // ---------------------------------------------------------------- finding our pieces
        /// <summary>
        /// The game takes an aircraft's parts out from under its root while it sets the aircraft up, so the pieces are
        /// looked for under the root and under every part, a few times over the first seconds.
        /// </summary>
        private void Look()
        {
            nextLook = Time.time + 0.5f;
            looks++;
            HashSet<Transform> seen = new HashSet<Transform>();
            Collect(aircraft.transform, seen);
            if (aircraft.partLookup != null)
                for (int i = 0; i < aircraft.partLookup.Count; i++)
                    if (aircraft.partLookup[i] != null) Collect(aircraft.partLookup[i].transform, seen);
            if (looks >= 8)
            {
                searching = false;
                if (rotor != null || fans.Count > 0)
                    UndertowPlugin.Log.LogInfo("Undertow: " + aircraft.definition.jsonKey + " moving pieces: " + (rotor != null ? "rotor with " + blades.Count + " blade meshes" : "no rotor") + ", " + fans.Count + " fans");
            }
        }

        private void Collect(Transform under, HashSet<Transform> seen)
        {
            Transform[] all = under.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (!t.name.StartsWith(OurPrefix, StringComparison.Ordinal) || !seen.Add(t) || t.GetComponentInParent<AirframeVisualDebris>()) continue;
                gearVisual.Find(t);
                if (cabinDoor == null && t.name == "UT_CabinDoor" && aircraft.definition.jsonKey == "UT_Angler" && t.parent != null)
                {
                    Transform clear = t.parent.Find("UT_CabinDoorClear"), open = t.parent.Find("UT_CabinDoorOpen");
                    doorSlide = CabinDoorSlide.FromMarkers(t.localPosition, clear == null ? (Vector3?)null : clear.localPosition,
                        open == null ? (Vector3?)null : open.localPosition);
                    if (doorSlide != null) cabinDoor = t;
                }
                if (rotor == null && t.name == RotorName)
                {
                    rotor = t;
                    Renderer[] rs = t.GetComponentsInChildren<Renderer>(true);
                    for (int k = 0; k < rs.Length; k++)
                    {
                        if (rs[k].name.IndexOf(BladeMark, StringComparison.Ordinal) < 0) continue;
                        blades.Add(rs[k]);
                    }
                }
                else if (t.name.StartsWith(SpinPrefix, StringComparison.Ordinal) && !HaveFan(t))
                {
                    Fan f = new Fan();
                    f.Pivot = t;
                    f.Rest = t.localRotation;
                    f.WithRotor = t.name.IndexOf("Tail", StringComparison.OrdinalIgnoreCase) >= 0;
                    fans.Add(f);
                }
            }
        }

        private bool HaveFan(Transform t)
        {
            for (int i = 0; i < fans.Count; i++)
                if (fans[i].Pivot == t) return true;
            return false;
        }

        // ---------------------------------------------------------------- the rotor
        private void TurnRotor()
        {
            var owner = rotor.GetComponentInParent<AirframePartLook>();
            if (rotorFailed || (owner && (owner.Fragmented || owner.Chunk)) || (mainRotorPart && mainRotorPart.IsDetached()))
            {
                if (!rotorFailed)
                {
                    if (disc) disc.SetActive(false);
                    // Detached native chunks keep their sharp remnants until native fragmentation.
                    if (blurred && (!owner || !owner.Fragmented))
                        foreach (var blade in blades)
                            if (blade) blade.forceRenderingOff = false;
                }
                blurred = false;
                rotorRate = 0f;
                rotorFailed = true;
                return;
            }
            bool brokenBlade = RefreshAnglerBlades();
            // how fast the donor's shaft turns our rotor head: its heading in the aircraft, frame to frame
            Vector3 f = aircraft.transform.InverseTransformDirection(rotor.forward);
            float azimuth = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            float dt = Time.deltaTime;
            if (haveAzimuth && dt > 1e-5f)
            {
                float now = Mathf.Abs(Mathf.DeltaAngle(lastAzimuth, azimuth)) / dt;
                rotorRate = Mathf.Lerp(rotorRate, now, 0.15f);
            }
            lastAzimuth = azimuth;
            haveAzimuth = true;

            bool want = !brokenBlade && (blurred ? rotorRate > BlurOff : rotorRate > BlurOn);
            if (want == blurred) return;
            if (want && disc == null && !BuildDisc())
            {
                rotor = null;                                                  // no way to draw a disc here: the blades stay
                return;
            }
            blurred = want;
            for (int i = 0; i < blades.Count; i++)
                if (blades[i] != null) blades[i].forceRenderingOff = blurred;
            if (disc != null) disc.SetActive(blurred);
        }

        private bool RefreshAnglerBlades()
        {
            if (aircraft.definition.jsonKey != "UT_Angler") return false;
            if (anglerBlades.Count == 0 && !BindAnglerBlades()) return false;
            bool broken = false;
            foreach (var blade in anglerBlades)
            {
                bool missing = !blade.Native || !blade.Shaft || blade.Shaft.IsDetached() ||
                    blade.Native.GetLength() < blade.FullLength * .95f ||
                    (blade.PairedLength > 0f && (!blade.Paired || blade.Paired.GetLength() < blade.PairedLength * .95f));
                if (blade.Missing != missing)
                {
                    blade.Missing = missing;
                    if (blade.Model) blade.Model.gameObject.SetActive(!missing);
                }
                broken |= missing;
            }
            return broken;
        }

        private bool BindAnglerBlades()
        {
            var main = rotor.GetComponentInParent<RotorShaft>();
            if (main) mainRotorPart = main.GetUnitPart();
            if (!mainRotorPart || NativeBlades == null || FullBladeLength == null || aircraft.partLookup == null) return false;
            // The donor runs three simulated blades on each of two shafts. Angler draws five blades
            // on one authored head, so the last visual slot also represents the sixth simulated blade.
            var upper = aircraft.partLookup.Find(part => part && part.name == "hub_U");
            var upperShaft = upper ? upper.GetComponent<RotorShaft>() : null;
            if (!upperShaft) return false;
            var lowerBlades = NativeBlades.GetValue(main) as SwashRotor[];
            var upperBlades = NativeBlades.GetValue(upperShaft) as SwashRotor[];
            if (lowerBlades == null || upperBlades == null) return false;
            int total = lowerBlades.Length + upperBlades.Length;
            if (total < 5 || total > 6 || lowerBlades.Length > 4) return false;
            var modelNodes = mainRotorPart.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < 5; i++)
            {
                bool fromLower = i < lowerBlades.Length;
                var native = fromLower ? lowerBlades[i] : upperBlades[i - lowerBlades.Length];
                var model = Array.Find(modelNodes, node => node.name == RotorName + BladeMark + (i + 1));
                float length = native ? (float)FullBladeLength.GetValue(native) : 0f;
                if (!model || length <= 0f) { anglerBlades.Clear(); return false; }
                var blade = new RotorBlade { Native = native, Shaft = fromLower ? mainRotorPart : upper, Model = model, FullLength = length };
                if (i == 4 && total == 6)
                {
                    blade.Paired = upperBlades[upperBlades.Length - 1];
                    if (!blade.Paired) { anglerBlades.Clear(); return false; }
                    blade.PairedLength = (float)FullBladeLength.GetValue(blade.Paired);
                }
                anglerBlades.Add(blade);
            }
            return true;
        }

        /// <summary>A shader for the disc that every build of the game has: one of Unity's own see-through, unlit, two-sided ones.</summary>
        private static Material DiscMaterial()
        {
            if (discMaterialSought) return discMaterial;
            discMaterialSought = true;
            foreach (string name in new[] { "Sprites/Default", "UI/Default", "Universal Render Pipeline/Particles/Unlit" })
            {
                Shader s = Shader.Find(name);
                if (s == null) continue;
                discMaterial = new Material(s);
                discMaterial.name = "UT_RotorDisc";
                discMaterial.renderQueue = 3000;
                UndertowPlugin.Log.LogInfo("Undertow: rotor discs are drawn with the shader '" + name + "'");
                return discMaterial;
            }
            UndertowPlugin.Log.LogWarning("Undertow: no shader for rotor discs in this build of the game: our rotors keep their sharp blades at speed");
            return null;
        }

        /// <summary>
        /// The disc: as wide as the blades reach, faint all over, with a darker smear where each blade is. It turns with
        /// the rotor head, so the smears flicker from frame to frame the way fast blades do on film.
        /// </summary>
        private bool BuildDisc()
        {
            Material material = DiscMaterial();
            if (material == null || blades.Count == 0) return false;
            // the blades' reach and height in the rotor head's own space, from their meshes' boxes
            float reach = 0f, height = 0f;
            int counted = 0;
            bladeAzimuths.Clear();
            for (int i = 0; i < blades.Count; i++)
            {
                MeshFilter mf = blades[i] != null ? blades[i].GetComponent<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                Vector3 middle = rotor.InverseTransformPoint(mf.transform.TransformPoint(b.center));
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1f : 1f, (c & 2) == 0 ? -1f : 1f, (c & 4) == 0 ? -1f : 1f));
                    Vector3 p = rotor.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    reach = Mathf.Max(reach, Mathf.Sqrt(p.x * p.x + p.z * p.z));
                }
                height += middle.y;
                counted++;
                if (blades[i].name.IndexOf("_LOD", StringComparison.Ordinal) < 0) bladeAzimuths.Add(Mathf.Atan2(middle.x, middle.z) * Mathf.Rad2Deg);
            }
            if (counted == 0 || reach < 0.5f) return false;
            height /= counted;

            // from the hub outwards: dark out to the tips' paint, then the tips' yellow as a ring, fading at the very edge
            const int around = 144;
            float[] rings = { 0.05f, 0.2f, 0.6f, 0.93f, 0.935f, 0.985f, 1f };
            float[] strength = { 0f, 0.6f, 1f, 1f, 0.42f, 0.42f, 0f };
            bool[] tip = { false, false, false, false, true, true, true };
            Vector3[] vertices = new Vector3[around * rings.Length];
            Color32[] colours = new Color32[vertices.Length];
            Vector2[] uv = new Vector2[vertices.Length];
            for (int a = 0; a < around; a++)
            {
                float angle = a * 360f / around;
                float smear = 0f;
                for (int k = 0; k < bladeAzimuths.Count; k++)
                {
                    float away = Mathf.Abs(Mathf.DeltaAngle(angle, bladeAzimuths[k])) / 13f;
                    if (away < 1f) smear = Mathf.Max(smear, (1f - away) * (1f - away));
                }
                float alpha = 0.2f + 0.42f * smear;
                float sin = Mathf.Sin(angle * Mathf.Deg2Rad), cos = Mathf.Cos(angle * Mathf.Deg2Rad);
                for (int r = 0; r < rings.Length; r++)
                {
                    int v = a * rings.Length + r;
                    vertices[v] = new Vector3(sin * rings[r] * reach, height, cos * rings[r] * reach);
                    byte a8 = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * alpha * strength[r]), 0, 255);
                    colours[v] = tip[r] ? new Color32(208, 162, 46, a8) : new Color32(26, 28, 31, a8);
                    uv[v] = new Vector2(0.5f, 0.5f);
                }
            }
            int[] triangles = new int[around * (rings.Length - 1) * 6];
            int n = 0;
            for (int a = 0; a < around; a++)
            {
                int a1 = (a + 1) % around;
                for (int r = 0; r < rings.Length - 1; r++)
                {
                    int i00 = a * rings.Length + r, i01 = i00 + 1, i10 = a1 * rings.Length + r, i11 = i10 + 1;
                    triangles[n++] = i00; triangles[n++] = i10; triangles[n++] = i01;
                    triangles[n++] = i01; triangles[n++] = i10; triangles[n++] = i11;
                }
            }
            Mesh mesh = new Mesh();
            mesh.name = "UT_RotorDisc";
            mesh.vertices = vertices;
            mesh.colors32 = colours;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();

            disc = new GameObject("UT_RotorDisc");
            disc.layer = rotor.gameObject.layer;
            disc.transform.SetParent(rotor, false);
            disc.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = disc.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            disc.SetActive(false);
            return true;
        }

        // ---------------------------------------------------------------- fans
        private void TurnFans()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < fans.Count; i++)
            {
                Fan f = fans[i];
                if (f.Pivot == null) continue;
                float rate;
                if (f.WithRotor && rotor) rate=Mathf.Min(FanTop,rotorRate*.6f);
                else
                {
                    if (!(f.Engine as Component)) f.Engine=FanEngine(f.Pivot);
                    float rpm=f.Engine==null?0f:f.Engine.GetRPMRatio();
                    rate=rpm>0f ? FanTop*Mathf.Clamp01(rpm) : 0f;
                }
                if (rate <= 0f) continue;
                f.Angle = Mathf.Repeat(f.Angle + rate * dt, 360f);
                f.Pivot.localRotation = f.Rest * Quaternion.AngleAxis(f.Angle, Vector3.forward);
            }
        }

        private IEngine FanEngine(Transform pivot)
        {
            bool left=aircraft.transform.InverseTransformPoint(pivot.position).x<0f;
            IEngine closest=null;
            float distance=float.PositiveInfinity;
            // The game keeps the gas generators separately from the thrust devices.
            var sources=aircraft.engineStates;
            if (sources==null || sources.Count==0) sources=aircraft.engines;
            if (sources==null) return null;
            foreach(var source in sources)
            {
                var component=source as Component;
                if (!component) continue;
                if ((aircraft.transform.InverseTransformPoint(component.transform.position).x<0f)!=left) continue;
                float squared=(pivot.position-component.transform.position).sqrMagnitude;
                if (squared<distance){closest=source;distance=squared;}
            }
            return closest;
        }

        private void OnDestroy()
        {
            if (disc != null)
            {
                MeshFilter mf = disc.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
            }
        }

        private void LateUpdate()
        {
            gearVisual.Apply();
        }
    }
}
