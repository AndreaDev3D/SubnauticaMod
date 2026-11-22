using AD3D_HabitatSolution.Runtime;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // What makes the Medical Station work: its controller, the four-kit locker behind its glass door, and the
    // scanner pad's own click area.
    public static class MedicalStation
    {
        public static void Configure(GameObject machine)
        {
            var controller = machine.AddComponent<MedicalStationController>();

            // the storage root must be a direct child of the prefab root, or the stored items lose their parent on load
            var root = new GameObject("KitStorage");
            root.transform.SetParent(machine.transform, false);
            var rootId = root.AddComponent<ChildObjectIdentifier>();
            rootId.ClassId = "Habitat_MedicalStationKitStorage";

            var locker = ClickBox.Make(machine, "KitLocker", 0f, controller.DoorName);
            if (locker != null)
            {
                locker.AddComponent<ChildObjectIdentifier>().ClassId = "Habitat_MedicalStationKitLocker";
                var storage = locker.AddComponent<StorageContainer>();
                storage.prefabRoot = machine;
                storage.storageRoot = rootId;
                storage.width = 2;
                storage.height = 2;
                storage.hoverText = "Open Kit Locker";
                storage.storageLabel = "First Aid Kits";
                storage.preventDeconstructionIfNotEmpty = true;
                controller.Store = storage;
            }
            else
                Plugin.Logger.LogWarning($"Medical Station: door '{controller.DoorName}' not found: no kit locker");

            // the pad lies flat on its shelf and is pressed from above
            var pad = ClickBox.MakeOnTop(machine, "ScannerPad", 0.04f, 0.10f, controller.PadName);
            if (pad != null)
            {
                pad.AddComponent<MedicalPad>().Owner = controller;
            }
            else
                Plugin.Logger.LogWarning($"Medical Station: pad '{controller.PadName}' not found: no healing");
        }
    }
}
