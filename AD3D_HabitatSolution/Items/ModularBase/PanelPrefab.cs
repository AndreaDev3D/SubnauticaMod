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
    //              and threshold (the wall round the opening is the module's HabitatShell), and AimTarget, a Useable
    //              trigger over the opening that the builder aims at from inside and outside, unfinished or finished
    //   (door, at run time: MembraneBlocker, a collider in the doorway that every collider except the player's hits)
    //   Habitat_ModuleDockMembrane (stage 5): the same, with MB_WallDock + MB_WallDockMembrane (the Arch's opening), a
    //            collar and a sill, no steps; its AimTarget also carries DockMembraneUse (board a docked vehicle)
    public static class PanelPrefab
    {
        public const float AimInner = 2.12f, AimOuter = 2.62f, ThresholdBottom = 0.10f;

        public static GameObject Build(string classId, TechType techType, PanelKind kind)
        {
            var root = ModularBaseSystem.NewPrefabRoot(classId);   // inactive; destroyed if the build throws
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
            else if (kind == PanelKind.DockMembrane)
            {
                // stage 5: the Arch's opening (+-1.5, 0.30 .. 2.70) in the wall, a collar round it (2.40 .. 2.60 outside)
                // and the membrane on the plane 2.40; no threshold step and no steps (the bay's water is outside)
                ModuleParts.Create(ModuleParts.WallDock, model, 0, out _);
                var holder = ModuleParts.Create(ModuleParts.WallDockMembrane, model, 0, out _);
                membrane = holder.transform.Find("Pivot") ?? holder.transform;
                float z0 = D.WallOuter, z1 = D.DoorCollarOuter, zc = (z0 + z1) / 2f, zs = z1 - z0;
                float dw = D.DockHalfWidth, d0 = D.DockBottom, d1 = D.DockTop;
                Box(model, "CollarLeft", new Vector3(-dw - 0.10f, (d0 + d1 + 0.2f) / 2f, zc), new Vector3(0.20f, d1 - d0 + 0.2f, zs));
                Box(model, "CollarRight", new Vector3(dw + 0.10f, (d0 + d1 + 0.2f) / 2f, zc), new Vector3(0.20f, d1 - d0 + 0.2f, zs));
                Box(model, "CollarTop", new Vector3(0f, d1 + 0.10f, zc), new Vector3(2f * dw, 0.20f, zs));
                Box(model, "Sill", new Vector3(0f, (ThresholdBottom + D.FloorTop) / 2f, zc), new Vector3(2f * dw + 0.4f, D.FloorTop - ThresholdBottom, zs));
                if (ModuleParts.HasArt(ModuleParts.WallDock))
                    DockCorners(model, dw, d1);
            }
            else
            {
                ModuleParts.Create(ModuleParts.WallDoor, model, 0, out _);
                var holder = ModuleParts.Create(ModuleParts.WallDoorMembrane, model, 0, out _);
                membrane = holder.transform.Find("Pivot") ?? holder.transform;
                // the collar reaches at most 2.60 outside, the threshold step at most 2.95 (contract revision 2)
                float z0 = D.WallOuter, z1 = D.DoorCollarOuter, zc = (z0 + z1) / 2f, zs = z1 - z0;
                Box(model, "CollarLeft", new Vector3(-D.DoorHalfWidth - 0.10f, (D.DoorBottom + D.DoorTop + 0.2f) / 2f, zc), new Vector3(0.20f, D.DoorTop - D.DoorBottom + 0.2f, zs));
                Box(model, "CollarRight", new Vector3(D.DoorHalfWidth + 0.10f, (D.DoorBottom + D.DoorTop + 0.2f) / 2f, zc), new Vector3(0.20f, D.DoorTop - D.DoorBottom + 0.2f, zs));
                Box(model, "CollarTop", new Vector3(0f, D.DoorTop + 0.10f, zc), new Vector3(2f * D.DoorHalfWidth, 0.20f, zs));
                Box(model, "Threshold", new Vector3(0f, (ThresholdBottom + D.FloorTop) / 2f, (D.WallOuter + D.DoorThresholdOuter) / 2f),
                    new Vector3(2f * D.DoorHalfWidth + 0.4f, D.FloorTop - ThresholdBottom, D.DoorThresholdOuter - D.WallOuter));
            }

            // What the builder aims at, from inside or outside, while the panel is unfinished (the side is still a solid
            // wall then, whose shell collider is nearer than any of the panel's own) and finished (from inside past the
            // membrane blocker): a trigger on the Useable layer, the only triggers Targeting takes, over the opening
            // from just inside the inner wall face (2.20) to past the outside (Builder's own raycasts ignore triggers).
            var aim = new GameObject("AimTarget");
            aim.transform.SetParent(model, false);
            aim.layer = LayerID.Useable;
            var aimBox = aim.AddComponent<BoxCollider>();
            aimBox.isTrigger = true;
            PanelController.Opening(kind, out float hw, out float y0, out float y1);
            aimBox.center = new Vector3(0f, (y0 + y1) / 2f, (AimInner + AimOuter) / 2f);
            aimBox.size = new Vector3(2f * hw, y1 - y0, AimOuter - AimInner);
            // stage 5: the Dock Membrane is also the hand target for the docked vehicles (board, status)
            DockMembraneUse use = null;
            if (kind == PanelKind.DockMembrane)
                use = aim.AddComponent<DockMembraneUse>();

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
            if (use != null)
                use.Panel = controller;
            ModularBaseSystem.Log($"{classId} prefab built ({kind}; {ModuleParts.KitState})");
            return root;
        }

        // ---------------------------------------------------------------- the door's steps (kit fix pass 3, item 4)

        // The steps from a Bubble Door's threshold down to the sea floor, for a door of a module on the ground: one
        // straight flight (StairsLayout.Straight, its first user), 0.45 m from the floor level (0.30) at the threshold's
        // outer edge (2.95) to the ground under the feet (-0.15) at 4.20, 1.40 m between two thin grab rails.
        private static StairsLayout _steps;
        public static StairsLayout StepsLayout
        {
            get
            {
                if (_steps == null)
                {
                    float rise = D.FloorTop - D.FeetBottom, run = D.StepsFoot - D.DoorThresholdOuter;
                    _steps = StairsLayout.Straight(rise, D.StepsWidth, Mathf.Atan(rise / run) * Mathf.Rad2Deg, 0f, D.StepsRailHeight, D.StepsRailThick);
                }
                return _steps;
            }
        }

        // the stairs frame in the door's own space (side 0, module origin): at the foot on the ground, climbing -Z
        // towards the door
        public static readonly Vector3 StepsOrigin = new Vector3(0f, D.FeetBottom, D.StepsFoot);
        public static readonly Quaternion StepsTurn = Quaternion.Euler(0f, 180f, 0f);

        // the room the steps take, in the door's own space: centre and half extents (rails included, up to the rails'
        // top over the threshold)
        public static void StepsVolume(out Vector3 centre, out Vector3 half) => StepsVolume(D.FeetBottom, out centre, out half);

        // review fix F3: the same room ended at the module origin, for the tests against module cells only: the steps'
        // foot reaches 0.15 m under the origin (into the ground), which on terraced ground met a module one storey
        // lower standing right in front
        public static void StepsVolumeOverOrigin(out Vector3 centre, out Vector3 half) => StepsVolume(0f, out centre, out half);

        private static void StepsVolume(float y0, out Vector3 centre, out Vector3 half)
        {
            float y1 = D.FloorTop + D.StepsRailHeight;
            centre = new Vector3(0f, (y0 + y1) / 2f, (D.DoorThresholdOuter + D.StepsFoot) / 2f);
            half = new Vector3(D.StepsHalfWidth, (y1 - y0) / 2f, (D.StepsFoot - D.DoorThresholdOuter) / 2f);
        }

        // The steps as a world object of their own (PanelController makes and removes it), NOT under the door: a door
        // under a module is put on the Viewmodel layer by Constructable.SetupRenderers and lit by the interior sky,
        // while the steps are outside (Default, the biome's sky, like the membrane blocker). Never saved. The art is
        // MB_DoorSteps when the kit has it, else plain boxes; the colliders always come from the layout: the ramp (a
        // walk surface, as the Stairs' flights) and the two rails.
        public static GameObject BuildSteps(string name)
        {
            var root = new GameObject(name);
            root.SetActive(false);
            bool art = ModuleParts.HasArt(ModuleParts.DoorSteps);
            if (art)
                ModuleParts.Create(ModuleParts.DoorSteps, root.transform, 0, out _);
            var frame = new GameObject("StepsFrame").transform;
            frame.SetParent(root.transform, false);
            frame.localPosition = StepsOrigin;
            frame.localRotation = StepsTurn;
            var layout = StepsLayout;
            if (!art)
                ModuleParts.PlainStairs(layout, StairsLayout.PartStairs, frame);
            foreach (var box in layout.Boxes)
            {
                var go = new GameObject("Collider" + box.Name);
                go.transform.SetParent(frame, false);
                go.transform.localPosition = box.Centre;
                go.transform.localRotation = box.Rotation;
                go.AddComponent<BoxCollider>().size = box.Size;
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = LayerID.Default;
            var sky = root.AddComponent<SkyApplier>();
            sky.renderers = root.GetComponentsInChildren<Renderer>(true);
            sky.anchorSky = Skies.Auto;
            return root;
        }

        // The kit's MB_WallDock rounds the opening's top corners (r 0.80: centres (+-0.70, 1.90); measured from the FBX,
        // clear only to y 2.17 at x +-1.45 and 2.52 at +-1.2), where the collar's colliders leave the square corner open
        // and the player's head would clip into the art. One box per corner, turned 45 degrees about Z, with its inner
        // face on the arc's tangent at 45 degrees: it never reaches into the opening (a tangent lies outside the
        // circle) and leaves at most about 0.10 m of the art uncovered at the ends of the arc. Through the wall from
        // the inner face to the collar's outer edge. Kit art only (the plain wall's opening is square).
        public const float DockCornerRadius = 0.80f;

        private static void DockCorners(Transform model, float halfWidth, float top)
        {
            const float thick = 0.40f, length = 0.70f;
            float r = DockCornerRadius, z0 = D.WallInner, z1 = D.DoorCollarOuter;
            var normal = new Vector2(1f, 1f).normalized;
            foreach (float sx in new[] { -1f, 1f })
            {
                // the arc's centre and its 45-degree tangent point, then the box's middle half its thickness out
                var centre = new Vector2(halfWidth - r, top - r);
                var tangent = centre + normal * r;
                var middle = tangent + normal * (thick / 2f);
                var go = new GameObject(sx < 0f ? "CornerLeft" : "CornerRight");
                go.transform.SetParent(model, false);
                go.transform.localPosition = new Vector3(sx * middle.x, middle.y, (z0 + z1) / 2f);
                go.transform.localRotation = Quaternion.Euler(0f, 0f, sx * -45f);
                var collider = go.AddComponent<BoxCollider>();
                collider.size = new Vector3(length, thick, z1 - z0);
            }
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
