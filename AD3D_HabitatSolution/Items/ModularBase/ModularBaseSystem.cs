#if SN
using Nautilus.Assets;
using Nautilus.Assets.Gadgets;
using Nautilus.Crafting;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using static CraftData;

namespace AD3D_HabitatSolution.ModularBase
{
    // The modular base (docs/modular-base.md): Habitat Modules on a 5 m grid that join into one habitat, and Window and
    // Bubble Door panels placed on a module's wall slots. Subnautica only. Plugin.cs registers it from one marked block.
    //
    // Files: ModularBaseSystem (registration, sizes, log), ModuleParts (the kit art or plain boxes of the same sizes),
    // ModulePrefab / PanelPrefab (the three buildables), ModuleController / PanelController (one per object),
    // HabitatSystem (joins, the player's current sub, the door crossings), HabitatShell (the walls the player touches),
    // HabitatPowerPool (one power level per habitat), BuilderSnap (the only Harmony patch: where the ghost goes),
    // ControlPlate (the module's status plate and deconstruction target), HabitatDiagnostics (the log reports).
    // Every log line starts with "[ModularBase]".
    public static class ModularBaseSystem
    {
        public const string ModuleClassId = "Habitat_Module";
        public const string WindowClassId = "Habitat_ModuleWindow";
        public const string DoorClassId = "Habitat_ModuleDoor";

        public static TechType ModuleType { get; private set; }
        public static TechType WindowType { get; private set; }
        public static TechType DoorType { get; private set; }

        public static void Register()
        {
            ModuleType = RegisterPiece(ModuleClassId, "Habitat Module",
                "A 5 x 5 m room of the modular habitat. Place it beside another module, from outside or from inside (aim at a solid wall), and the two open into one habitat with one air supply and one power level. Build a Bubble Door on a wall to get in.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 2) }, TechType.BaseRoom,
                (id, type) => ModulePrefab.Build(id, type));
            WindowType = RegisterPiece(WindowClassId, "Module Window",
                "A window for a solid wall of a Habitat Module. Aim at the wall from outside or inside; remove it with the builder to get the wall back.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 1), new Ingredient(TechType.Glass, 1) }, TechType.BaseWindow,
                (id, type) => PanelPrefab.Build(id, type, PanelKind.Window));
            DoorType = RegisterPiece(DoorClassId, "Bubble Door",
                "A walk-through entrance for a solid wall of a Habitat Module: an open doorway closed by a membrane that keeps the sea out. Swim in, walk out.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 1) }, TechType.BaseHatch,
                (id, type) => PanelPrefab.Build(id, type, PanelKind.Door));
            TestBoxStub.Register();
            BuilderSnap.Apply();
            Log($"registered {ModuleClassId} ({ModuleType}), {WindowClassId} ({WindowType}), {DoorClassId} ({DoorType}) in the Habitat Builder > Exterior modules; " +
                $"the stage 1 test box ({TestBoxStub.ClassId}) is a stub that removes itself from old saves");
        }

        // The icon: "<classId>.png" from the bundle when it is there, else a borrowed game icon. SpriteManager.Get before
        // the atlases have loaded returns the default sprite ("Race condition"), so the borrowed one is set later then.
        private static PrefabInfo WithIconFor(PrefabInfo info, string classId, TechType borrowed)
        {
            Texture2D texture = null;
            try
            {
                if (Plugin.AssetBundle != null)
                    texture = Plugin.AssetBundle.LoadAsset<Texture2D>(classId + ".png") ?? Plugin.AssetBundle.LoadAsset<Texture2D>(classId);
            }
            catch (Exception)
            {
            }
            if (texture != null)
            {
                Log($"{classId}: icon from the bundle");
                return info.WithIcon(Nautilus.Utility.ImageUtils.LoadSpriteFromTexture(texture));
            }
            if (SpriteManager.hasInitialized)
                return info.WithIcon(SpriteManager.Get(borrowed));
            IconWaiter.Add(info.TechType, borrowed, classId);
            return info;
        }

        private static TechType RegisterPiece(string classId, string name, string description, List<Ingredient> ingredients, TechType icon,
            Func<string, TechType, GameObject> build)
        {
            var info = WithIconFor(PrefabInfo.WithTechType(classId, name, description, unlockAtStart: true), classId, icon);
            var techType = info.TechType;
            var prefab = new CustomPrefab(info);
            prefab.SetGameObject(result => GetGameObject(result, () => build(classId, techType), classId));
            prefab.SetRecipe(new RecipeData { craftAmount = 1, Ingredients = ingredients });
            prefab.SetPdaGroupCategory(TechGroup.ExteriorModules, TechCategory.ExteriorModule);
            prefab.Register();
            return techType;
        }

        private static IEnumerator GetGameObject(IOut<GameObject> result, Func<GameObject> build, string classId)
        {
            yield return Runtime.GlassModifier.WaitUntilReady();   // window glass and kit art take the game's glass
            GameObject go = null;
            try
            {
                go = build();
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[ModularBase] building the prefab {classId} failed: {ex}");
            }
            result.Set(go);
        }

        public static void Log(string message) => Plugin.Logger.LogInfo("[ModularBase] " + message);

        public static void Warn(string message) => Plugin.Logger.LogWarning("[ModularBase] " + message);

        // A fault that may repeat every frame: logged in full the first time, then at most every 10 s with the count.
        private static readonly Dictionary<string, (float next, int count)> _limited = new Dictionary<string, (float, int)>();

        public static void WarnLimited(string key, string message)
        {
            float now = Time.realtimeSinceStartup;
            if (!_limited.TryGetValue(key, out var state))
            {
                _limited[key] = (now + 10f, 0);
                Warn(message);
                return;
            }
            state.count++;
            if (now >= state.next)
            {
                Warn($"{message} (repeated {state.count} time(s) in the last 10 s or more)");
                state = (now + 10f, 0);
            }
            _limited[key] = state;
        }

        public static bool IsOurs(TechType type) => type != TechType.None && (type == ModuleType || type == WindowType || type == DoorType);
    }

    // Sets the borrowed builder icons once the game's sprite atlases have loaded (SpriteManager.hasInitialized).
    public class IconWaiter : MonoBehaviour
    {
        private static readonly List<(TechType type, TechType borrowed, string classId)> _pending = new List<(TechType, TechType, string)>();
        private static IconWaiter _instance;

        public static void Add(TechType type, TechType borrowed, string classId)
        {
            _pending.Add((type, borrowed, classId));
            if (_instance == null)
            {
                var go = new GameObject("HabitatModularBaseIconWaiter");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<IconWaiter>();
            }
        }

        private void Update()
        {
            if (!SpriteManager.hasInitialized)
                return;
            foreach (var (type, borrowed, classId) in _pending)
            {
                try
                {
                    Nautilus.Handlers.SpriteHandler.RegisterSprite(type, SpriteManager.Get(borrowed));
                    ModularBaseSystem.Log($"{classId}: borrowed icon ({borrowed}) set now that the sprite atlases have loaded");
                }
                catch (Exception ex)
                {
                    ModularBaseSystem.Warn($"{classId}: setting the icon failed: {ex.Message}");
                }
            }
            _pending.Clear();
            Destroy(gameObject);
            _instance = null;
        }
    }

    public enum PanelKind { Window, Door }

    // What a module's wall slot holds. Derived every time from the grid and the panels, never saved.
    public enum SideState { Solid, Connection, Window, Door }

    // The kit's sizes (docs/modular-base.md, "The module kit: dimensions", REVISION 2), in Unity metres. Module space:
    // origin at the centre of the cell's footprint at the cell's bottom, +Y up (the table's z). A wall slot is described
    // in its SIDE frame: the slot's outward normal is +Z (the table's -y); side s is the module turned by s quarter turns
    // about +Y (0 = +Z, 1 = +X, 2 = -Z, 3 = -X).
    public static class Dims
    {
        public const float Cell = 5.0f;              // grid pitch
        public const float Half = 2.5f;              // cell face
        public const float Storey = 3.5f;
        public const float Post = 1.8f;              // corner posts 0.7 x 0.7, from 1.8 to 2.5; the wall slot is x -1.8 .. 1.8
        public const float FloorTop = 0.30f;
        public const float Ceiling = 3.20f;
        public const float BeamBottom = 3.05f;       // top beams 3.05 .. 3.50
        public const float RoofTop = 3.50f;
        public const float BandBottom = 2.73f;       // the orange band under the top beams, outside
        public const float BandV = 2.55f;            // the band's V dip in the middle of each side
        public const float BottomBeamTop = 0.35f;    // bottom beams 0 .. 0.35, outside
        public const float WallInner = 2.20f;        // inner wall faces; the corner columns stand from 1.8 to 2.2 inside
        public const float WallOuter = 2.40f;        // the wall's outer skin
        public const float BeamOuter = 2.46f;        // beams' outer faces
        public const float ShellOuter = 2.46f;       // the colliders stop here, 4 cm inside the cell face (room for the plates)
        public const float FeetBottom = -0.15f;
        public const float GroundLift = 0.15f;       // a module on the ground stands with its origin this far up

        public const float WindowHalfWidth = 1.3f, WindowBottom = 1.05f, WindowTop = 2.40f;
        public const float DoorHalfWidth = 0.7f, DoorBottom = 0.30f, DoorTop = 2.40f, Membrane = 2.40f;
        public const float MembraneBulge = 0.12f;    // outward from the membrane plane
        public const float DoorCollarOuter = 2.60f, DoorThresholdOuter = 2.95f;   // the most the door may reach outside
        public const float ConnectionHalfWidth = 1.5f, ConnectionTop = 2.70f;

        // the player counts as inside a module while his position is in this box (per side: up to the membrane plane,
        // or to the cell face where the side is a connection), with a margin for the module he is already in
        public const float InsideLow = 0.0f, InsideHigh = 3.5f;
        public const float Hysteresis = 0.10f;

        public static readonly Vector3[] SideDir = { Vector3.forward, Vector3.right, Vector3.back, Vector3.left };

        public static Quaternion SideRotation(int side) => Quaternion.Euler(0f, 90f * side, 0f);

        public static int SideOf(Vector3 localDirection)
        {
            if (Mathf.Abs(localDirection.z) >= Mathf.Abs(localDirection.x))
                return localDirection.z >= 0f ? 0 : 2;
            return localDirection.x >= 0f ? 1 : 3;
        }

        public static int Opposite(int side) => (side + 2) % 4;

        // colours of the plain parts drawn until the kit art is in the bundle
        public static readonly Color Navy = new Color(0.07f, 0.11f, 0.22f);
        public static readonly Color OffWhite = new Color(0.90f, 0.90f, 0.86f);
        public static readonly Color Orange = new Color(0.95f, 0.55f, 0.10f);
        public static readonly Color Walkway = new Color(0.72f, 0.75f, 0.78f);
        public static readonly Color Teal = new Color(0.20f, 0.78f, 0.80f, 0.30f);
        public static readonly Color PlateColor = new Color(0.20f, 0.80f, 0.85f);
        public static readonly Color LightColor = new Color(1f, 0.94f, 0.85f);
    }
}
#endif
