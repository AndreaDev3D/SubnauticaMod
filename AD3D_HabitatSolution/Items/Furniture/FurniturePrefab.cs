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
    // A floor-standing piece of furniture from the bundle: "<ClassID>.prefab", whose first child is the model, and
    // "<ClassID>.png" as the icon. On its own it only stands there; Configure adds what the item does.
    public class FurniturePrefab
    {
        public PrefabInfo PrefabInfo { get; }
        public RecipeData RecipeData { get; }

        public CustomPrefab CustomPrefab { get; }   // for gadgets (a craft tree, ...) added before Register()

        // floor item: it may rotate (wall items must not, see issue 6)
        public ConstructableFlags Flags = ConstructableFlags.Ground | ConstructableFlags.Inside |
            ConstructableFlags.AllowedOnConstructable | ConstructableFlags.Rotatable;
        public bool UseGlass;   // the model has a "...TRANSPARENT" material that should become the game's own glass

        public Action<GameObject> Configure;                     // per-prefab components, set in Plugin.cs
        public Func<GameObject, IEnumerator> ConfigureAsync;     // same, for what needs another prefab loaded first

        public FurniturePrefab(string classID, string friendlyName, string description, RecipeData recipeData)
        {
            var icon = Plugin.AssetBundle.LoadAsset<Texture2D>($"{classID}.png");
            PrefabInfo = PrefabInfo
                .WithTechType(classID, friendlyName, description, unlockAtStart: true)
                .WithIcon(icon != null ? ImageUtils.LoadSpriteFromTexture(icon) : SpriteManager.Get(TechType.Titanium));
            RecipeData = recipeData;
            CustomPrefab = new CustomPrefab(PrefabInfo);
        }

        public static bool InBundle(string classID)
        {
            return Plugin.AssetBundle != null && Plugin.AssetBundle.LoadAsset<GameObject>($"{classID}.prefab") != null;
        }

        public void Register()
        {
            CustomPrefab.SetGameObject(GetGameObject);
            CustomPrefab.SetRecipe(RecipeData);
            CustomPrefab.SetPdaGroupCategory(TechGroup.InteriorModules, TechCategory.InteriorModule);
            CustomPrefab.Register();
        }

        private IEnumerator GetGameObject(IOut<GameObject> result)
        {
            if (UseGlass)
                yield return Runtime.GlassModifier.WaitUntilReady();   // the game's glass is loaded at the main menu

            var prefab = UnityEngine.Object.Instantiate(Plugin.AssetBundle.LoadAsset<GameObject>($"{PrefabInfo.ClassID}.prefab"));
            prefab.name = PrefabInfo.ClassID;
            prefab.SetActive(false); // Nautilus caches the prefab as it is handed back: it must stay inactive

            PrefabUtils.AddBasicComponents(prefab, PrefabInfo.ClassID, PrefabInfo.TechType, LargeWorldEntity.CellLevel.Medium);
            if (UseGlass)
                MaterialUtils.ApplySNShaders(prefab, 4f, 1f, 1f, new Runtime.GlassModifier());
            else
                MaterialUtils.ApplySNShaders(prefab);

            var constructable = PrefabUtils.AddConstructable(prefab, PrefabInfo.TechType, Flags,
                prefab.transform.GetChild(0).gameObject);
            constructable.forceUpright = true;
#if SN
            constructable.ExcludeFromSubParentRigidbody();
#endif

            Configure?.Invoke(prefab);
            if (ConfigureAsync != null)
                yield return ConfigureAsync(prefab);

            // a buildable in the Cyclops drifts if any rigidbody is left on it
            foreach (var rb in prefab.GetComponentsInChildren<Rigidbody>(true))
                UnityEngine.Object.DestroyImmediate(rb);

            result.Set(prefab);
            yield break;
        }
    }
}
