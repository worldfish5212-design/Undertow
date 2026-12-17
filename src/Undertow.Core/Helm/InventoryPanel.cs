using System;
using System.Collections.Generic;
using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    // Coordinates are the approved 512 x 416 artwork's design grid. Gameplay owns every label and state.
    internal sealed partial class InventoryPanel
    {
        private const int Rows = 8;
        private static readonly Color Ink = new Color32(217, 242, 247, 255), Dim = new Color32(95, 157, 167, 255);
        private static readonly Color Edge = new Color32(31, 127, 147, 255), Line = new Color32(13, 52, 64, 255);
        private static readonly Color Cyan = new Color32(57, 198, 222, 255), Green = new Color32(87, 217, 138, 255);
        private static readonly Color[] Bands = { new Color32(240,166,58,255), Cyan, new Color32(177,140,240,255),
            new Color32(74,134,224,255), Green, Green, new Color32(230,208,74,255), Edge };
        private static readonly string[] ClassEn = { "Heavy", "Light", "Rocket", "Missile", "Decoy", "Anti-torpedo", "Depth charge", "Unclassified" };
        private static readonly string[] ClassZh = { "重型", "轻型", "助飞", "导弹", "诱饵", "反鱼雷", "深弹", "无类别" };
        private static readonly string[] ShortEn = { "HV", "LT", "RB", "MS", "DY", "AT" };
        private static readonly string[] TabsEn = { "ALL", "MAGAZINE", "VLS", "EQUIPMENT", "CLOSE" };
        private static readonly string[] TabsZh = { "全部", "鱼雷舱", "垂发舱", "器材", "关闭" };
        private BoatStores manifest;
        private int tab, selected;
        // A map weapon outside the rows (the boat's strategic payload), picked by NextMapWeapon; null otherwise.
        private string specialSelection;
        private Texture2D panel, atlas, runIcons, reloadRing;
        internal int ReloadRingDraws { get; private set; }
        private sealed class StoreIllustration
        {
            internal Texture2D Texture;
            internal Rect UV;
            internal float Aspect;
        }
        private readonly Dictionary<string, StoreIllustration> illustrations = new Dictionary<string, StoreIllustration>(StringComparer.Ordinal);
        internal bool ShowingIllustration { get; private set; }
        private GUIStyle label;
        private Font englishFont, chineseFont;
        private bool initialized, zh;
        private float scale;
        private readonly System.Collections.Generic.List<StoreStack> rows = new System.Collections.Generic.List<StoreStack>();

        internal StoreStack SelectedLine { get { return selected < rows.Count ? rows[selected] : null; } }
        internal string SelectedModel
        {
            get
            {
                if (specialSelection != null) return specialSelection;
                StoreStack line = SelectedLine;
                return line == null ? null : line.Model;
            }
        }

        internal void Open(BoatStores stores)
        {
            specialSelection = null;
            if (manifest == stores) return;
            manifest = stores;
            Filter(0);
        }

        internal void NextMapWeapon(BoatStores stores)
        {
            NextMapWeapon(stores, null);
        }

        /// <summary>
        /// The next map-capable weapon after the current one: every row with a track card, then the boat's strategic
        /// payload while one of its slots is loaded and unlocked.
        /// </summary>
        internal void NextMapWeapon(BoatStores stores, StrategicPayloadBay payloadBay)
        {
            string previous = SelectedModel;
            Open(stores);
            Filter(0);
            PayloadPage = false;
            List<string> candidates = new List<string>();
            List<int> rowOf = new List<int>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (TrackStoreCard.For(rows[i].Model) == null) continue;
                candidates.Add(rows[i].Model);
                rowOf.Add(i);
            }
            if (payloadBay != null && payloadBay.Enabled && payloadBay.Unlocked && payloadBay.HasLoadedSlot &&
                TrackStoreCard.For(payloadBay.Model) != null)
            {
                candidates.Add(payloadBay.Model);
                rowOf.Add(-1);
            }
            if (candidates.Count == 0) return;
            int start = previous == null ? -1 : candidates.IndexOf(previous);
            int next = (start + 1) % candidates.Count;
            if (rowOf[next] >= 0)
            {
                selected = rowOf[next];
                specialSelection = null;
            }
            else specialSelection = candidates[next];
        }

        internal void Reset()
        {
            manifest = null; rows.Clear(); selected = 0; specialSelection = null; ShowingIllustration = false;
            PayloadPage = false; PayloadSlot = 0;
        }

        internal void Release()
        {
            if (panel != null) UnityEngine.Object.Destroy(panel);
            if (atlas != null) UnityEngine.Object.Destroy(atlas);
            if (runIcons != null) UnityEngine.Object.Destroy(runIcons);
            if (reloadRing != null) UnityEngine.Object.Destroy(reloadRing);
            if (englishFont != null) UnityEngine.Object.Destroy(englishFont);
            if (chineseFont != null) UnityEngine.Object.Destroy(chineseFont);
            foreach (StoreIllustration image in illustrations.Values)
                if (image != null) UnityEngine.Object.Destroy(image.Texture);
            illustrations.Clear();
        }

        private void Filter(int index)
        {
            tab = index;
            selected = 0;
            specialSelection = null;
            rows.Clear();
            foreach (StoreStack line in manifest.Lines)
                if (index == 0 || (int)line.Bay == index - 1) rows.Add(line);
        }

        internal void Move(int direction)
        {
            // The blank rows are also inspectable, without creating any inventory entries.
            int count = Math.Max(Rows, rows.Count);
            specialSelection = null;
            selected = (selected + direction + count) % count;
        }

        private static Texture2D Texture(string resource, bool optional = false)
        {
            return Display.EmbeddedArtwork.Load(resource, optional);
        }

        private Rect R(float x, float y, float w, float h) { return new Rect(x * scale, y * scale, w * scale, h * scale); }

        private void Paint(float x, float y, float w, float h, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(R(x,y,w,h), Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private void Box(float x, float y, float w, float h, Color color)
        {
            Paint(x,y,w,1,color); Paint(x,y+h-1,w,1,color);
            Paint(x,y,1,h,color); Paint(x+w-1,y,1,h,color);
        }

        private void Text(float x, float y, float w, float h, string value, int size, Color color, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            label.fontSize = Math.Max(9, Mathf.RoundToInt(size * scale));
            label.alignment = anchor;
            label.normal.textColor = color;
            GUI.Label(R(x,y,w,h), value, label);
        }

        private void Icon(int id, float x, float y, float size)
        {
            GUI.DrawTextureWithTexCoords(R(x,y,size,size), atlas, new Rect(id / 8f, 0f, 1f / 8f, 1f), true);
        }

        private static StoreIllustration LoadIllustration(string model)
        {
            Texture2D texture = Texture("ut_store_" + model.ToLowerInvariant() + ".png", true);
            if (texture == null) return null;
            int w = texture.width, h = texture.height;
            int left = w, bottom = h, right = -1, top = -1;
            Color32[] pixels = texture.GetPixels32();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (pixels[y * w + x].a < 8) continue;
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    bottom = Math.Min(bottom, y); top = Math.Max(top, y);
                }
            if (right < left)
            {
                UnityEngine.Object.Destroy(texture);
                return null;
            }
            texture.Apply(false, true);
            left = Math.Max(0, left - 2); bottom = Math.Max(0, bottom - 2);
            int width = Math.Min(w, right + 3) - left;
            int height = Math.Min(h, top + 3) - bottom;
            return new StoreIllustration { Texture = texture, Aspect = (float)width / height,
                UV = new Rect((float)left / w, (float)bottom / h, (float)width / w, (float)height / h) };
        }

        private StoreIllustration Illustration(StoreStack item)
        {
            return item == null ? null : Illustration(item.Model);
        }

        private StoreIllustration Illustration(string model)
        {
            if (string.IsNullOrEmpty(model)) return null;
            StoreIllustration image;
            if (!illustrations.TryGetValue(model, out image))
            {
                try { image = LoadIllustration(model); }
                catch (Exception ex)
                {
                    UndertowPlugin.Log.LogWarning("Undertow: cannot show illustration for " + model + ": " + ex.Message);
                    image = null;
                }
                illustrations.Add(model, image);
            }
            return image;
        }

        internal bool DrawStoreSideView(Rect area, string model)
        {
            StoreIllustration image = Illustration(model);
            if (image == null) return false;
            float w = Mathf.Min(area.width,area.height*image.Aspect), h = w/image.Aspect;
            Rect fitted = new Rect(area.center.x-w*0.5f,area.center.y-h*0.5f,w,h);
            GUI.DrawTextureWithTexCoords(fitted,image.Texture,image.UV,true);
            return true;
        }

        private static int Category(StoreStack line)
        {
            if (line == null) return 7;
            switch (line.Model)
            {
                case "HT-533": case "WH-650": case "ST-533": case "ST-533G": return 0;
                case "LT-324": case "LT-324G": return 1;
                case "RDT-22": case "AShM-300T": return 2;
                case "AGM-99": case "AShM-300": return 3;
                case "SD-5": case "NM-2": return 4;
                case "ATT-16": return 5;
                case "DCB-200": return 6;
                default: return 7; // IRM-S2U and unlisted items use the approved unclassified mark.
            }
        }

        private string T(string chinese, string english) { return zh ? chinese : english; }

        internal bool Draw(BoatStores stores, SubmarineSpec spec, bool chinese, float hudScale, HelmStation station)
        {
            if (manifest != stores) Open(stores);
            if (!initialized)
            {
                if (panel == null) panel = Texture("ut_inventory_panel.png");
                if (atlas == null) atlas = Texture("ut_inventory_icons.png");
                runIcons = Texture("ut_torpedo_status.png", true);
                reloadRing = Texture("ut_reload_ring.png", true);
                englishFont = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "DejaVu Sans Mono", "Arial" }, 18);
                chineseFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Noto Sans CJK SC", "Arial Unicode MS" }, 18);
                label = new GUIStyle(GUI.skin.label) { padding = new RectOffset(), margin = new RectOffset(), clipping = TextClipping.Clip, wordWrap = false, richText = false };
                initialized = true;
            }
            zh = chinese;
            label.font = (zh ? chineseFont : englishFont) ?? GUI.skin.label.font;
            float fullHeight = station.HasPayloadPage ? 498f : 468f;
            float fit = Mathf.Min((Screen.width - 16f) / 512f, (Screen.height - 16f) / fullHeight);
            scale = Mathf.Max(0.1f, Mathf.Min(fit, Screen.height / 610f * Mathf.Clamp(hudScale, 0.6f, 2f)));
            float width = 512f * scale, height = fullHeight * scale;
            GUI.BeginGroup(new Rect((Screen.width-width)*0.5f, (Screen.height-height)*0.5f, width, height));
            try
            {
                GUI.DrawTexture(R(0,0,512,416), panel);
                Text(14,5,175,26,PayloadPage ? T("专用槽位","PAYLOAD BAY") : T("挂载库存","INVENTORY"),14,Green);
                Text(185,5,313,26,spec.DisplayName + (PayloadPage ? "" : "  ·  " + rows.Count + T(" 类"," TYPES")),12,Dim,TextAnchor.MiddleRight);
                if (station.HasPayloadPage) DrawPageSwitch(station);
                if (PayloadPage) DrawPayload(station);
                else
                {
                    DrawRows();
                    DrawTubes(spec,station);
                    DrawDetail(station);
                    DrawAction(station);
                }
                for (int i=0; i<5; i++)
                {
                    float x=14f + 97.6f*i;
                    if (!PayloadPage && i==tab) { Paint(x+1,387,90,18,Line); Box(x,386,92,20,Cyan); }
                    Text(x,386,92,20,(zh ? TabsZh : TabsEn)[i],12,!PayloadPage && i==tab ? Cyan : Dim,TextAnchor.MiddleCenter);
                    if (!GUI.Button(R(x,384,92,24), GUIContent.none, GUIStyle.none)) continue;
                    if (i==4) return true;
                    if (PayloadPage) TogglePayload(station);
                    Filter(i);
                }
                return false;
            }
            finally { GUI.EndGroup(); }
        }

        private void DrawAction(HelmStation station)
        {
            Paint(0,416,512,52,new Color32(2,15,19,255));
            Box(3,416,506,50,Line);
            if(TorpedoRun.Conventional(SelectedModel)) { DrawConventionalAction(station); return; }
            bool remote = station.Network.Remote;
            string track = remote ? null : station.SelectedTrackLabel;
            string model = SelectedModel;
            bool tracked=TorpedoRun.UsesTrack(model,station.SelectedTrackId);
            bool drill=StoreDrill.Supports(model) && !tracked;
            bool point=model=="IRM-S2U" && !remote && station.Boat;
            bool pinned=point && MapStorePoint.Active(station.Boat.Ship,model);
            string guard=StoreDrill.GuardLabel(model,zh);
            bool shared=TorpedoRun.RequiresSharedTube(model) || StoreDrill.SharesTubes(model);
            bool heavy=TorpedoRun.RequiresHeavyTube(model);
            bool ready=heavy ? station.VisibleHeavyTubes!=null && station.VisibleHeavyTubes.CanUse(SelectedLine) :
                !shared || (station.VisibleTubes!=null && station.VisibleTubes.CanUse(SelectedLine));
            bool available=!remote && drill && SelectedLine.Count>0 && ready &&
                (!pinned || MapStorePoint.Validate(station.Boat.Ship,model)==DrillResult.Shown);
            bool clearable=tracked && track!=null && !remote;
            Text(14,418,clearable?226:312,23,remote ? T("远程艇长台","REMOTE HELM") : guard!=null ? guard+T(" · 30 游戏秒"," · 30 game seconds") :
                point ? MapStorePoint.Status(station.Boat.Ship,zh) : drill ? T("练习标记 · 每次消耗一件","Practice marker · uses one item") :
                HelmSettings.KeyOf(HelmAction.NextTrack) + T(" 选择航迹  ·  "," Select track  ·  ") + (track ?? T("未选定","None selected")),12,track == null ? Dim : Ink);
            if(clearable)
            {
                Box(241,419,87,21,Line);
                Text(242,419,85,21,T("取消航迹","Clear track"),11,Cyan,TextAnchor.MiddleCenter);
                if(GUI.Button(R(241,419,87,21),GUIContent.none,GUIStyle.none)) station.ClearStoreTrack();
            }
            Box(338,419,158,21,available ? Cyan : Line);
            Text(341,419,152,21,HelmSettings.KeyOf(HelmAction.LaunchStore) + (guard!=null ? T(" 启用 −1"," Activate −1") : drill && !pinned ? T(" 标记 −1"," Mark −1") : T(" 发射"," Launch")),12,available ? Cyan : Dim,TextAnchor.MiddleCenter);
            Event input = Event.current;
            if (input.type == EventType.MouseDown && input.button == 0 && R(338,419,158,21).Contains(input.mousePosition))
            {
                input.Use();
                station.SubmitStore();
            }
            string status = drill && !station.ShowingStoreReply ? null : station.StoreStatus;
            if (drill && !remote && string.IsNullOrEmpty(status) && station.Boat && station.Boat.Ship)
                status=guard!=null ? StoreDrill.GuardStatus(station.Boat.Ship,zh) : StorePractice.Status(station.Boat.Ship,zh);
            if (string.IsNullOrEmpty(status))
            {
                if (remote) status = T("发射仅对主机艇长台开放","Launch is available at the host's helm only");
                else if (model == null) status = T("请选择库存型号","Select an inventory item");
                else if (!tracked && !drill) status = model + T(" 暂不支持发射"," is unavailable for launch");
                else if (SelectedLine.Count == 0) status = model + T(" 库存已耗尽"," is out of stock");
                else if (pinned && !available && ready) status=StoreDrill.Message(DrillResult.OutsideChart,model,zh,station.Boat.Ship);
                else if (!ready) status=T("共用管位正在装填","Shared tube is reloading");
                else if (guard!=null) status=T("只覆盖本艇，启用新状态会替换旧状态","A new state replaces this boat's current state");
                else if (drill) status=T("无目标练习 · 每枚标记计 1 分","Untargeted practice · 1 point per marker");
                else if (model=="HT-533") status = TubeAvailability(station);
                else status=model+T(" · 按当前游戏航迹结算"," · uses the selected map track");
            }
            TorpedoRun run = station.VisibleRun;
            bool hasGlyph = !drill && run != null && !station.ShowingStoreReply && (run.Intercepted || runIcons != null);
            if (hasGlyph && run.Intercepted) Icon(5,14,441,22);
            else if (hasGlyph)
            {
                int index = !run.Resolved ? 0 : run.Hit ? 1 : 2;
                GUI.DrawTextureWithTexCoords(R(14,441,22,22),runIcons,new Rect(index/3f,0,1f/3f,1f),true);
            }
            var info=TrackStoreCard.For(model);
            if(info!=null && !station.ShowingStoreReply) status=T(info.GuidanceZh,info.GuidanceEn)+" · "+status;
            Text(hasGlyph ? 42 : 14,442,hasGlyph ? 454 : 482,20,status,12,Ink);
        }

        private void DrawConventionalAction(HelmStation station)
        {
            var unit=station.Boat.Ship;
            bool remote=station.Network.Remote;
            string model=SelectedModel;
            var pin= MapStorePoint.Active(unit,model);
            string track= station.SelectedTrackLabel;
            var card=TrackStoreCard.For(model);
            double distance=0;
            bool bearingOnly=false;
            bool hasDistance=pin || (track!=null && station.TryGetStoreTrackDistance(out distance,out bearingOnly));
            if (pin) distance=pin.DistanceFrom(unit);
            string what=(pin ? T("落点","Pin") : track);
            if (what!=null)
                what += bearingOnly ? T(" · 仅方位"," · bearing only") :
                    hasDistance ? " · "+TrackStoreCard.FormatDistance(distance) : "";
            else what=HelmSettings.KeyOf(HelmAction.NextTrack)+T(" 选航迹 · 地图 Alt+F9 标点"," track · map: Alt+F9 pin");
            bool solution=pin || Tracks.TrackDesignator.CanFireTrack(station.SelectedTrack);
            bool valid=solution && hasDistance && !bearingOnly && card!=null && card.WithinDistance(distance);
            bool ready=station.RemoteChartEnabled ||
                (TorpedoRun.RequiresHeavyTube(model) ? station.VisibleHeavyTubes!=null && station.VisibleHeavyTubes.CanUse(SelectedLine) :
                !TorpedoRun.RequiresSharedTube(model) || (station.VisibleTubes!=null && station.VisibleTubes.CanUse(SelectedLine)));
            bool selected=pin || track!=null;
            Text(12,419,selected?195:245,20,remote && !station.RemoteChartEnabled?T("远程艇长台","REMOTE HELM"):what,11,selected?Cyan:Ink);
            if(selected && ActionButton(208,66,T("清除","Clear"),true))
            { if(pin) MapStorePoint.Clear(unit); else station.ClearStoreTrack(); station.ClearStoreNotice(); }
            if(!selected && !remote && model!="HT-533" && ActionButton(260,93,T("练习 −1","Practice −1"),SelectedLine.Count>0 && ready))
                station.SubmitStore(true);
            if(ActionButton(359,139,HelmSettings.KeyOf(HelmAction.LaunchStore)+T(" 发射 −1"," Launch −1"),station.ChartEnabled && valid && ready && SelectedLine.Count>0))
                station.SubmitStore();
            string feedback=station.StoreStatus;
            if(string.IsNullOrEmpty(feedback))
                feedback=remote && !station.RemoteChartEnabled ? T("发射仅对主机艇长台开放","Launch is available at the host's helm only") :
                    SelectedLine.Count<=0 ? T("库存已耗尽","Out of stock") : !ready ? T("共用管位装填中","Shared tubes reloading") :
                    selected && !valid ? bearingOnly || !hasDistance || card==null
                        ? T("距离未定。可用地图 Alt+F9 指定落点","No distance fix. Set a map pin with Alt+F9")
                        : !solution ? T("航迹解算不足","Insufficient firing solution") : TorpedoRun.RangeMessage(distance,card,zh) :
                    selected ? T("已指定位置 · 点发射提交一件","Position selected · Launch uses one item") :
                    T("发射需选目标 · 空水落点可落空","Launch needs a selection · an empty pin can miss");
            var run=station.VisibleRun;
            bool glyph=run && !station.ShowingStoreReply && (run.Intercepted || runIcons);
            if(glyph && run.Intercepted) Icon(5,14,441,22);
            else if(glyph) GUI.DrawTextureWithTexCoords(R(14,441,22,22),runIcons,new Rect((!run.Resolved ? 0 : run.Hit ? 1 : 2)/3f,0,1f/3f,1f),true);
            if (!station.ShowingStoreReply && card!=null) feedback=T(card.GuidanceZh,card.GuidanceEn)+" · "+feedback;
            Text(glyph?42:14,442,glyph?454:482,20,feedback,12,Ink);
        }

        private bool ActionButton(float x,float width,string caption,bool available)
        {
            Box(x,419,width,21,available?Cyan:Line);
            Text(x+1,419,width-2,21,caption,11,available?Cyan:Dim,TextAnchor.MiddleCenter);
            return GUI.Button(R(x,419,width,21),GUIContent.none,GUIStyle.none);
        }

        private void DrawRows()
        {
            int top = (selected / Rows) * Rows;
            for (int i=0; i<Rows; i++)
            {
                int index = top+i;
                StoreStack item = index < rows.Count ? rows[index] : null;
                int glyph = Category(item);
                float y = 40f + 32f*i;
                if (index==selected)
                {
                    Paint(14,y,322,28,Line); Box(14,y,322,28,Cyan);
                    GUI.DrawTextureWithTexCoords(R(2,y+5,12,18), atlas, new Rect(2f/8f,0,-1f/8f,1f),true);
                }
                if (glyph != 7) Paint(16,y+2,4,24,Bands[glyph]); else Box(16,y+2,4,24,Line);
                Icon(glyph,23,y+2,24);
                string name = item == null ? T("空槽","EMPTY SLOT") : item.Model;
                if (name == "ST-533G") name += " Sailfish";
                if (name == "ST-533") name += " Riptide";
                Text(52,y,126,28,name,14,item==null ? Dim : Ink);
                if (item!=null)
                {
                    Text(179,y,51,28,item.Count + "/" + item.Capacity,13,item.Count==0 ? Dim : Ink,TextAnchor.MiddleRight);
                    int pips = FilledPips(item.Count, item.Capacity);
                    for (int j=0;j<9;j++)
                    {
                        float x=238+10.5f*j;
                        if (j<pips) Paint(x,y+9,8,10,Green); else Box(x,y+9,8,10,Line);
                    }
                }
                if (GUI.Button(R(14,y,322,28), GUIContent.none, GUIStyle.none)) { selected=index; specialSelection=null; }
            }
        }

        private string TubeAvailability(HelmStation station)
        {
            TubeRack rack = station.VisibleTubes;
            if (rack == null) return T("无装填数据","Load data unavailable");
            int ready = station.ReadyTubeCount;
            if (ready > 0) return "HT-533  ·  " + ready + T(" 管就绪"," ready");
            int soonest = int.MaxValue;
            for (int i=0; i<rack.Count; i++)
                if (rack.State(i)==TubeState.Reloading)
                    soonest = Math.Min(soonest, Mathf.CeilToInt(rack.RemainingSeconds(i,station.Boat.SilentRunning)));
            return soonest == int.MaxValue ? T("HT-533  ·  无管就绪","HT-533  ·  No tube ready") :
                "HT-533  ·  " + T("等待 ","Wait ") + soonest + T(" 秒"," s");
        }

        private void DrawTubes(SubmarineSpec spec, HelmStation station)
        {
            int count = spec.TorpedoTubes + spec.HeavyTubes;
            TubeRack light = station.VisibleTubes, heavyRack = station.VisibleHeavyTubes;
            Text(14,294,322,23,T("鱼雷管  ·  ","TUBES  ·  ") + TubeAvailability(station),11,Dim);
            if (count<1) return;
            float pitch=322f/count;
            for (int i=0; i<count; i++)
            {
                float x=14f + pitch*i;
                Box(x,322,pitch-4,52,Edge);
                string id = "T" + (i+1);
                // T1..Tn are the 533 mm rack; the 650 mm tubes after them (T7, T8) are their own rack
                bool heavyTube = i >= spec.TorpedoTubes;
                TubeRack rack = heavyTube ? heavyRack : light;
                int index = heavyTube ? i - spec.TorpedoTubes : i;
                if (rack == null || index >= rack.Count)
                {
                    Text(x,326,pitch-4,18,id,12,Ink,TextAnchor.MiddleCenter);
                    Text(x,348,pitch-4,18,(i<spec.TorpedoTubes ? "533" : "650") + " —",9,Dim,TextAnchor.MiddleCenter);
                    continue;
                }
                TubeState state = rack.State(index);
                float progress = Mathf.Clamp01(rack.Progress(index));
                int frame = Mathf.RoundToInt(32f*progress);
                Color color = state == TubeState.Ready ? Green : state == TubeState.Reloading ? Bands[0] : Dim;
                float size = Mathf.Min(pitch-5,32);
                float ringX = x + (pitch-4-size)*0.5f;
                if (reloadRing != null)
                {
                    GUI.DrawTextureWithTexCoords(R(ringX,323,size,size),reloadRing,new Rect(frame/33f,0,1f/33f,1f),true);
                    if (state == TubeState.Reloading && Event.current.type == EventType.Repaint) ReloadRingDraws++;
                }
                Text(x,323,pitch-4,size,id,10,Ink,TextAnchor.MiddleCenter);
                string value = state == TubeState.Ready ? T("就绪","Ready") : state == TubeState.Empty ? T("空","Empty") :
                    Mathf.CeilToInt(rack.RemainingSeconds(index,station.Boat.SilentRunning)) + "s";
                Text(x,353,pitch-4,19,value,10,color,TextAnchor.MiddleCenter);
            }
        }

        // Preserve a visible difference between empty, partial and full at both ends of the scale.
        internal static int FilledPips(int count, int capacity)
        {
            if (count <= 0 || capacity <= 0) return 0;
            if (count >= capacity) return 9;
            return Math.Min(8, Math.Max(1, (int)Math.Round(9.0 * count / capacity)));
        }

        private void DrawDetail(HelmStation station)
        {
            StoreStack item = selected<rows.Count ? rows[selected] : null;
            int glyph=Category(item);
            Text(354,42,136,19,T("选中项","SELECTED"),12,Dim);
            string title = item == null ? T("空槽","EMPTY SLOT") : item.Model;
            bool special = title == "ST-533G" || title == "ST-533";
            if (special) title = title == "ST-533G" ? "SAILFISH" : "RIPTIDE";
            Text(354,61,136,23,title,16,Ink);
            StoreIllustration illustration = Illustration(item);
            ShowingIllustration = illustration != null;
            if (ShowingIllustration)
            {
                float maxHeight = special ? 37f : 50f;
                float w = Mathf.Min(134f, maxHeight * illustration.Aspect);
                float h = w / illustration.Aspect;
                GUI.DrawTextureWithTexCoords(R(355f+(134f-w)/2f, 83f+(maxHeight-h)/2f, w, h), illustration.Texture, illustration.UV, true);
            }
            else if (special) Icon(glyph,400,81,44);
            else Icon(glyph,392,81,60);
            if (special) Text(354,120,136,15,T("超空泡","Supercavitating"),10,Dim,TextAnchor.MiddleCenter);
            Field(0,T("类别","CLASS"),item == null ? "—" : (zh ? ClassZh : ClassEn)[glyph]);
            Field(1,T("舱位","BAY"),item==null ? "—" : (zh ? TabsZh : TabsEn)[1+(int)item.Bay]);
            Field(2,T("量/定额","QTY/MAX"),item==null ? "—" : item.Count + "/" + item.Capacity);
            string tube = "—";
            TubeRack rack = station.VisibleTubes, heavyRack = station.VisibleHeavyTubes;
            if (heavyRack!=null && item!=null && item.Count>0 && TorpedoRun.RequiresHeavyTube(item.Model))
            {
                int next=heavyRack.ReadySlot(item);
                if(next>=0) tube="T"+(station.Boat.Spec.TorpedoTubes+next+1);
            }
            else if (rack!=null && item!=null && item.Count>0)
            {
                if(TorpedoRun.RequiresSharedTube(item.Model) || StoreDrill.SharesTubes(item.Model))
                {
                    int next=rack.ReadySlot(item);
                    if(next>=0) tube="T"+(next+1);
                }
                else if(item.Bay==StoreBay.Vertical || item.Model=="WH-650")
                {
                    var fittings=station.Boat.Fittings;
                    int next=StoreDrill.NextDisplaySlot(station.Boat,item);
                    string group=item.Bay==StoreBay.Vertical?"VLS":"Tube";
                    Vector3 pivot;
                    if(fittings!=null && fittings.Pivot(group,next,out pivot)) tube=(group=="VLS"?"V":"T")+(next+1);
                }
            }
            Field(3,T("可用槽","SLOT"),tube);
            Field(4,T("库存","STOCK"),item==null ? "—" : item.Count==0 ? T("耗尽","EMPTY") : T("有库存","ON HAND"));
            var card=TrackStoreCard.For(item!=null?item.Model:null);
            if(card!=null)
            {
                Text(354,281,140,27,T(card.GuidanceZh,card.GuidanceEn),10,Cyan);
                Text(354,306,136,16,T("射程  ","Range  ")+TrackStoreCard.FormatDistance(card.RangeMetres),11,Ink);
                Text(354,344,136,16,card.HitPoints+" HP  ·  AP "+card.ArcadeAP,11,Ink);
                return;
            }
            Text(354,287,136,20,T("图例","KEY"),11,Dim);
            for (int i = 0; i < ShortEn.Length; i++)
            {
                float x = 353 + (i % 3) * 46;
                float y = 306 + (i / 3) * 22;
                Icon(i, x, y, 20);
                Text(x+20,y,26,20,zh && i==5 ? "防御" : zh ? ClassZh[i] : ShortEn[i],10,Dim);
            }
            Text(354,350,136,20,T("点击或 ↑ ↓ 选择","Click or ↑ ↓ to select"),10,Dim);
        }

        private void Field(int row, string name, string value)
        {
            float y=146f+28f*row;
            Text(360,y,48,22,name,11,Dim);
            Text(401,y,83,22,value,12,Ink,TextAnchor.MiddleRight);
        }
    }
}
