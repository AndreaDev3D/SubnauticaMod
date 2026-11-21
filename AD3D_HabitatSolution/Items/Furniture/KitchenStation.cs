using HarmonyLib;
using Nautilus.Assets.Gadgets;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // What makes the Kitchen a cooking station: the game's own crafting station component (GhostCrafter, the base of
    // the Fabricator and the Modification Station) with a food-only menu.
    public static class KitchenStation
    {
        // Where the food being made appears: the middle of the hob, just above the glass. Prefab space, for the model
        // at its delivered size (Blender hob centre (-0.6375, -0.0925, 0.872) x 1.2; Unity is (-x, z, -y)).
        public static readonly Vector3 CookingSpot = new Vector3(0.765f, 1.07f, 0.111f);

        private static readonly Dictionary<string, string> TabNames = new Dictionary<string, string>
        {
            { "Water", "Water" },
            { "CookedFood", "Cooked Food" },
            { "CuredFood", "Cured Food" },
        };

        // The menu is the Fabricator's "Survival" section, copied tab by tab from the game's own definition, so it
        // holds whatever food that game has (Subnautica and Below Zero differ). New dishes get their own tab later.
        public static void AddFoodMenu(FabricatorGadget fabricator)
        {
            CraftNode survival = null;
            try
            {
                var scheme = AccessTools.Method(typeof(CraftTree), "FabricatorScheme")?.Invoke(null, null) as CraftNode;
                survival = scheme?["Survival"] as CraftNode;
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogError($"Kitchen: could not read the Fabricator's menu: {ex.Message}");
            }
            if (survival == null)
            {
                Plugin.Logger.LogWarning("Kitchen: the Fabricator's Survival section was not found: the Kitchen's menu is empty");
                return;
            }

            foreach (var tabNode in (IEnumerable<TreeNode>)survival)
            {
                var tab = tabNode as CraftNode;
                if (tab == null || tab.action != TreeAction.Expand)
                    continue;

                var items = new List<TechType>();
                foreach (var itemNode in (IEnumerable<TreeNode>)tab)
                {
                    var item = itemNode as CraftNode;
                    if (item != null && item.action == TreeAction.Craft && item.techType0 != TechType.None)
                        items.Add(item.techType0);
                }
                if (items.Count == 0)
                    continue;

                fabricator.AddTabNode(tab.id, TabNames.TryGetValue(tab.id, out var name) ? name : tab.id, SpriteManager.Get(items[0]));
                foreach (var techType in items)
                    fabricator.AddCraftNode(techType, tab.id);
            }
        }

        public static void Configure(GameObject kitchen, CraftTree.Type craftTree)
        {
            var logic = kitchen.AddComponent<CrafterLogic>();
            var crafter = kitchen.AddComponent<GhostCrafter>();
            crafter.crafterLogic = logic;
            crafter.craftTree = craftTree;
            crafter.handOverText = "Use Kitchen";
            crafter.closeDistance = 4.5f;   // measured from the middle of a 2.9 m long unit

            var spot = new GameObject("CookingSpot");
            spot.transform.SetParent(kitchen.transform, false);
            spot.transform.localPosition = CookingSpot;
            var ghost = spot.AddComponent<CrafterGhostModel>();
            ghost.itemSpawnPoint = spot.transform;
            crafter.ghost = ghost;
        }

        // The "being made" look of the item on the hob uses two textures that only the game's Fabricator has
        public static IEnumerator ConfigureAsync(GameObject kitchen)
        {
            var task = CraftData.GetPrefabForTechTypeAsync(TechType.Fabricator, false);
            yield return task;
            var fabricator = task.GetResult();
            var source = fabricator != null ? fabricator.GetComponentInChildren<CrafterGhostModel>(true) : null;
            var ghost = kitchen.GetComponentInChildren<CrafterGhostModel>(true);
            if (source != null && ghost != null)
            {
                ghost._EmissiveTex = source._EmissiveTex;
                ghost._NoiseTex = source._NoiseTex;
            }
        }
    }
}
