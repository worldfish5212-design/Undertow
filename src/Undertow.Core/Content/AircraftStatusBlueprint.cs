using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Undertow.Display;

namespace Undertow.Content
{
    internal static class AircraftStatusBlueprint
    {
        internal static readonly string[] Skua="nose fuselage_F fuselage_C fuselage_R wing_in_L wing_in_R wing_out_L wing_out_R engine_L engine_R tail".Split(new[]{' '});
        internal static readonly string[] Angler="nose fuselage_C engine_L engine_R rotor tail_boom tail_rotor".Split(new[]{' '});
        static readonly Dictionary<string,Sprite> images=new Dictionary<string,Sprite>();
        internal static string Zone(bool skua,string name)
        {
            string side=name.EndsWith("_L",StringComparison.Ordinal)?"_L":"_R";
            if(name=="nose" || name=="cockpit_F" || name=="cockpit")return "nose";
            if(name=="engine_L" || name=="engine_R" || name=="intake_L" || name=="intake_R")return "engine"+side;
            if(skua){
                if(name=="fuselage_F" || name=="cockpit_R" || name=="intake_F" || name.StartsWith("cheek"))return "fuselage_F";
                if(name=="fuselage_RL" || name=="fuselage_RR" || name=="fuselage_R")return "fuselage_R";
                if(name.StartsWith("wing3") || name.StartsWith("wingtip") || name.StartsWith("aileron"))return "wing_out"+side;
                if(name.StartsWith("wing") || name.StartsWith("flap"))return "wing_in"+side;
                if(name=="tail" || name.Contains("stab") || name.StartsWith("elevator") || name.StartsWith("rudder"))return "tail";
            }else{
                if(name.StartsWith("hub_"))return "rotor";
                // The donor has coaxial hubs and twin fins. The aft steering
                // authority lives on the rudders, not on a third hub.
                if(name.StartsWith("rudder") || name.StartsWith("vstab") || name=="tail_rotor")return "tail_rotor";
                if(name=="tail" || name.StartsWith("fuselage_RR") || name.StartsWith("hstab"))return "tail_boom";
            }
            return "fuselage_C";
        }
        static Sprite Load(string name)
        {
            Sprite s;
            if(images.TryGetValue(name,out s) && s)return s;
            var t=EmbeddedArtwork.Load(name+".png",true);
            if(!t)return null;
            if(t.width!=512 || t.height!=512){UnityEngine.Object.Destroy(t);return null;}
            t.wrapMode=TextureWrapMode.Clamp;
            s=Sprite.Create(t,new Rect(0,0,512,512),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
            s.name=name;s.hideFlags=HideFlags.HideAndDontSave;
            return images[name]=s;
        }
        // Prefix: native DamageSubscribe matches partImage.name against partLookup.
        // Do not disturb the donor until the complete set has been decoded.
        internal static bool Bind(Aircraft __0,Image ___aircraftBackground,List<PartStatusDisplay> ___statusDisplays,
            Aircraft ___aircraft,bool ___initialized)
        {
            if(!__0 || !__0.definition || !___aircraftBackground || ___statusDisplays==null || __0.partLookup==null)return true;
            string key=__0.definition.jsonKey;
            bool skua=key=="UT_Skua";
            if(!skua && key!="UT_Angler")return true;
            var bg=___aircraftBackground;
            var outline=Load(key+"_Status_Base");
            if(!outline)return true;
            // Native Initialize also adds subscriptions, indicator keys and an AudioSource.
            // Reuse the entire completed binding on a repeat call for this aircraft.
            if(___initialized && ___aircraft==__0 && bg.sprite==outline)return false;
            string prefix=key+"_Part_";
            foreach(string zone in skua?Skua:Angler)if(!Load(prefix+zone))return true;
            // UtilityHelo1 has a 128x256 background pivoted at its lower right.
            // PreserveAspect uses the pivot to position the square inside the rect.
            var frame=bg.rectTransform;
            if(frame.rect.width<frame.rect.height)
                frame.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,frame.rect.height);
            var list=new List<PartStatusDisplay>();
            foreach(var p in __0.partLookup){
                if(!p)continue;
                var go=new GameObject(p.name,typeof(RectTransform),typeof(Image));
                go.layer=bg.gameObject.layer;
                var image=go.GetComponent<Image>();
                var r=image.rectTransform;
                r.SetParent(bg.transform,false);
                r.pivot=frame.pivot;
                r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;
                r.offsetMin=r.offsetMax=Vector2.zero;
                image.sprite=images[prefix+Zone(skua,p.name)];
                image.preserveAspect=true;
                image.raycastTarget=false;
                image.color=new Color(1,1,0,0);
                list.Add(new PartStatusDisplay{partImage=image,displayCondition=1,redStatusThreshold=25});
            }
            if(list.Count==0)return true;
            foreach(var old in ___statusDisplays){
                var image=old.partImage;
                if(!image)continue;
                image.enabled=false;
                // Keep donor objects. Only retire our own layers on a replacement binding.
                if(image.transform.parent!=bg.transform || !images.ContainsValue(image.sprite))continue;
                old.DamageUnsubscribe();
                image.transform.SetParent(null,false);
                UnityEngine.Object.Destroy(image.gameObject);
            }
            ___statusDisplays.Clear();___statusDisplays.AddRange(list);
            bg.sprite=outline;bg.type=Image.Type.Simple;bg.preserveAspect=true;
            return true;
        }
    }
}
