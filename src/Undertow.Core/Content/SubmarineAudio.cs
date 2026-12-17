using UnityEngine;
using Undertow.Platform;

namespace Undertow.Content
{
    /// <summary>
    /// The cabin sounds of the boat at the helm: the cavitation loop, the flooding rush and the HPA blow roar (0.0.26,
    /// docs/SPEC.md 15.3; layered, all three can play at once), the hull creaks below the (damaged) working depth or with
    /// heavy flooding, the warning cue, and the torpedo-warning klaxon while a hostile torpedo is inbound (0.0.27).
    /// </summary>
    public sealed class SubmarineAudio : MonoBehaviour
    {
        /// <summary>Ingress (capacity-weighted fill fraction per second) that drives the flooding rush to full level.</summary>
        internal const float FloodRushFullIngress = .018f;
        /// <summary>HPA air-bank fraction below which the blow roar fades out with the air.</summary>
        internal const float BlowVentFullAir = .10f;
        /// <summary>Flooding rush and blow roar are pulled down to this share while the warning cue plays.</summary>
        internal const float WarnDuck = .55f;
        /// <summary>Torpedo-warning klaxon cadence (0.0.27): inside the 2.5 km hard-kill zone, and out to the 6 km detection range, s.</summary>
        internal const float TorpedoWarnUrgentSeconds = 2.0f, TorpedoWarnSeconds = 4.5f;

        private SubmarinePlatform boat;
        private AudioSource loop, cue, floodLoop, blowLoop, propLoop;
        private float nextCreak, duckUntil, nextTorpedoWarn;
        private bool warning, lost;

        internal void Bind(SubmarinePlatform platform)
        {
            boat = platform;
            loop = gameObject.AddComponent<AudioSource>();
            cue = gameObject.AddComponent<AudioSource>();
            floodLoop = gameObject.AddComponent<AudioSource>();
            blowLoop = gameObject.AddComponent<AudioSource>();
            loop.playOnAwake = cue.playOnAwake = floodLoop.playOnAwake = blowLoop.playOnAwake = false;
            loop.loop = floodLoop.loop = blowLoop.loop = true;
            loop.volume = floodLoop.volume = blowLoop.volume = 0f;
            // the flooding rush and the blow are inside the boat: plain 2D cabin voices
            floodLoop.spatialBlend = blowLoop.spatialBlend = 0f;
            propLoop = gameObject.AddComponent<AudioSource>();
            propLoop.playOnAwake = false;
            propLoop.loop = true;
            propLoop.spatialBlend = propLoop.volume = 0f;
            propLoop.clip = RefitMedia.Clip(RefitMedia.SubPropulsionFile);
            loop.clip = RefitMedia.Clip("cavitation_loop.wav");
            floodLoop.clip = RefitMedia.Clip(RefitMedia.FloodRushFile);
            blowLoop.clip = RefitMedia.Clip(RefitMedia.BlowVentFile);
        }

        /// <summary>Level of the flooding rush (pure): grows with the ingress, a little more while a breached boat has water in.</summary>
        internal static float FloodRushTarget(float totalIngressRate, float totalFloodFraction, bool activeBreach)
        {
            float drive = Mathf.Max(0f, totalIngressRate) / FloodRushFullIngress + (totalFloodFraction > .05f && activeBreach ? .25f : 0f);
            return Mathf.Clamp01(drive) * RefitMedia.FloodRushGain;
        }

        /// <summary>Pitch of the flooding rush (pure): the jet is harder and higher the deeper the boat.</summary>
        internal static float FloodRushPitch(float depthM)
        {
            return Mathf.Lerp(.90f, 1.18f, Mathf.Clamp01(depthM / 180f));
        }

        /// <summary>Level of the HPA blow roar (pure): full while the bank holds air, fading out over its last 10 %.</summary>
        internal static float BlowVentTarget(bool blowing, float blowAirFraction)
        {
            return blowing ? RefitMedia.BlowVentGain * Mathf.Clamp01(blowAirFraction / BlowVentFullAir) : 0f;
        }

        /// <summary>Pitch of the HPA blow roar (pure): it sags as the bank pressure falls.</summary>
        internal static float BlowVentPitch(float blowAirFraction)
        {
            return Mathf.Lerp(.86f, 1.06f, Mathf.Clamp01(blowAirFraction));
        }

        /// <summary>
        /// How often the torpedo-warning klaxon sounds (pure, 0.0.27): never with no threat or with the nearest one beyond
        /// the 6 km detection range, every 4.5 s while it is 2.5-6 km off, every 2 s once it is inside the 2.5 km hard-kill zone.
        /// </summary>
        internal static float TorpedoWarnInterval(int threatCount, float nearestDistanceM)
        {
            if (threatCount <= 0 || float.IsNaN(nearestDistanceM) || nearestDistanceM < 0f ||
                nearestDistanceM > Stores.CountermeasureLogic.ThreatDetectRangeM) return 0f;
            return nearestDistanceM <= Stores.CountermeasureLogic.HardKillEngageRangeM ? TorpedoWarnUrgentSeconds : TorpedoWarnSeconds;
        }

        static float DriveFraction(float knots)
        {
            float t = Mathf.Clamp01((Mathf.Abs(knots) - .8f) / 31.2f);
            return t*t*(3f-2f*t);
        }
        internal static float PropulsionTarget(float speedKnots, bool silent, bool dead, bool ducked)
        {
            if (dead || Mathf.Abs(speedKnots)<.8f) return 0f;
            return Mathf.Lerp(.04f,RefitMedia.SubPropulsionGain,DriveFraction(speedKnots)) *
                (silent ? .45f : 1f) * (ducked ? WarnDuck : 1f);
        }
        internal static float PropulsionPitch(float speedKnots, bool silent)
        {
            return Mathf.Lerp(.86f,silent ? 1.06f : 1.18f,DriveFraction(speedKnots));
        }

        private void Update()
        {
            if (!boat || !boat.isActiveAndEnabled || !boat.HasDepth || boat.Spec==null || !boat.Ship) { StopCabin(); return; }
            var helm = Helm.HelmStation.Instance;
            if (!helm || !helm.isActiveAndEnabled || helm.Boat!=boat) { StopCabin(); return; }
            bool dead = boat.Ship.disabled;
            if (dead) StopLoop();
            bool ducked = Time.unscaledTime<duckUntil;
            bool cavitating = boat.Cavitating && !dead;
            loop.volume = Mathf.MoveTowards(loop.volume,cavitating ? (ducked ? .04f : RefitMedia.LoopGain) : 0f,Time.deltaTime*.65f);
            if (cavitating && loop.clip && !loop.isPlaying) RefitMedia.StartCabinLoop(loop);
            if (loop.volume==0f && loop.isPlaying) loop.Stop();
            if (dead)
            {
                if (!lost) Play("underwater_hit.wav");
                lost=true;
                return;
            }

            if (!boat.Fortress)
                DriveLoop(propLoop,PropulsionTarget(boat.SpeedKnots,boat.SilentRunning,dead,ducked),
                    PropulsionPitch(boat.SpeedKnots,boat.SilentRunning),.35f);
            else if (propLoop && propLoop.isPlaying) Silence(propLoop);

            // ---- flooding rush and HPA blow roar (0.0.26): layered on the cavitation loop, never through StartCabinLoop
            SubmarineFlooding flooding = boat.Flooding;
            float floodTarget = flooding!=null ? FloodRushTarget(flooding.TotalIngressRate,flooding.TotalFloodFraction,flooding.HasActiveBreach) : 0f;
            if (ducked) floodTarget *= WarnDuck;
            DriveLoop(floodLoop,floodTarget,FloodRushPitch(boat.Depth),.5f);
            bool blowing = boat.EmergencyBlow && flooding!=null && flooding.BlowActive;
            float air = flooding!=null ? flooding.BlowAirFraction : 0f;
            float blowTarget = BlowVentTarget(blowing,air);
            if (ducked) blowTarget *= WarnDuck;
            DriveLoop(blowLoop,blowTarget,BlowVentPitch(air),blowing ? .9f : .6f);

            // ---- hull creaks: below the (damaged) working depth, or with heavy flooding
            float flood = flooding!=null ? flooding.TotalFloodFraction : 0f;
            bool overDepth = boat.Depth>boat.EffectiveWorkingDepth;
            if (!overDepth && !(flood>.20f)) nextCreak=0f;
            else if (nextCreak==0f || Time.time>=nextCreak)
            {
                if (nextCreak!=0f) Play("hull_creak.wav");
                nextCreak=Time.time+(overDepth || flood>.30f ? Random.Range(3.5f,6.5f) : Random.Range(6f,10f));
            }

            // ---- the warning cue: crush depth, mast overspeed, or critical flooding
            bool critical = boat.Foundering || flood>=.35f;
            bool warn = boat.Depth>=boat.Spec.CrushDepth*.9f ||
                (boat.Masts!=null && boat.Masts.AnyUp && Mathf.Abs(boat.SpeedKnots)>boat.Spec.MastMaxKnots) || critical;
            if (warn && !warning) Play("wire_warn.wav");
            warning=warn;

            // ---- the torpedo-warning klaxon (0.0.27): a hostile torpedo inbound, faster once it is inside 2.5 km
            Stores.TorpedoDefenseController defense = boat.Defense;
            float warnEvery = defense ? TorpedoWarnInterval(defense.ThreatCount,defense.NearestThreatDistanceM) : 0f;
            if (warnEvery<=0f) nextTorpedoWarn=0f;
            else if (Time.time>=nextTorpedoWarn)
            {
                Play(RefitMedia.TorpedoWarnFile);
                nextTorpedoWarn=Time.time+warnEvery;
            }
        }

        private static void DriveLoop(AudioSource source,float target,float pitch,float rate)
        {
            if (!source) return;
            source.volume=Mathf.MoveTowards(source.volume,target,Time.deltaTime*rate);
            source.pitch=pitch;
            if (target>0f && source.clip && !source.isPlaying)
            {
                source.spatialBlend=0f;
                source.Play();
            }
            if (target<=0f && source.volume==0f && source.isPlaying) source.Stop();
        }

        private static void Silence(AudioSource source)
        {
            if (!source) return;
            source.Stop();
            source.volume=0;
        }

        private void StopLoop()
        {
            Silence(loop);
            Silence(propLoop);
            Silence(floodLoop);
            Silence(blowLoop);
        }

        internal void StopCabin()
        {
            StopLoop();
            if (cue && cue.isPlaying) cue.Stop();
            warning=false;
            nextTorpedoWarn=0f;
        }

        private void OnDisable() { StopCabin(); }

        private void Play(string name)
        {
            var clip=RefitMedia.Clip(name);
            if (name=="wire_warn.wav" || name==RefitMedia.TorpedoWarnFile)
            {
                duckUntil=Time.unscaledTime+(clip ? clip.length : 1f);
                loop.volume=Mathf.Min(.04f,loop.volume);
                if (floodLoop) floodLoop.volume=Mathf.Min(floodLoop.volume,RefitMedia.FloodRushGain*WarnDuck);
                if (blowLoop) blowLoop.volume=Mathf.Min(blowLoop.volume,RefitMedia.BlowVentGain*WarnDuck);
            }
            RefitMedia.PlayVoice(cue,clip,RefitMedia.AlertGain);
        }
    }
}
