using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Undertow.Tools
{
    // Native loadout entries for Undertow's visual inventory items. The prefab contains only artwork.
    internal static class AircraftStoreBuilder
    {
        internal static void Add(GameObject root,string key,string folder)
        {
            bool angler=key=="UT_Angler", ibis=key=="UT_SH90", skua=key=="UT_Skua", gorgon=key=="UT_Gorgon";
            if(!angler && !ibis && !skua && !gorgon)return;
            var manager=root.GetComponentsInChildren<Component>(true).First(c=>c && c.GetType().Name=="WeaponManager");
            var so=new SerializedObject(manager);
            var sets=so.FindProperty("hardpointSets");
            var sample=FindSet(sets,angler||ibis?"Left Fuselage Pylon":"Weapon Bay").FindPropertyRelative("weaponOptions");
            ScriptableObject original=null;
            for(int i=0;i<sample.arraySize && !original;i++)original=sample.GetArrayElementAtIndex(i).objectReferenceValue as ScriptableObject;
            if(!original)throw new InvalidDataException("No native WeaponMount template on "+key);
            string mounts=folder+"/StoreMounts";
            AssetDatabase.CreateFolder(folder,"StoreMounts");
            var created=new Dictionary<string,ScriptableObject>();
            Action<SerializedProperty,string,int> offer=(set,model,perPoint)=>{
                string id=model.Replace("-","").ToLowerInvariant();
                string localKey="UT_Air_"+key.Substring(3)+"_"+id+"_x"+perPoint;
                ScriptableObject built;
                if(!created.TryGetValue(localKey,out built)){
                    built=NewMount(original.GetType(),mounts,model,id,perPoint,localKey);
                    created[localKey]=built;
                }
                var choices=set.FindPropertyRelative("weaponOptions");
                int idx=choices.arraySize++;
                choices.GetArrayElementAtIndex(idx).objectReferenceValue=built;
            };
            if(angler || ibis){
                foreach(string side in new[]{"Left Fuselage Pylon","Right Fuselage Pylon"}){
                    var set=FindSet(sets,side);
                    offer(set,"LT-324",1);offer(set,"DCB-200",ibis?2:1);
                }
                if(angler){
                    // Keep this donor station's index: older saved loadouts address stations by index.
                    var cabin = FindSet(sets,"Door guns");
                    cabin.FindPropertyRelative("name").stringValue="Rescue cabin";
                    var cabinOptions=cabin.FindPropertyRelative("weaponOptions");
                    cabinOptions.arraySize=1;
                    cabinOptions.GetArrayElementAtIndex(0).objectReferenceValue=null;
                    ClearLegacyMount(cabin);
                    var cabinPoints=cabin.FindPropertyRelative("hardpoints");
                    for(int i=0;i<cabinPoints.arraySize;i++){
                        var cabinPoint=cabinPoints.GetArrayElementAtIndex(i);
                        cabinPoint.FindPropertyRelative("pylonOptions").arraySize=0;
                        cabinPoint.FindPropertyRelative("Pylon").objectReferenceValue=null;
                        cabinPoint.FindPropertyRelative("Plug").objectReferenceValue=null;
                    }
                    var center=root.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="UT_Anchor_Pylon_C");
                    var left=FindSet(sets,"Left Fuselage Pylon");
                    // Clone the native outer station structure as the last, optional independent slot.
                    int j=sets.arraySize++;
                    var set=sets.GetArrayElementAtIndex(j);
                    set.FindPropertyRelative("name").stringValue="Centerline store";
                    set.FindPropertyRelative("SymmetryWithPrev").boolValue=false;
                    set.FindPropertyRelative("SymmetryName").stringValue="";
                    set.FindPropertyRelative("precludingHardpointSets").arraySize=0;
                    ClearLegacyMount(set);
                    var choices=set.FindPropertyRelative("weaponOptions");choices.arraySize=1;choices.GetArrayElementAtIndex(0).objectReferenceValue=null;
                    var points=set.FindPropertyRelative("hardpoints");points.arraySize=1;
                    var point=points.GetArrayElementAtIndex(0);
                    point.FindPropertyRelative("transform").objectReferenceValue=center;
                    var owner=center.GetComponentsInParent<Component>(true).FirstOrDefault(c=>c && (c.GetType().Name=="AeroPart" || c.GetType().Name=="UnitPart"));
                    point.FindPropertyRelative("part").objectReferenceValue=owner?owner:left.FindPropertyRelative("hardpoints").GetArrayElementAtIndex(0).FindPropertyRelative("part").objectReferenceValue;
                    foreach(string list in new[]{"bayDoors","pylonOptions","BuiltInWeapons","BuiltInTurrets"})point.FindPropertyRelative(list).arraySize=0;
                    point.FindPropertyRelative("Pylon").objectReferenceValue=null;
                    point.FindPropertyRelative("Plug").objectReferenceValue=null;
                    point.FindPropertyRelative("HardpointIndex").intValue=-1;
                    offer(set,"LT-324",1);offer(set,"DCB-200",1);
                }
            }else{
                var bay=FindSet(sets,"Weapon Bay");
                offer(bay,"LT-324",skua?6:4);offer(bay,"DCB-200",skua?12:8);
                foreach(string name in new[]{"Inner Wing Pylons","Outer Wing Pylons"})offer(FindSet(sets,name),"LT-324G",1);
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[Undertow] native display stores built for "+key+": "+string.Join(", ",created.Keys.ToArray()));
        }

        // 0.35 keeps the active mount in runtime loadout state.
        private static void ClearLegacyMount(SerializedProperty set)
        {
            var mount=set.FindPropertyRelative("weaponMount");
            if(mount!=null)mount.objectReferenceValue=null;
        }

        private static SerializedProperty FindSet(SerializedProperty array,string name)
        {
            for(int i=0;i<array.arraySize;i++){var item=array.GetArrayElementAtIndex(i);if(item.FindPropertyRelative("name").stringValue==name)return item;}
            throw new InvalidDataException("Missing native loadout set "+name);
        }

        private static ScriptableObject NewMount(Type type,string folder,string model,string id,int count,string key)
        {
            string art="st_"+id;
            var mesh=AssetDatabase.LoadAssetAtPath<GameObject>(StoreVisualBuilder.Root+"/"+art+"/"+art+".prefab");
            if(!mesh)throw new InvalidDataException("Missing existing store art "+art);
            var obj=new GameObject(key);
            GameObject prefab;
            try{
                var visuals=new GameObject("UT_VisualStores").transform;
                visuals.SetParent(obj.transform,false);
                bool stowed=count>=4;
                int columns=count==1?1:(count<=4 || count==8?2:3);
                int tiers=stowed?2:1;
                int lengthwise=count/(columns*tiers);
                // The signed Skua bay is 1.52 m wide and .86 m deep. Keep the shared display
                // model unchanged and give its stowed instantiation clearance on each side.
                float rackScale=stowed?.9f:1f;
                float lateralPitch=stowed?.445f:.52f;
                for(int n=0;n<count;n++){
                    var slot=new GameObject("UT_Item_"+n.ToString("00")).transform;
                    slot.SetParent(visuals,false);
                    int tier=(n/columns)%tiers;
                    int foreRow=n/(columns*tiers);
                    slot.localPosition=new Vector3((n%columns-(columns-1)*.5f)*lateralPitch,
                        (tier-(tiers-1)*.5f)*.431f,(foreRow-(lengthwise-1)*.5f)*1.52f);
                    var item=(GameObject)PrefabUtility.InstantiatePrefab(mesh);
                    item.transform.SetParent(slot,false);
                    item.transform.localScale*=rackScale;
                }
                prefab=PrefabUtility.SaveAsPrefabAsset(obj,folder+"/"+key+".prefab");
            }finally{UnityEngine.Object.DestroyImmediate(obj);}
            var itemDef=ScriptableObject.CreateInstance(type);
            itemDef.name=key;
            var so=new SerializedObject(itemDef);
            so.FindProperty("jsonKey").stringValue=key;
            so.FindProperty("mountName").stringValue=model+" ×"+count;
            so.FindProperty("prefab").objectReferenceValue=prefab;
            so.FindProperty("ammo").intValue=0;
            so.FindProperty("emptyCost").floatValue=AircraftStorePrices.MountCost(model,count);
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(itemDef,folder+"/"+key+".asset");
            return itemDef;
        }
    }
}
