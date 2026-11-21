using AD3D_Common;
using AD3D_HabitatSolution.Items.Furniture;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace AD3D_HabitatSolution
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInDependency("com.snmodding.nautilus")]
    public class Plugin : BaseUnityPlugin
    {
        public const string BundleName = "habitatsolution.asset";

        public new static ManualLogSource Logger { get; private set; }

        private static Assembly Assembly { get; } = Assembly.GetExecutingAssembly();

        // null until the bundle exists: the first items are placeholders made in code
        public static AssetBundle AssetBundle { get; private set; }

        private void Awake()
        {
            Logger = base.Logger;

            var bundlePath = Path.Combine(Path.GetDirectoryName(Assembly.Location), "Assets", BundleName);
            if (File.Exists(bundlePath))
                AssetBundle = Helper.GetAssetBundle(Assembly.Location, BundleName);
            else
                Logger.LogInfo($"{BundleName} is not there yet: only the placeholder items are available");

            InitializePrefabs();

            Harmony.CreateAndPatchAll(Assembly, $"{PluginInfo.PLUGIN_GUID}");
            Logger.LogInfo($"Plugin {PluginInfo.PLUGIN_GUID} is loaded!");
        }

        private void InitializePrefabs()
        {
            // Phase 0 only: proves the project builds, loads and can place a buildable. Remove with the first real item.
            new PlaceholderPrefab("Habitat_TestBlock", "Habitat Test Block",
                "A plain block from Habitat Solution's development build. It does nothing.").Register();
        }
    }
}
