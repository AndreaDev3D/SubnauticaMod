#if SN
using Nautilus.Utility;
using System.Collections.Generic;
using UnityEngine;
using S = AD3D_HabitatSolution.Experiments.TestBoxSettings;

namespace AD3D_HabitatSolution.Experiments
{
    // Builds the test box prefab in code: generated meshes (not primitives: a primitive carries its collider on the
    // renderer's object, and Constructable.SetupRenderers moves every renderer object of a constructable inside a SubRoot
    // to the "Viewmodel" layer; colliders here sit on objects without renderers, which that call leaves alone), and
    // MarmosetUBER materials made directly (Nautilus MaterialUtils.Shaders.MarmosetUBER, loaded by its Addressables path).
    //
    // Hierarchy (root inactive, as Nautilus wants it):
    //   Habitat_TestBox   PrefabIdentifier, TechTag, LargeWorldEntity(Global), Constructable, ConstructableBounds,
    //                     SkyApplier (outside faces), LiveMixin, BehaviourLOD, PowerRelay, SubRoot, TestBoxController
    //     Model           Constructable.model: hidden while unbuilt, the builder's ghost is a copy of it
    //       Outside       navy slabs (one mesh)
    //       Inside        off-white skins facing in (one mesh) + SkyApplier with the game's base-interior sky
    //       Pane          the window's glass
    //       Colliders     one BoxCollider per slab, no renderers
    //       Hatch         BoxCollider + TestBoxHatch (the click target); child HatchPanel (orange)
    //     Lights          two point lights, switched with the power by the controller
    //     InsideSpawn     RespawnPoint (where the hatch puts the player inside, and where he respawns)
    //     OutsideExit
    public static class TestBoxFactory
    {
        private static GameObject _subDamageSoundsTemplate;
        private static GameObject _powerPreviewTemplate;
        private static LiveMixinData _liveData;

        public static GameObject Build(string classId, TechType techType)
        {
            var root = new GameObject(classId);
            root.SetActive(false);

            // no renderers yet, so AddBasicComponents adds no SkyApplier: the box gets two of its own below
            PrefabUtils.AddBasicComponents(root, classId, techType, LargeWorldEntity.CellLevel.Global);

            var outsideMat = Opaque("TestBoxOutside", S.OutsideColor);
            var insideMat = Opaque("TestBoxInside", S.InsideColor);
            var hatchMat = Opaque("TestBoxHatch", S.HatchColor);
            var paneMat = Pane(out var paneSource);

            var model = Child(root.transform, "Model");
            var colliders = Child(model, "Colliders");

            // ---- slabs: outside mesh (full boxes) + colliders
            var outside = new MeshBuilder();
            void Slab(string name, Vector3 center, Vector3 size)
            {
                outside.Box(center, size);
                var c = Child(colliders, name).gameObject.AddComponent<BoxCollider>();
                c.center = center;
                c.size = size;
            }
            const float h = S.CeilingBottom - S.FloorTop;   // wall height between floor and ceiling
            float wallY = S.FloorTop + h / 2f;
            float wallMid = S.InnerHalf + S.Wall / 2f;       // 2.6
            Slab("Floor", new Vector3(0f, S.Wall / 2f, 0f), new Vector3(2f * S.OuterHalf, S.Wall, 2f * S.OuterHalf));
            Slab("Ceiling", new Vector3(0f, S.CeilingBottom + S.Wall / 2f, 0f), new Vector3(2f * S.OuterHalf, S.Wall, 2f * S.OuterHalf));
            Slab("WallBack", new Vector3(0f, wallY, -wallMid), new Vector3(2f * S.OuterHalf, h, S.Wall));
            Slab("WallHatch", new Vector3(0f, wallY, wallMid), new Vector3(2f * S.OuterHalf, h, S.Wall));
            Slab("WallLeft", new Vector3(-wallMid, wallY, 0f), new Vector3(S.Wall, h, 2f * S.InnerHalf));
            // window wall (+X): four pieces round the opening
            float sideLen = S.InnerHalf - S.WindowHalfWidth;          // 1.5
            float sideMid = S.WindowHalfWidth + sideLen / 2f;         // 1.75
            float lowH = S.WindowBottom - S.FloorTop;                 // 1.0
            float topH = S.CeilingBottom - S.WindowTop;               // 1.3
            Slab("WallWindowA", new Vector3(wallMid, wallY, -sideMid), new Vector3(S.Wall, h, sideLen));
            Slab("WallWindowB", new Vector3(wallMid, wallY, sideMid), new Vector3(S.Wall, h, sideLen));
            Slab("WallWindowLow", new Vector3(wallMid, S.FloorTop + lowH / 2f, 0f), new Vector3(S.Wall, lowH, 2f * S.WindowHalfWidth));
            Slab("WallWindowHigh", new Vector3(wallMid, S.WindowTop + topH / 2f, 0f), new Vector3(S.Wall, topH, 2f * S.WindowHalfWidth));
            // the pane closes the opening for the player whatever it looks like
            var paneCollider = Child(colliders, "Pane").gameObject.AddComponent<BoxCollider>();
            float paneH = S.WindowTop - S.WindowBottom;
            paneCollider.center = new Vector3(wallMid, S.WindowBottom + paneH / 2f, 0f);
            paneCollider.size = new Vector3(S.Wall, paneH, 2f * S.WindowHalfWidth);

            var outsideRenderer = MeshObject(model, "Outside", outside.ToMesh("TestBoxOutside"), outsideMat);

            // ---- inside skins, 5 mm in front of the slabs, facing the room
            const float skin = 0.005f;
            float inner = S.InnerHalf - skin;
            var inside = new MeshBuilder();
            float full = 2f * S.InnerHalf;
            inside.Quad(new Vector3(0f, S.FloorTop + skin, 0f), Vector3.up, Vector3.forward, full, full);
            inside.Quad(new Vector3(0f, S.CeilingBottom - skin, 0f), Vector3.down, Vector3.forward, full, full);
            inside.Quad(new Vector3(0f, wallY, -inner), Vector3.forward, Vector3.up, full, h);
            inside.Quad(new Vector3(0f, wallY, inner), Vector3.back, Vector3.up, full, h);
            inside.Quad(new Vector3(-inner, wallY, 0f), Vector3.right, Vector3.up, full, h);
            inside.Quad(new Vector3(inner, wallY, -sideMid), Vector3.left, Vector3.up, sideLen, h);
            inside.Quad(new Vector3(inner, wallY, sideMid), Vector3.left, Vector3.up, sideLen, h);
            inside.Quad(new Vector3(inner, S.FloorTop + lowH / 2f, 0f), Vector3.left, Vector3.up, 2f * S.WindowHalfWidth, lowH);
            inside.Quad(new Vector3(inner, S.WindowTop + topH / 2f, 0f), Vector3.left, Vector3.up, 2f * S.WindowHalfWidth, topH);
            var insideRenderer = MeshObject(model, "Inside", inside.ToMesh("TestBoxInside"), insideMat);

            // ---- window pane: a thin box in the middle of the wall
            Renderer paneRenderer = null;
            if (paneMat != null)
            {
                var pane = new MeshBuilder();
                pane.Box(new Vector3(wallMid, S.WindowBottom + paneH / 2f, 0f), new Vector3(0.03f, paneH, 2f * S.WindowHalfWidth));
                paneRenderer = MeshObject(model, "Pane", pane.ToMesh("TestBoxPane"), paneMat);
            }

            // ---- hatch: a click target on the +Z wall, proud of both faces
            var hatch = Child(model, "Hatch");
            var hatchCenter = new Vector3(0f, S.HatchBottom + S.HatchHeight / 2f, wallMid);
            var hatchCollider = hatch.gameObject.AddComponent<BoxCollider>();
            hatchCollider.center = hatchCenter;
            hatchCollider.size = new Vector3(S.HatchWidth, S.HatchHeight, S.HatchThickness);
            var hatchHandler = hatch.gameObject.AddComponent<TestBoxHatch>();
            var hatchMesh = new MeshBuilder();
            hatchMesh.Box(hatchCenter, new Vector3(S.HatchWidth, S.HatchHeight, S.HatchThickness));
            // a dark handle bar on each face, so the panel reads as a door
            var bar = new Vector3(0.5f, 0.08f, 0.02f);
            hatchMesh.Box(hatchCenter + new Vector3(0f, 0f, S.HatchThickness / 2f + 0.01f), bar);
            hatchMesh.Box(hatchCenter - new Vector3(0f, 0f, S.HatchThickness / 2f + 0.01f), bar);
            var hatchRenderer = MeshObject(hatch, "HatchPanel", hatchMesh.ToMesh("TestBoxHatch"), hatchMat);

            // ---- lights, spawn points
            var lights = Child(root.transform, "Lights");
            foreach (var position in S.LightPositions)
            {
                var light = Child(lights, "Light").gameObject.AddComponent<Light>();
                light.transform.localPosition = position;
                light.type = LightType.Point;
                light.range = S.LightRange;
                light.intensity = S.LightIntensity;
                light.color = S.LightColor;
                light.shadows = LightShadows.None;
            }
            lights.gameObject.SetActive(false);   // the controller switches them on with the power

            var insideSpawn = Child(root.transform, "InsideSpawn");
            insideSpawn.localPosition = S.InsideSpawn;
            insideSpawn.gameObject.AddComponent<RespawnPoint>();   // as a base's: respawn here, and the console's "warpme"
            var outsideExit = Child(root.transform, "OutsideExit");
            outsideExit.localPosition = S.OutsideExit;

            // ---- the game's components
            var constructable = PrefabUtils.AddConstructable(root, techType,
                ConstructableFlags.Ground | ConstructableFlags.Outside | ConstructableFlags.Rotatable, model.gameObject);
            constructable.forceUpright = true;
            constructable.allowedUnderwater = true;
            constructable.placeMinDistance = S.PlaceMinDistance;
            constructable.placeMaxDistance = S.PlaceMaxDistance;
            constructable.placeDefaultDistance = S.PlaceDefaultDistance;

            // the space the builder keeps clear (Builder.CheckSpace): the whole box, lifted off the ground a little
            var bounds = root.AddComponent<ConstructableBounds>();
            float bottom = S.BoundsLift;
            bounds.bounds = new OrientedBounds(new Vector3(0f, (bottom + S.Top) / 2f, 0f), Quaternion.identity,
                new Vector3(S.OuterHalf - 0.05f, (S.Top - bottom) / 2f, S.OuterHalf - 0.05f));

            // outside faces: the root's SkyApplier finds no environment (Constructable built outside) and takes the biome's sky
            var outsideSky = root.AddComponent<SkyApplier>();
            var outsideRenderers = new List<Renderer> { outsideRenderer, hatchRenderer };
            if (paneRenderer != null)
                outsideRenderers.Add(paneRenderer);
            outsideSky.renderers = outsideRenderers.ToArray();
            outsideSky.anchorSky = Skies.Auto;

            // inside faces: the controller gives them the game's base-interior sky (SkyApplier.SetCustomSky) at run time
            var insideSky = insideRenderer.gameObject.AddComponent<SkyApplier>();
            insideSky.renderers = new Renderer[] { insideRenderer };
            insideSky.anchorSky = Skies.Auto;

            // SubRoot.OnPlayerExited does "live.invincible = true" on a sub that is not a base: without a LiveMixin it throws
            // before the player's current sub is cleared
            var live = root.AddComponent<LiveMixin>();
            live.data = LiveData();
            live.health = S.Health;

            var lod = root.AddComponent<BehaviourLOD>();   // SubRoot.Update reads LOD.IsMinimal() every frame

            var relay = root.AddComponent<PowerRelay>();
            relay.dontConnectToRelays = false;      // takes links (IsValidRelayForConnection refuses targets that set this)
            relay.internalPowerSource = null;       // no source of its own: generators may link to it
            relay.maxOutboundDistance = 0;          // and it never links on itself
            relay.powerSystemPreviewPrefab = PowerPreviewTemplate();   // PowerRelay.Start instantiates it

            var sub = root.AddComponent<SubRoot>();
            sub.isBase = false;
            sub.isCyclops = false;
            sub.modulesRoot = root.transform;       // Builder.TryPlace parents what is built inside here; it must carry the
                                                     // box's own identifier, or saved children lose their parent
            sub.LOD = lod;
            sub.powerRelay = relay;                 // SubRoot.Start sets it again (GetComponentInChildren<PowerRelay>)
            sub.subDamageSoundsPrefab = SubDamageSoundsTemplate();   // SubRoot.Awake instantiates it
            sub.dimFloodlightsOnEnter = new VFXVolumetricLight[0];   // OnPlayerEntered/Exited loop over it
            sub.lightControl = null;                // our own lights; a LightingController would change the shared interior sky

            var controller = root.AddComponent<TestBoxController>();
            controller.Sub = sub;
            controller.Relay = relay;
            controller.Live = live;
            controller.Constructable = constructable;
            controller.InsideSky = insideSky;
            controller.Structure = model;
            controller.Lights = lights.gameObject;
            controller.InsideSpawn = insideSpawn;
            controller.OutsideExit = outsideExit;
            controller.Hatch = hatchHandler;
            controller.PaneSource = paneSource;
            hatchHandler.Box = controller;

            ModularBaseExperiment.Log($"prefab built: outside {2f * S.OuterHalf} x {S.Top} x {2f * S.OuterHalf} m, inside {2f * S.InnerHalf} x {h} x {2f * S.InnerHalf} m; " +
                $"shader '{(outsideMat.shader != null ? outsideMat.shader.name : "NONE")}', window pane: {paneSource}");
            return root;
        }

        private static Transform Child(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static Renderer MeshObject(Transform parent, string name, Mesh mesh, Material material)
        {
            var t = Child(parent, name);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = t.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static Material Opaque(string name, Color color)
        {
            var material = new Material(MaterialUtils.Shaders.MarmosetUBER) { name = name };
            MaterialUtils.ApplyUBERShader(material, 2f, 0.4f, 1f, MaterialUtils.MaterialType.Opaque);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
            else
                ModularBaseExperiment.Warn($"material {name}: the shader has no _Color; it will render white");
            return material;
        }

        // the game's glass (Nautilus' copy of the Seamoth canopy) when it is loaded; else a see-through UBER material
        private static Material Pane(out string source)
        {
            if (MaterialUtils.GlassMaterial != null)
            {
                source = "the game's glass (MaterialUtils.GlassMaterial)";
                return new Material(MaterialUtils.GlassMaterial) { name = "TestBoxPaneTransparent" };
            }
            var material = new Material(MaterialUtils.Shaders.MarmosetUBER) { name = "TestBoxPaneTransparent" };
            MaterialUtils.ApplyUBERShader(material, 6f, 1f, 1f, MaterialUtils.MaterialType.Transparent);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", S.PaneColor);
            source = "a transparent MarmosetUBER (the game's glass was not loaded)";
            return material;
        }

        private static LiveMixinData LiveData()
        {
            if (_liveData == null)
            {
                _liveData = ScriptableObject.CreateInstance<LiveMixinData>();
                _liveData.name = "TestBoxLiveMixinData";
                _liveData.maxHealth = S.Health;
                _liveData.knifeable = false;
                _liveData.weldable = false;
                _liveData.destroyOnDeath = false;
                _liveData.broadcastKillOnDeath = false;
            }
            return _liveData;
        }

        private static GameObject SubDamageSoundsTemplate()
        {
            if (_subDamageSoundsTemplate == null)
            {
                _subDamageSoundsTemplate = new GameObject("TestBoxSubDamageSounds");
                _subDamageSoundsTemplate.SetActive(false);
                _subDamageSoundsTemplate.AddComponent<SubDamageSounds>();
                Object.DontDestroyOnLoad(_subDamageSoundsTemplate);
            }
            return _subDamageSoundsTemplate;
        }

        private static GameObject PowerPreviewTemplate()
        {
            if (_powerPreviewTemplate == null)
            {
                _powerPreviewTemplate = new GameObject("TestBoxPowerPreview");
                _powerPreviewTemplate.SetActive(false);
                Object.DontDestroyOnLoad(_powerPreviewTemplate);
            }
            return _powerPreviewTemplate;
        }
    }

    // Quads and boxes into one mesh. A quad's front is the side its normal points to (clockwise seen from there).
    internal sealed class MeshBuilder
    {
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Vector3> _normals = new List<Vector3>();
        private readonly List<Vector2> _uvs = new List<Vector2>();
        private readonly List<int> _triangles = new List<int>();

        public void Quad(Vector3 center, Vector3 normal, Vector3 up, float width, float height)
        {
            var right = Vector3.Cross(up, -normal);   // the viewer's right, looking at the front face
            var r = right * (width / 2f);
            var u = up * (height / 2f);
            int i = _vertices.Count;
            _vertices.Add(center - r - u);
            _vertices.Add(center - r + u);
            _vertices.Add(center + r + u);
            _vertices.Add(center + r - u);
            for (int k = 0; k < 4; k++)
                _normals.Add(normal);
            _uvs.Add(new Vector2(0f, 0f));
            _uvs.Add(new Vector2(0f, 1f));
            _uvs.Add(new Vector2(1f, 1f));
            _uvs.Add(new Vector2(1f, 0f));
            _triangles.Add(i); _triangles.Add(i + 1); _triangles.Add(i + 2);
            _triangles.Add(i); _triangles.Add(i + 2); _triangles.Add(i + 3);
        }

        public void Box(Vector3 c, Vector3 s)
        {
            var e = s / 2f;
            Quad(c + new Vector3(e.x, 0f, 0f), Vector3.right, Vector3.up, s.z, s.y);
            Quad(c - new Vector3(e.x, 0f, 0f), Vector3.left, Vector3.up, s.z, s.y);
            Quad(c + new Vector3(0f, 0f, e.z), Vector3.forward, Vector3.up, s.x, s.y);
            Quad(c - new Vector3(0f, 0f, e.z), Vector3.back, Vector3.up, s.x, s.y);
            Quad(c + new Vector3(0f, e.y, 0f), Vector3.up, Vector3.forward, s.x, s.z);
            Quad(c - new Vector3(0f, e.y, 0f), Vector3.down, Vector3.forward, s.x, s.z);
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(_vertices);
            mesh.SetNormals(_normals);
            mesh.SetUVs(0, _uvs);
            mesh.SetTriangles(_triangles, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }
}
#endif
