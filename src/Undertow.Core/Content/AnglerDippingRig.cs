using System;
using System.IO;
using Newtonsoft.Json.Linq;
using Undertow.Acoustics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    public sealed class AnglerDippingRig : MonoBehaviour
    {
        private Aircraft aircraft;
        private DippingSonar dip;
        private Transform hatch, probe, exit, eye, reel;
        private Quaternion hatchRest, reelRest, probeRest, probeUpright;
        private Vector3 probeSeat, eyeOffset;
        private LineRenderer line;
        private Material lineMaterial;
        private AudioSource ping;
        private float hatchFraction;
        private float nextSearch;
        private int remainingSearches;
        private static bool readArt;
        private static float hatchAngle, guideLength, reelDegrees;
        private static Vector3 hingeAxis, reelAxis;
        /// <summary>Points of the drawn cable: the fairlead in the cabin, the throat in the belly port, five down to the transducer.</summary>
        internal const int CablePoints = 7;
        /// <summary>The port's middle in the belly's plane, aircraft space (art: port.bellyExit).</summary>
        internal static readonly Vector3 DefaultBellyExit = new Vector3(0f,-2.22f,0f);
        /// <summary>The stowage tube's radius (art: port.tube.radius) and the share of it the fairlead's throat leaves the cable.</summary>
        internal const float DefaultTubeRadius = .20f, ThroatShare = .7f;
        private static Vector3 bellyExit = DefaultBellyExit;
        private static float throatRadius = DefaultTubeRadius*ThroatShare;
        internal static Vector3 BellyExit { get { return bellyExit; } }
        /// <summary>The cable never leaves the port's axis by more than this where it passes the belly: 0.14 m in a 0.26 m half-opening.</summary>
        internal static float ThroatRadius { get { return throatRadius; } }

        public bool Ready { get { return hatchAngle>0f && hatch && probe && exit && eye; } }
        public float HatchFraction { get { return hatchFraction; } }
        public float GuideLength { get { return Ready ? guideLength : 0f; } }
        public LineRenderer Cable { get { return line; } }
        public Transform Probe { get { return probe; } }
        public int PingsPlayed { get; private set; }

        internal static AnglerDippingRig Attach(Aircraft aircraft, DippingSonar dip)
        {
            if (!readArt) ReadArt();
            if (hatchAngle<=0f) return null;
            var rig=aircraft.GetComponent<AnglerDippingRig>();
            if (!rig) rig=aircraft.gameObject.AddComponent<AnglerDippingRig>();
            rig.aircraft=aircraft;
            rig.dip=dip;
            rig.remainingSearches=20;
            return rig;
        }

        private static void ReadArt()
        {
            readArt=true;
            try
            {
                using (var stream=typeof(AnglerDippingRig).Assembly.GetManifestResourceStream("Undertow.DippingRig.json"))
                {
                    if (stream==null) return;
                    using (var reader=new StreamReader(stream))
                    {
                        var art=JObject.Parse(reader.ReadToEnd());
                        ReadPort(art["port"]);
                        var nodes=(JArray)art["nodes"];
                        foreach (JToken item in nodes)
                        {
                            switch ((string)item["name"])
                            {
                                case "UT_DipHatch":
                                    hatchAngle=(float)item["openAngleDegrees"];
                                    hingeAxis=ReadVector(item["hingeAxis"]);
                                    break;
                                case "UT_DipProbe":
                                    guideLength=(float)item["travel"]["wholeBelowBelly"];
                                    break;
                                case "UT_DipReel":
                                    reelDegrees=(float)item["degreesPerMetre"];
                                    reelAxis=ReadVector(item["spinAxis"]);
                                    break;
                            }
                        }
                    }
                }
                if (hingeAxis.sqrMagnitude<.9f || guideLength<=0f) throw new InvalidDataException("Dipping sonar pivots are missing");
            }
            catch (Exception ex)
            {
                hatchAngle=0f;
                UndertowPlugin.Log.LogWarning("Undertow Angler dipping gear: "+ex.Message);
            }
        }

        private static Vector3 ReadVector(JToken values)
        {
            return new Vector3((float)values[0],(float)values[1],(float)values[2]).normalized;
        }

        /// <summary>The belly port as the art gives it; anything missing or senseless keeps the design's own numbers.</summary>
        internal static void ReadPort(JToken port)
        {
            bellyExit=DefaultBellyExit;
            throatRadius=DefaultTubeRadius*ThroatShare;
            if (port==null || port.Type!=JTokenType.Object) return;
            var exit=port["bellyExit"] as JArray;
            if (exit!=null && exit.Count==3)
            {
                var at=new Vector3((float)exit[0],(float)exit[1],(float)exit[2]);
                if (Finite(at.x) && Finite(at.y) && Finite(at.z)) bellyExit=at;
            }
            var tube=port["tube"];
            float radius=tube!=null && tube.Type==JTokenType.Object && tube["radius"]!=null ? (float)tube["radius"] : DefaultTubeRadius;
            if (Finite(radius) && radius>0f) throatRadius=radius*ThroatShare;
            // never wider than the opening itself, whatever a later sheet says
            var opening=port["opening"];
            var across=opening!=null && opening.Type==JTokenType.Object ? opening["x"] as JArray : null;
            if (across!=null && across.Count==2)
            {
                float half=.5f*Mathf.Abs((float)across[1]-(float)across[0]);
                if (Finite(half) && half>0f) throatRadius=Mathf.Min(throatRadius,half*.8f);
            }
        }

        private static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        /// <summary>
        /// Where the cable passes the belly, aircraft space: in the belly's plane, pulled towards the transducer but
        /// never further from the port's axis than the throat allows. With the eye not yet below the belly there is
        /// no such point (the cable is still inside the tube): false.
        /// </summary>
        internal static bool Throat(Vector3 eyeLocal,Vector3 belly,float radius,out Vector3 throat)
        {
            throat=belly;
            if (eyeLocal.y>=belly.y-.001f) return false;
            float dx=eyeLocal.x-belly.x, dz=eyeLocal.z-belly.z;
            float off=Mathf.Sqrt(dx*dx+dz*dz);
            if (off>1e-5f)
            {
                // what a straight cable from the port's axis would ask for, held to the throat
                float k=Mathf.Min(off,Mathf.Max(0f,radius))/off;
                throat=new Vector3(belly.x+dx*k,belly.y,belly.z+dz*k);
            }
            return true;
        }

        /// <summary>
        /// The cable in aircraft space: from the fairlead straight to the throat in the belly port, then hanging to the
        /// transducer's eye (a little slack along <paramref name="downLocal"/>, the world's down as the aircraft sees
        /// it). While the eye is still above the belly the cable is the straight piece inside the tube.
        /// Every point from the throat on lies below the belly's plane, so the plane is passed at the throat alone.
        /// </summary>
        internal static void CablePath(Vector3 exitLocal,Vector3 eyeLocal,Vector3 belly,float radius,Vector3 downLocal,Vector3[] points)
        {
            int n=points.Length;
            Vector3 throat;
            if (n<3 || !Throat(eyeLocal,belly,radius,out throat))
            {
                for (int i=0;i<n;i++) points[i]=Vector3.Lerp(exitLocal,eyeLocal,n>1 ? (float)i/(n-1) : 0f);
                return;
            }
            points[0]=exitLocal;
            points[1]=throat;
            int hang=n-2;
            float span=(eyeLocal-throat).magnitude;
            float slack=Mathf.Min(.12f,.04f*span);
            for (int i=1;i<=hang;i++)
            {
                float t=(float)i/hang;
                Vector3 p=Vector3.Lerp(throat,eyeLocal,t)+downLocal*(slack*Mathf.Sin(t*Mathf.PI));
                // slack never lifts a point back through the belly
                if (p.y>belly.y-.002f) p.y=belly.y-.002f;
                points[i+1]=p;
            }
            points[n-1]=eyeLocal;
        }

        /// <summary>
        /// Where the transducer's eye hangs, as an offset from its seat: straight down the tube while it is guided,
        /// then swinging about the throat in the belly (not about the seat in the cabin, which would saw the cable
        /// through the skin), blended over the first 0.6 m outside.
        /// </summary>
        internal static Vector3 EyeOffset(float paid,float guide,Vector3 downWorld,Vector3 seatToThroat,Vector3 sway,out float blend)
        {
            blend=Mathf.Clamp01((paid-guide)/.6f);
            Vector3 guided=downWorld*paid;
            float inside=seatToThroat.magnitude;
            Vector3 hang=sway.sqrMagnitude>1e-6f ? sway.normalized : downWorld;
            Vector3 suspended=seatToThroat+hang*Mathf.Max(0f,paid-inside);
            return Vector3.Lerp(guided,suspended,blend);
        }

        private Vector3 SeatedEye()
        {
            return probe.parent.TransformPoint(probeSeat+probeRest*Vector3.Scale(probe.localScale,eyeOffset));
        }

        internal void Feed(AirKit kit)
        {
            if (!Ready && remainingSearches>0 && Time.time >= nextSearch)
            {
                remainingSearches--;
                nextSearch=Time.time+1f;
                FindParts();
            }
            if (!Ready || !aircraft.rb) return;
            Vector3 seat=SeatedEye();
            Vector3 mount=seat-aircraft.transform.position;
            Vector3 velocity=aircraft.rb.GetPointVelocity(seat);
            kit.DipMountX=mount.x;
            kit.DipMountY=mount.y;
            kit.DipMountZ=mount.z;
            kit.DipEastMps=velocity.x;
            kit.DipNorthMps=velocity.z;
        }

        internal void Release()
        {
            dip=null;
            if (line) line.enabled=false;
        }

        private void FindParts()
        {
            foreach (Transform node in GetComponentsInChildren<Transform>(true))
            {
                switch (node.name)
                {
                    case "UT_DipHatch": hatch=node; break;
                    case "UT_DipProbe": probe=node; break;
                    case "UT_Anchor_DipExit":
                    case "UT_DipExit": exit=node; break;
                    case "UT_Anchor_DipEye":
                    case "UT_DipEye": eye=node; break;
                    case "UT_DipReel": reel=node; break;
                }
            }
            if (!Ready) return;
            hatchRest=hatch.localRotation;
            probeSeat=probe.localPosition;
            probeRest=probe.localRotation;
            probeUpright=Quaternion.Inverse(aircraft.transform.rotation)*probe.rotation;
            eyeOffset=probe.InverseTransformPoint(eye.position);
            if (reel) reelRest=reel.localRotation;
        }

        private void LateUpdate()
        {
            if (!aircraft || !Ready) return;
            bool inUse=!aircraft.disabled && dip!=null && dip.State!=DipState.Stowed && dip.State!=DipState.Lost;
            hatchFraction=Mathf.MoveTowards(hatchFraction,inUse ? 1f : 0f,Time.deltaTime/0.42f);
            var hinge=hatch.parent.InverseTransformDirection(aircraft.transform.TransformDirection(hingeAxis));
            hatch.localRotation=Quaternion.AngleAxis(hatchAngle*Mathf.SmoothStep(0f,1f,hatchFraction),hinge)*hatchRest;
            bool haveProbe=dip==null || dip.State!=DipState.Lost;
            if (probe.gameObject.activeSelf!=haveProbe) probe.gameObject.SetActive(haveProbe);
            float paid=inUse ? dip.Cable : 0f;
            if (reel)
            {
                var axle=reel.parent.InverseTransformDirection(aircraft.transform.TransformDirection(reelAxis));
                reel.localRotation=Quaternion.AngleAxis(paid*reelDegrees,axle)*reelRest;
            }
            if (paid<=0.001f)
            {
                probe.localPosition=probeSeat;
                probe.localRotation=probeRest;
                if (line) line.enabled=false;
                return;
            }
            Quaternion upright=Quaternion.Euler(0f,aircraft.transform.eulerAngles.y,0f)*probeUpright;
            Transform frame=aircraft.transform;
            Vector3 seated=SeatedEye();
            // the swing hangs from the throat in the belly port, so the cable leaves through the open port at every angle
            float blend;
            Vector3 offset=EyeOffset(paid,guideLength,frame.TransformDirection(Vector3.down),frame.TransformPoint(bellyExit)-seated,
                new Vector3(dip.SwayEast,-dip.VerticalCable,dip.SwayNorth),out blend);
            probe.rotation=Quaternion.Slerp(probe.parent.rotation*probeRest,upright,blend);
            probe.position=seated+offset-probe.TransformVector(eyeOffset);
            DrawCable(exit.position,probe.TransformPoint(eyeOffset));
        }

        private readonly Vector3[] cable=new Vector3[CablePoints];
        private void DrawCable(Vector3 start, Vector3 end)
        {
            if (!line)
            {
                var shader=Shader.Find("Universal Render Pipeline/Unlit");
                if (!shader) shader=Shader.Find("Sprites/Default");
                if (!shader) return;
                lineMaterial=new Material(shader);
                var tint=new Color(.18f,.20f,.21f);
                if (lineMaterial.HasProperty("_BaseColor")) lineMaterial.SetColor("_BaseColor",tint);
                else lineMaterial.color=tint;
                var cableNode=new GameObject("UT_DipCable");
                cableNode.layer=exit.gameObject.layer;
                cableNode.transform.SetParent(transform,false);
                line=cableNode.AddComponent<LineRenderer>();
                line.useWorldSpace=true;
                line.positionCount=CablePoints;
                line.widthMultiplier=.022f;
                line.shadowCastingMode=ShadowCastingMode.Off;
                line.sharedMaterial=lineMaterial;
            }
            line.enabled=true;
            // Worked out in the aircraft's own space, where the belly port stands still.
            Transform frame=aircraft.transform;
            CablePath(frame.InverseTransformPoint(start),frame.InverseTransformPoint(end),bellyExit,throatRadius,
                frame.InverseTransformDirection(Vector3.down),cable);
            for (int i=0;i<CablePoints;i++) line.SetPosition(i,frame.TransformPoint(cable[i]));
        }

        /// <summary>
        /// The ping is played by BoatPingSound.EmitDip at the transducer (Core 0.0.30, with its deep variant and echo):
        /// the rig only keeps its count of pings heard (as PlayPing does) so its tests read the same.
        /// </summary>
        internal void CountPing()
        {
            if (!Ready || !aircraft || aircraft.disabled || !dip.Sensor.Working) return;
            PingsPlayed++;
        }

        internal void PlayPing()
        {
            if (!Ready || !aircraft || aircraft.disabled || !dip.Sensor.Working) return;
            var clip=RefitMedia.Ping();
            if (!clip) return;
            if (!ping)
            {
                var node=new GameObject("UT_DipPing");
                node.transform.SetParent(exit,false);
                ping=node.AddComponent<AudioSource>();
                ping.playOnAwake=false;
                ping.dopplerLevel=0f;
                ping.minDistance=RefitMedia.PingMinDistance;
                ping.maxDistance=RefitMedia.PingMaxDistance;
                ping.rolloffMode=AudioRolloffMode.Logarithmic;
            }
            Aircraft local;
            ping.spatialBlend=GameManager.GetLocalAircraft(out local) && local==aircraft ? 0f : 1f;
            RefitMedia.PlaySpatial(ping,clip,RefitMedia.PingGain,ping.spatialBlend==0f);
            PingsPlayed++;
        }

        private void OnDestroy()
        {
            if (line) Destroy(line.gameObject);
            if (lineMaterial) Destroy(lineMaterial);
        }
    }
}
