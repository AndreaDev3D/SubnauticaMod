#if SN
using AD3D_HabitatSolution.Runtime;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // What makes the Plant Grower work: the game's own planter on the model's four pockets (so everything the game
    // can plant indoors grows here, with the game's models and growth), a harvest store behind the drawer, and the
    // controller that picks what is ripe into that store.
    public static class PlantGrowerStation
    {
        public const string SlotPrefix = "HG_Slot";   // HG_Slot1 .. HG_Slot4: the middle of each pocket, on the soil
        public const int HarvestWidth = 6;
        public const int HarvestHeight = 4;

        public static void Configure(GameObject machine)
        {
            var controller = machine.AddComponent<PlantGrowerController>();
            var model = machine.transform.GetChild(0);

            // Roots sit directly under the prefab root, or what they hold loses its parent when a save loads.
            var plantRoot = Root(machine, "PlanterStorage", "Habitat_PlantGrowerPlanterStorage");
            var harvestRoot = Root(machine, "HarvestStorage", "Habitat_PlantGrowerHarvestStorage");
            var grownRoot = Root(machine, "GrownPlants", "Habitat_PlantGrowerGrownPlants");

            // One upright point per pocket. The model's markers keep their import axes, and a plant stands the way
            // its slot is turned, so the slots are the piece's own objects at the markers' places.
            var slots = new List<Transform>();
            for (var i = 1; i <= 8; i++)
            {
                Transform marker = null;
                foreach (var part in model.GetComponentsInChildren<Transform>(true))
                    if (part.name == $"{SlotPrefix}{i}")
                        marker = part;
                if (marker == null)
                    break;
                var slot = new GameObject($"PlantSlot{i}").transform;
                slot.SetParent(machine.transform, false);
                slot.localPosition = machine.transform.InverseTransformPoint(marker.position);
                slots.Add(slot);
            }
            if (slots.Count == 0)
            {
                Plugin.Logger.LogWarning($"Plant Grower: no '{SlotPrefix}1' marker in the model: nothing can be planted");
                return;
            }

            // The chamber's doors open the planter: put seeds in, take plants out.
            var chamber = ClickBox.Make(machine, "PlanterDoors", 0f, controller.DoorLeftName, controller.DoorRightName);
            if (chamber == null)
            {
                Plugin.Logger.LogWarning("Plant Grower: no doors in the model: nothing can be planted");
                return;
            }
            chamber.AddComponent<ChildObjectIdentifier>().ClassId = "Habitat_PlantGrowerPlanter";
            var plantStorage = chamber.AddComponent<StorageContainer>();
            plantStorage.prefabRoot = machine;
            plantStorage.storageRoot = plantRoot;
            plantStorage.width = 2 * slots.Count;   // a large seed takes 2 x 2
            plantStorage.height = 2;
            plantStorage.hoverText = "Open Plant Grower";
            plantStorage.storageLabel = "Plant Grower";
            plantStorage.preventDeconstructionIfNotEmpty = true;

            // Every plant takes one whole pocket, large or small (see Patches/PlantGrowerPatches.cs): the planter
            // has only "small" slots, one per pocket.
            var planter = machine.AddComponent<Planter>();
            planter.environment = Planter.PlantEnvironment.Air;
            planter.isIndoor = true;
            planter.constructable = machine.GetComponent<Constructable>();
            planter.storageContainer = plantStorage;
            planter.grownPlantsRoot = grownRoot.transform;
            planter.bigSlots = new Transform[0];
            planter.slots = slots.ToArray();
            controller.Planter = planter;
            controller.Slots = slots.ToArray();

            var drawer = ClickBox.Make(machine, "HarvestDrawer", 0f, controller.DrawerName);
            if (drawer != null)
            {
                drawer.AddComponent<ChildObjectIdentifier>().ClassId = "Habitat_PlantGrowerHarvest";
                var harvest = drawer.AddComponent<StorageContainer>();
                harvest.prefabRoot = machine;
                harvest.storageRoot = harvestRoot;
                harvest.width = HarvestWidth;
                harvest.height = HarvestHeight;
                harvest.hoverText = "Open Harvest Drawer";
                harvest.storageLabel = "Harvest Drawer";
                harvest.preventDeconstructionIfNotEmpty = true;
                controller.Harvest = harvest;
            }
            else
                Plugin.Logger.LogWarning($"Plant Grower: drawer '{controller.DrawerName}' not found: nowhere to put the harvest");
        }

        // the planting sound of the game's own indoor growbed
        public static IEnumerator ConfigureAsync(GameObject machine)
        {
            var task = CraftData.GetPrefabForTechTypeAsync(TechType.PlanterBox, false);
            yield return task;
            var prefab = task.GetResult();
            var source = prefab != null ? prefab.GetComponentInChildren<Planter>(true) : null;
            var planter = machine.GetComponent<Planter>();
            if (source != null && planter != null)
                planter.plantSound = source.plantSound;
        }

        private static ChildObjectIdentifier Root(GameObject machine, string name, string classId)
        {
            var root = new GameObject(name);
            root.transform.SetParent(machine.transform, false);
            var id = root.AddComponent<ChildObjectIdentifier>();
            id.ClassId = classId;
            return id;
        }
    }
}
#endif
