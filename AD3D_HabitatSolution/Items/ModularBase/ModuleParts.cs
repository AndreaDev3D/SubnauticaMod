#if SN
using Nautilus.Utility;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // The visible parts of the kit (docs/modular-base.md, "Revision 3", kit parts table). When the bundle holds the
    // prefab Habitat_ModuleKit in the revision 3 cut, each part is a copy of its child MB_<Part> (origin at the module
    // origin, as the table says); a part the kit lacks is drawn as a plain box model of the same sizes and named in the
    // log. A kit in the OLD cut (the monolithic MB_Frame, or no MB_Post / MB_SideFrame) is not mixed with boxes: every
    // part is a plain box, with one log line. No part carries a collider: the code makes them (HabitatShell, the prefabs).
    //
    // Plain boxes never share a face plane with another box facing the same way (the stage 2 placeholders did, at the
    // connection's sleeve, and z-fought: the ragged navy patches in the joint).
    public static class ModuleParts
    {
        public const string KitName = "Habitat_ModuleKit";
        public const string OldFrame = "MB_Frame";
        public const string Post = "MB_Post", PostStub = "MB_PostStub", Feet = "MB_Feet";
        public const string SideFrame = "MB_SideFrame", SideJoint = "MB_SideJoint";
        public const string WallSolid = "MB_WallSolid", WallWindow = "MB_WallWindow", WallWindowGlass = "MB_WallWindowGlass";
        public const string WallDoor = "MB_WallDoor", WallDoorMembrane = "MB_WallDoorMembrane", WallConnection = "MB_WallConnection";
        public const string Floor = "MB_Floor", Roof = "MB_Roof", FloorHatch = "MB_FloorHatch", RoofHatch = "MB_RoofHatch", Ladder = "MB_Ladder";
        public const string InnerWall = "MB_InnerWall", InnerDoor = "MB_InnerDoor", InnerDoorLeafL = "MB_InnerDoorLeafL", InnerDoorLeafR = "MB_InnerDoorLeafR";
        public const string InnerTail = "MB_InnerTail", InnerPost = "MB_InnerPost";
        // the halves of the joint and the stub (a removed slab takes only its own half away), the slab's edge cap beside
        // a tall room and the Open Floor's own edge on a walled side (in the revision 3.1 table)
        public const string SideJointLow = "MB_SideJointLow", SideJointHigh = "MB_SideJointHigh";
        public const string PostStubLow = "MB_PostStubLow", PostStubHigh = "MB_PostStubHigh", OpenFloorEdge = "MB_OpenFloorEdge";
        public const string OpenFloorTrim = "MB_OpenFloorTrim";
        // added by the modeller with the 3.1 kit ("not in the table"): drawn from the kit only
        public const string StoreySeal = "MB_StoreySeal", StoreyCollar = "MB_StoreyCollar";
        public const string OpenFloorEdgeEndL = "MB_OpenFloorEdgeEndL", OpenFloorEdgeEndR = "MB_OpenFloorEdgeEndR";

        // the revision 3.1 kit: 30 meshes (MB_Root's children in Habitat_ModuleKit.fbx, 2026-11-24)
        public static readonly string[] Table =
        {
            Post, PostStubLow, PostStubHigh, Feet, SideFrame, SideJointLow, SideJointHigh,
            WallSolid, WallWindow, WallWindowGlass, WallDoor, WallDoorMembrane, WallConnection,
            Floor, Roof, FloorHatch, RoofHatch, Ladder, InnerWall, InnerDoor, InnerDoorLeafL, InnerDoorLeafR, InnerTail, InnerPost,
            OpenFloorTrim, OpenFloorEdge, OpenFloorEdgeEndL, OpenFloorEdgeEndR, StoreySeal, StoreyCollar,
        };
        // the revision 3 table's one-piece joint and stub: used only by a kit that has no halves
        public static readonly string[] Legacy = { PostStub, SideJoint };
        // optional parts (stage 4): used when the kit has them, never reported missing
        public const string PostUpper = "MB_PostUpper";   // MB_Post without its swelling foot, for a post standing on a post
        // kit detail pass, delivery 2: the saddle closing the reveal between the two paired posts at an end of an Open
        // side (fix 3b item 4); side parts on -Y like the edge ends, L at the side's Blender -X end (Unity +x, corner s),
        // R at its +X end (corner s - 1); drawn from the kit only, shown at an end whose corner keeps its post
        public const string JointSaddleL = "MB_JointSaddleL", JointSaddleR = "MB_JointSaddleR";
        // the Stairs' outer lining (asked of the kit fix pass after delivery 2): its own mesh in MB_Stairs' frame (the
        // lower module's space, side 0's half), drawn with the stairs; the kit having it is what says the stairs are
        // the LINED ones (StairsLayout.Interior(true)); kit only
        public const string StairsLining = "MB_StairsLining";
        // kit last pass: the sleeve round a corner post's storey joint (the lower post's cap, the collar, the upper post's
        // base) seen from a room whose ceiling quarter at that corner is open (an Open Floor gallery above); a corner
        // part like MB_StoreyCollar (Blender -X -Y corner), owned by the lower module, z 3.20 .. 3.80; kit only
        public const string PostSleeve = "MB_PostSleeve";
        public static readonly string[] Optional = { PostUpper, JointSaddleL, JointSaddleR, StairsLining, PostSleeve, PlatformUtility, PlatformDrum, StairsPost, StairsWing };
        // stage 4, proposed (stage4-report.md): drawn from the kit when it has them, else plain boxes; not counted as
        // missing table parts until the kit that brings them makes them table parts
        public const string FloorQuarter = "MB_FloorQuarter", RoofQuarter = "MB_RoofQuarter", FloorCut = "MB_FloorCut";
        public const string OpenFloorTrimHalf = "MB_OpenFloorTrimHalf", Railing = "MB_Railing", RailingPost = "MB_RailingPost";
        public const string Stairs = "MB_Stairs", StairsGuard = "MB_StairsGuard";
        // the Bubble Door's steps down to the sea floor (kit fix pass 3 note: optional, next delivery; side 0, origin the
        // module origin)
        public const string DoorSteps = "MB_DoorSteps";
        public static readonly string[] Proposed4 = { FloorQuarter, RoofQuarter, FloorCut, OpenFloorTrimHalf, Railing, RailingPost, Stairs, StairsGuard, DoorSteps };
        // stage 5, proposed (stage5-report.md, "Proposed kit parts"): the vehicle dock. The Dock Membrane's wall and
        // membrane are side 0, module origin, like MB_WallDoor; the bay's parts are in the BAY frame (Dims, "the Dock
        // Bay"); the arm's parts each about their own pivot (see the table). The corner posts reuse MB_Post,
        // MB_StoreyCollar and MB_PostUpper.
        public const string WallDock = "MB_WallDock", WallDockMembrane = "MB_WallDockMembrane";
        public const string DockBeams = "MB_DockBeams", DockRoof = "MB_DockRoof", DockPad = "MB_DockPad";
        public const string DockCarriage = "MB_DockCarriage", DockArm = "MB_DockArm", DockClamp = "MB_DockClamp";
        public static readonly string[] Proposed5 = { WallDock, WallDockMembrane, DockBeams, DockRoof, DockPad, DockCarriage, DockArm, DockClamp };
        // the dock's v1 kit (habitat-solution.md, "Vehicle dock (v1, 2026-11-25)") brought five parts the table did not
        // have, each optional (listed with the optional parts when present):
        // - MB_DockFeet: the bulb feet under the bay's four outer posts (bay frame); else plain-box feet;
        // - MB_DockPadNumber0/1: the "1" and "2" decal quads on the pads (slot frame); kit only;
        // - MB_DockPost / MB_DockPostUpper: free-standing posts, navy all round (MB_Post's turn and frame); used as a
        //   pair only, else MB_Post / MB_PostUpper as before (a mixed pair would put two kinds of column on one corner).
        public const string DockFeet = "MB_DockFeet", DockPost = "MB_DockPost", DockPostUpper = "MB_DockPostUpper";
        public static string DockPadNumber(int slot) => "MB_DockPadNumber" + slot;
        // dock fix pass (prepared; kit only, no plain stand-in):
        // - MB_DockCollar: the bay's own storey collar, MB_StoreyCollar's frame and turns, its flats pulled back to
        //   2.497 off a room's collar; on the bay in place of MB_StoreyCollar when the kit has it (rooms keep theirs);
        // - MB_DockShoulder: the sleeve under the carriage with its hose and pivot discs, pivot at its top centre, at
        //   (arm x, 6.40, arm z) moving with the arm, which then hangs inside its mouth (Dims.ShoulderArmTop)
        public const string DockCollar = "MB_DockCollar", DockShoulder = "MB_DockShoulder";
        public static readonly string[] OptionalDock = { DockFeet, DockPadNumber(0), DockPadNumber(1), DockPost, DockPostUpper, DockCollar, DockShoulder };
        // stage 6, proposed (stage6-report.md, "Proposed kit parts"): the Base Platform, in the PLATFORM frame (Dims, "the
        // Base Platform": origin at the cell's centre at the deck top); a side part on side 0 (+Z), a corner part at corner
        // 0 (+X +Z); the leg's three parts each about their own pivot (see the table)
        public const string PlatformDeck = "PF_Deck", PlatformRim = "PF_Rim", PlatformRimEndL = "PF_RimEndL", PlatformRimEndR = "PF_RimEndR";
        public const string PlatformJoint = "PF_Joint", PlatformCornerOuter = "PF_CornerOuter", PlatformCornerInner = "PF_CornerInner", PlatformCornerFlat = "PF_CornerFlat";
        public const string PlatformLegTop = "PF_LegTop", PlatformLegShaft = "PF_LegShaft", PlatformLegFoot = "PF_LegFoot";
        // upper-storey decks: the thin cap a piece over a room draws instead of its deck (5 x 5, y -0.008 .. +0.005 in the
        // platform frame: over the room's roof details, 3.479, and post caps, 3.49; the room's MB_StoreySeal closes the
        // slot under it); kit or a plain thin box
        public const string PlatformCap = "PF_DeckCap";
        public static readonly string[] Proposed6 = { PlatformDeck, PlatformRim, PlatformRimEndL, PlatformRimEndR, PlatformJoint, PlatformCornerOuter,
            PlatformCornerInner, PlatformCornerFlat, PlatformLegTop, PlatformLegShaft, PlatformLegFoot, PlatformCap };
        // the corner drum (r 0.54, its pivot at its top centre on the deck top, its open top 6 mm under it, down to
        // -0.55) on the leg axis at an outer grid point (a lone corner, an edge joint); kit only, no plain stand-in
        // (PlatformSystem.Recompute: DrumAt)
        public const string PlatformDrum = "PF_LegDrum";
        // the machinery box and pipes under one piece of a group (the art review's fix pass: out of PF_Deck), in the
        // platform frame, reaching 1.10 m under the deck's underside (y -1.60); kit only (no plain stand-in), shown by
        // PlatformSystem.PlaceUtility
        public const string PlatformUtility = "PF_Utility";
        // stage 7, proposed (stage7-report.md, "Kit parts"): the Exterior Stairs in the STAIRS frame (origin on side 0's
        // cell line at the middle of the half, at the deck top; +Z outward and down the flight; the step, landing and
        // foot each about the nosing at the top of their riser), and the Roof Hatch's collar with its closed lid and its
        // short ladder in the room's own module frame, quadrant 0 (as MB_Ladder). Kit or plain boxes of the same sizes.
        public const string StairsTop = "EX_StairsTop", StairsStep = "EX_StairsStep", StairsLanding = "EX_StairsLanding", StairsFoot = "EX_StairsFoot";
        public const string RoofHatchCollar = "MB_RoofHatchCollar", RoofLadder = "MB_RoofLadder";
        public static readonly string[] Proposed7 = { StairsTop, StairsStep, StairsLanding, StairsFoot, RoofHatchCollar, RoofLadder };
        // the art review's fix pass: the handrail's posts out of EX_StairsStep, both sides in one part about a step's
        // pivot, never scaled, on every few risers (ExteriorStairsLayout.PostRisers); kit only, no plain stand-in
        public const string StairsPost = "EX_StairsPost";
        // the art re-check: the +X wing rail out of EX_StairsTop, pivot on the top newel's axis at the rail's height, a
        // tube 1 m along +X, scaled in x and mirrored for -X (ExteriorStairsLayout.WingLength); kit only, the plain top
        // keeps its bar
        public const string StairsWing = "EX_StairsWing";

        public static readonly Vector3 MembranePivot = new Vector3(0f, (D.DoorBottom + D.DoorTop) / 2f, D.Membrane);

        private static GameObject _kit;
        private static bool _searched;
        private static Quaternion _fix = Quaternion.identity;
        private static readonly Dictionary<string, GameObject> _parts = new Dictionary<string, GameObject>();
        public static string KitState { get; private set; } = "not looked for yet";
        public static readonly List<Material> KitMaterials = new List<Material>();   // the kit's own material copies

        // the direction the divider parts run in from their node, in module space (the table: Blender +X = Unity -X);
        // measured from MB_InnerWall when the kit has it
        private static Vector3 _segmentAxis = Vector3.left;
        public static Vector3 SegmentAxis
        {
            get
            {
                LoadKit();
                return _segmentAxis;
            }
        }

        // The ceiling's light fixtures and the stairs' outer lining, by kit version (habitat-solution.md, kit section):
        // delivery 1 had a troffer per quadrant at (+-1.12, +-1.12); delivery 2 one at the middle of each edge (1.10
        // out, on the half lines) and stairs without a lining; the fix pass after it a square troffer at each quadrant's
        // centre (+-1.25, +-1.25) and the stairs' own outer lining (0.20 m along the outer side and the far end). The
        // plain boxes have no fixtures (the lamps then hang over the quadrant centres) and are the unlined stairs.
        public const int Delivery1RoofTriangles = 1126, Delivery2RoofTriangles = 1306, Delivery2StairsTriangles = 1308;
        private static bool _fixturesAtEdges, _stairsLined;
        private static float _fixtureOffset = D.HatchOffset;
        public static bool FixturesAtEdges
        {
            get
            {
                LoadKit();
                return _fixturesAtEdges;
            }
        }
        public static float FixtureOffset
        {
            get
            {
                LoadKit();
                return _fixtureOffset;
            }
        }
        public static bool StairsLined
        {
            get
            {
                LoadKit();
                return _stairsLined;
            }
        }
        // Kit last pass: four EMPTIES MB_Fixture_0 .. MB_Fixture_3 under MB_Root at the ceiling fixtures' centres (z at
        // the Louvre face). When the kit has all four, the lamps hang under them: each counted to the quadrant its
        // position lies in (not its index). Empties are not parts: never in _parts, never reported missing; a kit
        // without them falls back to the lining part, then the roof's triangle count.
        public const string FixtureMarker = "MB_Fixture_";
        private static Vector3[] _fixtureSpots;   // module space, by quadrant; null when the kit has no (complete) set
        public static Vector3[] FixtureSpots
        {
            get
            {
                LoadKit();
                return _fixtureSpots;
            }
        }

        private static Material _navy, _white, _orange, _walkway, _glass, _teal, _plate, _leaf;

        // ---------------------------------------------------------------- the kit art

        // Looked for once. Safe (review of 5c2de5e): an exception anywhere in the loading is logged once as an ERROR naming
        // the step and leaves the "no kit" state (no parts, the layout facts as without a kit, plain boxes everywhere,
        // the kit line saying so); it never reaches a prefab build, and a half-filled part list is never used.
        private static string _loadStep;

        private static void LoadKit()
        {
            if (_searched)
                return;
            _searched = true;
            _loadStep = "start";
            try
            {
                LoadKitSteps();
            }
            catch (System.Exception ex)
            {
                string step = _loadStep;
                try
                {
                    _parts.Clear();
                    KitMaterials.Clear();
                    _fix = Quaternion.identity;
                    _segmentAxis = Vector3.left;
                    _fixturesAtEdges = false;
                    _fixtureOffset = D.HatchOffset;
                    _fixtureSpots = null;
                    _stairsLined = false;
                    if (_kit != null)
                        Object.Destroy(_kit);
                    _kit = null;
                }
                catch (System.Exception again)
                {
                    _parts.Clear();
                    _kit = null;
                    Plugin.Logger.LogError($"[ModularBase] ERROR: clearing the kit after its failure failed too: {again}");
                }
                KitState = $"{KitName}: loading it failed at the step '{step}' ({ex.GetType().Name}: {ex.Message}): every part is a plain box";
                Plugin.Logger.LogError($"[ModularBase] ERROR: loading the kit failed at the step '{step}', every part is a plain box: {ex}");
            }
        }

        private static void LoadKitSteps()
        {
            _loadStep = "the bundle";
            if (Plugin.AssetBundle == null)
            {
                KitState = "no bundle: every part is a plain box";
                return;
            }
            _loadStep = "loading the kit prefab from the bundle";
            var asset = Plugin.AssetBundle.LoadAsset<GameObject>(KitName + ".prefab") ?? Plugin.AssetBundle.LoadAsset<GameObject>(KitName);
            if (asset == null)
            {
                KitState = $"{KitName} is not in the bundle: every part is a plain box";
                return;
            }
            // The prefab (Unity project, 2026-11-24): root Habitat_ModuleKit at identity with one child, the FBX turned
            // -90 deg about X (its axis conversion); the MB_ parts are under that child. Every part's module-space
            // transform is taken relative to the kit ROOT (KitLocal), whatever the children carry.
            _loadStep = "instantiating the kit";
            _kit = Object.Instantiate(asset);
            _kit.name = KitName + "(template)";
            _kit.SetActive(false);
            Object.DontDestroyOnLoad(_kit);
            // the SceneCleaner (quit to the main menu) would destroy it while _searched stays true: a prefab built in a
            // second game of the same session would copy destroyed parts
            ModularBaseSystem.Preserve(_kit);

            _loadStep = "checking the cut";
            bool oldFrame = FindDeep(_kit.transform, OldFrame) != null;
            bool hasPost = FindDeep(_kit.transform, Post) != null, hasFrame = FindDeep(_kit.transform, SideFrame) != null;
            if (oldFrame || !hasPost || !hasFrame)
            {
                // never mixed: an old-cut frame with revision 3 boxes would overlap and leave holes
                KitState = $"{KitName} is in the OLD cut ({(oldFrame ? "it has the monolithic MB_Frame" : "")}{(oldFrame && (!hasPost || !hasFrame) ? ", " : "")}" +
                    $"{(!hasPost ? "no MB_Post" : "")}{(!hasPost && !hasFrame ? ", " : "")}{(!hasFrame ? "no MB_SideFrame" : "")}): every part is a plain box until the revision 3 kit is in the bundle";
                ModularBaseSystem.Warn("kit: " + KitState);
                Object.Destroy(_kit);
                _kit = null;
                return;
            }

            _loadStep = "ApplySNShaders";
            MaterialUtils.ApplySNShaders(_kit, 4f, 1f, 1f, new Runtime.GlassModifier());
            _loadStep = "removing the kit's colliders";
            foreach (var collider in _kit.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);
            // the kit's own copies of its materials: the light strips' glow (HabitatLighting) is set on these, never on a
            // material another piece of the mod might share (the trim sheet)
            _loadStep = "copying the materials";
            var copies = new Dictionary<Material, Material>();
            foreach (var renderer in _kit.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null)
                        continue;
                    if (!copies.TryGetValue(materials[i], out var copy))
                        copies[materials[i]] = copy = new Material(materials[i]) { name = materials[i].name + " (habitat kit)" };
                    materials[i] = copy;
                }
                renderer.sharedMaterials = materials;
            }
            KitMaterials.AddRange(copies.Values);

            _loadStep = "finding the parts";
            var missing = new List<string>();
            var proposed = new List<string>();
            foreach (var name in Table)
            {
                var part = FindDeep(_kit.transform, name);
                if (part != null)
                    _parts[name] = part.gameObject;
                else
                    missing.Add(name);
            }
            foreach (var name in Legacy)
            {
                var part = FindDeep(_kit.transform, name);
                if (part != null)
                {
                    _parts[name] = part.gameObject;
                    proposed.Add(name);
                }
            }
            var optional = new List<string>();
            var plain4 = new List<string>();
            foreach (var name in Proposed4.Concat(Proposed5).Concat(Proposed6).Concat(Proposed7))
            {
                var part = FindDeep(_kit.transform, name);
                if (part != null)
                {
                    _parts[name] = part.gameObject;
                    optional.Add(name);
                }
                else
                    plain4.Add(name);
            }
            foreach (var name in Optional.Concat(OptionalDock))
            {
                var part = FindDeep(_kit.transform, name);
                if (part != null)
                {
                    _parts[name] = part.gameObject;
                    optional.Add(name);
                }
            }
            // the one-piece parts stand in only for missing halves: not missing themselves when the halves are there
            if (_parts.ContainsKey(PostStub))
            {
                missing.Remove(PostStubLow);
                missing.Remove(PostStubHigh);
            }
            if (_parts.ContainsKey(SideJoint))
            {
                missing.Remove(SideJointLow);
                missing.Remove(SideJointHigh);
            }

            // the walls are modelled on one side: find which, so that side 0 ends up on +Z in module space; the same
            // turn is applied to every part (a kit turned as a whole is turned back as a whole)
            _loadStep = "measuring the kit turn and the bounds";
            string fix = "no MB_WallSolid to measure: the kit taken as modelled (walls on +Z)";
            if (_parts.TryGetValue(WallSolid, out var wall) && TryBounds(wall, out var wallBounds))
            {
                var centre = wallBounds.center;
                float yaw;
                if (Mathf.Abs(centre.z) >= Mathf.Abs(centre.x))
                    yaw = centre.z >= 0f ? 0f : 180f;
                else
                    yaw = centre.x >= 0f ? -90f : 90f;
                _fix = Quaternion.Euler(0f, yaw, 0f);
                fix = $"MB_WallSolid's centre is at {centre} in the kit: the kit is turned by {yaw:0} degrees to put the walls on +Z";
                if (Mathf.Abs(Mathf.Max(Mathf.Abs(centre.x), Mathf.Abs(centre.z)) - 2.30f) > 0.2f || centre.y < 1.3f || centre.y > 2.1f)
                    fix += " -- WARNING: not where the contract puts a wall (the kit's axes or scale are not what the code expects)";
            }
            if (_parts.TryGetValue(Post, out var post) && TryBounds(post, out var postBounds))
            {
                var c = _fix * postBounds.center;
                fix += $"; MB_Post at {c}";
                if (c.x < 1.5f || c.z < 1.5f || Mathf.Abs(postBounds.size.y - D.Storey) > 0.15f)
                    fix += " -- WARNING: the corner post is expected at (+2.15, 1.75, +2.15), 3.5 high (the table's -X -Y corner)";
            }
            if (_parts.TryGetValue(InnerWall, out var inner) && TryBounds(inner, out var innerBounds))
            {
                var c = _fix * innerBounds.center;
                var axis = Mathf.Abs(c.x) >= Mathf.Abs(c.z) ? new Vector3(Mathf.Sign(c.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(c.z));
                _segmentAxis = axis;
                fix += $"; MB_InnerWall at {c}: dividers run along {axis}" + (axis != Vector3.left ? " -- WARNING: the table puts them along Unity -X (Blender +X)" : "");
            }
            if (_parts.TryGetValue(Ladder, out var ladder) && TryBounds(ladder, out var ladderBounds))
            {
                var c = _fix * ladderBounds.center;
                fix += $"; MB_Ladder at {c}";
                if (c.x > -0.3f || c.z > -0.3f)
                    fix += " -- WARNING: the hatch quadrant is expected round (-1.25, -1.25) (the table's +X +Y quadrant)";
            }
            // the revision 3.1 bounds the modeller states (Blender x / y / z turned into module space: x = -Bx, y = Bz,
            // z = -By); a part that is off is named, as the code places it by those numbers
            // (detail pass delivery 1: the joint line takes the low half to 2.189; delivery 2: the floaters to 0.3045,
            // detail fix 2: to 0.306, 6 mm for a floater on a floater; the collar's low rib to 2.5015)
            ExpectBounds(SideJointLow, new Vector3(-2.20f, 0f, 2.189f), new Vector3(2.20f, 0.306f, 2.50f), ref fix);
            ExpectBounds(SideJointHigh, new Vector3(-2.20f, 3.20f, 2.20f), new Vector3(2.20f, 3.30f, 2.50f), ref fix);
            // kit fix pass 3 numbers (habitat-solution.md, "Bounds moved in fix pass 3"), and those the detail pass
            // deliveries 1 and 2 moved ("Bounds moved in delivery 1 / 2": the lands to 2.5002, the new collar ribs from
            // 3.262, the new stub cap to 1.759, the caps with the collar seat's low dome to 3.49)
            ExpectBounds(OpenFloorEdge, new Vector3(-2.20f, -0.30f, 2.445f), new Vector3(2.20f, 0.30f, 2.50f), ref fix);
            ExpectBounds(OpenFloorEdgeEndL, new Vector3(2.20f, -0.30f, 2.4224f), new Vector3(2.50f, 0.30f, 2.50f), ref fix);
            ExpectBounds(OpenFloorEdgeEndR, new Vector3(-2.50f, -0.30f, 2.4224f), new Vector3(-2.20f, 0.30f, 2.50f), ref fix);
            ExpectBounds(OpenFloorTrim, new Vector3(-1.825f, -0.29f, 2.16f), new Vector3(1.825f, 0.30f, 2.20f), ref fix);
            ExpectBounds(StoreySeal, new Vector3(-1.90f, 3.27f, 2.20f), new Vector3(1.90f, 3.503f, 2.29f), ref fix);
            ExpectBounds(StoreyCollar, new Vector3(1.7834f, 3.262f, 1.7834f), new Vector3(2.5015f, 3.503f, 2.5015f), ref fix);
            ExpectBounds(PostStubLow, new Vector3(1.7805f, 0f, 1.7805f), new Vector3(2.50f, 0.3055f, 2.50f), ref fix);
            ExpectBounds(PostStubHigh, new Vector3(1.759f, 3.20f, 1.759f), new Vector3(2.5002f, 3.49f, 2.5002f), ref fix);
            ExpectBounds(Post, new Vector3(1.73f, 0f, 1.73f), new Vector3(2.5002f, 3.49f, 2.5002f), ref fix);
            ExpectBounds(PostUpper, new Vector3(1.73f, 0f, 1.73f), new Vector3(2.5002f, 3.49f, 2.5002f), ref fix);
            // the slabs (delivery 2: the ceiling's 60 mm fixtures hang to 3.137, the roof's beacon and rails reach
            // 3.479; the hatch roof has no beacon or rails)
            ExpectBounds(Floor, new Vector3(-2.20f, 0.05f, -2.20f), new Vector3(2.20f, 0.306f, 2.20f), ref fix);
            ExpectBounds(FloorHatch, new Vector3(-2.20f, -0.304f, -2.20f), new Vector3(2.20f, 0.33f, 2.20f), ref fix);
            ExpectBounds(Roof, new Vector3(-2.20f, 3.137f, -2.20f), new Vector3(2.20f, 3.479f, 2.20f), ref fix);
            ExpectBounds(RoofHatch, new Vector3(-2.20f, 3.137f, -2.20f), new Vector3(2.20f, 3.34f, 2.20f), ref fix);
            // the dividers, modelled along Blender +X (Unity -X) from the node; their skirting reaches 0.15 across (the
            // inner door's casing bases 0.156)
            ExpectBounds(InnerWall, new Vector3(-2.20f, 0.295f, -0.15f), new Vector3(-0.08f, 3.20f, 0.15f), ref fix);
            ExpectBounds(InnerDoor, new Vector3(-2.20f, 0.295f, -0.156f), new Vector3(-0.08f, 3.20f, 0.156f), ref fix);
            ExpectBounds(InnerTail, new Vector3(-2.42f, 0.295f, -0.15f), new Vector3(-2.20f, 3.20f, 0.15f), ref fix);
            ExpectBounds(InnerPost, new Vector3(-0.1785f, 0.297f, -0.1785f), new Vector3(0.1785f, 3.20f, 0.1785f), ref fix);
            // the ladder in the table's +X +Y quadrant (Unity -X -Z), on the opening's edge toward the module's middle
            ExpectBounds(Ladder, new Vector3(-0.883f, -3.20f, -1.50f), new Vector3(-0.748f, 1.337f, -1.00f), ref fix);
            // stage 4 proposals (stage4-report.md), delivered in kit delivery 2: the quarters in quadrant 0 (Unity -X -Z,
            // Blender +X +Y; the roof quarter with the halves of two fixtures, to 3.137), the cut cap on quadrant 0's +X
            // edge reaching 30 mm into it, the +x half of side 0's trim (ModulePrefab mirrors it for the -x half), the
            // railing along the divider axis from its node, its post at the node
            ExpectBounds(FloorQuarter, new Vector3(-2.20f, 0.05f, -2.20f), new Vector3(0f, 0.306f, 0f), ref fix);
            ExpectBounds(RoofQuarter, new Vector3(-2.20f, 3.137f, -2.20f), new Vector3(0f, 3.34f, 0f), ref fix);
            ExpectBounds(FloorCut, new Vector3(-0.033f, -0.30f, -2.20f), new Vector3(0f, 0.30f, 0f), ref fix);
            ExpectBounds(OpenFloorTrimHalf, new Vector3(0f, -0.29f, 2.16f), new Vector3(1.825f, 0.30f, 2.20f), ref fix);
            ExpectBounds(Railing, new Vector3(-2.46f, 0.298f, -0.025f), new Vector3(-0.04f, 1.399f, 0.025f), ref fix);
            ExpectBounds(RailingPost, new Vector3(-0.0483f, 0.298f, -0.0483f), new Vector3(0.0483f, 1.442f, 0.0483f), ref fix);
            // the Stairs in the LOWER module's space, side 0's half (+Z), flight A climbing +X on the lane by the half
            // line (FittingPrefab's kit frame: the stairs frame at (0, 3.5, 1.1) turned to +X); the guard on the upper
            // floor round the opening
            // (detail fix 2: the lined stairs; the linings take the outer 0.2 m on the outer side and the far end, the
            // guard's mid rail ends on a fourth post 8 mm clear of the middle wall's cap)
            ExpectBounds(Stairs, new Vector3(-2.20f, 0.297f, -0.07f), new Vector3(1.995f, 4.809f, 1.995f), ref fix);
            ExpectBounds(StairsGuard, new Vector3(-1.3428f, 3.798f, -0.085f), new Vector3(2.20f, 4.922f, 1.04f), ref fix);
            ExpectBounds(StairsLining, new Vector3(-1.805f, 0.297f, -0.07f), new Vector3(2.266f, 4.721f, 2.196f), ref fix);
            // the post sleeve (kit last pass, not delivered yet): only loosely, at the corner-0 column (+x +z in module
            // space) between the lower ceiling and the upper floor's top, until the modeller's numbers are in
            if (_parts.TryGetValue(PostSleeve, out var sleeve) && TryBounds(sleeve, out var sleeveBounds))
            {
                var lo = Vector3.Min(_fix * sleeveBounds.min, _fix * sleeveBounds.max);
                var hi = Vector3.Max(_fix * sleeveBounds.min, _fix * sleeveBounds.max);
                fix += $"; {PostSleeve} spans {lo} .. {hi}";
                if (lo.x < 1.5f || lo.z < 1.5f || hi.x > 2.55f || hi.z > 2.55f || lo.y < D.Ceiling - 0.15f || hi.y > D.Storey + D.FloorTop + 0.15f)
                    fix += $" -- WARNING: expected at the corner column (x and z 1.5 .. 2.55), y {D.Ceiling:0.00} .. {D.Storey + D.FloorTop:0.00}";
            }
            // the joint saddles (delivery 2), side 0: L at the +x end (Blender -X), R at the -x end, 70 mm wide
            ExpectBounds(JointSaddleL, new Vector3(1.93f, 0.2945f, 2.39f), new Vector3(2.00f, 3.2055f, 2.50f), ref fix);
            ExpectBounds(JointSaddleR, new Vector3(-2.00f, 0.2945f, 2.39f), new Vector3(-1.93f, 3.2055f, 2.50f), ref fix);
            // the Base Platform's parts (habitat-solution.md, "Base platform (v1 + leg fix, 2026-11-25)"), in the platform
            // frame (origin at the cell's middle at the deck top; side 0 and corner 0 as modelled). Log only, as every row
            // here (a part that is off is named; it is still drawn). The modeller's final numbers after fix pass 1 (kit
            // md5 60c20410, 58 meshes): the rim and its band stand 68 mm past the cell line (2.568); the leg parts and
            // the drum in their own pivot frames (top centre; the foot's bottom centre)
            ExpectBounds(PlatformDeck, new Vector3(-2.48f, -0.58f, -2.48f), new Vector3(2.48f, 0.026f, 2.48f), ref fix);
            ExpectBounds(PlatformRim, new Vector3(-2.25f, -0.55f, 2.25f), new Vector3(2.25f, 0.005f, 2.568f), ref fix);
            ExpectBounds(PlatformRimEndL, new Vector3(2.25f, -0.55f, 2.25f), new Vector3(2.50f, 0.005f, 2.568f), ref fix);
            ExpectBounds(PlatformRimEndR, new Vector3(-2.50f, -0.55f, 2.25f), new Vector3(-2.25f, 0.005f, 2.568f), ref fix);
            ExpectBounds(PlatformJoint, new Vector3(-2.25f, -0.003f, 2.47f), new Vector3(2.25f, 0.004f, 2.50f), ref fix);
            ExpectBounds(PlatformCornerOuter, new Vector3(2.25f, -0.55f, 2.25f), new Vector3(2.568f, 0.005f, 2.568f), ref fix);
            ExpectBounds(PlatformCornerInner, new Vector3(2.25f, -0.55f, 2.25f), new Vector3(2.50f, 0.005f, 2.50f), ref fix);
            ExpectBounds(PlatformCornerFlat, new Vector3(2.25f, -0.003f, 2.25f), new Vector3(2.50f, 0.004f, 2.50f), ref fix);
            ExpectBounds(PlatformLegTop, new Vector3(-0.448f, -0.25f, -0.448f), new Vector3(0.448f, 0f, 0.448f), ref fix);
            ExpectBounds(PlatformLegShaft, new Vector3(-0.3185f, -1f, -0.3185f), new Vector3(0.3185f, 0f, 0.3185f), ref fix);
            ExpectBounds(PlatformLegFoot, new Vector3(-0.572f, 0f, -0.572f), new Vector3(0.572f, 0.15f, 0.572f), ref fix);
            ExpectBounds(PlatformDrum, new Vector3(-0.538f, -0.55f, -0.538f), new Vector3(0.538f, -0.006f, 0.538f), ref fix);
            ExpectBounds(PlatformUtility, new Vector3(-1.665f, -1.60f, 0.35f), new Vector3(1.41f, -0.497f, 1.25f), ref fix);
            // the cap over a room (Dims.CapBottom .. CapTop)
            ExpectBounds(PlatformCap, new Vector3(-D.Half, D.CapBottom, -D.Half), new Vector3(D.Half, D.CapTop, D.Half), ref fix);
            // stage 7 (stage7-report.md): the stairs' parts in the stairs frame, about their own pivots; the hatch's
            // collar and ladder in the room's frame, quadrant 0. The modeller's final numbers after the art review's fix
            // pass (kit md5 1cafb9ed, 80 meshes; re-measured from the FBX). The art re-check (provisional until the
            // modeller's report): the top without its wing rails and with slim newels (r 0.085, about 1.19 tall), the
            // wing rail its own part along +X from the newel's axis
            ExpectBounds(StairsTop, new Vector3(-0.98f, -0.55f, -0.25f), new Vector3(0.98f, 1.19f, 0.15f), ref fix);
            ExpectBounds(StairsWing, new Vector3(0.69f, 1.039f, -0.156f), new Vector3(1.69f, 1.111f, -0.084f), ref fix);
            ExpectBounds(StairsStep, new Vector3(-0.757f, -0.60f, 0f), new Vector3(0.757f, 0.925f, 0.3429f), ref fix);
            ExpectBounds(StairsPost, new Vector3(-0.707f, -0.054f, 0.133f), new Vector3(0.707f, 0.756f, 0.207f), ref fix);
            ExpectBounds(StairsLanding, new Vector3(-0.757f, -0.60f, 0f), new Vector3(0.757f, 0.925f, 0.90f), ref fix);
            ExpectBounds(StairsFoot, new Vector3(-1.10f, -0.50f, 0f), new Vector3(1.10f, 0.925f, 1.40f), ref fix);
            ExpectBounds(RoofHatchCollar, new Vector3(-1.90f, 3.137f, -1.90f), new Vector3(-0.60f, 3.78f, -0.60f), ref fix);
            ExpectBounds(RoofLadder, new Vector3(-0.883f, 0.30f, -1.50f), new Vector3(-0.748f, 3.30f, -1.00f), ref fix);
            // the vehicle dock (habitat-solution.md, "Vehicle dock (v1, 2026-11-25)" and its fix pass, kit md5 340ac608,
            // 73 meshes; the numbers re-measured from the FBX): the bay frame (beams, roof, feet), the slot frame (pad,
            // numbers, carriage), the pivot frames (the arm, the claw and the shoulder at their top centres), MB_Post's
            // frame (the posts, the bay's collar) and the module frame on side 0 (the wall and its membrane, both at the
            // module origin)
            ExpectBounds(DockBeams, new Vector3(-4.993f, 6.25f, -2.493f), new Vector3(4.993f, 6.70f, 2.493f), ref fix);
            ExpectBounds(DockRoof, new Vector3(-4.72f, 6.54f, -2.248f), new Vector3(4.72f, 7.24f, 2.248f), ref fix);
            // the carriage: its track +-0.80 wide since the modeller's last pass (kit 017b815d), so the Dugong's
            // off-centre shoulder does not overhang it
            ExpectBounds(DockCarriage, new Vector3(-0.80f, 6.40f, -1.792f), new Vector3(0.80f, 6.70f, 1.798f), ref fix);
            ExpectBounds(DockArm, new Vector3(-0.2095f, -1.000f, -0.2095f), new Vector3(0.2095f, 0f, 0.2095f), ref fix);
            ExpectBounds(DockClamp, new Vector3(-0.785f, -0.75f, -0.503f), new Vector3(0.785f, 0f, 0.503f), ref fix);
            ExpectBounds(DockPad, new Vector3(-2.20f, -0.15f, -2.20f), new Vector3(2.20f, 0.053f, 2.20f), ref fix);
            ExpectBounds(DockPadNumber(0), new Vector3(-0.65f, 0.056f, 0.60f), new Vector3(0.65f, 0.056f, 1.90f), ref fix);
            ExpectBounds(DockPadNumber(1), new Vector3(-0.65f, 0.056f, 0.60f), new Vector3(0.65f, 0.056f, 1.90f), ref fix);
            ExpectBounds(DockFeet, new Vector3(-4.9985f, -0.15f, -2.4985f), new Vector3(4.9985f, 0f, 2.4985f), ref fix);
            ExpectBounds(DockPost, new Vector3(1.759f, 0f, 1.759f), new Vector3(2.495f, 3.49f, 2.495f), ref fix);
            ExpectBounds(DockPostUpper, new Vector3(1.759f, 0f, 1.759f), new Vector3(2.495f, 3.845f, 2.495f), ref fix);
            ExpectBounds(WallDock, new Vector3(-1.83f, 0.252f, 2.00f), new Vector3(1.83f, 3.21f, 2.62f), ref fix);
            ExpectBounds(WallDockMembrane, new Vector3(-1.498f, 0.302f, 2.399f), new Vector3(1.498f, 2.698f, 2.65f), ref fix);
            ExpectBounds(DockCollar, new Vector3(1.7834f, 3.262f, 1.7834f), new Vector3(2.497f, 3.503f, 2.497f), ref fix);
            ExpectBounds(DockShoulder, new Vector3(-0.405f, -0.6438f, -0.9618f), new Vector3(0.405f, 0.02f, 0.42f), ref fix);
            bool dockPost = _parts.ContainsKey(DockPost), dockPostUpper = _parts.ContainsKey(DockPostUpper);
            if (dockPost != dockPostUpper)
                fix += $"; only {(dockPost ? DockPost : DockPostUpper)} of the pair -- WARNING: the Dock Bay keeps MB_Post / MB_PostUpper at its corners until the kit has both";
            else if (dockPost)
                fix += "; the Dock Bay's corners: MB_DockPost / MB_DockPostUpper";
            // the Bubble Door's steps (detail pass delivery 1): side 0, from the threshold's edge (2.94 .. 2.95) out to
            // 4.20, down to the ground under the feet (-0.15), 1.40 wide; reported, as the code places its colliders by
            // those numbers
            if (_parts.TryGetValue(DoorSteps, out var steps) && TryBounds(steps, out var stepsBounds))
            {
                var lo = Vector3.Min(_fix * stepsBounds.min, _fix * stepsBounds.max);
                var hi = Vector3.Max(_fix * stepsBounds.min, _fix * stepsBounds.max);
                fix += $"; MB_DoorSteps spans {lo} .. {hi}";
                if (Mathf.Abs(hi.z - D.StepsFoot) > 0.15f || Mathf.Abs(lo.y - D.FeetBottom) > 0.10f || Mathf.Abs(lo.z - D.DoorThresholdOuter) > 0.10f ||
                    hi.x > D.StepsHalfWidth + 0.15f || lo.x < -D.StepsHalfWidth - 0.15f)
                    fix += $" -- WARNING: expected from z {D.DoorThresholdOuter:0.00} out to {D.StepsFoot:0.00}, down to y {D.FeetBottom:0.00}, x within +-{D.StepsHalfWidth + 0.15f:0.00} (the colliders' ramp and rails)";
            }
            // the joint saddles (delivery 2): on side 0 (+Z) at the cell face, L at the +x end, R at the -x end
            foreach (var saddle in new[] { JointSaddleL, JointSaddleR })
            {
                if (!_parts.TryGetValue(saddle, out var part) || !TryBounds(part, out var b))
                    continue;
                var c = _fix * b.center;
                fix += $"; {saddle} at {c}";
                bool right = saddle == JointSaddleR;
                if ((right ? c.x > -1.5f : c.x < 1.5f) || c.z < 1.8f)
                    fix += $" -- WARNING: expected at the {(right ? "-x" : "+x")} end of side 0 (+Z), by the paired posts (the corner {(right ? "s - 1" : "s")} test depends on it)";
            }
            // the kit's materials as the game shader took them (Nautilus: "cutout" in the name = alpha clip, "transparent"
            // = blended; a glow when the material had _EMISSION on), by name
            _loadStep = "reading the materials";
            var kinds = new SortedDictionary<string, string>();
            foreach (var material in copies.Values)
            {
                var name = material.name.Replace(" (habitat kit)", "").Replace(" (Instance)", "");
                if (kinds.ContainsKey(name))
                    continue;
                var kind = material.IsKeywordEnabled("MARMO_ALPHA_CLIP") ? "cutout" : material.renderQueue >= 3000 ? "transparent" : "opaque";
                if (material.IsKeywordEnabled("MARMO_EMISSION"))
                    kind += ", glow";
                if (material.HasProperty("_MainTex") && material.mainTextureScale != Vector2.one)
                    kind += $", tiling {material.mainTextureScale}";
                kinds[name] = kind;
            }
            fix += $"; materials ({copies.Count} copies): {string.Join(", ", kinds.Select(p => $"{p.Key} ({p.Value})").ToArray())}";
            // which kit version's ceiling fixtures and stairs are in the bundle: the meshes are not readable (no Read/Write
            // on the FBX), so the version is told by the triangle counts the modeller lists (index counts are readable);
            // a count that cannot be read keeps today's kit (delivery 2)
            // Detail fix 2: the kit that brought MB_StairsLining is the one with the troffers at the quadrant centres
            // (MB_Roof 1,292 triangles in the modeller's count), so the lining's presence decides first and the counts
            // only tell the kits before it apart (a count Unity reads differently can then never move this kit's lamps)
            _loadStep = "the fixtures and the stairs";
            int roofTris = KitTriangles(Roof), stairsTris = KitTriangles(Stairs);
            if (_parts.ContainsKey(StairsLining))
            {
                _fixturesAtEdges = false;
                _fixtureOffset = D.HatchOffset;
            }
            else if (roofTris == Delivery1RoofTriangles)
            {
                _fixturesAtEdges = false;
                _fixtureOffset = 1.12f;
            }
            else if (roofTris == Delivery2RoofTriangles || roofTris < 0)
            {
                _fixturesAtEdges = true;
                _fixtureOffset = 1.10f;
            }
            else
            {
                _fixturesAtEdges = false;
                _fixtureOffset = D.HatchOffset;
            }
            // the kit's fixture empties, when it has them, say where the fixtures are outright (above is the fallback)
            string fixtures = FixtureMarkers();
            // the stairs are the LINED ones only when the kit has the MB_StairsLining part (review fix R1: the plain boxes
            // and every kit before the fix pass are today's unlined stairs, so stairs already built never change under a
            // player). A triangle count is NOT used to tell: Unity's importer may count a few triangles differently
            // from the modeller, and a wrong "lined" would put invisible walls on unlined art (re-check N1).
            string lining;
            if (_parts.ContainsKey(StairsLining))
            {
                _stairsLined = true;
                lining = "lined (the kit has MB_StairsLining)";
            }
            else
            {
                _stairsLined = false;
                lining = _parts.ContainsKey(Stairs) ? $"not lined (MB_Stairs {stairsTris} triangles, no MB_StairsLining)" : "not lined (plain boxes)";
            }
            fix += (_fixtureSpots != null ? $"; ceiling fixtures {fixtures}" :
                $"; MB_Roof {roofTris} triangles{(_parts.ContainsKey(StairsLining) ? " (kit with MB_StairsLining)" : "")}: ceiling fixtures {(_fixturesAtEdges ? "at the edge midpoints" : "at the quadrant centres")}, {_fixtureOffset:0.00} out{fixtures}") +
                $"; stairs {lining}";
            _loadStep = "the kit line";
            KitState =$"{KitName} (revision 3 cut) found: {Table.Length - missing.Count} of {Table.Length} table parts" +
                (missing.Count > 0 ? $"; MISSING (plain boxes, or nothing for the parts drawn from the kit only): {string.Join(", ", missing.ToArray())}" : "") +
                (proposed.Count > 0 ? $"; one-piece parts present: {string.Join(", ", proposed.ToArray())}" : "") +
                $"; optional and stage 4 parts present: {(optional.Count > 0 ? string.Join(", ", optional.ToArray()) : "none")}" +
                (plain4.Count > 0 ? $"; stage 4 to 6 parts drawn as plain boxes: {string.Join(", ", plain4.ToArray())}" : "") + $". {fix}";
            ModularBaseSystem.Log("kit: " + KitState);
        }

        // The fixture empties MB_Fixture_0 .. 3 (kit last pass): their module-space positions by quadrant into
        // _fixtureSpots when all four are there, one per quadrant; returns what the log says about them ("" when the kit
        // has none). Only a transform is read: an empty imports as a bare GameObject, which no part list names.
        private static string FixtureMarkers()
        {
            _fixtureSpots = null;
            var spots = new Vector3[4];
            var taken = new bool[4];
            int found = 0;
            var problems = new List<string>();
            for (int i = 0; i < 4; i++)
            {
                var t = FindDeep(_kit.transform, FixtureMarker + i);
                if (t == null)
                    continue;
                var p = _fix * (Vector3)KitLocal(t).GetColumn(3);
                int q = D.QuadrantOf(p);
                if (taken[q])
                {
                    problems.Add($"{t.name} at {p} is in quadrant {q} again");
                    continue;
                }
                if (p.y < D.Ceiling - 0.3f || p.y > D.Ceiling + 0.1f || Mathf.Abs(p.x) > D.WallInner || Mathf.Abs(p.z) > D.WallInner)
                    problems.Add($"{t.name} at {p} is not at the ceiling inside the room");
                taken[q] = true;
                spots[q] = p;
                found++;
            }
            if (found == 0 && problems.Count == 0)
                return "";
            if (found == 4)
            {
                _fixtureSpots = spots;
                _fixturesAtEdges = false;
                _fixtureOffset = (Mathf.Abs(spots[0].x) + Mathf.Abs(spots[0].z)) / 2f;
            }
            string where = string.Join(", ", Enumerable.Range(0, 4).Where(q => taken[q]).Select(q => $"quadrant {q} {spots[q]}").ToArray());
            return found == 4
                ? $"from the kit's {FixtureMarker}0..3 empties: {where}" + (problems.Count > 0 ? $" -- WARNING: {string.Join("; ", problems.ToArray())}" : "")
                : $" -- WARNING: only {found} of the 4 {FixtureMarker}0..3 empties ({where}{(problems.Count > 0 ? "; " + string.Join("; ", problems.ToArray()) : "")}): the lamps keep the fallback";
        }

        // the triangles of a kit part's meshes, from the sub-meshes' index counts (readable without Read/Write); -1 when
        // the part is not in the kit or the counts cannot be read
        private static int KitTriangles(string part)
        {
            if (!_parts.TryGetValue(part, out var go))
                return -1;
            try
            {
                long n = 0;
                foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = filter.sharedMesh;
                    if (mesh == null)
                        continue;
                    for (int i = 0; i < mesh.subMeshCount; i++)
                        n += mesh.GetIndexCount(i) / 3;
                }
                return n > 0 ? (int)n : -1;   // review fix R3: a zero never picks the "other kit" paths
            }
            catch (System.Exception)
            {
                return -1;
            }
        }

        // a WARNING appended to the kit line when a part's bounds (module space, after the kit turn) are off what the
        // modeller stated by more than about 3 cm on each axis (5 cm as a distance per corner)
        private static void ExpectBounds(string name, Vector3 min, Vector3 max, ref string fix)
        {
            if (!_parts.TryGetValue(name, out var part) || !TryBounds(part, out var b))
                return;
            var p0 = _fix * b.min;
            var p1 = _fix * b.max;
            var lo = Vector3.Min(p0, p1);
            var hi = Vector3.Max(p0, p1);
            if (Vector3.Distance(lo, min) > 0.03f * 1.75f || Vector3.Distance(hi, max) > 0.03f * 1.75f)
                fix += $"; {name} spans {lo} .. {hi} -- WARNING: expected {min} .. {max}";
        }

        // a part's transform in kit-root (= module) space
        private static Matrix4x4 KitLocal(Transform part) => _kit.transform.worldToLocalMatrix * part.localToWorldMatrix;

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name)
                    return t;
            return null;
        }

        // the part's mesh bounds in kit (= module) space, from the meshes (renderer bounds are empty while inactive)
        private static bool TryBounds(GameObject part, out Bounds bounds) => MeshBounds(part.transform, _kit.transform.worldToLocalMatrix, out bounds);

        // the meshes under root, in the space that "toSpace" maps world to
        public static bool MeshBounds(Transform root, Matrix4x4 toSpace, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                    continue;
                var b = filter.sharedMesh.bounds;
                var m = toSpace * filter.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    if (!any)
                    {
                        bounds = new Bounds(p, Vector3.zero);
                        any = true;
                    }
                    else
                        bounds.Encapsulate(p);
                }
            }
            return any;
        }

        public static bool HasArt(string part)
        {
            if (PlainOnly)
                return false;
            LoadKit();
            return _parts.ContainsKey(part);
        }

        // The prefab safety net (ModularBaseSystem.GetGameObject): while a prefab is built again after its build with
        // the kit's art threw, every part is a plain box (HasArt, KitInUse and Create see no kit; the kit is not even
        // looked at). The kit's layout facts (SegmentAxis, the fixtures, StairsLined) stay as they are: the runtime
        // reads them too, and the plain parts follow the same layout. Only for the one build inside PlainBuild.
        public static bool PlainOnly { get; private set; }

        public static T PlainBuild<T>(System.Func<T> build)
        {
            bool was = PlainOnly;
            PlainOnly = true;
            try
            {
                return build();
            }
            finally
            {
                PlainOnly = was;
            }
        }

        // the Dock Bay's own corner posts, as a pair (OptionalDock)
        public static bool DockPosts => HasArt(DockPost) && HasArt(DockPostUpper);

        // The Dock Bay roof slab's top (bay frame) for its collider: the kit's MB_DockRoof top less its rails
        // (Dims.DockRoofRails: v1 7.02, fix pass 7.08), else the plain slab's BayHeight + 0.02. Follows HasArt, so a
        // plain-built bay gets the plain top.
        public static float DockRoofTop
        {
            get
            {
                float plain = D.BayHeight + 0.02f;
                if (!HasArt(DockRoof) || !TryBounds(_parts[DockRoof], out var b))
                    return plain;
                return Mathf.Max(plain, Mathf.Max((_fix * b.min).y, (_fix * b.max).y) - D.DockRoofRails);
            }
        }

        // The top of the bay's upper corner posts (bay frame, the post standing on Storey): the kit's MB_DockPostUpper
        // when the bay uses the dock posts (fix pass: its dome at 7.345), else BayHeight as deployed. Never under
        // BayHeight.
        public static float DockPostTop
        {
            get
            {
                if (!DockPosts || !TryBounds(_parts[DockPostUpper], out var b))
                    return D.BayHeight;
                return Mathf.Max(D.BayHeight, D.Storey + Mathf.Max((_fix * b.min).y, (_fix * b.max).y));
            }
        }

        // How far the kit's MB_DockClamp reaches under its pivot (its jaw tips, art review (b)); 0 without the art.
        // Measured once.
        private static float _dockClampDrop = -1f;

        public static float DockClampDrop
        {
            get
            {
                if (_dockClampDrop >= 0f)
                    return _dockClampDrop;
                LoadKit();
                float drop = 0f;
                if (_parts.TryGetValue(DockClamp, out var part) && TryBounds(part, out var b))
                    drop = Mathf.Max(0f, -Mathf.Min((_fix * b.min).y, (_fix * b.max).y));
                return _dockClampDrop = drop;
            }
        }

        // The kit's MB_DockClamp box in its pivot frame (the claw's click box); false without the art.
        public static bool DockClampBounds(out Bounds bounds)
        {
            bounds = default;
            LoadKit();
            if (!_parts.TryGetValue(DockClamp, out var part) || !TryBounds(part, out var b))
                return false;
            bounds.SetMinMax(Vector3.Min(_fix * b.min, _fix * b.max), Vector3.Max(_fix * b.min, _fix * b.max));
            return true;
        }

        // How far the Dock Membrane's dome stands out of its plane (D.Membrane), at rest: the kit's MB_WallDockMembrane
        // as measured (v1 0.12; the review asks 0.25 .. 0.30), else the plain dome's D.MembraneBulge. Measured once.
        private static float _dockMembraneDepth = -1f;

        public static float DockMembraneDepth
        {
            get
            {
                if (_dockMembraneDepth >= 0f)
                    return _dockMembraneDepth;
                LoadKit();
                float depth = D.MembraneBulge;
                if (_parts.TryGetValue(WallDockMembrane, out var part) && TryBounds(part, out var b))
                    depth = Mathf.Max(0f, Mathf.Max((_fix * b.min).z, (_fix * b.max).z) - D.Membrane);
                return _dockMembraneDepth = depth;
            }
        }

        public static bool KitInUse
        {
            get
            {
                if (PlainOnly)
                    return false;
                LoadKit();
                return _parts.Count > 0;
            }
        }

        // ---------------------------------------------------------------- making a part

        // A holder named after the part (and turn) under parent, turned by "turn" quarter turns (-1: none); inside it
        // the art or the plain model, both in the part's own frame (side 0, corner 0, quadrant 0, or the segment frame).
        public static GameObject Create(string part, Transform parent, int turn, out bool art)
        {
            if (!PlainOnly)
                LoadKit();
            var holder = new GameObject(turn >= 0 ? $"{part}_{turn}" : part);
            holder.transform.SetParent(parent, false);
            holder.transform.localRotation = turn >= 0 ? D.SideRotation(turn) : Quaternion.identity;
            var content = holder.transform;
            var pivotAt = part == WallDoorMembrane ? MembranePivot : part == WallDockMembrane ? PanelController.MembranePivot(PanelKind.DockMembrane) : Vector3.zero;
            if (part == WallDoorMembrane || part == WallDockMembrane)
            {
                // the membrane pulses about the middle of the doorway
                var pivot = new GameObject("Pivot").transform;
                pivot.SetParent(holder.transform, false);
                pivot.localPosition = pivotAt;
                content = pivot;
            }

            GameObject source = null;
            art = !PlainOnly && _parts.TryGetValue(part, out source);
            if (art)
            {
                var copy = Object.Instantiate(source);
                copy.name = part;
                var t = copy.transform;
                t.SetParent(content, false);
                var m = KitLocal(source.transform);
                t.localPosition = _fix * (Vector3)m.GetColumn(3) - (content != holder.transform ? pivotAt : Vector3.zero);
                t.localRotation = _fix * m.rotation;
                t.localScale = m.lossyScale;
                copy.SetActive(true);
            }
            else
            {
                Placeholder(part, content);
            }
            return holder;
        }

        // The plain model of a stairs layout's boxes of one part (StairsLayout.PartStairs or PartGuard), in the stairs
        // frame, under "into".
        public static void PlainStairs(StairsLayout layout, string part, Transform into)
        {
            var mesh = new KitMesh();
            foreach (var box in layout.Boxes)
            {
                if (box.Part != part)
                    continue;
                var material = box.Colour == D.Navy ? Navy() : box.Colour == D.OffWhite ? White() : Walkway();
                // KitMesh turns about the origin: the centre is given turned back
                mesh.Box(material, Quaternion.Inverse(box.Rotation) * box.Centre, box.Size, box.Rotation);
            }
            mesh.Build(into, part == StairsLayout.PartGuard ? StairsGuard : Stairs);
        }

        // the plain models, in the part's own frame (Unity axes; the table's -y side is +Z here)
        private static void Placeholder(string part, Transform into)
        {
            var mesh = new KitMesh();
            const float joint = D.Half;                       // the cell face
            float postSize = D.Half - D.Post, postMid = (D.Post + D.Half) / 2f;
            float span = 2f * D.Post, beamDepth = D.BeamOuter - D.WallInner, beamMid = (D.BeamOuter + D.WallInner) / 2f;
            switch (part)
            {
                case Post:
                    mesh.Box(Navy(), new Vector3(postMid, D.Storey / 2f, postMid), new Vector3(postSize, D.Storey, postSize));
                    break;
                case PostStub:
                    StubLow(mesh, postMid, postSize);
                    StubHigh(mesh, postMid, postSize);
                    break;
                case PostStubLow:
                    StubLow(mesh, postMid, postSize);
                    break;
                case PostStubHigh:
                    StubHigh(mesh, postMid, postSize);
                    break;
                case Feet:
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                            mesh.Box(Navy(), new Vector3(sx * 2.15f, D.FeetBottom / 2f, sz * 2.15f), new Vector3(0.60f, -D.FeetBottom, 0.60f));
                    break;
                case SideFrame:
                    // top beam (room face from 3.06), the straight band 2.73 .. 3.06 out to 2.50, the bottom beam 0 .. 0.30
                    mesh.Box(Navy(), new Vector3(0f, (D.BeamBottom + D.RoofTop) / 2f, beamMid), new Vector3(span, D.RoofTop - D.BeamBottom, beamDepth));
                    mesh.Box(Orange(), new Vector3(0f, (D.BandBottom + D.BeamBottom) / 2f, (D.WallOuter + joint) / 2f), new Vector3(span, D.BeamBottom - D.BandBottom, joint - D.WallOuter));
                    mesh.Box(Navy(), new Vector3(0f, D.FloorTop / 2f, beamMid), new Vector3(span, D.FloorTop, beamDepth));
                    break;
                case SideJoint:
                    JointLow(mesh, span);
                    JointHigh(mesh, span);
                    break;
                case SideJointLow:
                    JointLow(mesh, span);
                    break;
                case SideJointHigh:
                    JointHigh(mesh, span);
                    break;
                case WallSolid:
                    WallSlab(mesh, -D.Post, D.Post, D.FloorTop, D.BeamBottom);
                    BandV(mesh, D.BandV);
                    break;
                case WallWindow:
                    WallAround(mesh, D.WindowHalfWidth, D.WindowBottom, D.WindowTop);
                    // a navy rim round the opening, proud of the wall on the outside
                    Rim(mesh, D.WindowHalfWidth, D.WindowBottom, D.WindowTop, D.WallOuter, D.WallOuter + 0.15f, 0.10f, true);
                    BandV(mesh, D.BandV);
                    break;
                case WallWindowGlass:
                    mesh.Box(Glass(), new Vector3(0f, (D.WindowBottom + D.WindowTop) / 2f, D.WallOuter + 0.02f),
                        new Vector3(2f * D.WindowHalfWidth, D.WindowTop - D.WindowBottom, 0.04f));
                    break;
                case WallDoor:
                    WallAround(mesh, D.DoorHalfWidth, D.DoorBottom, D.DoorTop);
                    // the collar round the doorway and the threshold step outside (from the bottom beam's face on)
                    Rim(mesh, D.DoorHalfWidth, D.DoorBottom, D.DoorTop, D.WallOuter, D.DoorCollarOuter, 0.20f, false);
                    mesh.Box(Navy(), new Vector3(0f, (PanelPrefab.ThresholdBottom + D.FloorTop) / 2f, (D.BeamOuter + D.DoorThresholdOuter) / 2f),
                        new Vector3(2f * D.DoorHalfWidth + 0.4f, D.FloorTop - PanelPrefab.ThresholdBottom, D.DoorThresholdOuter - D.BeamOuter));
                    BandV(mesh, 2.65f);
                    break;
                case WallDoorMembrane:
                    // edge on the membrane plane, bulging 0.12 outward (as the art will)
                    mesh.Dome(Teal(), 2f * D.DoorHalfWidth, D.DoorTop - D.DoorBottom, D.MembraneBulge, 10);
                    break;
                case WallConnection:
                {
                    // the Arch on one module: the opening (+-1.5, 0.30 .. 2.70) lined by a sleeve from the inner face
                    // to the cell face; the wall beside and above it, the sleeve and the floor strip never overlap
                    float hw = D.ConnectionHalfWidth, t = 0.10f, top = D.ConnectionTop;
                    WallSlab(mesh, -D.Post, -hw - t, D.FloorTop, D.BeamBottom);
                    WallSlab(mesh, hw + t, D.Post, D.FloorTop, D.BeamBottom);
                    WallSlab(mesh, -hw - t, hw + t, top + t, D.BeamBottom);
                    float zc = (D.WallInner + joint) / 2f, zs = joint - D.WallInner;
                    mesh.Box(Navy(), new Vector3(-hw - t / 2f, (D.FloorTop + top) / 2f, zc), new Vector3(t, top - D.FloorTop, zs));
                    mesh.Box(Navy(), new Vector3(hw + t / 2f, (D.FloorTop + top) / 2f, zc), new Vector3(t, top - D.FloorTop, zs));
                    mesh.Box(Navy(), new Vector3(0f, top + t / 2f, zc), new Vector3(2f * hw + 2f * t, t, zs));
                    // the floor between the bottom beam's face (2.48) and the cell face
                    mesh.Box(Walkway(), new Vector3(0f, D.FloorTop / 2f, (D.BeamOuter + joint) / 2f), new Vector3(2f * hw, D.FloorTop, joint - D.BeamOuter));
                    break;
                }
                case Floor:
                    mesh.Box(Walkway(), new Vector3(0f, D.FloorTop / 2f, 0f), new Vector3(2f * D.WallInner, D.FloorTop, 2f * D.WallInner));
                    break;
                case Roof:
                    CeilingBox(mesh, -D.WallInner, D.WallInner, -D.WallInner, D.WallInner);
                    break;
                case FloorHatch:
                    AroundHole(mesh, (x0, x1, z0, z1) => mesh.Box(Walkway(), new Vector3((x0 + x1) / 2f, D.FloorTop / 2f, (z0 + z1) / 2f), new Vector3(x1 - x0, D.FloorTop, z1 - z0)));
                    break;
                case RoofHatch:
                    // modelled in the LOWER module's space (the piece draws it 3.5 m down)
                    AroundHole(mesh, (x0, x1, z0, z1) => CeilingBox(mesh, x0, x1, z0, z1));
                    break;
                case Ladder:
                {
                    // two rails and rungs on the opening's edge towards the module's middle, from the lower floor up
                    var c = D.HatchCentre0;
                    float x = c.x + D.HatchHalf - 0.05f, y0 = D.FloorTop - D.Storey, y1 = D.FloorTop;
                    foreach (float dz in new[] { -0.25f, 0.25f })
                        mesh.Box(Navy(), new Vector3(x, (y0 + y1) / 2f, c.z + dz), new Vector3(0.05f, y1 - y0, 0.05f));
                    for (float y = y0 + 0.30f; y < y1 - 0.1f; y += 0.30f)
                        mesh.Box(White(), new Vector3(x, y, c.z), new Vector3(0.04f, 0.04f, 0.45f));
                    break;
                }
                case InnerWall:
                    SegmentBox(mesh, White(), D.InnerStart, D.InnerEnd, D.FloorTop, D.Ceiling, D.InnerHalfThick);
                    break;
                case InnerDoor:
                    SegmentBox(mesh, White(), D.InnerStart, D.InnerDoorFrom, D.FloorTop, D.Ceiling, D.InnerHalfThick);
                    SegmentBox(mesh, White(), D.InnerDoorTo, D.InnerEnd, D.FloorTop, D.Ceiling, D.InnerHalfThick);
                    SegmentBox(mesh, White(), D.InnerDoorFrom, D.InnerDoorTo, D.InnerDoorTop, D.Ceiling, D.InnerHalfThick);
                    break;
                case InnerDoorLeafL:
                    SegmentBox(mesh, Leaf(), D.InnerDoorFrom, D.InnerDoorMiddle, D.FloorTop, D.InnerDoorTop, 0.03f);
                    break;
                case InnerDoorLeafR:
                    SegmentBox(mesh, Leaf(), D.InnerDoorMiddle, D.InnerDoorTo, D.FloorTop, D.InnerDoorTop, 0.03f);
                    break;
                case InnerTail:
                    SegmentBox(mesh, White(), D.InnerEnd, D.TailEnd, D.FloorTop, D.Ceiling, D.InnerHalfThick);
                    break;
                case InnerPost:
                    mesh.Box(Navy(), new Vector3(0f, (D.FloorTop + D.Ceiling) / 2f, 0f), new Vector3(2f * D.InnerPostRadius, D.Ceiling - D.FloorTop, 2f * D.InnerPostRadius));
                    break;
                case OpenFloorEdge:
                    // no plain model: the plain joint and stub boxes are closed at the cell face already
                    break;
                case OpenFloorTrim:
                    // the opened slab's edge on a walled side, 4 cm inside the inner wall face, -0.29 .. 0.30 (upper
                    // module; kit 3.1: it stands on the lower wall's cove ledge at 3.21 instead of crossing it)
                    mesh.Box(Navy(), new Vector3(0f, (D.ShaftBottom + 0.01f + D.FloorTop) / 2f, D.WallInner - 0.02f), new Vector3(2f * D.Post, D.FloorTop - D.ShaftBottom - 0.01f, 0.04f));
                    break;
                // stage 4 (stage4-report.md): quadrant 0 / side 0 / the segment frame, as the kit is to model them
                case FloorQuarter:
                    mesh.Box(Walkway(), new Vector3(-D.WallInner / 2f, D.FloorTop / 2f, -D.WallInner / 2f), new Vector3(D.WallInner, D.FloorTop, D.WallInner));
                    break;
                case RoofQuarter:
                    CeilingBox(mesh, -D.WallInner, 0f, -D.WallInner, 0f);
                    break;
                case FloorCut:
                    // the cap on a cut slab edge: quadrant 0's +X edge (x 0, z -2.2 .. 0), both slabs' depth, facing -X
                    mesh.Box(Navy(), new Vector3(-0.015f, 0f, -D.WallInner / 2f), new Vector3(0.03f, 2f * D.FloorTop, D.WallInner));
                    break;
                case OpenFloorTrimHalf:
                    mesh.Box(Navy(), new Vector3(D.Post / 2f, (D.ShaftBottom + 0.01f + D.FloorTop) / 2f, D.WallInner - 0.02f), new Vector3(D.Post, D.FloorTop - D.ShaftBottom - 0.01f, 0.04f));
                    break;
                case Railing:
                {
                    // top rail, a middle rail and a kick plate between the posts, along the segment
                    float y = D.FloorTop, h = D.RailingHeight, a = 0.06f, b = D.Half - 0.06f;
                    SegmentBox(mesh, Navy(), a, b, y + h - 0.06f, y + h, 0.035f);
                    SegmentBox(mesh, White(), a, b, y + h / 2f - 0.03f, y + h / 2f + 0.03f, 0.02f);
                    SegmentBox(mesh, Navy(), a, b, y + 0.02f, y + 0.14f, 0.015f);
                    break;
                }
                case RailingPost:
                    mesh.Box(Navy(), new Vector3(0f, D.FloorTop + (D.RailingHeight + 0.04f) / 2f, 0f), new Vector3(0.10f, D.RailingHeight + 0.04f, 0.10f));
                    break;
                case Stairs:
                case StairsGuard:
                case StairsLining:
                case DoorSteps:
                    // drawn in the stairs frame from StairsLayout (FittingPrefab, PanelPrefab.BuildSteps), never as a
                    // module-space part
                    break;
                // stage 5 (stage5-report.md): the Dock Membrane's wall (side 0, module origin) and the bay's parts
                case WallDock:
                    WallAround(mesh, D.DockHalfWidth, D.DockBottom, D.DockTop);
                    Rim(mesh, D.DockHalfWidth, D.DockBottom, D.DockTop, D.WallOuter, D.DoorCollarOuter, 0.20f, false);
                    break;
                case WallDockMembrane:
                    mesh.Dome(Teal(), 2f * D.DockHalfWidth, D.DockTop - D.DockBottom, D.MembraneBulge, 12);
                    break;
                case DockBeams:
                {
                    // bay frame: the long beams front and back and the short ones at the ends, between the corner posts,
                    // under the roof; an orange band on the front beam
                    float y0 = D.BayBeamBottom, y1 = D.BayRoofBottom, yc = (y0 + y1) / 2f, ys = y1 - y0;
                    float d = 0.40f, z = D.BayHalfDepth - d / 2f, x = D.BayHalfLength - d / 2f;
                    mesh.Box(Navy(), new Vector3(0f, yc, z), new Vector3(2f * D.BayPostX, ys, d));
                    mesh.Box(Navy(), new Vector3(0f, yc, -z), new Vector3(2f * D.BayPostX, ys, d));
                    mesh.Box(Navy(), new Vector3(x, yc, 0f), new Vector3(d, ys, 2f * D.BayPostZ));
                    mesh.Box(Navy(), new Vector3(-x, yc, 0f), new Vector3(d, ys, 2f * D.BayPostZ));
                    mesh.Box(Orange(), new Vector3(0f, yc, D.BayHalfDepth + 0.01f), new Vector3(2f * D.BayPostX - 0.2f, 0.18f, 0.02f));
                    break;
                }
                case DockRoof:
                {
                    // bay frame: white underside, navy top a little over the posts' tops (no shared face plane)
                    float x = D.BayHalfLength, z = D.BayHalfDepth;
                    mesh.Box(White(), new Vector3(0f, D.BayRoofBottom + 0.005f, 0f), new Vector3(2f * x - 0.02f, 0.01f, 2f * z - 0.02f));
                    mesh.Box(Navy(), new Vector3(0f, (D.BayRoofBottom + 0.01f + D.BayHeight + 0.02f) / 2f, 0f), new Vector3(2f * x + 0.04f, D.BayHeight + 0.02f - D.BayRoofBottom - 0.01f, 2f * z + 0.04f));
                    break;
                }
                case DockPad:
                {
                    // slot frame (origin the slot's centre at the bay origin's height): the pad on the ground, its
                    // edge marked orange
                    float h = D.BayPadHalf, y0 = D.BayPadTop - D.BayPadThick, y1 = D.BayPadTop;
                    mesh.Box(Walkway(), new Vector3(0f, (y0 + y1) / 2f, 0f), new Vector3(2f * h, y1 - y0, 2f * h));
                    float t = 0.12f, e = h - t / 2f;
                    mesh.Box(Orange(), new Vector3(0f, y1 + 0.005f, e), new Vector3(2f * h, 0.01f, t));
                    mesh.Box(Orange(), new Vector3(0f, y1 + 0.005f, -e), new Vector3(2f * h, 0.01f, t));
                    mesh.Box(Orange(), new Vector3(e, y1 + 0.005f, 0f), new Vector3(t, 0.01f, 2f * h - 2f * t));
                    mesh.Box(Orange(), new Vector3(-e, y1 + 0.005f, 0f), new Vector3(t, 0.01f, 2f * h - 2f * t));
                    break;
                }
                case DockCarriage:
                    // slot frame: the rail under the roof that the arm runs along (front to back); 1.2 m wide, so the arm
                    // also hangs from it over a wide vehicle parked towards the bay's middle (up to 0.48 m off the slot centre)
                    mesh.Box(Navy(), new Vector3(0f, (D.BayCarriageBottom + D.BayRoofBottom) / 2f, 0f), new Vector3(1.20f, D.BayRoofBottom - D.BayCarriageBottom, 3.60f));
                    break;
                case DockArm:
                    // pivot at its top (on the carriage's underside): 1 m down; the code scales it to the length it needs
                    mesh.Box(White(), new Vector3(0f, -0.5f, 0f), new Vector3(0.30f, 1.0f, 0.30f));
                    break;
                case DockClamp:
                    // pivot at its top centre: the plate that sits on the vehicle's roof, with orange grip pads under it
                    mesh.Box(Navy(), new Vector3(0f, -D.ClampHeadThick / 2f + 0.01f, 0f), new Vector3(1.40f, D.ClampHeadThick - 0.02f, 1.80f));
                    mesh.Box(Orange(), new Vector3(0.45f, -D.ClampHeadThick + 0.005f, 0f), new Vector3(0.30f, 0.01f, 1.60f));
                    mesh.Box(Orange(), new Vector3(-0.45f, -D.ClampHeadThick + 0.005f, 0f), new Vector3(0.30f, 0.01f, 1.60f));
                    break;
                // stage 7 (stage7-report.md): the Exterior Stairs' units (stairs frame) and the Roof Hatch's collar and
                // ladder (module frame, quadrant 0)
                case StairsTop:
                case StairsStep:
                case StairsLanding:
                case StairsFoot:
                    ExteriorStairsPrefab.Plain(part, mesh);
                    break;
                case RoofHatchCollar:
                {
                    // a sleeve lining the opening from the ceiling up, the collar ring round it standing over the roof,
                    // the closed lid on it with an orange grip
                    var c = D.HatchCentre0;
                    float inner = D.HatchHalf - 0.05f, ring = D.HatchHalf + 0.15f, y0 = 3.137f, top = 3.70f, lid = 3.755f;
                    for (int e = 0; e < 4; e++)
                    {
                        // the even edges run the whole width, the odd ones fit between them (no overlap, no shared face)
                        var r = D.SideRotation(e);
                        bool full = e % 2 == 0;
                        mesh.Box(Navy(), Quaternion.Inverse(r) * (c + r * new Vector3(0f, (y0 + top) / 2f, (inner + D.HatchHalf) / 2f)),
                            new Vector3(2f * (full ? D.HatchHalf : inner), top - y0, D.HatchHalf - inner), r);
                        mesh.Box(Navy(), Quaternion.Inverse(r) * (c + r * new Vector3(0f, (3.30f + top) / 2f, (D.HatchHalf + ring) / 2f)),
                            new Vector3(2f * (full ? ring : D.HatchHalf), top - 3.30f, ring - D.HatchHalf), r);
                    }
                    mesh.Box(White(), c + new Vector3(0f, (top + lid) / 2f, 0f), new Vector3(2f * ring - 0.10f, lid - top, 2f * ring - 0.10f));
                    mesh.Box(Orange(), c + new Vector3(0f, lid + 0.015f, 0f), new Vector3(0.40f, 0.03f, 0.06f));
                    break;
                }
                case RoofLadder:
                {
                    // MB_Ladder's rails and rungs, from the room's floor to under the closed lid
                    var c = D.HatchCentre0;
                    float x = c.x + D.HatchHalf - 0.05f, y0 = D.FloorTop, y1 = 3.30f;
                    foreach (float dz in new[] { -0.25f, 0.25f })
                        mesh.Box(Navy(), new Vector3(x, (y0 + y1) / 2f, c.z + dz), new Vector3(0.05f, y1 - y0, 0.05f));
                    for (float y = y0 + 0.30f; y < y1 - 0.1f; y += 0.30f)
                        mesh.Box(White(), new Vector3(x, y, c.z), new Vector3(0.04f, 0.04f, 0.45f));
                    break;
                }
                case StoreySeal:
                case StoreyCollar:
                case OpenFloorEdgeEndL:
                case OpenFloorEdgeEndR:
                case JointSaddleL:
                case JointSaddleR:
                    // never made as plain boxes (ModulePrefab draws them only from the kit): the plain beams and posts
                    // reach 3.50 and close the slot, the plain joint and stub boxes close the cell face
                    break;
            }
            mesh.Build(into, part);
        }

        // The stub's floor and ceiling patches cover the corner OUTSIDE the field (+-2.20): an L round the field's own
        // corner, which MB_Floor / MB_Roof already cover (a full square patch would share their face plane and z-fight).
        private static void StubLow(KitMesh mesh, float mid, float size) =>
            CornerL(mesh, (x0, x1, z0, z1) => mesh.Box(Walkway(), new Vector3((x0 + x1) / 2f, D.FloorTop / 2f, (z0 + z1) / 2f), new Vector3(x1 - x0, D.FloorTop, z1 - z0)));

        private static void StubHigh(KitMesh mesh, float mid, float size) => CornerL(mesh, (x0, x1, z0, z1) => CeilingBox(mesh, x0, x1, z0, z1));

        private static void CornerL(KitMesh mesh, System.Action<float, float, float, float> rect)
        {
            rect(D.WallInner, D.Half, D.Post, D.Half);
            rect(D.Post, D.WallInner, D.WallInner, D.Half);
        }

        private static void JointLow(KitMesh mesh, float span) =>
            mesh.Box(Walkway(), new Vector3(0f, D.FloorTop / 2f, (D.WallInner + D.Half) / 2f), new Vector3(span, D.FloorTop, D.Half - D.WallInner));

        private static void JointHigh(KitMesh mesh, float span)
        {
            float zc = (D.WallInner + D.Half) / 2f, zs = D.Half - D.WallInner;
            mesh.Box(White(), new Vector3(0f, D.Ceiling + 0.005f, zc), new Vector3(span, 0.01f, zs));
            mesh.Box(Navy(), new Vector3(0f, (D.Ceiling + 0.01f + D.RoofTop) / 2f, zc), new Vector3(span, D.RoofTop - D.Ceiling - 0.01f, zs));
        }

        // a flat ceiling (white, 1 cm) under a navy lid, over x0..x1, z0..z1
        private static void CeilingBox(KitMesh mesh, float x0, float x1, float z0, float z1)
        {
            float xc = (x0 + x1) / 2f, zc = (z0 + z1) / 2f, xs = x1 - x0, zs = z1 - z0;
            mesh.Box(White(), new Vector3(xc, D.Ceiling + 0.005f, zc), new Vector3(xs, 0.01f, zs));
            mesh.Box(Navy(), new Vector3(xc, (D.Ceiling + 0.01f + D.RoofTop) / 2f, zc), new Vector3(xs, D.RoofTop - D.Ceiling - 0.01f, zs));
        }

        // the field +-2.20 less the quadrant 0 opening, as four rectangles
        private static void AroundHole(KitMesh mesh, System.Action<float, float, float, float> rect)
        {
            float e = D.WallInner, hx0 = D.HatchCentre0.x - D.HatchHalf, hx1 = D.HatchCentre0.x + D.HatchHalf;
            float hz0 = D.HatchCentre0.z - D.HatchHalf, hz1 = D.HatchCentre0.z + D.HatchHalf;
            rect(-e, hx0, -e, e);
            rect(hx1, e, -e, e);
            rect(hx0, hx1, -e, hz0);
            rect(hx0, hx1, hz1, e);
        }

        // a box along the segment axis, from a to b (metres from the node), y0 .. y1, half thickness h
        private static void SegmentBox(KitMesh mesh, Material material, float a, float b, float y0, float y1, float h)
        {
            var turn = Quaternion.LookRotation(_segmentAxis);
            mesh.Box(material, new Vector3(0f, (y0 + y1) / 2f, (a + b) / 2f), new Vector3(2f * h, y1 - y0, b - a), turn);
        }

        private static void BandV(KitMesh mesh, float bottom) =>
            mesh.Box(Orange(), new Vector3(0f, (bottom + D.BandBottom) / 2f, (D.WallOuter + D.Half) / 2f), new Vector3(0.80f, D.BandBottom - bottom, D.Half - D.WallOuter));

        private static void WallSlab(KitMesh mesh, float x0, float x1, float y0, float y1)
        {
            if (x1 - x0 < 0.001f || y1 - y0 < 0.001f)
                return;
            mesh.Box(White(), new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, (D.WallInner + D.WallOuter) / 2f),
                new Vector3(x1 - x0, y1 - y0, D.WallOuter - D.WallInner));
        }

        // a wall slot with a rectangular opening (half width hw, from y0 to y1)
        private static void WallAround(KitMesh mesh, float hw, float y0, float y1)
        {
            WallSlab(mesh, -D.Post, -hw, D.FloorTop, D.BeamBottom);
            WallSlab(mesh, hw, D.Post, D.FloorTop, D.BeamBottom);
            WallSlab(mesh, -hw, hw, D.FloorTop, y0);
            WallSlab(mesh, -hw, hw, y1, D.BeamBottom);
        }

        private static void Rim(KitMesh mesh, float hw, float y0, float y1, float z0, float z1, float t, bool bottom)
        {
            float zc = (z0 + z1) / 2f, zs = z1 - z0;
            mesh.Box(Navy(), new Vector3(-hw - t / 2f, (y0 + y1) / 2f + (bottom ? 0f : t / 2f), zc), new Vector3(t, y1 - y0 + (bottom ? 2f * t : t), zs));
            mesh.Box(Navy(), new Vector3(hw + t / 2f, (y0 + y1) / 2f + (bottom ? 0f : t / 2f), zc), new Vector3(t, y1 - y0 + (bottom ? 2f * t : t), zs));
            mesh.Box(Navy(), new Vector3(0f, y1 + t / 2f, zc), new Vector3(2f * hw, t, zs));
            if (bottom)
                mesh.Box(Navy(), new Vector3(0f, y0 - t / 2f, zc), new Vector3(2f * hw, t, zs));
        }

        // ---------------------------------------------------------------- materials

        public static Material Navy() => _navy != null ? _navy : _navy = Opaque("MB_Navy", D.Navy);
        public static Material White() => _white != null ? _white : _white = Opaque("MB_OffWhite", D.OffWhite);
        public static Material Orange() => _orange != null ? _orange : _orange = Opaque("MB_Orange", D.Orange);
        public static Material Walkway() => _walkway != null ? _walkway : _walkway = Opaque("MB_Walkway", D.Walkway);
        public static Material Leaf() => _leaf != null ? _leaf : _leaf = Opaque("MB_DoorLeaf", new Color(0.55f, 0.62f, 0.70f));
        public static Material PlateMaterial() => _plate != null ? _plate : _plate = Opaque("MB_Plate", D.PlateColor, 1.5f);

        public static Material Glass()
        {
            if (_glass == null)
            {
                if (MaterialUtils.GlassMaterial != null)
                    _glass = new Material(MaterialUtils.GlassMaterial) { name = "MB_Glass" };
                else
                    _glass = Transparent("MB_Glass", new Color(0.65f, 0.85f, 1f, 0.22f));
            }
            return _glass;
        }

        public static Material Teal() => _teal != null ? _teal : _teal = Transparent("MB_Membrane", D.Teal);

        private static Material Opaque(string name, Color color, float glow = 1f)
        {
            var material = new Material(MaterialUtils.Shaders.MarmosetUBER) { name = name };
            MaterialUtils.ApplyUBERShader(material, 2f, 0.4f, glow, MaterialUtils.MaterialType.Opaque);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
            return material;
        }

        private static Material Transparent(string name, Color color)
        {
            var material = new Material(MaterialUtils.Shaders.MarmosetUBER) { name = name };
            MaterialUtils.ApplyUBERShader(material, 6f, 1f, 1f, MaterialUtils.MaterialType.Transparent);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
            return material;
        }
    }

    // Boxes, quads and a shallow dome, grouped by material into one mesh per material. Every face is single sided,
    // front towards its normal.
    public sealed class KitMesh
    {
        private sealed class Part
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<Vector2> U = new List<Vector2>();
            public readonly List<int> T = new List<int>();
        }

        private readonly Dictionary<Material, Part> _parts = new Dictionary<Material, Part>();

        private Part Get(Material material)
        {
            if (!_parts.TryGetValue(material, out var part))
                _parts[material] = part = new Part();
            return part;
        }

        public void Quad(Material material, Vector3 center, Vector3 normal, Vector3 up, float width, float height) =>
            Quad(material, center, normal, up, width, height, Quaternion.identity);

        public void Quad(Material material, Vector3 center, Vector3 normal, Vector3 up, float width, float height, Quaternion rotation)
        {
            var p = Get(material);
            var right = Vector3.Cross(up, -normal);
            var r = right * (width / 2f);
            var u = up * (height / 2f);
            int i = p.V.Count;
            p.V.Add(rotation * (center - r - u));
            p.V.Add(rotation * (center - r + u));
            p.V.Add(rotation * (center + r + u));
            p.V.Add(rotation * (center + r - u));
            var n = rotation * normal;
            for (int k = 0; k < 4; k++)
                p.N.Add(n);
            p.U.Add(new Vector2(0f, 0f));
            p.U.Add(new Vector2(0f, 1f));
            p.U.Add(new Vector2(1f, 1f));
            p.U.Add(new Vector2(1f, 0f));
            p.T.Add(i); p.T.Add(i + 1); p.T.Add(i + 2);
            p.T.Add(i); p.T.Add(i + 2); p.T.Add(i + 3);
        }

        public void Box(Material material, Vector3 c, Vector3 s) => Box(material, c, s, Quaternion.identity);

        public void Box(Material material, Vector3 c, Vector3 s, Quaternion rotation)
        {
            var e = s / 2f;
            Quad(material, c + new Vector3(e.x, 0f, 0f), Vector3.right, Vector3.up, s.z, s.y, rotation);
            Quad(material, c - new Vector3(e.x, 0f, 0f), Vector3.left, Vector3.up, s.z, s.y, rotation);
            Quad(material, c + new Vector3(0f, 0f, e.z), Vector3.forward, Vector3.up, s.x, s.y, rotation);
            Quad(material, c - new Vector3(0f, 0f, e.z), Vector3.back, Vector3.up, s.x, s.y, rotation);
            Quad(material, c + new Vector3(0f, e.y, 0f), Vector3.up, Vector3.forward, s.x, s.z, rotation);
            Quad(material, c - new Vector3(0f, e.y, 0f), Vector3.down, Vector3.forward, s.x, s.z, rotation);
        }

        // a w x h sheet in the XY plane around the origin, bulging up to "bulge" towards +Z, both faces
        public void Dome(Material material, float w, float h, float bulge, int steps)
        {
            var p = Get(material);
            int start = p.V.Count;
            for (int j = 0; j <= steps; j++)
                for (int i = 0; i <= steps; i++)
                {
                    float u = i / (float)steps, v = j / (float)steps;
                    float a = 2f * u - 1f, b = 2f * v - 1f;
                    p.V.Add(new Vector3(a * w / 2f, b * h / 2f, bulge * (1f - a * a) * (1f - b * b)));
                    p.N.Add(Vector3.forward);
                    p.U.Add(new Vector2(u, v));
                }
            int row = steps + 1;
            for (int j = 0; j < steps; j++)
                for (int i = 0; i < steps; i++)
                {
                    int a = start + j * row + i, b = a + 1, c = a + row, d = c + 1;
                    // front (towards +Z) and back
                    p.T.Add(a); p.T.Add(c); p.T.Add(d); p.T.Add(a); p.T.Add(d); p.T.Add(b);
                    p.T.Add(a); p.T.Add(d); p.T.Add(c); p.T.Add(a); p.T.Add(b); p.T.Add(d);
                }
        }

        public void Build(Transform parent, string name)
        {
            foreach (var pair in _parts)
            {
                var go = new GameObject(name + "_" + pair.Key.name);
                go.transform.SetParent(parent, false);
                var mesh = new Mesh { name = go.name };
                mesh.SetVertices(pair.Value.V);
                mesh.SetNormals(pair.Value.N);
                mesh.SetUVs(0, pair.Value.U);
                mesh.SetTriangles(pair.Value.T, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = pair.Key;
            }
        }
    }
}
#endif
