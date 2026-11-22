using AD3D_HabitatSolution.Runtime;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // What makes the Water Desalinator work: its controller, the six-slot bottle store behind its door, and the tap's
    // own click area. Each click area is a thin box just in front of its part, ahead of the machine's own colliders.
    public static class DesalinatorStation
    {
        public const string TapName = "HD_Tap";

        public static void Configure(GameObject machine)
        {
            var controller = machine.AddComponent<DesalinatorController>();

            // the storage root must be a direct child of the prefab root, or the stored items lose their parent on load
            var root = new GameObject("BottleStorage");
            root.transform.SetParent(machine.transform, false);
            var rootId = root.AddComponent<ChildObjectIdentifier>();
            rootId.ClassId = "Habitat_DesalinatorBottleStorage";

            var store = HandBox(machine, controller.DoorName, "BottleStore", 0f);
            if (store != null)
            {
                store.AddComponent<ChildObjectIdentifier>().ClassId = "Habitat_DesalinatorBottleStore";
                var storage = store.AddComponent<StorageContainer>();
                storage.prefabRoot = machine;
                storage.storageRoot = rootId;
                storage.width = 3;
                storage.height = 2;
                storage.hoverText = "Open Bottle Store";
                storage.storageLabel = "Bottle Store";
                storage.preventDeconstructionIfNotEmpty = true;
                controller.Store = storage;
            }
            else
                Plugin.Logger.LogWarning($"Desalinator: door '{controller.DoorName}' not found: no bottle store");

            var tap = HandBox(machine, TapName, "DrinkTap", 0.05f);
            if (tap != null)
                tap.AddComponent<DesalinatorTap>().Owner = controller;
            else
                Plugin.Logger.LogWarning($"Desalinator: tap '{TapName}' not found: nothing to drink from");
        }

        // A click area for one named part of the model: a box over the part as seen from the front (+Z), padded, and
        // placed in front of the part and of every collider of the machine that overlaps it.
        private static GameObject HandBox(GameObject machine, string partName, string boxName, float pad)
        {
            Transform part = null;
            foreach (var child in machine.GetComponentsInChildren<Transform>(true))
                if (child.name == partName)
                    part = child;
            var mesh = part != null ? part.GetComponent<MeshFilter>() : null;
            if (mesh == null || mesh.sharedMesh == null)
                return null;

            // the part's box in the machine's own space (the prefab is inactive here, so renderer bounds are not usable)
            var local = mesh.sharedMesh.bounds;
            var bounds = new Bounds(machine.transform.InverseTransformPoint(part.TransformPoint(local.center)), Vector3.zero);
            for (var i = 0; i < 8; i++)
            {
                var corner = local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                bounds.Encapsulate(machine.transform.InverseTransformPoint(part.TransformPoint(corner)));
            }
            bounds.Expand(new Vector3(pad * 2f, pad * 2f, 0f));

            var front = bounds.max.z;
            foreach (var other in machine.GetComponentsInChildren<BoxCollider>(true))
            {
                var centre = machine.transform.InverseTransformPoint(other.transform.TransformPoint(other.center));
                var half = other.size * 0.5f;
                var overlaps = centre.y - half.y < bounds.max.y && centre.y + half.y > bounds.min.y
                    && centre.x - half.x < bounds.max.x && centre.x + half.x > bounds.min.x;
                if (overlaps)
                    front = Mathf.Max(front, centre.z + half.z);
            }

            var holder = new GameObject(boxName);
            holder.transform.SetParent(machine.transform, false);
            var box = holder.AddComponent<BoxCollider>();
            const float depth = 0.06f;
            box.center = new Vector3(bounds.center.x, bounds.center.y, front + 0.04f - depth * 0.5f);
            box.size = new Vector3(bounds.size.x, bounds.size.y, depth);
            return holder;
        }
    }
}
