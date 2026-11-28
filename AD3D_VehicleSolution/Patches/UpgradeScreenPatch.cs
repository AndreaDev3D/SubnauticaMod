#if SN
using AD3D_VehicleSolution.Runtime;
using HarmonyLib;
using System;

namespace AD3D_VehicleSolution.Patches
{
    // The upgrade screen's picture (Runtime\UpgradeScreenPicture). uGUI_Equipment.Init(Equipment) shows an equipment
    // in the PDA (the upgrade console, the moonpool's console, the player's own equipment); Uninit() hides it when
    // the PDA closes. Both postfixes act only for a Dugong's equipment: anything else only takes our sprite off again
    // if it is on. Patched by hand from Plugin, so a game update that renames them costs only the picture.
    public static class UpgradeScreenPatch
    {
        private static bool _warned;

        public static void Apply(Harmony harmony)
        {
            var init = AccessTools.Method(typeof(uGUI_Equipment), nameof(uGUI_Equipment.Init), new[] { typeof(Equipment) });
            var uninit = AccessTools.Method(typeof(uGUI_Equipment), nameof(uGUI_Equipment.Uninit));
            if (init == null || uninit == null)
            {
                Plugin.Logger.LogWarning("Dugong: uGUI_Equipment.Init/Uninit not found: the upgrade screen keeps the Seamoth's picture");
                return;
            }
            harmony.Patch(init, postfix: new HarmonyMethod(typeof(UpgradeScreenPatch), nameof(InitPostfix)));
            harmony.Patch(uninit, postfix: new HarmonyMethod(typeof(UpgradeScreenPatch), nameof(UninitPostfix)));
        }

        public static void InitPostfix(uGUI_Equipment __instance, Equipment equipment)
        {
            try
            {
                UpgradeScreenPicture.OnInit(__instance, equipment);
            }
            catch (Exception e)
            {
                Warn(e);
            }
        }

        public static void UninitPostfix()
        {
            try
            {
                UpgradeScreenPicture.Restore();
            }
            catch (Exception e)
            {
                Warn(e);
            }
        }

        private static void Warn(Exception e)
        {
            if (_warned)
                return;
            _warned = true;
            Plugin.Logger.LogWarning($"Dugong: the upgrade screen picture failed ({e.GetType().Name}: {e.Message}); the screen works as in the game");
        }
    }
}
#endif
