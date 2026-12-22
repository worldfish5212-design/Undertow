using System;
using System.Linq;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Boss
{
    public sealed class K99BBossController : MonoBehaviour
    {
        internal SubmarinePlatform Boat;
        internal NuclearOption.SavedMission.SavedShip RaidPatrol;
        internal float StalkUntil;

        internal void BeginRaid(NuclearOption.SavedMission.SavedShip saved)
        {
            if (RaidPatrol != null) return;
            RaidPatrol = saved;
            StalkUntil = Time.time + 45f;
            Boat = GetComponent<SubmarinePlatform>();
            Fortress = Boat.EmergencyBlow = Boat.CrashDive = false;
            Boat.OrderedDepth = 100f;
            Boat.SilentRunning = true;
            Boat.EngineOrder = Telegraph.AheadOneThird;
            if (Boat.Masts != null) Boat.Masts.LowerAll();
            // The mission pose is already submerged when Mirage spawns the unit.
            // The platform repeats the normal peer-side purge on its first keel sample.
            StockTargeting.PurgeTracks(GetComponent<Ship>());
        }
        internal K99BAnimator Rig;
        internal Transform Model;
        internal bool Loaded;
        internal K99BDamageSystem Damage;
        internal K99BPointDefence PD;
        internal K99BVlsController Vls;
        internal K99BSubseaAndPlanes Planes;
        internal K99BDroneCatapult Drones;
        internal K99BRailgun Rail;
        internal K99BBossAI AI;
        internal K99BConsole Console;
        internal uint Received;
        float broadcast;
        internal bool Escalated {get{return NetworkSceneSingleton<MissionManager>.i && MissionManager.AllowTactical();}}
        internal const float DeployRate=30*.43f;
        internal const float RapidDeployRate=110f;
        internal K99BAudio Audio;
        K99BWreck wreck;
        internal bool CoolingJamActive {get{return Rail!=null && !Dead && K99BCoolingFx.Active(Rail.Frame,Rail.Heat,Damage.Alive("railgun_cooling"));}}
        K99BCoolingFx cooling;
        internal static readonly System.Collections.Generic.List<K99BBossController> Venting=new System.Collections.Generic.List<K99BBossController>();
        bool listed;
        void VentingState(bool value)
        {
            if(listed==value) return;
            if(value) Venting.Add(this);else Venting.Remove(this);
            listed=value;
        }
        internal float Deploy=1,Assembly=1,SailDeploy=1;
        internal float EffectiveSailFrame {get{return Mathf.Max(Deploy,SailDeploy);}}
        // Inherit any travel already provided by Fortress before its clock retreats.
        internal static float SailStep(float sail,float deploy,bool needed,float dt,float rate=DeployRate)
        {
            float step=rate*dt;
            return needed?Math.Min(100,Math.Max(sail,deploy)+step):Math.Max(1,sail-step);
        }
        internal static bool SailChannel(string n)
        {
            return n=="DEF_Sail_R" || n=="DEF_SailHatch_R" || n=="DEF_SailHatch_R_R" ||
                n.StartsWith("DEF_SailHatch_R_Trim",StringComparison.Ordinal) ||
                n.StartsWith("DEF_SailHatch_R_R_Trim",StringComparison.Ordinal);
        }
        bool FortressChannel(string n)
        {
            if(SailChannel(n)) return false;
            string zone=Rig.Manifest.Zones[n];
            return zone=="sail" || zone=="sail_fcr" || zone=="sail_aesa" || zone=="pd_grid";
        }
        internal bool Fortress,NuclearPermission;
        internal float Depth {get{return Boat.Depth-Boat.SurfacedDraft;}}
        // SetManualHelm is shared by local boarding and the server's validated remote seat.
        internal bool IsPlayerControlled {get{return Boat.ManualHelm;}}
        internal bool RemoteDive,RapidDeploy;
        internal bool Diving {get{return Boat.Ship.IsServer?Boat.OrderedDepth>Boat.SurfacedDraft+.5f && !Boat.EmergencyBlow:RemoteDive;}}
        internal static bool SurfaceWindow(bool diving,float depth,bool holding)
        {
            return !diving && depth<=(holding?2.8f:2.5f);
        }
        internal bool CanDeploy {get{return SurfaceWindow(Diving,Depth,false);}}
        internal bool CanStayUp {get{return SurfaceWindow(Diving,Depth,true);}}
        internal bool Active {get{return !Dead && Fortress && CanStayUp && Deploy>=160 && !Boat.Ship.disabled;}}
        internal static bool DeepOrder(float ordered,float scope,bool blow)
        {
            return !blow && ordered>scope+5f;
        }
        internal bool DeepDive {get{return DeepOrder(Boat.OrderedDepth,Boat.Spec.PeriscopeDepth,Boat.EmergencyBlow);}}
        internal static bool HoldSail(bool deep,bool crash,MastSet masts,float sail)
        {
            return deep && !crash && (!masts.AllDown || sail>1);
        }
        internal bool BlockDive {get{return !Dead && Loaded && Drones!=null && Diving && (!Drones.Sealed || Deploy>1 || Assembly>1 || Vls.Pending.Count!=0 ||
            HoldSail(DeepDive,Boat.CrashDive,Boat.Masts,SailDeploy));}}
        const float ModelWaterlineY=-2.20f;
        int partLayer;
        internal K99BScreen Screen;
        internal K99BBattleDamage Battle;
        internal K99BDeathSequence death;
        internal static bool Fatal(bool latched,bool disabled,bool cooked,float hp)
        {
            return latched || disabled || cooked || hp<=.0001f;
        }
        internal bool Dead { get {return Fatal(death!=null,Boat && Boat.Ship && Boat.Ship.disabled,
            Damage!=null && Damage.Cooked,Damage==null?1:Damage.Health);} }
        void Disabled(Unit unit) {Kill();}
        internal void Kill()
        {
            if(death!=null || Audio==null) return;
            Fortress=NuclearPermission=false;
            Boat.EmergencyBlow=Boat.CrashDive=false;
            Boat.EngineOrder=Telegraph.Stop;Boat.RudderOrder=0;
            Rail.Blackout();
            Rig.Light("rad_heat",0);Rig.Light("mag_glow",0);Rig.Light("fcr_lock",0);
            AI.Tracks.Clear();
            Vls.Pending.Clear();Vls.Flights.Clear();
            Drones.Mode=K99BDroneCatapult.Command.Hold;
            PD.Enable(false);
            PD.SyncVisibility(Deploy,false);
            Damage.Search.activated=Damage.Director.activated=Damage.Emitting=false;
            if(Boat.Defense) Boat.Defense.enabled=false;
            VentingState(false);
            if(wreck!=null) wreck.Stop();
            if(cooling!=null) cooling.Tick(false);
            Screen.Cancel();
            Audio.Stop();
            death=new K99BDeathSequence(this);
            if(Boat.Ship.IsServer && Helm.HelmStation.Instance && Helm.HelmStation.Instance.Network!=null)
                Helm.HelmStation.Instance.Network.PublishBoss(this);
        }
        internal Vector3 CountermeasurePoint(string key,float side)
        {
            if(key=="TD1") return Rig["HP_TD1_Tow"].position;
            bool port=Damage.Alive("cm_port") && (side<0 || !Damage.Alive("cm_stbd"));
            return Rig["HP_"+key+(port?"_P":"_S")+(key=="ATT16"?"1":"")].position;
        }
        void Start()
        {
            Boat=GetComponent<SubmarinePlatform>();
            try
            {
                var part=GetComponentsInChildren<ShipPart>(true).FirstOrDefault();
                if(!part) throw new InvalidOperationException("Missing K99B ship part");
                partLayer=part.gameObject.layer;
                foreach(var r in GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff=true;
                Model=new GameObject("K99B").transform;
                Model.SetParent(transform,false);
                Rig=K99BGlbLoader.Acquire(Model,partLayer);
                Rig.Sample(1,1);
                Rig.StowShells();
                Planes=new K99BSubseaAndPlanes(this);
                // Create these after the donor renderer sweep. They follow the model waterline.
                var wake=GetComponent<Content.SubmarinePropWake>();
                if(wake && !Application.isBatchMode) wake.BindJets(Model);
                Loaded=true;
                UndertowPlugin.Log.LogInfo("K99B loaded "+Rig.Manifest.Zones.Count+" joints, "+Rig.Clips.Count+" clips");
            }
            catch(Exception e) {enabled=false; UndertowPlugin.Log.LogError("K99B load: "+e);}
        }
        void FixedUpdate()
        {
            if(death!=null)
            {
                death.Tick(Time.fixedDeltaTime);
                return;
            }
            if(!Loaded || !Boat.HasDepth || (Boat.Ship.LocalSim && !Boat.Ready)) return;
            Model.localPosition=Vector3.up*(Boat.Hull.KeelLocalY+Boat.SurfacedDraft-ModelWaterlineY);
            if(Damage==null)
            try
            {
                if (!GameEncyclopedia.Current) return;
                var original=GetComponentsInChildren<Collider>(true).Where(c=>c.GetComponent<ShipPart>()).ToArray();
                Damage=new K99BDamageSystem(this,partLayer);
                AI=new K99BBossAI(this);
                Vls=new K99BVlsController(this);
                Rail=new K99BRailgun(this);
                Drones=new K99BDroneCatapult(this);
                PD=new K99BPointDefence(this);
                Console=new K99BConsole(this);
                Screen=new K99BScreen(this);
                Audio=new K99BAudio(this);
                Battle=new K99BBattleDamage(this);
                Boat.Ship.onDisableUnit+=Disabled;
                foreach(var c in original) if(c) c.enabled=false;
            }
            catch(Exception ex)
            {
                Loaded=false;
                enabled=false;
                UndertowPlugin.Log.LogError("K99B stations: "+ex);
                return;
            }
            float dt=Time.fixedDeltaTime;
            if(Dead)
            {
                Kill();
                death.Tick(dt);
                return;
            }
            bool server=Boat.Ship.IsServer;
            if(server)
            {
                if(!Escalated) NuclearPermission=false;
                Screen.Tick(dt);
                Damage.Repair(dt);
                AI.Tick();
                if(!CanStayUp) Fortress=false;
                bool up=Fortress;
                RapidDeploy=AI.Evading || AI.NuclearStand || Boat.EmergencyBlow || Boat.CrashDive;
                float rate=RapidDeploy?RapidDeployRate:DeployRate;
                if(!Damage.Alive("sail") || Boat.CrashDive || Boat.Depth>Boat.Spec.PeriscopeDepth+5f || DeepDive) Boat.Masts.LowerAll();
                SailDeploy=SailStep(SailDeploy,Deploy,Boat.Masts.NeedsSail,dt,rate);
                Deploy=Mathf.MoveTowards(Deploy,up?160:1,dt*rate);
                Assembly=Mathf.MoveTowards(Assembly,Damage.RailgunDestroyed?(up?270:1):(up && Damage.Alive("spine")) || Rail.Frame>0 || Assembly>=270 && Rail.Elevation>K99BRailgun.Rest?270:1,dt*rate);
            }
            Rig.Sample(2,EffectiveSailFrame,SailChannel);
            Rig.Sample(2,Deploy,FortressChannel);
            PD.Enable(Active);
            PD.SyncVisibility(Deploy,true);
            Rig.Assemble(Assembly);
            Planes.Tick(dt);
            if(server) PD.Feed();
            if(Damage.RailgunDestroyed)
            {
                if(wreck==null) wreck=new K99BWreck(this);
                wreck.Tick();
            }
            else
            {
                if(wreck!=null) {wreck.Restore();wreck=null;}
                if(server) Rail.Tick(dt);else Rail.Interpolate(dt);
                Rail.Pose();
            }
            VentingState(CoolingJamActive);
            if(!Application.isBatchMode)
            {
                if(cooling==null && CoolingJamActive) cooling=new K99BCoolingFx(this);
                if(cooling!=null) cooling.Tick(CoolingJamActive);
            }
            Damage.Update(Active,Rail.Locked);
            Vls.Tick(dt);
            Drones.Tick(dt);
            Battle.Refresh();
            Audio.Tick();
            if(server && Time.time>=broadcast && Helm.HelmStation.Instance && Helm.HelmStation.Instance.Network!=null)
            {
                broadcast=Time.time+.125f;
                Helm.HelmStation.Instance.Network.PublishBoss(this);
            }
        }
        void OnDestroy()
        {
            VentingState(false);
            if(Boat && Boat.Ship) Boat.Ship.onDisableUnit-=Disabled;
            if(Screen!=null) Screen.Cancel();
            if(Battle!=null) Battle.Dispose();
            if(Audio!=null) Audio.Dispose();
            if(Rig!=null) K99BGlbLoader.Release(Rig);
        }
    }
}
