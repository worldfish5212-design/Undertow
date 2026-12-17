using BepInEx.Configuration;
using Undertow.Content;
using Undertow.Helm;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Display
{
    public sealed class SurfaceInspector : MonoBehaviour
    {
        public static SurfaceInspector Instance { get; private set; }
        private static ConfigEntry<KeyboardShortcut> shortcut;
        private readonly InventoryPanel pictures = new InventoryPanel();
        private SurfaceEscort selected;
        private bool wasMaximized,keepAfterMap;
        private Unit followedOnReturn;
        private CameraBaseState viewOnReturn;
        private string drillNotice;
        private float nextEquipmentCheck;
        private int hangarAvailability = -1;
        private SurfaceAirMount nativeGun;
        private GUIStyle label;
        private Font chineseFont;
        private float scale;
        private bool chinese;
        private Vector2 scroll;
        private static readonly Color Bg = new Color32(3,15,20,248), Edge = new Color32(37,117,133,255);
        private static readonly Color Ink = new Color32(218,240,242,255), Dim = new Color32(119,177,190,255);
        public bool IsOpen { get; private set; }
        public string SelectedUnitKey { get { return selected ? selected.UnitKey : null; } }
        public Ship SelectedShip { get { return selected ? selected.GetComponent<Ship>() : null; } }
        public int EquipmentCount { get { return IsOpen && selected && selected.Equipment != null ? selected.Equipment.Count : 0; } }
        public int PanelDraws { get; private set; }
        public int PictureDraws { get; private set; }
        public int NativeDefenseRowCount { get { return IsOpen && selected && nativeGun != null ? 1 : 0; } }
        public int NativeDefensePanelDraws { get; private set; }
        public string NativeDefenseName(int index) { return index == 0 && NativeDefenseRowCount == 1 ? nativeGun.Model : null; }
        public string NativeDefenseKey(int index) { return index == 0 && NativeDefenseRowCount == 1 ? nativeGun.Key : null; }
        public int NativeDefenseMounts(int index) { return index == 0 && NativeDefenseRowCount == 1 ? nativeGun.Mounts : -1; }
        public string HangarAircraftKey { get { return IsOpen && selected ? selected.HangarAircraftKey : null; } }
        public int HangarCapacity { get { return IsOpen && selected ? selected.HangarCapacity : -1; } }
        public int HangarAvailability { get { return IsOpen ? hangarAvailability : -1; } }
        public string RowModel(int index) { return index >= 0 && index < EquipmentCount ? selected.Equipment[index].Model : null; }
        public int RowQuantity(int index) { return index >= 0 && index < EquipmentCount ? selected.Equipment[index].Count : -1; }
        public int RowCapacity(int index) { return RowQuantity(index); }
        public int RowRemaining(int index)
        {
            int remaining;
            return index >= 0 && index < EquipmentCount && selected.TryGetRemaining(selected.Equipment[index],out remaining) ? remaining : -1;
        }
        public string LastInterceptionText
        {
            get
            {
                string model = IsOpen && selected ? selected.LastInterceptedModel : null;
                if (string.IsNullOrEmpty(model)) return null;
                return HelmSettings.Chinese() ? "最近拦截  ·  ATR-10 已拦截 " + model : "Last interception  ·  ATR-10 stopped " + model;
            }
        }

        internal static void Install(GameObject host, ConfigFile config)
        {
            shortcut = config.Bind("Surface ship display", "InspectEquipment", new KeyboardShortcut(KeyCode.I,KeyCode.LeftAlt),
                "Inspect the equipment and hangar of the selected Undertow surface ship on the map or in a following camera.");
            Instance = host.AddComponent<SurfaceInspector>();
        }

        private static SurfaceEscort NativeSelection()
        {
            if (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer) return null;
            if (HelmStation.Instance && HelmStation.Instance.Active) return null;
            Unit candidate;
            if (DynamicMap.mapMaximized)
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (!map || map.selectedIcons == null || map.selectedIcons.Count != 1) return null;
                UnitMapIcon icon = map.selectedIcons[0] as UnitMapIcon;
                candidate = icon ? icon.unit : null;
            }
            else
            {
                CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
                if (!cam || cam.currentState == null || (cam.currentState != cam.orbitState && cam.currentState != cam.relativeState &&
                    cam.currentState != cam.TVState && cam.currentState != cam.chaseState)) return null;
                candidate = cam.followingUnit;
            }
            Ship ship = candidate as Ship;
            if (!ship || ship.disabled) return null;
            SurfaceEscort escort = ship.GetComponent<SurfaceEscort>();
            return escort && (escort.UnitKey == "UT_Fathom" || escort.UnitKey == "UT_DynamoS") ? escort : null;
        }

        private void SyncSelection()
        {
            SurfaceEscort current = NativeSelection();
            var map=SceneSingleton<DynamicMap>.i;
            var cam=SceneSingleton<CameraStateManager>.i;
            bool openMap=DynamicMap.mapMaximized;
            bool live=IsOpen && selected && SelectedShip && !SelectedShip.disabled && cam &&
                (GameManager.gameState==GameState.SinglePlayer || GameManager.gameState==GameState.Multiplayer) &&
                (!HelmStation.Instance || !HelmStation.Instance.Active);
            if(live && openMap) {
                // Merely opening the map or moving its cursor does not select a unit icon.
                if(!current && map && map.selectedIcons!=null && map.selectedIcons.Count==0) current=selected;
                keepAfterMap=false;
            }
            else if(live) {
                if(wasMaximized) {
                    // A card opened on the map can return to a camera that was never following its ship.
                    followedOnReturn=cam.followingUnit; viewOnReturn=cam.currentState; keepAfterMap=current!=selected;
                }
                if(keepAfterMap && cam.followingUnit==followedOnReturn && cam.currentState==viewOnReturn) current=selected;
                else keepAfterMap=false;
            }
            else keepAfterMap=false;
            wasMaximized=openMap;
            if (ReferenceEquals(current,selected)) return;
            selected = current;
            drillNotice = null;
            IsOpen = false;
            scroll = Vector2.zero;
            hangarAvailability = -1;
            nativeGun = null;
        }

        public void ToggleSelected()
        {
            SyncSelection();
            if (!selected || HelmStation.Typing()) return;
            IsOpen = !IsOpen;
            if (IsOpen) RefreshEquipment();
        }

        public DrillResult DisplayRow(int index)
        {
            SyncSelection();
            if (!IsOpen || index<0 || index>=EquipmentCount || HelmStation.Typing()) return DrillResult.WrongCarrier;
            string model=RowModel(index);
            var result=StoreDrill.Surface(selected,model);
            drillNotice=StoreDrill.Message(result,model,HelmSettings.Chinese(),selected.GetComponent<Ship>());
            if(result==DrillResult.Shown && PracticeBoard.Supported(model) && PracticeBoard.Selection(selected.GetComponent<Ship>())==PracticeTarget.Opponent)
                drillNotice=model+(HelmSettings.Chinese()?" · 靶卡命中，库存 −1":" · card hit, stock −1");
            if(result==DrillResult.Shown && !string.IsNullOrEmpty(selected.LastNativeDisplayMount))
                drillNotice+=(HelmSettings.Chinese()?" · 原版挂点 ":" · stock mount ")+selected.LastNativeDisplayMount;
            return result;
        }

        private void Update()
        {
            SyncSelection();
            if (!selected) return;
            if (!HelmStation.Typing() && shortcut.Value.IsDown()) ToggleSelected();
            if (IsOpen && (!AirStoreDisplay.Instance || !AirStoreDisplay.Instance.IsOpen)) MapStorePoint.Poll(SelectedShip);
            if (IsOpen && Time.unscaledTime >= nextEquipmentCheck) RefreshEquipment();
        }

        private void RefreshEquipment()
        {
            nextEquipmentCheck = Time.unscaledTime + 1f;
            nativeGun = null;
            string gunKey = selected.UnitKey == "UT_Fathom" ? "Gun20mm_CIWS" : "Gun30mm_SPAAG";
            var mounts = selected.NativeAirDefense;
            if (mounts != null)
                foreach (SurfaceAirMount mount in mounts)
                    if (mount.Key == gunKey && mount.Mounts > 0) { nativeGun = mount; break; }
            hangarAvailability = -1;
            UnitDefinition definition;
            string key = selected.HangarAircraftKey;
            if (string.IsNullOrEmpty(key) || Encyclopedia.Lookup == null || !Encyclopedia.Lookup.TryGetValue(key,out definition)) return;
            AircraftDefinition aircraft = definition as AircraftDefinition;
            if (!aircraft) return;
            foreach (Hangar hangar in selected.GetComponentsInChildren<Hangar>(true))
            {
                if (!hangar || !hangar.attachedUnit || hangar.GetAvailableAircraft() == null) continue;
                hangarAvailability = 0;
                if (hangar.CanSpawnAircraft(aircraft)) { hangarAvailability = 1; break; }
            }
        }

        private string T(string zh,string en) { return chinese ? zh : en; }
        private Rect R(float x,float y,float w,float h) { return new Rect(x*scale,y*scale,w*scale,h*scale); }
        private void Fill(float x,float y,float w,float h,Color color)
        {
            Color before = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(R(x,y,w,h),Texture2D.whiteTexture);
            GUI.color = before;
        }
        private void Text(float x,float y,float w,float h,string value,int size,Color color,TextAnchor align = TextAnchor.MiddleLeft)
        {
            label.fontSize = Mathf.Max(9,Mathf.RoundToInt(size*scale));
            label.normal.textColor = color;
            label.alignment = align;
            GUI.Label(R(x,y,w,h),value,label);
        }
        private bool Button(float x,float y,float w,float h,string title)
        {
            Fill(x,y,w,h,Edge); Fill(x+1,y+1,w-2,h-2,Bg);
            Text(x+2,y,w-4,h,title,13,Ink,TextAnchor.MiddleCenter);
            return GUI.Button(R(x,y,w,h),GUIContent.none,GUIStyle.none);
        }
        private string BayText(string bay)
        {
            switch (bay)
            {
                case "Vertical": return T("垂发舱","Vertical bay");
                case "Rack324": return T("324 毫米挂架","324 mm rack");
                case "Towed": return T("拖曳设备","Towed gear");
                case "Dispenser": return T("投放器","Dispenser");
                case "Palisade": return T("Palisade 模块","Palisade");
                default: return bay;
            }
        }

        private void OnGUI()
        {
            if (!selected) return;
            chinese = HelmSettings.Chinese();
            scale = Mathf.Clamp(Mathf.Min(Screen.width/1050f,Screen.height/680f),0.5f,1.5f);
            if (label == null)
            {
                chineseFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Noto Sans CJK SC", "Arial Unicode MS" },18);
                label = new GUIStyle(GUI.skin.label) { clipping=TextClipping.Clip,wordWrap=false,
                    padding=new RectOffset(), margin=new RectOffset(), richText=false };
            }
            label.font = chinese && chineseFont ? chineseFont : GUI.skin.label.font;
            string lastInterception = LastInterceptionText;
            var ship=IsOpen ? selected.GetComponent<Ship>() : null;
            string guard=StoreDrill.GuardStatus(ship,chinese);
            string practice=ship ? StorePractice.Status(ship,chinese) : null;
            float boardHeight=PracticeBoard.Local(ship) ? 69f : 0f;
            float eventHeight = (lastInterception!=null?24f:0f)+(guard!=null?24f:0f)+(practice!=null?24f:0f)+(drillNotice!=null?25f:0f)+boardHeight;
            float available = Mathf.Max(60f,Screen.height/scale-230f-eventHeight);
            float defenseTop = EquipmentCount*31f;
            string hoveredCard=null;
            float contentHeight = defenseTop + 52f;
            float listHeight = Mathf.Min(contentHeight,available);
            float height = IsOpen ? 146f+listHeight+eventHeight : 32f;
            float width = IsOpen ? 446f : 194f;
            GUI.BeginGroup(new Rect(Screen.width-(width+15)*scale,54*scale,width*scale,height*scale));
            try
            {
                if (!IsOpen)
                {
                    if (Button(0,0,width,30,T("舰艇装备","Ship equipment") + "  [" + shortcut.Value + "]")) ToggleSelected();
                    return;
                }
                if (Event.current.type == EventType.Repaint) PanelDraws++;
                Fill(0,0,width,height,Bg);
                Fill(0,0,width,2,Edge);
                string hull = selected.UnitKey == "UT_Fathom" ? "Fathom" : "Dynamo-S";
                Text(12,5,266,27,hull + "  ·  " + selected.FactionTag,19,Ink);
                if (Button(width-71,6,60,24,T("关闭","Close"))) { ToggleSelected(); return; }
                Text(12,36,194,24,T("反潜编配","ASW allocation"),14,Dim);
                Text(205,36,130,24,T("剩余 / 配额","Left / capacity"),12,Dim,TextAnchor.MiddleRight);
                Text(339,36,82,24,T("每次一件","One per use"),12,Dim,TextAnchor.MiddleCenter);
                scroll = GUI.BeginScrollView(R(6,61,width-13,listHeight),scroll,R(0,0,width-34,contentHeight),false,false);
                try
                {
                    for (int i=0; i<EquipmentCount; i++)
                    {
                        SurfaceStore entry = selected.Equipment[i];
                        float y = 31*i;
                        if(R(0,y,width-34,30).Contains(Event.current.mousePosition)) {
                            var card=TrackStoreCard.For(entry.Model);
                            if(card!=null) hoveredCard=entry.Model+"   "+card.Caption(chinese);
                        }
                        Fill(1,y+30,330,1,Edge);
                        Text(6,y,98,30,entry.Model,14,Ink);
                        bool shown = pictures.DrawStoreSideView(R(110,y+4,70,21),entry.Model);
                        if (shown && Event.current.type == EventType.Repaint) PictureDraws++;
                        Text(186,y,97,30,BayText(entry.Bay),12,Dim);
                        int remaining = RowRemaining(i);
                        string quantity = (remaining < 0 ? "—" : remaining.ToString()) + "/" + entry.Count;
                        Text(280,y,49,30,quantity,14,Ink,TextAnchor.MiddleRight);
                        string action=StoreDrill.GuardLabel(entry.Model,chinese)!=null ? T("启用 −1","Use −1") :
                            PracticeBoard.Selection(ship)!=PracticeTarget.None ? T("靶卡 −1","Card −1") : T("标记 −1","Mark −1");
                        if(MapStorePoint.Active(ship,entry.Model)) action=T("发射 −1","Pin −1");
                        if (Button(336,y+3,70,24,action)) DisplayRow(i);
                    }
                    Text(6,defenseTop+2,231,24,T("原版近防炮","Native close-in gun"),14,Dim);
                    Text(251,defenseTop+2,78,24,T("座数","Mounts"),12,Dim,TextAnchor.MiddleRight);
                    if (NativeDefenseRowCount == 0)
                        Text(6,defenseTop+27,320,25,T("尚未读到本舰近防炮","No registered close-in gun found"),12,Dim);
                    else
                    {
                        Text(6,defenseTop+27,261,25,nativeGun.Model,13,Ink);
                        Text(272,defenseTop+27,57,25,"×" + nativeGun.Mounts,13,Ink,TextAnchor.MiddleRight);
                        if (Event.current.type == EventType.Repaint && scroll.y/scale+listHeight > defenseTop+27) NativeDefensePanelDraws++;
                    }
                }
                finally { GUI.EndScrollView(); }
                float bottom = 64+listHeight;
                if(boardHeight>0) {
                    PracticeBoard.DrawControls(ship,R(12,bottom,width-24,42),chinese,label.font);
                    if(hoveredCard!=null) Text(12,bottom+43,width-24,24,hoveredCard,12,Ink);
                    else MapStorePoint.Draw(ship,R(12,bottom+43,width-24,24),chinese,label);
                    bottom+=boardHeight;
                }
                if (drillNotice!=null) { Text(12,bottom,width-24,23,drillNotice,13,Ink); bottom+=25f; }
                if (guard!=null) { Text(12,bottom,width-24,23,guard,13,Ink); bottom+=24f; }
                if (practice!=null) { Text(12,bottom,width-24,23,practice,13,Ink); bottom+=24f; }
                if (lastInterception != null)
                {
                    Text(12,bottom,342,24,lastInterception,13,new Color32(107,220,168,255));
                    bottom += 24f;
                }
                string aircraft = selected.HangarAircraftKey == "UT_Angler" ? "SH-52 Angler" : selected.HangarAircraftKey;
                Text(12,bottom,342,26,T("机库编制","Hangar allocation") + "  ·  " + aircraft + " ×" + selected.HangarCapacity,14,Ink);
                string access = hangarAvailability < 0 ? T("机库数据未就绪","Hangar data unavailable") :
                    (hangarAvailability == 1 ? T("原版机库可派出此机型","Native hangar can spawn this type") : T("当前不可派出此机型","This type is currently unavailable"));
                Text(12,bottom+26,342,20,access,12,Dim);
                Text(12,bottom+47,342,20,T("当前驻舰架数：无数据","Aircraft currently aboard: no count available"),12,Dim);
            }
            finally { GUI.EndGroup(); }
        }

        private void OnDestroy() { pictures.Release(); if (chineseFont) Destroy(chineseFont); if (ReferenceEquals(Instance,this)) Instance = null; }
    }
}
