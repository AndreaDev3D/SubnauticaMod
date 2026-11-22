using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // A click area for one or more named parts of a piece's model: a thin box over the parts as seen from the front
    // (+Z), placed in front of them and of every collider of the piece that overlaps them, so the piece's own
    // colliders never cover it.
    public static class ClickBox
    {
        // null when none of the parts is in the model
        public static GameObject Make(GameObject piece, string boxName, float pad, params string[] partNames)
        {
            if (!PartBounds(piece, partNames, out var bounds))
                return null;
            bounds.Expand(new Vector3(pad * 2f, pad * 2f, 0f));

            var front = bounds.max.z;
            foreach (var other in piece.GetComponentsInChildren<BoxCollider>(true))
            {
                var centre = piece.transform.InverseTransformPoint(other.transform.TransformPoint(other.center));
                var half = other.size * 0.5f;
                var overlaps = centre.y - half.y < bounds.max.y && centre.y + half.y > bounds.min.y
                    && centre.x - half.x < bounds.max.x && centre.x + half.x > bounds.min.x;
                if (overlaps)
                    front = Mathf.Max(front, centre.z + half.z);
            }

            var holder = new GameObject(boxName);
            holder.transform.SetParent(piece.transform, false);
            var box = holder.AddComponent<BoxCollider>();
            const float depth = 0.06f;
            box.center = new Vector3(bounds.center.x, bounds.center.y, front + 0.04f - depth * 0.5f);
            box.size = new Vector3(bounds.size.x, bounds.size.y, depth);
            return holder;
        }

        // The same for parts that lie flat and are pressed from above (a pad on a shelf): a low slab over the parts
        // as seen from above, on top of them and of every collider of the piece under it.
        public static GameObject MakeOnTop(GameObject piece, string boxName, float pad, float height, params string[] partNames)
        {
            if (!PartBounds(piece, partNames, out var bounds))
                return null;
            bounds.Expand(new Vector3(pad * 2f, 0f, pad * 2f));

            var top = bounds.max.y;
            foreach (var other in piece.GetComponentsInChildren<BoxCollider>(true))
            {
                var centre = piece.transform.InverseTransformPoint(other.transform.TransformPoint(other.center));
                var half = other.size * 0.5f;
                var under = centre.z - half.z < bounds.max.z && centre.z + half.z > bounds.min.z
                    && centre.x - half.x < bounds.max.x && centre.x + half.x > bounds.min.x
                    && centre.y - half.y < bounds.max.y + 0.05f;   // not what hangs well above it
                if (under)
                    top = Mathf.Max(top, centre.y + half.y);
            }

            var holder = new GameObject(boxName);
            holder.transform.SetParent(piece.transform, false);
            var box = holder.AddComponent<BoxCollider>();
            box.center = new Vector3(bounds.center.x, top + height * 0.5f + 0.005f, bounds.center.z);
            box.size = new Vector3(bounds.size.x, height, bounds.size.z);
            return holder;
        }

        // the named parts' box in the piece's own space; false when none of them is in the model
        private static bool PartBounds(GameObject piece, string[] partNames, out Bounds bounds)
        {
            var found = false;
            bounds = new Bounds();
            foreach (var part in piece.GetComponentsInChildren<Transform>(true))
            {
                if (System.Array.IndexOf(partNames, part.name) < 0)
                    continue;
                var mesh = part.GetComponent<MeshFilter>();
                if (mesh == null || mesh.sharedMesh == null)
                    continue;

                // the part's box in the piece's own space (the prefab is inactive here, so renderer bounds are not usable)
                var local = mesh.sharedMesh.bounds;
                for (var i = 0; i < 8; i++)
                {
                    var corner = local.center + Vector3.Scale(local.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var point = piece.transform.InverseTransformPoint(part.TransformPoint(corner));
                    if (found)
                        bounds.Encapsulate(point);
                    else
                        bounds = new Bounds(point, Vector3.zero);
                    found = true;
                }
            }
            return found;
        }
    }
}
