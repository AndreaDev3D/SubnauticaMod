using Nautilus.Assets;
using Nautilus.Assets.Gadgets;
using Nautilus.Crafting;
using Nautilus.Utility;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
#if SN
using static CraftData;
#endif

namespace AD3D_HabitatSolution.Items.Furniture
{
    // A buildable made in code, with no asset bundle: a 1 m block on the floor. Development only.
    public class PlaceholderPrefab
    {
        public PrefabInfo PrefabInfo { get; }

        public Vector3 Size = Vector3.one;

        public PlaceholderPrefab(string classID, string friendlyName, string description)
        {
            PrefabInfo = PrefabInfo
                .WithTechType(classID, friendlyName, description, unlockAtStart: true)
                .WithIcon(SpriteManager.Get(TechType.Titanium));
        }

        public void Register()
        {
            var customPrefab = new CustomPrefab(PrefabInfo);
            customPrefab.SetGameObject(GetGameObject);
            customPrefab.SetRecipe(new RecipeData
            {
                craftAmount = 1,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.Titanium, 1) }
            });
            customPrefab.SetPdaGroupCategory(TechGroup.InteriorModules, TechCategory.InteriorModule);
            customPrefab.Register();
        }

        private IEnumerator GetGameObject(IOut<GameObject> result)
        {
            var prefab = new GameObject(PrefabInfo.ClassID);
            prefab.SetActive(false); // Nautilus caches the prefab as it is handed back: it must stay inactive

            // the block sits on the floor: the root is at its base
            var model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            model.name = "model";
            model.transform.SetParent(prefab.transform, false);
            model.transform.localScale = Size;
            model.transform.localPosition = new Vector3(0f, Size.y * 0.5f, 0f);

            PrefabUtils.AddBasicComponents(prefab, PrefabInfo.ClassID, PrefabInfo.TechType, LargeWorldEntity.CellLevel.Medium);
            MaterialUtils.ApplySNShaders(prefab);

            // floor item: it may rotate (wall items must not, see issue 6)
            var constructable = PrefabUtils.AddConstructable(prefab, PrefabInfo.TechType,
                ConstructableFlags.Ground | ConstructableFlags.Inside | ConstructableFlags.Outside |
                ConstructableFlags.AllowedOnConstructable | ConstructableFlags.Rotatable, model);
            constructable.forceUpright = true;
#if SN
            constructable.ExcludeFromSubParentRigidbody();
#endif

            // a buildable in the Cyclops drifts if any rigidbody is left on it
            foreach (var rb in prefab.GetComponentsInChildren<Rigidbody>(true))
                Object.DestroyImmediate(rb);

            result.Set(prefab);
            yield break;
        }
    }
}
