// The rebuilt cockpit interiors of UT_Angler and UT_Skua (art/cockpits).
//
// The content pack's cockpit (UT_Interior plus the separate stick / collective / yoke / throttle meshes) stays in the
// prefab; while the game's cockpit view is on one of these aircraft this component shows a detailed replacement in its
// place and hides the old meshes with Renderer.forceRenderingOff (their "enabled" belongs to the game's
// SetCockpitRenderers and to CockpitDisplays, and is never touched here).
//
// The replacement is built from the exports embedded in this plugin:
//   Undertow.CockpitMesh.<id>.json         lods[0].parts (the StrategicRuntimeMeshBuilder format) + screens + controls
//   Undertow.CockpitArt.<id>_albedo.png    2048² colour atlas
//   Undertow.CockpitArt.<id>_mask.png      R = metallic, A = smoothness
// Parts named Ctrl_* carry a "control" kind and a "pivot" (Unity model space); they are rebuilt about their pivot and
// turned from the aircraft's control inputs. The "screens" (Unity model space, "coordSpace": "unity") say where the
// game's tactical display sheets (UT_Tac_*) now sit - each sheet is moved and scaled onto its new bezel, 2.5 mm proud,
// and put back when this component goes - and where the live pages go: one quad UT_CockpitScreen_<page>_<i> per live
// screen, over the static screen printed on the shell atlas.
//
// The skin root UT_CockpitSkin is a sibling of the cockpit-view UT_Interior with the same local pose, so the export's
// model space (the aircraft root's, AircraftPrefabBuilder places no interior pivot) is the root's local space.
//
// CockpitIdFor, ReadCockpitSpec, StickTiltEuler and ThrottleAngleDeg are plain arithmetic, checkable offline.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    public sealed class CockpitInteriorSkin : MonoBehaviour
    {
        public const string MeshPrefix = "Undertow.CockpitMesh.";
        public const string ArtPrefix = "Undertow.CockpitArt.";
        public const string SkinRootName = "UT_CockpitSkin";
        public const string LiveQuadPrefix = "UT_CockpitScreen_";
        public const string AnglerCockpit = "ut_angler_cockpit";
        public const string SkuaCockpit = "ut_skua_cockpit";
        public const float SheetLift = 0.0025f;
        private const float LiveLift = 0.001f;
        private const string InteriorName = "UT_Interior", SheetPrefix = "UT_Tac";
        private const float InteriorGain = 1f / 1.5f, CabinGlow = 0.38f;
        private static readonly string[] OldControlPrefixes = { "UT_Cyclic", "UT_Collective", "UT_Yoke", "UT_Throttles" };

        // ---------------------------------------------------------------- pure helpers (no engine calls)

        /// <summary>The cockpit export for an aircraft definition key (UT_Angler, UT_Skua), or null for any other aircraft.</summary>
        public static string CockpitIdFor(string aircraftKey)
        {
            if (string.IsNullOrEmpty(aircraftKey)) return null;
            string k = aircraftKey.ToLowerInvariant();
            if (k.IndexOf("angler", StringComparison.Ordinal) >= 0) return AnglerCockpit;
            if (k.IndexOf("skua", StringComparison.Ordinal) >= 0) return SkuaCockpit;
            return null;
        }

        /// <summary>
        /// Whether a cockpit export reads: level 0 with at least one part (each with verts, normals, uv and tris; each
        /// control part with a three-number pivot) and a screens array (each with a kind, center, normal, up and a positive
        /// w and h). Counts the parts, screens and control parts.
        /// </summary>
        public static bool ReadCockpitSpec(string json, out int partCount, out int screenCount, out int controlCount)
        {
            partCount = 0; screenCount = 0; controlCount = 0;
            json = Clean(json);
            if (json == null) return false;
            List<int[]> parts = PartSpans(json);
            if (parts == null || parts.Count == 0) return false;
            int controls = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                int s = parts[i][0], e = parts[i][1];
                if (StrategicRuntimeMeshBuilder.FindKey(json, s, e, "verts") < 0 || StrategicRuntimeMeshBuilder.FindKey(json, s, e, "normals") < 0 ||
                    StrategicRuntimeMeshBuilder.FindKey(json, s, e, "uv") < 0 || StrategicRuntimeMeshBuilder.FindKey(json, s, e, "tris") < 0) return false;
                if (StrategicRuntimeMeshBuilder.StringValue(json, s, e, "control") != null)
                {
                    float[] pivot = TorpedoRotorExtractor.Numbers(json, s, e, "pivot");
                    if (pivot == null || pivot.Length != 3) return false;
                    controls++;
                }
            }
            List<int[]> screens = ScreenSpans(json);
            if (screens == null || screens.Count == 0) return false;
            for (int i = 0; i < screens.Count; i++)
            {
                int s = screens[i][0], e = screens[i][1];
                float w, h;
                string kind = StrategicRuntimeMeshBuilder.StringValue(json, s, e, "kind");
                if (string.IsNullOrEmpty(kind)) return false;
                if (!Has3(json, s, e, "center") || !Has3(json, s, e, "normal") || !Has3(json, s, e, "up")) return false;
                if (!ScalarValue(json, s, e, "w", out w) || !ScalarValue(json, s, e, "h", out h) || !(w > 0f) || !(h > 0f)) return false;
                if (kind.StartsWith("tac_", StringComparison.Ordinal))
                {
                    // Validate the uniform source fit before applying any wide-glass override.
                    int[] from = ObjectOfKey(json, s, e, "from");
                    float fw, fh;
                    if (from == null || !Has3(json, from[0], from[1], "center") || !Has3(json, from[0], from[1], "normal") ||
                        !Has3(json, from[0], from[1], "up") || !ScalarValue(json, from[0], from[1], "w", out fw) ||
                        !ScalarValue(json, from[0], from[1], "h", out fh) || fw <= 0f || fh <= 0f ||
                        Math.Abs(h - fh * w / fw) > .0001f) return false;
                }
            }
            partCount = parts.Count; screenCount = screens.Count; controlCount = controls;
            return true;
        }

        /// <summary>
        /// The local Euler angles of a centre stick or cyclic for the pitch and roll inputs (each clamped to [-1, 1]):
        /// pulled back (aft, -Z) for positive pitch, over to the right (+X) for positive roll, up to maxDeg each way.
        /// </summary>
        public static Vector3 StickTiltEuler(float pitchInput, float rollInput, float maxDeg)
        {
            return new Vector3(-Clamp1(pitchInput) * maxDeg, 0f, -Clamp1(rollInput) * maxDeg);
        }

        /// <summary>The lever angle (degrees about the lever's pivot axis) for a throttle setting clamped to [0, 1].</summary>
        public static float ThrottleAngleDeg(float throttle01, float minDeg, float maxDeg)
        {
            float t = float.IsNaN(throttle01) ? 0f : throttle01 < 0f ? 0f : throttle01 > 1f ? 1f : throttle01;
            return minDeg + (maxDeg - minDeg) * t;
        }

        private static float Clamp1(float v)
        {
            if (float.IsNaN(v)) return 0f;
            return v < -1f ? -1f : v > 1f ? 1f : v;
        }

        private static string Clean(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            json = json.Trim(new char[] { '﻿', ' ', '\t', '\r', '\n' });
            return json.Length > 1 && json[0] == '{' && json[json.Length - 1] == '}' ? json : null;
        }

        private static List<int[]> PartSpans(string json)
        {
            int level, levelEnd;
            if (!TorpedoRotorExtractor.FindLevel(json, 0, out level, out levelEnd)) return null;
            int key = StrategicRuntimeMeshBuilder.FindKey(json, level, levelEnd, "parts");
            return key < 0 ? null : StrategicRuntimeMeshBuilder.ObjectsOfArray(json, key, levelEnd);
        }

        private static List<int[]> ScreenSpans(string json)
        {
            int key = StrategicRuntimeMeshBuilder.FindKey(json, 0, json.Length - 1, "screens");
            return key < 0 ? null : StrategicRuntimeMeshBuilder.ObjectsOfArray(json, key, json.Length - 1);
        }

        private static bool Has3(string json, int start, int end, string name)
        {
            float[] v = TorpedoRotorExtractor.Numbers(json, start, end, name);
            return v != null && v.Length == 3 && !Array.Exists(v, float.IsNaN) && !Array.Exists(v, float.IsInfinity);
        }

        private static Vector3 Vec(string json, int start, int end, string name)
        {
            float[] v = TorpedoRotorExtractor.Numbers(json, start, end, name);
            if (v == null || v.Length != 3) throw new InvalidDataException("\"" + name + "\" is not three numbers");
            return new Vector3(v[0], v[1], v[2]);
        }

        // A plain number value of a key directly inside the object spanning [start, end].
        private static bool ScalarValue(string json, int start, int end, string name, out float value)
        {
            value = 0f;
            int key = StrategicRuntimeMeshBuilder.FindKey(json, start, end, name);
            if (key < 0) return false;
            int close = StrategicRuntimeMeshBuilder.CloseQuote(json, key, end);
            if (close < 0) return false;
            int i = close + 1;
            while (i < end && json[i] != ':') i++;
            i++;
            while (i < end && char.IsWhiteSpace(json[i])) i++;
            int j = i;
            while (j < end && json[j] != ',' && json[j] != '}' && json[j] != ']' && !char.IsWhiteSpace(json[j])) j++;
            double d;
            if (j <= i || !double.TryParse(json.Substring(i, j - i), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return false;
            value = (float)d;
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        // The [start, end] span of the object that is the value of a key directly inside [start, end], or null.
        private static int[] ObjectOfKey(string json, int start, int end, string name)
        {
            int key = StrategicRuntimeMeshBuilder.FindKey(json, start, end, name);
            if (key < 0) return null;
            int close = StrategicRuntimeMeshBuilder.CloseQuote(json, key, end);
            if (close < 0) return null;
            int i = close + 1;
            while (i < end && json[i] != '{' && json[i] != ',' && json[i] != '}') i++;
            if (i >= end || json[i] != '{') return null;
            int depth = 0;
            for (int k = i; k <= end; k++)
            {
                char c = json[k];
                if (c == '"')
                {
                    int q = StrategicRuntimeMeshBuilder.CloseQuote(json, k, end);
                    if (q < 0) return null;
                    k = q;
                    continue;
                }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']')
                {
                    depth--;
                    if (depth == 0) return new[] { i, k };
                }
            }
            return null;
        }

        // ---------------------------------------------------------------- the export, read once per session

        private sealed class ScreenSpec
        {
            public string Name, Kind, Page;
            public Vector3 Center, Normal, Up;
            public float W, H, GlassWidth;
            public bool HasFrom;
            public Vector3 FromCenter, FromNormal, FromUp;
            public float FromW, FromH;
            public Mesh Quad;
        }

        private sealed class ControlSpec
        {
            public string Name, Kind;
            public Vector3 Pivot;
            public Mesh Mesh;
        }

        private sealed class CockpitModel
        {
            public string Id;
            // Record ownership before any Unity property setter or upload can fail.
            public readonly List<UnityEngine.Object> Assets = new List<UnityEngine.Object>();
            public T Own<T>(T asset) where T : UnityEngine.Object
            {
                if (!asset) throw new InvalidDataException("Cannot create cockpit " + typeof(T).Name);
                Assets.Add(asset);
                return asset;
            }
            public readonly List<KeyValuePair<string, Mesh>> Statics = new List<KeyValuePair<string, Mesh>>();
            public readonly List<ControlSpec> Controls = new List<ControlSpec>();
            public readonly List<ScreenSpec> Screens = new List<ScreenSpec>();
            public Texture2D Albedo, Mask;
            public Material Material;
            public int Triangles;
        }

        private static readonly Dictionary<string, CockpitModel> models = new Dictionary<string, CockpitModel>(StringComparer.Ordinal);
        private static readonly HashSet<string> failedIds = new HashSet<string>(StringComparer.Ordinal);

        private static CockpitModel GetModel(string id, Renderer interior)
        {
            CockpitModel m;
            if (models.TryGetValue(id, out m)) return m;
            if (failedIds.Contains(id)) return null;
            try
            {
                m = new CockpitModel { Id = id };
                LoadModel(m);
                MaterialFor(m, interior);
                models.Add(id, m);
                return m;
            }
            catch (Exception ex)
            {
                if (m != null)
                    for (int i = m.Assets.Count - 1; i >= 0; i--)
                        if (m.Assets[i]) Destroy(m.Assets[i]);
                failedIds.Add(id);
                UndertowPlugin.Log.LogWarning("Undertow cockpit " + id + ": " + ex.Message + " (the content pack's cockpit stays)");
            }
            return null;
        }

        private static void LoadModel(CockpitModel model)
        {
            string id = model.Id;
            string json = Clean(ReadText(MeshPrefix + id + ".json"));
            if (json == null) throw new InvalidDataException("no embedded " + MeshPrefix + id + ".json");
            int partCount, screenCount, controlCount;
            if (!ReadCockpitSpec(json, out partCount, out screenCount, out controlCount)) throw new InvalidDataException("export does not read");
            List<StrategicMeshPart> parts = StrategicRuntimeMeshBuilder.ReadParts(json, 0);
            List<int[]> spans = PartSpans(json);
            if (parts == null || spans == null || parts.Count != spans.Count) throw new InvalidDataException("export parts unreadable");

            model.Albedo = LoadTexture(model, ArtPrefix + id + "_albedo.png", false);
            model.Mask = LoadTexture(model, ArtPrefix + id + "_mask.png", true);
            if (model.Albedo.width != model.Mask.width || model.Albedo.height != model.Mask.height)
                throw new InvalidDataException("Mismatched cockpit atlas sizes");
            for (int i = 0; i < parts.Count; i++)
            {
                string control = StrategicRuntimeMeshBuilder.StringValue(json, spans[i][0], spans[i][1], "control");
                model.Triangles += parts[i].Tris.Length / 3;
                if (control == null)
                {
                    model.Statics.Add(new KeyValuePair<string, Mesh>(parts[i].Name, MakeMesh(model, id + "_" + parts[i].Name, parts[i], Vector3.zero)));
                    continue;
                }
                Vector3 pivot = Vec(json, spans[i][0], spans[i][1], "pivot");
                model.Controls.Add(new ControlSpec { Name = parts[i].Name, Kind = control, Pivot = pivot, Mesh = MakeMesh(model, id + "_" + parts[i].Name, parts[i], pivot) });
            }

            List<int[]> screens = ScreenSpans(json);
            for (int i = 0; i < screens.Count; i++)
            {
                int s = screens[i][0], e = screens[i][1];
                var sc = new ScreenSpec
                {
                    Name = StrategicRuntimeMeshBuilder.StringValue(json, s, e, "name"),
                    Kind = StrategicRuntimeMeshBuilder.StringValue(json, s, e, "kind"),
                    Page = StrategicRuntimeMeshBuilder.StringValue(json, s, e, "page"),
                    Center = Vec(json, s, e, "center"),
                    Normal = Vec(json, s, e, "normal").normalized,
                    Up = Vec(json, s, e, "up").normalized,
                };
                ScalarValue(json, s, e, "w", out sc.W);
                ScalarValue(json, s, e, "h", out sc.H);
                if (!ScalarValue(json, s, e, "glassWidth", out sc.GlassWidth) || sc.GlassWidth <= 0f) sc.GlassWidth = sc.W;
                int[] from = ObjectOfKey(json, s, e, "from");
                if (from != null && Has3(json, from[0], from[1], "center") && ScalarValue(json, from[0], from[1], "w", out sc.FromW) && sc.FromW > 0f)
                {
                    sc.HasFrom = true;
                    sc.FromCenter = Vec(json, from[0], from[1], "center");
                    sc.FromNormal = Vec(json, from[0], from[1], "normal").normalized;
                    sc.FromUp = Vec(json, from[0], from[1], "up").normalized;
                    ScalarValue(json, from[0], from[1], "h", out sc.FromH);
                }
                if (sc.Page == null && sc.Kind != null && sc.Kind.StartsWith("live_", StringComparison.Ordinal)) sc.Page = sc.Kind.Substring(5);
                if (sc.Page != null) sc.Quad = MakeQuad(model, id + "_" + sc.Name, sc.GlassWidth, sc.H);
                model.Screens.Add(sc);
            }
        }

        /// <summary>One vertex per triangle corner (each keeps the export's own normal and UV), moved by -origin.</summary>
        private static Mesh MakeMesh(CockpitModel model, string name, StrategicMeshPart part, Vector3 origin)
        {
            int count = part.Tris.Length;
            var p = new Vector3[count];
            var n = new Vector3[count];
            var u = new Vector2[count];
            var index = new int[count];
            for (int i = 0; i < count; i++)
            {
                p[i] = part.Verts[part.Tris[i]] - origin;
                n[i] = part.CornerNormals[i].normalized;
                u[i] = part.CornerUv[i];
                index[i] = i;
            }
            var mesh = model.Own(new Mesh());
            mesh.name = name;
            mesh.hideFlags = HideFlags.HideAndDontSave;
            if (count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = p;
            mesh.normals = n;
            mesh.uv = u;
            mesh.triangles = index;
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh.UploadMeshData(false);
            return mesh;
        }

        // A w x h quad in its local XY plane, seen from local -Z (like Unity's own quad): place it with
        // LookRotation(-screenNormal, screenUp). UV (0,0) bottom left to (1,1) top right as the viewer sees it.
        private static Mesh MakeQuad(CockpitModel model, string name, float w, float h)
        {
            float x = w * 0.5f, y = h * 0.5f;
            var mesh = model.Own(new Mesh());
            mesh.name = name;
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.vertices = new[] { new Vector3(-x, -y, 0f), new Vector3(x, -y, 0f), new Vector3(x, y, 0f), new Vector3(-x, y, 0f) };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            mesh.triangles = new[] { 0, 3, 2, 0, 2, 1 };
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
            return mesh;
        }

        private static void MaterialFor(CockpitModel model, Renderer interior)
        {
            Material like = null;
            Material[] mats = interior ? interior.sharedMaterials : null;
            if (mats != null)
                for (int i = 0; i < mats.Length && like == null; i++)
                    if (mats[i] && mats[i].name.IndexOf("IntMfd", StringComparison.Ordinal) < 0 && (mats[i].HasProperty("_BaseMap") || mats[i].HasProperty("_MainTex")))
                        like = mats[i];
            Material mat;
            if (like) mat = new Material(like);
            else
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader) throw new InvalidOperationException("URP Lit shader unavailable");
                mat = new Material(shader);
            }
            model.Own(mat);
            mat.name = model.Id + "_mat";
            mat.hideFlags = HideFlags.HideAndDontSave;
            var gain = new Color(InteriorGain, InteriorGain, InteriorGain, 1f);
            SetTex(mat, "_BaseMap", model.Albedo);
            SetTex(mat, "_MainTex", model.Albedo);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", gain);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", gain);
            SetTex(mat, "_BumpMap", null);
            mat.DisableKeyword("_NORMALMAP");
            SetTex(mat, "_OcclusionMap", null);
            mat.DisableKeyword("_OCCLUSIONMAP");
            SetTex(mat, "_ParallaxMap", null);
            mat.DisableKeyword("_PARALLAXMAP");
            mat.DisableKeyword("_SPECULAR_SETUP");
            SetTex(mat, "_MetallicGlossMap", model.Mask);
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.EnableKeyword("_METALLICGLOSSMAP");
            SetFloat(mat, "_Metallic", 1f);
            SetFloat(mat, "_Smoothness", 1f);
            SetFloat(mat, "_GlossMapScale", 1f);
            SetFloat(mat, "_SmoothnessTextureChannel", 0f);
            SetFloat(mat, "_WorkflowMode", 1f);
            // the pack's interior glows a little (CabinGlow) so it reads in a dark cockpit; the atlas does the same
            if (mat.HasProperty("_EmissionColor"))
            {
                SetTex(mat, "_EmissionMap", model.Albedo);
                mat.SetColor("_EmissionColor", new Color(CabinGlow, CabinGlow, CabinGlow, 1f));
                mat.EnableKeyword("_EMISSION");
            }
            model.Material = mat;
        }

        private static void SetTex(Material m, string prop, Texture t)
        {
            if (!m.HasProperty(prop)) return;
            m.SetTexture(prop, t);
            m.SetTextureScale(prop, Vector2.one);
            m.SetTextureOffset(prop, Vector2.zero);
        }

        private static void SetFloat(Material m, string prop, float v)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, v);
        }

        private static Texture2D LoadTexture(CockpitModel model, string resource, bool linear)
        {
            byte[] bytes = ReadBytes(resource);
            if (bytes == null) throw new InvalidDataException("Missing " + resource);
            var tex = model.Own(new Texture2D(2, 2, TextureFormat.RGBA32, true, linear));
            if (!ImageConversion.LoadImage(tex, bytes, true)) throw new InvalidDataException("Invalid " + resource);
            tex.name = resource.Substring(ArtPrefix.Length);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            return tex;
        }

        private static byte[] ReadBytes(string resource)
        {
            using (Stream stream = MeshResource.Open(resource))
            {
                if (stream == null) return null;
                var bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int got = stream.Read(bytes, read, bytes.Length - read);
                    if (got <= 0) break;
                    read += got;
                }
                return read == bytes.Length ? bytes : null;
            }
        }

        private static string ReadText(string resource)
        {
            byte[] bytes = ReadBytes(resource);
            return bytes == null ? null : System.Text.Encoding.UTF8.GetString(bytes);
        }

        // ---------------------------------------------------------------- on one aircraft

        private sealed class Placement
        {
            public Transform T;
            private readonly Transform originalParent;
            private Transform panel;
            public Vector3 Position, Scale, NewPosition, NewScale;
            public Quaternion Rotation, NewRotation;

            public Placement(Transform t)
            {
                T = t;
                originalParent = t.parent;
                Position = t.localPosition;
                Rotation = t.localRotation;
                Scale = t.localScale;
            }

            // Damage sections can be installed after the first cockpit frame.
            // Keep a single coordinate frame for the whole lifetime of the glass.
            public void Mount(Transform root)
            {
                panel = root;
                T.SetParent(panel, true);
                Capture(true);
            }

            public void Restore()
            {
                if (!T || !originalParent) return;
                T.SetParent(originalParent, false);
                panel = null;
                Apply(false);
            }

            public void Capture(bool on)
            {
                NewPosition = T.localPosition;
                NewRotation = T.localRotation;
                NewScale = T.localScale;
                Apply(on);
            }

            public void Apply(bool on)
            {
                if (!T) return;
                if (panel && T.parent != panel) T.SetParent(panel, false);
                T.localPosition = on ? NewPosition : Position;
                T.localRotation = on ? NewRotation : Rotation;
                T.localScale = on ? NewScale : Scale;
            }
        }

        private sealed class LiveQuad
        {
            public string Page;
            public MeshRenderer Renderer;
        }

        private sealed class ControlNode
        {
            public ControlSpec Spec;
            public Transform T;
        }

        internal Aircraft aircraft;
        private string cockpitId;
        private CockpitModel model;
        private Renderer oldInterior, viewSheet;
        private bool oldInteriorForced;
        private readonly List<Renderer> oldControls = new List<Renderer>();
        private readonly List<bool> oldControlsForced = new List<bool>();
        private readonly Dictionary<Transform, Placement> lamps = new Dictionary<Transform, Placement>();
        private readonly List<Placement> moved = new List<Placement>();
        private Renderer forwardInterior, systemsSheet;
        private bool forwardForced, systemsForced;
        private Mesh originalSheetMesh, systemsMesh;
        private Material originalSheetMaterial;
        private readonly List<LiveQuad> liveQuads = new List<LiveQuad>();
        private readonly List<ControlNode> controls = new List<ControlNode>();
        private readonly Dictionary<string, Material> pageMaterials = new Dictionary<string, Material>(StringComparer.Ordinal);
        private GameObject skinRoot;
        private bool searching = true, cockpitOn, broken, logged;
        private int looks;
        private float nextLook;

        /// <summary>
        /// The skin of <paramref name="aircraft"/>'s cockpit, added on first call; null for aircraft without a rebuilt
        /// cockpit or when its export did not read this session.
        /// </summary>
        public static CockpitInteriorSkin Ensure(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            string key = null;
            try { key = aircraft.definition != null ? aircraft.definition.jsonKey : null; } catch (Exception) { key = null; }
            string id = CockpitIdFor(key);
            if (id == null || failedIds.Contains(id)) return null;
            CockpitInteriorSkin skin = aircraft.GetComponent<CockpitInteriorSkin>();
            if (skin == null) skin = aircraft.gameObject.AddComponent<CockpitInteriorSkin>();
            skin.aircraft = aircraft;
            skin.cockpitId = id;
            return skin;
        }

        /// <summary>The export id this skin shows (ut_angler_cockpit / ut_skua_cockpit).</summary>
        public string CockpitId { get { return cockpitId; } }
        /// <summary>True once the replacement is built (it shows only while the cockpit view is on).</summary>
        public bool Built { get { return skinRoot != null; } }
        /// <summary>True while the cockpit view is on and the replacement shows in place of the pack's cockpit.</summary>
        public bool Showing { get { return cockpitOn; } }
        /// <summary>Whether this cockpit has quads for live display pages.</summary>
        public bool HasLiveScreens { get { return liveQuads.Count > 0; } }
        /// <summary>How many tactical display sheets sit on the new bezels.</summary>
        public int MovedSheets { get { return moved.Count; } }
        /// <summary>How many of the pack's stick / collective / yoke / throttle renderers are hidden behind the new ones.</summary>
        public int HiddenControls { get { return oldControls.Count; } }

        // CockpitDisplays owns the black-base live materials. The printed fallback is on the shell
        // beneath each quad, whose full-range UVs are only suitable for a live page.
        public void BindLiveMaterial(string page, Material mat)
        {
            if (string.IsNullOrEmpty(page)) return;
            if (mat) pageMaterials[page] = mat;
            else pageMaterials.Remove(page);
            if (page == "systems" && cockpitOn) SetSystemsSheet(true);
            for (int i = 0; i < liveQuads.Count; i++)
            {
                var q = liveQuads[i];
                if (q.Page != page || !q.Renderer) continue;
                q.Renderer.sharedMaterial = mat ? mat : model.Material;
                q.Renderer.enabled = mat != null;
            }
        }

        private void Update()
        {
            if (broken || aircraft == null) return;
            try
            {
                if (searching && Time.time >= nextLook) Look();
                if (skinRoot == null) return;
                bool view = viewSheet != null ? viewSheet.enabled : (oldInterior != null && oldInterior.enabled);
                if (view != cockpitOn) SetView(view);
                if (cockpitOn) Animate(Time.deltaTime);
            }
            catch (Exception ex)
            {
                broken = true;
                UndertowPlugin.Log.LogError("Undertow: the rebuilt cockpit stopped (the content pack's cockpit is back): " + ex);
                try { Teardown(); } catch (Exception) { }
            }
        }

        private void OnDestroy()
        {
            Teardown();
        }

        // ---------------------------------------------------------------- finding the pack's cockpit

        private void Look()
        {
            nextLook = Time.time + 0.5f;
            looks++;
            Find(aircraft.transform);
            if (aircraft.partLookup != null)
                for (int i = 0; i < aircraft.partLookup.Count; i++)
                    if (aircraft.partLookup[i] != null) Find(aircraft.partLookup[i].transform);
            if (oldInterior != null && skinRoot == null)
            {
                model = GetModel(cockpitId, oldInterior);
                if (model == null) { searching = false; enabled = false; return; }
                Build();
                // Revisit the cockpit immediately, even if its structural part is detached.
                Find(skinRoot.transform.parent);
            }
            if (looks >= 8 || (skinRoot != null && AllSheetsMoved() && looks >= 3))
            {
                searching = false;
                if (oldInterior == null) enabled = false;                 // no interior of ours on this aircraft
                if (!logged && skinRoot != null)
                {
                    if (!AllSheetsMoved()) UndertowPlugin.Log.LogWarning("Undertow: unmatched UT_Tac sheets on " + cockpitId);
                    logged = true;
                    UndertowPlugin.Log.LogInfo("Undertow: " + aircraft.definition.jsonKey + " cockpit " + cockpitId + ": " + model.Triangles + " triangles, " +
                        controls.Count + " moving controls, " + moved.Count + " display sheets moved onto the new bezels, " + oldControls.Count +
                        " old control meshes hidden, " + liveQuads.Count + " live page screens");
                }
            }
        }

        private bool AllSheetsMoved()
        {
            int want = 0;
            for (int i = 0; i < model.Screens.Count; i++)
                if (model.Screens[i].HasFrom && model.Screens[i].Kind.StartsWith("tac_", StringComparison.Ordinal)) want++;
            return moved.Count >= want;
        }

        private void Find(Transform under)
        {
            Renderer[] all = under.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (!r || (skinRoot && r.transform.IsChildOf(skinRoot.transform))) continue;
                // AircraftDamageVisual installs a second, baked cockpit in the nose.
                // Only that section includes the old panel, lamp boxes and pedestal.
                if (r.name == InteriorName && r.transform.parent && r.transform.parent.name == "Exterior")
                {
                    Transform lod = r.transform.parent.parent;
                    if (!forwardInterior && lod && lod.parent && lod.parent.name == "Section_fuselage_F")
                    {
                        forwardInterior = r;
                        forwardForced = r.forceRenderingOff;
                        if (cockpitOn) r.forceRenderingOff = true;
                    }
                    continue;
                }
                if (UnderExterior(r.transform)) continue;
                if (oldInterior == null && r.name == InteriorName && r.transform.parent) { oldInterior = r; oldInteriorForced = r.forceRenderingOff; continue; }
                if (skinRoot && (r.name == "UT_Lamp_Gear" || r.name == "UT_Lamp_Caution" || r.name == "UT_Lamp_Master"))
                {
                    if (!lamps.ContainsKey(r.transform)) MountLamp(r);
                    continue;
                }
                if (r.name.StartsWith(SheetPrefix, StringComparison.Ordinal))
                {
                    if (viewSheet == null) viewSheet = r;
                    if (skinRoot != null) TryMoveSheet(r);
                    continue;
                }
                // The canopy belongs to the movable exterior cockpit. Its posts
                // must not be superimposed on the pilot-view shell.
                bool outer=cockpitId==AnglerCockpit && (r.name=="UT_Canopy" ||
                    r.name.StartsWith("UT_Canopy_LOD",StringComparison.Ordinal));
                if ((outer || IsOldControl(r.transform)) && !oldControls.Contains(r))
                {
                    oldControls.Add(r);
                    oldControlsForced.Add(r.forceRenderingOff);
                    if (cockpitOn) r.forceRenderingOff = true;
                }
            }
        }

        internal static bool UnderExterior(Transform t)
        {
            for (Transform p = t.parent; p != null; p = p.parent)
                if (p.name == "Exterior") return true;
            return false;
        }

        private static bool IsOldControl(Transform t)
        {
            for (Transform p = t; p != null; p = p.parent)
                for (int k = 0; k < OldControlPrefixes.Length; k++)
                    if (p.name.StartsWith(OldControlPrefixes[k], StringComparison.Ordinal)) return true;
            return false;
        }

        // ---------------------------------------------------------------- building the replacement

        private void Build()
        {
            Transform it = oldInterior.transform;
            int layer = oldInterior.gameObject.layer;
            skinRoot = new GameObject(SkinRootName);
            skinRoot.layer = layer;
            skinRoot.SetActive(false);
            Transform root = skinRoot.transform;
            root.SetParent(it.parent, false);
            root.localPosition = it.localPosition;
            root.localRotation = it.localRotation;
            root.localScale = it.localScale;

            Material mat = model.Material;
            ShadowCastingMode shadows = oldInterior.shadowCastingMode;
            bool receive = oldInterior.receiveShadows;
            for (int i = 0; i < model.Statics.Count; i++)
                Node(root, "Skin_" + model.Statics[i].Key, model.Statics[i].Value, mat, layer, shadows, receive, Vector3.zero, Quaternion.identity);
            for (int i = 0; i < model.Controls.Count; i++)
            {
                ControlSpec c = model.Controls[i];
                MeshRenderer r = Node(root, c.Name, c.Mesh, mat, layer, shadows, receive, c.Pivot, Quaternion.identity);
                controls.Add(new ControlNode { Spec = c, T = r.transform });
            }
            var displays = aircraft.GetComponent<CockpitDisplays>();
            for (int i = 0; i < model.Screens.Count; i++)
            {
                ScreenSpec s = model.Screens[i];
                if (s.Quad == null || s.HasFrom) continue;
                MeshRenderer r = Node(root, LiveQuadPrefix + s.Page + "_" + i, s.Quad, null, layer, ShadowCastingMode.Off, false,
                    s.Center + s.Normal * LiveLift, Quaternion.LookRotation(-s.Normal, s.Up));
                // Show may have supplied a page before this aircraft's interior was found.
                Material cached;
                if (!pageMaterials.TryGetValue(s.Page, out cached) && displays) cached = displays.LiveMaterial(s.Page);
                r.sharedMaterial = cached ? cached : mat;
                r.enabled = cached != null;
                liveQuads.Add(new LiveQuad { Page = s.Page, Renderer = r });
            }
        }

        private static MeshRenderer Node(Transform parent, string name, Mesh mesh, Material mat, int layer, ShadowCastingMode shadows, bool receive,
            Vector3 position, Quaternion rotation)
        {
            var go = new GameObject(name);
            try { go.transform.SetParent(parent, false); }
            catch { Destroy(go); throw; }
            go.layer = layer;
            go.transform.localPosition = position;
            go.transform.localRotation = rotation;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            if (mat) r.sharedMaterial = mat;
            r.shadowCastingMode = shadows;
            r.receiveShadows = receive;
            return r;
        }

        // Centre each combined lamp mesh on the 16 mm front face of deckShell's brow.
        // The gear lenses follow the old sloping panel, the warning pair faced straight aft.
        private void MountLamp(Renderer lamp)
        {
            MeshFilter filter = lamp.GetComponent<MeshFilter>();
            if (!filter || !filter.sharedMesh) return;
            bool jet = cockpitId == SkuaCockpit, gear = lamp.name == "UT_Lamp_Gear";
            Vector3 origin = jet ? new Vector3(0,.694f,7.56f) : new Vector3(0,-1.004f,3.81f);
            Vector3 up = (jet ? new Vector3(0,.926f,.377f) : new Vector3(0,.961f,.277f)).normalized;
            Vector3 normal = Vector3.Cross(up, Vector3.right);
            float x = gear ? 0f : lamp.name == "UT_Lamp_Master" ? -.010f : .010f;
            Vector3 center = origin + Vector3.right*x + up*(jet ? .258f : .165f) + normal*(gear ? .081f : .086f);
            Transform t = lamp.transform, root = skinRoot.transform;
            var pose = new Placement(t);
            lamps.Add(t, pose);
            t.rotation = root.rotation * Quaternion.LookRotation(-normal, up) * Quaternion.Euler(gear ? 14f : 0f, 0, 0);
            t.localScale = pose.Scale * .55f;
            t.position = root.TransformPoint(center) - t.TransformVector(filter.sharedMesh.bounds.center);
            pose.Capture(cockpitOn);
        }

        // Puts a UT_Tac_* sheet onto its new bezel: the pose change that takes the export's "from" frame (the sheet's old
        // place on the pack's panel) to the new screen frame, the size scaled by the width ratio, 2.5 mm proud.
        private void TryMoveSheet(Renderer sheet)
        {
            for (int i = 0; i < moved.Count; i++)
                if (moved[i].T == sheet.transform) return;
            ScreenSpec s = null;
            for (int i = 0; i < model.Screens.Count && s == null; i++)
            {
                ScreenSpec c = model.Screens[i];
                if (c.HasFrom && c.Kind != null && c.Kind.StartsWith("tac_", StringComparison.Ordinal) &&
                    string.Equals(sheet.name, "UT_" + c.Kind, StringComparison.OrdinalIgnoreCase)) s = c;
            }
            if (s == null) return;
            Transform t = sheet.transform, root = skinRoot.transform;
            var mv = new Placement(t);
            moved.Add(mv);
            if (s.Quad)
            {
                // Reuse the upper Skua sheet's native cockpit visibility switch, with
                // full-range UVs instead of a second copy of the donor's stores tile.
                systemsSheet = sheet;
                originalSheetMesh = sheet.GetComponent<MeshFilter>().sharedMesh;
                originalSheetMaterial = sheet.sharedMaterial;
                systemsForced = sheet.forceRenderingOff;
                systemsMesh = s.Quad;
                t.position = root.TransformPoint(s.Center + s.Normal * SheetLift);
                t.rotation = root.rotation * Quaternion.LookRotation(-s.Normal, s.Up);
                t.localScale = Vector3.one;
                mv.Mount(root);
                SetSystemsSheet(cockpitOn);
                return;
            }
            Vector3 posModel = root.InverseTransformPoint(t.position);
            Quaternion rotModel = Quaternion.Inverse(root.rotation) * t.rotation;
            Quaternion q = Quaternion.LookRotation(s.Normal, s.Up) * Quaternion.Inverse(Quaternion.LookRotation(s.FromNormal, s.FromUp));
            float k = s.FromW > 1e-4f ? s.W / s.FromW : 1f;
            // The stores plate is authored in model axes with its pivot at the
            // aircraft origin. Widen both the plate and its offset about the glass centre.
            Vector3 scale = new Vector3(s.GlassWidth / s.FromW, k, k);
            Vector3 placed = s.Center + s.Normal * SheetLift + q * Vector3.Scale(posModel - s.FromCenter, scale);
            t.position = root.TransformPoint(placed);
            t.rotation = root.rotation * (q * rotModel);
            t.localScale = Vector3.Scale(mv.Scale, scale);
            mv.Mount(root);
        }

        private void SetSystemsSheet(bool on)
        {
            if (!systemsSheet) return;
            Material page;
            pageMaterials.TryGetValue("systems", out page);
            systemsSheet.GetComponent<MeshFilter>().sharedMesh = on ? systemsMesh : originalSheetMesh;
            systemsSheet.sharedMaterial = on && page ? page : originalSheetMaterial;
            systemsSheet.forceRenderingOff = systemsForced || (on && !page);
        }

        // ---------------------------------------------------------------- showing and moving

        internal static void CockpitVisibility(Aircraft __instance, bool __0)
        {
            // Switch View runs in LateUpdate, after the polling fallback.
            var skin = __instance.GetComponent<CockpitInteriorSkin>();
            if (skin && !skin.broken && skin.skinRoot) skin.SetView(__0);
        }

        private void SetView(bool on)
        {
            cockpitOn = on;
            if (skinRoot) skinRoot.SetActive(on);
            if (forwardInterior) forwardInterior.forceRenderingOff = on || forwardForced;
            foreach (var lamp in lamps.Values) lamp.Apply(on);
            foreach (var sheet in moved) sheet.Apply(true);
            SetSystemsSheet(on);
            if (oldInterior != null) oldInterior.forceRenderingOff = on || oldInteriorForced;
            for (int i = 0; i < oldControls.Count; i++)
                if (oldControls[i] != null) oldControls[i].forceRenderingOff = on || oldControlsForced[i];
            if (on) Animate(10f);
        }

        private void Animate(float dt)
        {
            if (controls.Count == 0) return;
            float pitch = 0f, roll = 0f, throttle = 0f;
            try
            {
                ControlInputs inputs = aircraft.GetInputs();
                if (inputs != null) { pitch = inputs.pitch; roll = inputs.roll; throttle = inputs.throttle; }
            }
            catch (Exception) { }
            bool heli = cockpitId == AnglerCockpit;
            float blend = 1f - Mathf.Exp(-14f * Mathf.Max(0f, dt));
            for (int i = 0; i < controls.Count; i++)
            {
                ControlNode c = controls[i];
                if (c.T == null) continue;
                Quaternion want;
                switch (c.Spec.Kind)
                {
                    case "cyclic": want = Quaternion.Euler(StickTiltEuler(pitch, roll, 10f)); break;
                    case "stick": want = Quaternion.Euler(StickTiltEuler(pitch, roll, 12f)); break;
                    case "collective": want = Quaternion.Euler(-ThrottleAngleDeg(throttle, -6f, 12f), 0f, 0f); break;
                    case "throttle": want = Quaternion.Euler(heli ? ThrottleAngleDeg(throttle, -6f, 8f) : ThrottleAngleDeg(throttle, -25f, 25f), 0f, 0f); break;
                    default: want = Quaternion.identity; break;
                }
                c.T.localRotation = Quaternion.Slerp(c.T.localRotation, want, blend);
            }
        }

        private void Teardown()
        {
            foreach (var lamp in lamps.Values)
            {
                if (!lamp.T) continue;
                lamp.T.localPosition = lamp.Position;
                lamp.T.localRotation = lamp.Rotation;
                lamp.T.localScale = lamp.Scale;
            }
            lamps.Clear();
            SetView(false);
            foreach (var sheet in moved) sheet.Restore();
            moved.Clear();
            oldControls.Clear();
            oldControlsForced.Clear();
            pageMaterials.Clear();
            liveQuads.Clear();
            controls.Clear();
            if (skinRoot != null) Destroy(skinRoot);
            skinRoot = null;
            cockpitOn = false;
        }
    }
}
