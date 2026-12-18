using System;
using System.Collections.Generic;
using UnityEngine;

namespace Undertow.Content
{
    // The 0.35 drop bays specify zero dimensions. Use the swept envelopes
    // of the 0.35 frames and doors. The C-75 frame runs from y=-2.497
    // to +.520 (underside of top chord); closed doors reach -2.705.
    // LT fins span .444 m. A sliding shelf ends .270 m above the axis.
    internal static class HeavyTorpedoRack
    {
        internal const int PerTier=10, Tiers=6, Mercator=PerTier*Tiers;
        internal const float TierPitch=.51f, Bottom=.11f;
        internal static readonly AswMountSpec[] Catalog=Build();
        static AswMountSpec[] Build()
        {
            var specs=new List<AswMountSpec>();
            foreach(int n in new[]{2,3,4,6,10,Mercator})
            foreach(bool glide in new[]{false,true}){
                string model=glide?"LT-324G":"LT-324";
                specs.Add(new AswMountSpec("UT_Air_Heavy_"+(glide?"lt324g":"lt324")+"_x"+n,
                    model,n,model+" \u00d7"+n,glide?275:235,24+14*n));
            }
            return specs.ToArray();
        }
        internal static bool Carrier(string id)
        {
            return id=="Darkreach" || id=="FastBomber1" || id=="CargoJet1";
        }
        internal static bool Installed(Aircraft a)
        {
            if(!a || a.disabled || !a.definition || !Carrier(a.definition.jsonKey) || !a.weaponManager ||
                a.weaponManager.hardpointSets==null)return false;
            foreach(var set in a.weaponManager.hardpointSets){
                if(set==null)continue;
                var m=set.mount.WeaponMount;
                if(m && m.jsonKey!=null && m.jsonKey.StartsWith("UT_Air_Heavy_",StringComparison.Ordinal))return true;
            }
            return false;
        }
        internal static int Capacity(string id,string set)
        {
            if(id=="CargoJet1" && (set=="Forward Drop Bays" || set=="Rear Drop Bays"))return Mercator;
            if(id=="Darkreach"){
                if(set=="Inner Weapon Bays (Combined)")return 6;
                if(set=="Inner Weapon Bays (Rear)" || set=="Inner Weapon Bays (Front)")return 3;
                if(set=="Outer weapon bays")return 4;
            }
            if(id=="FastBomber1"){
                if(set=="Combined Weapon Bays")return 6;
                if(set=="Forward Weapon Bay" || set=="Rear Weapon Bay")return 3;
                if(set=="Wing Pylons")return 2;
            }
            return 0;
        }
        internal static bool IsRack(string model,int count)
        {
            return DepthBay.Find(model,count)!=null || count>1 && (model=="LT-324" || model=="LT-324G") &&
                (count==2 || count==3 || count==4 || count==6 || count==10 || count==Mercator);
        }
        internal static Vector3 Offset(int count,int index)
        {
            if(count==Mercator){
                // Opposite sides of the centreline alternate within each row.
                int column=index%5;
                int side=column==0?0:((column+1)/2)*(column%2==1?1:-1);
                return new Vector3(side*.52f,Bottom+(index/PerTier)*TierPitch,
                    (index%PerTier<5?-1.62f:1.62f)+.32f);
            }
            int cols=count>=4?count/2:count;
            float pitch=count==10?.50f:cols==2?.61f:.52f;
            return new Vector3((index%cols-(cols-1)*.5f)*pitch,
                count==10?.45f:count==2?-.36f:-.13f,
                (count>=4?(index<cols?-1.62f:1.62f):0)+(count==10?.32f:0));
        }

        // Mesh and finish are immutable, shared by the preview and flying copies.
        // Keep them outside UT_VisualStores so the weapon wheel counts fish only.
        static readonly Dictionary<int,Mesh> frames=new Dictionary<int,Mesh>();
        static Material steel,alloy;
        static readonly Dictionary<int,Mesh> shelves=new Dictionary<int,Mesh>();
        internal static void SetShelves(Transform stores,int remaining,DepthBay bay)
        {
            // Each sliding tray withdraws when its last pair of shoes releases.
            // The next drop has a clear path through all lower levels.
            var frame=stores.parent.Find("Mercator frame");
            if(!frame)return;
            int perTier=bay==null?PerTier:bay.PerTier;
            for(int i=0;i<frame.childCount;i++){
                var tray=frame.GetChild(i).gameObject;
                bool engaged=remaining>stores.childCount-(i+1)*perTier;
                if(tray.activeSelf!=engaged)tray.SetActive(engaged);
            }
        }
        static Material Finish(Color color)
        {
            var m=new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.hideFlags=HideFlags.DontUnloadUnusedAsset;
            m.SetColor("_BaseColor",color);m.SetFloat("_Metallic",.73f);m.SetFloat("_Smoothness",.42f);
            return m;
        }
        internal static void Attach(Transform rack,int count,DepthBay bay)
        {
            Mesh mesh;
            bool tower=bay!=null || count==Mercator;
            int key=bay==null?count:~Array.IndexOf(DepthBay.All,bay);
            if(!frames.TryGetValue(key,out mesh) || !mesh)
                frames[key]=mesh=tower?new Builder().Tower(bay):new Builder().Create(count);
            EnsureFinish();
            var go=new GameObject(tower?"Mercator frame":count==10?"Mercator twin drop cassette":"LT suspension beam");
            go.transform.SetParent(rack,false);
            go.layer=rack.gameObject.layer;
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials=new[]{steel,alloy};
            if(tower){
                Mesh shelf;
                if(!shelves.TryGetValue(key,out shelf) || !shelf)
                    shelves[key]=shelf=bay==null?new Builder().Tray():new Builder().DepthTray(bay);
                for(int i=0;i<(bay==null?Tiers:bay.Tiers);i++){
                    var stage=new GameObject("Sliding tray "+i);
                    stage.layer=go.layer;stage.transform.SetParent(go.transform,false);
                    stage.transform.localPosition=Vector3.up*(bay==null?Bottom+TierPitch*i:bay.Bottom+bay.Pitch*i);
                    stage.AddComponent<MeshFilter>().sharedMesh=shelf;
                    stage.AddComponent<MeshRenderer>().sharedMaterials=new[]{steel,alloy};
                }
            }
            Pack035.BindFog(go);
        }
        static void EnsureFinish()
        {
            if(!steel)steel=Finish(new Color(.21f,.25f,.26f));
            if(!alloy)alloy=Finish(new Color(.61f,.64f,.62f));
        }
        // The glide kit export is deployed (1.96 m span). The carried version
        // uses the common 324 body and two folded blades along the shoulders.
        static Mesh folded;
        internal static void FoldedKit(Transform item)
        {
            EnsureFinish();
            if(!folded)folded=new Builder().Kit();
            var go=new GameObject("LT-324G stowed wings");
            go.layer=item.gameObject.layer;go.transform.SetParent(item,false);
            go.AddComponent<MeshFilter>().sharedMesh=folded;
            go.AddComponent<MeshRenderer>().sharedMaterials=new[]{steel,alloy};
            Pack035.BindFog(go);
        }

        sealed class Builder
        {
            readonly List<Vector3> points=new List<Vector3>();
            readonly List<int>[] faces={new List<int>(),new List<int>()};
            void Quad(int mat,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
            {
                int k=points.Count;
                points.Add(a);points.Add(b);points.Add(c);points.Add(d);
                faces[mat].AddRange(new[]{k,k+1,k+2,k,k+2,k+3});
            }
            void Box(int mat,Vector3 p,float w,float h,float l)
            {
                var axes=new[]{Vector3.right*w*.5f,Vector3.up*h*.5f,Vector3.forward*l*.5f};
                for(int j=0;j<3;j++)for(int sign=-1;sign<=1;sign+=2){
                    Vector3 mid=p+axes[j]*sign,u=axes[(j+1)%3]*sign,v=axes[(j+2)%3];
                    Quad(mat,mid-u-v,mid+u-v,mid+u+v,mid-u+v);
                }
            }
            // Open-bottom saddles, rolled flanges, and paired release shoes.
            void Saddle(Vector3 p,float inner=.166f,float outer=.19f)
            {
                Vector3 dz=Vector3.forward*.038f;
                for(int k=-7;k<7;k++){
                    float a=k*.19f,b=(k+1)*.19f;
                    var u=new Vector3(Mathf.Sin(a),Mathf.Cos(a),0);
                    var v=new Vector3(Mathf.Sin(b),Mathf.Cos(b),0);
                    Vector3 i=p+u*inner,j=p+v*inner,x=p+u*outer,y=p+v*outer;
                    Quad(1,x-dz,x+dz,y+dz,y-dz);
                    Quad(0,i-dz,j-dz,j+dz,i+dz);
                    Quad(1,i+dz,j+dz,y+dz,x+dz);
                    Quad(1,i-dz,x-dz,y-dz,j-dz);
                }
                for(int s=-1;s<=1;s+=2){
                    if(inner>.17f){
                        var shoe=p+new Vector3(s*(inner+.004f),inner*.22f,0);
                        Box(0,shoe,.016f,.038f,.087f);
                        Box(1,shoe+Vector3.right*(s*.009f),.006f,.018f,.027f);
                        continue;
                    }
                    Box(0,p+new Vector3(s*.18f,.047f,0),.034f,.061f,.101f);
                    Box(1,p+new Vector3(s*.20f,.047f,0),.014f,.025f,.026f);
                }
            }
            void Brace(Vector3 a,Vector3 b)
            {
                Vector3 x=Vector3.right*.018f,y=Vector3.Cross((b-a).normalized,x);
                Quad(0,a-x-y,a+x-y,b+x-y,b-x-y);
                Quad(0,a+x+y,a-x+y,b-x+y,b+x+y);
                Quad(1,a+x-y,a+x+y,b+x+y,b+x-y);
                Quad(1,a-x+y,a-x-y,b-x-y,b-x+y);
            }
            internal Mesh Tower(DepthBay bay)
            {
                // Inboard of the end trusses, allowing 85 mm for each foot.
                int tiers=bay==null?Tiers:bay.Tiers;
                float pitch=bay==null?TierPitch:bay.Pitch;
                float railY=bay==null?Bottom+.228f:bay.Bottom+bay.Above+.024f;
                float lo=.025f,hi=railY+(tiers-1)*pitch+(bay==null?.042f:.039f);
                for(int sign=-1;sign<=1;sign+=2){
                    float x=sign*1.335f;
                    for(int i=0;i<4;i++){
                        float z=-4.395f+i*2.93f;
                        Box(0,new Vector3(x,(lo+hi)/2,z),.072f,hi-lo,.084f);
                        foreach(float y in new[]{lo,hi-.02f})
                            Box(1,new Vector3(x,y,z),.113f,.036f,.17f);
                        if(i<3)Brace(new Vector3(x,(i%2==0?lo:hi),z),new Vector3(x,(i%2==0?hi:lo),z+2.93f));
                    }
                    for(int k=0;k<tiers;k++){
                        var rail=new Vector3(x,railY+pitch*k,-.01f);
                        Box(0,rail,.084f,.064f,8.94f);
                        Box(1,rail+Vector3.up*.033f,.094f,.012f,8.94f);
                    }
                }
                return FinishMesh("C-75 braced uprights");
            }
            internal Mesh DepthTray(DepthBay bay)
            {
                float top=bay.Above+.026f;
                for(int i=0;i<bay.PerTier;i++){
                    var p=bay.Offset(i)-Vector3.up*bay.Bottom;
                    Box(0,p+new Vector3(0,top-.009f,(bay.Aft+bay.Fore)*.5f),.054f,.020f,bay.Fore-bay.Aft+.14f);
                    foreach(float z in new[]{bay.Aft,bay.Fore}){
                        var seat=p+Vector3.forward*z;
                        float radius=bay.SeatRadius(z);
                        Saddle(seat,radius+.005f,radius+.020f);
                        float lower=radius+.017f;
                        Box(1,seat+Vector3.up*((top+lower)*.5f),.072f,top-lower,.076f);
                        if(i%bay.Columns==0)Box(0,new Vector3(0,top,seat.z),2.67f,.032f,.084f);
                        Box(1,seat+Vector3.up*(top+.016f),.094f,.008f,.106f);
                    }
                }
                return FinishMesh(bay.Spec.Model+" suspension tray");
            }
            internal Mesh Tray()
            {
                for(int i=0;i<PerTier;i++){
                    var p=Offset(Mercator,i)-Vector3.up*Bottom;
                    Box(0,p+Vector3.up*.204f,.078f,.039f,1.8f);
                    for(int sign=-1;sign<=1;sign+=2){
                        var seat=p+Vector3.forward*(.68f*sign);
                        Saddle(seat);
                        if(i%5==0)Box(0,new Vector3(0,.245f,seat.z),2.67f,.05f,.109f);
                        Box(1,seat+Vector3.up*.219f,.12f,.02f,.133f);
                    }
                }
                return FinishMesh("C-75 suspension tray");
            }
            internal Mesh Create(int count)
            {
                int cols=count>=4?count/2:count;
                var first=Offset(count,0);
                float span=-2*first.x+.25f,center=count==10?.32f:0;
                float length=count==10?7.85f:count>=4?5.95f:2.65f;
                for(int s=-1;s<=1;s+=2){
                    var c=new Vector3(s*span*.31f,first.y+.318f,center);
                    Box(0,c,.089f,.085f,length);
                    Box(1,c+Vector3.up*.044f,.12f,.018f,length);
                    if(count==10){
                        for(int end=-1;end<=1;end+=2){
                            var foot=c+Vector3.forward*end*3.66f;
                            Box(0,foot+Vector3.up*.14f,.115f,.25f,.17f);
                            Box(1,foot+Vector3.up*.267f,.25f,.04f,.31f);
                        }
                    }
                }
                for(int i=0;i<count;i++){
                    var p=Offset(count,i);
                    Box(0,p+Vector3.up*.21f,.08f,.06f,1.74f);
                    for(int sign=-1;sign<=1;sign+=2){
                        var seat=p+Vector3.forward*(.68f*sign);
                        Saddle(seat);
                        if(i%cols==0)Box(0,new Vector3(0,seat.y+.263f,seat.z),span,.072f,.14f);
                        Box(1,seat+Vector3.up*.30f,.11f,.022f,.10f);
                    }
                }
                return FinishMesh("LT-324 frame "+count);
            }
            internal Mesh Kit()
            {
                for(int sign=-1;sign<=1;sign+=2){
                    Box(0,new Vector3(sign*.149f,.075f,0),.045f,.106f,.96f);
                    Box(1,new Vector3(sign*.18f,.075f,0),.022f,.085f,.94f);
                    Box(1,new Vector3(sign*.126f,.105f,-.43f),.086f,.061f,.09f);
                }
                return FinishMesh("LT-324G stowed");
            }
            Mesh FinishMesh(string label)
            {
                var m=new Mesh{name=label,hideFlags=HideFlags.DontUnloadUnusedAsset};
                m.SetVertices(points);m.subMeshCount=2;
                for(int i=0;i<2;i++)m.SetTriangles(faces[i],i);
                m.RecalculateNormals();m.RecalculateBounds();
                return m;
            }
        }
    }
}
