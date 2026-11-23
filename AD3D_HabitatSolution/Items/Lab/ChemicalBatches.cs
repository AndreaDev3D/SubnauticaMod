using Nautilus.Assets;
using Nautilus.Assets.Gadgets;
using Nautilus.Assets.PrefabTemplates;
using Nautilus.Crafting;
using Nautilus.Handlers;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Lab
{
    // The Laboratory's double batches. Each is a small item of this mod that is never held: its recipe is the
    // chemical's own ingredients with a craft amount of 0 and the chemical twice as its linked items. The game's
    // CrafterLogic hands out "craft amount" of the item itself and then each linked item once, so crafting one gives
    // two of the chemical and nothing else (checked in CrafterLogic.TryPickupAsync of both games). Its only prefab is
    // a copy of the chemical, which is what the "being made" look on the worktop shows. The tooltip title is the
    // item's name (the game adds " x N" only for a craft amount above 1), hence names like "Bleach x2".
    public static class ChemicalBatches
    {
        private struct Chemical
        {
            public TechType Type;
            public string Id;
            public string Name;
        }

        // Include a chemical only when the game being played has a recipe for it (both games do today; their
        // ingredients differ, and are read from the game at load).
        private static readonly Chemical[] Chemicals =
        {
#if SN
            // Below Zero has no Bleach: its TechType is marked obsolete there and its Fabricator does not list it
            new Chemical { Type = TechType.Bleach, Id = "Bleach", Name = "Bleach" },
#endif
            new Chemical { Type = TechType.Lubricant, Id = "Lubricant", Name = "Lubricant" },
            new Chemical { Type = TechType.Benzene, Id = "Benzene", Name = "Benzene" },
            new Chemical { Type = TechType.HydrochloricAcid, Id = "HydrochloricAcid", Name = "Hydrochloric Acid" },
            new Chemical { Type = TechType.Polyaniline, Id = "Polyaniline", Name = "Polyaniline" },
            new Chemical { Type = TechType.AramidFibers, Id = "SyntheticFibers", Name = "Synthetic Fibers" },
        };

        // How many sets of the chemical's own ingredients a double batch takes. 1: the Laboratory makes two from one
        // set (the brief). 2 would make it a plain time saver.
        public const int IngredientSets = 1;

        // batch item -> the chemical it gives, for the icons (see RegisterIcons)
        private static readonly List<KeyValuePair<TechType, TechType>> Registered = new List<KeyValuePair<TechType, TechType>>();
        private static bool _iconsDone;

        // Registers every double batch whose chemical has a recipe, and lists them in the menu's tab. Returns how many.
        public static int RegisterAll(FabricatorGadget menu, string tabId, string tabName)
        {
            var ready = new List<KeyValuePair<Chemical, RecipeData>>();
            var onFabricator = FabricatorItems();
            foreach (var chemical in Chemicals)
            {
                // a chemical the game's own Fabricator does not make is not in this game, whatever its data says
                if (onFabricator != null && !onFabricator.Contains(chemical.Type))
                {
                    Plugin.Logger.LogInfo($"Laboratory: the game's Fabricator does not make {chemical.Name}: no double batch of it");
                    continue;
                }
                RecipeData recipe = null;
                try
                {
                    // the game's own data (Nautilus loads it if nobody has yet), or another mod's change to it
                    recipe = CraftDataHandler.GetRecipeData(chemical.Type);
                }
                catch (System.Exception ex)
                {
                    Plugin.Logger.LogWarning($"Laboratory: could not read the recipe of {chemical.Name}: {ex.Message}");
                }
                if (recipe == null || recipe.Ingredients == null || recipe.Ingredients.Count == 0)
                {
                    Plugin.Logger.LogInfo($"Laboratory: this game has no recipe for {chemical.Name}: no double batch of it");
                    continue;
                }
                ready.Add(new KeyValuePair<Chemical, RecipeData>(chemical, recipe));
            }
            if (ready.Count == 0)
                return 0;

            menu.AddTabNode(tabId, tabName, SpriteManager.Get(ready[0].Key.Type));
            foreach (var pair in ready)
            {
                var chemical = pair.Key;
                var ingredients = new List<Ingredient>();
                foreach (var ingredient in pair.Value.Ingredients)
                    ingredients.Add(new Ingredient(ingredient.techType, ingredient.amount * IngredientSets));

                // No icon now: the game's item icons may not be loaded yet this early. RegisterIcons gives it the
                // chemical's own icon once they are.
                var info = PrefabInfo.WithTechType($"Habitat_Batch_{chemical.Id}", $"{chemical.Name} x2",
                    $"A double batch: two {chemical.Name} from one set of its usual ingredients. Made in the Laboratory.",
                    unlockAtStart: true);
                var prefab = new CustomPrefab(info);
                prefab.SetGameObject(new CloneTemplate(info, chemical.Type));
                // twice the chemical's own time (two are made); 3 s each when the game's data cannot say
                var time = 3f;
                try
                {
                    if (TechData.GetCraftTime(chemical.Type, out var single) && single > 0f)
                        time = single;
                }
                catch (System.Exception)
                {
                    // the game's data is not loaded (another mod's recipe was found first): keep the default
                }
                prefab.SetRecipe(new RecipeData
                {
                    craftAmount = 0,
                    Ingredients = ingredients,
                    LinkedItems = new List<TechType> { chemical.Type, chemical.Type },
                }).WithCraftingTime(Mathf.Max(2f, time * 2f));
                prefab.Register();
                menu.AddCraftNode(info.TechType, tabId);
                Registered.Add(new KeyValuePair<TechType, TechType>(info.TechType, chemical.Type));
            }
            Plugin.Logger.LogInfo($"Laboratory: {Registered.Count} double batches registered");
            RegisterIcons();
            return Registered.Count;
        }

        // Everything the game's own Fabricator menu makes (its built-in definition, as the Kitchen reads it), or null
        // when that cannot be read (then nothing is filtered out by it).
        private static HashSet<TechType> FabricatorItems()
        {
            try
            {
                var scheme = HarmonyLib.AccessTools.Method(typeof(CraftTree), "FabricatorScheme")?.Invoke(null, null) as CraftNode;
                if (scheme == null)
                    return null;
                var items = new HashSet<TechType>();
                var open = new Stack<TreeNode>();
                open.Push(scheme);
                while (open.Count > 0)
                {
                    var node = open.Pop();
                    var craft = node as CraftNode;
                    if (craft != null && craft.action == TreeAction.Craft)
                        items.Add(craft.techType0);
                    foreach (var child in (IEnumerable<TreeNode>)node)
                        open.Push(child);
                }
                return items.Count > 0 ? items : null;
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"Laboratory: could not read the Fabricator's menu: {ex.Message}");
                return null;
            }
        }

        // Each batch shows its chemical's icon. Called again from every Laboratory until the game's icons are loaded.
        public static void RegisterIcons()
        {
            if (_iconsDone || !SpriteManager.hasInitialized)
                return;
            foreach (var pair in Registered)
            {
                var sprite = SpriteManager.Get(pair.Value, null);
                if (sprite != null)
                    SpriteHandler.RegisterSprite(pair.Key, sprite);
            }
            _iconsDone = true;
        }
    }
}
