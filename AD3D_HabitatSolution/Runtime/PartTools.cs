using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // Small helpers shared by the Laboratory and the bathroom pieces.
    public static class PartTools
    {
        // A part of the model by name. Only in the model itself: while a piece is being built the game adds a
        // temporary copy of the model under the same root, with parts of the same names.
        public static Transform Find(Transform model, string partName)
        {
            if (model == null)
                return null;
            foreach (var part in model.GetComponentsInChildren<Transform>(true))
                if (part.name == partName)
                    return part;
            return null;
        }

        // the model of a piece built from FurniturePrefab: its first child
        public static Transform ModelOf(Transform piece) => piece.childCount > 0 ? piece.GetChild(0) : null;

        // A part's mesh box in the piece's own space, from the mesh itself (works on an inactive prefab, where
        // renderer bounds are not usable). False when the part has no mesh.
        public static bool Box(Transform piece, Transform part, out Bounds bounds)
        {
            bounds = new Bounds();
            var filter = part != null ? part.GetComponent<MeshFilter>() : null;
            if (filter == null || filter.sharedMesh == null)
                return false;
            var local = filter.sharedMesh.bounds;
            for (var i = 0; i < 8; i++)
            {
                var corner = local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var point = piece.InverseTransformPoint(part.TransformPoint(corner));
                if (i == 0)
                    bounds = new Bounds(point, Vector3.zero);
                else
                    bounds.Encapsulate(point);
            }
            return true;
        }

        // A box collider's extent in the piece's own space, whatever the turn and scale of its object
        public static Bounds ColliderBox(Transform piece, BoxCollider collider)
        {
            var bounds = new Bounds();
            for (var i = 0; i < 8; i++)
            {
                var corner = collider.center + Vector3.Scale(collider.size * 0.5f,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var point = piece.InverseTransformPoint(collider.transform.TransformPoint(corner));
                if (i == 0)
                    bounds = new Bounds(point, Vector3.zero);
                else
                    bounds.Encapsulate(point);
            }
            return bounds;
        }

        // A part's position in the piece's own space
        public static Vector3 LocalOf(Transform piece, Transform part) => piece.InverseTransformPoint(part.position);

        // Whether this game needs power for machines at all (creative-like modes do not)
        public static bool NeedsPower()
        {
#if SN
            return GameModeUtils.RequiresPower();
#else
            return GameModeManager.GetOption<bool>(GameOption.TechnologyRequiresPower);
#endif
        }

        // Glass that is see-through: a material with "transparent" in its name gets a faint tint and is drawn after
        // what stands behind it (the same as every other glass piece of this mod).
        public static void TintGlass(GameObject model, Color tint)
        {
            if (model == null)
                return;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.materials)
                {
                    if (material == null || !material.name.ToLowerInvariant().Contains("transparent"))
                        continue;
                    if (material.HasProperty("_Color"))
                        material.color = tint;
                    material.renderQueue = 3102;
                }
            }
        }
    }

    // A lid, lever or hatch whose pivot sits on its hinge and that turns about a world axis of the piece (its
    // left-to-right axis for a lid hinged at the back). It opens whichever way LIFTS its middle: the "away from the
    // unit" test of a door cannot tell the two ways apart on a lid (the Breeder Tank's hatch taught that).
    public class LiftingPart
    {
        public bool Open;

        private readonly Transform _part;
        private readonly Quaternion _shut;
        private readonly Quaternion _open;

        public LiftingPart(Transform piece, Transform part, Vector3 worldAxis, float angle)
        {
            _part = part;
            _shut = part.localRotation;
            var sign = 1f;
            Vector3 middle;
            if (PartTools.Box(piece, part, out var box))
                middle = piece.TransformPoint(box.center);
            else
            {
                var renderer = part.GetComponentInChildren<Renderer>();
                middle = renderer != null ? renderer.bounds.center : part.position + piece.forward * 0.1f;
            }
            var arm = middle - part.position;
            var one = Vector3.Dot(Quaternion.AngleAxis(angle, worldAxis) * arm, piece.up);
            var other = Vector3.Dot(Quaternion.AngleAxis(-angle, worldAxis) * arm, piece.up);
            sign = one >= other ? 1f : -1f;
            _open = _shut * Quaternion.AngleAxis(angle * sign, part.InverseTransformDirection(worldAxis));
        }

        public void Update(float speed)
        {
            _part.localRotation = Quaternion.Slerp(_part.localRotation, Open ? _open : _shut,
                1f - Mathf.Exp(-speed * Time.deltaTime));
        }
    }
}
