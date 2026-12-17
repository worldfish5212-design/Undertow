using UnityEngine;

namespace Undertow.Platform
{
    internal struct MastHatchState
    {
        internal const float SwingSeconds = .45f, Clearance = .85f;
        internal float DoorAngle, MastRise;

        internal void Step(float commanded, float dt, float travel)
        {
            if (!(dt > 0f)) return;
            travel = System.Math.Max(.1f, travel);
            if (commanded > .01f)
            {
                float wait = System.Math.Max(0f, Clearance - DoorAngle) * SwingSeconds;
                DoorAngle = System.Math.Min(1f, DoorAngle + dt / SwingSeconds);
                if (DoorAngle >= Clearance)
                    MastRise = System.Math.Min(1f, MastRise + System.Math.Max(0f, dt - wait) / travel);
            }
            else
            {
                float wait = System.Math.Max(0f, MastRise - .02f) * travel;
                MastRise = System.Math.Max(0f, MastRise - dt / travel);
                if (MastRise <= .02f)
                    DoorAngle = System.Math.Max(0f, DoorAngle - System.Math.Max(0f, dt - wait) / SwingSeconds);
            }
        }
    }

    public enum MastKind
    {
        Periscope = 0,
        Esm = 1,
        Comms = 2,
        Snorkel = 3,
        Radar = 4
    }

    /// <summary>
    /// The masts of one boat (design 10.1): periscope, ESM, communications, snorkel (conventional boats) and radar.
    /// Each takes 5 s to raise or lower. A raised mast is torn off when the boat goes faster than 10 knots.
    /// A mast only does its job, and only shows, while its head is out of the water: at periscope depth or shallower.
    /// </summary>
    public class MastSet
    {
        public const int Count = 5;

        private readonly SubmarineSpec spec;
        internal readonly MastHatchState[] Hatches = new MastHatchState[Count];     // 0 = housed, 1 = fully raised
        private readonly bool[] ordered = new bool[Count];
        private readonly bool[] damaged = new bool[Count];
        private readonly float[] overspeed = new float[Count];

        readonly bool roof;
        internal Transform[] RoofHeads;
        bool clear=true, supported=true;
        internal void SetRoof(float frame,bool alive)
        {
            clear=frame>=99.5f;
            supported=alive;
            if(!alive) LowerAll();
        }
        internal bool NeedsSail
        {
            get
            {
                for(int i=0;i<Count;i++)
                    if(i!=(int)MastKind.Snorkel && (ordered[i] || Hatches[i].MastRise>0f)) return true;
                return false;
            }
        }

        public MastSet(SubmarineSpec spec)
        {
            this.spec = spec;
            roof=spec.Key==Boss.K99BManifest.Key;
            clear=!roof;
        }

        public bool Fitted(MastKind mast)
        {
            return mast != MastKind.Snorkel || !spec.Nuclear;
        }

        public float Position(MastKind mast)
        {
            return Hatches[(int)mast].MastRise;
        }

        public bool Ordered(MastKind mast)
        {
            return ordered[(int)mast];
        }

        public bool Damaged(MastKind mast)
        {
            return damaged[(int)mast];
        }

        public bool Raised(MastKind mast)
        {
            return clear && supported && Hatches[(int)mast].MastRise > 0.98f && !damaged[(int)mast];
        }

        /// <summary>Orders a mast up or down. A damaged mast, or one the class does not have, stays where it is.</summary>
        public void Order(MastKind mast, bool raise)
        {
            int i = (int)mast;
            if (!Fitted(mast) || damaged[i]) return;
            ordered[i] = raise;
        }

        public void Toggle(MastKind mast)
        {
            Order(mast, !ordered[(int)mast]);
        }

        public void LowerAll()
        {
            for (int i = 0; i < Count; i++) ordered[i] = false;
        }

        internal bool AllDown
        {
            get
            {
                for(int i=0;i<Count;i++) if(Hatches[i].MastRise>0f) return false;
                return true;
            }
        }

        public bool AnyUp
        {
            get
            {
                for (int i = 0; i < Count; i++)
                    if (Hatches[i].MastRise > 0.02f) return true;
                return false;
            }
        }

        /// <summary>The mast is up, whole, and its head is above the surface at this keel depth.</summary>
        public bool Exposed(MastKind mast, float keelDepth)
        {
            if(!Raised(mast)) return false;
            if(roof && RoofHeads!=null)
            {
                var tip=RoofHeads[(int)mast];
                return tip && tip.position.y>Datum.LocalSeaY;
            }
            return keelDepth <= spec.PeriscopeDepth + spec.MastHeadMargin;
        }

        internal bool DetectorExposed(bool radar,bool surfaced,float keelDepth)
        {
            return (!radar && surfaced) || Exposed(radar ? MastKind.Radar : MastKind.Periscope,keelDepth);
        }

        public bool AnyExposed(float keelDepth)
        {
            for (int i = 0; i < Count; i++)
                if (Exposed((MastKind)i, keelDepth)) return true;
            return false;
        }

        public void Tick(float dt, float knots)
        {
            for (int i = 0; i < Count; i++)
            {
                if(roof && !clear)
                {
                    Hatches[i]=default(MastHatchState);
                    continue;
                }
                if (damaged[i] && !roof) continue;
                Hatches[i].Step(ordered[i] && supported && !damaged[i] ? 1f : 0f, dt, spec.MastTravelSeconds);
                // more than a few seconds too fast with the mast out, and the flow bends it
                if (Hatches[i].MastRise > 0.2f && Mathf.Abs(knots) > spec.MastMaxKnots) overspeed[i] += dt;
                else overspeed[i] = Mathf.Max(0f, overspeed[i] - dt);
                if (overspeed[i] > 3f)
                {
                    damaged[i] = true;
                    ordered[i] = false;
                }
            }
        }
    }
}
