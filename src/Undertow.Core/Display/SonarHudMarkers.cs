using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Undertow.Acoustics;
using Undertow.Platform;
using Undertow.Tracks;
using UnityEngine;

namespace Undertow.Display
{
    /// <summary>
    /// Core 0.0.32: hostile submarines held by the side's sonar stand on the pilot's 3D HUD like radar contacts, and can
    /// be locked with the native Select key (T) and let go with Cancel (C) - on any aircraft, an ASW one or a stock
    /// fighter, attacker, helicopter or bomber.
    ///
    /// Sensor-honest: the marker stands on the sonar picture's fix projected onto the sea surface (y = 0), never on the
    /// boat; its label never names a class the sonar has not identified; it goes when the sonar loses the boat. The stock
    /// HQ never learns of it: the only changes are scoped to the HUD's own calls (marker placement and visibility, the
    /// locked-target box, the bomb sight's CCRP averaging), through <see cref="SonarKnownPositionScope"/>. Radars,
    /// optics, turrets, SAMs, guns and every AI planner stay as blind as <see cref="StockTargeting"/> keeps them.
    /// </summary>
    public sealed class SonarHudMarkers : MonoBehaviour
    {
        /// <summary>A sonar track stands on the HUD only while its error ellipse's semi-major axis is within this, m.</summary>
        public const float MaxHudMarkerSemiMajorM = 4500f;
        /// <summary>The paint (hold T) reach around the target designator, screen px (as the stock TargetSelect).</summary>
        internal const float PaintRadiusPx = 100f;

        /// <summary>
        /// While above zero, FactionHQ.TryGetKnownPosition / IsTargetPositionAccurate answer for a sonar-held boat from the
        /// sonar fix. Raised only inside the HUD's own calls (Prefix), lowered in a Finalizer so an exception never leaks it.
        /// </summary>
        internal static int SonarKnownPositionScope;

        public static int CreatedMarkers { get; private set; }
        public static int RemovedMarkers { get; private set; }
        public static int SonarHudLocks { get; private set; }
        public static int CcrpSonarScopes { get; private set; }

        internal struct PositionPatchState
        {
            public bool Active;
            public bool PrevOutdated;
        }

        private static readonly List<Unit> managedSonarUnits = new List<Unit>();
        private static readonly List<Unit> activeScratch = new List<Unit>();
        private static FieldInfo mapIcons;
        private static bool syncingLock, installed, warned;
        private static Unit lastCountedLock;
        private Aircraft lastAircraft;
        private float nextTick;

        // ---------------------------------------------------------------- pure rules (no engine calls; tested offline)

        /// <summary>
        /// Pure: a sonar track good enough to stand on the 3D HUD - live, not friendly, a finite place, a real estimate
        /// (area, cross fix, fix, motion analysis or link - never a bare bearing wedge), an ellipse no longer than
        /// <see cref="MaxHudMarkerSemiMajorM"/>, and a possible / probable / confirmed submarine or not yet classified.
        /// </summary>
        public static bool QualifiesForHudMarker(Track t)
        {
            return t != null && !t.Empty && !t.Dropped && !t.Coasting && t.Iff != TrackIff.Friendly &&
                   !double.IsNaN(t.X) && !double.IsNaN(t.Z) && !double.IsInfinity(t.X) && !double.IsInfinity(t.Z) &&
                   t.Solution != TrackSolution.Wedge && t.SemiMajor <= MaxHudMarkerSemiMajorM &&
                   (TacticalMapSonarLayer.IsSubmarineTrack(t) || t.Class == TrackClass.Unknown);
        }

        /// <summary>Pure: where a sonar track's marker stands - its fix on the sea surface (y = 0), never the boat's depth.</summary>
        public static Vector3 SonarSurfacePosition(Track t)
        {
            return new Vector3((float)t.X, 0f, (float)t.Z);
        }

        /// <summary>
        /// Pure: the locked-target box of a sonar-only submarine: its track label and what the sonar has identified (else
        /// "SUB"), the solution quality (or CST while coasting), the distance - never the boat's real class code.
        /// </summary>
        public static string FormatSonarHudTargetInfo(Track t, string distanceText)
        {
            string name = !string.IsNullOrEmpty(t.IdentifiedName) ? Content.UndertowCampaignMissions.TrackName(t) : "SUB";
            return t.Label + " " + name + "\n" + (t.Coasting ? "SONAR CST" : ("SONAR " + Math.Round(t.SolutionPct) + "%")) + "\n" + distanceText;
        }

        /// <summary>Pure policy: only the local player's own aircraft, only on a live sonar fix, never on a torpedo body.</summary>
        public static bool ShouldAllowPlayerSonarLock(bool isLocalPlayerAircraft, bool hasLiveSonarFix, bool isSubmergedOrdnance)
        {
            return isLocalPlayerAircraft && hasLiveSonarFix && !isSubmergedOrdnance;
        }

        // ---------------------------------------------------------------- the patches

        internal static void Install(Harmony harmony)
        {
            if (installed || harmony == null) return;
            mapIcons = AccessTools.Field(typeof(DynamicMap), "iconLookup");
            Type self = typeof(SonarHudMarkers);
            harmony.Patch(AccessTools.Method(typeof(FactionHQ), "TryGetKnownPosition"), postfix: new HarmonyMethod(self, "KnownPosition_Postfix"));
            harmony.Patch(AccessTools.Method(typeof(FactionHQ), "IsTargetPositionAccurate"), postfix: new HarmonyMethod(self, "PositionAccurate_Postfix"));
            harmony.Patch(AccessTools.Method(typeof(CombatHUD),"UpdateMarkers"),prefix:new HarmonyMethod(self,"PruneBeforeUpdate"));
            harmony.Patch(AccessTools.Method(typeof(TargetScreenUI),"LateUpdate"),prefix:new HarmonyMethod(self,"Scope_Prefix"),
                postfix:new HarmonyMethod(self,"CullBoxes"),finalizer:new HarmonyMethod(self,"Scope_Finalizer"));
            harmony.Patch(AccessTools.Method(typeof(HUDUnitMarker), "UpdatePosition"), prefix: new HarmonyMethod(self, "MarkerPosition_Prefix"),
                finalizer: new HarmonyMethod(self, "MarkerPosition_Finalizer"));
            harmony.Patch(AccessTools.Method(typeof(HUDUnitMarker), "UpdateVisibility"), prefix: new HarmonyMethod(self, "Scope_Prefix"),
                finalizer: new HarmonyMethod(self, "Scope_Finalizer"));
            harmony.Patch(AccessTools.Method(typeof(CombatHUD), "ShowTargetInfo"), prefix: new HarmonyMethod(self, "Scope_Prefix"),
                postfix: new HarmonyMethod(self, "TargetInfo_Postfix"), finalizer: new HarmonyMethod(self, "Scope_Finalizer"));
            harmony.Patch(AccessTools.Method(typeof(HUDBombingState), "UpdateWeaponDisplay"), prefix: new HarmonyMethod(self, "BombSight_Prefix"),
                finalizer: new HarmonyMethod(self, "Scope_Finalizer"));
            harmony.Patch(AccessTools.Method(typeof(CombatHUD), "TargetSelect"), postfix: new HarmonyMethod(self, "TargetSelect_Postfix"));
            harmony.Patch(AccessTools.Method(typeof(CombatHUD), "SelectUnit"), postfix: new HarmonyMethod(self, "SelectUnit_Postfix"));
            harmony.Patch(AccessTools.Method(typeof(CombatHUD), "DeSelectUnit"), postfix: new HarmonyMethod(self, "DeSelectUnit_Postfix"));
            harmony.Patch(AccessTools.Method(typeof(CombatHUD), "DeselectAll"), prefix: new HarmonyMethod(self, "DeselectAll_Prefix"),
                postfix: new HarmonyMethod(self, "DeselectAll_Postfix"));
            harmony.Patch(AccessTools.Method(typeof(CombatHUD), "DeselectLast"), prefix: new HarmonyMethod(self, "DeselectLast_Prefix"),
                postfix: new HarmonyMethod(self, "DeselectLast_Postfix"));
            // a sonar-only boat has no stock map icon: selecting / deselecting its HUD marker must not log "No icon found"
            if (mapIcons != null)
            {
                harmony.Patch(AccessTools.Method(typeof(DynamicMap), "SelectIcon", new[] { typeof(Unit) }), prefix: new HarmonyMethod(self, "MapIcon_Prefix"));
                harmony.Patch(AccessTools.Method(typeof(DynamicMap), "DeselectIcon", new[] { typeof(Unit) }), prefix: new HarmonyMethod(self, "MapIcon_Prefix"));
            }
            installed = true;
        }

        private static void Failed(Exception ex)
        {
            if (warned) return;
            warned = true;
            if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow: sonar HUD markers hook failed (stock behaviour kept): " + ex);
        }

        // ---------------------------------------------------------------- what the side's sonar holds

        private static bool Tracked(FactionHQ hq, Unit unit)
        {
            return hq.trackingDatabase != null && hq.trackingDatabase.ContainsKey(unit.persistentID);
        }

        /// <summary>A hostile registered boat the side's stock picture does not hold (below its stock depth, or unseen).</summary>
        internal static bool HiddenFromStock(FactionHQ hq, Unit unit)
        {
            if (hq == null || !unit || unit.disabled || unit.NetworkHQ == hq) return false;
            Ship ship = unit as Ship;
            if (ship == null || SubmarineRegistry.PlatformOf(ship) == null) return false;
            return StockTargeting.IsHiddenSubmarine(unit) || !Tracked(hq, unit);
        }

        /// <summary>The side's sonar fix on a boat its stock picture does not hold; false otherwise.</summary>
        internal static bool TryGetSonarFix(FactionHQ hq, Unit unit, out Track track)
        {
            track = null;
            AcousticDriver d = AcousticDriver.Instance;
            return d != null && HiddenFromStock(hq, unit) && d.TryGetSonarFixForUnit(hq, unit, out track);
        }

        /// <summary>Where the side's sonar puts a boat its stock picture does not hold: on the sea surface, global.</summary>
        internal static bool TryGetSonarSurfacePosition(FactionHQ hq, Unit unit, out GlobalPosition position)
        {
            position = default(GlobalPosition);
            Track track;
            if (!TryGetSonarFix(hq, unit, out track)) return false;
            Vector3 p = SonarSurfacePosition(track);
            position = new GlobalPosition(p.x, 0f, p.z);
            return true;
        }

        /// <summary>A HUD marker of a boat the stock picture does not hold: it must never be placed from the boat itself.</summary>
        private static bool IsSonarOnlyMarker(HUDUnitMarker marker, FactionHQ hq)
        {
            if (marker == null || hq == null) return false;
            Unit unit = marker.unit;
            return unit is Ship && HiddenFromStock(hq, unit);
        }

        // ---------------------------------------------------------------- scoped answers of the HQ

        private static void KnownPosition_Postfix(FactionHQ __instance, Unit __0, ref GlobalPosition __1, ref bool __result)
        {
            if (SonarKnownPositionScope <= 0 || !(__0 is Ship) || !HiddenFromStock(__instance,__0)) return;
            __result=false;
            try
            {
                GlobalPosition pos;
                if (!TryGetSonarSurfacePosition(__instance, __0, out pos)) return;
                __1 = pos;
                __result = true;
            }
            catch (Exception ex) { Failed(ex); }
        }

        private static void PositionAccurate_Postfix(FactionHQ __instance, Unit __0, ref bool __result)
        {
            if (SonarKnownPositionScope <= 0 || !(__0 is Ship) || !HiddenFromStock(__instance,__0)) return;
            __result=false;
            try
            {
                Track track;
                if (TryGetSonarFix(__instance, __0, out track)) __result = !track.Coasting;
            }
            catch (Exception ex) { Failed(ex); }
        }

        // HUDUnitMarker.UpdatePosition reads unit.GlobalPosition() unless the marker is outdated: for a boat the stock
        // picture does not hold it is always "outdated", so it is placed from FactionHQ.TryGetKnownPosition (the sonar fix)
        private static void MarkerPosition_Prefix(HUDUnitMarker __instance, FactionHQ __0, out PositionPatchState __state)
        {
            __state = default(PositionPatchState);
            SonarKnownPositionScope++;
            try
            {
                if (!IsSonarOnlyMarker(__instance, __0)) return;
                __state.Active = true;
                __state.PrevOutdated = __instance.outdated;
                __instance.outdated = true;
            }
            catch (Exception ex) { Failed(ex); }
        }

        internal static bool VisibleFix(bool known,float z) {return known && z>0 && !float.IsInfinity(z);}
        static bool InFront(FactionHQ hq,Unit unit,Camera camera)
        {
            GlobalPosition point;
            if(!camera || !hq || !unit || unit.disabled) return false;
            bool known=hq.TryGetKnownPosition(unit,out point);
            return VisibleFix(known,known?camera.WorldToScreenPoint(point.ToLocalPosition()).z:0);
        }
        static void CullBoxes(List<Unit> ___targetList,List<UnityEngine.UI.Image> ___targetBoxes,Camera ___cam,FactionHQ ___hq)
        {
            if(___targetBoxes==null || ___targetList==null) return;
            for(int i=0;i<___targetBoxes.Count;i++)
            {
                var box=___targetBoxes[i];
                if(!box) continue;
                if(i>=___targetList.Count) {box.enabled=false;continue;}
                var unit=___targetList[i];
                box.enabled=unit && (!(unit is Ship) || !SubmarineRegistry.IsSubmarine(unit as Ship) || InFront(___hq,unit,___cam));
            }
        }
        private static void MarkerPosition_Finalizer(HUDUnitMarker __instance, FactionHQ __0, bool ___hidden, PositionPatchState __state)
        {
            try
            {
                if (__state.Active && __instance != null) __instance.outdated = __state.PrevOutdated;
                if(__instance==null || !__instance.image || !(__instance.unit is Ship) ||
                    !SubmarineRegistry.IsSubmarine(__instance.unit as Ship)) return;
                var cameras=SceneSingleton<CameraStateManager>.i;
                if(___hidden || !cameras || !InFront(__0,__instance.unit,cameras.mainCamera)) __instance.image.enabled=false;
            }
            finally {if (SonarKnownPositionScope > 0) SonarKnownPositionScope--;}
        }

        private static void Scope_Prefix()
        {
            SonarKnownPositionScope++;
        }

        private static void Scope_Finalizer()
        {
            if (SonarKnownPositionScope > 0) SonarKnownPositionScope--;
        }

        // the native CCRP (averageTargetPosition, alignment bar, drop countdown, circle, fall time) sees a sonar-held boat on its fix
        private static void BombSight_Prefix(List<Unit> targetList)
        {
            SonarKnownPositionScope++;
            try
            {
                CombatHUD hud = SceneSingleton<CombatHUD>.i;
                FactionHQ hq = hud != null && hud.aircraft != null ? hud.aircraft.NetworkHQ : null;
                if (hq == null || targetList == null) return;
                for (int i = 0; i < targetList.Count; i++)
                    if (managedSonarUnits.Contains(targetList[i])) { CcrpSonarScopes++; return; }
            }
            catch (Exception ex) { Failed(ex); }
        }

        // the locked-target box: the sonar's words and the distance to the surface fix, never the boat's class code
        private static void TargetInfo_Postfix(CombatHUD __instance, bool __result, List<Unit> ___targetList, TMPro.TextMeshProUGUI ___targetInfo)
        {
            if (!__result || ___targetList == null || ___targetList.Count == 0 || ___targetInfo == null) return;
            try
            {
                Aircraft aircraft = __instance.aircraft;
                if (aircraft == null || aircraft.NetworkHQ == null) return;
                Track track;
                if (!TryGetSonarFix(aircraft.NetworkHQ, ___targetList[0], out track)) return;
                Vector3 surface = SonarSurfacePosition(track);
                GlobalPosition here = aircraft.GlobalPosition();
                float dx = surface.x - here.x, dy = -here.y, dz = surface.z - here.z;
                float distance = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                ___targetInfo.text = FormatSonarHudTargetInfo(track, UnitConverter.DistanceReading(distance));
            }
            catch (Exception ex) { Failed(ex); }
        }

        // ---------------------------------------------------------------- locking (T) and letting go (C)

        // Holding T paints by CombatAI.AnalyzeTarget, which scores a store station (and a boat without an HQ track) at
        // zero: with an airborne store selected, the sonar-held boats under the designator are painted here.
        private static void TargetSelect_Postfix(CombatHUD __instance, bool paint)
        {
            try
            {
                if (paint) PaintSonarTargets(__instance);
                AfterHudSelect(__instance);
            }
            catch (Exception ex) { Failed(ex); }
        }

        private static void PaintSonarTargets(CombatHUD hud)
        {
            if (hud == null || hud.aircraft == null || hud.targetDesignator == null || managedSonarUnits.Count == 0) return;
            if (!Undertow.Content.AirStoreWeapon.Of(hud.GetWeaponStation())) return;
            List<Unit> list = hud.GetTargetList();
            if (list == null) return;
            Vector3 designator = hud.targetDesignator.transform.position;
            Unit[] candidates = managedSonarUnits.ToArray();
            for (int i = 0; i < candidates.Length; i++)
            {
                Unit unit = candidates[i];
                HUDUnitMarker marker;
                if (!unit || list.Contains(unit) || !hud.TryGetMarker(unit, out marker) || marker == null || marker.selected ||
                    marker.image == null || !marker.image.enabled) continue;
                if ((marker.image.transform.position - designator).sqrMagnitude >= PaintRadiusPx * PaintRadiusPx) continue;
                hud.SelectUnit(unit);
            }
        }

        private static void SelectUnit_Postfix(CombatHUD __instance)
        {
            try { AfterHudSelect(__instance); }
            catch (Exception ex) { Failed(ex); }
        }

        /// <summary>A sonar-held boat just locked first on the HUD: the ASW chart locks its track too (quietly).</summary>
        private static void AfterHudSelect(CombatHUD hud)
        {
            if (syncingLock || hud == null || hud.aircraft == null) return;
            List<Unit> list = hud.GetTargetList();
            if (list == null || list.Count == 0) return;
            Unit first = list[0];
            Track track;
            if (!TryGetSonarFix(hud.aircraft.NetworkHQ, first, out track)) return;
            if (!ReferenceEquals(first, lastCountedLock))
            {
                lastCountedLock = first;
                SonarHudLocks++;
            }
            AswStation asw = AswStation.Instance;
            if (asw == null || asw.Kit == null || asw.Kit.Fire.Current == track) return;
            syncingLock = true;
            try { asw.SyncTrackFromHud(track); }
            finally { syncingLock = false; }
        }

        private static void DeSelectUnit_Postfix(CombatHUD __instance, Unit unit)
        {
            try { ReleaseChartFor(__instance, unit); }
            catch (Exception ex) { Failed(ex); }
        }

        private static void DeselectAll_Prefix(CombatHUD __instance, out List<Unit> __state)
        {
            __state = null;
            try
            {
                List<Unit> list = __instance.GetTargetList();
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    if (!managedSonarUnits.Contains(list[i])) continue;
                    if (__state == null) __state = new List<Unit>();
                    __state.Add(list[i]);
                }
            }
            catch (Exception ex) { Failed(ex); }
        }

        private static void DeselectAll_Postfix(CombatHUD __instance, List<Unit> __state)
        {
            if (__state == null) return;
            try { for (int i = 0; i < __state.Count; i++) ReleaseChartFor(__instance, __state[i]); }
            catch (Exception ex) { Failed(ex); }
        }

        private static void DeselectLast_Prefix(CombatHUD __instance, out Unit __state)
        {
            __state = null;
            try
            {
                List<Unit> list = __instance.GetTargetList();
                if (list != null && list.Count > 0) __state = list[0];
            }
            catch (Exception ex) { Failed(ex); }
        }

        private static void DeselectLast_Postfix(CombatHUD __instance, Unit __state)
        {
            if (ReferenceEquals(__state, null)) return;
            try { ReleaseChartFor(__instance, __state); }
            catch (Exception ex) { Failed(ex); }
        }

        /// <summary>The HUD let go of a boat: the ASW chart's lock on that same boat's track goes too (quietly).</summary>
        private static void ReleaseChartFor(CombatHUD hud, Unit unit)
        {
            if (syncingLock || hud == null || !unit) return;
            List<Unit> list = hud.GetTargetList();
            if (list != null && list.Contains(unit)) return;
            if (ReferenceEquals(unit, lastCountedLock)) lastCountedLock = null;
            AswStation asw = AswStation.Instance;
            AcousticDriver d = AcousticDriver.Instance;
            if (asw == null || d == null || asw.Kit == null || hud.aircraft == null) return;
            Track current = asw.Kit.Fire.Current;
            if (current == null || d.ResolveSubmarineForTrack(hud.aircraft.NetworkHQ, current) != unit) return;
            syncingLock = true;
            try { asw.SyncTrackFromHud(null); }
            finally { syncingLock = false; }
        }

        /// <summary>
        /// The ASW chart (M-map click, J, or C) locked a track or let go: the 3D HUD follows. A track of a sonar-held boat
        /// gets its marker (made if need be) selected; null lets go of every sonar-only boat locked on the HUD.
        /// </summary>
        internal static void SyncHudFromTrack(Track track)
        {
            if (syncingLock) return;
            syncingLock = true;
            try
            {
                CombatHUD hud = SceneSingleton<CombatHUD>.i;
                Aircraft aircraft = hud != null ? hud.aircraft : null;
                AcousticDriver d = AcousticDriver.Instance;
                if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null || d == null) return;
                FactionHQ hq = aircraft.NetworkHQ;
                List<Unit> list = hud.GetTargetList();
                if (list == null) return;
                if (track == null)
                {
                    List<Unit> release = null;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (!list[i] || !HiddenFromStock(hq, list[i])) continue;
                        if (release == null) release = new List<Unit>();
                        release.Add(list[i]);
                    }
                    if (release != null)
                        for (int i = 0; i < release.Count; i++) hud.DeSelectUnit(release[i]);
                    lastCountedLock = null;
                    return;
                }
                if (!QualifiesForHudMarker(track)) return;
                Unit sub = d.ResolveSubmarineForTrack(hq, track);
                Track fix;
                if (!sub || !TryGetSonarFix(hq, sub, out fix)) return;
                EnsureMarker(hud, sub);
                if (!hud.MarkerExists(sub) || list.Contains(sub)) return;
                hud.SelectUnit(sub);
                if (list.Contains(sub))
                {
                    lastCountedLock = sub;
                    SonarHudLocks++;
                }
            }
            catch (Exception ex) { Failed(ex); }
            finally { syncingLock = false; }
        }

        private static bool MapIcon_Prefix(DynamicMap __instance, Unit unit)
        {
            try
            {
                if (mapIcons == null || !unit || !managedSonarUnits.Contains(unit)) return true;
                System.Collections.IDictionary icons = mapIcons.GetValue(__instance) as System.Collections.IDictionary;
                return icons == null || icons.Contains(unit);
            }
            catch (Exception) { return true; }
        }

        // ---------------------------------------------------------------- the markers

        internal static void RetireHidden(CombatHUD hud,Unit unit)
        {
            if(!hud || !hud.aircraft || !HiddenFromStock(hud.aircraft.NetworkHQ,unit)) return;
            Track fix;
            if(TryGetSonarFix(hud.aircraft.NetworkHQ,unit,out fix)) return;
            var list=hud.GetTargetList();
            HUDUnitMarker marker;
            bool exists=hud.TryGetMarker(unit,out marker) && marker!=null;
            if(!managedSonarUnits.Contains(unit)) managedSonarUnits.Add(unit);
            if(exists && marker.image) marker.image.enabled=false;
            if(list!=null && list.Contains(unit)) hud.DeSelectUnit(unit);
            if(exists)
            {
                hud.RemoveMarker(marker);
                marker.RemoveIcon();
                RemovedMarkers++;
            }
            managedSonarUnits.Remove(unit);
            if(ReferenceEquals(unit,lastCountedLock)) lastCountedLock=null;
        }
        // Run outside the stock foreach. Stock-created markers may never have been sonar-managed.
        static void PruneBeforeUpdate(CombatHUD __instance,List<HUDUnitMarker> ___markers,List<Unit> ___targetList)
        {
            if(!__instance.aircraft) return;
            if(___markers!=null)
                for(int i=___markers.Count-1;i>=0;i--)
                    if(___markers[i].unit is Ship) RetireHidden(__instance,___markers[i].unit);
            if(___targetList!=null)
                for(int i=___targetList.Count-1;i>=0;i--)
                    if(___targetList[i] is Ship) RetireHidden(__instance,___targetList[i]);
        }

        private static void EnsureMarker(CombatHUD hud, Unit sub)
        {
            if (!managedSonarUnits.Contains(sub)) managedSonarUnits.Add(sub);
            if (hud.MarkerExists(sub)) return;
            // the marker's constructor places it at once (UpdatePosition): inside the scope, on the sonar fix
            SonarKnownPositionScope++;
            try { hud.CreateMarker(sub.persistentID); }
            finally { if (SonarKnownPositionScope > 0) SonarKnownPositionScope--; }
            if (hud.MarkerExists(sub)) CreatedMarkers++;
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + 0.2f;
            try { Tick(); }
            catch (Exception ex) { Failed(ex); }
        }

        private void Tick()
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            Aircraft aircraft = hud != null ? hud.aircraft : null;
            if (!ReferenceEquals(aircraft, lastAircraft))
            {
                // a new aircraft (or none): CombatHUD.SetAircraft has cleared its icons already
                lastAircraft = aircraft;
                managedSonarUnits.Clear();
                lastCountedLock = null;
            }
            if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null)
            {
                managedSonarUnits.Clear();
                return;
            }
            FactionHQ hq = aircraft.NetworkHQ;
            AcousticDriver d = AcousticDriver.Instance;
            TrackPicture pic = d != null ? d.PictureOf(hq) : null;
            activeScratch.Clear();
            if (pic != null)
            {
                List<AcousticCarrier> carriers = d.Carriers;
                for (int i = 0; i < carriers.Count; i++)
                {
                    AcousticCarrier c = carriers[i];
                    Unit unit = c.Unit;
                    Track track;
                    if (c.Boat == null || !unit || unit.disabled || unit.NetworkHQ == hq) continue;
                    if (!HiddenFromStock(hq, unit) || !d.TryGetSonarFixForUnit(hq, unit, out track)) continue;
                    activeScratch.Add(unit);
                }
            }
            for (int i = 0; i < activeScratch.Count; i++) EnsureMarker(hud, activeScratch[i]);
            for (int i = managedSonarUnits.Count - 1; i >= 0; i--)
            {
                Unit unit = managedSonarUnits[i];
                if (activeScratch.Contains(unit)) continue;
                // sunk: the stock marker removes itself; surfaced and on the stock picture: the stock marker takes over
                if (!unit || unit.disabled || !HiddenFromStock(hq, unit))
                {
                    managedSonarUnits.RemoveAt(i);
                    continue;
                }
                RetireHidden(hud,unit);
            }
        }
    }
}
