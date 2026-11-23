using AD3D_HabitatSolution.Runtime;
using Nautilus.Assets.Gadgets;
using Nautilus.Crafting;
using Nautilus.Handlers;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // What makes the Laboratory a crafting station: the game's own GhostCrafter (as in the Kitchen) with its own menu,
    // a cupboard behind HL_Door, and a click area over the open work area above the worktop.
    public static class LaboratoryStation
    {
        public const string MedicineTab = "Medicine";
        public const string ChemicalsTab = "Chemicals";

        public static float WorkAreaHeight = 0.40f;   // how high above the worktop the work area's click box reaches

        // The menu: "Medicine" (the First Aid Kit) and "Chemicals" (double batches, see Items/Lab/ChemicalBatches.cs).
        public static void AddMenu(FabricatorGadget menu)
        {
            // the game's own kit recipe (both games have one: Fiber Mesh 1); only if a game had none would it get one
            RecipeData kit = null;
            try
            {
                kit = CraftDataHandler.GetRecipeData(TechType.FirstAidKit);
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"Laboratory: could not read the First Aid Kit's recipe: {ex.Message}");
            }
            if (kit == null || kit.Ingredients == null || kit.Ingredients.Count == 0)
            {
                Plugin.Logger.LogInfo("Laboratory: this game has no First Aid Kit recipe: it is given Fiber Mesh 1");
                CraftDataHandler.SetRecipeData(TechType.FirstAidKit, new RecipeData
                {
                    craftAmount = 1,
                    Ingredients = new List<Ingredient> { new Ingredient(TechType.FiberMesh, 1) },
                });
            }
            menu.AddTabNode(MedicineTab, "Medicine", SpriteManager.Get(TechType.FirstAidKit));
            menu.AddCraftNode(TechType.FirstAidKit, MedicineTab);

            if (Lab.ChemicalBatches.RegisterAll(menu, ChemicalsTab, "Chemicals") == 0)
                Plugin.Logger.LogInfo("Laboratory: no chemical has a recipe in this game: no Chemicals tab");
        }

        public static void Configure(GameObject lab, CraftTree.Type craftTree)
        {
            var logic = lab.AddComponent<CrafterLogic>();
            var crafter = lab.AddComponent<GhostCrafter>();
            crafter.crafterLogic = logic;
            crafter.craftTree = craftTree;
            crafter.handOverText = "Use Laboratory";
            crafter.closeDistance = 3.5f;   // from the middle of the bench, on the floor

            var controller = lab.AddComponent<LaboratoryController>();
            var model = PartTools.ModelOf(lab.transform);
            var pad = PartTools.Find(model, controller.PadName);
            Vector3 padLocal;
            if (pad != null)
                padLocal = PartTools.LocalOf(lab.transform, pad);
            else
            {
                // no marker: the middle of the body's top
                padLocal = PartTools.Box(lab.transform, PartTools.Find(model, controller.BodyName), out var body)
                    ? new Vector3(body.center.x, body.max.y, body.center.z) : new Vector3(0f, 0.9f, 0f);
                Plugin.Logger.LogWarning($"Laboratory: '{controller.PadName}' is not in the model: the work spot is guessed at {padLocal}");
            }

            var spot = new GameObject("WorkSpot");
            spot.transform.SetParent(lab.transform, false);
            spot.transform.localPosition = padLocal;
            var ghost = spot.AddComponent<CrafterGhostModel>();
            ghost.itemSpawnPoint = spot.transform;
            crafter.ghost = ghost;

            AddWorkArea(lab, controller, padLocal);
            controller.Cupboard = AddCupboard(lab, controller.DoorName);
        }

        // The open space above the worktop is the crafting station's click area: a box from the worktop up, as wide
        // as the bench, whose front stands in front of every box collider of the bench at that height, so the look
        // ray meets it first. It has no hand target of its own: the game walks up to the root and finds the
        // GhostCrafter.
        private static void AddWorkArea(GameObject lab, LaboratoryController controller, Vector3 padLocal)
        {
            var model = PartTools.ModelOf(lab.transform);
            var hasBody = PartTools.Box(lab.transform, PartTools.Find(model, controller.BodyName), out var body);
            var minX = hasBody ? body.min.x : padLocal.x - 0.6f;
            var maxX = hasBody ? body.max.x : padLocal.x + 0.6f;
            var front = hasBody ? body.max.z : padLocal.z + 0.3f;
            var bottom = padLocal.y + 0.01f;
            var top = padLocal.y + WorkAreaHeight;

            foreach (var other in lab.GetComponentsInChildren<BoxCollider>(true))
            {
                var shape = PartTools.ColliderBox(lab.transform, other);
                var overlaps = shape.min.y < top && shape.max.y > bottom && shape.min.x < maxX && shape.max.x > minX;
                if (overlaps)
                    front = Mathf.Max(front, shape.max.z);
            }
            var back = Mathf.Min(padLocal.z - 0.05f, hasBody ? Mathf.Max(body.min.z, padLocal.z - (front - padLocal.z)) : padLocal.z - 0.3f);

            var holder = new GameObject("WorkArea");
            holder.transform.SetParent(lab.transform, false);
            var box = holder.AddComponent<BoxCollider>();
            box.center = new Vector3((minX + maxX) * 0.5f, (bottom + top) * 0.5f, (back + front + 0.02f) * 0.5f);
            box.size = new Vector3(maxX - minX, top - bottom, front + 0.02f - back);
        }

        // The cupboard behind HL_Door is its own small locker (4 x 4), opened by a thin box just in front of the door.
        private static StorageContainer AddCupboard(GameObject lab, string doorName)
        {
            // the storage root must be a direct child of the prefab root, or the stored items lose their parent on load
            var root = new GameObject("CupboardStorage");
            root.transform.SetParent(lab.transform, false);
            var rootId = root.AddComponent<ChildObjectIdentifier>();
            rootId.ClassId = "Habitat_LaboratoryCupboardStorage";

            var cupboard = ClickBox.Make(lab, "Cupboard", 0f, doorName);
            if (cupboard == null)
            {
                Plugin.Logger.LogWarning($"Laboratory: door '{doorName}' not found: no cupboard");
                return null;
            }
            cupboard.AddComponent<ChildObjectIdentifier>().ClassId = "Habitat_LaboratoryCupboard";
            var storage = cupboard.AddComponent<StorageContainer>();
            storage.prefabRoot = lab;
            storage.storageRoot = rootId;
            storage.width = 4;
            storage.height = 4;
            storage.hoverText = "Open Cupboard";
            storage.storageLabel = "Laboratory Cupboard";
            storage.preventDeconstructionIfNotEmpty = true;
            return storage;
        }

        // What can only come from the game's own Fabricator: the two textures of the "being made" look, and its
        // open, close and working sounds (the same as the Kitchen).
        public static IEnumerator ConfigureAsync(GameObject lab)
        {
            var task = CraftData.GetPrefabForTechTypeAsync(TechType.Fabricator, false);
            yield return task;
            var prefab = task.GetResult();
            if (prefab == null)
                yield break;

            var source = prefab.GetComponentInChildren<CrafterGhostModel>(true);
            var ghost = lab.GetComponentInChildren<CrafterGhostModel>(true);
            if (source != null && ghost != null)
            {
                ghost._EmissiveTex = source._EmissiveTex;
                ghost._NoiseTex = source._NoiseTex;
            }

            var fabricator = prefab.GetComponentInChildren<Fabricator>(true);
            var controller = lab.GetComponent<LaboratoryController>();
            if (fabricator == null || controller == null)
                yield break;
            controller.OpenSound = fabricator.openSound;
            controller.CloseSound = fabricator.closeSound;
            try
            {
                if (fabricator.fabricateSound != null && ghost != null)
                {
                    var loop = ghost.gameObject.AddComponent<FMODUnity.StudioEventEmitter>();
                    JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(fabricator.fabricateSound), loop);
                    controller.WorkLoop = loop;
                }
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"Laboratory: no working sound ({ex.Message})");
            }
        }
    }
}
