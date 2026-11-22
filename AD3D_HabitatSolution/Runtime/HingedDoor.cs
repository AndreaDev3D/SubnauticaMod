using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // A door part whose pivot sits on its hinge. It turns about a world axis (the unit's vertical for a side-hinged
    // door, its long axis for a drop-down door), in whichever sense carries the door's middle away from the unit, so
    // the model's import axes are not relied on.
    public class HingedDoor
    {
        public bool Open;

        private readonly Transform _door;
        private readonly Quaternion _closed;
        private readonly Quaternion _opened;

        private HingedDoor(Transform body, Transform door, Vector3 worldAxis, float angle)
        {
            _door = door;
            _closed = door.localRotation;
            _opened = _closed * Quaternion.AngleAxis(angle * OutwardSign(body, door, worldAxis, angle),
                door.InverseTransformDirection(worldAxis));
        }

        // null when the model has no part of that name
        public static HingedDoor Find(Transform body, string doorName, Vector3 worldAxis, float angle)
        {
            // Only in the model itself (the first child): while a piece is being built the game adds a temporary copy
            // of the model under the same root, with parts of the same names.
            var model = body.childCount > 0 ? body.GetChild(0) : body;
            foreach (var child in model.GetComponentsInChildren<Transform>(true))
                if (child.name == doorName)
                    return new HingedDoor(body, child, worldAxis, angle);
            return null;
        }

        private static float OutwardSign(Transform body, Transform door, Vector3 axis, float angle)
        {
            var renderer = door.GetComponentInChildren<Renderer>();
            if (renderer == null)
                return 1f;
            var arm = renderer.bounds.center - door.position;
            float Reach(float a)
            {
                var swung = door.position + Quaternion.AngleAxis(a, axis) * arm;
                return Vector3.ProjectOnPlane(swung - body.position, body.up).sqrMagnitude;
            }
            return Reach(angle) >= Reach(-angle) ? 1f : -1f;
        }

        public void Update(float speed)
        {
            _door.localRotation = Quaternion.Slerp(_door.localRotation, Open ? _opened : _closed,
                1f - Mathf.Exp(-speed * Time.deltaTime));
        }
    }
}
