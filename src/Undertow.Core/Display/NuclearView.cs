using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Undertow.Display
{
    // Render a diffuse, spectrally filtered pulse in the direction of ground zero.
    // Never change a shared material, the blast simulation or a particle timeline.
    internal sealed class NuclearView
    {
        internal readonly MushroomCloud Cloud;
        readonly Renderer[] meshes;
        readonly Renderer fire;
        readonly bool[] before;
        readonly float start;
        bool masked;
        GameObject bloom;
        Material haze;
        Texture2D gradient;
        Mesh quad;
        internal static bool Matches(string name)
        {
            if(name.EndsWith("(Clone)",StringComparison.Ordinal)) name=name.Substring(0,name.Length-7);
            return name=="explosion_1kt" || name=="explosion_20kt" || name=="explosion_250kt";
        }
        internal static float WaterPath(float depth,float height,float range)
        {
            return depth<=0 ? 0 : range*depth/(depth+Math.Max(height,0));
        }
        internal static Color Transmission(float metres)
        {
            return new Color((float)Math.Exp(-.16*metres),(float)Math.Exp(-.034*metres),
                (float)Math.Exp(-.028*metres),1);
        }
        internal NuclearView(MushroomCloud cloud)
        {
            Cloud=cloud;
            meshes=cloud.GetComponentsInChildren<Renderer>(true);
            foreach(var r in meshes) if(r is MeshRenderer && r.name=="MushroomCloud") fire=r;
            before=new bool[meshes.Length];
            start=Time.time;
        }
        void Create()
        {
            var shader=Shader.Find("Sprites/Default");
            if(!shader || !shader.isSupported) return;
            gradient=new Texture2D(128,128,TextureFormat.RGBA32,false);
            gradient.wrapMode=TextureWrapMode.Clamp;
            var pixels=new Color32[128*128];
            for(int i=0;i<pixels.Length;i++){
                float x=(i%128-63.5f)/63.5f,y=(i/128-63.5f)/63.5f;
                float k=Mathf.Max(0,1-x*x-y*y);
                pixels[i]=new Color(1,1,1,k*k*k);
            }
            gradient.SetPixels32(pixels);gradient.Apply(false,true);
            haze=new Material(shader){mainTexture=gradient,renderQueue=3100};
            bloom=new GameObject("Subsurface blast scatter");
            quad=new Mesh();
            quad.vertices=new[]{new Vector3(-1,-1),new Vector3(-1,1),new Vector3(1,1),new Vector3(1,-1)};
            quad.uv=new[]{Vector2.zero,Vector2.up,Vector2.one,Vector2.right};
            quad.triangles=new[]{0,1,2,0,2,3};
            bloom.AddComponent<MeshFilter>().sharedMesh=quad;
            bloom.AddComponent<MeshRenderer>().sharedMaterial=haze;
        }
        internal void Draw(Camera camera,float depth)
        {
            if(!Cloud || !Cloud.isActiveAndEnabled || masked) return;
            masked=true;
            for(int i=0;i<meshes.Length;i++) if(meshes[i]){
                before[i]=meshes[i].forceRenderingOff;
                meshes[i].forceRenderingOff=true;
            }
            var eye=camera.transform.position;
            var ray=(fire && fire.enabled?fire.bounds.center:Cloud.transform.position)-eye;
            float range=ray.magnitude,age=Time.time-start;
            float path=WaterPath(depth,ray.y-depth,range);
            if(range<.01f || age>12 || path>250 || Vector3.Dot(camera.transform.forward,ray)<=0) return;
            var t=Transmission(path);
            float pulse=Mathf.Exp(-age*.28f)*Mathf.Clamp01(1800f/Mathf.Max(1,range));
            if(!bloom) Create();
            if(!bloom) return;
            float distance=Mathf.Max(3,camera.nearClipPlane*4);
            bloom.transform.SetPositionAndRotation(eye+ray.normalized*distance,Quaternion.LookRotation(ray));
            bloom.transform.localScale=Vector3.one*distance*Mathf.Clamp(.3f+path*.004f+100/range,.32f,1.6f);
            haze.color=new Color(t.r/t.b,.85f*t.g/t.b,1,Mathf.Min(.9f,2*pulse*t.b));
            bloom.SetActive(true);
        }
        internal void Restore()
        {
            if(!masked) return;
            for(int i=0;i<meshes.Length;i++) if(meshes[i]) meshes[i].forceRenderingOff=before[i];
            if(bloom) bloom.SetActive(false);
            masked=false;
        }
        internal void Dispose()
        {
            Restore();
            if(bloom) Object.Destroy(bloom);
            if(quad) Object.Destroy(quad);
            if(haze) Object.Destroy(haze);
            if(gradient) Object.Destroy(gradient);
        }
    }
}
