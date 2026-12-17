using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Content;

namespace Undertow.Boss
{
    public sealed class K99BInterceptorDrone : MonoBehaviour
    {
        internal const string Key="UT_K99B_Interceptor";
        internal const float Cruise=260,Dash=340,Optical=12000,Fuze=22,Radius=22,MaxG=18,Gain=5;
        internal static MissileDefinition Definition;
        internal bool Retired,Terminal;
        Missile body;
        K99BBossController host;
        Unit target;
        Vector3 velocity;
        GlobalPosition last;
        float born,check,blind;
        Mesh mesh;

        internal static K99BInterceptorDrone Spawn(K99BBossController b,int side,Unit target)
        {
            var hp=b.Rig[side==0?"HP_InterceptorDrone_L":"HP_InterceptorDrone_R"];
            var v=b.Model.TransformDirection(Quaternion.Euler(-24,0,0)*Vector3.forward)*Cruise;
            var m=NetworkSceneSingleton<Spawner>.i.SpawnMissile(Definition,hp.position,Quaternion.LookRotation(v),v,null,b.Boat.Ship);
            if(!m) return null;
            var d=m.GetComponent<K99BInterceptorDrone>();
            d.host=b; d.target=target; d.velocity=v; d.last=target.transform.position.ToGlobalPosition();
            m.SetTangible(true);
            m.rb.detectCollisions=true; m.rb.linearVelocity=v;
            m.GetComponent<CapsuleCollider>().enabled=true;
            foreach(var c in b.GetComponentsInChildren<Collider>()) Physics.IgnoreCollision(m.GetComponent<CapsuleCollider>(),c);
            OrdnanceEffects.MuzzlePuff(hp.position,v.normalized,1);
            return d;
        }
        void Awake() {terrain=LayerMask.GetMask("Terrain");body=GetComponent<Missile>();born=Time.time;}
        void Start() {body.AddIRSource(new IRSource(transform,.3f,false));}
        // Bake only triangles belonging to the released craft. The armature and lift stay aboard.
        void Attach(K99BBossController b)
        {
            var rig=b.Rig;
            var r=rig["SK_K99B_DroneCatapult"].GetComponent<SkinnedMeshRenderer>();
            var bones=r.bones; var craft=rig["DEF_InterceptorDrone_L"];
            rig.Drone(6,112,0);
            mesh=new Mesh();
            r.BakeMesh(mesh);
            var weights=r.sharedMesh.boneWeights;
            bool[] take=bones.Select(t=>t==craft || t.IsChildOf(craft)).ToArray();
            var verts=mesh.vertices; var normals=mesh.normals;
            for(int i=0;i<verts.Length;i++)
            {
                verts[i]=craft.InverseTransformPoint(r.transform.TransformPoint(verts[i]));
                verts[i]=new Vector3(verts[i].x,verts[i].z,-verts[i].y);
                Vector3 n=craft.InverseTransformDirection(r.transform.TransformDirection(normals[i]));
                normals[i]=new Vector3(n.x,n.z,-n.y);
            }
            mesh.vertices=verts;mesh.normals=normals;
            for(int j=0;j<mesh.subMeshCount;j++)
            {
                var indices=mesh.GetTriangles(j);
                var tris=new List<int>();
                for(int k=0;k<indices.Length;k+=3)
                    if(take[weights[indices[k]].boneIndex0])
                    {tris.Add(indices[k]);tris.Add(indices[k+1]);tris.Add(indices[k+2]);}
                mesh.SetTriangles(tris,j,false);
            }
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(5,2,7));
            gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            gameObject.AddComponent<MeshRenderer>().sharedMaterials=r.sharedMaterials;
            b.Drones.Pose(0);
        }
        void LateUpdate()
        {
            if(!mesh && body && body.owner)
            {
                if(!host) host=body.owner.GetComponent<K99BBossController>();
                if(host && host.Loaded && host.Drones!=null) Attach(host);
            }
        }
        float bank;
        static IRFlare[] flares;
        static float flareScan;
        int terrain;
        static bool Glare(Vector3 point)
        {
            if(flares==null || Time.time>=flareScan)
            {
                flareScan=Time.time+.4f;
                flares=FindObjectsByType<IRFlare>(UnityEngine.FindObjectsSortMode.InstanceID);
            }
            int count=0;
            foreach(var f in flares)
                if(f && (f.transform.position-point).sqrMagnitude<250000 && ++count==3) return true;
            return false;
        }
        internal static float BankStep(float roll,float goal,float dt)
        {
            return Math.Max(roll-240*dt,Math.Min(roll+240*dt,Math.Max(-82,Math.Min(82,goal))));
        }
        internal static bool Pass(Vector3 gap,Vector3 step)
        {
            float f=Math.Max(0,Math.Min(1,-Vector3.Dot(gap,step)/Math.Max(.0001f,step.sqrMagnitude)));
            return (gap+step*f).sqrMagnitude<=Fuze*Fuze;
        }
        // Game steering uses a short animation look-ahead and a lift-limited turn.
        // Bank is part of the movement, not just a roll on the displayed mesh.
        internal static Vector3 Fly(Vector3 v,Vector3 delta,Vector3 drift,float speed,float dt,ref float roll)
        {
            float distance=delta.magnitude;
            float look=Math.Min(3,distance/Math.Max(1,speed));
            var forward=v.normalized;
            var right=Vector3.Cross(Vector3.up,forward).normalized;
            if(right.sqrMagnitude<.1f) right=Vector3.right;
            var up=Vector3.Cross(forward,right).normalized;
            var wish=(delta+drift*look).normalized;
            // Taper turn corrections close to the mark so a crossing target
            // cannot keep flipping the bank from stop to stop.
            float gain=Gain*(.75f+.25f*Math.Min(1,distance/1200));
            var cmd=(wish-forward)*(speed*gain)+Vector3.up*9.81f;
            float side=Vector3.Dot(cmd,right), pitch=Vector3.Dot(cmd,up);
            if(Vector3.Dot(wish,forward)<-.95f && Math.Abs(side)<1) side=MaxG*9.81f;
            roll=BankStep(roll,(float)Math.Atan2(side,Math.Max(1,Math.Abs(pitch)))*57.29578f,dt);
            float rad=roll*.017453293f;
            var lift=right*(float)Math.Sin(rad)+up*((pitch<0?-1:1)*(float)Math.Cos(rad));
            float force=Math.Min(MaxG*9.81f,Math.Max(0,Vector3.Dot(lift,cmd)));
            var next=v+(lift*force-Vector3.up*9.81f)*dt;
            return next.normalized*Math.Max(v.magnitude-45*dt,Math.Min(v.magnitude+45*dt,speed));
        }
        void FixedUpdate()
        {
            if(!body || !body.IsServer || Retired) return;
            if(host && host.Dead || body.disabled || Time.time-born>245 || transform.position.y<Datum.LocalSeaY) {End(false);return;}
            var pos=transform.position;
            if(!target || target.disabled) {End(false);return;}
            var gap=target.transform.position-pos;
            Terminal=gap.sqrMagnitude<=Optical*Optical && blind<Time.time &&
                !Physics.Linecast(pos,target.transform.position,terrain,QueryTriggerInteraction.Ignore);
            if(Terminal && Time.time>=check)
            {
                check=Time.time+.4f;
                if(Glare(target.transform.position))
                {blind=Time.time+3;Terminal=false;}
            }
            if(Terminal || (host && !host.Diving && host.Depth<=1 && host.AI.Known(target))) last=target.transform.position.ToGlobalPosition();
            var desired=last.ToLocalPosition()-pos;
            var drift=Terminal && target.rb?target.rb.linearVelocity:Vector3.zero;
            if(Terminal && Pass(gap,(drift-velocity)*Time.fixedDeltaTime)) {End(true);return;}
            velocity=Fly(velocity,desired,drift,Terminal?Dash:Cruise,Time.fixedDeltaTime,ref bank);
            body.rb.useGravity=false;body.rb.linearVelocity=velocity;
            body.rb.MoveRotation(Quaternion.LookRotation(velocity)*Quaternion.AngleAxis(-bank,Vector3.forward));body.speed=velocity.magnitude;
            body.radarAlt=pos.y-Datum.LocalSeaY;
        }
        void OnCollisionEnter(Collision c)
        {
            if(body && body.IsServer) End(c.collider.GetComponentInParent<Aircraft>()==target);
        }
        void End(bool hit)
        {
            if(Retired) return;
            Retired=true;
            if(body.disabled) return;
            if(hit) K99BShell.Fragment(transform.position,Radius,body.ownerID,body.owner,null,target as Aircraft);
            body.Detonate(-transform.forward,false,false);
        }
        void OnDestroy() {if(mesh) Destroy(mesh);}
    }
}
