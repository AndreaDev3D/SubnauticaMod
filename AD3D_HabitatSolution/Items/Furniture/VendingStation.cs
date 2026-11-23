using AD3D_HabitatSolution.Runtime;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // What makes the Vending Machine work: its controller, a click area on each button, and the pick-up tray behind
    // the flap.
    public static class VendingStation
    {
        public static void Configure(GameObject machine)
        {
            var controller = machine.AddComponent<VendingMachineController>();

            // the storage root must be a direct child of the prefab root, or the stored items lose their parent on load
            var root = new GameObject("TrayStorage");
            root.transform.SetParent(machine.transform, false);
            var rootId = root.AddComponent<ChildObjectIdentifier>();
            rootId.ClassId = "Habitat_VendingMachineTrayStorage";

            var tray = ClickBox.Make(machine, "PickUpTray", 0f, controller.FlapName);
            if (tray != null)
            {
                tray.AddComponent<ChildObjectIdentifier>().ClassId = "Habitat_VendingMachineTray";
                var storage = tray.AddComponent<StorageContainer>();
                storage.prefabRoot = machine;
                storage.storageRoot = rootId;
                storage.width = 3;
                storage.height = 2;
                storage.hoverText = "Open Pick-up Tray";
                storage.storageLabel = "Pick-up Tray";
                storage.preventDeconstructionIfNotEmpty = true;
                controller.Tray = storage;
            }
            else
                Plugin.Logger.LogWarning($"Vending Machine: flap '{controller.FlapName}' not found: nowhere for a product to land");

            var menu = VendingMachineController.Menu;   // what each button sells is defined in the controller
            for (var i = 0; i < menu.Length; i++)
            {
                var name = $"{controller.ButtonPrefix}{i + 1}";
                var button = ClickBox.Make(machine, $"Button{i + 1}", 0.015f, name);
                if (button == null)
                {
                    Plugin.Logger.LogWarning($"Vending Machine: button '{name}' not found: {menu[i].Label} is not sold");
                    continue;
                }
                var target = button.AddComponent<VendingButton>();
                target.Owner = controller;
                target.Index = i;
            }
        }
    }
}
