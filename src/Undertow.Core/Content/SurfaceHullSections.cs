using System;
using System.Collections.Generic;
using UnityEngine;
using Undertow.Visuals;
using System.IO;

namespace Undertow.Content
{
    // Each independently authored section is parented to its matching native ShipPart.
    // Game physics and networking already move this transform on the local and remote simulators.
    internal sealed class SurfaceHullSections
    {
        internal sealed class Piece
        {
            internal ShipPart Native;
            internal GameObject View;
            internal Transform Island;
            internal SurfaceHullPaint Paint;
            internal float FullHealth;
            internal bool Destroyed;
            // The inactive view may never receive OnDestroy. Keep the mesh key even
            // if Unity has already torn down its child component during ship removal.
            internal readonly Dictionary<Mesh, SectionMeshLifetime> OwnedMeshes = new Dictionary<Mesh, SectionMeshLifetime>();
        }
        internal sealed class Seam
        {
            internal Piece Own, Other;
            internal Renderer Cap;
        }
        private readonly Dictionary<string,Piece> pieces = new Dictionary<string,Piece>(StringComparer.Ordinal);
        private readonly List<Seam> seams = new List<Seam>();
        private readonly Transform owner;
        private readonly GameObject intact;
        private readonly Ship shipState;
        private readonly SurfaceHullPaint intactPaint;
        private bool showing;
        internal bool Showing { get { return showing; } }
        internal IEnumerable<Seam> Seams { get { return seams; } }

        internal SurfaceHullSections(Transform ship, GameObject hull)
        {
            owner = ship;
            intact = hull;
            shipState = ship.GetComponent<Ship>();
            intactPaint = new SurfaceHullPaint(hull);
        }

        private static Dictionary<string,ShipPart> Index(ShipPart[] rows, Transform root)
        {
            var result = new Dictionary<string,ShipPart>(StringComparer.Ordinal);
            foreach (var part in rows)
                if (part) result.Add(part.transform == root ? "Root" : part.name, part);
            return result;
        }

        internal void Prepare(GameObject prefab, Transform template, ShipPart[] native, int expected)
        {
            if (prefab.transform.childCount != expected)
                throw new InvalidOperationException("Invalid section set on " + prefab.name);
            var original = Index(template.GetComponentsInChildren<ShipPart>(true),template);
            var current = Index(native,owner);
            foreach (Transform source in prefab.transform)
            {
                if (!source.name.StartsWith("Section_",StringComparison.Ordinal))
                    throw new InvalidOperationException("Unrecognised section " + source.name);
                string id = source.name.Substring(8);
                ShipPart rest, live;
                if (!original.TryGetValue(id,out rest)) throw new InvalidOperationException("Unknown native section " + id);
                current.TryGetValue(id,out live);
                var piece = new Piece { Native = live, FullHealth = rest.hitPoints };
                pieces.Add(id,piece);
                if (!live) continue; // The game may already have disposed of this section on a late join.
                var view = UnityEngine.Object.Instantiate(source.gameObject,live.transform,false);
                piece.View = view;
                piece.Paint = new SurfaceHullPaint(view);
                view.name = source.name;
                view.SetActive(false);
                // Use the template bind pose even if the current part has already moved away.
                var art = intact.transform;
                view.transform.localPosition = rest.transform.InverseTransformPoint(template.TransformPoint(art.localPosition));
                view.transform.localRotation = Quaternion.Inverse(rest.transform.rotation) * template.rotation * art.localRotation;
                var from = template.lossyScale;
                var to = rest.transform.lossyScale;
                view.transform.localScale = Vector3.Scale(art.localScale,new Vector3(from.x/to.x,from.y/to.y,from.z/to.z));
                var lod = view.GetComponent<LODGroup>();
                if (!lod || lod.lodCount != 3) throw new InvalidOperationException("Missing section LODs on " + id);
            }
            foreach (var piece in pieces.Values)
            {
                if (!piece.View) continue;
                foreach (var renderer in piece.View.GetComponentsInChildren<Renderer>(true))
                {
                    // 0.0.30: the sections still carry the old static lockers, 324 slots and ATR-10 boxes; the animated
                    // fittings (SurfaceFittings) ride the live ShipParts instead, so a damaged ship never shows them again
                    if (IsReplacedStaticFitting(renderer.name))
                    {
                        renderer.forceRenderingOff = true;
                        HiddenStatic++;
                        continue;
                    }
                    if (!renderer.name.StartsWith("Cap_",StringComparison.Ordinal)) continue;
                    string id = renderer.name.Substring(4);
                    Piece neighbor;
                    if (!pieces.TryGetValue(id,out neighbor))
                        throw new InvalidOperationException("Missing adjacent section " + id);
                    seams.Add(new Seam { Own = piece, Other = neighbor, Cap = renderer });
                    renderer.forceRenderingOff = true;
                }
            }
        }

        /// <summary>Static fitting renderers hidden on the section views (0.0.30).</summary>
        internal int HiddenStatic { get; private set; }

        /// <summary>
        /// A section's static fitting that an animated SurfaceFittings group replaces (pure): every LOD of *_fit_lockers
        /// (the old vertical NM-2 / MD-6 boxes), 324 slots, ATR-10 turrets and ASW VLS hatches.
        /// </summary>
        internal static bool IsReplacedStaticFitting(string name)
        {
            return SurfaceFittings.IsStaticFitting(name, "lockers") || SurfaceFittings.IsStaticFitting(name, "slot324") ||
                   SurfaceFittings.IsStaticFitting(name, "atr10") || SurfaceFittings.IsStaticFitting(name, "vls_rdt22") ||
                   SurfaceFittings.IsStaticFitting(name, "vls_ashm300t");
        }

        private static bool InDynamoLowerMidships(Vector3 p)
        {
            return p.y >= -10.22f && p.y < 11.33f && p.z >= -26.49f && p.z <= -10.82f && Math.Abs(p.x) <= 10.30f;
        }

        // Legacy face-owner audit for V033. The live rebuild clips with SurfaceCuts.
        internal static Dictionary<string, int[]> PartitionTrianglesBySection(Vector3[] vertices, int[] triangles, bool frigate)
        {
            var groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                Vector3 center = (vertices[a] + vertices[b] + vertices[c]) / 3f;
                string id;
                // The Dynamo's rebuilt radar crown sits below the donor tower. Its lower
                // midships plating also shares the missile battery's footprint.
                if (!frigate && center.y >= 19.8f && center.y <= 32.71f && center.z >= -2.5f && center.z <= 7.83f &&
                    center.x >= -5.37f && center.x <= 5.60f)
                    id = "Hull_Radar";
                // Long plating triangles span adjacent stations. An edge on the midships
                // frame belongs to it even when the centroid falls outside its short box.
                else if (!frigate && (InDynamoLowerMidships(center) ||
                    (InDynamoLowerMidships(vertices[a]) ? 1 : 0) + (InDynamoLowerMidships(vertices[b]) ? 1 : 0) +
                    (InDynamoLowerMidships(vertices[c]) ? 1 : 0) >= 2))
                    id = "Hull_CR";
                else id = SurfaceFittings.ChooseFittingSection(frigate, center, null) ?? "Root";
                List<int> faces;
                if (!groups.TryGetValue(id, out faces)) groups.Add(id, faces = new List<int>());
                faces.Add(a);
                faces.Add(b);
                faces.Add(c);
            }
            var result = new Dictionary<string, int[]>(StringComparer.Ordinal);
            foreach (var group in groups) result.Add(group.Key, group.Value.ToArray());
            return result;
        }

        private Material structure, plating;
        private static Material fallback;
        internal void DonorMaterials(IEnumerable<Renderer> originals)
        {
            foreach (var r in originals)
            {
                if (!r) continue;
                foreach (var material in r.sharedMaterials)
                {
                    if (!material) continue;
                    if (material.name.IndexOf("ship_structure", StringComparison.OrdinalIgnoreCase) >= 0) structure = material;
                    if (material.name.IndexOf("hull", StringComparison.OrdinalIgnoreCase) >= 0) plating = material;
                }
            }
        }

        private static Material Interior()
        {
            if (fallback) return fallback;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            fallback = new Material(shader) { name = "Undertow.Breakup.Interior" };
            fallback.SetColor(fallback.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", new Color(.22f,.23f,.24f));
            using (var stream = MeshResource.Open("Undertow.Breakup.submarine.inside.png"))
                if (stream != null)
                {
                    using (var data = new MemoryStream())
                    {
                        stream.CopyTo(data);
                        var texture = new Texture2D(2,2);
                        if (ImageConversion.LoadImage(texture,data.ToArray(),true))
                            fallback.SetTexture(fallback.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex",texture);
                        else UnityEngine.Object.Destroy(texture);
                    }
                }
            return fallback;
        }

        private static Renderer Install(Piece piece, string label, Mesh mesh, Material[] materials)
        {
            var view = piece.View;
            var node = new GameObject(label) { layer = view.layer };
            node.transform.SetParent(view.transform, false);
            var lifetime = node.AddComponent<SectionMeshLifetime>();
            lifetime.Owned = mesh;
            piece.OwnedMeshes.Add(mesh, lifetime);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            return renderer;
        }

        private static void DisposePieceMeshes(Piece piece)
        {
            foreach (var entry in piece.OwnedMeshes)
            {
                var lifetime = entry.Value;
                if (lifetime)
                {
                    lifetime.Owned = null;
                    // A rebuild keeps the view, but replaces its generated children.
                    lifetime.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(lifetime.gameObject);
                }
                var mesh = entry.Key;
                if (mesh) UnityEngine.Object.Destroy(mesh);
            }
            piece.OwnedMeshes.Clear();
        }

        internal void RebuildFromCarvedHull(LODGroup intactLods, bool frigate)
        {
            SectionGeometry.Family family;
            using (var json = new StreamReader(MeshResource.Open("Undertow.Breakup.json")))
                family = SectionGeometry.ReadFamily(json.ReadToEnd(), "surface");
            seams.Clear();
            foreach (var piece in pieces.Values)
            {
                DisposePieceMeshes(piece);
                if (piece.View)
                    foreach (var r in piece.View.GetComponentsInChildren<Renderer>(true))
                        r.forceRenderingOff = true;
            }

            LOD[] source = intactLods.GetLODs();
            for (int level = 0; level < source.Length; level++)
            {
                var cuts = new SurfaceCuts(frigate);
                var slots = new List<Material>();
                foreach (var renderer in source[level].renderers)
                {
                    if (IsReplacedStaticFitting(renderer.name)) continue;
                    var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    var vertices = mesh.vertices;
                    var normals = mesh.normals;
                    var uv = mesh.uv;
                    var materials = renderer.sharedMaterials;
                    Matrix4x4 art = intact.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
                    Matrix4x4 normalMatrix = art.inverse.transpose;
                    var data = new SectionGeometry.Vertex[vertices.Length];
                    for (int i = 0; i < vertices.Length; i++)
                        data[i] = new SectionGeometry.Vertex { P = art.MultiplyPoint3x4(vertices[i]),
                            N = i < normals.Length ? normalMatrix.MultiplyVector(normals[i]).normalized : Vector3.up,
                            UV = i < uv.Length ? uv[i] : Vector2.zero, Tint = Color.white, T = new Vector4(1,0,0,1) };
                    for (int slot = 0; slot < mesh.subMeshCount; slot++)
                    {
                        int index = slots.IndexOf(materials[slot]);
                        if (index < 0) { index = slots.Count; slots.Add(materials[slot]); }
                        if (!plating && renderer.name.EndsWith("_hull",StringComparison.Ordinal)) plating = materials[slot];
                        int[] tri = mesh.GetTriangles(slot);
                        for (int k=0; k<tri.Length; k+=3)
                            cuts.Triangle(data[tri[k]],data[tri[k+1]],data[tri[k+2]],index);
                    }
                }
                cuts.Seal();
                var capMaterials = new[] { structure ? structure : Interior(), plating ? plating : slots[0] };
                foreach (var part in pieces)
                {
                    var view = part.Value.View;
                    if (!view) continue;
                    var group = view.GetComponent<LODGroup>();
                    var lods = group.GetLODs();
                    var renderers = new List<Renderer>();
                    SectionGeometry.Geometry shell;
                    if (cuts.Shells.TryGetValue(part.Key, out shell))
                        renderers.Add(Install(part.Value, "Rebuilt_LOD"+level, shell.Bake(view.name+"_LOD"+level,slots.Count),slots.ToArray()));
                    foreach (var join in cuts.Joints)
                    {
                        bool low = join.Low == part.Key;
                        if (!low && join.High != part.Key) continue;
                        string neighbor = low ? join.High : join.Low;
                        var geo = new SectionGeometry.Geometry();
                        string key = join.Low + "/" + join.High;
                        SectionGeometry.MakeEnd(geo, join.Outline, low ? join.Normal : -join.Normal, family, key, level);
                        if (!geo.HasFaces) continue;
                        var cap = Install(part.Value, "Cap_"+neighbor, geo.Bake(key+"_LOD"+level,2),capMaterials);
                        cap.forceRenderingOff = true;
                        seams.Add(new Seam { Own = part.Value, Other = pieces[neighbor], Cap = cap });
                        renderers.Add(cap);
                    }
                    lods[level].renderers = renderers.ToArray();
                    group.SetLODs(lods);
                    if (level == source.Length - 1) group.RecalculateBounds();
                }
            }
        }

        internal void Refresh()
        {
            bool split = false, partial = false, visibilityChanged = false;
            bool disabled = shipState && shipState.disabled;
            foreach (var piece in pieces.Values)
            {
                var part = piece.Native;
                bool present = part && part.gameObject.activeInHierarchy;
                bool loose = !present || part.IsDetached() || !part.transform.IsChildOf(owner);
                Transform previous = piece.Island;
                bool wasDestroyed = piece.Destroyed;
                piece.Island = !present ? null : (loose ? (part.rb ? part.rb.transform : part.transform.root) : owner);
                piece.Destroyed = !present || (piece.FullHealth > 0f && part.hitPoints <= 0f);
                if (previous != piece.Island || wasDestroyed != piece.Destroyed) visibilityChanged = true;
                if (loose || piece.Destroyed) split = true;
                float damage = part && piece.FullHealth>0f ? 1f-Mathf.Clamp01(part.hitPoints/piece.FullHealth) : 0f;
                if (damage>0.001f) partial=true;
                if (piece.Paint != null) piece.Paint.Set(Mathf.Min(disabled ? 0.68f : 1f,1f-0.46f*damage));
            }
            // On an intact disabled ship the same whole-ship model carries the subdued finish.
            // Local HP changes use assembled sections so healthy neighbours retain their original colours.
            bool sectional = split || (partial && !disabled);
            intactPaint.Set(disabled ? 0.68f : 1f);
            if (!visibilityChanged && sectional == showing) return;
            if (sectional != showing)
            {
                intact.SetActive(!sectional);
                foreach (var piece in pieces.Values) if (piece.View) piece.View.SetActive(sectional);
                showing = sectional;
            }
            if (!sectional)
            {
                // an intact ship never shows a fracture cap
                foreach (var seam in seams)
                    if (seam.Cap && !seam.Cap.forceRenderingOff) seam.Cap.forceRenderingOff = true;
                return;
            }
            foreach (var seam in seams)
                if (seam.Cap) seam.Cap.forceRenderingOff = seam.Own.Island == seam.Other.Island &&
                    !seam.Own.Destroyed && !seam.Other.Destroyed;
        }

        internal void Release(bool keepDetached)
        {
            foreach (var piece in pieces.Values)
            {
                if (keepDetached && piece.Native && piece.Native.IsDetached() && showing) continue;
                DisposePieceMeshes(piece);
                if (!piece.View) continue;
                piece.View.SetActive(false);
                UnityEngine.Object.Destroy(piece.View);
            }
            pieces.Clear();
            seams.Clear();
        }
    }

    internal sealed class SectionMeshLifetime : MonoBehaviour
    {
        internal Mesh Owned;
        private void OnDestroy() { if (Owned) Destroy(Owned); }
    }
}

