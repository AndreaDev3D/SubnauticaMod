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
        public static ModConfig ModConfig { get; private set; }   // temporary size options (see Data/ModConfig.cs)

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

            // ---- Modular base experiments E1-E3 (docs/modular-base.md), DEVELOPMENT ONLY: false for a release.
            //      All code is in Items/Experiments/ (namespace AD3D_HabitatSolution.Experiments); no Harmony patch.
            const bool ModularBaseExperiments = true;
            if (ModularBaseExperiments)
            {
#if SN
                try
                {
                    Experiments.ModularBaseExperiment.Register();
                }
                catch (System.Exception ex)
                {
                    Logger.LogError($"[ModularBase] registering the test box failed: {ex}");
                }
#else
                Logger.LogInfo("[ModularBase] the modular base experiments are Subnautica only");
#endif
            }
            // ---- end of modular base experiments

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
                    StorageSize = new Vector2Int(6, 8),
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
                    Configure = DesalinatorStation.Configure,
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_Desalinator is not in the bundle yet: the Water Desalinator is not available");

            // Heals at its scanner pad and makes first aid kits into its four-kit locker, on power
            if (FurniturePrefab.InBundle("Habitat_MedicalStation"))
            {
                new FurniturePrefab("Habitat_MedicalStation", "Medical Station",
                    "Press a hand on its scanner pad to be healed on the base's power. It also makes first aid kits and keeps up to four ready behind its glass door.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 3),
                            new Ingredient(TechType.Glass, 1),
                            new Ingredient(TechType.ComputerChip, 1),
                            new Ingredient(TechType.FiberMesh, 2),
                        }
                    })
                {
                    Configure = machine =>
                    {
                        MedicalStation.Configure(machine);
                    },
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_MedicalStation is not in the bundle yet: the Medical Station is not available");

            // Three buttons: a snack, water or a nutrient block from the base's power, into its pick-up tray
            if (FurniturePrefab.InBundle("Habitat_VendingMachine"))
            {
                new FurniturePrefab("Habitat_VendingMachine", "Vending Machine",
                    "Press a button and it makes a snack, a bottle of water or a nutrient block from the base's power and drops it into the pick-up tray.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 4),
                            new Ingredient(TechType.Glass, 2),
                            new Ingredient(TechType.ComputerChip, 1),
                            new Ingredient(TechType.CopperWire, 1),
                        }
                    })
                {
                    Configure = machine =>
                    {
                        VendingStation.Configure(machine);
                    },
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_VendingMachine is not in the bundle yet: the Vending Machine is not available");

            // Two fish of a kind in its tank breed on power; the young go into its catch drawer
            if (FurniturePrefab.InBundle("Habitat_BreederTank"))
            {
                new FurniturePrefab("Habitat_BreederTank", "Breeder Tank",
                    "Put two fish of the same kind into its tank. On the base's power they breed, and the young go straight into the catch drawer.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 4),
                            new Ingredient(TechType.Glass, 3),
                            new Ingredient(TechType.ComputerChip, 1),
                            new Ingredient(TechType.Silicone, 1),
                        }
                    })
                {
                    Configure = machine =>
                    {
                        BreederTank.Configure(machine);
                    },
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_BreederTank is not in the bundle yet: the Breeder Tank is not available");

            // Plays the player's own music files from the mod's Music folder, on power
            if (FurniturePrefab.InBundle("Habitat_Jukebox"))
            {
                Runtime.MusicLibrary.EnsureFolder();
                new FurniturePrefab("Habitat_Jukebox", "Jukebox",
                    "Plays your own music: put .mp3, .ogg or .wav files in the Music folder of the mod. It plays on the base's power, and every Speaker in the same base plays along.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 3),
                            new Ingredient(TechType.Glass, 1),
                            new Ingredient(TechType.ComputerChip, 1),
                            new Ingredient(TechType.CopperWire, 1),
                        }
                    })
                {
                    Configure = machine =>
                    {
                        JukeboxStation.ConfigureJukebox(machine);
                        Runtime.SizeTest.Add(machine, "Jukebox");   // temporary, until the size is chosen in game
                    },
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_Jukebox is not in the bundle yet: the Jukebox is not available");

            // Repeats the nearest playing Jukebox of the same base, in step with it
            if (FurniturePrefab.InBundle("Habitat_Speaker"))
            {
                new FurniturePrefab("Habitat_Speaker", "Speaker",
                    "Plays along with the Jukebox in the same base, in step with it. No controls: start the music on the Jukebox.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 2),
                            new Ingredient(TechType.CopperWire, 1),
                        }
                    })
                {
                    Configure = speaker =>
                    {
                        JukeboxStation.ConfigureSpeaker(speaker);
                        Runtime.SizeTest.Add(speaker, "Speaker");   // temporary, until the size is chosen in game
                    },
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_Speaker is not in the bundle yet: the Speaker is not available");

            // A crafting station for first aid kits and double batches of basic chemicals
            if (FurniturePrefab.InBundle("Habitat_Laboratory"))
            {
                var lab = new FurniturePrefab("Habitat_Laboratory", "Laboratory",
                    "A chemistry bench with a centrifuge: makes first aid kits, and basic chemicals two at a time from one set of ingredients, with the base's power. It takes ingredients from your inventory and its own cupboard.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 4),
                            new Ingredient(TechType.Glass, 2),
                            new Ingredient(TechType.ComputerChip, 1),
                            new Ingredient(TechType.CopperWire, 1),
                            new Ingredient(TechType.Silicone, 1),
                        }
                    });
                var labMenu = lab.CustomPrefab.CreateFabricator(out CraftTree.Type labTree);
                LaboratoryStation.AddMenu(labMenu);
                lab.Configure = prefab =>
                {
                    LaboratoryStation.Configure(prefab, labTree);
                    Runtime.SizeTest.Add(prefab, "Laboratory");   // temporary, until the size is chosen in game
                };
                lab.ConfigureAsync = LaboratoryStation.ConfigureAsync;
                lab.Register();
            }
            else
                Logger.LogInfo("Habitat_Laboratory is not in the bundle yet: the Laboratory is not available");

            // Bathroom set (light functions only): a basin to drink from with a mirror cabinet, and a shower
            if (FurniturePrefab.InBundle("Habitat_WashBasin"))
            {
                new FurniturePrefab("Habitat_WashBasin", "Wash Basin",
                    "A basin with a mirror cabinet. Its tap gives a sip of water from the base's power; the cabinet holds small things.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 2),
                            new Ingredient(TechType.Glass, 1),
                        }
                    })
                {
                    Configure = BathroomSet.ConfigureWashBasin,
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_WashBasin is not in the bundle yet: the Wash Basin is not available");

            if (FurniturePrefab.InBundle("Habitat_Shower"))
            {
                new FurniturePrefab("Habitat_Shower", "Shower Cabin",
                    "A glass shower cabin. Step inside and the water runs, on the base's power.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 3),
                            new Ingredient(TechType.Glass, 2),
                            new Ingredient(TechType.CopperWire, 1),
                        }
                    })
                {
                    Configure = BathroomSet.ConfigureShower,
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_Shower is not in the bundle yet: the Shower Cabin is not available");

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
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_Chair is not in the bundle yet: the Chair is not available");

            // Sits like the Chair (the game's Swivel Chair under our model), so it is Subnautica only as well
            if (SeatPrefab.InBundle("Habitat_Toilet"))
            {
                new SeatPrefab("Habitat_Toilet", "Toilet", "A toilet. Sit down; the lid lifts as you come near.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 2),
                        }
                    })
                {
                    Configure = BathroomSet.ConfigureToilet,
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_Toilet is not in the bundle yet: the Toilet is not available");

            // Grows what the game's indoor growbed grows, in four pockets, and picks what is ripe into its drawer
            if (FurniturePrefab.InBundle("Habitat_PlantGrower"))
            {
                new FurniturePrefab("Habitat_PlantGrower", "Plant Grower",
                    "A glass grow chamber with four planting pockets. On the base's power its arm picks what is ripe into the harvest drawer, and plants a crop again once it has been harvested whole.",
                    new RecipeData
                    {
                        craftAmount = 1,
                        Ingredients = new List<Ingredient>
                        {
                            new Ingredient(TechType.Titanium, 4),
                            new Ingredient(TechType.Glass, 2),
                            new Ingredient(TechType.ComputerChip, 1),
                            new Ingredient(TechType.CopperWire, 1),
                        }
                    })
                {
                    Configure = machine =>
                    {
                        PlantGrowerStation.Configure(machine);
                    },
                    ConfigureAsync = PlantGrowerStation.ConfigureAsync,
                }.Register();
            }
            else
                Logger.LogInfo("Habitat_PlantGrower is not in the bundle yet: the Plant Grower is not available");
#endif
        }
    }
}
