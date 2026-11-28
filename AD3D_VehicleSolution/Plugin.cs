using AD3D_Common;
using AD3D_VehicleSolution.Data;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Nautilus.Handlers;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace AD3D_VehicleSolution
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInDependency("com.snmodding.nautilus")]
    public class Plugin : BaseUnityPlugin
    {
        public new static ManualLogSource Logger { get; private set; }

        public static Assembly Assembly { get; } = Assembly.GetExecutingAssembly();

        public static string PluginFolder => Path.GetDirectoryName(Assembly.Location);

        // null until the bundle exists: nothing is registered without it
        public static AssetBundle AssetBundle { get; private set; }

        public static ModConfig ModConfig { get; private set; }

        private void Awake()
        {
            Logger = base.Logger;

#if SN
            ModConfig = OptionsPanelHandler.RegisterModOptions<ModConfig>();

            var bundlePath = Path.Combine(PluginFolder, "Assets", BelugaSettings.BundleName);
            if (File.Exists(bundlePath))
                AssetBundle = Helper.GetAssetBundle(Assembly.Location, BelugaSettings.BundleName);
            else
                Logger.LogInfo($"{BelugaSettings.BundleName} is missing ({bundlePath}): no vehicles are available");

            InitializePrefabs();

            var harmony = Harmony.CreateAndPatchAll(Assembly, PluginInfo.PLUGIN_GUID);
            try
            {
                Patches.UpgradeScreenPatch.Apply(harmony);
            }
            catch (System.Exception e)
            {
                Logger.LogWarning($"Dugong: the upgrade screen patch was not applied, the screen keeps the Seamoth's picture ({e.GetType().Name}: {e.Message})");
            }
            // the "showhead" console command (the pilot's head for freecam screenshots)
            try
            {
                Runtime.ShowHeadCommand.Register();
            }
            catch (System.Exception e)
            {
                Logger.LogWarning($"Dugong: the showhead console command was not registered ({e.GetType().Name}: {e.Message})");
            }
#else
            Logger.LogInfo($"The {BelugaSettings.DisplayName} is not available in Below Zero yet: nothing is registered");
#endif
            Logger.LogInfo($"Plugin {PluginInfo.PLUGIN_GUID} is loaded!");
        }

#if SN
        private void InitializePrefabs()
        {
            // only once the bundle has its prefab
            if (Items.BelugaPrefab.InBundle())
            {
                var beluga = new Items.BelugaPrefab();
                beluga.Register();
                if (!beluga.HasOwnIcon)
                    StartCoroutine(Items.BelugaPrefab.RegisterSeamothIcon());
                LanguageHandler.SetLanguageLine(BelugaSettings.HandLabel, BelugaSettings.HandLabel);
                // the beacon's and the upgrade screen's pictures: a failure here never stops the vehicle
                try
                {
                    Items.BelugaUiArt.Load();
                }
                catch (System.Exception e)
                {
                    Logger.LogWarning($"Dugong: the beacon and upgrade screen pictures were not loaded, the Seamoth's stay ({e.GetType().Name}: {e.Message})");
                }
                // the lightmap pilot's Lightmap_Dugong.png (and the anisotropic filtering line): never stops the vehicle
                try
                {
                    Items.BelugaLightmap.Load();
                }
                catch (System.Exception e)
                {
                    Logger.LogWarning($"Dugong: the lightmap pilot was not loaded, the hull stays as it is ({e.GetType().Name}: {e.Message})");
                }
            }
            else
                Logger.LogInfo($"{BelugaSettings.AssetName} is not in the bundle yet: the {BelugaSettings.DisplayName} is not available");
        }
#endif
    }
}
