#if SN
using AD3D_VehicleSolution.Runtime;
using HarmonyLib;

namespace AD3D_VehicleSolution.Patches
{
    // Player.ExitLockedMode(bool respawn, bool findNewPosition) is what the exit key ends in (Player.TryEject ->
    // ToNormalMode). With findNewPosition it calls SpawnNearby(3f, vehicle): ten random spots 3 m away, and when none
    // is clear the player stays seated ("SpawnNearbyFailed"). For a Dugong the prefix first tries VB_Exit
    // (BelugaController.TryPlaceAtExit); when the player was put there it clears findNewPosition, so the game takes
    // its own no-search branch (parent null, scale one, currentMountedVehicle null, Normal mode, playerModeChanged).
    // Anything else - another vehicle, respawn, findNewPosition already false, a blocked VB_Exit - runs untouched.
    [HarmonyPatch(typeof(Player), nameof(Player.ExitLockedMode))]
    public static class PlayerExitPatch
    {
        [HarmonyPrefix]
        public static void Prefix(Player __instance, bool respawn, ref bool findNewPosition)
        {
            if (!findNewPosition || respawn || __instance == null)
                return;
            var vehicle = __instance.currentMountedVehicle;
            if (vehicle == null)
                return;
            var beluga = vehicle.GetComponent<BelugaController>();
            if (beluga == null)
                return;
            try
            {
                if (beluga.TryPlaceAtExit(__instance))
                    findNewPosition = false;
            }
            catch (System.Exception e)
            {
                Plugin.Logger.LogError($"Dugong: placing the player at VB_Exit failed, the game's exit is used: {e}");
            }
        }
    }
}
#endif
