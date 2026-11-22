#if SN
using AD3D_HabitatSolution.Runtime;
using Nautilus.Assets;
using Nautilus.Assets.Gadgets;
using Nautilus.Assets.PrefabTemplates;
using Nautilus.Crafting;
using Nautilus.Utility;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // A seat from the bundle ("<ClassID>.prefab": the model and a "Collider" object; "<ClassID>.png" as the icon).
    // Sitting is the game's own: the piece is a copy of the game's Swivel Chair, which keeps everything that makes
    // sitting work (Bench, its animator, the sit and stand-up cinematics, the obstacle checks). Only what is seen and
    // touched is replaced.
    public class SeatPrefab
    {
        public PrefabInfo PrefabInfo { get; }
        public RecipeData RecipeData { get; }

        public float SeatHeight = 0.495f;   // top of the seat cushion on our model, at the size it was delivered in
        public string SizeOption;           // temporary: which "size % (test)" option scales it, if any

        public SeatPrefab(string classID, string friendlyName, string description, RecipeData recipeData)
        {
            var icon = Plugin.AssetBundle.LoadAsset<Texture2D>($"{classID}.png");
            PrefabInfo = PrefabInfo
                .WithTechType(classID, friendlyName, description, unlockAtStart: true)
                .WithIcon(icon != null ? ImageUtils.LoadSpriteFromTexture(icon) : SpriteManager.Get(TechType.StarshipChair));
            RecipeData = recipeData;
        }

        public static bool InBundle(string classID)
        {
            return Plugin.AssetBundle != null && Plugin.AssetBundle.LoadAsset<GameObject>($"{classID}.prefab") != null;
        }

        public void Register()
        {
            var customPrefab = new CustomPrefab(PrefabInfo);
            customPrefab.SetGameObject(new CloneTemplate(PrefabInfo, TechType.StarshipChair) { ModifyPrefab = UseOwnModel });
            customPrefab.SetRecipe(RecipeData);
            customPrefab.SetPdaGroupCategory(TechGroup.InteriorModules, TechCategory.InteriorModule);
            customPrefab.Register();
        }

        private void UseOwnModel(GameObject chair)
        {
            var source = Object.Instantiate(Plugin.AssetBundle.LoadAsset<GameObject>($"{PrefabInfo.ClassID}.prefab"));
            Transform model = null, shape = null;
            foreach (Transform child in source.transform)
            {
                if (child.name == "Collider") shape = child;
                else if (model == null) model = child;
            }
            if (model == null)
            {
                Object.DestroyImmediate(source);
                Plugin.Logger.LogWarning($"{PrefabInfo.ClassID}: its prefab in the bundle has no model; it keeps the game's chair");
                return;
            }

            // The game's chair stays as an unseen skeleton: its transforms and animator are what sitting drives.
            foreach (var renderer in chair.GetComponentsInChildren<Renderer>(true)) Object.DestroyImmediate(renderer);
            foreach (var filter in chair.GetComponentsInChildren<MeshFilter>(true)) Object.DestroyImmediate(filter);
            foreach (var collider in chair.GetComponentsInChildren<Collider>(true))
                if (!collider.isTrigger)
                    Object.DestroyImmediate(collider);

            model.SetParent(chair.transform, false);
            if (shape != null)
                shape.SetParent(chair.transform, false);
            Object.DestroyImmediate(source);
            MaterialUtils.ApplySNShaders(model.gameObject);

            var constructable = chair.GetComponent<Constructable>();
            if (constructable != null)
                constructable.model = model.gameObject;   // what is shown while it is being built
            var sky = chair.GetComponent<SkyApplier>();
            if (sky != null)
                sky.renderers = model.GetComponentsInChildren<Renderer>(true);

            if (!string.IsNullOrEmpty(SizeOption))
            {
                var size = chair.AddComponent<SizeTest>();
                size.Option = SizeOption;
                var bench = chair.GetComponent<Bench>();
                if (bench != null && bench.playerTarget != null)
                {
                    size.Lift = bench.playerTarget;   // a bigger chair has a higher seat
                    size.LiftPerScale = SeatHeight;
                }
                if (shape != null) size.Capture(model, shape);
                else size.Capture(model);
                size.Apply();
            }
        }
    }
}
#endif
