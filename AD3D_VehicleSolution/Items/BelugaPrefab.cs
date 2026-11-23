#if SN
using AD3D_VehicleSolution.Data;
using AD3D_VehicleSolution.Runtime;
using Nautilus.Assets;
using Nautilus.Assets.Gadgets;
using Nautilus.Assets.PrefabTemplates;
using Nautilus.Crafting;
using Nautilus.Handlers;
using Nautilus.Utility;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using static CraftData;

namespace AD3D_VehicleSolution.Items
{
    // The Dugong is the game's Seamoth, cloned: its SeaMoth component, rigidbody, energy, upgrade console, damage,
    // crush depth, HUD, sounds, docking and save/load all stay the game's. BelugaConversion swaps what is seen and
    // touched (model, colliders, seat, lights, hand targets) and BelugaController animates the model.
    public class BelugaPrefab
    {
        // set once the TechType exists; the patches and the controller compare against it
        public static TechType TechType { get; private set; } = TechType.None;

        public PrefabInfo PrefabInfo { get; }

        // false: no icon in the bundle; Plugin then runs RegisterSeamothIcon once the game's sprites are loaded
        public bool HasOwnIcon { get; }

        public BelugaPrefab()
        {
            var icon = Plugin.AssetBundle.LoadAsset<Texture2D>($"{BelugaSettings.AssetName}.png");
            HasOwnIcon = icon != null;
            PrefabInfo = PrefabInfo
                .WithTechType(BelugaSettings.ClassId, BelugaSettings.DisplayName, BelugaSettings.Description, unlockAtStart: true);
            if (HasOwnIcon)
                PrefabInfo = PrefabInfo.WithIcon(ImageUtils.LoadSpriteFromTexture(icon));
            else
                Plugin.Logger.LogInfo($"{BelugaSettings.AssetName}.png is not in the bundle: the Dugong gets the Seamoth's icon once the game's sprites are loaded");
            TechType = PrefabInfo.TechType;
        }

        // SpriteManager.Get before SpriteManager.hasInitialized logs a race-condition error and returns the default
        // sprite, so the Seamoth's icon is fetched only after the game has loaded its atlases.
        public static IEnumerator RegisterSeamothIcon()
        {
            yield return new WaitUntil(() => SpriteManager.hasInitialized);
            var sprite = SpriteManager.Get(TechType.Seamoth);
            if (sprite == null)
            {
                Plugin.Logger.LogWarning("Dugong: the Seamoth's icon was not found: the Dugong shows the default icon");
                yield break;
            }
            SpriteHandler.RegisterSprite(TechType, sprite);
            Plugin.Logger.LogInfo($"Dugong: registered the Seamoth's icon for {TechType}");
        }

        public static bool InBundle() =>
            Plugin.AssetBundle != null && Plugin.AssetBundle.LoadAsset<GameObject>($"{BelugaSettings.AssetName}.prefab") != null;

        public static RecipeData Recipe => new RecipeData
        {
            craftAmount = 1,
            Ingredients = new List<Ingredient>
            {
                new Ingredient(TechType.TitaniumIngot, 1),
                new Ingredient(TechType.EnameledGlass, 1),
                new Ingredient(TechType.PowerCell, 1),
                new Ingredient(TechType.Lubricant, 1),
                new Ingredient(TechType.Lead, 2),
                new Ingredient(TechType.AdvancedWiringKit, 1),
            }
        };

        public void Register()
        {
            var customPrefab = new CustomPrefab(PrefabInfo);

            // CloneTemplate: CraftData.GetPrefabForTechTypeAsync(Seamoth) + Utils.InstantiateDeactivated, then our
            // changes on the inactive copy. Nautilus then names it, sets PrefabIdentifier.ClassId and TechTag.type
            // (PrefabHandler.InitPrefabAsync) and caches it inactive.
            var template = new CloneTemplate(PrefabInfo, TechType.Seamoth)
            {
                ModifyPrefabAsync = ConvertAsync,
            };
            customPrefab.SetGameObject(template);

            // the Mobile Vehicle Bay's "Vehicles" tab (CraftTree.Type.Constructor)
            customPrefab.SetRecipe(Recipe)
                .WithFabricatorType(CraftTree.Type.Constructor)
                .WithStepsToFabricatorTab(BelugaSettings.ConstructorTab);
            customPrefab.SetPdaGroupCategory(TechGroup.Constructor, TechCategory.Constructor);
            customPrefab.Register();

            Plugin.Logger.LogInfo($"{BelugaSettings.DisplayName} registered as {TechType} (clone of the Seamoth), built at the Mobile Vehicle Bay");
        }

        private static IEnumerator ConvertAsync(GameObject seamoth)
        {
            // the canopy takes the game's glass, which Nautilus loads at the main menu
            yield return GlassModifier.WaitUntilReady();
            if (!GlassModifier.Ready)
                Plugin.Logger.LogWarning("Dugong: the game's glass was not ready after 10 s; the canopy keeps its plain transparent material");

            var art = Plugin.AssetBundle.LoadAsset<GameObject>($"{BelugaSettings.AssetName}.prefab");
            try
            {
                BelugaConversion.Convert(seamoth, art);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Dugong: converting the Seamoth clone failed part way; the vehicle will look and behave wrongly.\n{e}");
            }
        }
    }
}
#endif
