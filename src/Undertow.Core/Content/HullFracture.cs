using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Undertow.Content
{
    // Extends only structural sections on Undertow hulls. Motion, buoyancy and networking of
    // the first break belong to the installed game.
    internal sealed class HullFracture : MonoBehaviour
    {
        private static readonly FieldInfo Fragmented=AccessTools.Field(typeof(UnitPart),"fragmented");
        private static readonly FieldInfo Attach=AccessTools.Field(typeof(UnitPart),"attachInfo");
        private static readonly FieldInfo ParentBroken=Attach==null?null:AccessTools.Field(Attach.FieldType,"Broken");
        [ThreadStatic] private static Unit receivedDamage;
        private Ship ship;
        private ShipPart section, originalParent;
        private Rigidbody connectedAtBreak;
        private ConfigurableJoint[] originalJoints;
        private float previousHp;
        private bool depleted, requestDetach, detachSent, requestFragments, fragmentsSent, released;

        internal static void Install(Harmony harmony)
        {
            // A client may react to the host's existing reliable damage message, never issue a new break RPC.
            var rpc=Array.Find(typeof(Unit).GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic),
                m=>m.Name.StartsWith("UserCode_RpcDamage_",StringComparison.Ordinal));
            if(rpc==null || Fragmented==null) throw new MissingMemberException("Missing native ship damage lifecycle");
            harmony.Patch(rpc,new HarmonyMethod(typeof(HullFracture),"Receive"),null,null,
                new HarmonyMethod(typeof(HullFracture),"EndReceive"), null);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ShipPart),"Break"),new HarmonyMethod(typeof(HullFracture),"FirstBreakOnly"));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ShipPart),"ApplyDamage"),new HarmonyMethod(typeof(HullFracture),"ReadPreDamageHealth"));
        }
        private static void ReadPreDamageHealth(ShipPart __instance)
        {
            var state=__instance.GetComponent<HullFracture>();
            if(state && state.section && !state.released)
                state.previousHp=__instance.hitPoints;
        }
        private static bool FirstBreakOnly(ShipPart __instance)
        {
            var state=__instance.GetComponent<HullFracture>();
            if(!state || !state.section)return true;
            if(state.DirectlyDetached())return false;
            if(state.originalParent)state.connectedAtBreak=state.originalParent.rb;
            return true;
        }
        private static void Receive(Unit __instance,out Unit __state){__state=receivedDamage; receivedDamage=__instance;}
        private static void EndReceive(Unit __state){receivedDamage=__state;}

        internal static void Bind(Ship owner,string key,ShipPart[] parts)
        {
            if(!owner || string.IsNullOrEmpty(key)) return;
            SubmarineBattleDamage.Bind(owner,key);
            foreach(var part in parts)
            {
                if(!part || part.transform==owner.transform || !Major(key,part.name)) continue;
                var state=part.GetComponent<HullFracture>();
                if(state && state.section)continue;
                var parent=part.transform.parent ? part.transform.parent.GetComponentInParent<ShipPart>(true) : null;
                if(!parent) continue;
                if(!state)state=part.gameObject.AddComponent<HullFracture>();
                state.ship=owner;state.section=part;state.originalParent=parent;
                state.originalJoints=part.GetComponents<ConfigurableJoint>();
                state.previousHp=part.hitPoints;state.depleted=part.hitPoints<=0f;
                part.onApplyDamage+=state.Damaged;
                part.onJointBroken+=state.JointEvent;
                part.OnDetach+=state.JointEvent;
                state.enabled=false;
            }
        }

        private static bool Major(string key,string name)
        {
            switch(key)
            {
                case "UT_Murmur": case "UT_Scylla": case "UT_Warden": case "UT_Maelstrom":
                    return name=="bow" || name=="stern" || name=="bow1" || name=="stern1";
                case "UT_Fathom":
                    return name.StartsWith("frigate1_hull_",StringComparison.Ordinal) || name=="frigate1_bow" || name=="frigate1_stern";
                case "UT_DynamoS":
                    switch(name)
                    {
                        case "Hull_L": case "Hull_R": case "Hull_CF": case "Hull_CR": case "Hull_CFF": case "Hull_CFFF":
                        case "Hull_FL": case "Hull_FR": case "Hull_RearL": case "Hull_RearR": case "Hull_hangarFloor": return true;
                        default: return false;
                    }
                default: return false;
            }
        }

        private bool DirectlyDetached()
        {
            // IsDetached also returns true on children carried away by a parent. Test this section's own joint.
            return section.IsDetached() && section.GetComponent<Rigidbody>() && originalParent &&
                   !section.transform.IsChildOf(originalParent.transform);
        }

        private void Damaged(UnitPart.OnApplyDamage change)
        {
            if(!ship || !section || released || (!ship.IsServer && receivedDamage!=ship)) return;
            float before=previousHp; previousHp=change.hitPoints;
            if(change.hitPoints>=before || change.pierceDamage+change.blastDamage+change.fireDamage+change.impactDamage<=0f) return;
            bool detached=DirectlyDetached();
            bool crossed=before>0f && change.hitPoints<=0f;
            if(before>0f && !detached)depleted=false;
            // Both ends queue a second, distinct damage application even if both arrived before the
            // end-of-frame native break. The queued fragment cannot run before this section owns its body.
            if(detached || change.hitPoints<=0f && depleted && (requestDetach || detachSent || !ship.IsServer))
                requestFragments=true;
            else if(crossed && ship.IsServer && !detachSent)
                requestDetach=true;
            if(crossed) depleted=true;
            enabled=requestDetach || requestFragments;
        }

        private void JointEvent(UnitPart ignored){if(!released)enabled=true;}

        private void LateUpdate()
        {
            enabled=false;
            if(!ship || !section || !originalParent || released) return;
            bool detached=DirectlyDetached();
            if(requestDetach)
            {
                requestDetach=false;
                var link=Attach==null?null:Attach.GetValue(section);
                bool nativeRequested=link!=null && ParentBroken!=null && (bool)ParentBroken.GetValue(link);
                if(ship.IsServer && !detached && !nativeRequested && !detachSent && originalParent.rb &&
                    ship.damageables!=null && section.id.InRange(ship.damageables.Count) &&
                    !ship.damageables[section.id.Index].Removed && ReferenceEquals(ship.damageables[section.id.Index].Damageable,section))
                {
                    // Claim the transition before the host locally re-enters the game's reliable RpcBreakPart.
                    detachSent=true;
                    var at=section.transform.position;
                    ship.BreakPart(section.id,originalParent.rb.GetPointVelocity(at),at-originalParent.transform.position);
                    detached=DirectlyDetached();
                }
            }
            // The authoritative damage and the break RPC can be applied in distinct client frames. Keep
            // requestFragments intact and let this section's own OnDetach wake it after its rigidbody exists.
            if(!detached) return;
            bool fragmented=Fragmented!=null && (bool)Fragmented.GetValue(section);
            if(requestFragments)
            {
                requestFragments=false;
                if(!fragmented && !fragmentsSent)
                {
                    fragmentsSent=true;
                    section.SpawnFragments();
                    fragmented=(bool)Fragmented.GetValue(section);
                }
            }
            if(!fragmented) return;
            var body=section.GetComponent<Rigidbody>();
            var parentBody=connectedAtBreak ? connectedAtBreak : originalParent.rb;
            if(!body || !parentBody)return;
            foreach(var joint in section.GetComponents<ConfigurableJoint>())
            {
                if(!joint || joint.connectedBody!=parentBody || Array.IndexOf(originalJoints,joint)>=0) continue;
                joint.breakForce=0f;joint.breakTorque=0f;
                body.WakeUp();
            }
            released=true;
            enabled=false;
        }

        private void OnDestroy()
        {
            if(!section)return;
            section.onApplyDamage-=Damaged;
            section.onJointBroken-=JointEvent;
            section.OnDetach-=JointEvent;
        }
    }
}
