using AD3D_Common;
using AD3D_HabitatSolution.Data;
using AD3D_HabitatSolution.Items.Furniture;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Nautilus.Assets.Gadgets;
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

        public static ModConfig ModConfig { get; private set; }

        private void Awake()
        {
            Logger = base.Logger;

            var bundlePath = Path.Combine(Path.GetDirectoryName(Assembly.Location), "Assets", BundleName);
            if (File.Exists(bundlePath))
                AssetBundle = Helper.GetAssetBundle(Assembly.Location, BundleName);
            else
                Logger.LogInfo($"{BundleName} is missing: no Habitat items are available");

            ModData = SaveDataHandler.RegisterSaveDataCache<ModData>();
            ModConfig = OptionsPanelHandler.RegisterModOptions<ModConfig>();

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

            // A cooking station with the Fabricator's food menu. New dishes come later.
            if (FurniturePrefab.InBundle("Habitat_Kitchen"))
            {
                var kitchen = new FurniturePrefab("Habitat_Kitchen", "Kitchen",
                    "A cooking station: cooks and cures fish, purifies water and makes dishes, with the base's power. It takes ingredients from your inventory, its own cupboards and the fridges in the same base.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 4),
                            new Ingredient(TechType.CopperWire, 1),
                        }
                    });
                var menu = kitchen.CustomPrefab.CreateFabricator(out CraftTree.Type kitchenTree);
                KitchenStation.AddFoodMenu(menu);
                Items.Food.Dishes.RegisterAll(menu);
                kitchen.Configure = prefab => KitchenStation.Configure(prefab, kitchenTree);
                kitchen.ConfigureAsync = KitchenStation.ConfigureAsync;
                kitchen.Register();
            }
            else
                Logger.LogInfo("Habitat_Kitchen is not in the bundle yet: the Kitchen is not available");

            // Fills its tank with drinking water, on power; drink from the tap or take bottles from its store
            if (FurniturePrefab.InBundle("Habitat_Desalinator"))
            {
                new FurniturePrefab("Habitat_Desalinator", "Water Desalinator",
                    "Fills its glass tank with drinking water on the base's power. Drink straight from the tap, or take bottled water from its store of six. It can also be built outside.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 3),
                            new Ingredient(TechType.Glass, 2),
                            new Ingredient(TechType.CopperWire, 1),
                            new Ingredient(TechType.Silicone, 1),
                        }
                    })
                {
                    // UseGlass stays off: the game's vehicle glass renders milky inside a base and hid the water
                    Flags = Nautilus.Utility.ConstructableFlags.Ground | Nautilus.Utility.ConstructableFlags.Inside |
                        Nautilus.Utility.ConstructableFlags.Outside | Nautilus.Utility.ConstructableFlags.AllowedOnConstructable |
                        Nautilus.Utility.ConstructableFlags.Rotatable,
                    Configure = machine =>
                    {
                        DesalinatorStation.Configure(machine);

                        // temporary: the size follows its "size % (test)" option until the final size is chosen
                        var size = machine.AddComponent<Runtime.SizeTest>();
                        size.Option = "Desalinator";
                        var parts = new List<Transform>();
                        foreach (Transform child in machine.transform)
                            parts.Add(child);
                        size.Capture(parts.ToArray());
                        size.Apply();
                    },
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_Desalinator is not in the bundle yet: the Water Desalinator is not available");

#if SN
            // Sitting is the game's own Swivel Chair under our model
            if (SeatPrefab.InBundle("Habitat_Chair"))
            {
                new SeatPrefab("Habitat_Chair", "Chair", "A padded seat on a pedestal. Sit down and rest.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 2),
                            new Ingredient(TechType.FiberMesh, 1),
                        }
                    })
                {
                    SeatHeight = 0.5f,
                    SizeOption = "Chair",   // temporary, until the final size is chosen
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_Chair is not in the bundle yet: the Chair is not available");
#endif
        }
    }
}
