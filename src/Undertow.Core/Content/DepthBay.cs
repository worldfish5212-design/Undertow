using System;
using UnityEngine;

namespace Undertow.Content
{
    // CargoJet1, 0.35. Keep registration independent of asynchronous asset loading.
    // Dimensions are extrema of both rendered LODs in metres, including lugs and fins.
    internal sealed class DepthBay
    {
        internal const float Width=2.54f, Length=8.94f, Height=3.20f, Floor=-.245f;
        internal const float Headroom=.048f;
        internal readonly AswMountSpec Spec;
        internal readonly int Columns, Rows, Tiers, PerTier;
        internal readonly float HalfWidth, Below, Above, HalfLength, BodyRadius, Aft, Fore, Bottom, Pitch;
        // Append only. Last two columns locate the bands clear of the lifting eyes.
        internal static readonly DepthBay[] All={
            new DepthBay("DCB-200", .224f,.224f,.240f,.755f, .224f,-.245f,.374f),
            new DepthBay("DCB-500", .186f,.186f,.206f,1.05f, .180f,-.410f,.535f),
            new DepthBay("DCB-1500",.296f,.296f,.316f,1.475f,.280f,-.510f,.725f),
            // Longitudinal ribs reach r=.215132 in LOD1, between vertex rings.
            new DepthBay("DCB-C6",  .210f,.215f,.240f,1.14f, .216f,-.390f,.540f),
            new DepthBay("DCB-N15", .262f,.262f,.274f,1.278f,.240f,-.460f,.570f)
        };

        DepthBay(string model,float width,float below,float above,float length,float radius,float aft,float fore)
        {
            HalfWidth=width; Below=below; Above=above; HalfLength=length;
            BodyRadius=radius; Aft=aft; Fore=fore;
            Columns=(int)(Width/(2*Math.Max(width,radius+.020f)+.012f));
            Rows=(int)(Length/(2*length+.025f));
            Tiers=(int)(Height/(below+above+Headroom));
            PerTier=Columns*Rows;
            Pitch=Height/Tiers;
            Bottom=Floor+below+(Pitch-below-above-Headroom)*.5f;
            int count=PerTier*Tiers;
            string id=model.Replace("-","").ToLowerInvariant();
            Spec=new AswMountSpec("UT_Air_Heavy_"+id+"_x"+count,model,count,
                model+" \u00d7"+count+(model=="DCB-N15"?" (15 kt)":""),
                TorpedoUnitFactory.DepthChargeMassKg(model),24+14*count);
        }

        internal static DepthBay Find(string model,int count)
        {
            if(count>4)foreach(var bay in All)
                if(bay.Spec.Count==count && bay.Spec.Model==model)return bay;
            return null;
        }

        internal float SeatRadius(float z)
        {
            // The DCB-200 aft band sits on the narrower part of the barrel.
            return Spec.Model=="DCB-200" && z==Aft?.210f:BodyRadius;
        }

        internal Vector3 Offset(int index)
        {
            int column=index%Columns, row=index%PerTier/Columns;
            // Opposite loads balance in pairs. Clear each entire layer before moving up.
            int x=column%2==0?column/2:Columns-1-column/2;
            int z=row%2==0?row/2:Rows-1-row/2;
            return new Vector3((x-(Columns-1)*.5f)*(Width/Columns),Bottom+Pitch*(index/PerTier),
                (z-(Rows-1)*.5f)*(Length/Rows));
        }
    }
}
