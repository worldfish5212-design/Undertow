using System;
using System.IO;
using UnityEngine;

namespace Undertow.Content
{
    internal static class RefitMedia
    {
        private static readonly System.Collections.Generic.Dictionary<string,AudioClip> clips = new System.Collections.Generic.Dictionary<string,AudioClip>();
        internal const float PingGain=.32f, EchoGain=.18f, AlertGain=.26f, LoopGain=.18f;
        // Hits share .50 with sonar (direct and reflected), .26 is for the current alert
        // and .18 for the current cabin loop. Spatial attenuation can only reduce the sum.
        internal const float SpatialBudget=.50f, HitGain=.32f;
        internal const int MaxHitVoices=4;
        // Tube launches and missile breaches are spatial voices too: they take their share of the same .50,
        // so no number of them on top of pings, echoes and hits can raise the sum.
        internal const float LaunchGain=.36f, BreachGain=.34f;
        internal const int MaxLaunchVoices=3, MaxBreachVoices=3;
        internal const float PingMinDistance=45f, PingMaxDistance=900f;
        // 0.0.30: a surface escort's hull / VDS sonar and a dipping sonar's transducer are heard farther than a bow array
        internal const float ShipPingMinDistance=60f, ShipPingMaxDistance=1400f;
        internal const float DeepWaterPing=400f;
        internal const float LaunchMinDistance=50f, LaunchMaxDistance=1200f;
        internal const string LaunchFile="torpedo_launch.wav", BreachFile="missile_breach.wav";
        // A torpedo's own running loop (docs/SPEC.md 8.2), one 3D voice per live torpedo, heard near it only.
        internal const string TorpedoRunFile="torpedo_run.wav", TorpedoSupercavFile="torpedo_supercav.wav";
        internal const float TorpedoRunGain=.30f, TorpedoSupercavGain=.34f;
        internal const float TorpedoAudioMinDistance=28f, TorpedoAudioMaxDistance=1100f;
        // 0.0.20 (docs/SPEC.md 9.1): stage separation and drogue snap, the torpedo's own active ping, and
        // Poseidon's drive. The one-shots are pooled spatial voices inside the same .50 budget.
        internal const string StageSepFile="stage_sep.wav", TorpedoPingFile="torpedo_ping.wav",
            PoseidonDriveFile="poseidon_drive.wav";
        internal const float StageSepGain=.34f, TorpedoPingGain=.24f, PoseidonDriveGain=.34f;
        internal const int MaxStageSepVoices=3, MaxTorpedoPingVoices=4;
        // 0.0.26 (docs/SPEC.md 15.3): the flooding rush and the HPA blow are cabin loops of the boat at the helm, layered
        // on the cavitation loop (they are not the one exclusive cabin loop StartCabinLoop keeps).
        internal const string SubPropulsionFile = "sub_propulsion_loop.wav";
        internal const float SubPropulsionGain = 0.14f;
        internal const string FloodRushFile="flood_rush.wav", BlowVentFile="blow_vent.wav";
        internal const float FloodRushGain=.22f, BlowVentGain=.26f;
        // 0.0.27 (docs/SPEC.md 16): a countermeasure leaving its ejector (a pooled spatial voice inside the same .50
        // budget; near-2D for the boat at the helm) and the cabin torpedo-warning klaxon (played as the alert voice).
        internal const string DecoyEjectFile="decoy_eject.wav", TorpedoWarnFile="torpedo_warn.wav";
        internal const float DecoyEjectGain=.32f;
        internal const int MaxDecoyEjectVoices=4;
        internal const float DecoyEjectMinDistance=40f, DecoyEjectMaxDistance=1200f;
        private static readonly AudioSource[] decoyEjects=new AudioSource[MaxDecoyEjectVoices];
        private static int nextDecoyEject;
        internal const float StageSepMinDistance=45f, StageSepMaxDistance=1800f;
        internal const float TorpedoPingMinDistance=30f, TorpedoPingMaxDistance=1200f;
        private static readonly AudioSource[] stageSeps=new AudioSource[MaxStageSepVoices];
        private static readonly AudioSource[] torpedoPings=new AudioSource[MaxTorpedoPingVoices];
        private static int nextStageSep, nextTorpedoPing;
        private static readonly AudioSource[] hits=new AudioSource[MaxHitVoices];
        private static readonly AudioSource[] launches=new AudioSource[MaxLaunchVoices];
        private static readonly AudioSource[] breaches=new AudioSource[MaxBreachVoices];
        private static int nextHit, nextLaunch, nextBreach;
        private sealed class Voice { internal AudioSource Source; internal float Weight; internal bool Cabin; internal int Frame; }
        private static readonly System.Collections.Generic.List<Voice> spatialVoices=new System.Collections.Generic.List<Voice>();
        private static AudioSource alert, cabinLoop;
        internal static float SpatialGain(float weight,float total)
        {
            return weight*Mathf.Min(1f,SpatialBudget/total);
        }

        internal static void RefreshVoices()
        {
            if (spatialVoices.Count==0 || AudioListener.pause) return;
            bool removed=false;
            for (int i=spatialVoices.Count-1;i>=0;i--)
                if (!spatialVoices[i].Source || (spatialVoices[i].Frame!=Time.frameCount && !spatialVoices[i].Source.isPlaying))
                {
                    if (spatialVoices[i].Source) spatialVoices[i].Source.Stop();
                    spatialVoices.RemoveAt(i);
                    removed=true;
                }
            if (removed) MixSpatial();
        }

        private static void MixSpatial()
        {
            float total=0;
            foreach (var voice in spatialVoices) total+=voice.Weight;
            foreach (var voice in spatialVoices)
                if (voice.Source) voice.Source.volume=SpatialGain(voice.Weight,total);
        }

        internal static void PlaySpatial(AudioSource source,AudioClip clip,float weight,bool cabin)
        {
            if (!source || !clip) return;
            RefreshVoices();
            for (int i=spatialVoices.Count-1;i>=0;i--)
            {
                var old=spatialVoices[i];
                if (old.Source!=source && !(cabin && old.Cabin)) continue;
                if (old.Source) old.Source.Stop();
                spatialVoices.RemoveAt(i);
            }
            source.Stop();
            source.clip=clip;
            spatialVoices.Add(new Voice {Source=source,Weight=weight,Cabin=cabin,Frame=Time.frameCount});
            MixSpatial();
            source.Play();
        }

        internal static void StartCabinLoop(AudioSource source)
        {
            if (cabinLoop && cabinLoop!=source) cabinLoop.Stop();
            cabinLoop=source;
            source.Play();
        }

        internal static void PlayHit(Vector3 position)
        {
            var clip=Clip("underwater_hit.wav");
            if (!clip) return;
            var source=hits[nextHit];
            if (!source)
            {
                source=new GameObject("UT_UnderwaterHit").AddComponent<AudioSource>();
                source.playOnAwake=false;
                source.spatialBlend=1f;
                hits[nextHit]=source;
            }
            nextHit=(nextHit+1)%MaxHitVoices;
            source.transform.position=position;
            PlaySpatial(source,clip,HitGain,false);
        }

        private static bool PlayPooled(AudioSource[] pool,ref int next,string name,string file,Vector3 position,float weight,
            float minDistance,float maxDistance,float spatialBlend=1f,AudioRolloffMode rolloff=AudioRolloffMode.Linear,bool cabin=false)
        {
            // An asset that is not in this build is skipped without a sound and without an error.
            var clip=Clip(file);
            if (!clip) return false;
            var source=pool[next];
            if (!source)
            {
                source=new GameObject(name).AddComponent<AudioSource>();
                source.playOnAwake=false;
                source.loop=false;
                source.dopplerLevel=0f;
                pool[next]=source;
            }
            next=(next+1)%pool.Length;
            source.spatialBlend=spatialBlend;
            source.rolloffMode=rolloff;
            source.minDistance=minDistance;
            source.maxDistance=maxDistance;
            source.transform.position=position;
            PlaySpatial(source,clip,weight,cabin);
            return true;
        }

        /// <summary>The air impulse and tube clunk of a torpedo leaving its tube.</summary>
        internal static bool PlayLaunch(Vector3 position,bool ownBoat=false)
        {
            return PlayPooled(launches,ref nextLaunch,"UT_TubeLaunch",LaunchFile,position,LaunchGain,
                LaunchMinDistance,LaunchMaxDistance,ownBoat ? .15f : 1f,AudioRolloffMode.Logarithmic,false);
        }

        /// <summary>
        /// A countermeasure thrown out of its ejector (0.0.27, docs/SPEC.md 16): the mortar thump, the canister's gas and the
        /// chemical fizz. Heard almost in the head by the boat at the helm, spatially by everybody else.
        /// </summary>
        internal static bool PlayDecoyEject(Vector3 position,bool ownBoat=false)
        {
            return PlayPooled(decoyEjects,ref nextDecoyEject,"UT_DecoyEject",DecoyEjectFile,position,DecoyEjectGain,
                DecoyEjectMinDistance,DecoyEjectMaxDistance,ownBoat ? .15f : 1f,AudioRolloffMode.Logarithmic,false);
        }

        /// <summary>A missile through the surface and its booster lighting.</summary>
        internal static bool PlayBreach(Vector3 position)
        {
            return PlayPooled(breaches,ref nextBreach,"UT_MissileBreach",BreachFile,position,BreachGain,40f,2500f);
        }

        /// <summary>The pyrotechnic bolts, the push-off and the drogue snapping open (docs/SPEC.md 9.1).</summary>
        internal static bool PlayStageSep(Vector3 position)
        {
            return PlayPooled(stageSeps,ref nextStageSep,"UT_StageSep",StageSepFile,position,StageSepGain,
                StageSepMinDistance,StageSepMaxDistance,1f,AudioRolloffMode.Logarithmic,false);
        }

        /// <summary>A searching torpedo's own high, short active ping (docs/SPEC.md 9.1).</summary>
        internal static bool PlayTorpedoPing(Vector3 position)
        {
            return PlayPooled(torpedoPings,ref nextTorpedoPing,"UT_TorpedoPing",TorpedoPingFile,position,TorpedoPingGain,
                TorpedoPingMinDistance,TorpedoPingMaxDistance,1f,AudioRolloffMode.Logarithmic,false);
        }

        internal static void PlayVoice(AudioSource source, AudioClip clip, float gain)
        {
            if (!source || !clip) return;
            if (alert && alert!=source) alert.Stop();
            alert=source;
            source.Stop();
            source.clip=clip;
            source.volume=Mathf.Min(AlertGain,gain);
            source.Play();
        }

        private static AudioSource wireWarn;
        /// <summary>
        /// Pass 3A-1: the guidance-wire snap cue for the local helm operator. Non-spatial (2D) and played as the one alert
        /// voice (capped at AlertGain), so it never stacks on top of the shared audio budget. Missing asset: silent.
        /// </summary>
        internal static void PlayWireWarn()
        {
            var clip=Clip("wire_warn.wav");
            if (!clip) return;
            if (!wireWarn)
            {
                var go=new GameObject("UT_WireWarn");
                UnityEngine.Object.DontDestroyOnLoad(go);
                wireWarn=go.AddComponent<AudioSource>();
                wireWarn.playOnAwake=false;
                wireWarn.loop=false;
                wireWarn.spatialBlend=0f;
                wireWarn.dopplerLevel=0f;
            }
            PlayVoice(wireWarn,clip,AlertGain);
        }
        internal static byte[] Read(string name)
        {
            using (var stream = typeof(RefitMedia).Assembly.GetManifestResourceStream("Undertow.Refit." + name))
            {
                if (stream == null) return null;
                using (var data = new MemoryStream()) { stream.CopyTo(data); return data.ToArray(); }
            }
        }

        internal static AudioClip Ping()
        {
            return Clip("sonar_ping.wav");
        }

        internal static AudioClip Clip(string fileName)
        {
            AudioClip cached;
            if (clips.TryGetValue(fileName,out cached)) return cached;
            var wav = Read(fileName);
            clips[fileName] = null;
            int rate;
            float[] samples;
            if (!Decode(wav,out rate,out samples)) return null;
            var clip=AudioClip.Create(fileName,samples.Length,1,rate,false);
            if (!clip.SetData(samples,0)) { UnityEngine.Object.Destroy(clip); return null; }
            clips[fileName]=clip;
            return clip;
        }

        internal static bool Decode(byte[] wav,out int rate,out float[] samples)
        {
            rate=0;
            samples=null;
            if (wav == null || wav.Length < 12 || BitConverter.ToUInt32(wav,0)!=0x46464952 ||
                BitConverter.ToUInt32(wav,8)!=0x45564157 || BitConverter.ToUInt32(wav,4)!=wav.Length-8) return false;
            // The authored effect is an uncompressed mono WAV. RIFF metadata may precede the samples.
            int start = 0, count = 0;
            int i = 12;
            while (i <= wav.Length - 8)
            {
                int tag = BitConverter.ToInt32(wav, i), size = BitConverter.ToInt32(wav, i + 4);
                i += 8;
                if (size < 0 || size > wav.Length - i) return false;
                if ((size & 1)!=0 && size==wav.Length-i) return false;
                if (tag == 0x20746d66)
                {
                    if (size<16 || BitConverter.ToInt16(wav,i+12)!=2 || BitConverter.ToInt16(wav,i) != 1 || BitConverter.ToInt16(wav,i+2) != 1 ||
                        BitConverter.ToInt16(wav,i+14) != 16) return false;
                    rate = BitConverter.ToInt32(wav,i+4);
                    if (rate<=0 || BitConverter.ToUInt32(wav,i+8)!=2L*rate) return false;
                }
                if (tag == 0x61746164) { if ((size & 1)!=0) return false; start=i; count=size/2; }
                i += size + (size & 1);
            }
            if (i!=wav.Length || rate <= 0 || count <= 0) return false;
            samples = new float[count];
            for (int index=0; index<count; index++) samples[index]=BitConverter.ToInt16(wav,start+2*index)/32768f;
            return true;
        }
    }

    public sealed class BoatPingSound : MonoBehaviour
    {
        private AudioSource source;
        public int Emissions { get; private set; }
        /// <summary>Pings of a surface escort's sonar or of a dipping sonar played here (Core 0.0.30).</summary>
        public int ShipEmissions { get; private set; }
        public int DipEmissions { get; private set; }

        /// <summary>Pure rule: the deep variant of the ping over water deeper than 400 m.</summary>
        public static bool DeepPing(float waterDepth)
        {
            return waterDepth > RefitMedia.DeepWaterPing;
        }

        /// <summary>
        /// Pure rule: a dipping sonar's ping is near-2D (0) in the head of the pilot who flies that helicopter, 3D
        /// spatial (1) at the transducer for everybody else. A surface ship's ping is always 3D at the hull.
        /// </summary>
        public static float DipSpatialBlend(bool localPilotFliesIt)
        {
            return localPilotFliesIt ? 0f : 1f;
        }

        /// <summary>
        /// An ASW escort's active hull or variable-depth sonar (UT_Fathom / UT_DynamoS): the ping (the deep variant
        /// over deep water) spatially at the bow, and the Doppler-shifted echo a moment later when a contact answered.
        /// Inside the shared .50 spatial budget.
        /// </summary>
        public static void EmitShip(Ship ship, float waterDepth, float radialKnots = float.NaN)
        {
            if (!ship || ship.disabled) return;
            var sound = ship.GetComponent<BoatPingSound>();
            if (!sound) sound=ship.gameObject.AddComponent<BoatPingSound>();
            sound.StopAllCoroutines();
            Vector3 bow = ship.transform.position+ship.transform.forward*Mathf.Max(10f,ship.maxRadius*.6f)-Vector3.up*3f;
            if (!sound.PlayAt(bow,waterDepth,1f,RefitMedia.ShipPingMinDistance,RefitMedia.ShipPingMaxDistance,"UT_HullPing")) return;
            sound.ShipEmissions++;
            if (!float.IsNaN(radialKnots) && !float.IsInfinity(radialKnots) && sound.source) sound.StartCoroutine(sound.Echo(radialKnots));
        }

        /// <summary>
        /// A dipping sonar's ping (UT_Angler, UT_SH90): near-2D for the pilot of that helicopter so he hears his own
        /// sonar, 3D at the transducer (<paramref name="dipWorldPos"/>, scene coordinates) for everybody else.
        /// </summary>
        public static void EmitDip(Aircraft aircraft, Vector3 dipWorldPos, float waterDepth, float radialKnots = float.NaN)
        {
            if (!aircraft || aircraft.disabled) return;
            var sound = aircraft.GetComponent<BoatPingSound>();
            if (!sound) sound=aircraft.gameObject.AddComponent<BoatPingSound>();
            sound.StopAllCoroutines();
            Aircraft local;
            bool own = GameManager.GetLocalAircraft(out local) && local==aircraft;
            float blend = DipSpatialBlend(own);
            if (!sound.PlayAt(dipWorldPos,waterDepth,blend,RefitMedia.ShipPingMinDistance,RefitMedia.ShipPingMaxDistance,"UT_DipPing")) return;
            sound.DipEmissions++;
            if (!float.IsNaN(radialKnots) && !float.IsInfinity(radialKnots) && sound.source) sound.StartCoroutine(sound.Echo(radialKnots));
        }

        private bool PlayAt(Vector3 at, float waterDepth, float blend, float minDistance, float maxDistance, string nodeName)
        {
            var clip=DeepPing(waterDepth) ? RefitMedia.Clip("sonar_ping_deep.wav") : null;
            if (!clip) clip=RefitMedia.Ping();
            if (!clip) return false;
            if (!source)
            {
                var node=new GameObject(nodeName);
                node.transform.SetParent(transform,false);
                source=node.AddComponent<AudioSource>();
                source.playOnAwake=false;
                source.loop=false;
                source.rolloffMode=AudioRolloffMode.Logarithmic;
                source.dopplerLevel=0f;
            }
            source.transform.position=at;
            source.minDistance=minDistance;
            source.maxDistance=maxDistance;
            source.spatialBlend=blend;
            RefitMedia.PlaySpatial(source,clip,RefitMedia.PingGain,blend==0f);
            return true;
        }
        public static void Emit(Platform.SubmarinePlatform boat, float radialKnots = float.NaN)
        {
            if (!boat || !boat.Ship || boat.Ship.disabled) return;
            var sound = boat.GetComponent<BoatPingSound>();
            if (!sound) sound=boat.gameObject.AddComponent<BoatPingSound>();
            sound.StopAllCoroutines();
            sound.Play(boat);
            if (!float.IsNaN(radialKnots) && sound.source) sound.StartCoroutine(sound.Echo(radialKnots));
        }

        internal void Silence()
        {
            StopAllCoroutines();
            if (source) source.Stop();
            if (echo) echo.Stop();
        }
        private void OnDisable() { Silence(); }

        private AudioSource echo;
        private System.Collections.IEnumerator Echo(float radialKnots)
        {
            yield return new WaitForSeconds(UnityEngine.Random.Range(.25f,.45f));
            var clip = RefitMedia.Clip("sonar_ping_echo.wav");
            if (!clip || !source) yield break;
            if (!echo) { echo = source.gameObject.AddComponent<AudioSource>(); echo.playOnAwake=false; }
            echo.spatialBlend = source.spatialBlend;
            echo.rolloffMode = source.rolloffMode;
            echo.minDistance = source.minDistance;
            echo.maxDistance = source.maxDistance;
            echo.outputAudioMixerGroup = source.outputAudioMixerGroup;
            echo.pitch = Mathf.Clamp(1f-radialKnots*.001f,.96f,1.04f);
            RefitMedia.PlaySpatial(echo,clip,RefitMedia.EchoGain,false);
        }

        private void Play(Platform.SubmarinePlatform boat)
        {
            var clip=boat.WaterDepth>400f ? RefitMedia.Clip("sonar_ping_deep.wav") : null;
            if (!clip) clip=RefitMedia.Ping();
            if (!clip) return;
            if (!source)
            {
                var node=new GameObject("UT_BowPing");
                node.transform.SetParent(transform,false);
                source=node.AddComponent<AudioSource>();
                source.playOnAwake=false;
                source.loop=false;
                source.minDistance=RefitMedia.PingMinDistance;
                source.maxDistance=RefitMedia.PingMaxDistance;
                source.rolloffMode=AudioRolloffMode.Logarithmic;
                source.dopplerLevel=0f;
            }
            source.minDistance=RefitMedia.PingMinDistance;
            source.maxDistance=RefitMedia.PingMaxDistance;
            var helm=Helm.HelmStation.Instance;
            source.spatialBlend=helm && helm.Boat==boat ? 0f : 1f;
            RefitMedia.PlaySpatial(source,clip,RefitMedia.PingGain,source.spatialBlend==0f);
            Emissions++;
        }
    }
}
