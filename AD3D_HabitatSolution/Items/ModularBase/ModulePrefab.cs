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
    //     Model           Constructable.model: frame, feet, floor, roof, per side a solid wall and a connection
    //                     (one of the two shown), and the control plates (the module's only colliders)
    //     BuildTarget     a trigger on the Useable layer covering the cell, live only while the module is unfinished,
    //                     so the builder can aim at it (also from inside the neighbour it is built against)
    //     Lights          two point lights, on while the habitat has power
    //     PowerPool       HabitatPowerPool: the other modules' generators, as one inbound source of this relay
    //     InsideSpawn     RespawnPoint
    //   (at run time: WaterClip, and an unparented HabitatShell with every wall the player touches)
    // Furniture built inside lands under the root (SubRoot.modulesRoot), panels too.
    public static class ModulePrefab
    {
        private static GameObject _subDamageSoundsTemplate;
        private static GameObject _powerPreviewTemplate;
        private static LiveMixinData _liveData;

        public static GameObject Build(string classId, TechType techType)
        {
            var root = new GameObject(classId);
            root.SetActive(false);
            PrefabUtils.AddBasicComponents(root, classId, techType, LargeWorldEntity.CellLevel.Global);

            var model = Child(root.transform, "Model");
            ModuleParts.Create(ModuleParts.Frame, model, -1, out bool frameArt);
            var feet = ModuleParts.Create(ModuleParts.Feet, model, -1, out _);
            ModuleParts.Create(ModuleParts.Floor, model, -1, out _);
            ModuleParts.Create(ModuleParts.Roof, model, -1, out _);
            var solid = new GameObject[4];
            var connection = new GameObject[4];
            for (int s = 0; s < 4; s++)
            {
                solid[s] = ModuleParts.Create(ModuleParts.WallSolid, model, s, out _);
                connection[s] = ModuleParts.Create(ModuleParts.WallConnection, model, s, out _);
                connection[s].SetActive(false);
            }

            // Control plates, each 0.03 m proud of what it sits on (no ray tie with the shell, no z-fighting).
            // Inside: on the room face of the corner column at -X/-Z (the column's +X face, x = -1.8, z -2.2 .. -1.8).
            // Outside: one per face, on the top beam's outer face (2.46) above the band, in the middle of the side, so a
            // module joined on three sides still has one; between two joined modules it is hidden in the beams' gap,
            // and it stays inside the cell (front at 2.49).
            const float thick = 0.02f, proud = 0.03f;
            var plates = new List<ControlPlate>
            {
                Plate(model, "PlateInside", new Vector3(-D.Post + proud - thick / 2f, 1.40f, -(D.Post + D.WallInner) / 2f),
                    Quaternion.LookRotation(Vector3.right), new Vector3(0.26f, 0.45f, thick)),
            };
            float beamMiddle = (D.BeamBottom + 3.38f) / 2f;
            for (int s = 0; s < 4; s++)
            {
                var r = D.SideRotation(s);
                plates.Add(Plate(model, $"PlateOutside{s}", r * new Vector3(0f, beamMiddle, D.BeamOuter + proud - thick / 2f), r,
                    new Vector3(0.60f, 0.22f, thick)));
            }

            var buildTarget = Child(root.transform, "BuildTarget");
            buildTarget.gameObject.layer = LayerID.Useable;   // Targeting takes triggers on this layer only
            var trigger = buildTarget.gameObject.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, D.Storey / 2f, 0f);
            trigger.size = new Vector3(D.Cell + 0.7f, D.Storey, D.Cell + 0.7f);
            var guard = buildTarget.gameObject.AddComponent<BuildGuard>();   // a child: SetState(false) leaves it running

            var lights = Child(root.transform, "Lights");
            foreach (var x in new[] { -1.2f, 1.2f })
            {
                var light = Child(lights, "Light").gameObject.AddComponent<Light>();
                light.transform.localPosition = new Vector3(x, D.Ceiling - 0.30f, 0f);
                light.type = LightType.Point;
                light.range = 4.5f;
                light.intensity = 1.1f;
                light.color = D.LightColor;
                light.shadows = LightShadows.None;
            }
            lights.gameObject.SetActive(false);

            var spawn = Child(root.transform, "InsideSpawn");
            spawn.localPosition = new Vector3(0f, D.FloorTop + 1.7f, 0f);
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
            controller.Solid = solid;
            controller.Connection = connection;
            controller.Feet = feet;
            controller.Lights = lights.gameObject;
            controller.BuildTarget = buildTarget.gameObject;
            controller.Pool = pool;
            pool.Owner = controller;
            guard.Module = controller;
            foreach (var plate in plates)
                plate.Module = controller;

            ModularBaseSystem.Log($"module prefab built ({(frameArt ? "kit art" : "plain boxes")}; {ModuleParts.KitState})");
            return root;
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
            }
            return _powerPreviewTemplate;
        }
    }
}
#endif
