#if SN
using Nautilus.Assets;
using Nautilus.Assets.Gadgets;
using Nautilus.Crafting;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using static CraftData;

namespace AD3D_HabitatSolution.Experiments
{
    // DEVELOPMENT ONLY: the feasibility experiments E1-E3 of docs/modular-base.md ("Experiments before any art").
    // One placeholder buildable, made entirely in code (no asset bundle): a 5 x 3.5 x 5 m box that is a SubRoot but not a
    // base, entered through a hatch, with its own power relay. Every file of the experiment is in this folder and namespace;
    // Plugin.cs registers it from one marked block behind the constant ModularBaseExperiments, so a release switches it
    // off with one edit. No Harmony patch is used. Every line it writes to the log starts with "[ModularBase]".
    // (The folder is under Items\ because the project file compiles only Plugin.cs, Data, Items, Runtime and Patches.)
    public static class ModularBaseExperiment
    {
        public const string ClassId = "Habitat_TestBox";
        public const string DisplayName = "Modular Base Test Box (experiment)";
        public const string Description = "DEVELOPMENT ONLY. A sealed 5 x 3.5 x 5 m box with a hatch, its own air and its own power relay, " +
            "to test whether a habitat of our own can work. Generators outside link to it; build furniture inside.";

        public static TechType BoxTechType { get; private set; }

        public static void Register()
        {
            var info = PrefabInfo.WithTechType(ClassId, DisplayName, Description, unlockAtStart: true);
            BoxTechType = info.TechType;

            var prefab = new CustomPrefab(info);
            prefab.SetGameObject(GetGameObject);
            prefab.SetRecipe(new RecipeData
            {
                craftAmount = 1,
                Ingredients = new List<Ingredient> { new Ingredient(TechType.Titanium, 1) },
            });
            // a structure built outside: the Habitat Builder's exterior tab (no craft tree, see CLAUDE.md "Buildables")
            prefab.SetPdaGroupCategory(TechGroup.ExteriorModules, TechCategory.ExteriorModule);
            prefab.Register();
            Log($"registered {ClassId} as {BoxTechType} (Habitat Builder > Exterior modules, Titanium x1, unlocked at start). " +
                "Diagnostics are always on; search the log for \"[ModularBase]\".");
        }

        private static IEnumerator GetGameObject(IOut<GameObject> result)
        {
            // the window pane takes the game's glass when Nautilus has it (loaded at the main menu)
            yield return Runtime.GlassModifier.WaitUntilReady();
            GameObject box = null;
            try
            {
                box = TestBoxFactory.Build(ClassId, BoxTechType);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[ModularBase] building the test box prefab failed: {ex}");
            }
            result.Set(box);
        }

        public static void Log(string message) => Plugin.Logger.LogInfo("[ModularBase] " + message);

        public static void Warn(string message) => Plugin.Logger.LogWarning("[ModularBase] " + message);
    }

    // Every size and value of the experiment (metres, in the box's own space: origin at the centre of the floor's
    // underside, +Z towards the hatch wall, +X towards the window wall).
    public static class TestBoxSettings
    {
        public const float InnerHalf = 2.5f;          // 5 m inside, one game cell
        public const float Wall = 0.2f;               // floor, ceiling and walls
        public const float OuterHalf = InnerHalf + Wall;
        public const float FloorTop = Wall;           // 0.2: where the player and the furniture stand
        public const float CeilingBottom = FloorTop + 3.5f;   // 3.5 m inside
        public const float Top = CeilingBottom + Wall;        // 3.9

        // hatch, in the +Z wall
        public const float HatchWidth = 1.2f;
        public const float HatchHeight = 2.0f;
        public const float HatchBottom = FloorTop + 0.1f;
        public const float HatchThickness = 0.3f;     // 5 cm proud of the wall on each side, so it is hit first from both
        public static readonly Vector3 InsideSpawn = new Vector3(0f, FloorTop + 1.7f, InnerHalf - 1.1f);   // the player's root is near eye height
        public static readonly Vector3 OutsideExit = new Vector3(0f, FloorTop + 1.1f, OuterHalf + 1.3f);
        public const float ExitSearchRadius = 2f;     // as UseableDiveHatch.exitSearchDistance

        // window opening in the +X wall
        public const float WindowHalfWidth = 1.0f;    // along Z
        public const float WindowBottom = 1.2f;
        public const float WindowTop = 2.4f;

        // lights (switched with the box's power)
        public static readonly Vector3[] LightPositions = { new Vector3(-1.25f, CeilingBottom - 0.35f, 0f), new Vector3(1.25f, CeilingBottom - 0.35f, 0f) };
        public const float LightRange = 4.5f;
        public const float LightIntensity = 1.1f;
        public static readonly Color LightColor = new Color(1f, 0.95f, 0.88f);

        // colours
        public static readonly Color InsideColor = new Color(0.90f, 0.90f, 0.86f);    // off-white
        public static readonly Color OutsideColor = new Color(0.07f, 0.11f, 0.22f);   // dark navy
        public static readonly Color HatchColor = new Color(0.95f, 0.62f, 0.08f);     // signal orange
        public static readonly Color PaneColor = new Color(0.65f, 0.85f, 1f, 0.22f);  // only if the game's glass is missing

        // placing the box with the Habitat Builder
        public const float PlaceMinDistance = 2f;
        public const float PlaceMaxDistance = 15f;
        public const float PlaceDefaultDistance = 6f;
        public const float BoundsLift = 0.4f;         // terrain may rise this far into the footprint before it blocks placement

        public const float Health = 1000f;            // the LiveMixin SubRoot needs; kept invincible
        public const float StrayExitMargin = 1.5f;    // flagged inside but this far outside the walls: the sub is cleared
        public const float LoadReportDelay = 10f;
        public const float EnterReportDelay = 1.5f;
    }
}
#endif
