using System.Collections.Generic;
using UnityEngine;

namespace AD3D_VehicleSolution.Runtime
{
    // Small helpers that work on inactive objects too (a prefab under construction is inactive, and Renderer.bounds /
    // Collider.bounds are empty there), so everything is measured from the meshes and collider shapes themselves.
    public static class Geometry
    {
        // The meshes under t (MeshFilter and SkinnedMeshRenderer), in space's local coordinates.
        // filter: which renderers count (null = all). False when there is no mesh.
        public static bool MeshBounds(Transform t, Transform space, out Bounds bounds, System.Func<Renderer, bool> filter = null)
        {
            bounds = default;
            var any = false;
            foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (mesh == null)
                    continue;
                if (filter != null)
                {
                    var r = mf.GetComponent<Renderer>();
                    if (r == null || !filter(r))
                        continue;
                }
                Encapsulate(ref bounds, ref any, mesh.bounds, mf.transform, space);
            }
            foreach (var smr in t.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || (filter != null && !filter(smr)))
                    continue;
                Encapsulate(ref bounds, ref any, mesh.bounds, smr.transform, space);
            }
            return any;
        }

        // The same over several objects
        public static bool MeshBounds(IEnumerable<Renderer> renderers, Transform space, out Bounds bounds)
        {
            bounds = default;
            var any = false;
            foreach (var r in renderers)
            {
                if (r == null)
                    continue;
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer smr)
                    mesh = smr.sharedMesh;
                else
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf != null)
                        mesh = mf.sharedMesh;
                }
                if (mesh != null)
                    Encapsulate(ref bounds, ref any, mesh.bounds, r.transform, space);
            }
            return any;
        }

        private static void Encapsulate(ref Bounds bounds, ref bool any, Bounds local, Transform from, Transform space)
        {
            var c = local.center;
            var e = local.extents;
            for (var i = 0; i < 8; i++)
            {
                var corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                var p = space.InverseTransformPoint(from.TransformPoint(corner));
                if (!any)
                {
                    bounds = new Bounds(p, Vector3.zero);
                    any = true;
                }
                else
                    bounds.Encapsulate(p);
            }
        }

        // The middle of a collider's shape, in world space (works while inactive)
        public static Vector3 ColliderCentre(Collider c)
        {
            switch (c)
            {
                case BoxCollider b: return b.transform.TransformPoint(b.center);
                case SphereCollider s: return s.transform.TransformPoint(s.center);
                case CapsuleCollider cap: return cap.transform.TransformPoint(cap.center);
                case MeshCollider m when m.sharedMesh != null: return m.transform.TransformPoint(m.sharedMesh.bounds.center);
                default: return c.transform.position;
            }
        }

        public static string Path(Transform t, Transform root)
        {
            if (t == null)
                return "(none)";
            var parts = new List<string>();
            for (var p = t; p != null; p = p.parent)
            {
                parts.Add(p.name);
                if (p == root)
                    break;
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        public static string V(Vector3 v) => $"({v.x:0.000}, {v.y:0.000}, {v.z:0.000})";

        // A part of the model by name: the exact name first, then Blender/Unity duplicate spellings
        // ("VB_Eye.001", "VB_Eye (1)"). Only under model, never in the rest of the vehicle.
        public static Transform FindPart(Transform model, string name)
        {
            Transform loose = null;
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name)
                    return t;
                if (loose == null && (t.name.StartsWith(name + ".") || t.name.StartsWith(name + " (")))
                    loose = t;
            }
            return loose;
        }
    }
}
