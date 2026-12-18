// Undertow - the tactical display of the aircraft of our own.
//
// The game draws an aircraft's cockpit displays as one picture (1024 x 512): a canvas with a panel for each thing shown
// - the radar picture with its keys, the stores, fuel and heat, the state of the systems, a small flight instrument,
// the engines - laid out for the screens of that aircraft's cockpit, each of which shows a part of the picture. An
// aircraft of ours is built on a stock airframe and gets that airframe's display with it: laid out for another
// cockpit, with the other aircraft's outline on the stores panel.
//
// This component gives our aircraft a display of their own. It leaves the game's panels as they are - they go on
// showing what the game tells them to - and only lays them out anew, as pages that fit our displays, and puts our
// aircraft's own outline on the stores panel:
//
//   main      the radar picture with its keys, the target camera, the landing camera
//   weapons   the stores on the aircraft's own outline, fuel, heat, throttle, mass (on the Angler also the state of
//             the systems and the small flight instrument)
//   nozzle    legacy UV tile now carries Skua propulsion and ASW status
//   systems   Skua: the state of the systems
//
// Where a page lies in the picture is laid down here (Pages); the content pack's display sheets show those same
// parts (art/tools/interior_layouts.js, TAC_PAGES - the two have to agree). What the stock display has and our
// cockpit has no use for (the donor's engine panels: our own engine page is drawn by CockpitDisplays.cs) is moved off
// the picture.
//
// If the game's display is ever put together differently, a piece that is not found is left out and named in the log.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Undertow.Content
{
    public class TacDisplay : MonoBehaviour
    {
        private enum Do { Fit, Size, Position, PositionX, Scale, AnchorRight, Shift, Off, Hide, Long }

        private class Step
        {
            public string Path;
            public Do What;
            public float A, B, C, D, Turn;
            public Step(string path, Do what, float a = 0f, float b = 0f, float c = 0f, float d = 0f, float turn = 0f) { Path = path; What = what; A = a; B = b; C = c; D = d; Turn = turn; }
        }

        private class Recipe
        {
            public string Profile;              // the outline picture (a resource of this assembly: tac_profile_<name>.png)
            public string ProfilePath;          // the piece that shows it
            // Where the stores' marks lie on our outline, if the panel has marks: each station's place on the aircraft
            // seen from ahead (metres to starboard, metres up, as the design has them), in the order of the panel's
            // marks. Drawing says how the outline was drawn (art/tools/tac_profile.js prints it): the drawing's width
            // and height, its points to the metre, the row of the ground.
            public Vector2[] Stores;
            public Vector4 Drawing;
            public Step[] Steps;
        }

        /// <summary>The pages of the picture, in its own measure from the lower left corner: x, y, width, height.</summary>
        public static readonly Dictionary<string, Rect> Pages = new Dictionary<string, Rect>
        {
            { "main", new Rect(0f, 128f, 472f, 384f) },
            { "weapons", new Rect(476f, 128f, 472f, 384f) },
            { "nozzle", new Rect(0f, 0f, 157f, 128f) },
            { "systems", new Rect(160f, 0f, 104f, 128f) }
        };

        private static readonly Dictionary<string, Recipe> Recipes = new Dictionary<string, Recipe>
        {
            {
                // on the Ibis's display (tacScreen_UtilityHelo1): its stores, status and systems panels lie on their side
                // there, for screens mounted sideways - here they stand upright
                "UT_Angler", new Recipe
                {
                    Profile = "Angler", ProfilePath = "WeaponPanel/frontProfile",
                    Steps = new[]
                    {
                        // main: the frame as wide as the page, the radar picture against its right edge (clear of the keys)
                        new Step("Border", Do.Size, 472f, 384f),
                        new Step("MainPanel", Do.Fit, 2f, 130f, 468f, 380f),
                        new Step("TargetCam", Do.Fit, 2f, 130f, 468f, 380f),
                        new Step("LandingCam", Do.Fit, 2f, 130f, 468f, 380f),
                        // weapons: the stores above, beside them the small flight instrument; fuel, heat and collective below, beside them the systems
                        new Step("WeaponPanel", Do.Fit, 476f, 296f, 293f, 216f),
                        // (the outline's piece reaches above its panel, which now lies along the picture's upper edge)
                        new Step("WeaponPanel/frontProfile", Do.Position, 0f, 0f),
                        new Step("BasicFlightInstrument", Do.Fit, 773f, 296f, 175f, 216f),
                        new Step("StatusGauges", Do.Fit, 476f, 128f, 227f, 168f),
                        new Step("LeftPanel/WeaponCMStatus", Do.Fit, 710f, 130f, 236f, 130f),
                        new Step("LeftPanel/SystemIcons", Do.Fit, 710f, 263f, 236f, 30f),
                        new Step("TelemetryPanel_L", Do.Off),
                        new Step("TelemetryPanel_R", Do.Off)
                    }
                }
            },
            {
                // on the Medusa's display (tacScreen_EW1)
                "UT_Skua", new Recipe
                {
                    Profile = "Skua", ProfilePath = "WeaponPanel/frontProfile",
                    // Keep the donor indices. Slots 3 and 4 have no counterpart on Skua.
                    Stores = new[]
                    {
                        new Vector2(12.6f, 3.64f), new Vector2(6.4f, 3.0f), new Vector2(0f, 2.3f), new Vector2(0f, 1.45f),
                        new Vector2(0f, 0.65f), new Vector2(-6.4f, 3.0f), new Vector2(-12.6f, 3.64f)
                    },
                    Drawing = new Vector4(640f, 160f, 19.7368f, 155f),
                    Steps = new[]
                    {
                        // main: the radar picture ends with the page, the frame goes round the page alone
                        new Step("Radar", Do.Scale, 0.734f),
                        new Step("Border", Do.AnchorRight, 472f),
                        new Step("VertDivider", Do.Hide),
                        new Step("MainRight/HorizDivider", Do.Hide),
                        new Step("TargetCam", Do.Scale, 1.311f),
                        new Step("LandingCam", Do.Scale, 1.311f),
                        // Both the label boxes and the independent profile markers belong to the donor.
                        new Step("WeaponPanel", Do.Fit, 506f, 321f, 412f, 185f),
                        new Step("WeaponPanel/Box_Laser", Do.Hide),
                        new Step("WeaponPanel/Box_Radome", Do.Hide),
                        new Step("WeaponPanel/frontProfile/hardpoint3", Do.Hide),
                        new Step("WeaponPanel/frontProfile/hardpoint4", Do.Hide),
                        new Step("StatusGauges", Do.Fit, 491.5f, 135f, 441f, 182f),
                        new Step("TimeObject", Do.Shift, -85f, 0f),
                        new Step("nozzleGauge", Do.Hide),
                        // EW1 0.35 groups the vertical weapon/IR strip with SystemIcons.
                        // Retire the redundant strip and fit the icons on their own tile.
                        new Step("StatusPanel/WeaponCMStatus", Do.Hide),
                        new Step("StatusPanel/SystemIcons", Do.Fit, 160f, 0f, 104f, 128f),
                        new Step("EngPanel1", Do.Off),
                        new Step("EngPanel2", Do.Off),
                        new Step("BasicFlightInstrument", Do.Off)
                    }
                }
            }
        };

        private static bool failed;
        private static readonly Dictionary<string, Sprite> profiles = new Dictionary<string, Sprite>();

        internal Aircraft aircraft;
        internal string key;
        private RectTransform root;
        private int applied;
        private float again;

        /// <summary>What was done to the display of this aircraft (for logs and tests).</summary>
        public string Report { get; private set; }

        internal static void Install(Harmony harmony)
        {
            SkuaInstruments.Install(harmony);
            Type screen = AccessTools.TypeByName("TacScreen");
            MethodInfo initialize = screen != null ? AccessTools.Method(screen, "Initialize") : null;
            if (initialize == null) throw new MissingMethodException("TacScreen.Initialize");
            harmony.Patch(initialize, null, new HarmonyMethod(typeof(TacDisplay), "Initialize_Postfix"));
        }

        // ReSharper disable once InconsistentNaming
        private static void Initialize_Postfix(MonoBehaviour __instance, Aircraft aircraft)
        {
            if (failed) return;
            try
            {
                if (__instance == null || aircraft == null || aircraft.definition == null) return;
                string k = aircraft.definition.jsonKey;
                if (k == null || !Recipes.ContainsKey(k) || __instance.GetComponent<TacDisplay>() != null) return;
                TacDisplay d = __instance.gameObject.AddComponent<TacDisplay>();
                d.aircraft = aircraft;
                d.key = k;
            }
            catch (Exception ex)
            {
                failed = true;
                UndertowPlugin.Log.LogError("Undertow: the tactical display of our aircraft could not be laid out (it stays the donor's): " + ex);
            }
        }

        private void Start()
        {
            Apply();
        }

        private void Update()
        {
            // (once more a little later: the display's own parts settle in their first frames)
            if (applied == 1 && Time.unscaledTime >= again) Apply();
            if (applied >= 2) enabled = false;
        }

        // The 0.35 display puts the stores and instrument pages in a subcanvas.
        private Transform Page(string path)
        {
            var direct=root.Find(path);
            if(direct) return direct;
            foreach(var group in GetComponentsInChildren<RectTransform>(true)){
                var found=group.Find(path);
                if(found) return found;
            }
            return null;
        }

        private void Apply()
        {
            if (failed) { applied = 2; return; }
            try
            {
                Recipe recipe = Recipes[key];
                Canvas canvas = GetComponentInChildren<Canvas>(true);
                root = canvas != null ? canvas.transform as RectTransform : null;
                if (root == null) { Report = "no canvas"; applied = 2; return; }
                if(SkuaInstruments.Matches(key)){
                    // Layout rebuilds run after Update. Otherwise 0.35 restores
                    // WeaponCMStatus over the nozzle tile even after a second Fit.
                    var status=root.Find("StatusPanel") as RectTransform;
                    if(status){
                        var layout=status.GetComponent<VerticalLayoutGroup>();
                        if(layout)layout.enabled=false;
                        status.localRotation=Quaternion.identity;
                        // EW1 normally obtains its icon width from that layout.
                        // Give the four status buttons a self-contained 2x2 grid.
                        var icons=status.Find("SystemIcons") as RectTransform;
                        var grid=icons?icons.GetComponent<GridLayoutGroup>():null;
                        if(grid){
                            icons.anchorMin=icons.anchorMax=icons.pivot=new Vector2(.5f,.5f);
                            icons.sizeDelta=new Vector2(104,64);
                            grid.padding=new RectOffset();
                            grid.constraint=GridLayoutGroup.Constraint.FixedColumnCount;
                            grid.constraintCount=2;
                            grid.cellSize=new Vector2(50,30);
                            grid.spacing=new Vector2(4,4);
                            LayoutRebuilder.ForceRebuildLayoutImmediate(icons);
                        }
                    }
                }
                int done = 0;
                List<string> missing = new List<string>();
                for (int i = 0; i < recipe.Steps.Length; i++)
                {
                    Step s = recipe.Steps[i];
                    RectTransform p = Page(s.Path) as RectTransform;
                    if (p == null) { missing.Add(s.Path); continue; }
                    // (a piece that is moved by its place, not by its anchors, is moved once only)
                    if (applied == 0 || s.What != Do.Shift) Place(p, s);
                    done++;
                }
                if (applied == 0)
                {
                    var black = new GameObject("UT_Tac_Back",typeof(RectTransform),typeof(Image));
                    black.layer=root.gameObject.layer;
                    var back=(RectTransform)black.transform;
                    back.SetParent(root,false);
                    back.SetAsFirstSibling();
                    back.anchorMin=Vector2.zero;back.anchorMax=Vector2.one;
                    back.offsetMin=back.offsetMax=Vector2.zero;
                    var image=black.GetComponent<Image>();
                    image.color=Color.black;image.raycastTarget=false;
                }
                if(SkuaInstruments.Matches(key)) SkuaInstruments.Tile(root,aircraft,Pages["nozzle"]);
                string outline = Outline(recipe);
                Report = done + " of " + recipe.Steps.Length + " pieces laid out as pages of our own" + (missing.Count > 0 ? " (not found: " + string.Join(", ", missing.ToArray()) + ")" : "") + "; " + outline;
                if (applied == 0)
                {
                    if (missing.Count > 0) UndertowPlugin.Log.LogWarning("Undertow: " + key + " tactical display: " + Report);
                    else UndertowPlugin.Log.LogInfo("Undertow: " + key + " tactical display: " + Report);
                }
                applied++;
                again = Time.unscaledTime + 0.5f;
            }
            catch (Exception ex)
            {
                failed = true;
                applied = 2;
                UndertowPlugin.Log.LogError("Undertow: the tactical display of our aircraft could not be laid out (it stays as it is): " + ex);
            }
        }

        private void Place(RectTransform p, Step s)
        {
            switch (s.What)
            {
                case Do.Fit:
                    Fit(p, new Rect(s.A, s.B, s.C, s.D), s.Turn);
                    break;
                case Do.Size:
                    p.sizeDelta = new Vector2(s.A, s.B);
                    break;
                case Do.Position:
                    p.anchoredPosition = new Vector2(s.A, s.B);
                    break;
                case Do.PositionX:
                    p.anchoredPosition = new Vector2(s.A, p.anchoredPosition.y);
                    break;
                case Do.Scale:
                    p.localScale = new Vector3(s.A, s.A, 1f);
                    break;
                case Do.AnchorRight:
                    // a piece stretched across the picture: now it ends A units from the left
                    p.anchorMax = new Vector2(s.A / root.rect.width, p.anchorMax.y);
                    break;
                case Do.Shift:
                    p.localPosition += new Vector3(s.A, s.B, 0f);
                    break;
                case Do.Off:
                    // off the picture, far to the right (it stays what it is: the game goes on feeding it)
                    Fit(p, new Rect(root.rect.width + 600f, 0f, p.rect.width, p.rect.height), p.localEulerAngles.z, true);
                    break;
                case Do.Hide:
                    p.gameObject.SetActive(false);
                    break;
                case Do.Long:
                    p.sizeDelta = new Vector2(p.sizeDelta.x, s.A);
                    break;
            }
        }

        /// <summary>
        /// Puts a piece into a box of the picture (given from the picture's lower left corner): turned as said, as large
        /// as the box lets it be without changing its shape, in the middle of the box.
        /// </summary>
        private void Fit(RectTransform p, Rect box, float turn, bool keepScale = false)
        {
            p.localRotation = Quaternion.Euler(0f, 0f, turn);
            Vector2 size = p.rect.size;
            bool onSide = Mathf.Abs(Mathf.DeltaAngle(turn, 90f)) < 1f || Mathf.Abs(Mathf.DeltaAngle(turn, 270f)) < 1f;
            float w = Mathf.Max(onSide ? size.y : size.x, 1f), h = Mathf.Max(onSide ? size.x : size.y, 1f);
            if (!keepScale)
            {
                float k = Mathf.Min(box.width / w, box.height / h);
                p.localScale = new Vector3(k, k, 1f);
            }
            Vector3 middle = root.InverseTransformPoint(p.TransformPoint(p.rect.center));
            Vector2 want = new Vector2(root.rect.xMin + box.center.x, root.rect.yMin + box.center.y);
            p.localPosition += new Vector3(want.x - middle.x, want.y - middle.y, 0f);
        }

        // ---------------------------------------------------------------- our own outline on the stores panel
        private string Outline(Recipe recipe)
        {
            if (string.IsNullOrEmpty(recipe.Profile)) return "no outline of our own";
            Transform t = Page(recipe.ProfilePath);
            Image image = t != null ? t.GetComponent<Image>() : null;
            if (image == null) return "no piece '" + recipe.ProfilePath + "' for our outline";
            Sprite sprite = Profile(recipe.Profile);
            if (sprite == null) return "no outline picture '" + recipe.Profile + "' in the plugin (the donor's stays)";
            image.sprite = sprite;
            image.type = Image.Type.Simple;
            image.preserveAspect = true;
            int marks = 0;
            if (recipe.Stores != null && recipe.Drawing.x > 0f && recipe.Drawing.y > 0f)
            {
                // the drawing lies in the piece as large as it goes, in its middle; a mark's place is counted from there
                Rect piece = ((RectTransform)t).rect;
                float w = recipe.Drawing.x, h = recipe.Drawing.y, perMetre = recipe.Drawing.z, ground = recipe.Drawing.w;
                float k = Mathf.Min(piece.width / w, piece.height / h);
                for (int i = 0; i < recipe.Stores.Length; i++)
                {
                    RectTransform m = t.Find("hardpoint" + i) as RectTransform;
                    if (m == null) continue;
                    // (seen from ahead: starboard is on the left; the drawing's rows count downwards)
                    float column = w / 2f - recipe.Stores[i].x * perMetre, row = ground - recipe.Stores[i].y * perMetre;
                    m.anchorMin = m.anchorMax = m.pivot = new Vector2(0.5f, 0.5f);
                    m.anchoredPosition = new Vector2((column - w / 2f) * k, (h / 2f - row) * k);
                    // (the marks on the centreline stand close above one another: a little smaller, so that each is seen)
                    if (Mathf.Abs(recipe.Stores[i].x) < 0.01f) m.localScale = new Vector3(0.7f, 0.7f, 1f);
                    marks++;
                }
            }
            return "the stores panel shows our own outline (" + sprite.texture.width + " x " + sprite.texture.height + ")" + (recipe.Stores != null ? ", " + marks + " of " + recipe.Stores.Length + " store marks placed on it" : "");
        }

        private static Sprite Profile(string name)
        {
            Sprite s;
            if (profiles.TryGetValue(name, out s) && s != null) return s;
            Assembly a = typeof(TacDisplay).Assembly;
            string wanted = "tac_profile_" + name + ".png", found = null;
            foreach (string r in a.GetManifestResourceNames())
                if (r.EndsWith(wanted, StringComparison.OrdinalIgnoreCase)) found = r;
            if (found == null) return null;
            byte[] bytes;
            using (System.IO.Stream stream = a.GetManifestResourceStream(found))
            {
                if (stream == null) return null;
                bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int n = stream.Read(bytes, read, bytes.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
            }
            Texture2D t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(t, bytes, true)) return null;
            t.name = "UT_TacProfile_" + name;
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            s = Sprite.Create(t, new Rect(0f, 0f, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
            s.name = t.name;
            profiles[name] = s;
            return s;
        }
    }
}
