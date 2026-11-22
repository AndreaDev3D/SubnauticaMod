using Nautilus.Assets;
using Nautilus.Assets.Gadgets;
using Nautilus.Assets.PrefabTemplates;
using Nautilus.Crafting;
using Nautilus.Utility;
using System.Collections.Generic;
using UnityEngine;
#if SN
using static CraftData;
#endif

namespace AD3D_HabitatSolution.Items.Food
{
    // A dish made in the Kitchen. The rule for its values: about 25% more food and water than its ingredients add up
    // to, and it goes off at half the speed of cooked fish. Drinks do not go off.
    public class Dish
    {
        public const float CookedFishDecayRate = 0.015f;   // the game's rate for cooked fish, per second of game time

        public string ClassID;
        public string Name;
        public string Description;
        public string Tab;            // the Kitchen menu tab it is listed in
        public TechType Model;        // the game item whose model and icon it borrows until it has its own
        public float Food;
        public float Water;
        public bool GoesOff = true;
        public List<Ingredient> Ingredients;

        public TechType TechType { get; private set; }

        public float ModelHeight = 0.25f;   // of its own model, for the "being made" effect

        // The dish's own model and icon, once the bundle has them: "<ClassID>.prefab" (child 0 the model, child 1 a
        // "Collider" object) and "<ClassID>.png". Until then it looks like the borrowed game item.
        private GameObject OwnPrefab => Plugin.AssetBundle != null ? Plugin.AssetBundle.LoadAsset<GameObject>($"{ClassID}.prefab") : null;

        public void Register()
        {
            var ownIcon = Plugin.AssetBundle != null ? Plugin.AssetBundle.LoadAsset<Texture2D>($"{ClassID}.png") : null;
            var info = PrefabInfo
                .WithTechType(ClassID, Name, Description, unlockAtStart: true)
                .WithIcon(ownIcon != null ? ImageUtils.LoadSpriteFromTexture(ownIcon) : SpriteManager.Get(Model));
            TechType = info.TechType;

            var prefab = new CustomPrefab(info);
            prefab.SetGameObject(new CloneTemplate(info, Model)
            {
                ModifyPrefab = item =>
                {
                    var eatable = item.GetComponent<Eatable>();
                    if (eatable == null)
                        eatable = item.AddComponent<Eatable>();
                    eatable.foodValue = Food;
                    eatable.waterValue = Water;
                    eatable.decomposes = GoesOff;
                    eatable.kDecayRate = GoesOff ? CookedFishDecayRate * 0.5f : 0f;

                    var own = OwnPrefab;
                    if (own != null)
                        UseOwnModel(item, own);
                }
            });
            prefab.SetRecipe(new RecipeData { craftAmount = 1, Ingredients = Ingredients });
#if SN
            prefab.SetPdaGroupCategory(TechGroup.Survival, TechCategory.CookedFood);
#else
            prefab.SetPdaGroupCategory(TechGroup.Survival, TechCategory.FoodAndDrinks);
#endif
            prefab.Register();
        }

        // The borrowed item keeps everything that makes it a food item (pick up, drop, eat, save); only what is seen and
        // touched is replaced.
        private void UseOwnModel(GameObject item, GameObject own)
        {
            foreach (var fx in item.GetComponentsInChildren<VFXFabricating>(true)) Object.DestroyImmediate(fx);
            foreach (var lod in item.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(lod);
            foreach (var renderer in item.GetComponentsInChildren<Renderer>(true)) Object.DestroyImmediate(renderer);
            foreach (var filter in item.GetComponentsInChildren<MeshFilter>(true)) Object.DestroyImmediate(filter);
            foreach (var collider in item.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);

            var source = Object.Instantiate(own);
            Transform model = null, shape = null;
            foreach (Transform child in source.transform)
            {
                if (child.name == "Collider") shape = child;
                else if (model == null) model = child;
            }
            if (model == null)
            {
                Object.DestroyImmediate(source);
                Plugin.Logger.LogWarning($"{ClassID}: its prefab in the bundle has no model");
                return;
            }

            // The crafting station shows a copy of the object that carries VFXFabricating, with its own rotation
            // cleared: so that object is a plain holder, and the model keeps its import rotation inside it.
            var art = new GameObject("Art");
            art.transform.SetParent(item.transform, false);
            model.SetParent(art.transform, false);
            if (shape != null)
                shape.SetParent(item.transform, false);
            Object.DestroyImmediate(source);

            MaterialUtils.ApplySNShaders(art);
            var fabricating = art.AddComponent<VFXFabricating>();
            fabricating.localMinY = -0.02f;
            fabricating.localMaxY = ModelHeight + 0.03f;
            fabricating.scaleFactor = 1f;

            var sky = item.GetComponent<SkyApplier>();
            if (sky != null)
                sky.renderers = art.GetComponentsInChildren<Renderer>(true);
        }
    }

    public static class Dishes
    {
        // Menu tabs, in order: id, name shown
        public static readonly string[][] Tabs =
        {
            new[] { "Stews", "Stews" },
            new[] { "Bento", "Bento" },
            new[] { "Greens", "Plant Dishes" },
            new[] { "Drinks", "Drinks" },
        };

        public static readonly List<Dish> All = new List<Dish>
        {
#if SN
            // ---- fish stews: a cooked fish, water and a plant in one pouch
            new Dish
            {
                ClassID = "Habitat_PeeperStew", ModelHeight = 0.21f, Name = "Peeper Stew", Tab = "Stews", Model = TechType.NutrientBlock,
                Description = "Cooked peeper simmered with creepvine. Food and water in one pouch; keeps twice as long as cooked fish.",
                Food = 44, Water = 33,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.CookedPeeper, 1), new Ingredient(TechType.FilteredWater, 1), new Ingredient(TechType.CreepvinePiece, 1) },
            },
            new Dish
            {
                ClassID = "Habitat_ReginaldChowder", ModelHeight = 0.21f, Name = "Reginald Chowder", Tab = "Stews", Model = TechType.NutrientBlock,
                Description = "A thick chowder of cooked reginald and Chinese potato. A full meal; keeps twice as long as cooked fish.",
                Food = 70, Water = 34,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.CookedReginald, 1), new Ingredient(TechType.FilteredWater, 1), new Ingredient(TechType.PurpleVegetable, 1) },
            },
            new Dish
            {
                ClassID = "Habitat_BladderfishBroth", ModelHeight = 0.21f, Name = "Bladderfish Broth", Tab = "Stews", Model = TechType.NutrientBlock,
                Description = "A light broth of two cooked bladderfish. More water than food; keeps twice as long as cooked fish.",
                Food = 40, Water = 48,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.CookedBladderfish, 2), new Ingredient(TechType.DisinfectedWater, 1) },
            },

            // ---- bento: raw fish rolled with creepvine, several to a box
            new Dish
            {
                ClassID = "Habitat_ReefMakiBento", ModelHeight = 0.06f, Name = "Reef Maki Bento", Tab = "Bento", Model = TechType.NutrientBlock,
                Description = "Boomerang and holefish rolled in creepvine. Keeps twice as long as cooked fish.",
                Food = 60, Water = 10,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.Boomerang, 1), new Ingredient(TechType.HoleFish, 1), new Ingredient(TechType.CreepvinePiece, 2) },
            },
            new Dish
            {
                ClassID = "Habitat_PeeperNigiriBento", ModelHeight = 0.06f, Name = "Peeper Nigiri Bento", Tab = "Bento", Model = TechType.NutrientBlock,
                Description = "Two peepers sliced over pressed Chinese potato, wrapped in creepvine. Keeps twice as long as cooked fish.",
                Food = 90, Water = 15,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.Peeper, 2), new Ingredient(TechType.PurpleVegetable, 1), new Ingredient(TechType.CreepvinePiece, 1) },
            },
            new Dish
            {
                ClassID = "Habitat_DeepSashimiBento", ModelHeight = 0.06f, Name = "Deep Sashimi Bento", Tab = "Bento", Model = TechType.NutrientBlock,
                Description = "Reginald, spadefish and hoopfish, sliced and boxed. The biggest meal the Kitchen makes; keeps twice as long as cooked fish.",
                Food = 100, Water = 12,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.Reginald, 1), new Ingredient(TechType.Spadefish, 1), new Ingredient(TechType.Hoopfish, 1), new Ingredient(TechType.CreepvinePiece, 1) },
            },

            // ---- plant dishes: no fish
            new Dish
            {
                ClassID = "Habitat_MelonSalad", ModelHeight = 0.21f, Name = "Marblemelon Salad", Tab = "Greens", Model = TechType.NutrientBlock,
                Description = "Marblemelon, bulbo tree and lantern fruit. Food and water with no fish; keeps twice as long as cooked fish.",
                Food = 38, Water = 34,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.Melon, 1), new Ingredient(TechType.BulboTreePiece, 1), new Ingredient(TechType.HangingFruit, 1) },
            },
            new Dish
            {
                ClassID = "Habitat_PotatoMash", ModelHeight = 0.21f, Name = "Potato Mash", Tab = "Greens", Model = TechType.NutrientBlock,
                Description = "Three Chinese potatoes, mashed and salted. Keeps twice as long as cooked fish.",
                Food = 45, Water = 11,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.PurpleVegetable, 3), new Ingredient(TechType.Salt, 1) },
            },

            // ---- drinks: do not go off
            new Dish
            {
                ClassID = "Habitat_LanternJuice", Name = "Lantern Fruit Juice", Tab = "Drinks", Model = TechType.FilteredWater, GoesOff = false,
                Description = "Two lantern fruits pressed into water. Does not go off.",
                Food = 25, Water = 33,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.HangingFruit, 2), new Ingredient(TechType.FilteredWater, 1) },
            },
            new Dish
            {
                ClassID = "Habitat_MelonCooler", Name = "Melon Cooler", Tab = "Drinks", Model = TechType.FilteredWater, GoesOff = false,
                Description = "Marblemelon blended with water. Does not go off.",
                Food = 15, Water = 43,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.Melon, 1), new Ingredient(TechType.FilteredWater, 1) },
            },
            new Dish
            {
                ClassID = "Habitat_CreepvineBrew", Name = "Creepvine Brew", Tab = "Drinks", Model = TechType.Coffee, GoesOff = false,
                Description = "A hot, bitter drink brewed from creepvine seeds. Does not go off.",
                Food = 6, Water = 40,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.CreepvineSeedCluster, 1), new Ingredient(TechType.DisinfectedWater, 1) },
            },
#endif
        };

        // Registers every dish and lists it in the Kitchen's menu
        public static void RegisterAll(FabricatorGadget kitchenMenu)
        {
            foreach (var dish in All)
                dish.Register();

            foreach (var tab in Tabs)
            {
                var dishes = All.FindAll(d => d.Tab == tab[0]);
                if (dishes.Count == 0)
                    continue;
                // its own icon, "Assets/Tab_<id>.png" beside the mod (drawn in Polyform); else the first dish's stand-in
                var file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location), "Assets", $"Tab_{tab[0]}.png");
                var icon = System.IO.File.Exists(file) ? ImageUtils.LoadSpriteFromFile(file) : SpriteManager.Get(dishes[0].Model);
                kitchenMenu.AddTabNode(tab[0], tab[1], icon);
                foreach (var dish in dishes)
                    kitchenMenu.AddCraftNode(dish.TechType, tab[0]);
            }
        }
    }
}
