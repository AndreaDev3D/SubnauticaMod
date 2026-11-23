#if SN
using AD3D_HabitatSolution.Runtime;
using HarmonyLib;
using UnityEngine;

namespace AD3D_HabitatSolution.Patches
{
    // While the crafting menu of a Kitchen or a Laboratory is open, the game counts and consumes ingredients from that
    // station's pantry (the Kitchen: its cupboards and the fridges and stores of the same base; the Laboratory: its
    // cupboard) as well as the player's inventory. The inventory is used first. Nothing changes for any other crafting
    // station: the patches do nothing unless the open menu belongs to one of these two.
    internal static class KitchenPantry
    {
        private static readonly AccessTools.FieldRef<uGUI_CraftingMenu, bool> MenuIsDirty =
            AccessTools.FieldRefAccess<uGUI_CraftingMenu, bool>("isDirty");

        private static int _frame = -1;
        private static ICraftPantry _active;

        // the station whose menu is open now, if any (looked up once per frame)
        public static ICraftPantry Active()
        {
            if (_frame == Time.frameCount)
                return _active;
            _frame = Time.frameCount;
            _active = null;
            var menu = uGUI.main != null ? uGUI.main.craftingMenu : null;
            var crafter = menu != null ? menu.client as GhostCrafter : null;
            if (crafter == null)
                return null;
            var kitchen = crafter.GetComponent<KitchenController>();
            if (kitchen != null)
                _active = kitchen;
            else
            {
                var lab = crafter.GetComponent<LaboratoryController>();
                if (lab != null)
                    _active = lab;
            }
            return _active;
        }

        // The menu only refreshes when the player's inventory changes: tell it when the pantry did
        public static void RefreshMenu()
        {
            var menu = uGUI.main != null ? uGUI.main.craftingMenu : null;
            if (menu != null)
                MenuIsDirty(menu) = true;
        }
    }

    [HarmonyPatch(typeof(Inventory), nameof(Inventory.GetPickupCount))]
    internal static class Inventory_GetPickupCount_Patch
    {
        [HarmonyPostfix]
        private static void Postfix(Inventory __instance, TechType pickupType, ref int __result)
        {
            if (__instance != Inventory.main)
                return;
            var kitchen = KitchenPantry.Active();
            if (kitchen == null)
                return;
            foreach (var container in kitchen.Pantry())
                __result += container.GetCount(pickupType);
        }
    }

    [HarmonyPatch(typeof(Inventory), nameof(Inventory.DestroyItem), new[] { typeof(TechType), typeof(bool) })]
    internal static class Inventory_DestroyItem_Patch
    {
        // runs after the game tried the inventory: only when that had none does the pantry give one up
        [HarmonyPostfix]
        private static void Postfix(Inventory __instance, TechType destroyTechType, ref bool __result)
        {
            if (__result || __instance != Inventory.main)
                return;
            var kitchen = KitchenPantry.Active();
            if (kitchen == null)
                return;
            foreach (var container in kitchen.Pantry())
            {
                if (container.DestroyItem(destroyTechType))
                {
                    __result = true;
                    KitchenPantry.RefreshMenu();
                    return;
                }
            }
        }
    }
}
#endif
