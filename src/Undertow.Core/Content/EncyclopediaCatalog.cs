using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Undertow.Boss;
using Undertow.Stores;

namespace Undertow.Content
{
    // Pure data initialization. No Unity singleton reads during splash or desktop validation.
    internal static class EncyclopediaCatalog
    {
        internal class TextEntry
        {
            internal readonly string Key, DescEn, DescZh;
            internal TextEntry(string key, string en, string zh)
            {
                Key = key; DescEn = en; DescZh = zh;
            }
        }

        internal sealed class Entry : TextEntry
        {
            internal readonly string Model, GuidanceEn, GuidanceZh;
            internal readonly float Length, Width, Height, MassKg, TopSpeedMps, RangeMetres,
                RadarSize, CameraDistance, SpawnOffset;
            internal float CostMillions { get; private set; }
            internal float BurnTimeSec { get; private set; }
            internal float YieldKg { get; private set; }

            // IRM-S2U hands off to an installed IRM-S2 after capsule separation.
            internal void BindIrm(Missile missile)
            {
                if (Model != "IRM-S2U" || !missile) return;
                var info = missile.GetWeaponInfo();
                if (info && info.costPerRound > 0) CostMillions = info.costPerRound;
                if (missile.GetTotalBurnTime() > 0) BurnTimeSec = missile.GetTotalBurnTime();
                if (missile.GetYield() > 0) YieldKg = missile.GetYield();
            }

            internal readonly bool Showcase;
            internal Entry(string model, float kg, float yield, string guidance, string guidanceZh,
                string en, string zh, float cost = 0, float burn = 0, float speed = 0, float range = 0,
                string key = null, float length = 0, float width = 0, float height = 0, float radar = 0,
                float distance = 0, float offset = 0)
                : base(key ?? TorpedoUnitFactory.KeyFor(model), en, zh)
            {
                Model = model; GuidanceEn = guidance; GuidanceZh = guidanceZh;
                MassKg = kg; YieldKg = yield; BurnTimeSec = burn;
                Showcase = key != null && key != K99BInterceptorDrone.Key;
                var body = TorpedoUnitFactory.SpecFor(model);
                Length = length;
                Width = width;
                Height = height > 0 ? height : Width;
                RadarSize = body == null ? radar : body.RadarSize;
                var card = TrackStoreCard.For(model);
                var cm = CountermeasureSpecs.For(model);
                TopSpeedMps = speed > 0 ? speed : card != null ? card.Motion.CruiseSpeed : cm != null ? cm.CruiseSpeedMps : 0;
                RangeMetres = card != null ? card.RangeMetres : cm != null ? Math.Max(cm.EffectRadiusM, cm.MaxEngageRangeM) : range;
                CostMillions = cost > 0 ? cost : HarborOrder.FixedPrice(model);
                CameraDistance = distance > 0 ? distance : Math.Max(1.50f, Length * .995f);
                SpawnOffset = offset > 0 ? offset : Math.Max(.02f, Height * .5f - .09f);
            }
        }

        // Overall LOD0 envelopes (including deployed fins) from the exported art meshes.
        // Buoys use the packed canister dimensions, shown deployed for identification.
        // SI units and millions of dollars. For non-traded rounds the price is
        // the catalog valuation. Nominal TNT equivalents do not drive combat damage.
        internal static readonly Entry[] Weapons = {
            new Entry("HT-533",1550,300,
                "Wire control with active/passive acoustic homing","线导修正，主被动声自导",
                "HT-533 is a 24 km heavyweight torpedo. Use the wire to revise its course as the contact moves. Its acoustic seeker takes over for the final approach.",
                "HT-533 重型鱼雷射程 24 公里。目标机动时可通过导线修正航向，末段由主被动声自导系统接管。",length:6.02f,width:0.62f,height:0.62f),
            new Entry("WH-650",4250,500,
                "Inertial approach followed by wake homing","惯性接近，末段尾流自导",
                "WH-650 carries a 500 kg warhead against large surface ships. Aim across the target's track so the seeker can pick up its wake and follow it to the stern.",
                "WH-650 携带 500 千克战斗部，专攻大型水面舰艇。让鱼雷横穿敌舰航迹，捕获尾流后沿尾流追击舰尾。",length:8.24f,width:0.82f,height:0.82f),
            new Entry("ST-533",2100,200,
                "Inertial straight run inside a gas cavity","惯性直航，超空泡推进",
                "ST-533 races through a gas cavity at 103 m/s. Lead a crossing target before firing. The torpedo has no acoustic seeker to correct a miss.",
                "ST-533 以每秒 103 米的速度在气泡中直航。发射前须预判目标航向，鱼雷没有声学导引头，无法自行纠偏。",length:5.47f,width:0.67f,height:0.67f),
            new Entry("ST-533G",2160,200,
                "Supercavitating run with terminal active sonar","超空泡航行，末段主动声自导",
                "ST-533G extends the fast attack envelope to 14 km. Its active seeker can correct the final run inside 800 m, but the high speed leaves little room to turn.",
                "ST-533G 将高速攻击距离延伸至 14 公里。末段主动声呐可在 800 米内修正航向，高速下转弯余地有限。",length:5.845f,width:0.68f,height:0.94f),
            new Entry("LT-324",235,45,
                "Active/passive homing with a 900 m seeker","主被动声自导，搜索距离 900 米",
                "LT-324 is a lightweight torpedo for aircraft and escort ships. Drop it near a sonar fix or map pin to search for a submerged contact at 23 m/s.",
                "LT-324 是供飞机和护航舰使用的轻型鱼雷。向声呐定位点或地图标记附近投放，入水后以每秒 23 米搜索潜艇。",length:2.666f,width:0.444f,height:0.444f),
            new Entry("LT-324G",275,45,
                "Glide delivery with 1.1 km acoustic homing","滑翔投送，声自导距离 1.1 公里",
                "LT-324G uses a wing kit for standoff delivery out to 20 km. The wings separate on entry and the torpedo searches with a longer-reaching acoustic seeker.",
                "LT-324G 依靠滑翔翼实现最远 20 公里的防区外投放。入水时脱翼，随后用增程声学导引头搜索目标。",length:2.666f,width:1.96f,height:0.478f),
            new Entry("RDT-22",780,45,
                "Ballistic loft, drogue and active sonar search","弹道抛射，减速伞入水，主动声搜",
                "RDT-22 lofts a light torpedo on a 400 to 650 m arc. A drogue brakes the payload over the contact before it enters the water and searches at 24 m/s.",
                "RDT-22 将轻型鱼雷抛至 400 至 650 米高度。载荷在目标上空开伞减速，入水后以每秒 24 米主动搜索。",length:6.3f,width:0.7432f,height:0.7432f),
            new Entry("AShM-300T",890,45,
                "Low winged flight, drogue and acoustic search","低空有翼飞行，伞降后声自导",
                "AShM-300T delivers a torpedo up to 18 km away on a low 160 to 260 m arc. The carrier sheds its payload under a drogue for an active underwater search.",
                "AShM-300T 沿 160 至 260 米的低空弹道投送鱼雷，射程 18 公里。载荷分离后伞降入水，主动搜索潜艇。",length:6.12f,width:2.04f,height:0.8213f),
            new Entry("Poseidon",12500,2e9f,
                "Autonomous deep transit and terminal sprint","自主深潜巡航，末段加速突防",
                "Poseidon carries a 2 Mt warhead up to 120 km underwater. It cruises quietly at 42 knots and accelerates to 80 knots for the last 8 km.",
                "波塞冬战略核鱼雷携带 200 万吨当量核弹头，水下航程 120 公里。以 42 节静音巡航，最后 8 公里加速至 80 节。",speed:StrategicTrajectory.PoseidonSprintMps,length:8.98f,width:1.2894f,height:1.215f),
            new Entry("SLB-36",27800,450e6f,
                "Two-stage ballistic flight with MIRV deployment","两级弹道飞行，分导式多弹头释放",
                "SLB-36 cold-launches from Warden at depths up to 35 m. Two stages lift the bus to 60-75 km to release three 150 kt warheads and three decoys.",
                "SLB-36 从守望者级潜艇冷发射，最大发射深度 35 米。两级助推后，母舱在高空释放三枚 15 万吨当量分导弹头和三枚诱饵。",burn:StrategicTrajectory.Slb36Stage1BurnSeconds+StrategicTrajectory.Slb36Stage2BurnSeconds,length:10.4f,width:1.996f,height:1.996f),
            new Entry("SLB-36/M",380,150e6f,
                "Independent ballistic re-entry to assigned aim","独立再入，飞向指定瞄准点",
                "SLB-36/M is one of three live re-entry vehicles on the SLB-36. Each follows its own aim point and carries a single 150 kt nuclear charge.",
                "SLB-36/M 是母舱搭载的三枚实弹头之一。每枚独立飞向指定瞄准点，核装药当量为 15 万吨。",cost:5,speed:StrategicTrajectory.Slb36ReentryMaxMps,length:1.65f,width:0.4759f,height:0.4759f),
            new Entry("SLB-36/E",48,0,
                "Unpowered decoy on a divergent re-entry path","无动力再入诱饵，分散飞行",
                "SLB-36/E presents a strong radar return alongside the warheads. Three unarmed decoys draw interception attempts away from the live re-entry vehicles.",
                "SLB-36/E 在弹头附近形成强雷达回波。三枚无装药诱饵分散飞行，诱使防空系统消耗拦截弹。",cost:.3f,length:1.35f,width:0.3284f,height:0.3284f),
            new Entry("NM-2",34,0,
                "Drifting acoustic jammer with a slow descent","漂浮噪声干扰，缓慢下沉",
                "NM-2 drifts clear and emits noise for 90 seconds. It draws acoustic seekers within 450 m and has no effect on wake homing.",
                "NM-2 释放后漂离并持续发声 90 秒，吸引 450 米内的声学导引头，对尾流自导无效。",length:0.862f,width:0.2628f,height:0.261f),
            new Entry("SD-5",88,0,
                "Programmed evasive course with acoustic lure","预设蛇形航线，声学诱骗",
                "SD-5 runs away from the launcher's course and weaves for 150 seconds. Its acoustic signature draws active and passive seekers within 950 m.",
                "SD-5 偏离母艇航向，蛇形机动 150 秒，以声学信号诱骗 950 米内的主被动声自导鱼雷。",length:1.44f,width:0.152f,height:0.152f),
            new Entry("TD-1",104,0,
                "Stern tow along the ship's track at 12 m depth","舰尾拖曳，沿航迹保持 12 米深度",
                "TD-1 trails on a 260 m cable for four minutes. Its acoustic lure follows the ship's turns and can draw incoming torpedoes up to 1.1 km away.",
                "TD-1 由舰尾 260 米缆绳拖曳，工作四分钟。诱饵沿舰艇航迹转弯，可吸引 1.1 公里内的来袭鱼雷。",cost:.55f,length:1.88f,width:0.236f,height:0.236f),
            new Entry("MD-6",126,0,
                "Mobile signature mimic on a weaving course","机动模拟舰艇特征，蛇形航行",
                "MD-6 imitates a moving ship for two minutes. Its 900 m lure can divert wake-homing torpedoes as well as acoustic threats.",
                "MD-6 模拟机动舰艇，持续两分钟。除声自导鱼雷外，还可诱骗 900 米内的尾流自导鱼雷。",cost:.6f,length:2.39f,width:0.414f,height:0.414f),
            new Entry("ATT-16",145,12,
                "Homing interception with an 18 m kill radius","追踪来袭鱼雷，杀伤半径 18 米",
                "ATT-16 chases an incoming torpedo at 42 m/s. Launch between 80 m and 2.5 km to give the interceptor time to turn onto the threat.",
                "ATT-16 以每秒 42 米追击来袭鱼雷。在 80 米至 2.5 公里内发射，为拦截弹留出转向时间。",length:2.06f,width:0.31f,height:0.31f),
            new Entry("ATR-10",61,20,
                "Ballistic salvo with sinking depth charges","弹道齐射，入水下沉引爆",
                "ATR-10 fires four rockets 0.22 seconds apart across a torpedo's approach. Each charge sinks at 24 m/s and covers a 24 m radius.",
                "ATR-10 沿鱼雷来袭方向以 0.22 秒间隔齐射四枚火箭。深弹入水后每秒下沉 24 米，杀伤半径 24 米。",length:1.695f,width:0.5228f,height:0.6f),

            new Entry("DCB-200",200,80,
                "Free fall with a preset depth up to 180 m","自由落体，定深引信最深 180 米",
                "DCB-200 is a light depth charge for close passes. Use the CCIP or CCRP sight to place its 55 m lethal radius over a shallow contact. It sinks at 12 m/s.",
                "DCB-200 适合近距投放。用连续计算命中点或投放点瞄准浅层目标，入水后每秒下沉 12 米，致命半径 55 米。",length:1.51f,width:0.448f,height:0.464f),
            new Entry("DCB-500",500,240,
                "Ballistic drop with a depth fuse to 260 m","弹道投放，定深引信最深 260 米",
                "DCB-500 sinks at 15 m/s and has a 95 m lethal radius. Its heavier charge can flood a submarine up to 165 m from the burst.",
                "DCB-500 重型深弹每秒下沉 15 米，致命半径 95 米。距爆心 165 米内的潜艇仍可能进水。",length:2.1f,width:0.372f,height:0.392f),
            new Entry("DCB-1500",1500,750,
                "Deep-set gravity bomb with a 380 m depth limit","重力投放，最大起爆深度 380 米",
                "DCB-1500 is a seismic depth charge for heavy aircraft. It sinks at 18 m/s and can kill within 165 m or cause flooding out to 265 m.",
                "DCB-1500 是重型飞机携带的震荡深弹，每秒下沉 18 米。致命半径 165 米，最远可使 265 米外的潜艇进水。",length:2.95f,width:0.592f,height:0.612f),
            new Entry("DCB-C6",520,480,
                "Six-way spread with staggered depth fuses","六枚子弹药散布，分层定深引爆",
                "DCB-C6 opens above the water and spreads six charges over a 130 by 55 m area. Fuses at 35, 75 and 120 m bracket an uncertain target depth.",
                "DCB-C6 在水面上方抛撒六枚深弹，覆盖 130 米乘 55 米的区域。分别在 35、75 和 120 米起爆，封锁多个深度。",length:2.28f,width:0.42f,height:0.4548f),
            new Entry("DCB-N15",850,15e6f,
                "Depth fuse with an eight-second escape delay","定深引信，入水后延时八秒解保",
                "DCB-N15 is a 15 kt nuclear depth bomb available at tactical escalation. It arms at least eight seconds after water entry. Clear the 1.1 km lethal radius.",
                "DCB-N15 战术核深弹当量 1.5 万吨，达到战术核门槛后解锁。入水至少八秒后解除保险，投放后须飞离 1.1 公里致命区。",length:2.555f,width:0.524f,height:0.536f),
            new Entry("EO Interceptor",460,15,
                "Ship updates and terminal electro-optical lock","舰载数据修正，末段光电锁定",
                "K-99B launches the EO Interceptor from twin catapults. The drone cruises at 260 m/s, acquires aircraft optically inside 12 km and dashes at 340 m/s for a proximity burst.",
                "K-99B 通过双弹射器放飞光电拦截无人机。无人机以每秒 260 米巡航，在 12 公里内光电锁定目标，加速至每秒 340 米近炸拦截。",
                cost:1.8f,burn:245,speed:K99BInterceptorDrone.Dash,range:50000,key:K99BInterceptorDrone.Key,length:6.2f,width:4.60f,height:1.456f,radar:.7f,distance:6.25f,offset:.70f),
            new Entry("K99B-AP",1850,0,
                "Fire-control solution for a kinetic penetrator","火控解算，动能穿甲直击",
                "K99B-AP leaves the 82 m folding railgun at 3,900 m/s. Its metal jet pierces warships and hardened bunkers. Air defence cannot intercept it. K-99B carries 40 rounds.",
                "K99B-AP 由 82 米折叠轨道炮以每秒 3900 米发射，金属射流贯穿军舰和加固掩体。防空系统无法拦截，备弹 40 发。",
                cost:.9f,speed:K99BShell.Velocity(Round.AP),range:K99BRailgun.Range,key:"UT_K99B_Shell_AP",length:3.4f,width:.6f),
            new Entry("K99B-FLAK",1400,120,
                "Predicted intercept with a proximity airburst","预测交会点，近炸空爆破片杀伤",
                "K99B-FLAK reaches 6,000 m/s to intercept bombers at altitude. A proximity burst scatters fragments across a 220 m radius. The railgun carries 20 rounds.",
                "K99B-FLAK 以每秒 6000 米拦截高空轰炸机。近炸引信触发空爆，破片杀伤半径 220 米，备弹 20 发。",
                cost:1.2f,speed:K99BShell.Velocity(Round.FLAK),range:K99BRailgun.Range,key:"UT_K99B_Shell_FLAK",length:3.4f,width:.6f),
            new Entry("K99B-NUC",1600,K99BRailgun.Yield*1e6f,
                "Ballistic railgun shot to a designated point","轨道炮弹道解算，打击指定位置",
                "K99B-NUC is a 50 kt round for the 82 m folding railgun. It travels at 3,100 m/s and cannot be intercepted. The 20-round magazine unlocks at the tactical nuclear threshold.",
                "K99B-NUC 是 82 米折叠轨道炮的 5 万吨当量核炮弹。初速每秒 3100 米，无法拦截。达到战术核门槛后解锁，备弹 20 发。",
                cost:8,speed:K99BShell.Velocity(Round.NUC),range:K99BRailgun.Range,key:"UT_K99B_Shell_NUC",length:3.4f,width:.6f),
            new Entry("IRM-S2U",185,7,
                "Encapsulated ascent and infrared air intercept","密封筒上浮，出水后红外自导",
                "IRM-S2U rises from a submarine tube in a sealed capsule. After surfacing it launches an infrared missile against ASW helicopters and patrol aircraft within 6 km.",
                "IRM-S2U 从潜艇鱼雷管发射，密封筒上浮出水后发射红外导弹，打击 6 公里内的反潜直升机和巡逻机。",
                cost:.18f,burn:2,key:"UT_Sub_IRMS2U",length:3f,width:.4176f,height:.4331f),
            new Entry("SB-P",Acoustics.BuoyPacks.BuoyMassKg,0,
                "Passive directional hydrophone, selectable depth","被动定向监听，可选水听器深度",
                "SB-P listens without transmitting. Set the hydrophone to 25, 75, 150 or 300 m and cross bearings from several buoys to locate a submarine covertly.",
                "SB-P 定向声呐浮标只听不发。可将水听器设在 25、75、150 或 300 米深处，交叉多枚浮标的方位线隐蔽定位潜艇。",
                key:"UT_Buoy_SBP",length:1.05f,width:.124f,distance:3.35f,offset:1.04f),
            new Entry("SB-A",Acoustics.BuoyPacks.BuoyMassKg,0,
                "Commanded active sonar at a selected depth","遥控主动声呐，可选探测深度",
                "SB-A measures range and bearing by echo. Select 25, 75, 150 or 300 m and toggle active pings remotely on the M map. Transmissions can alert the contact.",
                "SB-A 主动声呐浮标通过回波测距测向。可选 25、75、150 或 300 米深度，按 M 打开地图遥控启停发射。主动探测可能惊动目标。",
                key:"UT_Buoy_SBA",length:1.05f,width:.124f,distance:3.35f,offset:1.04f),
            new Entry("SB-T",Acoustics.BuoyPacks.BuoyMassKg,0,
                "Expendable temperature probe in free descent","一次性自由下沉测温探头",
                "SB-T samples temperature as it descends. Use the thermocline profile to place hydrophones above or below the layer where refraction can conceal a contact.",
                "SB-T 投弃式温深探头在下沉中测温。根据温跃层剖面选择水听器深度，减少声线折射造成的探测盲区。",
                key:"UT_Buoy_SBT",length:1.05f,width:.124f,distance:3.35f,offset:1.04f)
        };
        internal const string FortressDescription =
            "K-99B switches between stealth dives and surface fortress mode. Its 82 m folding spine railgun fires AP, FLAK or 50 kt nuclear rounds to 200 km. A 352-cell SAM battery (R9, NL98, SAM_IR1), CIWS, lasers, RAM and twin EO Interceptor catapults guard the airspace. Torpedoes and an acoustic denial pulse cover the depths.";
        internal static readonly TextEntry[] Platforms = {
            new TextEntry("UT_K99B",FortressDescription,
                "K-99B 可在隐蔽潜航与水面要塞模式间切换。82 米折叠脊背轨道炮可向 200 公里内发射穿甲弹、空爆弹或 5 万吨核弹。352 单元分层防空导弹（R9、NL98、SAM_IR1）、近防炮、激光、RAM 和双光电无人机弹射器负责防空，鱼雷与声学拒止脉冲负责水下防御。"),
            new TextEntry("UT_Murmur","Murmur uses air-independent propulsion to stalk contacts quietly. Six tubes carry heavyweight and supercavitating torpedoes. RDT-22 rockets strike distant sonar fixes and AGM-99s launch vertically.",
                "低语级采用不依赖空气的推进系统，擅长静默伏击。六具发射管可发射重型和超空泡鱼雷，另有 RDT-22 火箭助飞鱼雷和垂直发射的 AGM-99。"),
            new TextEntry("UT_Scylla","Scylla is a diesel-electric attack boat with six tubes and a vertical missile battery. It can engage ships with AShM-300 missiles or deliver a light torpedo by air with the winged AShM-300T.",
                "斯库拉级柴电攻击潜艇设六具鱼雷管及垂直发射系统，可用 AShM-300 打击水面舰艇，也可用有翼的 AShM-300T 远程投送轻型鱼雷。"),
            new TextEntry("UT_Warden","Warden pairs a quiet nuclear pump-jet with a faceted hull and a powerful sonar suite. Four tubes and twelve forward AGM-99 cells support escort patrols. Aft banks can carry SLB-36 missiles.",
                "守望者级核潜艇以安静的泵喷推进、多面体艇体和先进声呐执行护航巡逻。配有四具鱼雷管和十二个前部 AGM-99 发射单元，尾部可选装 SLB-36。"),
            new TextEntry("UT_Maelstrom","Maelstrom is a deep-diving nuclear strike submarine with twin pump-jets. Its eight tubes include two for WH-650 wake homers. Twelve vertical missiles and an optional Poseidon bay give it long reach.",
                "大漩涡级采用双泵喷推进，擅长深潜突击。八具鱼雷管中有两具可发射 WH-650 尾流自导鱼雷，另有十二个垂发单元和可选的波塞冬战略鱼雷舱。"),
            new TextEntry("UT_Fathom","The BDF Fathom frigate carries one SH-52 Angler to extend its sonar search. It can loft RDT-22 torpedoes beyond the screen and defend the convoy with ATT-16 interceptors and towed decoys.",
                "BDF 深测级反潜护卫舰搭载一架 SH-52，扩展声呐搜索范围。可用 RDT-22 远程攻击潜艇，以 ATT-16 和拖曳诱饵保护编队。"),
            new TextEntry("UT_DynamoS","The PALA Dynamo-S destroyer supports two SH-52 Anglers. Winged torpedo carriers attack distant contacts while ATT-16 interceptors and four-round ATR-10 salvos protect the ship at close range.",
                "PALA 动力 S 级反潜驱逐舰可搭载两架 SH-52。有翼火箭助飞鱼雷攻击远处目标，ATT-16 和四发齐射的 ATR-10 负责近程拦截。"),
            new TextEntry("UT_Angler","SH-52 Angler is a shipborne ASW helicopter. Hover to lower the dipping sonar, lay sonobuoys across a suspected route and attack a confirmed contact with light torpedoes or depth charges.",
                "SH-52 琵琶鱼舰载反潜直升机可悬停投放吊放声呐，在潜艇可能经过的航线上布设浮标，并以轻型鱼雷或深弹攻击确认的目标。"),
            new TextEntry("UT_Skua","Skua MR-7 is a fixed-wing maritime patrol aircraft. Surface radar and sonobuoy fields cover wide search areas. Its weapons bay carries torpedoes and depth charges for repeated attacks.",
                "贼鸥 MR-7 固定翼海上巡逻机以对海雷达和声呐浮标阵列执行大范围搜索，弹舱可携带鱼雷和深弹连续攻击潜艇。"),
            new TextEntry("UT_Greycape","Greycape is a coastal submarine service base with three berths. Approach slowly to replenish stores and service a boat. Place the berths facing open water.",
                "灰岬潜艇基地设三个泊位。低速靠泊可补充弹药并接受维护。部署时应让泊位朝向开阔水域。"),
            new TextEntry("UT_VlfStation","This VLF station broadcasts friendly tracks one way out to 180 km. Submarines can receive at 40 m on the hull or 80 m with a towed wire. A reply requires a communications mast.",
                "甚低频通信站可在 180 公里内单向广播友军态势。艇体天线接收深度为 40 米，拖线天线为 80 米。回传信息须升起通信桅杆。"),
            new TextEntry("UT_ArrayTerminal","The seabed array terminal links three passive hydrophones 5.5 km offshore, spaced 4 km apart. It feeds bearings into the shared picture. Damage cuts out nodes and shortens detection range.",
                "海底阵列终端连接离岸 5.5 公里、间隔 4 公里的三个被动水听器，将方位信息汇入共享态势图。受损会使节点离线并缩短探测距离。")
        };
        internal static readonly Dictionary<string,Entry> ByModel = Weapons.ToDictionary(x=>x.Model);
        internal static readonly Dictionary<string,Entry> ByKey = Weapons.ToDictionary(x=>x.Key);
        static readonly Dictionary<string,TextEntry> Units = Platforms.ToDictionary(x=>x.Key);

        internal static string PlatformDescription(string key, string fallback)
        {
            TextEntry platform;
            return Units.TryGetValue(key,out platform) ? platform.DescEn : fallback;
        }


        internal static void Freeze(Missile body)
        {
            var rb = body.GetComponent<Rigidbody>();
            rb.useGravity = false;
            rb.detectCollisions = false;
            rb.isKinematic = true;
        }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(EncyclopediaBrowser),"DisplayUnitInfo"),
                new HarmonyMethod(typeof(EncyclopediaCatalog),"UseStockCard"),
                new HarmonyMethod(typeof(EncyclopediaCatalog),"DisplayCard"));
            harmony.Patch(AccessTools.Method(typeof(EncyclopediaBrowser),"UpdateWeaponDisplay"),
                postfix:new HarmonyMethod(typeof(EncyclopediaCatalog),"DisplayWeapons"));
        }

        // Stock DisplayUnitInfo dereferences MissileSeeker even on a stripped body.
        // The stock guidance label occupies the left end of the value rect.
        // Reserve that space for multi-line guidance, restoring the stock style on navigation.
        static TMP_Text formatted;
        static Vector4 margin;
        static float size;
        static bool UseStockCard(UnitDefinition definition)
        {
            if (formatted)
            {
                formatted.margin = margin;
                formatted.fontSize = size;
                formatted = null;
            }
            return !(definition is MissileDefinition) || definition.jsonKey == null || !ByKey.ContainsKey(definition.jsonKey);
        }
        static T Field<T>(object owner,string name)
        {
            return (T)AccessTools.Field(owner.GetType(),name).GetValue(owner);
        }
        static void DisplayCard(EncyclopediaBrowser __instance, UnitDefinition definition)
        {
            Entry e;
            TextEntry text;
            string key = definition.jsonKey;
            if (key == null) return;
            if (ByKey.TryGetValue(key,out e)) text = e;
            else if (!Units.TryGetValue(key,out text)) return;
            bool zh = Helm.HelmSettings.Chinese();
            if (zh) UndertowCampaignMissions.EnsureChineseFont();
            var b = __instance;
            Field<TMP_Text>(b,"unitDescription").text = zh ? text.DescZh : text.DescEn;
            if (e != null)
            {
                // CameraEncyclopediaState uses the live unit's radius, not the browser's targetDistance.
                b.GetSpawnedUnit().maxRadius = e.CameraDistance / 2.6f;
                foreach (string panel in new[]{"emptyWeight","stallSpeed","maneuverability","deltaV"})
                    Field<GameObject>(b,panel+"Panel").SetActive(false);
                Field<TMP_Text>(b,"cost").text = UnitConverter.ValueReading(e.CostMillions);
                Field<TMP_Text>(b,"length").text = UnitConverter.DimensionReading(e.Length);
                Field<TMP_Text>(b,"width").text = UnitConverter.DimensionReading(e.Width);
                Field<TMP_Text>(b,"height").text = UnitConverter.DimensionReading(e.Height);
                Stat(b,"mass",UnitConverter.WeightReading(e.MassKg));
                Stat(b,"rcs",e.RadarSize.ToString("0.##"));
                var guide = Field<TMP_Text>(b,"guidance");
                formatted = guide;
                margin = guide.margin;
                size = guide.fontSize;
                guide.margin = new Vector4(105,0,0,0);
                guide.fontSize = 17;
                Stat(b,"guidance",zh ? e.GuidanceZh : e.GuidanceEn);
                while (guide.fontSize > 13 && guide.preferredHeight > 45) guide.fontSize--;
                Stat(b,"topSpeed",e.TopSpeedMps > 0 ? UnitConverter.SpeedReading(e.TopSpeedMps) : null);
                Stat(b,"range",e.RangeMetres > 0 ? UnitConverter.DistanceReading(e.RangeMetres) : null);
                Stat(b,"burnTime",e.BurnTimeSec > 0 ? e.BurnTimeSec.ToString("0")+"s" : null);
                Stat(b,"yield",e.YieldKg > 0 ? UnitConverter.YieldReading(e.YieldKg)+" TNT" : null);
            }
            else if (definition is ShipDefinition)
            {
                var sub = Platform.SubmarineSpecs.Find(key);
                if (sub != null)
                {
                    // Our shipInfo stores m/s. Stock ship cards assume km/h.
                    Stat(b,"topSpeed",UnitConverter.SpeedReading(sub.MaxSubmergedKnots * Platform.SubmarineSpecs.KnotsToMps));
                    if (key == K99BManifest.Key) b.GetSpawnedUnit().maxRadius = definition.length * .40f;
                }
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(Field<RectTransform>(b,"descriptionPanel"));
        }

        static void Stat(EncyclopediaBrowser browser,string field,string value)
        {
            Field<GameObject>(browser,field+"Panel").SetActive(value != null);
            Field<TMP_Text>(browser,field).text = value ?? "";
        }

        // Railgun, VLS, close defence, drones/pulse, torpedoes, decoys.
        static readonly int[] FortressRows = { 3, 3, 3, 2, 3, 4 };
        static void DisplayWeapons(EncyclopediaBrowser __instance, Unit unit)
        {
            if (!(unit is Ship) || !unit.definition) return;
            string key = unit.definition.jsonKey;
            if (key == null || !Units.ContainsKey(key)) return;
            var rows = Field<Array>(__instance,"weaponStationDisplays");
            int start = Field<List<WeaponInfo>>(__instance,"weaponInfoToShow").Count;
            int free = rows.Length-start;
            if (free <= 0) return;
            var lines = new List<KeyValuePair<string,int>>();
            Action<string,int> add = (name,count)=>lines.Add(new KeyValuePair<string,int>(name,count));
            var surface = SurfaceClass.Find(key);
            if (surface != null)
            {
                foreach (var line in surface.Equipment) add(line.Model,line.Count);
            }
            else
            {
                if (key == K99BManifest.Key)
                {
                    add("82 m AP",K99BRailgun.APCapacity);
                    add("FLAK",K99BRailgun.Load);
                    add("NUC",K99BRailgun.Load);
                    add("R9",128); add("NL98",128); add("SAM_IR1",96);
                    add("CIWS",4); add("Laser",4); add("RAM",42);
                    add("EO Interceptor",16); add("Pulse",1);
                }
                var boat = unit.GetComponent<Platform.SubmarinePlatform>();
                if (boat)
                {
                    var bay = boat.PayloadBay ?? StrategicPayloadBay.ForBoat(boat);
                    if (bay != null && bay.ConfiguredCapacity > 0) add(bay.Model,bay.ConfiguredCapacity);
                }
                foreach (var line in BoatStores.ForClass(key).Lines) add(line.Model,line.Count);
            }
            Field<GameObject>(__instance,"weaponPanel").SetActive(true);
            // Fold adjacent stores together when the stock prefab has fewer rows.
            int i = 0;
            for (int slot=start; i<lines.Count && slot<rows.Length; slot++)
            {
                int remaining = rows.Length-slot;
                int n = (lines.Count-i+remaining-1)/remaining;
                // Keep the artillery, SAM, point defence and drone rows together.
                if (key == K99BManifest.Key && free == FortressRows.Length && lines.Count == FortressRows.Sum()) n = FortressRows[slot-start];
                object row = rows.GetValue(slot);
                var group = lines.Skip(i).Take(n).ToArray();
                Field<GameObject>(row,"panel").SetActive(true);
                var label = Field<TMP_Text>(row,"nameText");
                var ammo = Field<TMP_Text>(row,"ammoText");
                var names = group.Select(x=>x.Key).ToArray();
                ammo.text = "x "+string.Join("/",group.Select(x=>x.Value.ToString()).ToArray());
                label.text = string.Join(" / ",names);
                if (label.preferredWidth+ammo.preferredWidth+14 > label.rectTransform.rect.width)
                    label.text = string.Join("/",names);
                i += n;
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(Field<RectTransform>(__instance,"descriptionPanel"));
        }
    }

    // A render-only component. No launcher, targeting, buoy roster or flight controller.
    internal sealed class EncyclopediaShowcase : MonoBehaviour
    {
        bool shell;
        void Start()
        {
            var missile = GetComponent<Missile>();
            EncyclopediaCatalog.Freeze(missile);
            if (GameManager.gameState != GameState.Encyclopedia) return;
            string model = missile.definition.unitName;
            if (model.StartsWith("K99B-",StringComparison.Ordinal))
            {
                K99BGlbLoader.AttachShell(gameObject,(Round)Enum.Parse(typeof(Round),model.Substring(5)));
                shell = true;
            }
            else if (model == "IRM-S2U")
            {
                var visual = Instantiate(StoreDrill.VisualPrefab(model),transform,false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                foreach (var c in visual.GetComponentsInChildren<Collider>(true)) c.enabled=false;
                foreach (var group in visual.GetComponentsInChildren<LODGroup>(true)) group.ForceLOD(0);
                visual.SetActive(true);
            }
            else SonobuoyVisual.Preview(transform,model=="SB-A");
        }
        void OnDestroy()
        {
            if (shell) K99BGlbLoader.ReleaseShell();
        }
    }
}
