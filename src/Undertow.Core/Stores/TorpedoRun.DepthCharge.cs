using System;
using System.Collections.Generic;
using Undertow.Content;
using Undertow.Platform;
using UnityEngine;

namespace Undertow.Stores
{
    /// <summary>
    /// Core 0.0.32: a depth charge released from the native weapon wheel under the stock CCIP / CCRP bomb sight
    /// (HUDBombingState). It is not thrown to a mark: it falls on what the aircraft gave it, under gravity and the same
    /// quadratic air drag the sight assumes (<see cref="OrdnanceMotion.FromBallisticDrop"/>), so it meets the sea where
    /// the sight's pipper stood, and sinks from there.
    /// </summary>
    public sealed partial class TorpedoRun
    {
        /// <summary>The furthest a ballistic air drop may carry from the aircraft to its splash, horizontal m.</summary>
        internal const float MaxBallisticAirDropHorizontalM = 14000f;

        /// <summary>
        /// The host's own pilot lets go of one carried depth charge (after <c>AirStoreWeapon.TryTake</c> took it off its
        /// pylon / out of its bay). <paramref name="releaseLocal"/> is where the store left (scene coordinates),
        /// <paramref name="initialVelocity"/> its velocity, <paramref name="impactGoal"/> the predicted splash (global, y 0).
        /// Null when the release was refused.
        /// </summary>
        internal static TorpedoRun BeginBallisticAirDrop(Aircraft aircraft, string model, Vector3 releaseLocal, Vector3 releaseForward,
            Vector3 initialVelocity, float quadraticDragK, GlobalPosition impactGoal, int trackId, string label, bool piloted,
            TorpedoRun pod = null,bool gravity=false)
        {
            return BeginBallisticAirDropForPilot(aircraft, model, releaseLocal, releaseForward, initialVelocity, quadraticDragK,
                impactGoal, trackId, label, piloted, LocalReleasePilot(piloted && pod == null), pod,gravity);
        }

        internal static TorpedoRun BeginBallisticAirDropForPilot(Aircraft aircraft, string model, Vector3 releaseLocal, Vector3 releaseForward,
            Vector3 initialVelocity, float quadraticDragK, GlobalPosition impactGoal, int trackId, string label, bool piloted,
            NuclearOption.Networking.Player authorizedPilot, TorpedoRun pod = null,bool gravity=false)
        {
            if (!aircraft || !aircraft.IsServer) return null;
            if (pod == null && !AirReleaseAuthority(aircraft, piloted, authorizedPilot)) return null;
            if (!AirStoreFittings.IsDepthCharge(model)) return null;
            if (float.IsNaN(impactGoal.x) || float.IsNaN(impactGoal.z) || float.IsInfinity(impactGoal.x) || float.IsInfinity(impactGoal.z)) return null;
            if (float.IsNaN(initialVelocity.x) || float.IsNaN(initialVelocity.y) || float.IsNaN(initialVelocity.z)) return null;
            GlobalPosition from = GlobalPositionExtensions.ToGlobalPosition(releaseLocal);
            double dx = (double)impactGoal.x - from.x, dz = (double)impactGoal.z - from.z;
            if (Math.Sqrt(dx * dx + dz * dz) > MaxBallisticAirDropHorizontalM) return null;
            TrackStoreCard card = TrackStoreCard.For(model);
            if (card == null) return null;
            GameObject prefab = StoreDrill.VisualPrefab(model);
            if (!prefab) return null;
            GameObject holder = null;
            try
            {
                holder = new GameObject((piloted ? "Undertow.Air." : "Undertow.AI.") + model + ".ccip." + trackId);
                TorpedoRun run = holder.AddComponent<TorpedoRun>();
                run.sender = aircraft;
                run.strategicOwner = aircraft.persistentID;
                run.senderHq = aircraft.NetworkHQ;
                run.launchOperator = pod != null ? pod.launchOperator : piloted ? aircraft.Player : null;
                run.card = card;
                run.Model = model;
                run.TrackId = trackId;
                run.TrackLabel = label ?? model;
                run.aiPicture = pod != null ? pod.aiPicture : SidePicture(aircraft);
                run.marker = new GlobalPosition(impactGoal.x, 0f, impactGoal.z);
                run.started = Time.time;
                run.acceptedFrame = Time.frameCount;
                run.start = from;
                run.visual = Instantiate(prefab, holder.transform, false);
                run.HasVisual = run.visual != null;
                if (run.visual)
                {
                    run.visual.transform.position = releaseLocal;
                    Vector3 nose = releaseForward.sqrMagnitude > 1e-4f ? releaseForward : aircraft.transform.forward;
                    run.visual.transform.forward = nose;
                }
                run.Fly(OrdnanceMotion.FromBallisticDrop(card.Motion, run.start.AsVector3(), initialVelocity, quadraticDragK,gravity,releaseForward));
                return run;
            }
            catch (Exception e)
            {
                if (holder) Destroy(holder);
                if (UndertowPlugin.Log != null) UndertowPlugin.Log.LogWarning("Undertow " + model + " ballistic drop from " + aircraft.name + ": " + e.Message);
                return null;
            }
        }
    

        // ---------------------------------------------------------------- Pass 3A-2: the pressure wave and the DCB-C6 spread

        /// <summary>A set depth, m (0 = automatic): a DCB-C6 pod's units are each given one of 35 / 75 / 120 m.</summary>
        private float explicitTriggerDepthM;
        /// <summary>The DCB-C6 pod has opened (or has been looked at and will fall on whole).</summary>
        private bool spreadDone;

        /// <summary>The model whose shock this run makes (a DCB-200's for anything without one of its own).</summary>
        private DepthChargeSpec ShockSpec()
        {
            return DepthChargeShock.SpecFor(Model) ?? DepthChargeShock.SpecFor("DCB-200");
        }

        /// <summary>
        /// A falling DCB-C6 pod opens over the sea (<see cref="DepthChargeShock.ShouldSplitSpread"/>): a puff and the
        /// separation's sound, and six real DCB-200 runs fan out of it on their own ballistic falls into the 130 × 55 m
        /// pattern along its way, set to 35 / 75 / 120 m. The pod itself is gone. True when the run has ended here.
        /// </summary>
        private bool TickSpreadPod(Vector3 currLocal)
        {
            if (spreadDone || Model != "DCB-C6" || motion == null || motion.Phase != OrdnanceMotion.Stage.Lob) return false;
            Vector3 vel = motion.Velocity;
            if (!DepthChargeShock.ShouldSplitSpread((float)motion.Y, motion.Elapsed, Mathf.Max(0f, -vel.y))) return false;
            spreadDone = true;
            Aircraft aircraft = sender as Aircraft;
            if (!aircraft) return false;    // nothing to hang the units on: it falls on as one charge
            Vector3 pos = motion.Position;
            const string unitModel = "DCB-200";
            float cd = TorpedoUnitFactory.DepthChargeDragCoef(unitModel), area = TorpedoUnitFactory.DepthChargeFinArea(unitModel),
                  mass = TorpedoUnitFactory.DepthChargeMassKg(unitModel);
            float dragK = OrdnanceMotion.BallisticDragFactor(pos.y, cd, area, mass);
            float ix, iz, remaining;
            if (!OrdnanceMotion.PredictBallisticWaterImpact(pos, vel, dragK, out ix, out iz, out remaining))
                remaining = Mathf.Sqrt(2f * Mathf.Max(0f, pos.y) / OrdnanceMotion.Gravity);
            float flat = vel.x * vel.x + vel.z * vel.z;
            float heading = flat > .25f ? Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg : motion.YawDeg;
            int made = 0;
            for (int i = 0; i < DepthChargeShock.SpreadCount; i++)
            {
                float ox, oz, kx, kz, depth;
                DepthChargeShock.ComputeSpreadUnit(i, heading, remaining, out ox, out oz, out kx, out kz, out depth);
                Vector3 kick = new Vector3(kx, 0f, kz);
                Vector3 v0 = vel + kick;
                // each leaves the pod's body a little way out along its own kick, so the six never start inside each other
                Vector3 from = pos + (kick.sqrMagnitude > 1e-4f ? kick.normalized * .6f : Vector3.zero);
                float ux, uz, unitFall;
                if (!OrdnanceMotion.PredictBallisticWaterImpact(from, v0, dragK, out ux, out uz, out unitFall)) { ux = from.x + ox; uz = from.z + oz; }
                TorpedoRun unit = BeginBallisticAirDrop(aircraft, unitModel, Local(from), v0, v0, dragK, new GlobalPosition(ux, 0f, uz),
                    TrackId, TrackLabel, launchOperator != null, this);
                if (unit == null) continue;
                unit.explicitTriggerDepthM = explicitTriggerDepthM>0 ? Mathf.Max(8,explicitTriggerDepthM+(i%3-1)*12) : depth;
                unit.spreadDone = true;
                made++;
            }
            if (made == 0) return false;    // refused: the pod falls on as one charge
            OrdnanceEffects.Pop(currLocal);
            Content.RefitMedia.PlayStageSep(currLocal);
            SpreadPodsOpened++;
            Finish(false);
            return true;
        }

        /// <summary>Counted for the in-game checks: DCB-C6 pods opened, pressure waves set off.</summary>
        internal static int SpreadPodsOpened, DepthChargeWaves;

        /// <summary>
        /// A depth charge sinking (Pass 3A-2): it goes off at its depth - a set one (a pod unit's), the depth of the
        /// hostile boat it sinks over, or its default - at the seabed, or on its influence fuse near a hostile
        /// submarine; out of endurance it is a dud.
        /// </summary>
        private void TickDepthChargeSink()
        {
            if (motion == null || card == null || motion.Phase != OrdnanceMotion.Stage.Sink || card.Motion.Kind != OrdnanceKind.DepthCharge) return;
            if (DepthChargeShock.IsDryLandEntry(CurrentWaterDepthAt(motion.Position)))
            {
                if (body && !body.Detonated) body.Fizzle();
                Finish(false);
                return;
            }
            DepthChargeSpec spec = ShockSpec();
            float maxSink = DepthChargeShock.MaxSinkDurationSeconds(spec, card.EnduranceSeconds);
            Vector3 here = motion.Position;
            if (DepthChargeShock.IsNuclearDepthBomb(Model))
            {
                // Use the actual sounded seabed depth (waterDepth), not floorY which carries a 4 m torpedo keel clearance.
                float seabed = (!float.IsNaN(waterDepth) && !float.IsInfinity(waterDepth) && waterDepth > 0f)
                    ? waterDepth : float.PositiveInfinity;
                float holdFloorY = !float.IsInfinity(seabed) ? -Mathf.Max(0.5f, seabed - 0.5f) : floorY;
                if (DepthChargeShock.ShouldHoldOnSeabedForSafeEscape(motion.PhaseTime))
                {
                    if (!float.IsInfinity(holdFloorY) && motion.Y <= holdFloorY)
                    {
                        motion.Y = holdFloorY;
                        motion.Speed = 0f;
                    }
                    if (motion.PhaseTime > maxSink) Finish(false);
                    return;
                }
                float goalDepth = explicitTriggerDepthM > 0f ? explicitTriggerDepthM : DepthChargeShock.NuclearDepthBombBurstDepth(seabed);
                if (DepthChargeShock.ShouldDetonateNuclearDepthBomb(motion.PhaseTime, -(float)motion.Y, goalDepth, seabed))
                {
                    FinishDepthChargeWave();
                    return;
                }
                if (motion.PhaseTime > maxSink) Finish(false);
                return;
            }
            if (float.IsNaN(fuseY)) fuseY = DepthChargeFuseY(spec, here);
            if (DepthChargeProximity(spec, here) || motion.Y <= fuseY || motion.Y <= floorY + .5f)
            {
                FinishDepthChargeWave();
                return;
            }
            if (motion.PhaseTime > maxSink) Finish(false);
        }

        /// <summary>The depth it goes off at (global y): set, matched to the nearest hostile boat under it, or its default.</summary>
        private float DepthChargeFuseY(DepthChargeSpec spec, Vector3 here)
        {
            if (explicitTriggerDepthM > 0f) return -Mathf.Min(explicitTriggerDepthM, spec.MaxDepthM);
            float best = spec.OuterRadiusM * spec.OuterRadiusM, y = float.NaN;
            if (ActiveSenderHq && UnitRegistry.allUnits != null)
            {
                for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
                {
                    Ship ship = UnitRegistry.allUnits[i] as Ship;
                    if (!ship || !Eligible(ship)) continue;
                    GlobalPosition g = ship.GlobalPosition();
                    float dx = g.x - here.x, dz = g.z - here.z, d2 = dx * dx + dz * dz;
                    if (d2 >= best) continue;
                    best = d2;
                    y = g.y;
                }
            }
            if (!float.IsNaN(y)) return Mathf.Clamp(y, -spec.MaxDepthM, -8f);
            return -spec.DefaultDepthM;
        }

        /// <summary>The influence fuse: any hostile submarine close enough (<see cref="DepthChargeShock.ShouldTriggerProximity"/>).</summary>
        private bool DepthChargeProximity(DepthChargeSpec spec, Vector3 here)
        {
            if (!ActiveSenderHq || UnitRegistry.allUnits == null) return false;
            for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
            {
                Ship ship = UnitRegistry.allUnits[i] as Ship;
                if (!ship || SubmarineRegistry.PlatformOf(ship) == null || !Eligible(ship)) continue;
                GlobalPosition g = ship.GlobalPosition();
                float dx = g.x - here.x, dz = g.z - here.z;
                if (DepthChargeShock.ShouldTriggerProximity(spec, -here.y, -g.y, Mathf.Sqrt(dx * dx + dz * dz))) return true;
            }
            return false;
        }

        /// <summary>
        /// The pressure wave (Pass 3A-2): every hostile unit in the water within the wave's outer radius (3D) takes its
        /// attenuated share on its nearest intact part, and a submarine's pressure hull is breached in the compartment
        /// nearest the burst; one scaled blast, column and sound. The run ends hit when anything was struck.
        /// </summary>
        private void FinishDepthChargeWave(Vector3? contactLocal = null, bool allowDryHostileDirectHit = false)
        {
            if (Resolved || scored) return;
            DepthChargeSpec spec = ShockSpec();
            Vector3 at = contactLocal.HasValue ? contactLocal.Value : Local(motion != null ? motion.Position : marker.AsVector3());
            Vector3 here = contactLocal.HasValue ? GlobalPositionExtensions.ToGlobalPosition(at).AsVector3() : (motion != null ? motion.Position : marker.AsVector3());
            if (!allowDryHostileDirectHit && DepthChargeShock.IsDryLandEntry(CurrentWaterDepthAt(here)))
            {
                if (body && !body.Detonated) body.Fizzle();
                Finish(false);
                return;
            }
            scored = true;
            Hush();
            OrdnanceTracker.Unregister(entry);
            if (trail) trail.Detach();
            if (visual) visual.SetActive(false);
            bool nuclearDepth = DepthChargeShock.IsNuclearDepthBomb(Model);
            // Conventional depth charges fizzle their body so the custom pressure wave owns FX; DCB-N15 replicates its
            // single authoritative 15 kt underwater nuclear detonation to all peers through body.Explode() below.
            if (!nuclearDepth && body && !body.Detonated) body.Fizzle();
            DepthChargeWaves++;
            Unit primary = null;
            float strongest = 0f;
            bool anyHit = false;
            PersistentID ownerId = ActiveSenderId;
            if ((ActiveSenderHq || nuclearDepth) && UnitRegistry.allUnits != null)
            {
                // damage can take a unit off the registry: the sweep runs over a copy
                List<Unit> units = new List<Unit>(UnitRegistry.allUnits);
                for (int i = 0; i < units.Count; i++)
                {
                    Unit unit = units[i];
                    if (!unit || unit is Aircraft || unit is Missile) continue;
                    if (nuclearDepth)
                    {
                        if (unit.disabled || !unit.IsServer || !(unit is Ship)) continue;
                    }
                    else if (!Eligible(unit)) continue;
                    GlobalPosition g = unit.GlobalPosition();
                    float dx = g.x - here.x, dy = g.y - here.y, dz = g.z - here.z;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (dist >= spec.OuterRadiusM) continue;
                    float dmg, breach, water;
                    DepthChargeShock.EvaluateWave(spec, dist, out dmg, out breach, out water);
                    var sub=SubmarineRegistry.PlatformOf(unit as Ship);
                    if(!nuclearDepth && sub && sub.Fortress && sub.Fortress.Damage!=null)
                    {
                        if(sub.Fortress.Dead || dmg<=.25f) continue;
                        var hull=sub.Fortress.Damage;
                        float before=hull.Health;
                        hull.Shock(dmg,NearestCompartment(sub,at),breach,water);
                        if(dmg>strongest)
                        {
                            primary=unit;strongest=dmg;
                            HitHealthBefore=before;HitHealthAfter=hull.Health;
                        }
                        anyHit=true;
                        continue;
                    }
                    bool struck = false;
                    if (nuclearDepth && dist <= DepthChargeShock.NuclearLethalRadiusM)
                    {
                        Ship lethalShip = unit as Ship;
                        IEnumerable<UnitPart> allParts = lethalShip ? (IEnumerable<UnitPart>)lethalShip.parts : unit.GetComponentsInChildren<UnitPart>();
                        if (allParts != null)
                        {
                            var previousOperator = ApplyingOperator;
                            ApplyingOperator = launchOperator;
                            DepthProtection.BeginUnderwaterWeapon();
                            try
                            {
                                foreach (UnitPart part in allParts)
                                {
                                    if (!part || part.IsDetached() || part.hitPoints <= 0f) continue;
                                    float before = part.hitPoints;
                                    part.TakeDamage(0f, dmg, 1f, 0f, dmg, ownerId);
                                    struck = true;
                                    if (dmg > strongest)
                                    {
                                        strongest = dmg;
                                        primary = unit;
                                        HitHealthBefore = before;
                                        HitHealthAfter = part ? part.hitPoints : 0f;
                                    }
                                }
                            }
                            finally { ApplyingOperator = previousOperator; DepthProtection.EndUnderwaterWeapon(); }
                        }
                    }
                    else if (dmg > .25f)
                    {
                        UnitPart part = NearestIntactPart(unit, at);
                        if (part)
                        {
                            float before = part.hitPoints;
                            var previousOperator = ApplyingOperator;
                            ApplyingOperator = launchOperator;
                            DepthProtection.BeginUnderwaterWeapon();
                            try { part.TakeDamage(0f, 0f, 1f, 0f, dmg, ownerId); }
                            finally { ApplyingOperator = previousOperator; DepthProtection.EndUnderwaterWeapon(); }
                            struck = true;
                            if (dmg > strongest)
                            {
                                strongest = dmg;
                                primary = unit;
                                HitHealthBefore = before;
                                HitHealthAfter = part ? part.hitPoints : 0f;
                            }
                        }
                    }
                    Ship ship = unit as Ship;
                    SubmarinePlatform boat = ship ? SubmarineRegistry.PlatformOf(ship) : null;
                    if (boat && boat.Flooding != null && breach > .01f)
                    {
                        boat.Flooding.InflictBreach(NearestCompartment(boat, at), breach, nuclearDepth && dist <= DepthChargeShock.NuclearLethalRadiusM ? 0.55f : water);
                        struck = true;
                        if (!primary) primary = unit;
                    }
                    if (struck) anyHit = true;
                }
            }
            var helm=Helm.HelmStation.Instance;
            if(helm && helm.Network!=null) helm.Network.PublishBurst(at,spec,anyHit);
            if (nuclearDepth)
            {
                if (!body) TrySpawnBody();
                bool hasLiveBody = body && !body.Detonated;
                if (hasLiveBody) body.Explode(at, Vector3.up, true, false);
                else if (DepthChargeShock.ShouldUseBodylessLocalNuclearFallback(hasLiveBody, GameManager.gameState == GameState.Multiplayer))
                    NuclearEffects.DetonateNuclear(at, ownerId, DepthChargeShock.NuclearYieldKt, false, false);
                else if (GameManager.gameState == GameState.Multiplayer)
                    NuclearEffects.DetonateNuclear(at,ownerId,DepthChargeShock.NuclearYieldKt,false,false);
            }
            else
                OrdnanceEffects.DepthChargeEffect(at, spec.EffectScale, anyHit);
            // (the effect has sounded the hit: Finish is told "no hit" so it does not sound it a second time)
            Finish(false);
            Hit = anyHit;
            HitUnit = anyHit ? primary : null;
        }

        private static UnitPart NearestIntactPart(Unit unit, Vector3 at)
        {
            Ship ship = unit as Ship;
            IEnumerable<UnitPart> parts = ship ? (IEnumerable<UnitPart>)ship.parts : unit.GetComponentsInChildren<UnitPart>();
            if (parts == null) return null;
            UnitPart pick = null;
            float nearest = float.PositiveInfinity;
            foreach (UnitPart part in parts)
            {
                if (!part || part.IsDetached() || part.hitPoints <= 0f) continue;
                float d2 = (part.transform.position - at).sqrMagnitude;
                if (d2 < nearest) { nearest = d2; pick = part; }
            }
            return pick;
        }

        /// <summary>The compartment nearest a burst: bow / midships / stern by thirds of the hull along its length.</summary>
        private static FloodCompartmentId NearestCompartment(SubmarinePlatform boat, Vector3 at)
        {
            float length = boat.Spec != null && boat.Spec.LengthM > 1f ? boat.Spec.LengthM : 70f;
            return CompartmentAlongHull(boat.transform.InverseTransformPoint(at).z, length);
        }

        /// <summary>Pure: bow (forward third), midships, stern (aft third) from a point's distance along the hull, m.</summary>
        internal static FloodCompartmentId CompartmentAlongHull(float alongM, float hullLengthM)
        {
            float third = Mathf.Max(1f, hullLengthM) / 6f;
            if (alongM > third) return FloodCompartmentId.Bow;
            if (alongM < -third) return FloodCompartmentId.Stern;
            return FloodCompartmentId.Midships;
        }
    }
}
