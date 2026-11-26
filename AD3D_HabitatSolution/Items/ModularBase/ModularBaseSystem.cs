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
    // The modular base (docs/modular-base.md): Habitat Modules on a 5 m grid that join into one open habitat, side by
    // side and stacked, Window and Bubble Door panels on a module's outer sides, and the fittings inside (Module Arch,
    // Inner Wall, Inner Door, Ladder Hatch, Open Floor). Subnautica only. Plugin.cs registers it from one marked block.
    //
    // Files: ModularBaseSystem (registration, sizes, log), BuilderTab (the pieces' own Habitat Builder tab), ModuleParts
    // (the kit art or plain boxes of the same sizes), ModulePrefab / PanelPrefab / FittingPrefab (the buildables), ModuleController / PanelController /
    // FittingController (one per object), HabitatSystem (joins, sides, corners, slabs, dividers, the player's current
    // sub, the door crossings), HabitatShell (the colliders the player touches),
    // HabitatPowerPool (one power level per habitat), BuilderSnap (the only Harmony patch: where the ghost goes),
    // ControlPlate (the module's status plate and deconstruction target), HabitatDiagnostics (the log reports);
    // stage 6, PlatformPrefab / PlatformController (PlatformSystem, PlatformShell) / BuilderSnapPlatform (the Base
    // Platform: a deck on legs, one grid cell a piece, that modules, a Dock Bay and Railings stand on).
    // Every log line starts with "[ModularBase]".
    public static class ModularBaseSystem
    {
        public const string ModuleClassId = "Habitat_Module";
        public const string WindowClassId = "Habitat_ModuleWindow";
        public const string DoorClassId = "Habitat_ModuleDoor";
        public const string ArchClassId = "Habitat_ModuleArch";
        public const string InnerWallClassId = "Habitat_ModuleInnerWall";
        public const string InnerDoorClassId = "Habitat_ModuleInnerDoor";
        public const string LadderClassId = "Habitat_ModuleLadder";
        public const string OpenFloorClassId = "Habitat_ModuleOpenFloor";
        public const string RailingClassId = "Habitat_ModuleRailing";
        public const string StairsClassId = "Habitat_ModuleStairs";
        public const string DockBayClassId = "Habitat_ModuleDockBay";
        public const string DockMembraneClassId = "Habitat_ModuleDockMembrane";
        public const string PlatformClassId = "Habitat_Platform";
        public const string ExteriorStairsClassId = "Habitat_ExteriorStairs";
        public const string RoofHatchClassId = "Habitat_ModuleRoofHatch";

        public static TechType ModuleType { get; private set; }
        public static TechType WindowType { get; private set; }
        public static TechType DoorType { get; private set; }
        public static TechType ArchType { get; private set; }
        public static TechType InnerWallType { get; private set; }
        public static TechType InnerDoorType { get; private set; }
        public static TechType LadderType { get; private set; }
        public static TechType OpenFloorType { get; private set; }
        public static TechType RailingType { get; private set; }
        public static TechType StairsType { get; private set; }
        public static TechType DockBayType { get; private set; }
        public static TechType DockMembraneType { get; private set; }
        public static TechType PlatformType { get; private set; }
        public static TechType ExteriorStairsType { get; private set; }
        public static TechType RoofHatchType { get; private set; }

        // Registered in this order (unchanged); listed in the builder tab as
        // module, wall pieces (window, door), inner pieces (arch, inner wall, inner door), floor and stairs pieces (ladder
        // hatch, open floor, railing, stairs), platform, dock (bay, membrane): only the platform moves, ahead of the bay.
        public static void Register()
        {
            Application.quitting += () => _appQuitting = true;
            BuilderTab.Setup();
            ModuleType = RegisterPiece(ModuleClassId, "Habitat Module",
                "A 5 x 5 m room of the modular habitat. Place it beside another module (aim at a solid wall, from outside or inside) and the two become one open room, with one air supply and one power level; aim at a roof or a ceiling to stack it on top. Build a Bubble Door on a wall to get in.",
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
            ArchType = RegisterPiece(ArchClassId, "Module Arch",
                "An arched opening between two joined Habitat Modules, where the side is open. Aim at the floor or the ceiling at the joint; remove it with the builder to open the side again.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 1) }, TechType.BaseConnector,
                (id, type) => FittingPrefab.Build(id, type, FittingKind.Arch));
            InnerWallType = RegisterPiece(InnerWallClassId, "Inner Wall",
                "A 2.5 m inner wall for a habitat, on the line between two modules or through the middle of one. Aim at the floor where it goes.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 1) }, TechType.BasePartition,
                (id, type) => FittingPrefab.Build(id, type, FittingKind.InnerWall));
            InnerDoorType = RegisterPiece(InnerDoorClassId, "Inner Door",
                "A 2.5 m inner wall with a sliding door that opens by itself as you come near.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 1), new Ingredient(TechType.CopperWire, 1) }, TechType.BasePartitionDoor,
                (id, type) => FittingPrefab.Build(id, type, FittingKind.InnerDoor));
            LadderType = RegisterPiece(LadderClassId, "Ladder Hatch",
                "A 1 x 1 m opening with a ladder between a module and the one stacked on it. Aim at the floor of the upper module or the ceiling of the lower one: it takes the quarter you aim at.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 1) }, TechType.BaseLadder,
                (id, type) => FittingPrefab.Build(id, type, FittingKind.Ladder));
            OpenFloorType = RegisterPiece(OpenFloorClassId, "Open Floor",
                "Takes out a quarter (2.5 x 2.5 m) of the floor between a module and the one stacked on it: a gallery over the room below. Aim at the quarter; build it in up to four quarters for one tall room. Remove it with the builder to put that quarter back. For stacked Habitat Modules only.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 1) }, TechType.BaseFoundation,
                (id, type) => FittingPrefab.Build(id, type, FittingKind.OpenFloor));
            RailingType = RegisterPiece(RailingClassId, "Railing",
                "A 2.5 m railing, 1.1 m high, on the same lines as an inner wall: along the edge of an Open Floor, or anywhere on a floor. Aim at the floor where it goes. For Habitat Modules only.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 1) }, TechType.BasePartition,
                (id, type) => FittingPrefab.Build(id, type, FittingKind.Railing));
            StairsType = RegisterPiece(StairsClassId, "Stairs",
                "Stairs from a module up to the one stacked on it, in half of the room (2.5 x 5 m), with a guard upstairs. Aim at the ceiling of the lower module (or the upper floor) over the half where they go; the rotate keys turn which end they start from. For stacked Habitat Modules only.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 2) }, TechType.BaseLadder,
                (id, type) => FittingPrefab.Build(id, type, FittingKind.Stairs));
            // stage 5, the vehicle dock: the icons Habitat_ModuleDockBay.png and Habitat_ModuleDockMembrane.png from the
            // bundle (the dock's v1 kit), else the moonpool's and the upgrade console's (WithIconFor)
            DockBayType = RegisterPiece(DockBayClassId, "Dock Bay",
                "A roofed berth for two vehicles beside a habitat: build it on the sea floor against the outer walls of the ground floor (the rotate keys choose among the places that fit). Drive a Seamoth or a Prawn Suit in slowly under the roof and the clamp takes it, charges it from the habitat's power and lets you into the habitat through a Dock Membrane.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 4), new Ingredient(TechType.CopperWire, 1) }, TechType.BaseMoonpool,
                (id, type) => DockBayPrefab.Build(id, type));
            DockMembraneType = RegisterPiece(DockMembraneClassId, "Dock Membrane",
                "A wide entrance closed by a membrane, for a solid wall of a ground-floor Habitat Module that faces a Dock Bay: where you meet your docked vehicle. Click the membrane from inside to board it.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 2) }, TechType.BaseUpgradeConsole,
                (id, type) => PanelPrefab.Build(id, type, PanelKind.DockMembrane));
            // stage 6, the Base Platform: the icon Habitat_Platform.png from the bundle, else the foundation's (WithIconFor)
            PlatformType = RegisterPiece(PlatformClassId, "Base Platform",
                "A 5 x 5 m deck on legs for the modular habitat, level whatever the sea floor does. Aim at the ground: the rotate keys raise or lower the deck; aim beside a platform and the next piece joins it at the same height. Build Habitat Modules, a Dock Bay and Railings on it.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 2) }, TechType.BaseFoundation,
                (id, type) => PlatformPrefab.Build(id, type), listBefore: DockBayType);
            // stage 7 (stage7-report.md): the Exterior Stairs, listed after the Base Platform; the Roof Hatch, after the
            // Ladder Hatch. Stand-in icons from the game (WithIconFor) until the bundle has theirs.
            ExteriorStairsType = RegisterPiece(ExteriorStairsClassId, "Exterior Stairs",
                "A straight flight of steps, 1.4 m wide, from the free edge of a Base Platform's deck down to what is below it: the sea floor, a foundation, another deck or a room's roof. Aim at the edge of the deck: it takes the half of that side you aim at. Up to 7 m, with a landing half-way on a long flight.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 2) }, TechType.BaseLadder,
                (id, type) => ExteriorStairsPrefab.Build(id, type), listBefore: DockBayType);
            RoofHatchType = RegisterPiece(RoofHatchClassId, "Roof Hatch",
                "A 1 x 1 m hatch with a ladder between a Habitat Module and its own roof, for a module with nothing stacked on it. Aim at the roof from outside or at the ceiling from inside: it takes the quarter you aim at. Climb the ladder or use the hatch to go in or out, on land and under water.",
                new List<Ingredient> { new Ingredient(TechType.Titanium, 1), new Ingredient(TechType.Glass, 1) }, TechType.BaseHatch,
                (id, type) => FittingPrefab.Build(id, type, FittingKind.RoofHatch), listBefore: OpenFloorType);
            TestBoxStub.Register();
            BuilderSnap.Apply();
            Log($"registered {ModuleClassId} ({ModuleType}), {WindowClassId} ({WindowType}), {DoorClassId} ({DoorType}), {ArchClassId} ({ArchType}), " +
                $"{InnerWallClassId} ({InnerWallType}), {InnerDoorClassId} ({InnerDoorType}), {LadderClassId} ({LadderType}), {OpenFloorClassId} ({OpenFloorType}), " +
                $"{RailingClassId} ({RailingType}), {StairsClassId} ({StairsType}), {DockBayClassId} ({DockBayType}), {DockMembraneClassId} ({DockMembraneType}), {PlatformClassId} ({PlatformType}), " +
                $"{ExteriorStairsClassId} ({ExteriorStairsType}), {RoofHatchClassId} ({RoofHatchType}) " +
                $"in the Habitat Builder > {(BuilderTab.Active ? "its own tab" : "Exterior modules")}; the stage 1 test box ({TestBoxStub.ClassId}) is a stub that removes itself from old saves");
        }

        public static bool IsFitting(TechType type, out FittingKind kind)
        {
            kind = FittingKind.Arch;
            if (type == TechType.None)
                return false;
            if (type == ArchType) kind = FittingKind.Arch;
            else if (type == InnerWallType) kind = FittingKind.InnerWall;
            else if (type == InnerDoorType) kind = FittingKind.InnerDoor;
            else if (type == LadderType) kind = FittingKind.Ladder;
            else if (type == OpenFloorType) kind = FittingKind.OpenFloor;
            else if (type == RailingType) kind = FittingKind.Railing;
            else if (type == StairsType) kind = FittingKind.Stairs;
            else if (type == RoofHatchType) kind = FittingKind.RoofHatch;
            else return false;
            return true;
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

        // listBefore: in the builder tab, list this piece ahead of that one (the registration order itself is unchanged)
        private static TechType RegisterPiece(string classId, string name, string description, List<Ingredient> ingredients, TechType icon,
            Func<string, TechType, GameObject> build, TechType listBefore = TechType.None)
        {
            var info = WithIconFor(PrefabInfo.WithTechType(classId, name, description, unlockAtStart: true), classId, icon);
            var techType = info.TechType;
            var prefab = new CustomPrefab(info);
            prefab.SetGameObject(result => GetGameObject(result, () => build(classId, techType), classId));
            prefab.SetRecipe(new RecipeData { craftAmount = 1, Ingredients = ingredients });
            BuilderTab.Assign(prefab, listBefore);   // its own Habitat Builder tab (else Exterior modules)
            prefab.Register();
            return techType;
        }

        private static IEnumerator GetGameObject(IOut<GameObject> result, Func<GameObject> build, string classId)
        {
            yield return Runtime.GlassModifier.WaitUntilReady();   // window glass and kit art take the game's glass
            // The safety net: a prefab whose instances hold saved things or the player is always returned. When the
            // build throws, the half-built root is destroyed and the same prefab is built once more from plain boxes
            // only (ModuleParts.PlainBuild); the plain build is never retried, so nothing can loop. (The kit's own
            // loading never throws into a build: ModuleParts.LoadKit falls back to no kit.)
            GameObject go = null;
            try
            {
                go = Attempt(build);
            }
            catch (Exception ex)
            {
                // always once more in plain (review of 5c2de5e: not only when the kit is in use; without one it simply
                // fails the same way and is logged); never from inside the plain build itself
                if (ModuleParts.PlainOnly)
                    Plugin.Logger.LogError($"[ModularBase] building the prefab {classId} failed: {ex}");
                else
                {
                    Plugin.Logger.LogError($"[ModularBase] ERROR: building the prefab {classId} failed, built again from plain boxes only: {ex}");
                    try
                    {
                        go = ModuleParts.PlainBuild(() => Attempt(build));
                    }
                    catch (Exception again)
                    {
                        Plugin.Logger.LogError($"[ModularBase] building the prefab {classId} failed: {again}");
                    }
                }
            }
            result.Set(go);
        }

        // The root of the prefab being built (NewPrefabRoot), so that a build that throws leaves nothing behind.
        private static GameObject _buildingRoot;

        // Every modular-base builder makes its root here: inactive, named after the class id.
        public static GameObject NewPrefabRoot(string classId)
        {
            var root = new GameObject(classId);
            root.SetActive(false);
            _buildingRoot = root;
            return root;
        }

        private static GameObject Attempt(Func<GameObject> build)
        {
            _buildingRoot = null;
            try
            {
                return build();
            }
            catch
            {
                if (_buildingRoot != null)
                    UnityEngine.Object.DestroyImmediate(_buildingRoot);   // with its children: never returned, never left in the scene
                throw;
            }
            finally
            {
                _buildingRoot = null;
            }
        }

        // The game scene is being torn down (quit to the main menu or to the desktop): every object is going, the player
        // too, in no set order. An OnDestroy then only forgets its piece and changes nothing in the world; the game's own
        // Pickupable.OnDestroy checks SceneCleaner.isLoading the same way. During play this is false, so a real fault
        // in an OnDestroy is still logged. Quit to the desktop goes through Application.Quit without the SceneCleaner,
        // and IngameMenu.main may be gone before our pieces: Application.quitting (raised before any object is
        // destroyed) covers it.
        public static bool TearingDown => _appQuitting || SceneCleaner.isLoading || IngameMenu.IsQuitting();

        private static bool _appQuitting;

        // Keeps a helper object of ours through the game's SceneCleaner (it destroys every root object without a
        // SceneCleanerPreserve when the game goes back to the main menu; Nautilus marks its own the same way).
        public static void Preserve(GameObject go)
        {
            if (go != null && go.GetComponent<SceneCleanerPreserve>() == null)
                go.AddComponent<SceneCleanerPreserve>();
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

        public static bool IsOurs(TechType type) => type != TechType.None && (type == ModuleType || type == WindowType || type == DoorType
            || type == DockBayType || type == DockMembraneType || type == PlatformType || type == ExteriorStairsType || IsFitting(type, out _));

        // Review fix F1: is a piece's transform its real pose yet? A piece read back from a save is made by Nautilus
        // (InstantiatePrefabAsync) active, unparented, at the world origin, and its Start can run before the saver gives
        // it its parent and pose. Real once Constructable has told it its state (stateSeen: Builder.TryPlace and
        // Constructable.OnProtoDeserialize both call SetState, hence OnConstructedChanged, after the pose is set), or,
        // for a piece saved under its module (panels, fittings: parentCounts), once it hangs under a parent.
        // Dock fix pass R3: a piece that never gets SetState (spawned by the console) would stay inert for ever; any
        // piece with a parent outside loading counts too (a module or a bay then hangs under the streamer's root).
        public static bool PoseIsReal(Component piece, bool stateSeen, bool parentCounts) =>
            stateSeen || (piece != null && piece.transform.parent != null && (parentCounts || !WaitScreen.IsWaiting));
    }

    // Sets the borrowed builder icons once the game's sprite atlases have loaded (SpriteManager.hasInitialized), then,
    // with the builder tab, stays until the game has made its builder menu (BuilderTab.CheckMenu).
    public class IconWaiter : MonoBehaviour
    {
        private static readonly List<(TechType type, TechType borrowed, string classId)> _pending = new List<(TechType, TechType, string)>();
        private static readonly List<(string what, Action action)> _later = new List<(string, Action)>();
        private static IconWaiter _instance;

        public static void Add(TechType type, TechType borrowed, string classId)
        {
            _pending.Add((type, borrowed, classId));
            Ensure();
        }

        // Runs an icon step that needs the game's sprites (the builder tab's stand-in), after the borrowed icons.
        public static void Later(string what, Action action)
        {
            _later.Add((what, action));
            Ensure();
        }

        // Also waits for the game's builder menu, for BuilderTab.CheckMenu (the tab's lists filled).
        private static bool _watchMenu;

        public static void WatchMenu()
        {
            _watchMenu = true;
            Ensure();
        }

        private static void Ensure()
        {
            if (_instance == null)
            {
                // made at plugin load, before the game's first scene: kept the way BepInEx keeps its own manager
                // (HideManagerGameObject) and Nautilus its caches, so no scene load or SceneCleaner takes it (his 12:20
                // log: the builder-menu check it carries never logged)
                var go = new GameObject("HabitatModularBaseIconWaiter");
                go.hideFlags = HideFlags.HideAndDontSave;
                DontDestroyOnLoad(go);
                ModularBaseSystem.Preserve(go);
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
            foreach (var (what, action) in _later)
            {
                try
                {
                    action();
                    ModularBaseSystem.Log($"{what} set now that the sprite atlases have loaded");
                }
                catch (Exception ex)
                {
                    ModularBaseSystem.Warn($"setting {what} failed: {ex.Message}");
                }
            }
            _later.Clear();
            if (_watchMenu && !BuilderTab.CheckMenu())
                return;   // kept until the game has made its builder menu: one reflection read a frame
            Destroy(gameObject);
            _instance = null;
        }
    }

    // DockMembrane (stage 5): the wide doorway onto a Dock Bay; a door in every rule (IsDoorway), with no steps
    public enum PanelKind { Window, Door, DockMembrane }

    // The pieces placed inside a habitat (FittingController): saved as children of the module they belong to.
    public enum FittingKind { Arch, InnerWall, InnerDoor, Ladder, OpenFloor, Railing, Stairs, RoofHatch }

    // What a module's side holds. Derived every time from the grid, the panels and the arches, never saved.
    // Open: shared with a finished neighbour, no wall (revision 3); Arch: shared, with a Module Arch on it.
    public enum SideState { Solid, Open, Arch, Window, Door }

    // The slab under a module (its floor) or over it (its roof): derived from the upper module's Ladder Hatch, Open
    // Floors and Stairs. Partial (stage 4): one to three quarters open (ModuleController.FloorOpenQ / RoofOpenQ), each
    // only inside the field (the 0.3 m lips at the shared faces and the post corners stay); Open: all four quarters, the
    // slab gone to the cell face as before stage 4.
    public enum SlabState { Solid, Hatch, Open, Partial }

    // The kit's sizes (docs/modular-base.md, "The module kit: dimensions" and "Revision 3"), in Unity metres. Module
    // space: origin at the centre of the cell's footprint at the cell's bottom, +Y up (the table's z). A wall slot is
    // described in its SIDE frame: the slot's outward normal is +Z (the table's -y); side s is the module turned by s
    // quarter turns about +Y (0 = +Z, 1 = +X, 2 = -Z, 3 = -X). Corner k is the corner between side k and side k + 1
    // (corner 0 at +X +Z: the table's -X -Y corner). Quadrant q is the module turned by q quarter turns; quadrant 0 is
    // centred at (-1.25, -1.25) (the table's +X +Y quadrant, centred (1.25, 1.25)).
    public static class Dims
    {
        public const float Cell = 5.0f;              // grid pitch
        public const float Half = 2.5f;              // cell face
        public const float Storey = 3.5f;
        public const float Post = 1.8f;              // corner posts 0.7 x 0.7, from 1.8 to 2.5; the wall slot is x -1.8 .. 1.8
        public const float FloorTop = 0.30f;
        public const float Ceiling = 3.20f;
        public const float BeamBottom = 3.06f;       // top beams 3.06 .. 3.50 (the side frame's room face is finished from here)
        public const float RoofTop = 3.50f;
        public const float BandBottom = 2.73f;       // the orange band under the top beams, outside
        public const float BandV = 2.55f;            // the band's V dip in the middle of each side
        public const float BottomBeamTop = 0.35f;    // bottom beams 0 .. 0.35, outside
        public const float WallInner = 2.20f;        // inner wall faces; the corner columns stand from 1.8 to 2.2 inside
        public const float WallOuter = 2.40f;        // the wall's outer skin
        public const float BeamOuter = 2.48f;        // beams' outer faces (the band's is 2.50)
        public const float ShellOuter = 2.46f;       // wall colliders stop here (room for the plates); floors and roofs reach the
                                                     // cell face on an Open or Arch side

        // revision 3: dividers on the 2.5 m line grid, in the segment's own frame (from its node along the segment)
        public const float InnerHalfThick = 0.08f, InnerStart = 0.08f, InnerEnd = 2.20f, TailEnd = 2.42f, InnerPostRadius = 0.11f;
        public const float InnerDoorFrom = 0.70f, InnerDoorTo = 1.60f, InnerDoorTop = FloorTop + 2.05f, LeafSlide = 0.45f;
        public const float InnerDoorMiddle = (InnerDoorFrom + InnerDoorTo) / 2f;
        // The direction a saved divider runs in from its node, in the piece's own space: fixed by the contract (Blender
        // +X = Unity -X), never measured, so a kit exported along another axis cannot re-read saved dividers turned.
        // The art under the piece is turned onto it (ModuleParts.SegmentAxis is only the art's own axis).
        public static readonly Vector3 SegmentDir = Vector3.left;
        // stacking and the slab
        public const float HatchHalf = 0.5f, HatchOffset = 1.25f, ShaftBottom = -0.30f;
        public static readonly Vector3 HatchCentre0 = new Vector3(-HatchOffset, 0f, -HatchOffset);   // quadrant 0, module space
        public static Vector3 HatchCentre(int quadrant) => SideRotation(quadrant) * HatchCentre0;

        // stage 4: the quarters (quadrant q, centred at HatchCentre(q) on the 2.5 m grid). Quadrant q touches the
        // module's sides q + 2 and q + 3 and its corner q + 2; across the half line at x = 0 of its own frame lies
        // quadrant q + 3, across z = 0 quadrant q + 1. Half h (the two quarters along side h) is quadrants h + 1, h + 2.
        public static int QuadrantOf(Vector3 local)
        {
            int best = 0;
            float bestDistance = float.MaxValue;
            for (int q = 0; q < 4; q++)
            {
                var c = HatchCentre(q);
                float d = new Vector2(local.x - c.x, local.z - c.z).sqrMagnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = q;
                }
            }
            return best;
        }

        public static int QuadrantCorner(int q) => (q + 2) % 4;
        public static int[] HalfQuadrants(int h) => new[] { (h + 1) % 4, (h + 2) % 4 };
        // the Stairs' origin: the middle of the half's field (from the half line to the wall's inner face), upper module
        public const float HalfCentre = WallInner / 2f;
        public const float RailingHeight = 1.10f, RailingHalfThick = 0.04f;
        // the railings' and the stairs' guard's colliders reach higher than their art: the player's jump (base height
        // 1.0) clears 1.1 m (stage 4 fix pass B9)
        public const float RailingColliderHeight = 1.50f;
        // fix pass 2 N4: the height of the one Default collider when no layer stops the player without being aimed at
        public const float RailingFallbackHeight = 1.32f;
        public const float FeetBottom = -0.15f;
        public const float GroundLift = 0.15f;       // a module on the ground stands with its origin this far up

        public const float WindowHalfWidth = 1.3f, WindowBottom = 1.05f, WindowTop = 2.40f;
        public const float DoorHalfWidth = 0.7f, DoorBottom = 0.30f, DoorTop = 2.40f, Membrane = 2.40f;
        public const float MembraneBulge = 0.12f;    // outward from the membrane plane
        public const float DoorCollarOuter = 2.60f, DoorThresholdOuter = 2.95f;   // the most the door may reach outside
        // the Bubble Door's steps (MB_DoorSteps, side 0) for a module on the ground: a ramp from the threshold's outer
        // edge (DoorThresholdOuter, floor level) down to the ground under the feet (FeetBottom) at StepsFoot, StepsWidth
        // between the grab rails; the rails are StepsRailThick thick and StepsRailHeight over the walk surface
        public const float StepsFoot = 4.20f, StepsWidth = 1.40f, StepsRailThick = 0.06f, StepsRailHeight = 0.90f;
        public const float StepsHalfWidth = StepsWidth / 2f + StepsRailThick;
        public const float ConnectionHalfWidth = 1.5f, ConnectionTop = 2.70f;
        // stage 5, the Dock Membrane: the Arch's opening (3.0 x 2.4 from the floor) with the Bubble Door's membrane plane
        public const float DockHalfWidth = ConnectionHalfWidth, DockBottom = FloorTop, DockTop = ConnectionTop;

        // stage 5, the Dock Bay, in the BAY frame: origin in the middle of its 10 x 5 footprint at the height of the
        // origin of the modules it stands against, +Z the open front (away from the habitat), the habitat's outer wall
        // at z -2.5; its two cells (one slot each) centred at x -2.5 and +2.5. Two storeys high, posts at the four outer
        // corners only (the module's MB_Post in each cell's outer corners: 1.73 .. 2.50 from the cell centre).
        public const float BayHalfLength = Cell, BayHalfDepth = Half, BayHeight = 2f * Storey;
        public const float BayRoofBottom = 6.70f, BayBeamBottom = 6.25f;
        public const float BayCarriageBottom = 6.40f;      // the arm hangs from here (the carriage, under the roof)
        public const float BayPadTop = 0.05f, BayPadHalf = 2.2f, BayPadThick = 0.20f;   // a pad per slot, on the ground (-0.15)
        public const float BayClearance = 0.50f;           // a parked vehicle's lowest point over the pad
        public const float BayClearanceMin = 0.25f;        // ... a tall vehicle's, at the least (DockBayController.Fit)
        public const float BayPostX = 4.23f, BayPostZ = 1.73f;   // the corner posts take |x| 4.23 .. 5.0 and |z| 1.73 .. 2.5
        public static readonly float[] SlotX = { -Half, Half };
        // what a slot takes: the vehicle level and facing the open front (or nose in), centred in depth, or, when longer
        // than 2 x 2.35, its back at SlotBack, clear of a Dock Membrane's collar (2.60 out of the module = bay z -2.40); a
        // long vehicle reaches out of the open front. Height and length are the vehicle's colliders. SlotBack is the
        // furthest back; a deeper Dock Membrane dome brings it forward (DockBayController.BackLimit).
        public const float SlotMaxLength = 5.6f, SlotMaxHeight = 5.5f, SlotBack = -2.35f;
        // Dugong pass: the WIDTH is the bay's, not a slot's. The only hard obstacles across are the two outer corner
        // posts (their inner faces at |x| BayPostX, 8.46 m apart, wherever the vehicle's length reaches |z| BayPostZ;
        // a vehicle short enough to sit between them has the bay's ends, less SlotEndMargin). A vehicle is parked as
        // near its slot's centre as the bay's free span lets it: SlotPostMargin off the outer post, and on the other hand
        // the far post when the other slot is empty, or SlotGap off the parked neighbour's near side. The width is
        // what is SEEN (the hull's mesh renderers) when that is less than the colliders (collision spheres round
        // thruster ducts stick out; colliders are off while docked).
        public const float SlotPostMargin = 0.05f, SlotEndMargin = 0.05f, SlotGap = 0.15f;
        public const float ClampHeadThick = 0.25f, ClampRetracted = 6.20f;
        // dock fix pass (kit md5 340ac608, the modeller's numbers, measured from the FBX): with MB_DockShoulder (pivot on
        // the carriage's underside, 6.40) the arm's pivot hangs at ShoulderArmTop, 0.10 up inside the sleeve's mouth
        // (ShoulderMouth, 0.575 under the shoulder's pivot), and the claw's pivot rises at most to ClampRetractedShoulder,
        // 25 mm under the mouth (the arm then 0.125 long). Without the sleeve: the arm from the carriage (6.40), the
        // clamp up at ClampRetracted and parked at most 0.05 under the carriage (as deployed).
        public const float ShoulderArmTop = 5.925f, ShoulderMouth = 5.825f, ClampRetractedShoulder = 5.80f;
        // the claw (art review (b)): each of its four jaw tips is an edge across z, at x +-ClawTipX from the claw's
        // pivot, z +-ClawTipZ0 .. +-ClawTipZ1, its drop under the pivot measured from MB_DockClamp (0.75); cast at both
        // ends of each edge (on a curved hull the inner end touches first); parked with the lowest tip ClawGap over the
        // highest point of the hull under them
        public const float ClawTipX = 0.50f, ClawTipZ0 = 0.208f, ClawTipZ1 = 0.432f, ClawGap = 0.02f;
        // the kit roof's rails stand this far over its slab (v1: 7.18 over 7.02; fix pass: 7.24 over 7.08): the roof
        // collider's top is the kit roof's top less this (ModuleParts.DockRoofTop), else the plain slab's 7.02
        public const float DockRoofRails = 0.16f;
        // a clamp whose art reaches this far under its pivot has jaws (v1 and the plain clamp: ClampHeadThick, 0.25)
        public const float ClawMinDrop = 0.35f;

        // stage 6, the Base Platform, in the PLATFORM frame: origin at the middle of its 5 x 5 m cell at the DECK TOP, +Z
        // side 0, corner k between sides k and k + 1 (corner 0 at +X +Z), as a module's. A module on a ground deck stands
        // with its origin GroundLift over the deck (its feet on it), on an upper deck with its origin on the deck top (see
        // CapBottom); a railing's origin is FloorTop under the deck top.
        public const float DeckThick = 0.50f;
        public const float RimWidth = 0.25f, RimBottom = -0.55f, RimProud = 0.005f;      // the rolled edge of an outer side
        public const float BandLow = -0.32f, BandHigh = -0.18f, BandProud = 0.02f;      // its orange band, on the outer face
        public const float JointWidth = 0.03f;                                          // each piece's half of a joint strip
        // a leg under each grid point: at the point, or LegInset in from the deck's outline; a top collar under the
        // deck, a shaft stretched to the ground, a foot pad sunk LegSink into it. LegInset 0.40 (was 0.35): the fat-leg
        // kit's collar is 0.7534 across (r 0.3767), so a lone leg's flange ends at 2.4767, inside the rim's outer face
        // (2.50, its band 2.52); at 0.35 it stood 7 mm past the band. The art review's fix pass centres a drum (r about
        // 0.50) of PF_CornerOuter / PF_RimEndL / R on this leg axis, over the grown collar (about 0.90 across). The
        // plain boxes keep the table's sizes below.
        public const float LegInset = 0.40f, LegTopHalf = 0.30f, LegTopHeight = 0.25f, LegShaftHalf = 0.20f;
        public const float LegFootHalf = 0.45f, LegFootHeight = 0.15f, LegSink = 0.05f;
        // the leg's collision box across (was 2 x LegShaftHalf + 0.1 = 0.50): the grown shaft is about 0.64 across
        public const float LegColliderWidth = 0.64f;
        // PF_Utility is drawn under a piece only with at least this much room between the deck's underside and the
        // ground under the box's footprint (its pipe reaches 1.10 m under the underside, y -1.60: 5 cm to spare)
        public const float UtilityClearance = 1.15f;
        // ... and the ground no further than this under the underside (about 2.5 m under the deck top), else the box
        // hangs in the water
        public const float UtilityGroundWithin = 2.0f;
        // a leg shorter than this has no room for the collar over the foot pad (from 0.35 the pad would rise into it):
        // it is drawn as the pad on the ground and the shaft from the deck's underside down to the pad, no collar
        // (under 0.11 the pad alone); what it stands on and how it is measured do not change
        public const float LegShortest = 0.45f;
        // a railing on a deck's outer edge stands on the rim's flat top (0.005 over the deck, 2.25 .. 2.47 from the
        // centre), DeckRailInset in from the cell line: the modeller's 2.38 (habitat-solution.md, "Base platform")
        public const float DeckRailInset = 0.12f;
        public const float LegReach = 20f;          // a leg finds the ground at most this far under the deck
        // the first piece: the deck top DeckDefaultLift over the aimed point, DeckStep per rotate-key step, from
        // DeckStepsDown steps lower to DeckStepsUp steps higher (0.25 .. 4.0 m over the aimed point)
        public const float DeckDefaultLift = 1.0f, DeckStep = 0.25f;
        public const int DeckStepsDown = 3, DeckStepsUp = 12;
        // upper-storey decks: a deck whose top is on a storey line (a ground-floor module's origin + k x Storey, k >= 1,
        // on its grid) is "upper": a module on it stands with its origin on the deck top, as a stacked one (no feet).
        // Over a room (its roof top at the deck top) a piece draws only a thin cap, CapBottom .. CapTop: clear of the
        // room's roof details (3.479) and post caps (3.49) in the room's frame; its collider reaches CapColliderBottom.
        public const float CapBottom = -0.008f, CapTop = 0.005f, CapColliderBottom = -0.03f;
        // a leg within reach of a room's wall (a module beside that reaches under the deck's underside; any deck) stands
        // LegInsetWall off that wall's cell line. From the kit (fix pass 1, md5 60c20410): the room's posts (2.5002),
        // side frame (2.4995) and feet bulbs (r 0.3675 about 2.137, so 2.5045) all end at the line; the collar is r
        // 0.448 and the foot r 0.572. The foot beside a room's corner foot needs 0.363 + d >= 0.572 + 0.3675 + 0.03,
        // d >= 0.606; beside the posts and side frame d >= 0.602; the collar alone 0.478. 0.62: 4.5 cm clear of the
        // bulb, 4.8 cm of the frame (the kit's proposal is 0.70)
        public const float LegInsetWall = 0.62f;
        // a storey line is that of a module within this distance across the floor (a deck's own habitat, not a module
        // built far off on the same grid)
        public const float StoreyLineReach = 10f;
        // a first piece anchored to a module whose height comes this close to a storey line of its stack is put on it
        // (less than two rotate-key steps: the steps from the aimed point rarely land on the line)
        public const float StoreyLineSnap = 0.40f;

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
        public static readonly Color LightColor = new Color(1f, 0.86f, 0.70f);   // warm (stage 3: 1, 0.94, 0.85)
    }
}
#endif
