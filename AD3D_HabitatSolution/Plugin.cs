using AD3D_Common;
using AD3D_HabitatSolution.Data;
using AD3D_HabitatSolution.Items.Furniture;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Nautilus.Crafting;
using Nautilus.Handlers;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
#if SN
using static CraftData;
#endif

namespace AD3D_HabitatSolution
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInDependency("com.snmodding.nautilus")]
    public class Plugin : BaseUnityPlugin
    {
        public const string BundleName = "habitatsolution.asset";

        public new static ManualLogSource Logger { get; private set; }

        private static Assembly Assembly { get; } = Assembly.GetExecutingAssembly();

        // null until the bundle exists: items that need it are skipped
        public static AssetBundle AssetBundle { get; private set; }

        public static ModData ModData { get; private set; }

        private void Awake()
        {
            Logger = base.Logger;

            var bundlePath = Path.Combine(Path.GetDirectoryName(Assembly.Location), "Assets", BundleName);
            if (File.Exists(bundlePath))
                AssetBundle = Helper.GetAssetBundle(Assembly.Location, BundleName);
            else
                Logger.LogInfo($"{BundleName} is missing: no Habitat items are available");

            ModData = SaveDataHandler.RegisterSaveDataCache<ModData>();

            InitializePrefabs();

            Harmony.CreateAndPatchAll(Assembly, $"{PluginInfo.PLUGIN_GUID}");
            Logger.LogInfo($"Plugin {PluginInfo.PLUGIN_GUID} is loaded!");
        }

        private void InitializePrefabs()
        {
            // only once the bundle has its prefab
            if (FridgePrefab.InBundle("Habitat_Fridge"))
            {
                new FridgePrefab("Habitat_Fridge", "Fridge",
                    "Keeps food and drink from going off while the base has power. Holds food only.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 2),
                            new Ingredient(TechType.Glass, 1),
                            new Ingredient(TechType.CopperWire, 1),
                        }
                    })
                {
                    StorageSize = new Vector2Int(6, 6),
                    Configure = fridge =>
                    {
                        fridge.PowerPerSecond = 0.01f;
                        fridge.DoorName = "HF_Door";
                        fridge.DoorOpenAngle = 100f;
                        fridge.HoverText = "Open Fridge";
                        fridge.HoverTextNoPower = "Open Fridge (no power: food is not kept cold)";
                    },
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_Fridge is not in the bundle yet: the Fridge is not available");

            // Work in progress: the model can be placed to judge its size and look. It does not cook yet.
            if (FurniturePrefab.InBundle("Habitat_Kitchen"))
            {
                new FurniturePrefab("Habitat_Kitchen", "Kitchen",
                    "A cooking station. Work in progress: it can be placed, but it does not cook yet.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 4),
                            new Ingredient(TechType.CopperWire, 1),
                        }
                    }).Register();
            }
            else
                Logger.LogInfo("Habitat_Kitchen is not in the bundle yet: the Kitchen is not available");
        }
    }
}
