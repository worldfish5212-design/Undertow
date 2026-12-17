using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    internal sealed partial class InventoryPanel
    {
        internal bool PayloadPage { get; private set; }
        internal int PayloadSlot { get; private set; }
        internal int PayloadDraws { get; private set; }

        internal void TogglePayload(HelmStation station)
        {
            PayloadPage = !PayloadPage;
            ShowingIllustration = false;
            station.ClearStoreNotice();
        }

        internal void MoveSelection(int step, HelmStation station)
        {
            if (!PayloadPage) { Move(step); return; }
            StrategicPayloadBay bay = station.VisiblePayloadBay;
            if (bay != null && bay.Count > 0) PayloadSlot = (PayloadSlot + step + bay.Count) % bay.Count;
            station.ClearStoreNotice();
        }

        private bool PressRect(float x, float y, float w, float h)
        {
            Event e = Event.current;
            if (e.type != EventType.MouseDown || e.button != 0 || !R(x,y,w,h).Contains(e.mousePosition)) return false;
            e.Use();
            return true;
        }

        private void DrawPageSwitch(HelmStation station)
        {
            Paint(0,468,512,30,new Color32(2,15,19,255));
            Box(14,471,484,22,Edge);
            string page = PayloadPage ? T("返回常规库存","Conventional inventory") : T("查看专用槽位","Dedicated payload slots");
            Text(14,471,484,22,HelmSettings.KeyOf(HelmAction.PayloadPage) + "   " + page,12,Cyan,TextAnchor.MiddleCenter);
            if (PressRect(14,471,484,22)) TogglePayload(station);
        }

        private string SlotState(StrategicPayloadBay bay, int index, bool warden)
        {
            if (!bay.Configured(index)) return warden ? T("常规配置","Conventional") : T("未启用","Disabled");
            if (!bay.Loaded(index))
            {
                float reload = bay.SlotReloadRemaining(index);
                if (reload > 0f) return T("装填 ","Reload ") + Mathf.CeilToInt(reload) + "s";
                return T("空槽","Empty");
            }
            return bay.Unlocked ? T("可用","Available") : T("暂存","Held");
        }

        private void DrawPayload(HelmStation station)
        {
            if (Event.current.type == EventType.Repaint) PayloadDraws++;
            bool warden = station.Boat.Spec.Key == "UT_Warden";
            StrategicPayloadBay bay = station.VisiblePayloadBay;
            int count = bay == null ? 0 : bay.Count;
            string model = bay == null ? (warden ? "SLB-36" : "Poseidon") : bay.Model;
            if (string.IsNullOrEmpty(model)) model = "—";
            if (PayloadSlot >= count) PayloadSlot = 0;

            Text(14,43,320,25,model,18,Ink);
            Text(14,70,320,23,T("专用槽位","Dedicated slots"),12,Dim);
            for (int i=0; i<count; i++)
            {
                bool inline=warden && count==4;
                float x=14+(inline ? i*81 : 0), y=95+(inline ? 0 : 43*i);
                float width=inline ? 77 : 320, height=inline ? 65 : 36;
                bool chosen = PayloadSlot == i;
                if (chosen) Paint(x,y,width,height,Line);
                Box(x,y,width,height,chosen ? Cyan : Edge);
                Text(x+6,y,inline ? 67 : 97,33,T("槽位 ","Slot ") + (i+1),inline ? 12 : 15,chosen ? Cyan : Ink);
                Text(x+(inline?3:110),y+(inline?30:0),inline?71:193,33,SlotState(bay,i,warden),inline?10:14,Ink,inline?TextAnchor.MiddleCenter:TextAnchor.MiddleRight);
                if (PressRect(x,y,width,height)) { PayloadSlot = i; station.ClearStoreNotice(); }
            }
            if (count == 0)
                Text(14,104,320,48,bay == null ? T("本席位没有槽位数据","Slot data unavailable at this helm") : T("没有专用槽","No dedicated slots"),13,Dim);

            bool selectedSlot = count > 0;
            Text(354,42,136,20,T("选中槽位","SELECTED SLOT"),11,Dim);
            Text(354,64,136,20,selectedSlot ? T("槽位 ","Slot ") + (PayloadSlot+1) : "—",15,Ink);
            StoreIllustration art = Illustration(model);
            ShowingIllustration = art != null;
            if (art != null)
            {
                float w = Mathf.Min(134,41*art.Aspect), h = w/art.Aspect;
                GUI.DrawTextureWithTexCoords(R(355+(134-w)/2f,88+(41-h)/2f,w,h),art.Texture,art.UV,true);
            }
            else Text(354,92,136,32,model,13,Dim,TextAnchor.MiddleCenter);
            Field(0,T("型号","MODEL"),model);
            Field(1,T("状态","STATE"),selectedSlot ? SlotState(bay,PayloadSlot,warden) : "—");
            Field(2,T("槽位","SLOTS"),bay == null ? "—" : count.ToString());
            Field(3,T("备用","RESERVE"),bay == null ? "—" : bay.Reserve.ToString());
            Field(4,T("任务许可","CLEARANCE"),bay == null ? "—" : bay.Unlocked ? T("可用","Ready") : T("锁定","Locked"));
            Paint(0,416,512,52,new Color32(2,15,19,255));
            Box(3,416,506,50,Line);
            bool available = selectedSlot && bay.Configured(PayloadSlot) && bay.Unlocked && bay.Loaded(PayloadSlot);
            Color live = Bands[0];
            string launch = HelmSettings.KeyOf(HelmAction.LaunchStore) + T(" 发射"," Launch");
            Box(14,419,482,21,available ? live : Line);
            Text(16,419,478,21,launch,12,available ? live : Dim,TextAnchor.MiddleCenter);
            if (PressRect(14,419,482,21) && available) station.LaunchPayload();
            string status = station.ShowingStoreReply ? station.StoreStatus : bay == null ? T("需主机艇长席位","Host helm required") : (zh ? bay.StatusZh : bay.StatusEn);
            if (string.IsNullOrEmpty(status) && selectedSlot)
            {
                if (!bay.Configured(PayloadSlot)) status = warden ? T("此槽位保留常规配置","This slot has the conventional fit") : T("本艇未启用专用载荷","Optional payloads are disabled for this boat");
                else if (!bay.Unlocked) status = T("战略核门槛未达成","Strategic escalation required");
                else status = SlotState(bay,PayloadSlot,warden);
            }
            Text(14,442,482,20,status ?? "",12,Ink);
        }

    }
}
