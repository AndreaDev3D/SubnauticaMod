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

        // A click area for one named part of the model (see ClickBox)
        private static GameObject HandBox(GameObject machine, string partName, string boxName, float pad)
        {
            return ClickBox.Make(machine, boxName, pad, partName);
        }
    }
}
