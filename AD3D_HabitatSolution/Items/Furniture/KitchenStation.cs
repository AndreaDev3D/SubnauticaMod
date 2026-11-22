using AD3D_HabitatSolution.Runtime;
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

            var controller = kitchen.AddComponent<KitchenController>();
            controller.CupboardLeft = AddCupboard(kitchen, controller.LeftDoorName, "Left");
            controller.CupboardRight = AddCupboard(kitchen, controller.RightDoorName, "Right");
        }

        // A cupboard is its own small locker. Its hand target is a thin box just in front of its door, so the look
        // ray meets it before the cabinet's collider, which belongs to the cooking station.
        private static StorageContainer AddCupboard(GameObject kitchen, string doorName, string side)
        {
            Transform door = null;
            foreach (var child in kitchen.GetComponentsInChildren<Transform>(true))
                if (child.name == doorName)
                    door = child;
            var mesh = door != null ? door.GetComponent<MeshFilter>() : null;
            if (mesh == null || mesh.sharedMesh == null)
            {
                Plugin.Logger.LogWarning($"Kitchen: door '{doorName}' not found: no {side.ToLowerInvariant()} cupboard storage");
                return null;
            }

            // the door's box in the kitchen's own space (the prefab is inactive here, so renderer bounds are not usable)
            var local = mesh.sharedMesh.bounds;
            var bounds = new Bounds(kitchen.transform.InverseTransformPoint(door.TransformPoint(local.center)), Vector3.zero);
            for (var i = 0; i < 8; i++)
            {
                var corner = local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                bounds.Encapsulate(kitchen.transform.InverseTransformPoint(door.TransformPoint(corner)));
            }

            // the storage root must be a direct child of the prefab root, or the stored items lose their parent on load
            var root = new GameObject($"CupboardStorage{side}");
            root.transform.SetParent(kitchen.transform, false);
            var rootId = root.AddComponent<ChildObjectIdentifier>();
            rootId.ClassId = $"Habitat_KitchenCupboardStorage{side}";

            var cupboard = new GameObject($"Cupboard{side}");
            cupboard.transform.SetParent(kitchen.transform, false);
            cupboard.AddComponent<ChildObjectIdentifier>().ClassId = $"Habitat_KitchenCupboard{side}";
            var box = cupboard.AddComponent<BoxCollider>();
            // The front of the kitchen is +Z. The cabinet's own collider reaches out to the worktop's edge, past the
            // doors, so the hand box goes in front of whichever is further out.
            var front = bounds.max.z;
            foreach (var other in kitchen.GetComponentsInChildren<BoxCollider>(true))
            {
                if (other == box)
                    continue;
                var centre = kitchen.transform.InverseTransformPoint(other.transform.TransformPoint(other.center));
                var half = other.size * 0.5f;
                var overlapsDoor = centre.y - half.y < bounds.max.y && centre.y + half.y > bounds.min.y
                    && centre.x - half.x < bounds.max.x && centre.x + half.x > bounds.min.x;
                if (overlapsDoor)
                    front = Mathf.Max(front, centre.z + half.z);
            }
            const float depth = 0.06f;
            box.center = new Vector3(bounds.center.x, bounds.center.y, front + 0.04f - depth * 0.5f);
            box.size = new Vector3(bounds.size.x, bounds.size.y, depth);

            var storage = cupboard.AddComponent<StorageContainer>();
            storage.prefabRoot = kitchen;
            storage.storageRoot = rootId;
            storage.width = 4;
            storage.height = 4;
            storage.hoverText = "Open Cupboard";
            storage.storageLabel = "Cupboard";
            storage.preventDeconstructionIfNotEmpty = true;
            return storage;
        }

        // What can only come from the game's own Fabricator: the two textures of the "being made" look of the item on
        // the hob, and its open, close and working sounds.
        public static IEnumerator ConfigureAsync(GameObject kitchen)
        {
            var task = CraftData.GetPrefabForTechTypeAsync(TechType.Fabricator, false);
            yield return task;
            var prefab = task.GetResult();
            if (prefab == null)
                yield break;

            var source = prefab.GetComponentInChildren<CrafterGhostModel>(true);
            var ghost = kitchen.GetComponentInChildren<CrafterGhostModel>(true);
            if (source != null && ghost != null)
            {
                ghost._EmissiveTex = source._EmissiveTex;
                ghost._NoiseTex = source._NoiseTex;
            }

            var fabricator = prefab.GetComponentInChildren<Fabricator>(true);
            var controller = kitchen.GetComponent<KitchenController>();
            if (fabricator == null || controller == null)
                yield break;
            controller.OpenSound = fabricator.openSound;
            controller.CloseSound = fabricator.closeSound;
            try
            {
                // the working sound is an emitter component: copy it onto the cooking spot, stopped
                if (fabricator.fabricateSound != null && ghost != null)
                {
                    var loop = ghost.gameObject.AddComponent<FMODUnity.StudioEventEmitter>();
                    JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(fabricator.fabricateSound), loop);
                    controller.CookLoop = loop;
                }
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"Kitchen: no cooking sound ({ex.Message})");
            }
        }
    }
}
