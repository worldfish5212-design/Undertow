using System;
using NuclearOption.Networking;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    public enum HarborResult { Ready, Applied, NoHelm, WrongFaction, NoPort, EnemyPort, TooFast, NoChange, Unpriced, Insufficient, Changed, Busy, AlreadyApplied, LedgerError, Submerged, StationClosed }

    /// <summary>A local quote references the boat, berth, native payer and displayed inventory counts.</summary>
    public sealed class HarborOrder
    {
        internal readonly SubmarinePlatform Boat;
        internal readonly Component Facility;
        internal readonly int Slot;
        internal readonly Player Payer;
        internal readonly ushort[] Original;
        private readonly int[] desired;
        private readonly float[] prices;
        internal bool Applying, Applied;
        public int Rows { get { return desired.Length; } }
        public float Cost
        {
            get
            {
                decimal cost=0;
                for(int i=0;i<Rows;i++) if(desired[i]>Original[i] && prices[i]>=0f) cost+=(desired[i]-Original[i])*(decimal)prices[i];
                return (float)cost;
            }
        }

        internal HarborOrder(SubmarinePlatform boat,Component facility,int slot,Player payer)
        {
            Boat=boat; Facility=facility; Slot=slot; Payer=payer; Original=boat.Stores.CopyCounts();
            desired=Array.ConvertAll(Original,n=>(int)n);
            prices=new float[Rows];
            for(int i=0;i<Rows;i++) prices[i]=Price(boat.Stores.Lines[i].Model);
        }

        public int Target(int index) { return desired[index]; }
        public float UnitPrice(int index) { return prices[index]; }
        public bool SetTarget(int index,int quantity)
        {
            if(Applied || Applying || index<0 || index>=Rows || quantity<0 || quantity>Boat.Stores.Lines[index].Capacity) return false;
            desired[index]=quantity;
            return true;
        }

        internal static float FixedPrice(string model)
        {
            switch(model)
            {
                case "Poseidon": return 18f;
                case "SLB-36": return 22f;
                case "HT-533": return 2.2f;
                case "ST-533": return 2.5f;
                case "ST-533G": return 3.2f;
                case "WH-650": return 3.2f;
                case "RDT-22": return 1.9f;
                case "AShM-300T": return 2.1f;
                case "ATT-16": return 0.7f;
                case "LT-324": return AircraftStorePrices.Light;
                case "LT-324G": return AircraftStorePrices.Guided;
                case "DCB-200": return AircraftStorePrices.DepthCharge;
                case "DCB-500": return AircraftStorePrices.HeavyDepthCharge;
                case "DCB-1500": return AircraftStorePrices.SeismicDepthCharge;
                case "DCB-C6": return AircraftStorePrices.ClusterDepthCharge;
                case "DCB-N15": return AircraftStorePrices.NuclearDepthBomb;
                case "ATR-10": return .15f;
                case "SB-P": return .05f;
                case "SB-A": return .12f;
                case "SB-T": return .02f;
                case "SD-5": return .4f;
                case "NM-2": return .1f;
            }
            return -1f;
        }

        internal static float Price(string model)
        {
            float price = FixedPrice(model);
            if (price >= 0f) return price;
            // The encapsulated IRM-S2U uses the stock missile's unit purchase price.
            string native=model=="IRM-S2U"?"IRM-S2":model;
            if(GameEncyclopedia.Current==null || GameEncyclopedia.Current.weaponMounts==null) return -1f;
            foreach(var mount in GameEncyclopedia.Current.weaponMounts)
            {
                if(!mount || !mount.info || !(mount.info.costPerRound>0f)) continue;
                string name=mount.info.weaponName;
                if(string.IsNullOrEmpty(name)) continue;
                int guidanceTag=name.IndexOf('[');
                if(guidanceTag>=0) name=name.Substring(0,guidanceTag).TrimEnd((char[])null);
                if(string.Equals(name,native,StringComparison.OrdinalIgnoreCase))
                    return mount.info.costPerRound;
            }
            return -1f;
        }
    }

    public sealed partial class BoatStores
    {
        internal HarborResult Refit(HarborOrder order)
        {
            lock(gate)
            {
                if(mirror || order.Boat.Stores!=this || order.Rows!=lines.Count) return HarborResult.Changed;
                if(order.Applied) return HarborResult.AlreadyApplied;
                if(order.Applying) return HarborResult.Busy;
                bool changed=false;
                for(int i=0;i<lines.Count;i++)
                {
                    var line=lines[i];
                    int target=order.Target(i);
                    if(line.Held!=0) return HarborResult.Busy;
                    if(line.Count!=order.Original[i] || target<0 || target>line.Capacity) return HarborResult.Changed;
                    if(target>line.Count && order.UnitPrice(i)<0f) return HarborResult.Unpriced;
                    changed|=target!=line.Count;
                }
                if(!changed) return HarborResult.NoChange;
                float due=order.Cost;
                float before=order.Payer.Allocation, after=before-due;
                if(!Finite(before) || !Finite(after) || (due>0f && after>=before)) return HarborResult.LedgerError;
                if(due>0f && before<due) return HarborResult.Insufficient;
                order.Applying=true;
                try
                {
                    if(due>0f)
                    {
                        try { order.Payer.SetAllocation(after); }
                        catch(Exception ex)
                        {
                            UndertowPlugin.Log.LogWarning("Undertow harbor ledger: "+ex.Message);
                            // A native observer may have thrown after the balance was written.
                            if(order.Payer.Allocation!=after) return HarborResult.LedgerError;
                        }
                        if(order.Payer.Allocation!=after) return HarborResult.LedgerError;
                    }
                    for(int i=0;i<lines.Count;i++) lines[i].SetCount((ushort)order.Target(i));
                    order.Applied=true;
                    return HarborResult.Applied;
                }
                finally { order.Applying=false; }
            }
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
