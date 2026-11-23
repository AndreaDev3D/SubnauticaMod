#if SN
using AD3D_VehicleSolution.Data;
using AD3D_VehicleSolution.Items;
using HarmonyLib;
using UnityEngine;

namespace AD3D_VehicleSolution.Patches
{
    // The Mobile Vehicle Bay treats only TechType.Seamoth and TechType.Exosuit as small vehicles (ConstructorInput.Craft):
    // any other TechType is checked against the Cyclops' "valid craft position" map, gets 3 s of building and spawns
    // at the bay's default point. These patches give the Dugong the Seamoth's treatment. Each one acts only when the
    // TechType is the Dugong's; the Seamoth and everything else go through untouched.
    [HarmonyPatch]
    public static class ConstructorPatches
    {
        private static bool _craftingBeluga;

        private static bool IsBeluga(TechType techType) => techType != TechType.None && techType == BelugaPrefab.TechType;

        // ConstructorInput.Craft(TechType, float): note that the Dugong is being crafted for the position check below
        [HarmonyPatch(typeof(ConstructorInput), "Craft")]
        [HarmonyPrefix]
        public static void CraftPrefix(TechType techType) => _craftingBeluga = IsBeluga(techType);

        // a finalizer, not a postfix: it runs even when Craft throws, so the flag never sticks
        [HarmonyPatch(typeof(ConstructorInput), "Craft")]
        [HarmonyFinalizer]
        public static void CraftFinalizer() => _craftingBeluga = false;

        // ConstructorInput.ReturnValidCraftingPosition(Vector3): the Seamoth skips it, so does the Dugong
        [HarmonyPatch(typeof(ConstructorInput), "ReturnValidCraftingPosition")]
        [HarmonyPrefix]
        public static bool ValidPositionPrefix(ref bool __result)
        {
            if (!_craftingBeluga)
                return true;
            __result = true;
            return false;
        }

        // Crafter.Craft(TechType, float), called by ConstructorInput.Craft: the Seamoth's 10 s instead of 3 s
        [HarmonyPatch(typeof(Crafter), "Craft")]
        [HarmonyPrefix]
        public static void CrafterCraftPrefix(Crafter __instance, TechType techType, ref float duration)
        {
            if (__instance is ConstructorInput && IsBeluga(techType))
                duration = BelugaSettings.BuildSeconds;
        }

        // Constructor.GetItemSpawnPoint(TechType): the Seamoth's spawn point
        [HarmonyPatch(typeof(Constructor), nameof(Constructor.GetItemSpawnPoint))]
        [HarmonyPostfix]
        public static void SpawnPointPostfix(Constructor __instance, TechType techType, ref Transform __result)
        {
            if (!IsBeluga(techType))
                return;
            var seamothPoint = __instance.GetItemSpawnPoint(TechType.Seamoth);
            if (seamothPoint != null)
                __result = seamothPoint;
        }
    }

    // SeaMoth.vehicleDefaultName is "SEAMOTH" (used for the name and the ping of a new vehicle): "DUGONG" on a Dugong
    [HarmonyPatch(typeof(SeaMoth), "vehicleDefaultName", MethodType.Getter)]
    public static class SeaMothNamePatch
    {
        [HarmonyPostfix]
        public static void Postfix(SeaMoth __instance, ref string __result)
        {
            if (Runtime.BelugaController.Is(__instance))
                __result = BelugaSettings.HullName;
        }
    }
}
#endif
