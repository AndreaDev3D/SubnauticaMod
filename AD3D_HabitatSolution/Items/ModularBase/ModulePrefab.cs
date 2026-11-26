#if SN
using Nautilus.Utility;
using System.Collections.Generic;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // The Habitat Module prefab, made in code.
    //
    //   Habitat_Module    PrefabIdentifier, TechTag, LargeWorldEntity(Global), Constructable, ConstructableBounds,
    //                     SkyApplier (every part), LiveMixin, BehaviourLOD, PowerRelay, SubRoot, ModuleController
    //     Model           Constructable.model: the revision 3 kit parts, each shown or hidden by what the habitat
    //                     decides (ModuleController.ApplyLayout): per corner a post or a stub (low and high halves),
    //                     per side the side frame, the open joint (low and high halves), the solid wall, the slab-edge
    //                     cap and its two ends, the storey seal; per corner the storey collar; feet, floor, roof; and
    //                     the control plates (the module's only colliders)
    //     BuildTarget     a trigger on the Useable layer covering the cell, live only while the module is unfinished,
    //                     so the builder can aim at it (also from inside the neighbour it is built against)
    //     Lights          a point light under each of the ceiling's four fixtures, on while the habitat has power
    //     PowerPool       HabitatPowerPool: the other modules' generators, as one inbound source of this relay
    //     InsideSpawn     RespawnPoint
    //   (at run time: WaterClip, and an unparented HabitatShell with every wall the player touches)
    // Furniture built inside lands under the root (SubRoot.modulesRoot), panels too.
    public static class ModulePrefab
    {
        // the ceiling plate in quadrant 2 (ModuleController.PlaceCeilingPlate turns it onto a closed ceiling quarter)
        public static readonly Vector3 CeilingPlatePosition = new Vector3(0.40f, D.Ceiling - 0.015f, 0.40f);
        public static readonly Quaternion CeilingPlateRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        // the inside plate on corner 2's column (-X/-Z), its room face towards +X, 3 cm proud (2 cm thick); stage 4 fix
        // pass B3: ModuleController.PlaceInsidePlate turns it onto another post corner when Stairs stand at corner 2
        public static readonly Vector3 InsidePlatePosition = new Vector3(-D.Post + 0.03f - 0.01f, 1.40f, -(D.Post + D.WallInner) / 2f);
        public static readonly Quaternion InsidePlateRotation = Quaternion.LookRotation(Vector3.right);
        // The ceiling's four light fixtures, by kit version (ModuleParts.FixturesAtEdges, FixtureOffset):
        //   quadrant centres (delivery 1, and the fix pass after delivery 2): fixture f is quadrant f's, at HatchCentre(f)
        //   pulled in to the offset (1.12, 1.25); a roof quarter carries it whole, the hatch roof has none in the
        //   hatch's quadrant (fix pass);
        //   edge midpoints (delivery 2): fixture f at SideDir[f] * 1.10 on the half line, running along that wall, a
        //   Louvre panel about 1.04 long (the Louvre faces of MB_Roof in the FBX: 3.137 .. 3.150); its two halves lie in
        //   the quadrants on either side of the half line (MB_RoofQuarter carries the halves on its edges).
        // A lamp hangs 0.30 under the ceiling, under the fixture's middle, or (edge layout) under the middle of its half
        // in quadrant "half" (ModuleController.PlaceLights).
        public const float FixtureHalfMiddle = 0.26f, LampDrop = 0.30f;
        // Kit last pass: with the kit's fixture empties (ModuleParts.FixtureSpots, by quadrant) fixture f is quadrant
        // f's and the lamp hangs LampDrop under its empty (the Louvre face).
        public static Vector3 FixturePosition(int fixture, int half)
        {
            var spots = ModuleParts.FixtureSpots;
            if (spots != null)
                return spots[fixture % 4] + Vector3.down * LampDrop;
            if (!ModuleParts.FixturesAtEdges)
                return D.HatchCentre(fixture % 4) * (ModuleParts.FixtureOffset / D.HatchOffset) + Vector3.up * (D.Ceiling - LampDrop);
            var dir = D.SideDir[fixture % 4];
            var p = dir * ModuleParts.FixtureOffset + Vector3.up * (D.Ceiling - LampDrop);
            if (half >= 0)
            {
                var c = D.HatchCentre(half % 4);
                var across = new Vector3(c.x, 0f, c.z) - Vector3.Dot(c, dir) * dir;   // the quadrant's side of the half line
                p += across.normalized * FixtureHalfMiddle;
            }
            return p;
        }

        // the two quadrants that hold fixture f's halves (edge layout; quadrant q touches sides q + 2 and q + 3), or its
        // own quadrant twice (quadrant layout)
        public static void FixtureQuadrants(int fixture, out int a, out int b)
        {
            if (!ModuleParts.FixturesAtEdges)
            {
                a = b = fixture % 4;
                return;
            }
            a = (fixture + 1) % 4;
            b = (fixture + 2) % 4;
        }

        private static GameObject _subDamageSoundsTemplate;
        private static GameObject _powerPreviewTemplate;
        private static LiveMixinData _liveData;

        public static GameObject Build(string classId, TechType techType)
        {
            var root = ModularBaseSystem.NewPrefabRoot(classId);   // inactive; destroyed if the build throws
            PrefabUtils.AddBasicComponents(root, classId, techType, LargeWorldEntity.CellLevel.Global);

            var model = Child(root.transform, "Model");
            var feet = ModuleParts.Create(ModuleParts.Feet, model, -1, out _);
            var floor = ModuleParts.Create(ModuleParts.Floor, model, -1, out _);
            var roof = ModuleParts.Create(ModuleParts.Roof, model, -1, out _);
            // the joint and the stub in two halves when the kit has them (the proposed MB_SideJointLow / High,
            // MB_PostStubLow / High), else the table's one part as the "low" half and no "high" one
            bool splitJoint = !ModuleParts.KitInUse || (ModuleParts.HasArt(ModuleParts.SideJointLow) && ModuleParts.HasArt(ModuleParts.SideJointHigh));
            bool splitStub = !ModuleParts.KitInUse || (ModuleParts.HasArt(ModuleParts.PostStubLow) && ModuleParts.HasArt(ModuleParts.PostStubHigh));
            var posts = new GameObject[4];
            var stubLow = new GameObject[4];
            var stubHigh = new GameObject[4];
            var frames = new GameObject[4];
            var jointLow = new GameObject[4];
            var jointHigh = new GameObject[4];
            var solid = new GameObject[4];
            var edges = new GameObject[4];
            // kit 3.1 parts "not in the table": drawn from the kit only (the plain boxes have no slot or opening there)
            var edgeEndL = new GameObject[4];
            var edgeEndR = new GameObject[4];
            var seals = new GameObject[4];
            var collars = new GameObject[4];
            // stage 4, optional: the post without its swelling foot, for a post standing on the post below
            // always four entries (null without the art): Unity turns a null array on a prefab into an EMPTY one when the
            // piece is instantiated, and an empty array then fails every index (it stopped the whole habitat update)
            bool hasPostUpper = ModuleParts.HasArt(ModuleParts.PostUpper);
            var postsUpper = new GameObject[4];
            // kit detail pass, delivery 2, optional: the saddles at an Open side's post ends (kit only, no collider)
            var saddleL = new GameObject[4];
            var saddleR = new GameObject[4];
            // kit last pass, optional: the sleeve round a post's storey joint (z 3.20 .. 3.80) where the ceiling beside
            // it is open (kit only, no collider)
            var sleeves = new GameObject[4];
            for (int i = 0; i < 4; i++)
            {
                sleeves[i] = ModuleParts.HasArt(ModuleParts.PostSleeve) ? ModuleParts.Create(ModuleParts.PostSleeve, model, i, out _) : null;
                if (sleeves[i] != null)
                    sleeves[i].SetActive(false);
                if (hasPostUpper)
                {
                    postsUpper[i] = ModuleParts.Create(ModuleParts.PostUpper, model, i, out _);
                    postsUpper[i].SetActive(false);
                }
                edgeEndL[i] = ModuleParts.HasArt(ModuleParts.OpenFloorEdgeEndL) ? ModuleParts.Create(ModuleParts.OpenFloorEdgeEndL, model, i, out _) : null;
                edgeEndR[i] = ModuleParts.HasArt(ModuleParts.OpenFloorEdgeEndR) ? ModuleParts.Create(ModuleParts.OpenFloorEdgeEndR, model, i, out _) : null;
                seals[i] = ModuleParts.HasArt(ModuleParts.StoreySeal) ? ModuleParts.Create(ModuleParts.StoreySeal, model, i, out _) : null;
                collars[i] = ModuleParts.HasArt(ModuleParts.StoreyCollar) ? ModuleParts.Create(ModuleParts.StoreyCollar, model, i, out _) : null;
                saddleL[i] = ModuleParts.HasArt(ModuleParts.JointSaddleL) ? ModuleParts.Create(ModuleParts.JointSaddleL, model, i, out _) : null;
                saddleR[i] = ModuleParts.HasArt(ModuleParts.JointSaddleR) ? ModuleParts.Create(ModuleParts.JointSaddleR, model, i, out _) : null;
                foreach (var go in new[] { edgeEndL[i], edgeEndR[i], seals[i], collars[i], saddleL[i], saddleR[i] })
                    if (go != null)
                        go.SetActive(false);
            }
            for (int i = 0; i < 4; i++)
            {
                posts[i] = ModuleParts.Create(ModuleParts.Post, model, i, out _);
                stubLow[i] = ModuleParts.Create(splitStub ? ModuleParts.PostStubLow : ModuleParts.PostStub, model, i, out _);
                stubHigh[i] = splitStub ? ModuleParts.Create(ModuleParts.PostStubHigh, model, i, out _) : null;
                frames[i] = ModuleParts.Create(ModuleParts.SideFrame, model, i, out _);
                jointLow[i] = ModuleParts.Create(splitJoint ? ModuleParts.SideJointLow : ModuleParts.SideJoint, model, i, out _);
                jointHigh[i] = splitJoint ? ModuleParts.Create(ModuleParts.SideJointHigh, model, i, out _) : null;
                solid[i] = ModuleParts.Create(ModuleParts.WallSolid, model, i, out _);
                edges[i] = ModuleParts.HasArt(ModuleParts.OpenFloorEdge) ? ModuleParts.Create(ModuleParts.OpenFloorEdge, model, i, out _) : null;
                foreach (var go in new[] { stubLow[i], stubHigh[i], jointLow[i], jointHigh[i], edges[i] })
                    if (go != null)
                        go.SetActive(false);
            }
            bool art = ModuleParts.KitInUse;
            Quarters(model, out var floorQuarters, out var roofQuarters, out var floorCuts, out var trimHalves, out var openTrims);

            // Control plates, each a little proud of what it sits on (no ray tie with the shell, no z-fighting).
            // Inside: on the ceiling, in the +X +Z quarter clear of the half lines' inner walls, their node post and any
            // ladder opening (0.75 .. 1.75 from the middle), so every module has one, upper storeys too; and the old one
            // on the room face of the corner column at -X/-Z, shown only while that corner keeps its post.
            // Outside: one per walled side, on the top beam's outer face (2.48) above the band, in the middle of the
            // side, inside the cell (front at 2.495); hidden on an Open or Arch side.
            const float thick = 0.02f;
            var plateCorner = Plate(model, "PlateInside", InsidePlatePosition, InsidePlateRotation, new Vector3(0.26f, 0.45f, thick));
            var plateCeiling = Plate(model, "PlateCeiling", CeilingPlatePosition, CeilingPlateRotation, new Vector3(0.40f, 0.25f, thick));
            var plates = new List<ControlPlate> { plateCorner, plateCeiling };
            var outside = new GameObject[4];
            float beamMiddle = (D.BeamBottom + 3.38f) / 2f;
            for (int s = 0; s < 4; s++)
            {
                var r = D.SideRotation(s);
                var plate = Plate(model, $"PlateOutside{s}", r * new Vector3(0f, beamMiddle, D.BeamOuter + 0.005f), r,
                    new Vector3(0.60f, 0.22f, thick));
                plates.Add(plate);
                outside[s] = plate.gameObject;
            }

            var buildTarget = Child(root.transform, "BuildTarget");
            buildTarget.gameObject.layer = LayerID.Useable;   // Targeting takes triggers on this layer only
            var trigger = buildTarget.gameObject.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, D.Storey / 2f, 0f);
            trigger.size = new Vector3(D.Cell + 0.7f, D.Storey, D.Cell + 0.7f);
            var guard = buildTarget.gameObject.AddComponent<BuildGuard>();   // a child: SetState(false) leaves it running

            var lights = Child(root.transform, "Lights");
            // one lamp under each fixture (art review: was two, under fixtures 0 and 2); lamp f is fixture f's
            for (int f = 0; f < HabitatLighting.LampsPerModule; f++)
            {
                var light = Child(lights, $"Light{f}").gameObject.AddComponent<Light>();
                light.transform.localPosition = FixturePosition(f, -1);   // under a fixture; moved by ModuleController.PlaceLights
                light.type = LightType.Point;
                light.range = HabitatLighting.LightRange;
                light.intensity = HabitatLighting.LampIntensity(HabitatLighting.LampsPerModule);   // set live by HabitatLighting
                light.color = D.LightColor;
                light.shadows = LightShadows.None;
            }
            lights.gameObject.SetActive(false);

            var spawn = Child(root.transform, "InsideSpawn");
            spawn.localPosition = new Vector3(0.42f, D.FloorTop + 1.7f, 0.42f);   // moved by ModuleController.PlaceSpawn
            spawn.gameObject.AddComponent<RespawnPoint>();

            var constructable = PrefabUtils.AddConstructable(root, techType, ConstructableFlags.Ground | ConstructableFlags.Outside, model.gameObject);
            constructable.forceUpright = true;
            constructable.allowedUnderwater = true;
            constructable.placeMinDistance = 2f;
            constructable.placeMaxDistance = 20f;
            constructable.placeDefaultDistance = 8f;

            // the space the builder keeps clear: the cell, a little inside its faces, from 0.4 m up (slopes, feet)
            var bounds = root.AddComponent<ConstructableBounds>();
            bounds.bounds = new OrientedBounds(new Vector3(0f, (0.4f + D.RoofTop - 0.1f) / 2f, 0f), Quaternion.identity,
                new Vector3(D.Half - 0.05f, (D.RoofTop - 0.1f - 0.4f) / 2f, D.Half - 0.05f));

            var sky = root.AddComponent<SkyApplier>();
            sky.renderers = model.GetComponentsInChildren<Renderer>(true);
            sky.anchorSky = Skies.Auto;

            var live = root.AddComponent<LiveMixin>();
            live.data = LiveData();
            live.health = live.data.maxHealth;
            live.invincible = true;   // SubRoot.OnPlayerEntered clears it; ModuleController sets it again every frame
            var lod = root.AddComponent<BehaviourLOD>();

            var relay = root.AddComponent<PowerRelay>();
            relay.dontConnectToRelays = false;     // generators may link to it
            relay.internalPowerSource = null;
            relay.maxOutboundDistance = 0;         // it never links on
            relay.powerSystemPreviewPrefab = PowerPreviewTemplate();

            var sub = root.AddComponent<SubRoot>();
            sub.isBase = false;
            sub.isCyclops = false;
            sub.modulesRoot = root.transform;
            sub.LOD = lod;
            sub.powerRelay = relay;
            sub.subDamageSoundsPrefab = SubDamageSoundsTemplate();
            sub.dimFloodlightsOnEnter = new VFXVolumetricLight[0];
            sub.lightControl = null;

            var pool = Child(root.transform, "PowerPool").gameObject.AddComponent<HabitatPowerPool>();

            var controller = root.AddComponent<ModuleController>();
            controller.Sub = sub;
            controller.Relay = relay;
            controller.Live = live;
            controller.Constructable = constructable;
            controller.Sky = sky;
            controller.Model = model;
            controller.Posts = posts;
            controller.StubLow = stubLow;
            controller.StubHigh = stubHigh;
            controller.Frames = frames;
            controller.JointLow = jointLow;
            controller.JointHigh = jointHigh;
            controller.Solid = solid;
            controller.Edges = edges;
            controller.EdgeEndL = edgeEndL;
            controller.EdgeEndR = edgeEndR;
            controller.SaddleL = saddleL;
            controller.SaddleR = saddleR;
            controller.Seals = seals;
            controller.Collars = collars;
            controller.Sleeves = sleeves;
            controller.PostsUpper = postsUpper;
            controller.FloorQuarters = floorQuarters;
            controller.RoofQuarters = roofQuarters;
            controller.FloorCuts = floorCuts;
            controller.TrimHalves = trimHalves;
            controller.OpenTrims = openTrims;
            controller.FloorArt = floor;
            controller.RoofArt = roof;
            controller.PlateCorner = plateCorner.gameObject;
            controller.PlateCeiling = plateCeiling.gameObject;
            controller.PlatesOutside = outside;
            controller.Feet = feet;
            controller.Lights = lights.gameObject;
            controller.BuildTarget = buildTarget.gameObject;
            controller.Pool = pool;
            controller.Spawn = spawn;
            pool.Owner = controller;
            guard.Module = controller;
            foreach (var plate in plates)
                plate.Module = controller;

            ModularBaseSystem.Log($"module prefab built ({(art ? "kit art" : "plain boxes")}; joint {(splitJoint ? "in two halves" : "one part")}, " +
                $"stub {(splitStub ? "in two halves" : "one part")}; {ModuleParts.KitState})");
            return root;
        }

        // Stage 4: the parts of a partly open floor (ModuleController.ApplyQuarters), all hidden at first. Each part is
        // modelled once (quadrant 0, side 0 or the cut edge at quadrant 0's +X) and placed by a holder.
        private static void Quarters(Transform model, out GameObject[] floorQuarters, out GameObject[] roofQuarters, out GameObject[] floorCuts,
            out GameObject[] trimHalves, out GameObject[] openTrims)
        {
            floorQuarters = new GameObject[4];
            roofQuarters = new GameObject[4];
            floorCuts = new GameObject[16];
            trimHalves = new GameObject[8];
            openTrims = new GameObject[4];
            // MB_FloorCut as modelled: on quadrant 0's +X edge (x 0, z -2.2 .. 0), facing -X; each edge as (centre in
            // quadrant 0's frame, turn of the cap's facing)
            var cutBase = new Vector3(0f, 0f, -D.WallInner / 2f);
            var edges = new[]
            {
                (cutBase, Quaternion.identity),                                                 // half line x = 0, facing -X
                (new Vector3(-D.WallInner / 2f, 0f, 0f), Quaternion.Euler(0f, -90f, 0f)),       // half line z = 0, facing -Z
                (new Vector3(-D.WallInner, 0f, -D.WallInner / 2f), Quaternion.Euler(0f, 180f, 0f)),   // lip on the -X side, facing +X
                (new Vector3(-D.WallInner / 2f, 0f, -D.WallInner), Quaternion.Euler(0f, 90f, 0f)),    // lip on the -Z side, facing +Z
            };
            for (int q = 0; q < 4; q++)
            {
                var rq = D.SideRotation(q);
                // kit detail fix 2: the floor's hexagon texture is mapped flat in the kit's x / y (MB_Floor and its
                // quarter alike, u = x, v = y, a 1 m tile), so a quarter turned 90 or 270 degrees would turn the
                // hexagons with it. Quadrants 1 and 3 are quadrant 0 MIRRORED (in z, in x) instead: the tile is
                // symmetric about its edges (pointy-top rows, a hexagon centred on each edge), so a mirrored quarter
                // shows the same field as MB_Floor; quadrant 2's half turn is both mirrors at once. The quarter's
                // own lines are symmetric about its diagonal (only the 11 mm half-line strips overlap the other way).
                // A negative scale flips the culling with it, as the trim halves below. Kit last pass: the roof quarters
                // the same way, so the oblong fixtures (all along Blender X in MB_Roof) stay parallel in a partly open
                // ceiling; the roof quarter's lid is never seen (the floor quarter above covers it).
                floorQuarters[q] = Hidden(Quarter(ModuleParts.FloorQuarter, model, q));
                roofQuarters[q] = Hidden(Quarter(ModuleParts.RoofQuarter, model, q));
                for (int j = 0; j < 4; j++)
                {
                    var holder = Child(model, $"FloorCut_{q}_{j}");
                    var turn = rq * edges[j].Item2;
                    holder.localRotation = turn;
                    holder.localPosition = rq * edges[j].Item1 - turn * cutBase;
                    ModuleParts.Create(ModuleParts.FloorCut, holder, -1, out _);
                    floorCuts[4 * q + j] = Hidden(holder.gameObject);
                }
                // the trims on the quadrant's two outer sides: MB_OpenFloorTrimHalf is the +x half of side 0 (x 0 ..
                // 1.825, its last 25 mm at the post thinner); the -x half is the same part mirrored in the side's x (kit
                // delivery 2: the earlier 1.8 m shift left its far end 25 mm short of the post). Unity flips the culling
                // of a renderer under a negative scale, so the mirrored copy shades as the other.
                int[] outer = { (q + 3) % 4, (q + 2) % 4 };
                for (int j = 0; j < 2; j++)
                {
                    int s = outer[j];
                    var holder = Child(model, $"TrimHalf_{q}_{s}");
                    var rs = D.SideRotation(s);
                    holder.localRotation = rs;
                    float x = (Quaternion.Inverse(rs) * D.HatchCentre(q)).x;
                    holder.localPosition = Vector3.zero;
                    holder.localScale = x >= 0f ? Vector3.one : new Vector3(-1f, 1f, 1f);
                    ModuleParts.Create(ModuleParts.OpenFloorTrimHalf, holder, -1, out _);
                    trimHalves[2 * q + j] = Hidden(holder.gameObject);
                }
            }
            for (int s = 0; s < 4; s++)
                openTrims[s] = Hidden(ModuleParts.Create(ModuleParts.OpenFloorTrim, model, s, out _));
        }

        // a quarter part (modelled in quadrant 0) placed in quadrant q: quadrant 2 turned a half turn, quadrants 1 and 3
        // mirrored in z and in x (never a quarter turn: the floor's hexagons and the roof's oblong fixtures keep their
        // direction)
        private static GameObject Quarter(string part, Transform model, int q)
        {
            if (q % 2 == 0)
                return ModuleParts.Create(part, model, q, out _);
            var mirrored = ModuleParts.Create(part, model, -1, out _);
            mirrored.name = $"{part}_{q}";
            mirrored.transform.localScale = q == 1 ? new Vector3(1f, 1f, -1f) : new Vector3(-1f, 1f, 1f);
            return mirrored;
        }

        private static GameObject Hidden(GameObject go)
        {
            go.SetActive(false);
            return go;
        }

        private static ControlPlate Plate(Transform parent, string name, Vector3 position, Quaternion rotation, Vector3 size)
        {
            var t = Child(parent, name);
            t.localPosition = position;
            t.localRotation = rotation;
            var mesh = new KitMesh();
            mesh.Box(ModuleParts.PlateMaterial(), Vector3.zero, size);
            mesh.Build(t, name);
            var collider = t.gameObject.AddComponent<BoxCollider>();
            collider.size = size;
            return t.gameObject.AddComponent<ControlPlate>();
        }

        private static Transform Child(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        internal static LiveMixinData LiveData()
        {
            if (_liveData == null)
            {
                _liveData = ScriptableObject.CreateInstance<LiveMixinData>();
                _liveData.name = "HabitatModuleLiveMixinData";
                _liveData.maxHealth = 1000f;
                _liveData.knifeable = false;
                _liveData.weldable = false;
                _liveData.destroyOnDeath = false;
                _liveData.broadcastKillOnDeath = false;
            }
            return _liveData;
        }

        // SubRoot.Awake instantiates subDamageSoundsPrefab and takes its SubDamageSounds
        internal static GameObject SubDamageSoundsTemplate()
        {
            if (_subDamageSoundsTemplate == null)
            {
                _subDamageSoundsTemplate = new GameObject("HabitatSubDamageSounds");
                _subDamageSoundsTemplate.SetActive(false);
                _subDamageSoundsTemplate.AddComponent<SubDamageSounds>();
                Object.DontDestroyOnLoad(_subDamageSoundsTemplate);
                ModularBaseSystem.Preserve(_subDamageSoundsTemplate);   // Nautilus's cached module prefab keeps pointing at it
            }
            return _subDamageSoundsTemplate;
        }

        // PowerRelay.Start instantiates powerSystemPreviewPrefab
        internal static GameObject PowerPreviewTemplate()
        {
            if (_powerPreviewTemplate == null)
            {
                _powerPreviewTemplate = new GameObject("HabitatPowerPreview");
                _powerPreviewTemplate.SetActive(false);
                Object.DontDestroyOnLoad(_powerPreviewTemplate);
                ModularBaseSystem.Preserve(_powerPreviewTemplate);
            }
            return _powerPreviewTemplate;
        }
    }
}
#endif
