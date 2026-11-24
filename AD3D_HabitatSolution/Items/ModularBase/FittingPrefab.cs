#if SN
using Nautilus.Utility;
using System.Collections.Generic;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // The Module Arch, Inner Wall, Inner Door, Ladder Hatch and Open Floor prefabs (FittingController says where each
    // one's origin is). Each carries its kit parts, an AimTarget (a Useable trigger: Targeting takes triggers on that
    // layer only, the builder's own raycasts ignore them) for the builder to aim at when taking it down, and no static
    // collider of its own: those are in the owner module's HabitatShell. The inner door's leaves carry their colliders.
    //
    //   Habitat_Module<Fitting>   PrefabIdentifier, TechTag, LargeWorldEntity(Global), Constructable, SkyApplier,
    //                             FittingController
    //     Model                   the parts (and, for the Ladder Hatch, the LadderUse trigger)
    public static class FittingPrefab
    {
        public static GameObject Build(string classId, TechType techType, FittingKind kind)
        {
            var root = new GameObject(classId);
            root.SetActive(false);
            PrefabUtils.AddBasicComponents(root, classId, techType, LargeWorldEntity.CellLevel.Global);
            var model = new GameObject("Model").transform;
            model.SetParent(root.transform, false);

            var controller = root.AddComponent<FittingController>();
            controller.Kind = kind;
            controller.Model = model;
            var axisTurn = Quaternion.LookRotation(ModuleParts.SegmentAxis);   // segment frame: +Z along the segment

            switch (kind)
            {
                case FittingKind.Arch:
                {
                    // the owner's side, and the neighbour's side facing it (the neighbour's origin is 5 m out, turned round)
                    ModuleParts.Create(ModuleParts.WallConnection, model, -1, out _);
                    var far = new GameObject("Neighbour").transform;
                    far.SetParent(model, false);
                    far.localPosition = new Vector3(0f, 0f, D.Cell);
                    far.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    ModuleParts.Create(ModuleParts.WallConnection, far, -1, out _);
                    Aim(model, Quaternion.identity, new Vector3(0f, (D.FloorTop + D.BeamBottom) / 2f, D.Half), new Vector3(2f * D.Post, D.BeamBottom - D.FloorTop, 0.8f));
                    break;
                }
                case FittingKind.InnerWall:
                case FittingKind.InnerDoor:
                {
                    ModuleParts.Create(kind == FittingKind.InnerDoor ? ModuleParts.InnerDoor : ModuleParts.InnerWall, model, -1, out _);
                    controller.Tail = ModuleParts.Create(ModuleParts.InnerTail, model, -1, out _);
                    controller.NearPost = ModuleParts.Create(ModuleParts.InnerPost, model, -1, out _);
                    var farHolder = new GameObject("Far").transform;
                    farHolder.SetParent(model, false);
                    farHolder.localPosition = ModuleParts.SegmentAxis * D.Half;
                    ModuleParts.Create(ModuleParts.InnerPost, farHolder, -1, out _);
                    controller.FarPost = farHolder.gameObject;
                    controller.Tail.SetActive(false);
                    controller.NearPost.SetActive(false);
                    controller.FarPost.SetActive(false);
                    if (kind == FittingKind.InnerDoor)
                        Leaves(model, controller);
                    Aim(model, axisTurn, new Vector3(0f, (D.FloorTop + D.Ceiling) / 2f, (D.InnerStart + D.InnerEnd) / 2f),
                        new Vector3(2f * D.InnerHalfThick + 0.04f, D.Ceiling - D.FloorTop, D.InnerEnd - D.InnerStart));
                    break;
                }
                case FittingKind.Ladder:
                {
                    ModuleParts.Create(ModuleParts.FloorHatch, model, -1, out _);
                    ModuleParts.Create(ModuleParts.Ladder, model, -1, out _);
                    var lower = new GameObject("LowerModule").transform;
                    lower.SetParent(model, false);
                    lower.localPosition = new Vector3(0f, -D.Storey, 0f);
                    ModuleParts.Create(ModuleParts.RoofHatch, lower, -1, out _);
                    // the ladder to click (and to aim the builder at): the shaft from the lower floor to 1.2 m over the upper one
                    var use = new GameObject("LadderUse");
                    use.transform.SetParent(model, false);
                    use.layer = LayerID.Useable;
                    var box = use.AddComponent<BoxCollider>();
                    box.isTrigger = true;
                    float y0 = D.FloorTop - D.Storey, y1 = D.FloorTop + 1.2f;
                    box.center = new Vector3(D.HatchCentre0.x, (y0 + y1) / 2f, D.HatchCentre0.z);
                    box.size = new Vector3(2f * D.HatchHalf - 0.1f, y1 - y0, 2f * D.HatchHalf - 0.1f);
                    use.AddComponent<LadderUse>().Fitting = controller;
                    break;
                }
                case FittingKind.OpenFloor:
                {
                    // the edge of the opened slab on each walled side (MB_OpenFloorTrim, proposed in the stage 3 report;
                    // a plain box until the kit has it); hidden on Open sides
                    controller.Edges = new GameObject[4];
                    for (int s = 0; s < 4; s++)
                    {
                        controller.Edges[s] = ModuleParts.Create(ModuleParts.OpenFloorTrim, model, s, out _);
                        // what the builder aims at to put the floor back: a strip along each side's edge, the slab's own height
                        Aim(model, D.SideRotation(s), new Vector3(0f, (D.ShaftBottom + D.FloorTop) / 2f, D.WallInner - 0.15f), new Vector3(2f * D.WallInner, D.FloorTop - D.ShaftBottom, 0.30f));
                    }
                    break;
                }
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

            controller.Constructable = constructable;
            controller.Sky = sky;
            ModularBaseSystem.Log($"{classId} prefab built ({kind}; {ModuleParts.KitState})");
            return root;
        }

        // The two leaves, each under a mover at the piece origin with a box collider round its art; a leaf slides
        // 0.45 m away from the doorway's middle along the segment, into the wall beside it.
        private static void Leaves(Transform model, FittingController controller)
        {
            var leaves = new List<Transform>();
            var open = new List<Vector3>();
            foreach (var part in new[] { ModuleParts.InnerDoorLeafL, ModuleParts.InnerDoorLeafR })
            {
                var mover = new GameObject(part + "_Mover").transform;
                mover.SetParent(model, false);
                ModuleParts.Create(part, mover, -1, out _);
                var axis = ModuleParts.SegmentAxis;
                float sign = part == ModuleParts.InnerDoorLeafL ? -1f : 1f;
                if (ModuleParts.MeshBounds(mover, mover.worldToLocalMatrix, out var bounds))
                {
                    var box = mover.gameObject.AddComponent<BoxCollider>();
                    box.center = bounds.center;
                    box.size = bounds.size;
                    box.enabled = false;   // on once the door is finished
                    float c = Vector3.Dot(bounds.center, axis) - D.InnerDoorMiddle;
                    if (Mathf.Abs(c) > 0.05f)
                        sign = Mathf.Sign(c);
                }
                leaves.Add(mover);
                open.Add(axis * (sign * D.LeafSlide));
            }
            controller.Leaves = leaves.ToArray();
            controller.LeafOpen = open.ToArray();
        }

        private static void Aim(Transform model, Quaternion turn, Vector3 center, Vector3 size)
        {
            var aim = new GameObject("AimTarget");
            aim.transform.SetParent(model, false);
            aim.transform.localRotation = turn;
            aim.layer = LayerID.Useable;
            var box = aim.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = center;
            box.size = size;
        }
    }
}
#endif
