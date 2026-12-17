using System.Collections.Generic;
using Undertow.Acoustics;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>
    /// Weapons under way and sonobuoys on the game's own tactical map and HUD minimap, for whoever has that map open
    /// and a side of their own: a captain at the helm, a pilot, somebody watching. A side sees its own, and of the
    /// other side's only what <see cref="OrdnanceTracker"/> says it has detected. Everything is cut to the map's own
    /// rectangle: a line is clipped at its edge, a symbol or a word outside it is not drawn.
    /// </summary>
    public sealed class TacticalMapOverlay : MonoBehaviour
    {
        private static readonly System.Reflection.FieldInfo mapRectField = HarmonyLib.AccessTools.Field(typeof(DynamicMap), "mapRectTransform");
        private static readonly Vector3[] corners = new Vector3[4];
        private GUIStyle caption;
        internal static bool MinimizedPass { get; private set; }
        internal static Vector2 MapEast {get{return mapEast;}}
        private static Vector2 mapEast = Vector2.right;
        /// <summary>Repaints so far, and how many weapons and buoys the last one showed.</summary>
        public int Draws { get; private set; }
        public int LastMissiles { get; private set; }
        public int LastTorpedoes { get; private set; }
        public int LastBuoys { get; private set; }
        /// <summary>How many countermeasures (decoys and hard-kill interceptors, Core 0.0.27) the last repaint showed.</summary>
        public int LastCountermeasures { get; private set; }

        internal static readonly Color FriendMissile = new Color(.45f, .82f, 1f), HostileMissile = new Color(1f, .3f, .26f),
            FriendFlame = new Color(.7f, .88f, 1f), HostileFlame = new Color(1f, .8f, .5f),
            FriendTorpedo = new Color(.3f, .95f, .95f), HostileTorpedo = new Color(1f, .48f, .2f),
            FriendBuoy = new Color(.4f, 1f, .72f), HostileBuoy = new Color(1f, .5f, .25f), Wake = new Color(.9f, 1f, 1f),
            FriendDecoy = new Color(1f, .78f, .25f), FriendDecoyRing = new Color(.35f, .9f, 1f), HostileDecoy = new Color(1f, .3f, .26f),
            FriendInterceptor = new Color(.35f, 1f, .72f), HostileInterceptor = new Color(1f, .3f, .26f);

        // ---------------------------------------------------------------- arithmetic (checked offline)

        /// <summary>A place of the world on the screen, as the game's map shows it: its picture's origin plus so many pixels a metre.</summary>
        internal static Vector2 MapToScreen(Vector2 imageOrigin, float pixelsPerMetre, double x, double z, float screenHeight)
        {
            return new Vector2(imageOrigin.x + (float)x * pixelsPerMetre, screenHeight - imageOrigin.y - (float)z * pixelsPerMetre);
        }

        internal static bool ShouldDrawOverlay(bool mapMaximized, bool mapImageActive, bool backgroundEnabled, bool editorMode)
        {
            return !editorMode && (mapMaximized || (mapImageActive && backgroundEnabled));
        }

        // The image's east axis is in screen coordinates (up positive); GUI coordinates grow down.
        internal static Vector2 MapVectorToGui(Vector2 screenEast, double x, double z, float scale)
        {
            return new Vector2((float)((x * screenEast.x - z * screenEast.y) * scale),
                -(float)((x * screenEast.y + z * screenEast.x) * scale));
        }

        internal static Vector2 DrawPoint(Vector2 origin, float scale, double x, double z)
        {
            return new Vector2(origin.x, Screen.height - origin.y) + MapVectorToGui(mapEast, x, z, scale);
        }

        /// <summary>Cuts a line to a rectangle. False: nothing of it is inside.</summary>
        internal static bool ClipSegment(Rect r, ref Vector2 a, ref Vector2 b)
        {
            float u0 = 0f, u1 = 1f;
            Vector2 d = b - a;
            if (!Cut(-d.x, a.x - r.xMin, ref u0, ref u1) || !Cut(d.x, r.xMax - a.x, ref u0, ref u1) ||
                !Cut(-d.y, a.y - r.yMin, ref u0, ref u1) || !Cut(d.y, r.yMax - a.y, ref u0, ref u1) || u0 > u1) return false;
            Vector2 from = a + d * u0;
            b = a + d * u1;
            a = from;
            return true;
        }

        private static bool Cut(float p, float q, ref float u0, ref float u1)
        {
            if (Mathf.Abs(p) < 1e-6f) return q >= 0f;
            float t = q / p;
            if (p < 0f) u0 = Mathf.Max(u0, t);
            else u1 = Mathf.Min(u1, t);
            return true;
        }

        /// <summary>The part of two rectangles they share; empty when they do not meet.</summary>
        internal static Rect Intersect(Rect a, Rect b)
        {
            float x0 = Mathf.Max(a.xMin, b.xMin), y0 = Mathf.Max(a.yMin, b.yMin), x1 = Mathf.Min(a.xMax, b.xMax), y1 = Mathf.Min(a.yMax, b.yMax);
            return x1 > x0 && y1 > y0 ? new Rect(x0, y0, x1 - x0, y1 - y0) : new Rect(x0, y0, 0f, 0f);
        }

        /// <summary>The few letters a weapon is marked with: a missile by its family, anything in the water as a torpedo.</summary>
        internal static string ShortName(string model, bool missile)
        {
            if (!missile || string.IsNullOrEmpty(model)) return "TORP";
            int cut = model.IndexOf('-');
            return cut > 0 ? model.Substring(0, cut) : model;
        }

        /// <summary>
        /// The tag of a countermeasure on the map and the sonar chart (Core 0.0.27): its model (NM-2, SD-5, TD-1, MD-6, ATT-16,
        /// ATR-10); one without a model a plain DECOY or ATT. Empty for anything that is not a countermeasure.
        /// </summary>
        internal static string CountermeasureMapTag(OrdnanceEntry e)
        {
            if (e == null || !e.IsCountermeasure) return "";
            if(e.MapText!=null) return e.MapText;
            string model = e.Model != null ? e.Model.Trim() : "";
            if (model.Length > 0) return model;
            return e.IsDecoy ? "DECOY" : "ATT";
        }

        /// <summary>A buoy's mark: its kind and its number on its side's displays.</summary>
        internal static string BuoyTag(Buoy b)
        {
            return b.Code + b.Number.ToString("00");
        }

        // ---------------------------------------------------------------- drawing

        private static Rect ScreenRect(RectTransform rt, Camera camera)
        {
            rt.GetWorldCorners(corners);
            float x0 = float.PositiveInfinity, y0 = float.PositiveInfinity, x1 = float.NegativeInfinity, y1 = float.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                Vector2 p = RectTransformUtility.WorldToScreenPoint(camera, corners[i]);
                float y = Screen.height - p.y;
                x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x);
                y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
            }
            return new Rect(x0, y0, x1 - x0, y1 - y0);
        }

        private static Canvas MapCanvas(DynamicMap map)
        {
            Canvas canvas = DynamicMap.mapMaximized ? map.maximizedMapCanvas : map.GetComponentInParent<Canvas>();
            return canvas ? canvas : map.maximizedMapCanvas;
        }

        /// <summary>The map's rectangle on the screen (GUI coordinates): its own, inside the window the game clips it to.</summary>
        internal static bool MapRect(DynamicMap map, out Rect rect)
        {
            rect = new Rect(0f, 0f, Screen.width, Screen.height);
            Canvas canvas = MapCanvas(map);
            if (!canvas || !canvas.isActiveAndEnabled || !canvas.rootCanvas.isActiveAndEnabled) return false;
            Camera camera = canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            var own = mapRectField != null ? mapRectField.GetValue(map) as RectTransform : null;
            bool any = false;
            if (own) { rect = Intersect(rect, ScreenRect(own, camera)); any = true; }
            if (map.mapBackground) { rect = Intersect(rect, ScreenRect(map.mapBackground.rectTransform, camera)); any = true; }
            return any && rect.width > 8f && rect.height > 8f;
        }

        private Rect clip;

        private void Line(Vector2 a, Vector2 b, float width, Color colour)
        {
            if (!ClipSegment(clip, ref a, ref b)) return;
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < .25f) return;
            Matrix4x4 before = GUI.matrix;
            Color old = GUI.color;
            GUI.color = colour;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * .5f, length, width), Texture2D.whiteTexture);
            GUI.matrix = before;
            GUI.color = old;
        }

        Texture2D ringStamp;
        void OnDestroy() {if(ringStamp) Destroy(ringStamp);}
        void PrepareStamp()
        {
            if(ringStamp) return;
            ringStamp=new Texture2D(64,64,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
            for(int y=0;y<64;y++) for(int x=0;x<64;x++)
            {
                float d=new Vector2(x-31.5f,y-31.5f).magnitude;
                ringStamp.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(2.7f-Mathf.Abs(d-28))));
            }
            ringStamp.Apply(false,true);
        }
        private void Ring(Vector2 c,float r,float width,Color colour,int steps)
        {
            float extent=r*32/28;
            var rect=new Rect(c.x-extent,c.y-extent,2*extent,2*extent);
            var visible=Intersect(rect,clip);
            if(visible.width<=0 || visible.height<=0) return;
            var uv=new Rect((visible.x-rect.x)/rect.width,(rect.yMax-visible.yMax)/rect.height,
                visible.width/rect.width,visible.height/rect.height);
            var old=GUI.color;GUI.color=colour;
            GUI.DrawTextureWithTexCoords(visible,ringStamp,uv,true);
            GUI.color=old;
        }
        readonly GUIContent label=new GUIContent();
        private void Word(Vector2 at, string text, Color colour)
        {
            label.text=text;
            var size = caption.CalcSize(label);
            Rect r = new Rect(at.x, at.y, size.x, size.y);
            // a word that would cross the map's edge is left out, not cut in half
            if (r.xMin < clip.xMin || r.xMax > clip.xMax || r.yMin < clip.yMin || r.yMax > clip.yMax) return;
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, .85f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), label, caption);
            GUI.color = colour;
            GUI.Label(r, label, caption);
            GUI.color = old;
        }

        internal static Vector2 Along(float headingDeg)
        {
            float a = headingDeg * Mathf.Deg2Rad;
            return MapVectorToGui(mapEast, Mathf.Sin(a), Mathf.Cos(a), 1f);
        }

        private static Color Fade(Color c, float alpha) { return new Color(c.r, c.g, c.b, alpha); }

        /// <summary>A slender body along its heading with a nose and tail fins, and the flame and trail it leaves.</summary>
        private void Missile(Vector2 p, float headingDeg, bool friend, bool lit, string name)
        {
            Vector2 f = Along(headingDeg), s = new Vector2(-f.y, f.x);
            Color body = friend ? FriendMissile : HostileMissile, flame = friend ? FriendFlame : HostileFlame;
            Vector2 nose = p + f * 8f, tail = p - f * 7f;
            if (lit)
            {
                Line(tail, tail - f * 7f, 3f, Fade(Color.white, .95f));
                Line(tail - f * 7f, tail - f * 15f, 2.4f, Fade(flame, .8f));
                Line(tail - f * 15f, tail - f * 27f, 1.6f, Fade(flame, .4f));
            }
            Line(tail, nose, 2.6f, body);
            Line(nose, nose - f * 4.5f + s * 2.4f, 1.6f, body);
            Line(nose, nose - f * 4.5f - s * 2.4f, 1.6f, body);
            Line(tail, tail - f * 2.5f + s * 3.6f, 1.6f, body);
            Line(tail, tail - f * 2.5f - s * 3.6f, 1.6f, body);
            Word(p + new Vector2(9f, -17f), name, body);
        }

        /// <summary>A sharp dart with a broken wake of bubbles behind it and a tick ahead as long as its speed.</summary>
        private void Torpedo(Vector2 p, float headingDeg, float speed, bool friend,string tag)
        {
            Vector2 f = Along(headingDeg), s = new Vector2(-f.y, f.x);
            Color body = friend ? FriendTorpedo : HostileTorpedo;
            Vector2 tip = p + f * 9f, left = p - f * 6f + s * 3.4f, right = p - f * 6f - s * 3.4f, notch = p - f * 3f;
            Line(tip, left, 2f, body);
            Line(tip, right, 2f, body);
            Line(left, notch, 2f, body);
            Line(right, notch, 2f, body);
            for (int i = 0; i < 3; i++)
            {
                Vector2 from = p - f * (8f + i * 7f);
                Line(from, from - f * 4f, 1.6f, Fade(i == 0 ? Wake : body, .85f - .25f * i));
            }
            Line(tip, tip + f * Mathf.Clamp(speed * .35f, 4f, 30f), 1.2f, Fade(body, .8f));
            if(!MinimizedPass) Word(p + new Vector2(10f,-16f),tag,body);
        }

        private void Dashed(Vector2 a, Vector2 b, float width, float on, float off, Color colour)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < .5f) return;
            if (length > 4000f) { Line(a, b, width, colour); return; }
            d /= length;
            for (float at = 0f; at < length; at += on + off) Line(a + d * at, a + d * Mathf.Min(length, at + on), width, colour);
        }

        /// <summary>
        /// A soft decoy (Core 0.0.27): a hollow diamond inside a pulsing acoustic jammer ring with its model; one's own amber in a
        /// cyan ring, another side's in red. A TD-1 of one's own trails a dashed cable to <paramref name="towShip"/>.
        /// </summary>
        private void DecoyMark(Vector2 p, OrdnanceEntry e, bool friend, Vector2? towShip)
        {
            Color body = friend ? FriendDecoy : HostileDecoy, ring = friend ? FriendDecoyRing : HostileDecoy;
            if (towShip.HasValue) Dashed(towShip.Value, p, 1.4f, 5f, 4f, Fade(body, .75f));
            float r = 5.5f;
            Vector2 n = p + new Vector2(0f, -r), east = p + new Vector2(r, 0f), s = p + new Vector2(0f, r), w = p + new Vector2(-r, 0f);
            Line(n, east, 1.8f, body);
            Line(east, s, 1.8f, body);
            Line(s, w, 1.8f, body);
            Line(w, n, 1.8f, body);
            Ring(p, 9f, 1.2f, Fade(ring, .8f), 16);
            float beat = Mathf.Repeat(Time.unscaledTime * 1.1f, 1f);
            Ring(p, 10f + 9f * beat, 1.1f, Fade(ring, .7f * (1f - beat)), 18);
            Word(p + new Vector2(11f, -16f), CountermeasureMapTag(e), body);
        }

        /// <summary>A hard-kill interceptor (Core 0.0.27): a crisp dart along its heading with its model, in the air (ATR-10) or the water.</summary>
        private void InterceptorMark(Vector2 p, OrdnanceEntry e, bool friend)
        {
            Vector2 f = Along(e.HeadingDeg), s = new Vector2(-f.y, f.x);
            Color body = friend ? FriendInterceptor : HostileInterceptor;
            Vector2 tip = p + f * 8f, left = p - f * 5f + s * 3f, right = p - f * 5f - s * 3f;
            Line(tip, left, 2f, body);
            Line(tip, right, 2f, body);
            Line(left, right, 1.6f, body);
            Line(p - f * 5f, p - f * 11f, 1.4f, Fade(e.IsAirborne ? Color.white : Wake, .8f));
            Line(tip, tip + f * Mathf.Clamp(e.SpeedMps * .12f, 3f, 24f), 1.1f, Fade(body, .8f));
            Word(p + new Vector2(10f, -16f), CountermeasureMapTag(e), body);
        }

        internal static readonly Color AimLine = new Color(1f, .16f, .12f, .9f), AimArrowColour = new Color(1f, 1f, 1f, .95f);

        /// <summary>
        /// The stock missile look for a countermeasure the stock map does not draw (Core 0.0.28): a small arrow along its
        /// heading and a thin red line to where it is going.
        /// </summary>
        private void AimArrow(Vector2 p, Vector2 aim, float headingDeg)
        {
            if ((aim - p).sqrMagnitude > 4f) Line(p, aim, 1.3f, AimLine);
            Vector2 f = Along(headingDeg), s = new Vector2(-f.y, f.x);
            Vector2 tip = p + f * 6f;
            Line(tip, tip - f * 5f + s * 3.2f, 1.6f, AimArrowColour);
            Line(tip, tip - f * 5f - s * 3.2f, 1.6f, AimArrowColour);
        }

        /// <summary>A ring with a dot and the buoy's tag; one that is pinging has a second ring going out from it.</summary>
        private void BuoyMark(Vector2 p, Buoy b, bool friend,string tag)
        {
            Color col = friend ? FriendBuoy : HostileBuoy;
            if (friend && b.State != BuoyState.Working) col = Fade(col, .65f);
            Ring(p, 5f, 1.6f, col, 12);
            Line(p - Vector2.right * 1.2f, p + Vector2.right * 1.2f, 2.4f, col);
            if (b.Type == BuoyType.Active && b.Pinging && b.State == BuoyState.Working)
            {
                float beat = Mathf.Repeat(Time.unscaledTime * .9f, 1f);
                Ring(p, 7f + 7f * beat, 1.2f, Fade(col, 1f - beat), 16);
            }
            Word(p + new Vector2(7f,3f),tag,col);
        }

        internal const float PickRadiusPx = 20f;
        private bool leftPressed;
        private Vector2 leftStart;
        private float leftDownTime, leftExtent;
        internal static int ConsumedClickFrame { get; private set; }

        /// <summary>Drawn and picked by the stock map instead: a live native Missile carries it (docs/SPEC.md 8.3).</summary>
        internal static bool NativeOwned(OrdnanceEntry e)
        {
            return e != null && (object)e.BackingUnit != null && e.BackedByUnit;
        }

        /// <summary>
        /// Picks the closest visible Undertow weapon icon within <paramref name="maxRadiusPx"/> of a left-click on the
        /// M-Map (docs/SPEC.md 7.6). Pure arithmetic so offline tests verify click picking and exclusion cleanly.
        /// </summary>
        internal static OrdnanceEntry PickOrdnance(IList<OrdnanceEntry> entries, int side, double now,
            Vector2 imageOrigin, float pixelsPerMetre, float screenHeight, Rect clipRect, Vector2 pointerGui, float maxRadiusPx)
        {
            if (entries == null || side < 0 || pixelsPerMetre <= 0f || !clipRect.Contains(pointerGui)) return null;
            float best = maxRadiusPx * maxRadiusPx;
            OrdnanceEntry pick = null;
            for (int i = 0; i < entries.Count; i++)
            {
                OrdnanceEntry e = entries[i];
                if (e == null || (!e.IsMissile && !e.IsTorpedo) || NativeOwned(e) || !e.VisibleTo(side, now)) continue;
                Vector2 p = MapToScreen(imageOrigin, pixelsPerMetre, e.X, e.Z, screenHeight);
                if (!clipRect.Contains(p)) continue;
                float d2 = (p - pointerGui).sqrMagnitude;
                if (d2 > best) continue;
                best = d2;
                pick = e;
            }
            return pick;
        }

        private void Update()
        {
            if (!DynamicMap.mapMaximized || GameManager.gameState == GameState.Editor)
            {
                leftPressed = false;
                return;
            }
            // Match vanilla UnitMapIcon: when a local player is flying a live aircraft, left-click selects targets for CombatHUD.
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud && hud.aircraft && !hud.aircraft.disabled)
            {
                leftPressed = false;
                return;
            }
            bool down = Input.GetMouseButtonDown(0);
            bool up = Input.GetMouseButtonUp(0);
            if (!down && !up && !leftPressed) return;
            Vector2 mouse = Input.mousePosition;
            if (down)
            {
                leftPressed = !MapStorePoint.OverBar();
                leftStart = mouse;
                leftDownTime = Time.unscaledTime;
                leftExtent = 0f;
            }
            if (leftPressed) leftExtent = MapStorePoint.DragExtent(leftExtent, leftStart, mouse);
            if (!up) return;
            bool clicked = leftPressed && MapStorePoint.IsClick(leftExtent, Time.unscaledTime - leftDownTime, true, !MapStorePoint.OverBar());
            leftPressed = false;
            if (!clicked) return;

            try
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                AcousticDriver driver = AcousticDriver.Instance;
                FactionHQ hq;
                if (!map || !map.mapImage || map.mapDimension <= 0f || !driver || driver.World == null) return;
                if (!GameManager.GetLocalHQ(out hq) || !hq) return;
                int side = driver.SideFor(hq);
                Rect mapClip;
                if (side < 0 || !MapRect(map, out mapClip)) return;
                float scale = 900f * map.mapImage.transform.lossyScale.x / map.mapDimension;
                Vector2 origin = map.mapImage.transform.position;
                if (!ValidScale(scale)) return;
                Vector2 pointerGui = new Vector2(mouse.x, Screen.height - mouse.y);
                OrdnanceEntry picked = PickOrdnance(OrdnanceTracker.Live, side, OrdnanceTracker.Now,
                    origin, scale, Screen.height, mapClip, pointerGui, PickRadiusPx);
                // a captain's own live wire-guided HT-533 is taken for steering, the helm keeps its camera (Pass 3A-2)
                if (picked != null && WireGuideHud.TrySelectPickedForHelm(picked))
                    ConsumedClickFrame = Time.frameCount;
                else if (picked != null && OrdnanceFollowCamera.Follow(picked, side))
                    ConsumedClickFrame = Time.frameCount;
            }
            catch (System.Exception)
            {
            }
        }

        private int repaintFailures;

        internal static bool ValidScale(float scale)
        {
            return !float.IsNaN(scale) && !float.IsInfinity(scale) && scale > 1e-4f;
        }

        internal static int RepaintFailures(int previous, bool failed) { return failed ? previous + 1 : 0; }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            bool grouped = false, failed = false;
            try
            {
                var map = SceneSingleton<DynamicMap>.i;
                var driver = AcousticDriver.Instance;
                if (!map || !map.mapImage || map.mapDimension <= 0f || !driver || driver.World == null) return;
                bool maximized = DynamicMap.mapMaximized;
                bool imageActive = map.mapImage.activeInHierarchy;
                bool backgroundEnabled = map.mapBackground && map.mapBackground.enabled;
                // Minimize disables only the decorative background Image in the stock HUD.
                if (!maximized && imageActive && !backgroundEnabled && map.hudMapAnchor && map.transform.parent == map.hudMapAnchor)
                {
                    var hudImage = map.mapImage.GetComponent<UnityEngine.UI.Image>();
                    backgroundEnabled = hudImage && hudImage.isActiveAndEnabled;
                }
                if (!ShouldDrawOverlay(maximized, imageActive, backgroundEnabled, GameManager.gameState == GameState.Editor)) return;
                // anybody with a side of their own: no seat in a boat is asked for
                FactionHQ hq;
                if (!GameManager.GetLocalHQ(out hq) || !hq) return;
                int side = driver.SideFor(hq);
                if (side < 0 || !MapRect(map, out clip)) return;
                PrepareStamp();
                if (caption == null)
                {
                    caption = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, wordWrap = false, alignment = TextAnchor.UpperLeft };
                    caption.normal.textColor = Color.white;
                    caption.padding = new RectOffset(0, 0, 0, 0);
                }
                float scale = 900f * map.mapImage.transform.lossyScale.x / map.mapDimension;
                Vector2 origin = map.mapImage.transform.position;
                if (maximized && !ValidScale(scale)) return;
                MinimizedPass = !maximized;
                caption.fontSize = MinimizedPass ? 9 : 11;
                if (MinimizedPass)
                {
                    Transform image = map.mapImage.transform;
                    Canvas canvas = MapCanvas(map);
                    Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                    origin = RectTransformUtility.WorldToScreenPoint(camera, image.position);
                    Vector2 east = RectTransformUtility.WorldToScreenPoint(camera, image.TransformPoint(Vector3.right * 100f)) - origin;
                    scale = east.magnitude * .01f * map.mapDisplayFactor;
                    if (!ValidScale(scale)) return;
                    mapEast = east.normalized;
                    // The group also clips stroke thickness, antialiasing and text shadows at the HUD edge.
                    GUI.BeginGroup(clip);
                    grouped = true;
                    origin += new Vector2(-clip.x, clip.y);
                    clip = new Rect(0f, 0f, clip.width, clip.height);
                }
                int missiles = 0, torpedoes = 0, buoys = 0, countermeasures = 0;
                // Core 0.0.31: the sonar picture's contacts under the weapons and buoys (the helm is looked up in the layer)
                TacticalMapSonarLayer.DrawMapLayer(clip, origin, scale, side, hq, driver);
                var marks=MapSnapshot.Shared.Marks;
                if(!MapSnapshot.Shared.ValidFor(driver,side,hq)) return;
                var guiOrigin=new Vector2(origin.x,Screen.height-origin.y);
                for(int i=0;i<marks.Count;i++)
                {
                    var mark=marks[i];
                    Vector2 p=mark.Project(guiOrigin,mapEast,scale);
                    if(!clip.Contains(p)) continue;
                    var b=mark.Buoy;
                    if(b!=null)
                    {
                        if((!b.ShownTo(side) && !Content.SonobuoyVisual.Remote) || b.State==BuoyState.Spent) continue;
                        BuoyMark(p,b,b.Side==side,MinimizedPass?mark.Short:mark.Text);
                        buoys++;continue;
                    }
                    var e=mark.Entry;
                    if(e.Retired) continue;
                    // The stock icon normally carries native ordnance on both maps. On the HUD, cover
                    // the interval before its queued icon appears and any entry with no visible icon.
                    UnitMapIcon stockIcon;
                    if (NativeOwned(e) && (!MinimizedPass ||
                        (map.TryGetIcon(e.BackingUnit, out stockIcon) && stockIcon && stockIcon.isActiveAndEnabled))) continue;
                    if(!e.VisibleTo(side,OrdnanceTracker.Now)) continue;
                    bool friend = e.Side == side;
                    if (e.IsCountermeasure)
                    {
                        if(MinimizedPass || scale<.2f)
                        {
                            var color=friend?FriendDecoy:HostileDecoy;
                            SonarSprites.Icon(p,color,false,MinimizedPass);
                            Vector2 at;
                            if(!MinimizedPass && TacticalMapSonarLayer.Commands.Place(p,72,false,out at)) Word(at,mark.Text,color);
                            countermeasures++;
                            continue;
                        }
                        // decoys and interceptors (0.0.27): their own marks, airborne ATR-10 rockets included
                        if (e.IsDecoy)
                        {
                            Vector2? tow = null;
                            CountermeasureEntity cm = e.Countermeasure;
                            if (SubmarineMapFog.ShouldShowDecoyLauncher(!SubmarineMapFog.Silent, friend) &&
                                e.Model == "TD-1" && cm && cm.Launcher && !cm.Launcher.disabled)
                            {
                                Vector3 ship = cm.Launcher.GlobalPosition().AsVector3();
                                tow = DrawPoint(origin, scale, ship.x, ship.z);
                            }
                            DecoyMark(p, e, friend, tow);
                        }
                        else InterceptorMark(p, e, friend);
                        // 0.0.28: one without a native body still gets the stock look: a small arrow and a red line to its aim
                        CountermeasureEntity aimed = e.Countermeasure;
                        Vector3 aim;
                        if (friend && aimed && aimed.TryGetMapAim(out aim))
                            AimArrow(p, DrawPoint(origin, scale, aim.x, aim.z), e.HeadingDeg);
                        countermeasures++;
                    }
                    else if (e.IsMissile)
                    {
                        Missile(p, e.HeadingDeg, friend, e.Y > 0.0, mark.Text);
                        missiles++;
                    }
                    else if (e.IsTorpedo)
                    {
                        Torpedo(p, e.HeadingDeg, e.SpeedMps, friend,mark.Text);
                        torpedoes++;
                    }
                }
                // Pass 3A-2: the guidance wires of the captain's own HT-533s, their ordered courses and the one being steered
                if (MinimizedPass) TacticalMapSonarLayer.DrawMinimapWires(clip, origin, scale);
                else WireGuideHud.DrawHelmMapWires(map, clip, origin, scale);
                LastMissiles = missiles;
                LastTorpedoes = torpedoes;
                LastBuoys = buoys;
                LastCountermeasures = countermeasures;
                Draws++;
            }
            catch (System.Exception ex)
            {
                // a map of a later game version must not cost the frame
                failed = true;
                if (RepaintFailures(repaintFailures, true) >= 10) enabled = false;
                if (!enabled) UndertowPlugin.Log.LogWarning("Undertow map overlay switched off: " + ex.Message);
            }
            finally
            {
                repaintFailures = RepaintFailures(repaintFailures, failed);
                if (grouped) GUI.EndGroup();
                MinimizedPass = false;
                mapEast = Vector2.right;
            }
        }
    }
}
