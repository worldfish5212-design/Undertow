using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Undertow.Content
{
    /// <summary>Installs the signed exterior on an active variant. The original Ship and its part hierarchy stay intact.</summary>
    internal sealed partial class SurfaceHullSkin : MonoBehaviour
    {
        private static readonly string[] FrigateMounts = {
            "frigate1_hull_F/frigate1_hull_FF/frigate1_cannon_turret",
            "frigate1_hull_port/turretFacing/frigate1_CIWSTurret",
            "frigate1_hull_starboard/turretFacing/frigate1_CIWSTurret"
        };
        private static readonly string[] DestroyerMounts = {
            "Hull_CF/Hull_CFF/turret_F", "Hull_CF/Hull_FL/CIWS_FL", "Hull_CF/Hull_FR/CIWS_FR",
            "Hull_CR/Hull_hangarFloor/Hull_hangarL/CIWS_RL", "Hull_CR/Hull_hangarFloor/Hull_hangarR/CIWS_RR"
        };
        private static readonly string[] Sockets = { "Anchor_MainGun", "Anchor_CIWS_01", "Anchor_CIWS_02",
            "Anchor_CIWS_03", "Anchor_CIWS_04" };
        private readonly List<Renderer> hidden = new List<Renderer>();
        /// <summary>Core 0.0.32: each suppressed donor renderer's own state, put back exactly by <see cref="Restore"/>.</summary>
        private sealed class DonorState
        {
            internal bool Enabled, ForcedOff;
            internal ShadowCastingMode Shadows;
        }
        private readonly Dictionary<Renderer, DonorState> donorStates = new Dictionary<Renderer, DonorState>();
        private readonly HashSet<Renderer> keptRenderers = new HashSet<Renderer>();
        private readonly HashSet<ShipPart> supportedSections = new HashSet<ShipPart>();
        private Ship ship;
        private GameObject hull, oldDress;
        private Transform[] mounts, parents, seats;
        private Vector3[] originalPositions;
        private float nextSectionCheck, nextSweep, auditAt, nextEnforceLog;
        private bool replaced, frigate, audited;
        private int reSuppressed, lateHidden;
        private ShipPart[] nativeParts;
        private Transform dressing;
        /// <summary>
        /// Core 0.0.32: for the ship's whole life, every this many seconds, suppressed donor renderers that something switched
        /// back on are suppressed again and donor renderers spawned, re-enabled or given a mesh late are suppressed too
        /// (0.0.28-0.0.31 swept only the first 10 s after install, and skipped renderers that had no mesh yet), s.
        /// </summary>
        internal const float SweepSeconds = .75f;
        /// <summary>One second after install the still-visible non-Undertow mesh renderers are listed once in the log, s.</summary>
        internal const float AuditDelaySeconds = 1f;
        private SurfaceHullSections sections;

        internal static bool TryAttach(SurfaceEscort escort, GameObject prefab, GameObject sectionPrefab, bool frigate)
        {
            var skin = escort.GetComponent<SurfaceHullSkin>();
            if (skin) return skin.replaced;
            skin = escort.gameObject.AddComponent<SurfaceHullSkin>();
            try
            {
                skin.Apply(prefab, sectionPrefab, escort.HullParts, frigate);
                return true;
            }
            catch (Exception ex)
            {
                skin.Restore();
                skin.enabled = false;
                UndertowPlugin.Log.LogWarning("Undertow surface hull " + escort.UnitKey + ": " + ex.Message);
                return false;
            }
        }

        private void Apply(GameObject prefab, GameObject sectionPrefab, ShipPart[] nativeParts, bool frigate)
        {
            ship = GetComponent<Ship>();
            if (!ship) throw new InvalidOperationException("Missing native ship");
            Transform template = ship.definition.unitPrefab.transform;
            if (nativeParts == null) nativeParts = GetComponentsInChildren<ShipPart>(true);
            if (!sectionPrefab && Array.Exists(nativeParts, part => !part || part.IsDetached()))
                throw new InvalidOperationException("Using native sections with an older content pack");
            // 0.0.30: every mesh renderer of the donor, skinned ones included, on both classes
            var originals = new HashSet<Renderer>();
            foreach (var renderer in GetComponentsInChildren<Renderer>(true)) if (IsDonorKind(renderer)) originals.Add(renderer);
            // On a late asset bind a detached part may no longer be in the ship's transform hierarchy.
            foreach (var part in nativeParts)
                if (part && part.IsDetached())
                    foreach (var renderer in part.GetComponentsInChildren<Renderer>(true)) if (IsDonorKind(renderer)) originals.Add(renderer);
            this.nativeParts = nativeParts;
            this.frigate = frigate;
            hull = Instantiate(prefab, transform, false);
            Pack035.BindFog(hull);
            hull.name = "UndertowSurfaceHull";
            hull.transform.localPosition = Vector3.zero;
            hull.transform.localRotation = Quaternion.identity;
            hull.transform.localScale = Vector3.one;
            // Core 0.0.32: the current model (spacious hangar bays) from the embedded export, before the width is measured
            string artId = frigate ? "ut_fathom" : "ut_dynamos";
            int hullFilters;
            int rebuilt = RebuildHullFromExport(hull.transform, artId, out hullFilters);
            if (rebuilt > 0) SyncAnchorsFromExport(hull.transform, artId);
            var lod = hull.GetComponentInChildren<LODGroup>(true);
            if (!lod || lod.lodCount != 3) throw new InvalidOperationException("Expected three ship LODs");
            foreach (var level in lod.GetLODs())
                if (level.renderers == null || level.renderers.Length == 0 || Array.Exists(level.renderers, r => !r))
                    throw new InvalidOperationException("Missing ship LOD renderer");

            var anchors = new Dictionary<string,Transform>(StringComparer.Ordinal);
            foreach (var node in hull.GetComponentsInChildren<Transform>(true))
                if (node.name.StartsWith("Anchor_",StringComparison.Ordinal)) anchors.Add(node.name,node);
            var deck = Anchor(anchors,"Anchor_DeckLanding");
            var hangar = Anchor(anchors,"Anchor_HangarDoor");
            var bow = Anchor(anchors,"Anchor_Bow");
            var stern = Anchor(anchors,"Anchor_Stern");
            // Use the actual installed flight deck. Its spawn points, passage and native door never move.
            string landingPath = frigate ? "frigate1_hull_R/frigate1_hangar/LandingPad" : "Hull_CR/Hull_hangarFloor/LandingPad";
            var landing = template.Find(landingPath);
            if (!landing) throw new InvalidOperationException("Missing native flight deck");
            Vector3 portal = frigate ? new Vector3(0f,0.71f,-31.51f) : new Vector3(0f,-0.88f,-53.27f);
            var nativeDeck = template.InverseTransformPoint(landing.position);
            FitToShip(frigate, bow, stern, deck, nativeDeck.y, lod.GetLODs()[0]);
            float deckError = Vector3.Distance(deck.position, transform.TransformPoint(nativeDeck));
            float doorError = Vector3.Distance(hangar.position, transform.TransformPoint(portal));
            if (deckError > 0.35f || doorError > 0.65f)
                throw new InvalidOperationException("Flight-deck residual " + deckError.ToString("F2") +
                    " m; hangar portal residual " + doorError.ToString("F2") + " m after hull registration");

            string[] paths = frigate ? FrigateMounts : DestroyerMounts;
            var mountPositions = new Vector3[paths.Length];
            var carriers = new Transform[paths.Length];
            var frames = new Quaternion[paths.Length];
            var scales = new Vector3[paths.Length];
            mounts = new Transform[paths.Length];
            parents = new Transform[paths.Length];
            seats = new Transform[paths.Length];
            originalPositions = new Vector3[paths.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                var restMount = template.Find(paths[i]);
                if (!restMount || !restMount.GetComponent<Turret>()) throw new InvalidOperationException("Missing mount " + paths[i]);
                var mount = transform.Find(paths[i]);
                // Rebind using the original ship parts when the art arrives after a native split.
                if (!mount)
                {
                    ShipPart restCarrier = restMount.parent.GetComponentInParent<ShipPart>(true);
                    foreach (var part in nativeParts)
                        if (part && restCarrier && part.name == restCarrier.name)
                        {
                            string relative = restMount.name;
                            for (var t=restMount.parent; t != restCarrier.transform; t=t.parent) relative=t.name+"/"+relative;
                            mount=part.transform.Find(relative);
                            break;
                        }
                }
                if (!mount) continue;
                var socket = Anchor(anchors,Sockets[i]);
                var inShip = transform.InverseTransformPoint(socket.position);
                // The release marker identifies sockets placed at the visible deck surface. Register the
                // entire native assembly by the vertical distance to its seat, in ship metres. Earlier
                // packs used pivot sockets except for Fathom's main gun (its spindle goes below the plate).
                if (frigate && i == 0) inShip.y += 1.425f;
                else if (anchors.ContainsKey("Anchor_MountSeatPlanes"))
                {
                    // In both cases the lowest ring of the rigid yaw housing is its mounting surface.
                    // The destroyer's four 30mm bases are already coincident with their pivots.
                    var casing = restMount.GetComponent<MeshFilter>();
                    if (!casing || !casing.sharedMesh) throw new InvalidOperationException("Missing mount casing " + paths[i]);
                    float seatLocalY = casing.sharedMesh.bounds.min.y;
                    Vector3 seatOffset = template.InverseTransformVector(restMount.TransformVector(Vector3.up * seatLocalY));
                    inShip.y -= seatOffset.y;
                }
                Transform bindParent = restMount.parent;
                // Some signed deck positions lie on another detachable part than the original donor
                // fixture. The rigid carrier keeps the original turret's own animation frame intact.
                string deckPart = null;
                if (anchors.ContainsKey("Anchor_MountSeatPlanes") && i > 0)
                {
                    if (frigate) deckPart = i == 1 ? "frigate1_bridge" : "frigate1_hangar";
                    else if (i >= 3) deckPart = "Hull_hangarRoof";
                }
                if (deckPart != null)
                {
                    if (restMount.GetComponent<ShipPart>()) throw new InvalidOperationException("Unexpected detachable turret " + paths[i]);
                    var restDeck = Array.Find(template.GetComponentsInChildren<ShipPart>(true), p => p.name == deckPart);
                    if (!restDeck) throw new InvalidOperationException("Missing mounting deck " + deckPart);
                    var liveDeck = Array.Find(nativeParts, p => p && p.name == deckPart);
                    if (!liveDeck)
                    {
                        // This compartment can already be gone when art binds on a joining peer.
                        foreach (var r in mount.GetComponentsInChildren<Renderer>(true))
                            if (IsDonorKind(r) && !donorStates.ContainsKey(r)) Remember(r);
                        continue;
                    }
                    bindParent = restDeck.transform;
                    carriers[i] = liveDeck.transform;
                    frames[i] = Quaternion.Inverse(bindParent.rotation) * restMount.parent.rotation;
                    var originalScale = restMount.parent.lossyScale;
                    var targetScale = bindParent.lossyScale;
                    scales[i] = new Vector3(originalScale.x/targetScale.x, originalScale.y/targetScale.y, originalScale.z/targetScale.z);
                }
                mountPositions[i] = bindParent.InverseTransformPoint(template.TransformPoint(inShip));
                mounts[i] = mount;
                parents[i] = mount.parent;
                originalPositions[i] = mount.localPosition;
            }
            dressing = transform.Find("UndertowSurfaceDress");
            foreach (var renderer in originals)
            {
                if (!renderer || donorStates.ContainsKey(renderer)) continue;
                // Core 0.0.32: a donor renderer without a mesh yet (assigned late by a damage, LOD or livery pass) is hidden
                // too - 0.0.31 skipped it and it later drew the donor's midships through the signed hull
                string meshName = DonorMeshName(renderer) ?? "";
                if (dressing && renderer.transform.IsChildOf(dressing)) continue;
                if (NotDonor(renderer.transform)) continue;
                string objectName = renderer.gameObject.name;
                bool kept = UnderKeptMount(renderer.transform);
                if (!ShouldHideDonorRendererAtRoot(meshName, objectName, renderer.transform == transform, frigate, kept)) continue;
                Remember(renderer);
                // Only the original detachable exterior sections participate in the split fallback.
                if (!ShouldHideDonorRenderer(meshName, objectName, frigate, kept) || !IsNativeExterior(meshName, frigate)) continue;
                var section = renderer.GetComponentInParent<ShipPart>(true);
                if (section && section.gameObject.activeSelf) supportedSections.Add(section);
            }
            if (hidden.Count == 0) throw new InvalidOperationException("Could not identify stock exterior");
            if (dressing && dressing.gameObject.activeSelf) oldDress = dressing.gameObject;
            if (sectionPrefab)
            {
                sections = new SurfaceHullSections(transform,hull);
                sections.DonorMaterials(originals);
                sections.Prepare(sectionPrefab,template,nativeParts,frigate ? 16 : 19);
                foreach (var part in nativeParts) if (part) supportedSections.Add(part);
            }
            replaced = true;
            foreach (var renderer in hidden) SuppressDonorRenderer(renderer);
            for (int i = 0; i < mounts.Length; i++)
            {
                if (!mounts[i]) continue;
                if (carriers[i])
                {
                    var seat = new GameObject("UndertowSeat_" + Sockets[i]).transform;
                    seats[i] = seat;
                    seat.SetParent(carriers[i],false);
                    seat.localPosition = mountPositions[i];
                    seat.localRotation = frames[i];
                    seat.localScale = scales[i];
                    mounts[i].SetParent(seat,false);
                    mounts[i].localPosition = Vector3.zero;
                }
                else mounts[i].localPosition = mountPositions[i];
            }
            if (oldDress) oldDress.SetActive(false);
            foreach (var section in supportedSections) section.OnDetach += OnSectionDetached;
            hull.SetActive(true);
            // 0.0.30 / 0.0.32: the hull's faces that cut across the open hangar bay (aircraft preview and spawn) are clipped out
            // of every rebuilt mesh
            Bounds bay;
            int carved = 0, carvedMeshes = 0, unreadable = 0;
            if (HangarBayBox(frigate, transform, hangar, deck, out bay))
                carved = CarveHangarOpening(transform, hull.transform, bay, artId, out carvedMeshes, out unreadable);
            UndertowPlugin.Log.LogInfo("Undertow " + ship.name + " hull: rebuilt " + rebuilt + " of " + hullFilters + " " + artId +
                " meshes from the embedded export; carved " + carved + " triangles out of " + carvedMeshes + " meshes for the " +
                bay.size.x.ToString("F1") + " x " + bay.size.y.ToString("F1") + " x " + bay.size.z.ToString("F1") + " m hangar bay" +
                (carved == 0 && rebuilt > 0 ? " (the rebuilt model already leaves the bay clear)" : "") +
                (unreadable > 0 ? " (" + unreadable + " unreadable pack meshes left whole)" : ""));
            if (sections != null)
            {
                if (rebuilt > 0) sections.RebuildFromCarvedHull(lod, frigate);
                sections.Refresh();
            }
            nextSweep = Time.time + SweepSeconds;
            auditAt = Time.time + AuditDelaySeconds;
            // 0.0.28: the animated tow hatch, 324 bay shutters and angled decoy launchers on the signed hull
            var escort = GetComponent<SurfaceEscort>();
            if (escort) escort.AttachFittings(hull.transform, frigate);
            UndertowPlugin.Log.LogInfo("Undertow installed " + prefab.name + " on " + ship.name + ", " +
                                       hidden.Count + " native exterior renderers replaced, " + mounts.Length + " native mounts aligned");
        }

        private static Transform Anchor(Dictionary<string,Transform> anchors, string name)
        {
            Transform value;
            if (!anchors.TryGetValue(name,out value)) throw new InvalidOperationException("Missing signed art socket " + name);
            return value;
        }

        private void FitToShip(bool frigate, Transform bow, Transform stern, Transform deck, float nativeDeckY, LOD near)
        {
            Transform art = hull.transform;
            Vector3 rawBow = art.InverseTransformPoint(bow.position);
            Vector3 rawStern = art.InverseTransformPoint(stern.position);
            Vector3 center = (rawBow + rawStern) * 0.5f;
            // The root's Y=0 is the design waterline. Bow and stern sockets may sit on deck edges.
            center.y = 0f;
            float length = rawBow.z - rawStern.z;
            float deckHeight = art.InverseTransformPoint(deck.position).y;
            // Measure width in the model's own axes even when the live ship is turned or listing.
            float left = float.PositiveInfinity, right = float.NegativeInfinity;
            foreach (var renderer in near.renderers)
            {
                Bounds b = renderer.localBounds;
                Matrix4x4 m = art.worldToLocalMatrix * renderer.localToWorldMatrix;
                float x = m.MultiplyPoint3x4(b.center).x;
                float radius = Mathf.Abs(m.m00) * b.extents.x + Mathf.Abs(m.m01) * b.extents.y + Mathf.Abs(m.m02) * b.extents.z;
                left = Mathf.Min(left, x - radius);
                right = Mathf.Max(right, x + radius);
            }
            if (length <= 0.1f || deckHeight <= 0.1f || right - left <= 0.1f)
                throw new InvalidOperationException("Invalid bow/stern, waterline, deck or near-LOD width");
            Vector3 nativeCenter = frigate ? new Vector3(0f,-6f,2.715f) : new Vector3(0f,-7.10f,-6.91f);
            float actualDeckHeight = nativeDeckY - nativeCenter.y;
            var scale = new Vector3((frigate ? 15f : 21.84f) / (right - left),
                                    actualDeckHeight / deckHeight, (frigate ? 120.01f : 161.98f) / length);
            art.localScale = scale;
            art.localPosition = nativeCenter - Vector3.Scale(center, scale);
        }

        /// <summary>
        /// Core 0.0.32 (pure, checked offline): whether a renderer of the donor ship is suppressed under the signed hull.
        /// Every mesh or skinned mesh renderer is - whether or not it has a mesh yet (<paramref name="hasMeshName"/> is
        /// deliberately ignored: a mesh assigned late by a damage, LOD or livery pass must not slip through) - except
        /// Undertow's own pieces below the ship root, the kept native turrets and the native hangar door.
        /// </summary>
        internal static bool ShouldSuppressDonorKind(bool isMeshOrSkinned, bool hasMeshName, bool isOwnRelative, bool underKeptMount, bool isHangarDoor)
        {
            return isMeshOrSkinned && !isOwnRelative && !underKeptMount && !isHangarDoor;
        }

        /// <summary>Core 0.0.32: a donor renderer is switched off three ways (forced off, disabled, no shadow) so no game pass draws it.</summary>
        private static void SuppressDonorRenderer(Renderer r)
        {
            if (!r) return;
            r.forceRenderingOff = true;
            r.enabled = false;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }

        /// <summary>Whether something switched a suppressed donor renderer back on.</summary>
        private static bool DonorRendererShowing(Renderer r)
        {
            return r && (!r.forceRenderingOff || r.enabled || r.shadowCastingMode != ShadowCastingMode.Off);
        }

        /// <summary>Records a donor renderer's own state (once) and adds it to the suppressed set.</summary>
        private void Remember(Renderer r)
        {
            if (!r || donorStates.ContainsKey(r)) return;
            donorStates.Add(r, new DonorState { Enabled = r.enabled, ForcedOff = r.forceRenderingOff, Shadows = r.shadowCastingMode });
            hidden.Add(r);
        }

        /// <summary>Puts a donor renderer back as it was before the signed hull went on (visible, casting shadows).</summary>
        private void RestoreDonorRenderer(Renderer r)
        {
            if (!r) return;
            if (KeepDonorHidden(r.transform == transform, DonorMeshName(r), r.name))
            {
                SuppressDonorRenderer(r);
                return;
            }
            DonorState state;
            if (!donorStates.TryGetValue(r, out state)) state = new DonorState { Enabled = true, ForcedOff = false, Shadows = ShadowCastingMode.On };
            r.enabled = state.Enabled;
            r.forceRenderingOff = state.ForcedOff;
            r.shadowCastingMode = state.Shadows;
        }

        /// <summary>
        /// Whether a stock donor renderer is hidden under the signed hull (pure, checked offline). Core 0.0.28 did this on
        /// Fathom (Frigate1) only; from 0.0.30 on both classes every renderer outside the kept turret subtrees is hidden
        /// except the native hangar door (Dynamo-S's Destroyer1 deck, VLS, bridge and superstructure clipped through the
        /// signed foredeck). A kept turret mesh and Undertow's own renderers always stay visible.
        /// <paramref name="frigate"/> is kept for the callers; both classes answer alike.
        /// </summary>
        internal static bool ShouldHideDonorRenderer(string meshName, string objectName, bool frigate, bool underKeptMount)
        {
            if (underKeptMount) return false;
            // Undertow's own additions are never donor exterior
            if (objectName != null && (objectName.StartsWith("Undertow", StringComparison.Ordinal) ||
                objectName.StartsWith("UT_", StringComparison.Ordinal))) return false;
            if (HasWord(meshName, "hangarDoor") || HasWord(objectName, "hangarDoor")) return false;
            return true;
        }

        internal static bool KeepDonorHidden(bool isShipRoot, string meshName, string objectName)
        {
            return isShipRoot || string.Equals(meshName, "frigate1_hull", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(meshName, "destroyer1_hull", StringComparison.OrdinalIgnoreCase) ||
                ShouldSuppressDonorHangarDoor(meshName, objectName);
        }

        internal static bool ShouldSuppressDonorHangarDoor(string meshName, string objectName)
        {
            return HasWord(meshName, "hangarDoor") || HasWord(objectName, "hangarDoor");
        }

        internal static bool ShouldHideDonorRendererAtRoot(string meshName, string objectName, bool isShipRoot, bool frigate, bool underKeptMount)
        {
            if (isShipRoot) return true;
            if (ShouldSuppressDonorHangarDoor(meshName, objectName)) return !underKeptMount && !IsOwnName(objectName);
            return ShouldHideDonorRenderer(meshName, objectName, frigate, underKeptMount);
        }

        /// <summary>The renderers that draw donor meshes: mesh and skinned mesh renderers (not particles, lines or trails).</summary>
        private static bool IsDonorKind(Renderer renderer)
        {
            return renderer is MeshRenderer || renderer is SkinnedMeshRenderer;
        }

        private static string DonorMeshName(Renderer renderer)
        {
            var skinned = renderer as SkinnedMeshRenderer;
            if (skinned) return skinned.sharedMesh ? skinned.sharedMesh.name : null;
            var filter = renderer.GetComponent<MeshFilter>();
            return filter && filter.sharedMesh ? filter.sharedMesh.name : null;
        }

        private bool UnderKeptMount(Transform node)
        {
            if (mounts == null) return false;
            for (int m = 0; m < mounts.Length; m++)
                if (mounts[m] && node.IsChildOf(mounts[m])) return true;
            return false;
        }

        /// <summary>
        /// Not the donor's own: Undertow's hull, sections, seats, fittings and hangar (any ancestor named Undertow*, UT_*
        /// or Section_*), or another unit (an aircraft on the deck or in the hangar).
        /// </summary>
        private bool NotDonor(Transform node)
        {
            var unit = node.GetComponentInParent<Unit>();
            if (unit && ship && unit != ship) return true;
            // Core 0.0.31: the ship root itself is never tested. A spawned Fathom / Dynamo-S root is "UT_Fathom(Clone)" /
            // "UT_DynamoS(Clone)" - a UT_ name - and testing it marked every donor renderer Undertow's own, so nothing was
            // hidden ("Could not identify stock exterior") and both classes fell back to the stock frigate / destroyer.
            var names = new List<string>();
            bool reachedRoot = false;
            for (var t = node; t; t = t.parent)
            {
                names.Add(t.name);
                if (t == transform) { reachedRoot = true; break; }
            }
            // a detached part's hierarchy never reaches the ship: every name on its own chain is tested
            if (!reachedRoot) names.Add(null);
            return IsOwnRelativePath(names.ToArray());
        }

        /// <summary>
        /// Pure (Core 0.0.31): whether a node is one of Undertow's own pieces, given the names from the node up to and
        /// including the ship root (last element). The root - "UT_Fathom(Clone)" / "UT_DynamoS(Clone)" - is strictly
        /// excluded: only the node and its ancestors below the root count (UndertowSurfaceHull, Section_01,
        /// UndertowSurfaceDress, UT_Fittings, UndertowHangarInterior...).
        /// </summary>
        internal static bool IsOwnRelativePath(string[] ancestorNamesFromNodeToRoot)
        {
            if (ancestorNamesFromNodeToRoot == null) return false;
            for (int i = 0; i <= ancestorNamesFromNodeToRoot.Length - 2; i++)
                if (IsOwnName(ancestorNamesFromNodeToRoot[i])) return true;
            return false;
        }

        /// <summary>
        /// Pure (Core 0.0.31) audit of one donor renderer at a real transform path (node first, ship root last): hidden
        /// under the signed hull unless it is Undertow's own (below the root) or <see cref="ShouldHideDonorRenderer"/> keeps it.
        /// </summary>
        internal static bool ShouldHideDonorAtPath(string meshName, string[] ancestorNamesFromNodeToRoot, bool frigate, bool underKeptMount)
        {
            if (meshName == null || ancestorNamesFromNodeToRoot == null || ancestorNamesFromNodeToRoot.Length == 0) return false;
            if (IsOwnRelativePath(ancestorNamesFromNodeToRoot)) return false;
            return ShouldHideDonorRenderer(meshName, ancestorNamesFromNodeToRoot[0], frigate, underKeptMount);
        }

        /// <summary>A node name of Undertow's own pieces (pure): Undertow*, UT_* or a damage section Section_*.</summary>
        internal static bool IsOwnName(string name)
        {
            return name != null && (name.StartsWith("Undertow", StringComparison.Ordinal) || name.StartsWith("UT_", StringComparison.Ordinal) ||
                name.StartsWith("Section_", StringComparison.Ordinal));
        }

        /// <summary>
        /// Core 0.0.32, every <see cref="SweepSeconds"/> s for the ship's life: re-suppresses donor renderers something
        /// switched back on, and suppresses donor renderers spawned, re-enabled or given a mesh since (on the ship and on its
        /// detached parts).
        /// </summary>
        private void SweepLateDonors()
        {
            int again = 0, added = 0;
            for (int i = hidden.Count - 1; i >= 0; i--)
            {
                Renderer r = hidden[i];
                if (!r) { hidden.RemoveAt(i); donorStates.Remove(r); continue; }
                if (!DonorRendererShowing(r)) continue;
                SuppressDonorRenderer(r);
                again++;
            }
            foreach (var renderer in GetComponentsInChildren<Renderer>(true))
                if (HideIfDonor(renderer)) added++;
            if (nativeParts != null)
                foreach (var part in nativeParts)
                    if (part && part.IsDetached())
                        foreach (var renderer in part.GetComponentsInChildren<Renderer>(true))
                            if (HideIfDonor(renderer)) added++;
            reSuppressed += again;
            lateHidden += added;
            if ((again > 0 || added > 0) && UndertowPlugin.Log != null && Time.time >= nextEnforceLog)
            {
                nextEnforceLog = Time.time + 30f;
                UndertowPlugin.Log.LogInfo("Undertow donor suppression on " + name + ": " + lateHidden + " late donor renderers hidden, " +
                    reSuppressed + " re-suppressed after something switched them back on (" + hidden.Count + " suppressed)");
            }
        }

        private bool HideIfDonor(Renderer renderer)
        {
            if (!renderer || keptRenderers.Contains(renderer) || donorStates.ContainsKey(renderer)) return false;
            if (!IsDonorKind(renderer)) { keptRenderers.Add(renderer); return false; }
            if (hull && renderer.transform.IsChildOf(hull.transform)) { keptRenderers.Add(renderer); return false; }
            if (dressing && renderer.transform.IsChildOf(dressing)) { keptRenderers.Add(renderer); return false; }
            string meshName = DonorMeshName(renderer);
            bool kept = UnderKeptMount(renderer.transform);
            if (!ShouldSuppressDonorKind(true, meshName != null, NotDonor(renderer.transform), kept, false) ||
                !ShouldHideDonorRendererAtRoot(meshName, renderer.gameObject.name, renderer.transform == transform, frigate, kept))
            {
                keptRenderers.Add(renderer);
                return false;
            }
            Remember(renderer);
            SuppressDonorRenderer(renderer);
            return true;
        }

        /// <summary>
        /// Core 0.0.32: once, <see cref="AuditDelaySeconds"/> after install, lists every non-Undertow mesh / skinned mesh
        /// renderer on the ship that would still draw (outside the kept turrets), so a playtest log shows
        /// at once what is left visible.
        /// </summary>
        private void LogRemainingDonorRenderers()
        {
            var lines = new List<string>();
            var renderers = new HashSet<Renderer>(GetComponentsInChildren<Renderer>(true));
            if (nativeParts != null)
                foreach (var part in nativeParts)
                    if (part && part.IsDetached()) renderers.UnionWith(part.GetComponentsInChildren<Renderer>(true));
            foreach (var renderer in renderers)
            {
                if (!renderer || !IsDonorKind(renderer) || !renderer.enabled || renderer.forceRenderingOff || !renderer.gameObject.activeInHierarchy) continue;
                if (hull && renderer.transform.IsChildOf(hull.transform)) continue;
                if (NotDonor(renderer.transform) || UnderKeptMount(renderer.transform)) continue;
                string meshName = DonorMeshName(renderer);
                lines.Add(PathOf(renderer.transform) + " [" + (meshName ?? "no mesh") + "]");
            }
            if (UndertowPlugin.Log == null) return;
            if (lines.Count == 0)
            {
                UndertowPlugin.Log.LogInfo("Undertow " + name + ": 0 non-Undertow renderers still visible after install");
                return;
            }
            UndertowPlugin.Log.LogWarning("Undertow " + name + ": " + lines.Count + " non-Undertow renderers still visible after install: " +
                string.Join("; ", lines.ToArray()));
        }

        private string PathOf(Transform node)
        {
            string path = node.name;
            for (var t = node.parent; t && t != transform; t = t.parent) path = t.name + "/" + path;
            return path;
        }

        private static bool HasWord(string text, string word)
        {
            return text != null && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Only these meshes belong to the installed game's fixed outer hull and superstructure.
        // Moving turrets and doors, gameplay objects, colliders, lights and effects keep their native state.
        private static bool IsNativeExterior(string mesh, bool frigate)
        {
            // Both donor ships use this stock propeller. The signed hull includes its own propeller geometry.
            if (mesh.StartsWith("destroyer1_propeller", StringComparison.OrdinalIgnoreCase)) return true;
            if (!frigate) return mesh.StartsWith("destroyer1_hull", StringComparison.OrdinalIgnoreCase);
            if (mesh.StartsWith("frigate1_hangarDoor", StringComparison.OrdinalIgnoreCase)) return false;
            return mesh.StartsWith("frigate1_hull", StringComparison.OrdinalIgnoreCase) ||
                   mesh.StartsWith("frigate1_bow", StringComparison.OrdinalIgnoreCase) ||
                   mesh.StartsWith("frigate1_stern", StringComparison.OrdinalIgnoreCase) ||
                   mesh.StartsWith("frigate1_bridge", StringComparison.OrdinalIgnoreCase) ||
                   mesh.StartsWith("frigate1_hangar", StringComparison.OrdinalIgnoreCase) ||
                   mesh.StartsWith("frigate1_radar", StringComparison.OrdinalIgnoreCase) ||
                   mesh.StartsWith("frigate1_antenna", StringComparison.OrdinalIgnoreCase);
        }

        private void LateUpdate()
        {
            if (replaced && Time.time >= nextSweep)
            {
                nextSweep = Time.time + SweepSeconds;
                try { SweepLateDonors(); }
                catch (Exception ex) { nextSweep = Time.time + 10f; UndertowPlugin.Log.LogWarning("Undertow donor sweep: " + ex.Message); }
            }
            if (replaced && !audited && Time.time >= auditAt)
            {
                audited = true;
                try { LogRemainingDonorRenderers(); }
                catch (Exception ex) { UndertowPlugin.Log.LogWarning("Undertow donor audit: " + ex.Message); }
            }
            if (!replaced) return;
            if (sections != null) { sections.Refresh(); return; }
            if (Time.time < nextSectionCheck) return;
            nextSectionCheck = Time.time + 0.25f;
            // Older packs only supply an intact hull. Their native sections handle a real split.
            bool detached = false;
            foreach (var section in supportedSections)
                if (!section || section.IsDetached()) { detached = true; break; }
            if (!detached) return;
            OnSectionDetached(null);
        }

        private void OnSectionDetached(UnitPart section)
        {
            if (sections != null) { sections.Refresh(); return; }
            Restore();
            enabled = false;
        }

        private void Restore(bool keepDetached = false)
        {
            if (sections != null) { sections.Release(keepDetached); sections = null; }
            if (hull) { hull.SetActive(false); Destroy(hull); }
            hull = null;
            if (replaced)
            {
                foreach (var section in supportedSections) if (section) section.OnDetach -= OnSectionDetached;
                foreach (var old in hidden)
                    if (old && (!keepDetached || old.transform.IsChildOf(transform))) RestoreDonorRenderer(old);
                for (int i = 0; i < mounts.Length; i++)
                {
                    var m = mounts[i];
                    var seat = seats[i];
                    if (keepDetached && seat && !seat.IsChildOf(transform)) continue;
                    if (m && seat && m.parent == seat && parents[i]) m.SetParent(parents[i],false);
                    if (m && m.parent == parents[i] && (!keepDetached || m.IsChildOf(transform)))
                        m.localPosition = originalPositions[i];
                    if (seat) Destroy(seat.gameObject);
                }
                if (oldDress) oldDress.SetActive(true);
            }
            replaced = false;
        }

        private void OnDestroy() { Restore(sections != null && replaced); }
    }
}
