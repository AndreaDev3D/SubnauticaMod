using AD3D_HabitatSolution.Runtime;
using Nautilus.Assets;
using Nautilus.Assets.Gadgets;
using Nautilus.Crafting;
using Nautilus.Extensions;
using Nautilus.Utility;
using System;
using System.Collections;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // A floor-standing fridge from the bundle: "<ClassID>.prefab", whose first child is the model, and "<ClassID>.png"
    // as the icon.
    public class FridgePrefab
    {
        public PrefabInfo PrefabInfo { get; }
        public RecipeData RecipeData { get; }

        public Vector2Int StorageSize = new Vector2Int(6, 8);
        public Action<FridgeController> Configure;   // per-prefab tuning, set in Plugin.cs

        public FridgePrefab(string classID, string friendlyName, string description, RecipeData recipeData)
        {
            var icon = Plugin.AssetBundle.LoadAsset<Texture2D>($"{classID}.png");
            PrefabInfo = PrefabInfo
                .WithTechType(classID, friendlyName, description, unlockAtStart: true)
                .WithIcon(icon != null ? ImageUtils.LoadSpriteFromTexture(icon) : SpriteManager.Get(TechType.Titanium));
            RecipeData = recipeData;
        }

        public static bool InBundle(string classID)
        {
            return Plugin.AssetBundle != null && Plugin.AssetBundle.LoadAsset<GameObject>($"{classID}.prefab") != null;
        }

        public void Register()
        {
            var customPrefab = new CustomPrefab(PrefabInfo);
            customPrefab.SetGameObject(GetGameObject);
            customPrefab.SetRecipe(RecipeData);
            customPrefab.SetPdaGroupCategory(TechGroup.InteriorModules, TechCategory.InteriorModule);
            customPrefab.Register();
        }

        private IEnumerator GetGameObject(IOut<GameObject> result)
        {
            var prefab = UnityEngine.Object.Instantiate(Plugin.AssetBundle.LoadAsset<GameObject>($"{PrefabInfo.ClassID}.prefab"));
            prefab.name = PrefabInfo.ClassID;
            prefab.SetActive(false); // Nautilus caches the prefab as it is handed back: it must stay inactive

            PrefabUtils.AddBasicComponents(prefab, PrefabInfo.ClassID, PrefabInfo.TechType, LargeWorldEntity.CellLevel.Medium);
            MaterialUtils.ApplySNShaders(prefab);

            // floor item: it may rotate (wall items must not, see issue 6)
            var constructable = PrefabUtils.AddConstructable(prefab, PrefabInfo.TechType,
                ConstructableFlags.Ground | ConstructableFlags.Inside | ConstructableFlags.AllowedOnConstructable |
                ConstructableFlags.Rotatable, prefab.transform.GetChild(0).gameObject);
            constructable.forceUpright = true;
#if SN
            constructable.ExcludeFromSubParentRigidbody();
#endif

            // The storage root must be a direct child of the prefab root, or the stored items lose their parent on load
            var root = new GameObject("StorageRoot");
            root.transform.SetParent(prefab.transform, false);
            var identifier = root.AddComponent<ChildObjectIdentifier>();
            identifier.ClassId = $"{PrefabInfo.ClassID}Storage";

            var storage = prefab.AddComponent<StorageContainer>();
            storage.prefabRoot = prefab;
            storage.storageRoot = identifier;
            storage.width = StorageSize.x;
            storage.height = StorageSize.y;
            storage.storageLabel = "Fridge";   // the title over the grid (the game shows "STORAGE" without one)
            storage.preventDeconstructionIfNotEmpty = true;

            var controller = prefab.AddComponent<FridgeController>();
            Configure?.Invoke(controller);
            storage.hoverText = controller.HoverText;

            // a buildable in the Cyclops drifts if any rigidbody is left on it
            foreach (var rb in prefab.GetComponentsInChildren<Rigidbody>(true))
                UnityEngine.Object.DestroyImmediate(rb);

            result.Set(prefab);
            yield break;
        }
    }
}
