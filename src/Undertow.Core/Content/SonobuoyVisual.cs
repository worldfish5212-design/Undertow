using System;
using System.Collections.Generic;
using Undertow.Acoustics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    public enum BuoyLook
    {
        /// <summary>Under its drogue, on the way down.</summary>
        Falling,
        /// <summary>Upright in the sea, working or waking up.</summary>
        Floating,
        /// <summary>Spent: going under.</summary>
        Sinking,
        Gone
    }

    /// <summary>Where one buoy's model is and how it stands at a moment.</summary>
    internal struct BuoyPose
    {
        /// <summary>Global metres, y above the sea surface (the model's waterline).</summary>
        internal Vector3 Position;
        /// <summary>Lean from the upright, degrees, and the compass direction it leans to.</summary>
        internal float TiltDeg, TiltTowardDeg;
        /// <summary>0 = the drogue packed, 1 = full.</summary>
        internal float Canopy;
        /// <summary>0..1 brightness of the active buoy's ping lamp.</summary>
        internal float Pulse;
        /// <summary>1 = whole, 0 = gone under.</summary>
        internal float Fade;
    }

    /// <summary>
    /// The way of one buoy's model from its aircraft to the end of its life (docs/SPEC.md 6.8), as arithmetic on the
    /// acoustic clock: it leaves with the aircraft's own speed over the ground, the air takes that off it while the
    /// drogue opens, and it is on the sea exactly when the buoy field says the buoy is wet; then it floats upright
    /// and bobs, and when it is spent it goes under.
    /// </summary>
    internal sealed class SonobuoyMotion
    {
        internal const float CanopySeconds = .35f, CanopyDelay = .12f, SinkSeconds = 4f, SinkDepth = 3.2f;
        /// <summary>How fast the air takes the aircraft's speed off the buoy, 1/s.</summary>
        internal const float AirDrag = 1.6f;
        internal const float BobMetres = .11f, BobSeconds = 3.7f, FloatTiltDeg = 5f;

        internal readonly Buoy Buoy;
        internal const float ChuteSlideSeconds = .35f;
        private readonly Vector3 eject;
        internal readonly Vector3 Start, Velocity;
        internal readonly double DroppedAt, WetAt;
        internal readonly float Phase;
        internal BuoyLook Look { get; private set; }
        internal bool Splashed { get; private set; }
        private double spentAt = double.NaN;

        internal SonobuoyMotion(Buoy buoy, Vector3 start, Vector3 carrierVelocity)
            : this(buoy, start, carrierVelocity, Vector3.zero) { }

        internal SonobuoyMotion(Buoy buoy, Vector3 start, Vector3 carrierVelocity, Vector3 ejectVelocity)
        {
            eject = ejectVelocity;
            Buoy = buoy;
            Start = start;
            Velocity = carrierVelocity;
            DroppedAt = buoy.DroppedAt;
            WetAt = Math.Max(buoy.WetAt, buoy.DroppedAt + .05);
            // each buoy bobs on its own beat
            Phase = buoy.Number * 1.618f + buoy.Side * .7f;
            Look = BuoyLook.Falling;
        }

        /// <summary>
        /// Moves the look on to a moment. True exactly once: in the call in which the buoy reaches the water (the
        /// splash). A buoy that is spent starts to sink; one that has sunk is gone.
        /// </summary>
        internal bool Advance(double now, bool spent)
        {
            bool splash = false;
            if (Look == BuoyLook.Falling && now >= WetAt)
            {
                Look = BuoyLook.Floating;
                Splashed = splash = true;
            }
            if (spent && Look == BuoyLook.Floating)
            {
                Look = BuoyLook.Sinking;
                spentAt = now;
            }
            if (Look == BuoyLook.Sinking && now - spentAt >= SinkSeconds) Look = BuoyLook.Gone;
            return splash;
        }

        internal BuoyPose Pose(double now, bool pinging)
        {
            BuoyPose p = new BuoyPose { Fade = 1f };
            float wave = (float)(now * 2.0 * Math.PI / BobSeconds) + Phase;
            if (Look == BuoyLook.Falling)
            {
                float t = Mathf.Max(0f, (float)(now - DroppedAt)), whole = (float)(WetAt - DroppedAt);
                float u = Mathf.Clamp01(t / whole);
                // gently out of the rack, then steady under the drogue; on the sea at u = 1 whatever the height
                float fallen = .5f * (u * u + u);
                // what its own speed carries it before the air has stopped it, fading into the place it is counted at
                float carried = (1f - Mathf.Exp(-AirDrag * t)) / AirDrag;
                float settle = u * u * (3f - 2f * u);
                float x = Mathf.Lerp(Start.x + Velocity.x * carried, (float)Buoy.X, settle);
                float z = Mathf.Lerp(Start.z + Velocity.z * carried, (float)Buoy.Z, settle);
                p.Position = new Vector3(x, Mathf.Max(0f, Start.y) * (1f - fallen), z);
                float slide = BuoyLauncherRig.EjectionSlideOffset(t, 1f, ChuteSlideSeconds) * (1f - settle);
                p.Position += eject * slide;
                p.Position.y = Mathf.Max(0f, p.Position.y + Velocity.y * carried * (1f - settle));
                if (u >= 1f) p.Position = new Vector3((float)Buoy.X, 0f, (float)Buoy.Z);
                float delay = eject.sqrMagnitude > 0f ? ChuteSlideSeconds : CanopyDelay;
                p.Canopy = Mathf.Clamp01((t - delay) / CanopySeconds);
                p.Canopy = p.Canopy * p.Canopy * (3f - 2f * p.Canopy);
                // tumbling as it leaves, pulled upright as the drogue fills, a small swing under it after that
                float speed = Velocity.magnitude;
                p.TiltDeg = Mathf.Lerp(Mathf.Min(70f, 12f + speed), 4f * Mathf.Sin(wave * 2.3f), Mathf.Clamp01(t / (CanopyDelay + CanopySeconds + .9f)));
                p.TiltTowardDeg = speed > .5f ? Mathf.Atan2(Velocity.x, Velocity.z) * Mathf.Rad2Deg + 180f : Phase * 57.3f;
                return p;
            }
            float sunk = 0f;
            if (Look == BuoyLook.Sinking || Look == BuoyLook.Gone)
            {
                float s = double.IsNaN(spentAt) ? 1f : Mathf.Clamp01((float)(now - spentAt) / SinkSeconds);
                sunk = SinkDepth * s * s;
                p.Fade = 1f - s;
            }
            float bob = BobMetres * Mathf.Sin(wave) * Mathf.Clamp01((float)(now - WetAt)) * p.Fade;
            p.Position = new Vector3((float)Buoy.X, bob - sunk, (float)Buoy.Z);
            p.TiltDeg = FloatTiltDeg * Mathf.Sin(wave * .83f + 1.1f) * p.Fade + 55f * (1f - p.Fade);
            p.TiltTowardDeg = Phase * 57.3f + 40f * Mathf.Sin(wave * .31f);
            if (pinging && Look == BuoyLook.Floating)
            {
                float beat = Mathf.Repeat((float)now * 1.25f + Phase, 1f);
                p.Pulse = beat < .25f ? 1f - beat / .25f : 0f;
            }
            return p;
        }
    }

    /// <summary>
    /// Which buoys have a model, and which of a fixed set of bodies each one wears. A body is taken when a buoy is
    /// dropped and given back when it has sunk or the mission ends, so a long patrol makes no more of them than it
    /// ever had in the air and on the sea at once.
    /// </summary>
    internal sealed class SonobuoyRoster
    {
        internal sealed class Item
        {
            internal SonobuoyMotion Motion;
            internal int Body;
            internal float SlideStart, RevealDelaySec;
            internal bool Remote;
            internal FactionHQ Faction;
            internal Transform SlideFrame;
            internal Vector3 SlideEnd;
        }

        internal readonly List<Item> Items = new List<Item>();
        // (a list used as a stack: Stack<T> lives in different assemblies under Unity and the desktop runtime the offline checks use)
        private readonly List<int> free = new List<int>();
        /// <summary>Bodies ever made; drops and returns so far.</summary>
        internal int Bodies { get; private set; }
        internal int Taken { get; private set; }
        internal int Returned { get; private set; }

        private int TakeBody()
        {
            if (free.Count == 0) return Bodies++;
            int body = free[free.Count - 1];
            free.RemoveAt(free.Count - 1);
            return body;
        }

        internal Item Add(Buoy buoy, Vector3 start, Vector3 carrierVelocity)
        {
            return AddFromChute(buoy, start, carrierVelocity, Vector3.zero);
        }

        internal Item AddFromChute(Buoy buoy, Vector3 start, Vector3 carrierVelocity, Vector3 eject)
        {
            for (int i = 0; i < Items.Count; i++)
                if (ReferenceEquals(Items[i].Motion.Buoy, buoy)) return Items[i];
            var item = new Item { Motion = new SonobuoyMotion(buoy, start, carrierVelocity, eject), Body = TakeBody() };
            Items.Add(item);
            Taken++;
            return item;
        }

        // Visual only. Match FeedKit and BuoyField.Drop without registering a sensor or changing stock.
        internal Item AddRemote(int buoyTypeIndex, float now, Vector3 aircraftGlobal, Vector3 nozzleGlobal,
            Vector3 carrierVelocity, Vector3 eject)
        {
            double wet = now + 1.0 + Math.Max(0f, aircraftGlobal.y) / BuoyField.FallSpeed;
            var buoy = new Buoy
            {
                Number = Taken + 1, Type = (BuoyType)Math.Max(0, Math.Min(2, buoyTypeIndex)),
                State = BuoyState.Falling, X = aircraftGlobal.x, Z = aircraftGlobal.z,
                DroppedAt = now, WetAt = wet, EndsAt = wet + 15.0
            };
            Item item = AddFromChute(buoy, nozzleGlobal, carrierVelocity, eject);
            item.Remote = true;
            item.SlideStart = now;
            item.RevealDelaySec = BuoyLauncherRig.AnglerEjectSlideSec;
            return item;
        }

        /// <summary>
        /// Once a frame. <paramref name="splash"/> is told of each buoy as it meets the water, <paramref name="release"/>
        /// of each body as it comes free.
        /// </summary>
        internal void Step(double now, Action<Item> splash, Action<Item> release)
        {
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                Item item = Items[i];
                Buoy buoy = item.Motion.Buoy;
                if(buoy.Shattered) {Give(i,release);continue;}
                if (item.Remote && buoy.State != BuoyState.Spent && now >= buoy.WetAt)
                {
                    buoy.Lower(now);
                    buoy.State = now >= buoy.EndsAt ? BuoyState.Spent :
                        now >= buoy.WorksAt && buoy.WorksAt > 0 ? BuoyState.Working : BuoyState.Settling;
                }
                if (item.Motion.Advance(now, buoy.State == BuoyState.Spent) && splash != null) splash(item);
                if (item.Motion.Look != BuoyLook.Gone) continue;
                Give(i, release);
            }
        }

        internal void Clear(Action<Item> release)
        {
            for (int i = Items.Count - 1; i >= 0; i--) Give(i, release);
        }

        private void Give(int index, Action<Item> release)
        {
            Item item = Items[index];
            Items.RemoveAt(index);
            free.Add(item.Body);
            Returned++;
            if (release != null) release(item);
        }
    }

    /// <summary>
    /// The buoys one can see (docs/SPEC.md 6.8): an A-size canister with its flotation collar and whip aerial, hung
    /// under a drogue on the way down, a splash where it meets the sea, then bobbing there until it is spent. One set
    /// of meshes and materials for all of them; the bodies are reused.
    /// </summary>
    internal static class SonobuoyVisual
    {
        internal const float BodyLength = 1.05f, BodyRadius = .062f;
        private static readonly SonobuoyRoster roster = new SonobuoyRoster();
        private static readonly List<Body> bodies = new List<Body>();
        private static Mesh tube, dome, cord;
        private static Material hull, collar, metal, canopyCloth, lampGlow;
        private static Transform shelf;
        private static bool failed;

        private sealed class Body
        {
            internal Transform Root, Canopy, Lamp, Cable, Head;
            internal Renderer[] Parts;
            internal bool Hidden;
        }

        internal static void AppendRemote(FactionHQ faction,Display.MapSnapshot snapshot)
        {
            foreach(var item in roster.Items)
                if(item.Remote && item.Faction==faction && item.Motion.Buoy.State!=BuoyState.Spent)
                    snapshot.AddBuoy(item.Motion.Buoy,true);
        }
        internal static IEnumerable<Buoy> RemoteBuoys(FactionHQ faction)
        {
            foreach (var item in roster.Items)
                if (item.Remote && item.Faction == faction && item.Motion.Buoy.State != BuoyState.Spent)
                    yield return item.Motion.Buoy;
        }

        internal static int Shown { get { return roster.Items.Count; } }
        internal static int BodiesMade { get { return roster.Bodies; } }
        internal static bool Remote { get; private set; }

        // ---------------------------------------------------------------- the driver's three calls

        /// <summary>A buoy has left this aircraft.</summary>
        internal static void Dropped(Buoy buoy, Aircraft aircraft)
        {
            if (failed || buoy == null || !Datum.origin) return;
            try
            {
                Vector3 nozzle, eject;
                if (aircraft && BuoyLauncherRig.NotifyDrop(aircraft, (int)buoy.Type, out nozzle, out eject))
                    DroppedFromChute(buoy, aircraft, nozzle, eject);
                else
                    DroppedFromChute(buoy, aircraft, aircraft ? Chute(aircraft) :
                        GlobalPositionExtensions.ToLocalPosition(new GlobalPosition((float)buoy.X, 60f, (float)buoy.Z)), Vector3.zero);
            }
            catch (Exception ex) { Fail(ex); }
        }

        internal static void DroppedFromChute(Buoy buoy, Aircraft aircraft, Vector3 nozzleWorld, Vector3 ejectVelocityWorld)
        {
            Vector3 velocity = aircraft && aircraft.rb ? aircraft.rb.linearVelocity : Vector3.zero;
            var item = roster.AddFromChute(buoy, nozzleWorld.ToGlobalPosition().AsVector3(), velocity, ejectVelocityWorld);
            // The rack uses scaled frame time. The acoustic simulation may take a different sized step.
            if (aircraft && aircraft.definition && aircraft.definition.jsonKey == "UT_Angler" && ejectVelocityWorld.sqrMagnitude > 0f)
            {
                item.SlideStart = Time.time;
                item.RevealDelaySec = BuoyLauncherRig.AnglerEjectSlideSec;
                AttachSlide(item, aircraft, nozzleWorld);
            }
            Wear(item, 0.0, false);
        }

        internal static void DroppedRemote(Aircraft aircraft, int buoyTypeIndex, Vector3 nozzleWorld, Vector3 ejectVelocityWorld, byte depthIndex = 0)
        {
            if (!aircraft || aircraft.IsServer) return;
            PresentRemote(aircraft,buoyTypeIndex,nozzleWorld,ejectVelocityWorld,depthIndex);
        }

        internal static void PresentRemote(Aircraft aircraft,int buoyTypeIndex,Vector3 nozzleWorld,Vector3 ejectVelocityWorld,byte depthIndex)
        {
            if (failed || !aircraft || !Datum.origin) return;
            try
            {
                Vector3 position = aircraft.transform.position;
                Vector3 global = position.ToGlobalPosition().AsVector3();
                global.y = position.y - Datum.LocalSeaY;
                Vector3 start = nozzleWorld.ToGlobalPosition().AsVector3();
                start.y = nozzleWorld.y - Datum.LocalSeaY;
                Vector3 velocity = aircraft.rb ? aircraft.rb.linearVelocity : Vector3.zero;
                Remote = true;
                var item = roster.AddRemote(buoyTypeIndex, Time.time, global, start, velocity, ejectVelocityWorld);
                item.Faction = aircraft.NetworkHQ;
                Buoy b = item.Motion.Buoy;
                b.OrderedDepth = BuoyField.DepthAt(aircraft.definition?aircraft.definition.jsonKey:null,depthIndex);
                b.TargetDepth = BuoyField.SuspendedDepth(b.OrderedDepth, Ocean.WaterColumn.DepthAt(global.x, global.z));
                b.WorksAt = b.WetAt + BuoyField.WakeLow + (BuoyField.WakeHigh - BuoyField.WakeLow) *
                    Mathf.Clamp01(global.y / BuoyField.MaxDropHeight);
                b.EndsAt = b.WetAt + (b.Type == BuoyType.Bathy || b.TargetDepth == 0 ? 0 :
                    b.Type == BuoyType.Active ? BuoyField.ActiveLife : BuoyField.PassiveLife);
                if (aircraft.definition && aircraft.definition.jsonKey == "UT_Angler") AttachSlide(item, aircraft, nozzleWorld);
                else item.RevealDelaySec = 0;
                Wear(item, item.Motion.DroppedAt, false);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private static void AttachSlide(SonobuoyRoster.Item item, Aircraft aircraft, Vector3 nozzleWorld)
        {
            var rig = aircraft.GetComponent<BuoyLauncherRig>();
            if (!rig || !rig.RackFrame) return;
            item.SlideFrame = rig.RackFrame;
            item.SlideEnd = BuoyLauncherRig.AnglerHandoffLocal(item.SlideFrame.InverseTransformPoint(nozzleWorld));
        }

        internal static void ShatterRemote(GlobalPosition origin,FactionHQ owner)
        {
            foreach(var item in roster.Items)
            {
                if(!item.Remote || !item.Faction || item.Faction==owner) continue;
                var b=item.Motion.Buoy;
                double dx=b.X-origin.x,dz=b.Z-origin.z;
                if(b.State==BuoyState.Spent || dx*dx+dz*dz>4000000) continue;
                b.Shattered=true;b.State=BuoyState.Spent;
                OrdnanceEffects.Splash(new GlobalPosition((float)b.X,Datum.SeaLevel.y,(float)b.Z).ToLocalPosition(),.6f);
            }
        }
        internal static void TickRemote()
        {
            if (!Remote) return;
            if (!shelf || !Datum.origin) { Shut(); return; }
            Tick(Time.time);
        }

        /// <summary>Each frame of the acoustic driver, on its clock.</summary>
        static readonly Action<SonobuoyRoster.Item> splashAction=Splash,releaseAction=Release;
        internal static void Tick(double now)
        {
            if (failed || roster.Items.Count == 0) return;
            if (!Datum.origin) { Shut(); return; }
            try
            {
                roster.Step(now, splashAction, releaseAction);
                for (int i = 0; i < roster.Items.Count; i++)
                {
                    var item = roster.Items[i];
                    Buoy b = item.Motion.Buoy;
                    Wear(item, now, b.Type == BuoyType.Active && b.Pinging && b.State == BuoyState.Working);
                }
            }
            catch (Exception ex) { Fail(ex); }
        }

        /// <summary>The mission is over: nothing stays on the sea.</summary>
        internal static void Shut()
        {
            Remote = false;
            roster.Clear(Release);
            bodies.Clear();
            // Every pooled body is a child of this scene-local root.
            if (shelf) UnityEngine.Object.Destroy(shelf.gameObject);
            shelf = null;
        }

        // ---------------------------------------------------------------- where it leaves the aircraft

        /// <summary>The buoy chute: the rack or pack if the aircraft shows one, a metre and a half under its belly otherwise.</summary>
        private static Vector3 Chute(Aircraft aircraft)
        {
            Transform best = null;
            foreach (Transform node in aircraft.GetComponentsInChildren<Transform>(false))
            {
                string name = node.name;
                if (name.IndexOf("BuoyPack", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf(AswCatalogue.BuoyRack20, StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("BuoyChute", StringComparison.OrdinalIgnoreCase) < 0) continue;
                best = node;
                break;
            }
            return best ? best.position - aircraft.transform.up * .4f : aircraft.transform.position - aircraft.transform.up * 1.5f;
        }

        // ---------------------------------------------------------------- the model

        private static void Splash(SonobuoyRoster.Item item)
        {
            Vector3 at = new Vector3((float)item.Motion.Buoy.X, 0f, (float)item.Motion.Buoy.Z);
            OrdnanceEffects.Splash(GlobalPositionExtensions.ToLocalPosition(new GlobalPosition(at.x, at.y, at.z)), .32f);
        }

        private static void Release(SonobuoyRoster.Item item)
        {
            if (item.Body < bodies.Count && bodies[item.Body] != null && bodies[item.Body].Root)
                bodies[item.Body].Root.gameObject.SetActive(false);
        }

        private static void Wear(SonobuoyRoster.Item item, double now, bool pinging)
        {
            Body body = BodyFor(item.Body);
            if (body == null) return;
            bool hide = item.RevealDelaySec > 0f &&
                BuoyLauncherRig.IsRackSlideActive(Time.time - item.SlideStart, item.RevealDelaySec);
            if (hide != body.Hidden)
            {
                foreach (Renderer part in body.Parts) if (part) part.enabled = !hide;
                body.Hidden = hide;
            }
            BuoyPose pose = item.Motion.Pose(now > 0.0 ? now : item.Motion.DroppedAt, pinging);
            if (!body.Root.gameObject.activeSelf) body.Root.gameObject.SetActive(true);
            body.Root.position = GlobalPositionExtensions.ToLocalPosition(new GlobalPosition(pose.Position.x, pose.Position.y, pose.Position.z));
            body.Root.rotation = Quaternion.AngleAxis(pose.TiltTowardDeg, Vector3.up) * Quaternion.AngleAxis(pose.TiltDeg, Vector3.right);
            // The rack moves with the aircraft during the stroke. Blend from its actual end
            // point and axis as the drogue takes over, including on a fast or banking carrier.
            float unfold = 1f;
            if (item.SlideFrame && item.Motion.Look == BuoyLook.Falling)
            {
                float elapsed = Time.time - item.SlideStart - item.RevealDelaySec;
                unfold = Mathf.SmoothStep(0f, 1f, elapsed / SonobuoyMotion.CanopySeconds);
                Vector3 axis = item.SlideFrame.TransformDirection(BuoyLauncherRig.AnglerTubeAxisRackLocal());
                Vector3 end = item.SlideFrame.TransformPoint(item.SlideEnd);
                body.Root.position = Vector3.Lerp(end + axis * (Mathf.Max(0f, elapsed) * BuoyLauncherRig.AnglerCanisterSpeed),
                    body.Root.position, unfold);
                body.Root.rotation = Quaternion.Slerp(Quaternion.FromToRotation(Vector3.up, axis), body.Root.rotation, unfold);
                if (unfold >= 1f) item.SlideFrame = null;
            }
            float size = Mathf.Lerp(.6f, 1f, pose.Fade);
            body.Root.localScale = new Vector3(size, size * Mathf.Lerp(BuoyLauncherRig.AnglerCanisterLength / BodyLength, 1f, unfold), size);
            // Cable is vertical in world space even when the surface collar rolls.
            var buoy = item.Motion.Buoy;
            bool wet = item.Motion.Look == BuoyLook.Floating && buoy.Type != BuoyType.Bathy;
            if (wet) body.Root.position = new Vector3(body.Root.position.x, Datum.LocalSeaY, body.Root.position.z);
            bool payingOut = wet && buoy.Depth > .82f;
            body.Cable.gameObject.SetActive(payingOut);
            body.Head.localPosition = new Vector3(0f, -1f, 0f);
            body.Head.localRotation = Quaternion.identity;
            if (payingOut)
            {
                Vector3 end = body.Root.position;
                end.y = Datum.LocalSeaY - buoy.Depth;
                body.Head.position = end - Vector3.up * .09f;
                body.Head.rotation = Quaternion.identity;
                body.Cable.position = end;
                body.Cable.rotation = Quaternion.identity;
                body.Cable.localScale = new Vector3(.018f, body.Root.position.y - end.y, .018f);
            }
            // the drogue is let go as the buoy meets the water
            bool chute = item.Motion.Look == BuoyLook.Falling && pose.Canopy > .01f;
            if (body.Canopy.gameObject.activeSelf != chute) body.Canopy.gameObject.SetActive(chute);
            if (chute) body.Canopy.localScale = new Vector3(pose.Canopy, Mathf.Lerp(.35f, 1f, pose.Canopy), pose.Canopy);
            bool lamp = pose.Pulse > .02f;
            if (body.Lamp.gameObject.activeSelf != lamp) body.Lamp.gameObject.SetActive(lamp);
            if (lamp) body.Lamp.localScale = Vector3.one * Mathf.Lerp(.5f, 1.6f, pose.Pulse);


        }

        private static Body BodyFor(int index)
        {
            while (bodies.Count <= index) bodies.Add(null);
            Body body = bodies[index];
            if (body != null && body.Root) return body;
            if (!Build()) return null;
            if (!shelf) shelf = new GameObject("UT_Sonobuoys").transform;
            return bodies[index] = MakeBody(shelf, "UT_Sonobuoy_" + index, false);
        }

        internal static void Preview(Transform parent, bool active)
        {
            if (!Build()) return;
            var body = MakeBody(parent, "UT_DeployedBuoy", true);
            body.Root.localPosition = Vector3.up * .26f;
            body.Head.localPosition = Vector3.down * 1.32f;
            body.Cable.localPosition = Vector3.down * 1.15f;
            body.Cable.localScale = new Vector3(.018f, .34f, .018f);
            body.Lamp.gameObject.SetActive(active);
        }

        private static Body MakeBody(Transform parent, string name, bool preview)
        {
            var body = new Body();
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            body.Root = root;
            // the waterline is the model's origin: most of the canister hangs under it, the collar rides on it
            Part(root, "Canister", tube, hull, new Vector3(0f, -.82f, 0f), new Vector3(BodyRadius * 2f, BodyLength, BodyRadius * 2f));
            body.Cable = Part(root, "SuspensionCable", cord, metal, Vector3.zero, Vector3.one);
            body.Head = Part(root, "Transducer", tube, metal, new Vector3(0f, -1.0f, 0f), new Vector3(BodyRadius * 1.35f, .18f, BodyRadius * 1.35f));
            Part(root, "Collar", tube, collar, new Vector3(0f, -.03f, 0f), new Vector3(BodyRadius * 4.2f, .13f, BodyRadius * 4.2f));
            Part(root, "Cap", dome, collar, new Vector3(0f, .1f, 0f), new Vector3(BodyRadius * 2.2f, .07f, BodyRadius * 2.2f));
            Part(root, "Aerial", tube, metal, new Vector3(0f, .17f, 0f), new Vector3(.012f, .62f, .012f));
            body.Lamp = Part(root, "Lamp", dome, lampGlow, new Vector3(0f, .8f, 0f), new Vector3(.07f, .07f, .07f));
            body.Lamp.gameObject.SetActive(false);
            if (preview) return body;
            var canopy = new GameObject("Drogue").transform;
            canopy.SetParent(root, false);
            canopy.localPosition = new Vector3(0f, .25f, 0f);
            Part(canopy, "Canopy", dome, canopyCloth, new Vector3(0f, 1.15f, 0f), new Vector3(.95f, .4f, .95f));
            for (int i = 0; i < 4; i++)
            {
                // four shroud lines from the cap out to the canopy's rim
                float a = (45f + 90f * i) * Mathf.Deg2Rad;
                Vector3 rim = new Vector3(Mathf.Sin(a) * .44f, 1.17f, Mathf.Cos(a) * .44f);
                var line = Part(canopy, "Shroud", cord, metal, Vector3.zero, new Vector3(.008f, rim.magnitude, .008f));
                line.localRotation = Quaternion.FromToRotation(Vector3.up, rim.normalized);
            }
            body.Canopy = canopy;
            body.Parts = root.GetComponentsInChildren<Renderer>(true);
            return body;
        }

        private static Transform Part(Transform parent, string name, Mesh mesh, Material material, Vector3 at, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var render = go.AddComponent<MeshRenderer>();
            render.sharedMaterial = material;
            render.shadowCastingMode = ShadowCastingMode.Off;
            return go.transform;
        }

        /// <summary>The shared meshes and materials, made once.</summary>
        private static bool Build()
        {
            if (tube && dome && cord && hull && collar && metal && canopyCloth && lampGlow) return true;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) shader = Shader.Find("Standard");
            if (!shader) shader = Shader.Find("Sprites/Default");
            if (!shader) { failed = true; return false; }
            // unit cylinder standing on its base (height 1 from y = 0), a cap, and the same cylinder for the cords
            tube = Lathe("UT_Buoy_Tube", new[] { new Vector2(0f, 0f), new Vector2(.5f, 0f), new Vector2(.5f, 1f), new Vector2(0f, 1f) }, 12);
            dome = Lathe("UT_Buoy_Dome", new[] { new Vector2(.5f, 0f), new Vector2(.46f, .4f), new Vector2(.33f, .75f), new Vector2(.14f, .95f), new Vector2(0f, 1f) }, 12);
            cord = tube;
            hull = Paint(shader, "UT_Buoy_Hull", new Color(.21f, .27f, .23f), 0f);
            collar = Paint(shader, "UT_Buoy_Collar", new Color(1f, .43f, .05f), .25f);
            metal = Paint(shader, "UT_Buoy_Metal", new Color(.78f, .8f, .8f), 0f);
            canopyCloth = Paint(shader, "UT_Buoy_Canopy", new Color(1f, .6f, .28f), .2f);
            lampGlow = Paint(shader, "UT_Buoy_Lamp", new Color(.55f, 1f, .75f), 1.8f);
            return true;
        }

        private static Material Paint(Shader shader, string name, Color colour, float glow)
        {
            var m = new Material(shader) { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", colour);
            else m.color = colour;
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);          // the canopy is seen from below too
            if (glow > 0f && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", colour * glow);
            }
            return m;
        }

        /// <summary>A profile (radius, height) turned about the y axis.</summary>
        private static Mesh Lathe(string name, Vector2[] profile, int sides)
        {
            int rows = profile.Length, ring = sides + 1;
            var v = new Vector3[rows * ring];
            var n = new Vector3[rows * ring];
            for (int r = 0; r < rows; r++)
            {
                Vector2 before = profile[Mathf.Max(0, r - 1)], after = profile[Mathf.Min(rows - 1, r + 1)];
                Vector2 along = (after - before).normalized;
                Vector2 outward = new Vector2(along.y, -along.x);
                for (int s = 0; s < ring; s++)
                {
                    float a = 2f * Mathf.PI * s / sides;
                    float sin = Mathf.Sin(a), cos = Mathf.Cos(a);
                    v[r * ring + s] = new Vector3(profile[r].x * sin, profile[r].y, profile[r].x * cos);
                    n[r * ring + s] = new Vector3(outward.x * sin, outward.y, outward.x * cos).normalized;
                }
            }
            var t = new List<int>();
            for (int r = 0; r < rows - 1; r++)
                for (int s = 0; s < sides; s++)
                {
                    int a = r * ring + s, b = a + 1, c = a + ring, d = c + 1;
                    t.Add(a); t.Add(b); t.Add(c);
                    t.Add(b); t.Add(d); t.Add(c);
                }
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave, vertices = v, normals = n, triangles = t.ToArray() };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void Fail(Exception ex)
        {
            failed = true;
            UndertowPlugin.Log.LogWarning("Undertow buoy models are switched off: " + ex.Message);
            try { Shut(); } catch (Exception) { }
        }
    }
}
