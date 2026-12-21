using System;
using UnityEngine;
using Undertow.Helm;
using Undertow.Display;
using Undertow.Stores;

namespace Undertow.Boss
{
    // Drawn and hit-tested exclusively by the maximized tactical map.
    internal sealed class K99BConsole
    {
        static string T(string chinese,string english) {return HelmSettings.Chinese()?chinese:english;}
        readonly K99BBossController b;
        internal uint RemoteLock;
        internal int RemoteAir;
        internal static string SteerNotice {get{return T("已检测到手动转向，取消主炮自动瞄准发射","Manual steering detected — railgun auto-aim fire cancelled");}}
        internal enum Action : byte {Deploy=1,Nuclear,Flak,Track,Point,Fire,Authorize,Clear,Auto,Hold,Manual,EO,AP,Pulse,Steer}
        readonly MapAimGesture left=new MapAimGesture(),right=new MapAimGesture();
        bool coordinate;
        string notice;
        float until;
        bool stores;
        internal void ForgetLock() {RemoteLock=0;refresh=0;status=T("主炮  ·  待命","Main Gun  ·  Standby");}
        internal void UseStores() {coordinate=false;stores=true;}
        internal bool Picking {get{return b.Active && (coordinate || !stores && b.Drones.Mode==K99BDroneCatapult.Command.Designate);}}
        internal K99BConsole(K99BBossController boss) {b=boss;}
        internal void Notify(string message)
        {
            notice=message;until=Time.unscaledTime+3;
            var h=HelmStation.Instance;
            if(h && h.Boat==b.Boat) h.ReportStoreNotice(message,message,3);
        }
        internal static bool IsContact(Unit u) {return u is Aircraft || u is Ship || u is Building;}
        internal static bool ValidPoint(float x,float z,float dx,float dz)
        {
            return !float.IsNaN(x) && !float.IsNaN(z) && K99BRailgun.ValidRange((float)Math.Sqrt(dx*dx+dz*dz));
        }
        internal void Execute(Action order,bool host,Unit target,GlobalPosition point)
        {
            if(!b.Boat.Ship.IsServer || b.Dead || !b.IsPlayerControlled) return;
            var r=b.Rail;
            var d=b.Drones;
            switch(order)
            {
                case Action.Deploy:
                    if(!b.Fortress && !b.CanDeploy) {Notify(T("需先浮航展开堡垒","Surface to deploy the fortress"));return;}
                    b.Fortress=!b.Fortress;
                    if(!b.Fortress) r.Select(null);
                    break;
                case Action.Pulse:b.Screen.Trigger(true);break;
                case Action.AP: case Action.Nuclear: case Action.Flak:
                    if(r.Frame==0) {r.Select(null);r.Ammo=order==Action.Flak?Round.FLAK:order==Action.AP?Round.AP:Round.NUC;}
                    break;
                case Action.Clear:r.ClearTarget();break;
                case Action.Steer:r.ManualSteer();break;
                case Action.Track:
                    if(!IsContact(target) || !b.AI.Known(target) || !SubmarineMapFog.AllowsLiveFactionIntel(b.Boat) ||
                       !K99BRailgun.ValidRange(Vector3.Distance(target.transform.position,b.Model.position))) return;
                    r.Select(target);break;
                case Action.Point:
                    var own=b.Model.position.ToGlobalPosition();
                    if(!ValidPoint(point.x,point.z,point.x-own.x,point.z-own.z)) {Notify(T("定距点须在 200 km 内","Select a point within 200 km"));return;}
                    point.y=Datum.SeaLevel.y;
                    r.SetPoint(point);break;
                case Action.Auto: case Action.Hold: case Action.Manual:
                    d.Mode=order==Action.Auto?K99BDroneCatapult.Command.Auto:order==Action.Hold?
                        K99BDroneCatapult.Command.Hold:K99BDroneCatapult.Command.Designate;
                    d.Designation=null;break;
                case Action.EO:
                    Notify(K99BDroneCatapult.Explain(d.Designate(target),d.Mode));break;
                case Action.Authorize:
                    if(host && b.Escalated) {b.NuclearPermission=!b.NuclearPermission;if(r.Ammo==Round.NUC) {r.FireRequested=false;r.CancelCharge();}}
                    else Notify(T("需主机核授权且战局已达战术核阈值","Host authorization and tactical nuclear escalation required"));
                    break;
                case Action.Fire:
                    if(!r.Submit()) Notify(Reason());
                    break;
            }
        }
        internal void Send(Action action,Unit target=null,GlobalPosition point=default(GlobalPosition))
        {
            refresh=0;
            if(action==Action.Clear) {status=T("主炮  ·  待命","Main Gun  ·  Standby");ReleasePointer();if(!b.Boat.Ship.IsServer) b.Rail.ClearTarget();}
            if(action==Action.Clear || action==Action.Manual || action==Action.Steer) coordinate=false;
            if(action==Action.AP || action==Action.Nuclear || action==Action.Flak) {coordinate=true;stores=false;}
            if(action==Action.Manual || action==Action.Auto || action==Action.Hold) stores=false;
            if(b.Boat.Ship.IsServer) Execute(action,true,target,point);
            else
            {
                if(action==Action.Steer) b.Rail.CancelCharge();
                HelmStation.Instance.Network.SendBoss(action,target,point);
            }
        }
        internal static Action Pick(bool eo,bool aircraft,bool observed)
        {
            return eo?(aircraft && observed?Action.EO:0):observed?Action.Track:Action.Point;
        }
        internal void ReleasePointer() {left.Cancel();right.Cancel();}
        internal void Poll(DynamicMap map,bool wire)
        {
            if(!b.Active || !map || wire || Input.GetKeyDown(KeyCode.C)) {ReleasePointer();return;}
            bool edge=Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0) ||
                Input.GetMouseButtonDown(1) || Input.GetMouseButtonUp(1);
            bool on=!edge || map.IsCursorInMapRectangle() && !MapStorePoint.OverControl(map) && !OverBar();
            bool click=left.Step(Input.GetMouseButtonDown(0),Input.GetMouseButtonUp(0),true,Input.mousePosition,
                Time.unscaledTime,on,true)==MapAimOutcome.Lock;
            bool secondary=right.Step(Input.GetMouseButtonDown(1),Input.GetMouseButtonUp(1),true,Input.mousePosition,
                Time.unscaledTime,on,Picking)==MapAimOutcome.Lock;
            if(!click && !secondary) return;
            bool eo=b.Drones.Mode==K99BDroneCatapult.Command.Designate && !coordinate;
            if(stores && eo) return;
            bool intel=SubmarineMapFog.AllowsLiveFactionIntel(b.Boat);
            GlobalPosition at=default(GlobalPosition);
            Unit picked=null;
            if((click || secondary) && map.TryGetCursorCoordinates(out at))
            {
                float scale=map.mapImage && map.mapDimension>0?900*map.mapImage.transform.lossyScale.x/map.mapDimension:0;
                float radius=scale>0?13/scale:0;
                if(intel && b.Boat.Ship.NetworkHQ)
                    foreach(var track in b.Boat.Ship.NetworkHQ.trackingDatabase.Values)
                    {
                        Unit u;
                        if(track==null || !track.Observed() || !track.TryGetUnit(out u) || !IsContact(u) || !b.AI.Known(u)) continue;
                        var pos=u.GlobalPosition();
                        float dist=new Vector2(at.x-pos.x,at.z-pos.z).magnitude;
                        if(dist<=radius) {picked=u;radius=dist;}
                    }
            }
            else return;
            if(eo && !click && !secondary) return;
            var action=Pick(eo,picked is Aircraft,picked);
            if(action==Action.Point && (!coordinate || stores)) return;
            if(action==Action.Point && !ValidPoint(at.x,at.z,at.x-b.Boat.Ship.GlobalPosition().x,at.z-b.Boat.Ship.GlobalPosition().z))
            {Notify(T("定距点须在 200 km 内","Select a point within 200 km"));return;}
            if(action==0) {Notify(T("请选择 50 km 内已发现的敌机","Select a detected enemy aircraft within 50 km"));return;}
            if(picked && Vector3.Distance(picked.transform.position,b.Model.position)>(eo?50000:K99BRailgun.Range))
            {Notify(T("目标超出范围","Target out of range"));return;}
            Send(action,picked,at);
        }
        string Reason()
        {
            var r=b.Rail;
            if(r.Phase==K99BRailgun.Motion.Recoil) return T("后坐复进中","Recoiling");
            if(r.Phase==K99BRailgun.Motion.Depressing) return T("液压回落至 −2°","Depressing to -2°");
            if(r.Frame>0) return T("冷却装填中","Cooling / Reloading");
            if(!r.Healthy) return T("主炮或火控受损","Railgun or FCR damaged");
            if(!r.HasRound) return T("所选弹种已耗尽","Selected ammo depleted");
            if(!(r.FireRequested?b.CanStayUp:b.CanDeploy)) return T("需先浮航展开堡垒","Surface to deploy the fortress");
            if(r.Ammo==Round.NUC && !b.Escalated) return T("等待战术核阈值","Awaiting tactical nuclear escalation");
            if(r.Ammo==Round.NUC && !b.NuclearPermission) return T("等待核授权","Awaiting nuclear authorization");
            if(r.Charging) return T("电磁充能中 ","Charging ")+(8-r.Charge).ToString("0.0")+T("s / 8.0s — 转向可取消","s / 8.0s — steer to abort");
            if(!r.Designated) return T("待命，选择弹种后右键定距或锁定 200 km 内目标","Standby — pick round, then right-click sea or target within 200 km");
            if(!r.FireRequested) return T("已指定，提交开火后自动对准","Designated — press Fire to auto-align");
            if(!b.Active || b.Assembly<270) return T("等待堡垒展开","Awaiting fortress deployment");
            if(Math.Abs(r.BearingError)>1.5f) return T("火控自动转向对准中（差 ","FCS aligning hull (")+Math.Abs(r.BearingError).ToString("0.0")+T("°）","° off)");
            if(!r.Aligned) return T("火控雷达跟踪中","FCR tracking target");
            return r.Desired>45 || r.Desired< -2?T("超出仰角范围","Outside elevation limits"):T("仰角瞄准中","Elevating barrel");
        }
        internal static Rect Bar(float width,float height)
        {
            float w=Math.Min(920,width-20);
            return new Rect((width-w)/2,height-208,w,142);
        }
        internal static K99BConsole Current
        {
            get
            {
                var h=HelmStation.Instance;
                return h && h.MapAim && h.Boat.Fortress && !h.Boat.Fortress.Dead?h.Boat.Fortress.Console:null;
            }
        }
        internal static bool OverBar()
        {
            return Current!=null && Bar(Screen.width,Screen.height).Contains(new Vector2(Input.mousePosition.x,Screen.height-Input.mousePosition.y));
        }
        void Button(Rect box,string text,Action action,GUIStyle style,bool chosen=false)
        {
            var color=GUI.backgroundColor;
            if(chosen) GUI.backgroundColor=new Color(.22f,.85f,.88f);
            if(MapInput.Button(box,text,style)) Send(action);
            GUI.backgroundColor=color;
        }
        float refresh;
        string heading,status,stock,pulse,nuclear,flak,ap;
        internal void RefreshText()
        {
            if(Time.unscaledTime<refresh) return;
            refresh=Time.unscaledTime+.1f;
            var r=b.Rail;var d=b.Drones;
            float progress=Mathf.Min((b.Deploy-1)/159,(b.Assembly-1)/269);
            string state=b.Active && b.Assembly>=270?T("堡垒就绪","Fortress Ready"):b.Fortress && !b.Diving?T("展开中 ","Deploying ")+progress.ToString("P0"):
                b.Deploy<=1 && b.Assembly<=1?T("已收纳","Stowed"):T("收纳中","Stowing");
            heading="K-99B   "+state+"   |   VLS "+(352-b.Vls.Spent.Count)+T("   |   战术核阈值 "," | Tac Nuke ")+(b.Escalated?T("已达","READY"):T("未达","LOCKED"))+T("   |   围壳 AESA "," | Sail AESA ")+
                Mathf.Clamp01(b.Damage.Parts["sail_aesa"].hitPoints/1800).ToString("P0")+T("   |   舰体 "," | Hull ")+b.Damage.Health.ToString("P0")+
                T("   |   舵面 "," | Planes ")+(b.Planes.Stowed?T("全收","Stowed"):b.Planes.Bow==1 && b.Planes.Stern==1?T("展开","Extended"):T("动作中","Moving"));
            status=(!r.Charging && Time.unscaledTime<until?notice:
                (r.FixedPoint?T("定距点","Fixed point"):r.Target?r.Target.unitName:RemoteLock!=0?T("敌方航迹","Enemy track"):T("主炮","Main Gun"))+"  ·  "+Reason());
            bool zh=HelmSettings.Chinese();
            string integrity=b.Damage.RailgunDestroyed?(zh?"电磁炮 已摧毁":"Railgun DESTROYED"):
                (zh?"电磁炮 ":"Railgun ")+b.Damage.RailgunIntegrity01.ToString("P0")+
                (b.Damage.StowedRepairing?(zh?" · 堡垒自修中":" · Stowed Repair"):"");
            status=integrity+(b.Damage.RailgunDestroyed?"":"   |   "+status);
            string progressText=b.Damage.Progress(zh);
            if(progressText.Length>0) status=progressText;
            stock=T("左 ","Port ")+d.Bays[0].Stock+T("  右 ","  Stbd ")+d.Bays[1].Stock+T("  在空 ","  Airborne ")+(b.Boat.Ship.IsServer?d.Air.Count:RemoteAir)+"/"+d.Limit;
            pulse=b.Screen.Charging?T("拒止充能 ","Denial Charge ")+Mathf.Max(.1f,K99BScreen.ChargeDuration-b.Screen.Charge).ToString("F1")+"s":
                b.Screen.Active?T("声学拒止场","Acoustic Denial Field"):b.Screen.Wait>0?T("脉冲冷却 ","Pulse Cooldown ")+Mathf.CeilToInt(b.Screen.Wait)+"s":T("超强声波脉冲","Acoustic Denial Pulse");
            nuclear=T("50kt 核穿甲 (","50kt Nuke AP (")+r.Nuclear+")";
            flak=T("空爆破片 (","Flak Airburst (")+r.FlakRounds+")";
            ap=T("常规穿甲 AP (","AP Round (")+r.AP+")";
        }
        internal void Draw(Texture plate,Texture edge,GUIStyle text,GUIStyle button)
        {
            var r=b.Rail;var d=b.Drones;
            var bar=Bar(Screen.width,Screen.height);
            GUI.DrawTexture(bar,plate);
            GUI.DrawTexture(new Rect(bar.x,bar.y,bar.width,2),edge);
            float x=bar.x+9,y=bar.y+5,w=bar.width-18,q=w/6;
            GUI.Label(new Rect(x,y,w,24),heading,text);
            y+=25;
            Button(new Rect(x,y,q-4,25),b.Fortress?T("潜航收纳","Submerge Stow"):T("堡垒展开","Fortress Deploy"),Action.Deploy,button);
            Button(new Rect(x+q,y,q-4,25),nuclear,Action.Nuclear,button,r.Ammo==Round.NUC);
            Button(new Rect(x+2*q,y,q-4,25),flak,Action.Flak,button,r.Flak);
            Button(new Rect(x+3*q,y,q-4,25),ap,Action.AP,button,r.Ammo==Round.AP);
            Button(new Rect(x+4*q,y,q-4,25),b.NuclearPermission?T("撤销核授权","Revoke Auth"):T("核授权","Nuclear Auth"),Action.Authorize,button,b.NuclearPermission);
            Button(new Rect(x+5*q,y,q,25),r.FireRequested?T("取消发射","Cancel Fire"):T("提交开火","Submit Fire"),r.FireRequested?Action.Clear:Action.Fire,button,r.FireRequested);
            y+=27;
            GUI.Label(new Rect(x,y,w-99,24),status,text);
            Button(new Rect(x+w-96,y,96,23),T("清除指定","Clear Target"),Action.Clear,button);
            y+=27;
            q=w/5;
            // Give the English stock counter room for both bays and the airborne limit.
            float title=HelmSettings.Chinese()?q:q-32;
            float hold=HelmSettings.Chinese()?q:q-30;
            GUI.Label(new Rect(x,y,title,25),T("防掠海无人机","Sea-Skim Drones"),text);
            Button(new Rect(x+title,y,q-4,25),T("自动拦截 (AUTO)","Auto Intercept (AUTO)"),Action.Auto,button,d.Mode==K99BDroneCatapult.Command.Auto);
            Button(new Rect(x+title+q,y,hold-4,25),T("待命 (HOLD)","Hold (HOLD)"),Action.Hold,button,d.Mode==K99BDroneCatapult.Command.Hold);
            Button(new Rect(x+title+q+hold,y,q-4,25),T("手动光电锁定","Manual EO Lock"),Action.Manual,button,d.Mode==K99BDroneCatapult.Command.Designate && !coordinate);
            GUI.Label(new Rect(x+title+2*q+hold,y,w-title-2*q-hold,25),stock,text);
            GUI.Label(new Rect(x,y+26,w-q,25),K99BDroneCatapult.Explain(d.State,d.Mode),text);
            var pulseBox=new Rect(x+w-q,y+26,q,23);
            if(b.Screen.Charging)
            {
                var old=GUI.backgroundColor;
                GUI.backgroundColor=new Color(1f,.65f,.12f);
                GUI.Label(pulseBox,pulse,button);
                GUI.backgroundColor=old;
            }
            else Button(pulseBox,pulse,Action.Pulse,button,b.Screen.Active);
        }
    }
}
