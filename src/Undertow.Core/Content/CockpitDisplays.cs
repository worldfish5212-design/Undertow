// Live pictures on the cockpit displays of our own aircraft.
//
// The content pack gives the displays still pictures (art/tools/mfd_pages.js). While the game's cockpit view is on
// one of our aircraft, this component swaps the pages of its own - engine, standby horizon, navigation, flight,
// whichever the cockpit has - for pictures it draws itself, twenty times a second, from what the aircraft is doing:
// attitude, speed, height, heading, climb, engines, rotor, fuel, landing gear. It also lights two kinds of lamp on
// the panel: the three landing gear lamps while the gear is down, the caution lamps while the fuel is low. (The
// master warning lamps are flashed by the game itself, with the donor's own cockpit warning lights; the tactical and
// weapons displays show the game's own live display, laid out for our cockpits by TacDisplay.cs - the content pack
// hooks both up. The operator consoles in the cabin keep their still pictures.)
//
// "The cockpit view is on this aircraft" is read off the aircraft itself: the sheets that show the game's display are
// among the renderers the game switches on for the cockpit view (Aircraft.SetCockpitRenderers) and off again.
//
// The pictures are drawn with Unity's immediate drawing (GL) into render textures, as plain triangles and a
// five-by-seven dot font: no cameras, no canvases, nothing of the game's own interface is touched.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Content
{
    public class CockpitDisplays : MonoBehaviour
    {
        private const int W = 512, H = 416;
        // (the sheets before the displays that show the game's own picture: UT_Tac_<page>_<seat>; any one of them tells)
        private const string InteriorName = "UT_Interior", SheetPrefix = "UT_Tac";
        private const string GearLampName = "UT_Lamp_Gear", CautionLampName = "UT_Lamp_Caution";
        private const float LowFuel = 0.2f;
        private const int Systems = 4, SystemsWidth = 884; // 480 x 226 mm Skua centre glass
        private static readonly string[] Pages = { "pfd", "nav", "engine", "standby", "systems" };
        private bool failed;
        internal static Material ink;
        /// <summary>Set when the pictures come out upside down on this machine's graphics (found out once, by the first picture's use).</summary>
        public static bool Flip;

        internal Aircraft aircraft;
        private Renderer interior, sheet, gearLamp, cautionLamp;
        private Material[] plain, live;
        private readonly RenderTexture[] pictures = new RenderTexture[Pages.Length];
        private readonly Material[] lit = new Material[Pages.Length];
        private bool searching = true, showing;
        private int looks, shown;
        private float nextLook, nextDraw;
        private AircraftMotion motion;

        /// <summary>True while the live pictures are on the displays (for tests).</summary>
        public bool Showing { get { return showing; } }
        /// <summary>How many kinds of display got a live picture.</summary>
        public int LivePages { get { return shown; } }
        internal Material[] StaticInteriorMaterials { get { return plain; } }
        /// <summary>The lamps this component switches, as found and as they stand (for tests).</summary>
        public string Lamps
        {
            get
            {
                return "gear " + (gearLamp == null ? "none" : gearLamp.enabled ? "on" : "off") + ", caution " + (cautionLamp == null ? "none" : cautionLamp.enabled ? "on" : "off");
            }
        }

        private void Update()
        {
            if (failed || aircraft == null) return;
            try
            {
                if (searching && Time.time >= nextLook) Look();
                if (interior == null) return;
                bool want = sheet != null && sheet.enabled;
                if (want != showing) Show(want);
                if (showing && Time.unscaledTime >= nextDraw)
                {
                    nextDraw = Time.unscaledTime + 0.05f;
                    Draw();
                    Lamp(gearLamp, aircraft.gearDeployed);
                    Lamp(cautionLamp, Fuel() < LowFuel);
                }
            }
            catch (Exception ex)
            {
                failed = true;
                UndertowPlugin.Log.LogError("Undertow: the live cockpit displays stopped (they keep their still pictures): " + ex);
                try { StopShowing(); } catch (Exception) { }
            }
        }

        private void OnDestroy()
        {
            try { StopShowing(); }
            finally
            {
                for (int i = 0; i < pictures.Length; i++)
                {
                    if (pictures[i] != null) { pictures[i].Release(); Destroy(pictures[i]); }
                    if (lit[i] != null) Destroy(lit[i]);
                }
            }
        }

        private void StopShowing()
        {
            showing = false;
            Lamp(gearLamp, false);
            Lamp(cautionLamp, false);
            var skin = aircraft ? aircraft.GetComponent<CockpitInteriorSkin>() : null;
            if (skin)
                for (int p = 0; p < Pages.Length; p++) skin.BindLiveMaterial(Pages[p], null);
            if (!interior || plain == null) return;
            interior.sharedMaterials=plain;
            var sections=aircraft ? aircraft.GetComponent<AircraftDamageVisual>() : null;
            if(sections) sections.SetInteriorMaterials(plain);
        }

        // ---------------------------------------------------------------- finding the displays
        private void Look()
        {
            nextLook = Time.time + 0.5f;
            looks++;
            Find(aircraft.transform);
            if (aircraft.partLookup != null)
                for (int i = 0; i < aircraft.partLookup.Count && (interior == null || sheet == null); i++)
                    if (aircraft.partLookup[i] != null) Find(aircraft.partLookup[i].transform);
            if (motion == null) motion = aircraft.GetComponent<AircraftMotion>();
            if ((interior != null && sheet != null) || looks >= 8)
            {
                searching = false;
                if (interior == null) enabled = false;                    // no interior of ours on this aircraft
            }
        }

        private void Find(Transform under)
        {
            Renderer[] all = under.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (!all[i] || CockpitInteriorSkin.UnderExterior(all[i].transform)) continue;
                if (interior == null && all[i].name == InteriorName && all[i].transform.parent) interior = all[i];
                else if (sheet == null && all[i].name.StartsWith(SheetPrefix, StringComparison.Ordinal)) sheet = all[i];
                else if (gearLamp == null && all[i].name == GearLampName) gearLamp = all[i];
                else if (cautionLamp == null && all[i].name == CautionLampName) cautionLamp = all[i];
            }
        }

        public static bool NeedsSyntheticLivePage(string page, bool foundOnOldInterior, bool hasReplacementSkin)
        {
            return hasReplacementSkin && !foundOnOldInterior && Array.IndexOf(Pages, page) >= 0;
        }

        internal Material LiveMaterial(string page)
        {
            int p = Array.IndexOf(Pages, page);
            return failed || p < 0 ? null : lit[p];
        }

        private void CreatePage(int p, Material template)
        {
            RenderTexture rt = pictures[p] = new RenderTexture(p == Systems ? SystemsWidth : W, H, 0, RenderTextureFormat.ARGB32);
            rt.name = "UT_Display_" + Pages[p];
            rt.useMipMap = false;
            rt.filterMode = FilterMode.Bilinear;
            rt.wrapMode = TextureWrapMode.Clamp;
            if (!rt.Create()) throw new InvalidOperationException("Cannot create " + rt.name);
            Material m = lit[p] = template ? new Material(template) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.name = "UT_IntMfd_" + Pages[p] + "_Live";
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", null);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.black);
            if (m.HasProperty("_Color")) m.SetColor("_Color", Color.black);
            m.DisableKeyword("_METALLICSPECGLOSSMAP");
            m.DisableKeyword("_METALLICGLOSSMAP");
            m.DisableKeyword("_NORMALMAP");
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", .85f);
            m.SetTexture("_EmissionMap", rt);
            m.SetTextureScale("_EmissionMap", Vector2.one);
            m.SetTextureOffset("_EmissionMap", Vector2.zero);
            m.SetColor("_EmissionColor", Color.white);
            m.EnableKeyword("_EMISSION");
            shown++;
        }

        private void Show(bool on)
        {
            if (on)
            {
                var skin = aircraft.GetComponent<CockpitInteriorSkin>();
                if (plain == null) plain = interior.sharedMaterials;
                if (live == null)
                {
                    live = (Material[])plain.Clone();
                    Material first = null;
                    for (int i = 0; i < plain.Length && !first; i++)
                        if (plain[i] && plain[i].name.IndexOf("IntMfd_", StringComparison.Ordinal) >= 0) first = plain[i];

                    for (int p = 0; p < Pages.Length; p++)
                    {
                        if (p == Systems && aircraft.definition.jsonKey != "UT_Skua") continue;
                        for (int i = 0; i < plain.Length; i++)
                        {
                            if (!plain[i] || !plain[i].name.EndsWith("IntMfd_" + Pages[p], StringComparison.Ordinal)) continue;
                            if (!lit[p]) CreatePage(p, plain[i]);
                            live[i] = lit[p];
                        }
                        // The frozen interior has no PFD slot. Keep pages ready even if the skin is added later.
                        if (NeedsSyntheticLivePage(Pages[p], lit[p] != null, skin != null) || (!lit[p] && first))
                            CreatePage(p, first);
                    }
                    UndertowPlugin.Log.LogInfo("Undertow: " + aircraft.definition.jsonKey + " cockpit displays: " + shown + " kinds of page drawn live while the cockpit view is on");
                }
                interior.sharedMaterials = live;
                if (skin)
                    for (int p = 0; p < Pages.Length; p++)
                        skin.BindLiveMaterial(Pages[p], lit[p]);
                nextDraw = 0f;
            }
            else
            {
                interior.sharedMaterials = plain;
                Lamp(gearLamp, false);
                Lamp(cautionLamp, false);
            }
            var sections=aircraft.GetComponent<AircraftDamageVisual>();
            if(sections) sections.SetInteriorMaterials(interior.sharedMaterials);
            showing = on;
        }

        private static void Lamp(Renderer lamp, bool on)
        {
            if (lamp != null && lamp.enabled != on) lamp.enabled = on;
        }

        private float Fuel()
        {
            try { return Mathf.Clamp01(aircraft.GetFuelLevel()); } catch (Exception) { return 1f; }
        }

        // ---------------------------------------------------------------- drawing
        private static readonly Color Back = C(3, 10, 5), Dim = C(11, 56, 26), Line = C(52, 238, 108), Soft = C(24, 152, 68), Green = C(78, 248, 128), Amber = C(230, 178, 60),
                                      White = C(214, 248, 224), SkyBlue = C(27, 95, 143), Earth = C(107, 74, 38), Red = C(239, 106, 91), Panel = C(6, 22, 11);
        // (the pictures are read as the light a display gives off, which the game takes as linear values: a colour as one
        // would write it for the screen has to be made linear first, or the pictures come out pale)
        // Keep the type initializer usable offline. Color.linear calls into the Unity player.
        private static float Linear(int channel)
        {
            double c = channel / 255.0;
            return (float)(c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4));
        }

        private static Color C(int r, int g, int b) { return new Color(Linear(r), Linear(g), Linear(b), 1f); }

        internal static bool Ink()
        {
            if (ink != null) return true;
            Shader s = Shader.Find("Hidden/Internal-Colored");
            if (s == null) s = Shader.Find("Sprites/Default");
            if (s == null) return false;
            ink = new Material(s);
            ink.hideFlags = HideFlags.HideAndDontSave;
            if (ink.HasProperty("_SrcBlend")) ink.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
            if (ink.HasProperty("_DstBlend")) ink.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
            if (ink.HasProperty("_Cull")) ink.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            if (ink.HasProperty("_ZWrite")) ink.SetInt("_ZWrite", 0);
            if (ink.HasProperty("_ZTest")) ink.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            return true;
        }

        private float Y(float y) { return Flip ? H - y : y; }

        private void Tri(Vector2 a, Vector2 b, Vector2 c, Color col)
        {
            GL.Color(col);
            GL.Vertex3(a.x, Y(a.y), 0f);
            GL.Vertex3(b.x, Y(b.y), 0f);
            GL.Vertex3(c.x, Y(c.y), 0f);
        }

        private void Box(float x, float y, float w, float h, Color col)
        {
            Vector2 a = new Vector2(x, y), b = new Vector2(x + w, y), c = new Vector2(x + w, y + h), d = new Vector2(x, y + h);
            Tri(a, b, c, col);
            Tri(a, c, d, col);
        }

        private void Frame(float x, float y, float w, float h, float t, Color col)
        {
            Box(x, y, w, t, col);
            Box(x, y + h - t, w, t, col);
            Box(x, y, t, h, col);
            Box(x + w - t, y, t, h, col);
        }

        private void Seg(Vector2 a, Vector2 b, float t, Color col)
        {
            Vector2 d = b - a;
            if (d.sqrMagnitude < 1e-6f) return;
            Vector2 n = new Vector2(-d.y, d.x).normalized * (t * 0.5f);
            Tri(a + n, b + n, b - n, col);
            Tri(a + n, b - n, a - n, col);
        }

        private void Fan(List<Vector2> p, Color col)
        {
            for (int i = 1; i + 1 < p.Count; i++) Tri(p[0], p[i], p[i + 1], col);
        }

        private void Ring(Vector2 c, float r, float t, Color col, int steps)
        {
            Vector2 before = c + new Vector2(0f, -r);
            for (int i = 1; i <= steps; i++)
            {
                float a = 2f * Mathf.PI * i / steps;
                Vector2 p = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * r;
                Seg(before, p, t, col);
                before = p;
            }
        }

        /// <summary>The part of a convex outline inside the half-plane n . p &lt;= d.</summary>
        private static void Clip(List<Vector2> poly, Vector2 n, float d, List<Vector2> into)
        {
            into.Clear();
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                float da = Vector2.Dot(n, a) - d, db = Vector2.Dot(n, b) - d;
                if (da <= 0f) into.Add(a);
                if ((da < 0f && db > 0f) || (da > 0f && db < 0f)) into.Add(a + (b - a) * (da / (da - db)));
            }
        }

        private readonly List<Vector2> polyA = new List<Vector2>(12), polyB = new List<Vector2>(12);

        /// <summary>A convex outline cut to a rectangle and filled.</summary>
        private void FillIn(List<Vector2> poly, float x0, float y0, float x1, float y1, Color col)
        {
            Clip(poly, new Vector2(-1f, 0f), -x0, polyB);
            Clip(polyB, new Vector2(1f, 0f), x1, polyA);
            Clip(polyA, new Vector2(0f, -1f), -y0, polyB);
            Clip(polyB, new Vector2(0f, 1f), y1, polyA);
            if (polyA.Count >= 3) Fan(polyA, col);
        }

        /// <summary>A line cut to a rectangle.</summary>
        private void SegIn(Vector2 a, Vector2 b, float t, float x0, float y0, float x1, float y1, Color col)
        {
            float u0 = 0f, u1 = 1f;
            Vector2 d = b - a;
            float[] p = { -d.x, d.x, -d.y, d.y }, q = { a.x - x0, x1 - a.x, a.y - y0, y1 - a.y };
            for (int i = 0; i < 4; i++)
            {
                if (Mathf.Abs(p[i]) < 1e-6f)
                {
                    if (q[i] < 0f) return;
                    continue;
                }
                float r = q[i] / p[i];
                if (p[i] < 0f) u0 = Mathf.Max(u0, r);
                else u1 = Mathf.Min(u1, r);
            }
            if (u0 >= u1) return;
            Seg(a + d * u0, a + d * u1, t, col);
        }

        // ---- the dot font: five by seven, capitals, figures and a few signs; one bit a dot, the leftmost the highest
        internal static readonly Dictionary<char, byte[]> Font = new Dictionary<char, byte[]>
        {
            { '0', new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E } }, { '1', new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E } },
            { '2', new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F } }, { '3', new byte[] { 0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E } },
            { '4', new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 } }, { '5', new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E } },
            { '6', new byte[] { 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E } }, { '7', new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 } },
            { '8', new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E } }, { '9', new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C } },
            { 'A', new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11 } }, { 'B', new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E } },
            { 'C', new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E } }, { 'D', new byte[] { 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C } },
            { 'E', new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F } }, { 'F', new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 } },
            { 'G', new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F } }, { 'H', new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 } },
            { 'I', new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E } }, { 'J', new byte[] { 0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C } },
            { 'K', new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 } }, { 'L', new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F } },
            { 'M', new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 } }, { 'N', new byte[] { 0x11, 0x11, 0x19, 0x15, 0x13, 0x11, 0x11 } },
            { 'O', new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E } }, { 'P', new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 } },
            { 'Q', new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D } }, { 'R', new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 } },
            { 'S', new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E } }, { 'T', new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 } },
            { 'U', new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E } }, { 'V', new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 } },
            { 'W', new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x15, 0x0A } }, { 'X', new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 } },
            { 'Y', new byte[] { 0x11, 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04 } }, { 'Z', new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F } },
            { '.', new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C } }, { '-', new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 } },
            { '/', new byte[] { 0x00, 0x01, 0x02, 0x04, 0x08, 0x10, 0x00 } }, { '%', new byte[] { 0x18, 0x19, 0x02, 0x04, 0x08, 0x13, 0x03 } },
            { ':', new byte[] { 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00 } }, { '+', new byte[] { 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00 } }
        };

        /// <summary>Words in the dot font: s = the size of a dot; anchor 0 = x is the left end, 1 the middle, 2 the right end; y is the top.</summary>
        private void Text(float x, float y, string s, float size, Color col, int anchor)
        {
            float width = s.Length * 6f * size - size;
            float at = anchor == 1 ? x - width * 0.5f : anchor == 2 ? x - width : x;
            for (int i = 0; i < s.Length; i++)
            {
                byte[] g;
                if (Font.TryGetValue(s[i], out g))
                    for (int r = 0; r < 7; r++)
                        for (int b = 0; b < 5; b++)
                            if ((g[r] & (0x10 >> b)) != 0) Box(at + b * size, y + r * size, size, size, col);
                at += 6f * size;
            }
        }

        private static string Num(float v) { return Mathf.RoundToInt(v).ToString(System.Globalization.CultureInfo.InvariantCulture); }
        private static string Num1(float v) { return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture); }

        private void Begin(RenderTexture rt)
        {
            Graphics.SetRenderTarget(rt);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0f, rt.width, H, 0f);
            GL.Clear(true, true, Back);
            ink.SetPass(0);
            GL.Begin(GL.TRIANGLES);
        }

        private void End(int width = W)
        {
            Frame(3f, 3f, width - 6f, H - 6f, 2f, Dim);
            GL.End();
            GL.PopMatrix();
        }

        private void Keys(string[] labels, int on)
        {
            float w = (W - 24f) / labels.Length;
            for (int i = 0; i < labels.Length; i++)
            {
                float x = 12f + i * w + 3f;
                if (i == on) Box(x, H - 30f, w - 6f, 20f, Dim);
                Frame(x, H - 30f, w - 6f, 20f, 1.5f, i == on ? Line : Soft);
                Text(x + (w - 6f) * 0.5f, H - 25f, labels[i], 1.5f, i == on ? White : Soft, 1);
            }
        }

        private static readonly string[] MainKeys = { "PFD", "NAV", "ENG", "SYS", "MSN" };
        private static readonly string[] Compass = { "N", "03", "06", "E", "12", "15", "S", "21", "24", "W", "30", "33" };

        private void Draw()
        {
            if (!Ink()) throw new InvalidOperationException("Cockpit display ink shader unavailable");
            Transform t = aircraft.transform;
            Vector3 up = t.InverseTransformDirection(Vector3.up), fwd = t.forward;
            float pitch = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg, heading = t.eulerAngles.y;
            Vector3 v = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
            float speed = v.magnitude * 3.6f, height = t.position.y - Datum.LocalSeaY;
            RenderTexture before = RenderTexture.active;
            try
            {
                if (pictures[0] != null) { Begin(pictures[0]); Flight(up, pitch, heading, speed, height, v.y); End(); }
                // (an aircraft with anti-submarine equipment has its tactical page on the navigation display: Display/AswStation.cs)
                if (pictures[1] != null && !Undertow.Display.AswStation.CockpitPage(aircraft, pictures[1])) { Begin(pictures[1]); Navigation(heading, v); End(); }
                if (pictures[2] != null) { Begin(pictures[2]); Engines(); End(); }
                if (pictures[Systems]) { Begin(pictures[Systems]); SystemsPage(); End(SystemsWidth); }
                if (pictures[3] != null) { Begin(pictures[3]); Standby(up, pitch, heading, speed, height); End(); }
            }
            finally
            {
                RenderTexture.active = before;
            }
        }

        // ---- flight: the horizon as the pilot would see it, speed and height on tapes, the heading under it
        private void Flight(Vector3 up, float pitch, float heading, float speed, float height, float climb)
        {
            const float cx = 256f, cy = 172f, r = 122f, perDegree = 4.4f;
            float x0 = cx - r, y0 = cy - r, x1 = cx + r, y1 = cy + r;
            // towards the sky on the display: where "up" in the world lies across the panel (x to the right, y down)
            Vector2 sky = new Vector2(up.x, -up.y);
            if (sky.sqrMagnitude < 1e-6f) sky = new Vector2(0f, -1f);
            sky.Normalize();
            Vector2 along = new Vector2(-sky.y, sky.x), origin = new Vector2(cx, cy) - sky * (pitch * perDegree);
            polyA.Clear();
            List<Vector2> half = new List<Vector2>(4);
            half.Add(origin - along * 900f);
            half.Add(origin + along * 900f);
            half.Add(origin + along * 900f + sky * 1800f);
            half.Add(origin - along * 900f + sky * 1800f);
            FillIn(half, x0, y0, x1, y1, SkyBlue);
            half.Clear();
            half.Add(origin - along * 900f);
            half.Add(origin + along * 900f);
            half.Add(origin + along * 900f - sky * 1800f);
            half.Add(origin - along * 900f - sky * 1800f);
            FillIn(half, x0, y0, x1, y1, Earth);
            SegIn(origin - along * 900f, origin + along * 900f, 2.5f, x0, y0, x1, y1, White);
            for (int p = -60; p <= 60; p += 10)
            {
                if (p == 0) continue;
                float w = p % 20 == 0 ? 46f : 28f;
                Vector2 c = origin + sky * (p * perDegree);
                SegIn(c - along * w, c + along * w, 1.8f, x0, y0, x1, y1, White);
                Vector2 label = c + along * (w + 14f);
                if (label.x > x0 + 12f && label.x < x1 - 12f && label.y > y0 + 8f && label.y < y1 - 8f) Text(label.x, label.y - 5f, Num(Mathf.Abs(p)), 1.5f, White, 1);
            }
            Frame(x0, y0, 2f * r, 2f * r, 2f, Soft);
            // the aircraft itself, fixed in the middle
            Seg(new Vector2(cx - 70f, cy), new Vector2(cx - 26f, cy), 4f, Amber);
            Seg(new Vector2(cx - 26f, cy), new Vector2(cx - 16f, cy + 12f), 4f, Amber);
            Seg(new Vector2(cx + 70f, cy), new Vector2(cx + 26f, cy), 4f, Amber);
            Seg(new Vector2(cx + 26f, cy), new Vector2(cx + 16f, cy + 12f), 4f, Amber);
            Box(cx - 4f, cy - 4f, 8f, 8f, Amber);
            Tape(40f, cy, r, speed, 10f, 20f, true, "KM/H");
            Tape(404f, cy, r, height, 20f, 100f, false, "M");
            // heading strip
            float sy = y1 + 14f;
            Box(x0, sy, 2f * r, 30f, Panel);
            Frame(x0, sy, 2f * r, 30f, 1.5f, Soft);
            for (int i = -9; i <= 9; i++)
            {
                float mark = Mathf.Round(heading / 10f) * 10f + i * 10f, x = cx + Mathf.DeltaAngle(heading, mark) * 2.7f;
                if (x < x0 + 6f || x > x1 - 6f) continue;
                Seg(new Vector2(x, sy), new Vector2(x, sy + 8f), 1.5f, Soft);
                int k = ((Mathf.RoundToInt(mark) % 360) + 360) % 360;
                if (k % 30 == 0 && x > x0 + 16f && x < x1 - 16f) Text(x, sy + 14f, Compass[k / 30], 1.6f, Soft, 1);
            }
            Tri(new Vector2(cx - 8f, sy - 6f), new Vector2(cx + 8f, sy - 6f), new Vector2(cx, sy + 4f), White);
            Text(cx, sy + 38f, Num(((heading % 360f) + 360f) % 360f).PadLeft(3, '0'), 2.2f, White, 1);
            Text(14f, 12f, "ATT", 1.8f, Green, 0);
            Text(498f, 12f, "RAD ALT " + Num(Mathf.Max(0f, aircraft.radarAlt)), 1.6f, Green, 2);
            Text(14f, sy + 38f, "VS " + (climb >= 0f ? "+" : "-") + Num1(Mathf.Abs(climb)), 1.6f, Soft, 0);
            Text(498f, sy + 38f, "G " + Num1(aircraft.gForce), 1.6f, Soft, 2);
            Keys(MainKeys, 0);
        }

        private void Tape(float x, float cy, float r, float value, float step, float big, bool marksRight, string unit)
        {
            Box(x, cy - r, 68f, 2f * r, Panel);
            Frame(x, cy - r, 68f, 2f * r, 1.5f, Soft);
            float per = 22f / step;
            for (int i = -6; i <= 6; i++)
            {
                float mark = Mathf.Round(value / step) * step + i * step, y = cy - (mark - value) * per;
                if (y < cy - r + 8f || y > cy + r - 6f) continue;
                Seg(new Vector2(x + (marksRight ? 54f : 0f), y), new Vector2(x + (marksRight ? 68f : 14f), y), 1.5f, Soft);
                if (Mathf.Abs(Mathf.Round(mark / big) * big - mark) < 0.01f && Mathf.Abs(y - cy) > 22f) Text(marksRight ? x + 48f : x + 20f, y - 5f, Num(mark), 1.5f, Soft, marksRight ? 2 : 0);
            }
            Box(x - 2f, cy - 14f, 72f, 28f, Back);
            Frame(x - 2f, cy - 14f, 72f, 28f, 1.5f, White);
            Text(x + 34f, cy - 8f, Num(value), 2.2f, White, 1);
            Text(x + 34f, cy - r - 16f, unit, 1.5f, Soft, 1);
        }

        // ---- navigation: a compass card that turns under a fixed mark, the track made good, the speed over the ground
        private void Navigation(float heading, Vector3 velocity)
        {
            Vector2 c = new Vector2(256f, 200f);
            const float r = 150f;
            Ring(c, r, 2f, Soft, 72);
            Ring(c, r * 0.5f, 1f, Dim, 48);
            for (int a = 0; a < 360; a += 10)
            {
                float th = (a - heading) * Mathf.Deg2Rad;
                Vector2 d = new Vector2(Mathf.Sin(th), -Mathf.Cos(th));
                Seg(c + d * r, c + d * (r - (a % 30 == 0 ? 14f : 8f)), 1.6f, Soft);
                if (a % 30 == 0) { Vector2 at = c + d * (r - 30f); Text(at.x, at.y - 6f, Compass[a / 30], a % 90 == 0 ? 2.2f : 1.7f, a % 90 == 0 ? White : Soft, 1); }
            }
            float ground = new Vector2(velocity.x, velocity.z).magnitude;
            if (ground > 2f)
            {
                // the track made good: where the aircraft is going over the ground, against where its nose points
                float track = Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg, th = (track - heading) * Mathf.Deg2Rad;
                Vector2 d = new Vector2(Mathf.Sin(th), -Mathf.Cos(th));
                Seg(c + d * 24f, c + d * (r - 18f), 2f, Green);
                Tri(c + d * (r - 4f), c + d * (r - 20f) + new Vector2(-d.y, d.x) * 7f, c + d * (r - 20f) - new Vector2(-d.y, d.x) * 7f, Green);
                Text(498f, 372f - 14f, "TRK " + Num(((track % 360f) + 360f) % 360f).PadLeft(3, '0'), 1.7f, Green, 2);
            }
            Tri(new Vector2(c.x - 9f, c.y - r - 14f), new Vector2(c.x + 9f, c.y - r - 14f), new Vector2(c.x, c.y - r + 2f), White);
            Tri(new Vector2(c.x, c.y - 14f), new Vector2(c.x + 9f, c.y + 10f), new Vector2(c.x - 9f, c.y + 10f), Amber);
            Box(c.x - 34f, 8f, 68f, 26f, Back);
            Frame(c.x - 34f, 8f, 68f, 26f, 1.5f, White);
            Text(c.x, 14f, Num(((heading % 360f) + 360f) % 360f).PadLeft(3, '0'), 2.2f, White, 1);
            Text(14f, 12f, "NAV", 1.8f, Green, 0);
            Text(14f, 372f - 14f, "GS " + Num(ground * 3.6f), 1.7f, Soft, 0);
            Keys(MainKeys, 1);
        }

        // ---- engines, fuel, gear: what the aircraft's own parts report
        // The overview and the auxiliary page share the same telemetry sample.
        private readonly float[] engineRatios = new float[2];

        private void SystemsPage()
        {
            float fuel = Fuel();
            Text(32, 26, "SKUA  /  SYSTEMS", 5, Green, 0);
            Text(852, 26, aircraft.gearDeployed ? "GEAR DOWN" : "GEAR UP", 5, White, 2);
            Box(28, 84, 828, 3, Soft);
            for (int i = 0; i < 2; ++i)
            {
                float x = 162 + 280 * i;
                float rpm = i < turning.Count ? engineRatios[i] : 0;
                Color color = rpm > 1.005f ? Amber : Green;
                Vector2 center = new Vector2(x, 230);
                for (int j = 0; j < 44; ++j)
                {
                    float a = (145 + j * 5.68f) * Mathf.Deg2Rad;
                    Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    Seg(center + dir * 94, center + dir * 110, 9, j < rpm * 40 ? color : Dim);
                }
                Text(x, 211, Num(rpm * 100) + "%", 6, White, 1);
                Text(x, 328, i == 0 ? "L N1" : "R N1", 5, Green, 1);
            }
            Color tank = fuel < LowFuel ? Amber : Green;
            Frame(612, 119, 230, 246, 3, Soft);
            Text(727, 150, "FUEL", 5, tank, 1);
            Text(727, 214, Num(fuel * 100) + "%", 7, White, 1);
            Box(634, 298, 186, 34, Dim);
            Box(634, 298, 186 * fuel, 34, tank);
        }

        private void Engines()
        {
            // (what turns. The game keeps two lists on an aircraft: the engines proper - jets, turbines, piston engines - and
            // what gives the thrust - propellers, fans, a helicopter's rotor shafts. The page shows the engines, and of
            // the second list the rotor shafts; an aircraft with nothing in the first list gets the second list whole.
            // All of them report how fast they turn, as a share of their rated speed.)
            turning.Clear();
            try
            {
                if (aircraft.engineStates != null)
                    for (int i = 0; i < aircraft.engineStates.Count; i++)
                        if (aircraft.engineStates[i] != null && !turning.Contains(aircraft.engineStates[i])) turning.Add(aircraft.engineStates[i]);
                bool none = turning.Count == 0;
                if (aircraft.engines != null)
                    for (int i = 0; i < aircraft.engines.Count; i++)
                        if (aircraft.engines[i] != null && !turning.Contains(aircraft.engines[i]) && (none || IsRotor(aircraft.engines[i]))) turning.Add(aircraft.engines[i]);
            }
            catch (Exception) { }
            int n = Mathf.Min(turning.Count, 4), engines = 0, rotors = 0;
            const float top = 70f, h = 190f;
            for (int i = 0; i < n; i++)
            {
                float ratio = 0f;
                bool rotor = IsRotor(turning[i]);
                try { ratio = Mathf.Clamp(turning[i].GetRPMRatio(), 0f, BarFull); } catch (Exception) { }
                if (i < engineRatios.Length) engineRatios[i] = ratio;
                string name = rotor ? "RTR " + (++rotors) : "ENG " + (++engines);
                Bar(40f + i * 64f, top, h, ratio, name, ratio > 1.005f ? Amber : rotor ? Line : Green, true);
            }
            lastEngines = engines;
            lastRotors = rotors;
            float throttle = 0f;
            try { ControlInputs inputs = aircraft.GetInputs(); if (inputs != null) throttle = Mathf.Clamp01(inputs.throttle); } catch (Exception) { }
            Bar(40f + Mathf.Max(n, 1) * 64f + 20f, top, h, throttle, "THR", Line, false);
            if (motion != null && motion.RotorRate > 1f) Text(40f, top + h + 44f, "ROTOR " + Num(motion.RotorRate / 6f) + " RPM", 1.8f, White, 0);
            float fuel = 0f, quantity = 0f;
            try { fuel = Mathf.Clamp01(aircraft.GetFuelLevel()); quantity = aircraft.GetFuelQuantity(); } catch (Exception) { }
            Text(380f, 52f, "FUEL", 1.8f, Soft, 0);
            Box(380f, top, 40f, h, Panel);
            Frame(380f, top, 40f, h, 1.5f, Soft);
            Box(383f, top + h * (1f - fuel) + 1f, 34f, Mathf.Max(0f, h * fuel - 2f), fuel < 0.2f ? Amber : Green);
            Text(400f, top + h + 10f, Num(fuel * 100f) + "%", 1.8f, White, 1);
            Text(498f, top + 6f, Num(quantity), 2f, White, 2);
            Text(498f, top + 26f, "KG", 1.5f, Soft, 2);
            bool down = aircraft.gearDeployed;
            Text(498f, top + h - 30f, "GEAR", 1.6f, Soft, 2);
            Text(498f, top + h - 14f, down ? "DOWN" : "UP", 2f, down ? Green : White, 2);
            Text(14f, 12f, "ENG", 1.8f, Green, 0);
            Keys(MainKeys, 2);
        }

        // ---- the standby display: a small horizon, and the speed, the height and the heading as figures
        private void Standby(Vector3 up, float pitch, float heading, float speed, float height)
        {
            const float cx = 256f, cy = 186f, r = 150f, perDegree = 5.5f;
            float x0 = cx - r, y0 = cy - r, x1 = cx + r, y1 = cy + r;
            Vector2 sky = new Vector2(up.x, -up.y);
            if (sky.sqrMagnitude < 1e-6f) sky = new Vector2(0f, -1f);
            sky.Normalize();
            Vector2 along = new Vector2(-sky.y, sky.x), origin = new Vector2(cx, cy) - sky * (pitch * perDegree);
            List<Vector2> half = new List<Vector2>(4);
            half.Add(origin - along * 900f);
            half.Add(origin + along * 900f);
            half.Add(origin + along * 900f + sky * 1800f);
            half.Add(origin - along * 900f + sky * 1800f);
            FillIn(half, x0, y0, x1, y1, SkyBlue);
            half.Clear();
            half.Add(origin - along * 900f);
            half.Add(origin + along * 900f);
            half.Add(origin + along * 900f - sky * 1800f);
            half.Add(origin - along * 900f - sky * 1800f);
            FillIn(half, x0, y0, x1, y1, Earth);
            SegIn(origin - along * 900f, origin + along * 900f, 3.5f, x0, y0, x1, y1, White);
            for (int p = -40; p <= 40; p += 10)
            {
                if (p == 0) continue;
                float w = p % 20 == 0 ? 56f : 34f;
                Vector2 c = origin + sky * (p * perDegree);
                SegIn(c - along * w, c + along * w, 2.4f, x0, y0, x1, y1, White);
            }
            Frame(x0, y0, 2f * r, 2f * r, 2.5f, Soft);
            Seg(new Vector2(cx - 90f, cy), new Vector2(cx - 34f, cy), 5f, Amber);
            Seg(new Vector2(cx - 34f, cy), new Vector2(cx - 22f, cy + 14f), 5f, Amber);
            Seg(new Vector2(cx + 90f, cy), new Vector2(cx + 34f, cy), 5f, Amber);
            Seg(new Vector2(cx + 34f, cy), new Vector2(cx + 22f, cy + 14f), 5f, Amber);
            Box(cx - 5f, cy - 5f, 10f, 10f, Amber);
            Figure(8f, cy, Num(speed), "KM/H");
            Figure(412f, cy, Num(height), "M");
            Text(cx, 368f, "HDG " + Num(((heading % 360f) + 360f) % 360f).PadLeft(3, '0'), 4f, Green, 1);
        }

        private void Figure(float x, float cy, string value, string unit)
        {
            Box(x, cy - 24f, 92f, 48f, Back);
            Frame(x, cy - 24f, 92f, 48f, 2f, White);
            Text(x + 46f, cy - 12f, value, value.Length > 4 ? 2.6f : 3.4f, White, 1);
            Text(x + 46f, cy - 46f, unit, 2.2f, Soft, 1);
        }

        /// <summary>How much a bar with a limit mark holds: its top is this share of the rated value, the red mark is at 1.</summary>
        private const float BarFull = 1.1f;
        private readonly List<IEngine> turning = new List<IEngine>();
        private int lastEngines, lastRotors;
        /// <summary>What the engine page showed when it was last drawn (for tests).</summary>
        public string EnginePage { get { return lastEngines + " engines and " + lastRotors + " rotors"; } }

        private static bool IsRotor(IEngine e)
        {
            return e != null && e.GetType().Name.IndexOf("Rotor", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// A bar with its name above and its value below, in percent. With a limit, the bar reaches a little beyond the
        /// rated value (a red mark across it), so that what runs over its limit shows as such.
        /// </summary>
        private void Bar(float x, float top, float h, float ratio, string name, Color col, bool limit)
        {
            float full = limit ? BarFull : 1f, fill = Mathf.Clamp01(ratio / full);
            Box(x, top, 30f, h, Panel);
            Frame(x, top, 30f, h, 1.5f, Soft);
            Box(x + 3f, top + h * (1f - fill) + 1f, 24f, Mathf.Max(0f, h * fill - 2f), col);
            if (limit) Seg(new Vector2(x - 4f, top + h * (1f - 1f / full)), new Vector2(x + 34f, top + h * (1f - 1f / full)), 2f, Red);
            Text(x + 15f, top - 16f, name, 1.4f, Soft, 1);
            Text(x + 15f, top + h + 10f, Num(ratio * 100f), 1.9f, White, 1);
        }
    }
}
