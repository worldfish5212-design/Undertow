using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Content
{
    /// <summary>
    /// Local cosmetic wake attached to the authored model. A weapon under way drives it with its real speed: the
    /// faster it goes, the denser and larger the bubbles, and a supercavitating one passes from its booster flash
    /// into a dense white cavity once it has run up.
    /// </summary>
    public sealed class StoreWake : MonoBehaviour
    {
        public const float BoostAnimationSeconds=.7f;
        private static readonly Dictionary<string,Material> surfaces = new Dictionary<string,Material>();
        private ParticleSystem bubbles, boost, cavity;
        private float age;
        private bool underwater, transitioned, driven, speedDriven;
        private float acceleration;
        private Vector3 last;
        /// <summary>Bubbles per metre run and their size against the authored one, as last driven.</summary>
        public float Density { get; private set; }
        public float SizeFactor { get; private set; }
        public bool CavityFormed { get { return transitioned; } }

        internal void SetAcceleration(float fraction)
        { driven=true; acceleration=Mathf.Clamp01(fraction); }

        /// <summary>Bubbles per metre and their relative size at a share of the cruise speed (0..1 and a little over).</summary>
        internal static void Scale(float speedFraction,bool supercavitating,out float perMetre,out float size)
        {
            float f=Mathf.Clamp(speedFraction,0f,1.25f);
            perMetre=supercavitating ? Mathf.Lerp(.35f,1.35f,Mathf.Clamp01(f)) : Mathf.Lerp(.45f,.95f,Mathf.Clamp01(f));
            size=Mathf.Lerp(.7f,1.5f,f/1.25f);
        }

        /// <summary>The weapon's real speed now against its cruise speed.</summary>
        internal void Drive(float speed,float cruise)
        {
            float perMetre,size;
            Scale(cruise>0f ? Mathf.Abs(speed)/cruise : 0f,cavity,out perMetre,out size);
            Density=perMetre; SizeFactor=size;
            if (!speedDriven)
            {
                speedDriven=true;
                Grow(bubbles,160);
                Grow(cavity,360);
            }
            Flow(bubbles,transitioned ? perMetre*.35f : perMetre,size);
            Flow(cavity,perMetre,size);
        }

        private static void Grow(ParticleSystem ps,int most)
        {
            if (!ps) return;
            var main=ps.main; main.maxParticles=most;
        }

        private static void Flow(ParticleSystem ps,float perMetre,float size)
        {
            if (!ps) return;
            var emission=ps.emission;
            emission.rateOverTime=2f;
            emission.rateOverDistance=perMetre;
            var main=ps.main;
            main.startSizeMultiplier=size;
        }

        public static StoreWake Attach(GameObject visual, bool supercavitating)
        {
            if (!visual) return null;
            var wake = visual.GetComponent<StoreWake>();
            if (wake) return wake;
            wake=visual.AddComponent<StoreWake>();
            float tail,radius;
            OrdnanceEffects.Measure(visual,out tail,out radius);
            var offset=new Vector3(0f,0f,tail);
            wake.bubbles=Emitter(visual.transform,"bubbles",offset,.22f,.95f,18f);
            if (supercavitating)
            {
                wake.boost=Emitter(visual.transform,"boost",offset,.55f,.25f,28f);
                wake.cavity=Emitter(visual.transform,"cavity",offset,.95f,.65f,25f);
            }
            wake.last=visual.transform.position;
            return wake;
        }

        // A small cached 2x2 sheet for non-motor effects (gas, oil, murk and the underwater flash).
        // Keep the original tile layout so Burst and Emitter can share the same animation settings.
        private static Texture2D PuffSheet(bool hot)
        {
            const int tile = 32;
            var texture = new Texture2D(2 * tile, 2 * tile, TextureFormat.RGBA32, false);
            texture.hideFlags = HideFlags.HideAndDontSave;
            for (int y = 0; y < 2 * tile; y++)
                for (int x = 0; x < 2 * tile; x++)
                {
                    float u = (x % tile + .5f) / tile * 2f - 1f, v = (y % tile + .5f) / tile * 2f - 1f;
                    float r = Mathf.Clamp01(1f - u * u - v * v);
                    float noise = Mathf.PerlinNoise(x * .19f, y * .19f);
                    Color c = hot ? Color.Lerp(new Color(1f,.26f,.05f), new Color(1f,1f,.82f), r * r)
                                  : Color.white * (.6f + .4f * noise);
                    c.a = r * r * (hot ? 1f : .4f + .6f * noise);
                    texture.SetPixel(x, y, c);
                }
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>The shared material of one embedded atlas; null when this build does not carry the picture.</summary>
        internal static Material Surface(string key)
        {
            Material material;
            if (surfaces.TryGetValue(key,out material) && material) return material;
            var shader=Shader.Find("Sprites/Default");
            if (!shader) return null;
            Texture2D tex;
            if (key=="boost" || key=="missile_smoke") tex=PuffSheet(key=="boost");
            else
            {
                var bytes=RefitMedia.Read(key+".png");
                if (bytes==null && key=="prop_bubbles") bytes=RefitMedia.Read("bubbles.png");
                if (bytes==null) return null;
                tex=new Texture2D(2,2,TextureFormat.RGBA32,false) {hideFlags=HideFlags.HideAndDontSave};
                if (!tex.LoadImage(bytes,true)) { Destroy(tex);return null; }
            }
            tex.wrapMode=TextureWrapMode.Clamp;
            material=new Material(shader) {name="UT_Wake_"+key,hideFlags=HideFlags.HideAndDontSave,mainTexture=tex};
            surfaces[key]=material;
            return material;
        }

        internal static ParticleSystem Emitter(Transform parent,string key,Vector3 offset,float size,float life,float rate)
        {
            Material material=Surface(key);
            if (!material) return null;
            var go=new GameObject("UT_Wake_"+key);
            go.SetActive(false);
            go.transform.SetParent(parent,false);
            go.transform.localPosition=offset;
            go.transform.localRotation=Quaternion.Euler(0f,180f,0f);
            var ps=go.AddComponent<ParticleSystem>();
            var main=ps.main;
            main.playOnAwake=false; main.loop=true; main.startLifetime=new ParticleSystem.MinMaxCurve(life*.65f,life);
            main.startSize=new ParticleSystem.MinMaxCurve(size*.65f,size*1.4f);
            main.startSpeed=new ParticleSystem.MinMaxCurve(.35f,1.6f);
            OrdnanceEffects.UseSeaFrame(ps);
            main.maxParticles=64;
            var shape=ps.shape; shape.shapeType=ParticleSystemShapeType.Cone;shape.radius=.08f;shape.angle=12f;
            var emission=ps.emission;emission.rateOverTime=rate;
            var sheet=ps.textureSheetAnimation;
            sheet.enabled=true;sheet.numTilesX=2;sheet.numTilesY=2;
            if (key=="boost") sheet.frameOverTime=new ParticleSystem.MinMaxCurve(1f,AnimationCurve.Linear(0f,0f,1f,.999f));
            else
            {
                sheet.startFrame=new ParticleSystem.MinMaxCurve(0f,.999f);
                sheet.frameOverTime=0f;
            }
            var fade=ps.colorOverLifetime;fade.enabled=true;
            var gradient=new Gradient();
            gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[]{new GradientAlphaKey(.75f,0),new GradientAlphaKey(.55f,.5f),new GradientAlphaKey(0,1)});
            fade.color=gradient;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial=material;
            go.SetActive(true);
            return ps;
        }

        private static void BoundWake(ParticleSystem ps, float max)
        {
            if (!ps) return;
            var main = ps.main;
            if (main.customSimulationSpace != Datum.origin) OrdnanceEffects.UseSeaFrame(ps);
            float life = OrdnanceEffects.SubmergedLifetime(ps.transform.position, ps.shape.radius,
                main.startSize.constantMax, main.startSpeed.constantMax, 0f, max);
            var emission = ps.emission;
            emission.enabled = life > 0f;
            if (life > 0f) main.startLifetime = new ParticleSystem.MinMaxCurve(life * .65f, life);
        }

        private void Update()
        {
            Vector3 p=transform.position;
            if ((p-last).sqrMagnitude>1000f*1000f) Clear();
            last=p;
            bool wet=Datum.origin && GlobalPositionExtensions.ToGlobalPosition(p).y<=.05f;
            if (!wet)
            {
                // through the surface: no new bubbles, the column already in the water rises out by itself
                if (underwater) Stop(ParticleSystemStopBehavior.StopEmitting);
                underwater=false;
                return;
            }
            BoundWake(bubbles, .95f);
            BoundWake(boost, .25f);
            BoundWake(cavity, .65f);
            if (!underwater)
            {
                underwater=true; age=0f; transitioned=false;
                if (bubbles) bubbles.Play();
                if (boost) boost.Play();
            }
            age+=Time.deltaTime;
            if (cavity && !transitioned && (driven ? acceleration>=1f : age>=BoostAnimationSeconds))
            {
                if (boost) boost.Stop(true,ParticleSystemStopBehavior.StopEmitting);
                cavity.Play(); transitioned=true;
            }
        }

        private void Stop(ParticleSystemStopBehavior how)
        {
            if (bubbles) bubbles.Stop(true,how);
            if (boost) boost.Stop(true,how);
            if (cavity) cavity.Stop(true,how);
        }

        private void Clear()
        {
            Stop(ParticleSystemStopBehavior.StopEmittingAndClear);
            underwater=false;
        }
        private void OnDisable() {Clear();}
    }
}
