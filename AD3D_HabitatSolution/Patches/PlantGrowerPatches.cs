#if SN
using AD3D_HabitatSolution.Runtime;
using HarmonyLib;

namespace AD3D_HabitatSolution.Patches
{
    // In the Plant Grower every plant takes one whole pocket, whether the game calls it large or small. The game's
    // planter keeps two kinds of slot and, when a save loads, throws out any plant whose size does not match the
    // kind of slot it is in. So the grower's planter has only small slots (one per pocket), a large plant is offered
    // a small slot, and a plant in a grower is marked small for as long as it is there (PlantGrowerController puts
    // the size back when the plant leaves, and marks the plants again when a save loads).
    // Nothing changes for any other planter: the patches do nothing unless the planter belongs to a Plant Grower.
    [HarmonyPatch(typeof(Planter))]
    internal static class PlantGrowerPatches
    {
        [HarmonyPatch("GetFreeSlotID")]
        [HarmonyPrefix]
        private static void AnySizeFitsAPocket(Planter __instance, ref bool isBigPlant)
        {
            if (isBigPlant && __instance.GetComponent<PlantGrowerController>() != null)
                isBigPlant = false;
        }

        [HarmonyPatch("AddItem", typeof(InventoryItem))]
        [HarmonyPrefix]
        private static void MarkSmall(Planter __instance, InventoryItem item)
        {
            var grower = __instance.GetComponent<PlantGrowerController>();
            var plantable = grower != null && item != null && item.item != null ? item.item.GetComponent<Plantable>() : null;
            if (plantable != null)
                grower.MarkSmall(plantable);
        }
    }
}
#endif
