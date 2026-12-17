using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using NuclearOption.Networking;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    internal sealed class AssistWindow
    {
        private struct Hit { internal float Time,Amount; }
        private readonly List<Hit> hits=new List<Hit>();
        private float sum;
        internal float Seen=float.NegativeInfinity, Forced=float.NegativeInfinity;
        internal void Damage(float now,float fraction)
        {
            Trim(now);
            hits.Add(new Hit {Time=now,Amount=fraction});
            sum+=fraction;
        }
        private void Trim(float now)
        {
            int expired=0;
            while (expired<hits.Count && now-hits[expired].Time>180f) sum-=hits[expired++].Amount;
            if (expired>0) hits.RemoveRange(0,expired);
        }
        internal void Surface(float now,bool forced)
        {
            Surface(now,forced,false);
        }
        // A boat driven up by flooding counts as forced to the surface with far less damage on the ledger.
        internal void Surface(float now,bool forced,bool floodForced)
        {
            Trim(now);
            float threshold=floodForced ? .12f : .50f;
            if (forced && sum>=threshold && hits.Count>0) Forced=now;
            hits.Clear();
            sum=0;
        }
        internal bool Located(float now) { return now-Seen<=600f; }
        internal bool ForcedUp(float now) { return now-Forced<=180f; }
    }

    // Each live hull owns its ledger. Despawning or unloading the mission discards it.
    internal sealed class SubmarineAssists
    {
        private readonly Dictionary<Player,AssistWindow> entries=new Dictionary<Player,AssistWindow>();
        private readonly SubmarinePlatform boat;
        private readonly float fullHealth;
        private bool settled, wasSubmerged, split;
        private const float KillerShare=.70f;
        private Player lastAttacker;
        private FactionHQ attackingSide;

        internal SubmarineAssists(SubmarinePlatform boat,ShipPart[] parts)
        {
            this.boat=boat;
            foreach (var part in parts) fullHealth+=Math.Max(0,part.hitPoints);
        }

        internal AssistWindow Entry(Player p)
        {
            AssistWindow entry;
            if (!entries.TryGetValue(p,out entry)) entries.Add(p,entry=new AssistWindow());
            return entry;
        }
        internal void Discover(Player p)
        {
            if (p && boat.Ship.IsServer && p.HQ && p.HQ!=boat.Ship.NetworkHQ) Entry(p).Seen=Time.time;
        }
        private void Hit(Player p,FactionHQ side,float hp)
        {
            if (!(hp>0) || settled) return;
            attackingSide=side && boat.Ship.NetworkHQ && side!=boat.Ship.NetworkHQ ? side : null;
            lastAttacker=attackingSide && p && p.HQ==attackingSide ? p : null;
            if (lastAttacker && boat.State!=DepthState.Surfaced && fullHealth>0)
                Entry(p).Damage(Time.time,hp/fullHealth);
        }
        internal void SurfaceStep(bool forced)
        {
            SurfaceStep(forced,false);
        }
        internal void SurfaceStep(bool forced,bool floodForced)
        {
            if (settled || !boat.Ship.IsServer || !boat.HasDepth) return;
            if (boat.State==DepthState.Surfaced && wasSubmerged)
                foreach (var entry in entries.Values) entry.Surface(Time.time,forced,floodForced);
            wasSubmerged=boat.State!=DepthState.Surfaced;
        }

        internal void OnDisabled(Unit unit)
        {
            // Unit.OnDestroy also invokes this event on live ships during scene unload.
            if (unit.disabled && UnitRegistry.allUnits!=null && UnitRegistry.allUnits.Contains(unit)) Settle();
        }

        internal static void ReportKilled(Unit __instance)
        {
            var platform=SubmarineRegistry.PlatformOf(__instance as Ship);
            if (platform && platform.Assists!=null) platform.Assists.Settle();
        }

        internal void Settle(bool combatLoss=true)
        {
            if (settled || !boat.Ship || !boat.Ship.IsServer) return;
            PayOnce(Time.time,combatLoss && attackingSide,Eligible,Award);
        }

        private void Award(Player player,float share)
        {
            try { player.HQ.ReportKillAction(player,boat.Ship,share); }
            catch (Exception ex) { UndertowPlugin.Log.LogWarning("Could not award submarine assist to "+player+": "+ex.Message); }
        }

        internal void PayOnce(float now,bool combatLoss,Predicate<Player> eligible,Action<Player,float> award)
        {
            if (settled) return;
            settled=true;
            if (!combatLoss || ReferenceEquals(attackingSide,null)) { entries.Clear(); return; }
            int discoverers=0,forced=0;
            foreach (var item in entries)
            {
                if (!eligible(item.Key)) continue;
                if (item.Value.ForcedUp(now)) forced++;
                if (item.Value.Located(now)) discoverers++;
            }
            split=forced>0 || discoverers>0;
            foreach (var item in entries)
            {
                if (!eligible(item.Key)) continue;
                if (forced>0 ? item.Value.ForcedUp(now) : item.Value.Located(now))
                    award(item.Key,.5f/(forced>0 ? forced : discoverers));
            }
            if (split && !ReferenceEquals(lastAttacker,null)) award(lastAttacker,KillerShare);
            entries.Clear();
        }
        private bool Eligible(Player p)
        {
            return attackingSide && p && p!=lastAttacker && p.HQ==attackingSide && p.HQ!=boat.Ship.NetworkHQ;
        }

        // ReportKilled pays the faction score and tax separately, then calls ReportKillAction
        // with each player's accumulated damage fraction. Only intercept these native call sites.
        internal static IEnumerable<CodeInstruction> RewardInstructions(IEnumerable<CodeInstruction> instructions)
        {
            var score=AccessTools.Method(typeof(FactionHQ),"AddScore");
            var funds=AccessTools.Method(typeof(FactionHQ),"AddFunds");
            var reward=AccessTools.Method(typeof(FactionHQ),"ReportKillAction");
            foreach (var code in instructions)
            {
                if (code.Calls(score) || code.Calls(funds))
                {
                    var victim=new CodeInstruction(OpCodes.Ldarg_0);
                    victim.labels.AddRange(code.labels);
                    yield return victim;
                    yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(SubmarineAssists),
                        code.Calls(score) ? "FactionScore" : "FactionFunds"));
                }
                else if (code.Calls(reward))
                {
                    code.opcode=OpCodes.Call;
                    code.operand=AccessTools.Method(typeof(SubmarineAssists),"NativePlayerReward");
                    yield return code;
                }
                else yield return code;
            }
        }

        internal bool ReplacesNative(FactionHQ side) { return split && ReferenceEquals(attackingSide,side); }

        private static bool SplitReward(Unit victim,FactionHQ side)
        {
            var platform=SubmarineRegistry.PlatformOf(victim as Ship);
            return platform && platform.Assists!=null && platform.Assists.ReplacesNative(side);
        }

        private static void FactionScore(FactionHQ side,float score,Unit victim)
        {
            side.AddScore(SplitReward(victim,side) ? score*KillerShare : score);
        }

        private static void FactionFunds(FactionHQ side,float funds,Unit victim)
        {
            side.AddFunds(SplitReward(victim,side) ? funds*KillerShare : funds);
        }

        private static void NativePlayerReward(FactionHQ side,Player player,Unit victim,float fraction)
        {
            if (!SplitReward(victim,side)) side.ReportKillAction(player,victim,fraction);
        }

        internal static Player Operator(Unit unit)
        {
            var helm=Helm.HelmStation.Instance;
            return helm && helm.Network!=null ? helm.Network.Operator(unit) : null;
        }

        // The native method calculates actual post-armour damage before changing part health.
        // Pass its original arguments through untouched and clamp assist credit to remaining HP.
        internal static IEnumerable<CodeInstruction> DamageInstructions(IEnumerable<CodeInstruction> instructions)
        {
            var record=AccessTools.Method(typeof(Unit),"RecordDamage");
            foreach (var code in instructions)
            {
                if (code.Calls(record))
                {
                    var part=new CodeInstruction(OpCodes.Ldarg_0);
                    part.labels.AddRange(code.labels);
                    yield return part;
                    yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(SubmarineAssists),"Record"));
                }
                else yield return code;
            }
        }
        internal static void Record(Unit target,PersistentID dealer,float amount,UnitPart part)
        {
            target.RecordDamage(dealer,amount);
            var ship=target as Ship;
            if (!ship || !ship.IsServer) return;
            var boat=SubmarineRegistry.PlatformOf(ship);
            if (!boat || boat.Assists==null) return;
            Unit attacker;
            dealer.TryGetUnit(out attacker);
            Player p=TorpedoRun.ApplyingOperator;
            if (!p && attacker) p=Operator(attacker);
            PersistentUnit source;
            bool known=UnitRegistry.TryGetPersistentUnit(dealer,out source);
            if (!p && known) p=source.player;
            var side=known ? source.GetHQ() : (attacker ? attacker.NetworkHQ : (p ? p.HQ : null));
            boat.Assists.Hit(p,side,Math.Min(part.hitPoints,amount));
        }
    }
}
