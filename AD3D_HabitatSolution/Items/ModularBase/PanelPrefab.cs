#if SN
using Nautilus.Utility;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // The Module Window and Bubble Door prefabs. A panel's origin is the MODULE origin and it is turned to its side
    // (BuilderSnap places it so), so the kit parts, modelled on side 0, fit as they are and the slot is read back from
    // where the saved panel stands.
    //
    //   Habitat_ModuleWindow / Habitat_ModuleDoor   PrefabIdentifier, TechTag, LargeWorldEntity(Global), Constructable,
    //                                               SkyApplier, PanelController
    //     Model    the wall with its opening (MB_WallWindow + MB_WallWindowGlass, or MB_WallDoor + MB_WallDoorMembrane)
    //              and the panel's own colliders, which are what the builder aims at: the glass, or the door's collar
    //              and threshold (the wall round the opening is the module's HabitatShell)
    //   (door, at run time: MembraneBlocker, a collider in the doorway that every collider except the player's hits)
    public static class PanelPrefab
    {
        public static GameObject Build(string classId, TechType techType, PanelKind kind)
        {
            var root = new GameObject(classId);
            root.SetActive(false);
            PrefabUtils.AddBasicComponents(root, classId, techType, LargeWorldEntity.CellLevel.Global);

            var model = new GameObject("Model").transform;
            model.SetParent(root.transform, false);
            Transform membrane = null;
            if (kind == PanelKind.Window)
            {
                ModuleParts.Create(ModuleParts.WallWindow, model, 0, out _);
                ModuleParts.Create(ModuleParts.WallWindowGlass, model, 0, out _);
                Box(model, "GlassTarget", new Vector3(0f, (D.WindowBottom + D.WindowTop) / 2f, D.WallOuter + 0.05f),
                    new Vector3(2f * D.WindowHalfWidth, D.WindowTop - D.WindowBottom, 0.30f));
            }
            else
            {
                ModuleParts.Create(ModuleParts.WallDoor, model, 0, out _);
                var holder = ModuleParts.Create(ModuleParts.WallDoorMembrane, model, 0, out _);
                membrane = holder.transform.Find("Pivot") ?? holder.transform;
                float z0 = D.WallOuter, z1 = D.WallOuter + 0.35f, zc = (z0 + z1) / 2f, zs = z1 - z0;
                Box(model, "CollarLeft", new Vector3(-D.DoorHalfWidth - 0.10f, (D.DoorBottom + D.DoorTop + 0.2f) / 2f, zc), new Vector3(0.20f, D.DoorTop - D.DoorBottom + 0.2f, zs));
                Box(model, "CollarRight", new Vector3(D.DoorHalfWidth + 0.10f, (D.DoorBottom + D.DoorTop + 0.2f) / 2f, zc), new Vector3(0.20f, D.DoorTop - D.DoorBottom + 0.2f, zs));
                Box(model, "CollarTop", new Vector3(0f, D.DoorTop + 0.10f, zc), new Vector3(2f * D.DoorHalfWidth, 0.20f, zs));
                Box(model, "Threshold", new Vector3(0f, (0.15f + D.FloorTop) / 2f, D.WallOuter + 0.25f), new Vector3(2f * D.DoorHalfWidth + 0.4f, D.FloorTop - 0.15f, 0.50f));
            }

            var constructable = PrefabUtils.AddConstructable(root, techType,
                ConstructableFlags.Wall | ConstructableFlags.Inside | ConstructableFlags.Outside, model.gameObject);
            constructable.forceUpright = true;
            constructable.allowedUnderwater = true;
            constructable.placeMinDistance = 0.5f;
            constructable.placeMaxDistance = 10f;
            constructable.placeDefaultDistance = 3f;

            var sky = root.AddComponent<SkyApplier>();
            sky.renderers = model.GetComponentsInChildren<Renderer>(true);
            sky.anchorSky = Skies.Auto;

            var controller = root.AddComponent<PanelController>();
            controller.Kind = kind;
            controller.Constructable = constructable;
            controller.Sky = sky;
            controller.Membrane = membrane;
            ModularBaseSystem.Log($"{classId} prefab built ({kind}; {ModuleParts.KitState})");
            return root;
        }

        private static void Box(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var collider = go.AddComponent<BoxCollider>();
            collider.center = center;
            collider.size = size;
        }
    }
}
#endif
