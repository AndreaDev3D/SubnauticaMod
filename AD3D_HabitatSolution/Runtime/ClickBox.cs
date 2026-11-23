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

        // The same for a part on a sloped face (a button on the Jukebox's deck), where neither of the above fits: Make
        // puts its box in front of the whole piece at the part's height, which a player looking down at a deck sees
        // over, and MakeOnTop puts it on top of the piece's collider. This one lies on the part's own face, across
        // its outward direction (see FaceOutward). If the piece's own colliders stand between that face and a player
        // standing standOff in front of the piece with eyes at eyeHeight (the look ray enters one of them first, as
        // with a single box collider round the whole body), the box is moved out along that look ray to just in front
        // of where it enters, facing the player, so the ray always meets the click area first. Only solid colliders
        // count (the game's targeting skips triggers off the Useable layer), and not other click areas. Mesh
        // colliders are taken as their bounding box (the prefab is inactive, so physics cannot be asked).
        public static GameObject MakeOnFace(GameObject piece, string boxName, float pad, Vector3 outward,
            float eyeHeight, float standOff, string partName)
        {
            var part = FindPart(piece, partName);
            var corners = new System.Collections.Generic.List<Vector3>();
            if (part == null || !Corners(piece, part, corners))
                return null;
            if (outward.sqrMagnitude < 0.5f)
                outward = FaceOutward(piece, part, out _, eyeHeight, standOff);
            if (outward.sqrMagnitude < 0.5f)
                return Make(piece, boxName, pad, partName);

            // the part's extent in its face's own frame: z out of the face, y up the slope
            var n = outward.normalized;
            var up = Vector3.ProjectOnPlane(Vector3.up, n);
            if (up.sqrMagnitude < 0.0001f)
                up = Vector3.ProjectOnPlane(Vector3.back, n);
            var turn = Quaternion.LookRotation(n, up.normalized);
            var back = Quaternion.Inverse(turn);
            var min = Vector3.one * float.MaxValue;
            var max = Vector3.one * float.MinValue;
            foreach (var corner in corners)
            {
                var local = back * corner;
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
            }
            const float thickness = 0.02f;   // 5 mm into the part, 15 mm out of it
            const float sink = 0.005f;
            var size = new Vector3(max.x - min.x + pad * 2f, max.y - min.y + pad * 2f, thickness);
            var middle = new Vector2((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f);
            var onFace = turn * new Vector3(middle.x, middle.y, max.z + thickness * 0.5f - sink);
            var outer = turn * new Vector3(middle.x, middle.y, max.z + thickness - sink);

            // what a standing player's look ray at the face passes through first
            var eye = new Vector3(outer.x, eyeHeight, Mathf.Max(ModelFront(piece), outer.z) + standOff);
            var nearest = 1f;
            Collider blocker = null;
            foreach (var collider in piece.GetComponentsInChildren<Collider>(true))
            {
                if (collider.isTrigger || collider.GetComponent<IHandTarget>() != null)
                    continue;
                if (EnterAt(piece, collider, eye, outer, out var at) && at < nearest)
                {
                    nearest = at;
                    blocker = collider;
                }
            }

            var holder = new GameObject(boxName);
            holder.transform.SetParent(piece.transform, false);
            var box = holder.AddComponent<BoxCollider>();
            box.size = size;
            if (blocker == null || nearest > 0.999f)
            {
                holder.transform.localPosition = onFace;
                holder.transform.localRotation = turn;
                Plugin.Logger.LogInfo($"{boxName}: click area on the face of '{partName}' (outward {n.x:0.00} {n.y:0.00} {n.z:0.00})");
                return holder;
            }
            var ray = outer - eye;
            var direction = ray.normalized;
            var place = eye + ray * nearest - direction * (thickness * 0.5f + 0.01f);
            var facingUp = Vector3.ProjectOnPlane(Vector3.up, direction);
            holder.transform.localPosition = place;
            holder.transform.localRotation = facingUp.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(-direction, facingUp.normalized) : Quaternion.LookRotation(-direction);
            Plugin.Logger.LogInfo($"{boxName}: '{blocker.name}' ({blocker.GetType().Name}) stands in front of '{partName}' for a player " +
                $"standing {standOff:0.#} m away: click area moved {(outer - place).magnitude * 100f:0} cm out along the look ray");
            return holder;
        }

        // The way a part's face looks (out of the piece), in the piece's own space, from the part's geometry rather
        // than from its axes (the FBX import may have turned those): 1) the part's origin sits at the centre of its
        // face, so the way from the middle of its mesh to its origin; 2) when that is too short (a flat part), the
        // largest group of its triangles facing a player standing in front, if the mesh can be read; 3) of its own
        // six axes, the one turned most toward that player. Zero when the part has no mesh.
        public static Vector3 FaceOutward(GameObject piece, Transform part, out string how, float eyeHeight = 1.6f, float standOff = 1f)
        {
            how = "none";
            var filter = part != null ? part.GetComponent<MeshFilter>() : null;
            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
                return Vector3.zero;
            var space = piece.transform;
            var origin = space.InverseTransformPoint(part.position);
            var eye = new Vector3(origin.x, eyeHeight, ModelFront(piece) + standOff);
            var toEye = (eye - origin).normalized;

            var middle = space.InverseTransformPoint(part.TransformPoint(mesh.bounds.center));
            var way = origin - middle;
            if (way.magnitude > 0.001f && Vector3.Dot(way.normalized, toEye) > 0.1f)
            {
                how = "origin vs middle";
                return way.normalized;
            }

            if (mesh.isReadable && mesh.triangles.Length / 3 <= 20000)
            {
                var vertices = mesh.vertices;
                var normals = mesh.normals;
                var triangles = mesh.triangles;
                var groups = new System.Collections.Generic.List<Vector3>();   // area-weighted direction of each group
                for (var t = 0; t + 2 < triangles.Length; t += 3)
                {
                    var a = space.InverseTransformPoint(part.TransformPoint(vertices[triangles[t]]));
                    var b = space.InverseTransformPoint(part.TransformPoint(vertices[triangles[t + 1]]));
                    var c = space.InverseTransformPoint(part.TransformPoint(vertices[triangles[t + 2]]));
                    var cross = Vector3.Cross(b - a, c - a);
                    if (cross.sqrMagnitude < 1e-14f)
                        continue;
                    if (normals != null && normals.Length == vertices.Length)
                    {
                        // the mesh's own normals say which side is out (a mirrored import flips the winding)
                        var said = space.InverseTransformDirection(part.TransformDirection(
                            normals[triangles[t]] + normals[triangles[t + 1]] + normals[triangles[t + 2]]));
                        if (Vector3.Dot(said, cross) < 0f)
                            cross = -cross;
                    }
                    var direction = cross.normalized;
                    var area = cross.magnitude * 0.5f;
                    var joined = false;
                    for (var g = 0; g < groups.Count && !joined; g++)
                    {
                        if (Vector3.Dot(groups[g].normalized, direction) > 0.985f)
                        {
                            groups[g] += direction * area;
                            joined = true;
                        }
                    }
                    if (!joined)
                        groups.Add(direction * area);
                }
                var best = Vector3.zero;
                foreach (var group in groups)
                    if (Vector3.Dot(group.normalized, toEye) > 0.2f && group.magnitude > best.magnitude)
                        best = group;
                if (best.sqrMagnitude > 0f)
                {
                    how = "largest face toward the player";
                    return best.normalized;
                }
            }

            var axes = new[] { part.right, -part.right, part.up, -part.up, part.forward, -part.forward };
            var pick = Vector3.zero;
            var score = float.MinValue;
            foreach (var axis in axes)
            {
                var local = space.InverseTransformDirection(axis).normalized;
                var dot = Vector3.Dot(local, toEye);
                if (dot > score)
                {
                    score = dot;
                    pick = local;
                }
            }
            how = "own axis nearest the player";
            return pick;
        }

        // where along eye -> target (0..1) the segment enters a collider (its box), false when it does not, or when
        // the eye is inside it
        private static bool EnterAt(GameObject piece, Collider collider, Vector3 eye, Vector3 target, out float at)
        {
            at = 1f;
            Vector3 centre, size;
            switch (collider)
            {
                case BoxCollider b:
                    centre = b.center;
                    size = b.size;
                    break;
                case SphereCollider s:
                    centre = s.center;
                    size = Vector3.one * s.radius * 2f;
                    break;
                case CapsuleCollider c:
                    centre = c.center;
                    size = Vector3.one * c.radius * 2f;
                    size[Mathf.Clamp(c.direction, 0, 2)] = Mathf.Max(c.height, c.radius * 2f);
                    break;
                case MeshCollider m when m.sharedMesh != null:
                    centre = m.sharedMesh.bounds.center;
                    size = m.sharedMesh.bounds.size;
                    break;
                default:
                    return false;
            }
            var from = collider.transform.InverseTransformPoint(piece.transform.TransformPoint(eye));
            var to = collider.transform.InverseTransformPoint(piece.transform.TransformPoint(target));
            var way = to - from;
            var low = centre - size * 0.5f;
            var high = centre + size * 0.5f;
            float enter = 0f, leave = 1f;
            for (var i = 0; i < 3; i++)
            {
                if (Mathf.Abs(way[i]) < 1e-7f)
                {
                    if (from[i] < low[i] || from[i] > high[i])
                        return false;
                    continue;
                }
                var u = (low[i] - from[i]) / way[i];
                var v = (high[i] - from[i]) / way[i];
                if (u > v)
                {
                    var swap = u;
                    u = v;
                    v = swap;
                }
                enter = Mathf.Max(enter, u);
                leave = Mathf.Min(leave, v);
                if (enter > leave)
                    return false;
            }
            if (enter <= 0f)
                return false;
            at = enter;
            return true;
        }

        // the front of the model (its largest z), in the piece's own space
        private static float ModelFront(GameObject piece)
        {
            var model = piece.transform.childCount > 0 ? piece.transform.GetChild(0) : piece.transform;
            var corners = new System.Collections.Generic.List<Vector3>();
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
                Corners(piece, filter.transform, corners);
            var front = 0f;
            foreach (var corner in corners)
                front = Mathf.Max(front, corner.z);
            return front;
        }

        // a part of the model by name (the first child), or of the whole piece
        private static Transform FindPart(GameObject piece, string partName)
        {
            var model = piece.transform.childCount > 0 ? piece.transform.GetChild(0) : piece.transform;
            foreach (var part in model.GetComponentsInChildren<Transform>(true))
                if (part.name == partName)
                    return part;
            foreach (var part in piece.GetComponentsInChildren<Transform>(true))
                if (part.name == partName)
                    return part;
            return null;
        }

        // the eight corners of a part's mesh box, in the piece's own space; false when it has no mesh
        private static bool Corners(GameObject piece, Transform part, System.Collections.Generic.List<Vector3> corners)
        {
            var filter = part.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                return false;
            var local = filter.sharedMesh.bounds;
            for (var i = 0; i < 8; i++)
            {
                var corner = local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                corners.Add(piece.transform.InverseTransformPoint(part.TransformPoint(corner)));
            }
            return true;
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
