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
        // the Ladder Hatch's square frame and its edge pivots (FittingController.ShowEdge finds them by these names)
        public const string LadderSquare = "LadderSquare", LadderTurn = "LadderTurn";

        private static Transform Pivot(Transform parent, Vector3 at)
        {
            var pivot = new GameObject(LadderTurn).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = at;
            return pivot;
        }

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
            // The piece frame is fixed: a divider's +Z segment frame runs along Dims.SegmentDir (Unity -X, the table's
            // Blender +X), which is what its saved rotation means. The kit's measured axis only turns the art.
            var axisTurn = Quaternion.LookRotation(D.SegmentDir);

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
                    // what the builder aims at: the frame only (two jambs from the portal to the post, the lintel from
                    // the portal's top to the beam), never the portal, so items and the far module are aimed through it
                    float depth = 0.8f, jamb = D.Post - D.ConnectionHalfWidth, jambX = (D.Post + D.ConnectionHalfWidth) / 2f;
                    Aim(model, Quaternion.identity, new Vector3(-jambX, (D.FloorTop + D.BeamBottom) / 2f, D.Half), new Vector3(jamb, D.BeamBottom - D.FloorTop, depth));
                    Aim(model, Quaternion.identity, new Vector3(jambX, (D.FloorTop + D.BeamBottom) / 2f, D.Half), new Vector3(jamb, D.BeamBottom - D.FloorTop, depth));
                    Aim(model, Quaternion.identity, new Vector3(0f, (D.ConnectionTop + D.BeamBottom) / 2f, D.Half), new Vector3(2f * D.ConnectionHalfWidth, D.BeamBottom - D.ConnectionTop, depth));
                    break;
                }
                case FittingKind.InnerWall:
                case FittingKind.InnerDoor:
                {
                    // the art, turned from the kit's own axis onto the fixed one
                    var art = new GameObject("Art").transform;
                    art.SetParent(model, false);
                    art.localRotation = Quaternion.Euler(0f, Vector3.SignedAngle(ModuleParts.SegmentAxis, D.SegmentDir, Vector3.up), 0f);
                    ModuleParts.Create(kind == FittingKind.InnerDoor ? ModuleParts.InnerDoor : ModuleParts.InnerWall, art, -1, out _);
                    controller.Tail = ModuleParts.Create(ModuleParts.InnerTail, art, -1, out _);
                    controller.NearPost = ModuleParts.Create(ModuleParts.InnerPost, art, -1, out _);
                    var farHolder = new GameObject("Far").transform;
                    farHolder.SetParent(model, false);
                    farHolder.localPosition = D.SegmentDir * D.Half;
                    farHolder.localRotation = art.localRotation;
                    ModuleParts.Create(ModuleParts.InnerPost, farHolder, -1, out _);
                    controller.FarPost = farHolder.gameObject;
                    controller.Tail.SetActive(false);
                    controller.NearPost.SetActive(false);
                    controller.FarPost.SetActive(false);
                    float thick = 2f * D.InnerHalfThick + 0.04f;
                    if (kind == FittingKind.InnerDoor)
                    {
                        Leaves(art, controller);
                        // the frame only: the wall beside the doorway on each side and the header over it (the closed
                        // leaves are aimed at through their own colliders; the open doorway is aimed through)
                        Aim(model, axisTurn, new Vector3(0f, (D.FloorTop + D.Ceiling) / 2f, (D.InnerStart + D.InnerDoorFrom) / 2f),
                            new Vector3(thick, D.Ceiling - D.FloorTop, D.InnerDoorFrom - D.InnerStart));
                        Aim(model, axisTurn, new Vector3(0f, (D.FloorTop + D.Ceiling) / 2f, (D.InnerDoorTo + D.InnerEnd) / 2f),
                            new Vector3(thick, D.Ceiling - D.FloorTop, D.InnerEnd - D.InnerDoorTo));
                        Aim(model, axisTurn, new Vector3(0f, (D.InnerDoorTop + D.Ceiling) / 2f, D.InnerDoorMiddle),
                            new Vector3(thick, D.Ceiling - D.InnerDoorTop, D.InnerDoorTo - D.InnerDoorFrom));
                    }
                    else
                        Aim(model, axisTurn, new Vector3(0f, (D.FloorTop + D.Ceiling) / 2f, (D.InnerStart + D.InnerEnd) / 2f),
                            new Vector3(thick, D.Ceiling - D.FloorTop, D.InnerEnd - D.InnerStart));
                    break;
                }
                case FittingKind.Ladder:
                {
                    // Everything under the square frame: the piece's rotation carries the ladder's edge as a small extra
                    // angle, which the frame turns back (FittingController.ShowEdge), so what is inside stands square in
                    // the quadrant frame. The ladder and its use trigger are under pivots at the opening's centre, turned
                    // by the edge's quarter turns.
                    var square = new GameObject(LadderSquare).transform;
                    square.SetParent(model, false);
                    var c = D.HatchCentre0;
                    // the art, hidden while the upper module is left floating (FittingController.ApplyDerived)
                    var art = new GameObject("Art").transform;
                    art.SetParent(square, false);
                    controller.Art = art.gameObject;
                    ModuleParts.Create(ModuleParts.FloorHatch, art, -1, out _);
                    var ladderTurn = Pivot(art, c);
                    var ladder = ModuleParts.Create(ModuleParts.Ladder, ladderTurn, -1, out _);
                    ladder.transform.localPosition = -c;
                    var lower = new GameObject("LowerModule").transform;
                    lower.SetParent(art, false);
                    lower.localPosition = new Vector3(0f, -D.Storey, 0f);
                    ModuleParts.Create(ModuleParts.RoofHatch, lower, -1, out _);
                    // the ladder to click (and to aim the builder at): a thin box round the ladder itself, on the opening's
                    // edge, from the lower floor to 1.2 m over the upper one; the rest of the shaft stays clear
                    var useTurn = Pivot(square, c);
                    var use = new GameObject("LadderUse");
                    use.transform.SetParent(useTurn, false);
                    use.layer = LayerID.Useable;
                    var box = use.AddComponent<BoxCollider>();
                    box.isTrigger = true;
                    float y0 = D.FloorTop - D.Storey, y1 = D.FloorTop + 1.2f;
                    // in the pivot's space (the opening's centre)
                    Vector3 centre = new Vector3(D.HatchHalf - 0.05f, 0f, 0f), size = new Vector3(0.12f, 0f, 0.6f);
                    if (ModuleParts.MeshBounds(ladder.transform, ladderTurn.worldToLocalMatrix, out var lb))
                    {
                        centre = new Vector3(lb.center.x, 0f, lb.center.z);
                        size = new Vector3(Mathf.Max(lb.size.x, 0.08f) + 0.06f, 0f, Mathf.Max(lb.size.z, 0.08f) + 0.06f);
                    }
                    box.center = new Vector3(centre.x, (y0 + y1) / 2f, centre.z);
                    box.size = new Vector3(size.x, y1 - y0, size.z);
                    use.AddComponent<LadderUse>().Fitting = controller;
                    // while floating the hatch is closed and the ladder hidden: aim at the closed hatch on the floor instead
                    var closed = new GameObject("ClosedAim").transform;
                    closed.SetParent(square, false);
                    Aim(closed, Quaternion.identity, new Vector3(c.x, D.FloorTop + 0.01f, c.z), new Vector3(2f * D.HatchHalf, 0.04f, 2f * D.HatchHalf));
                    controller.ClosedAim = closed.gameObject;
                    closed.gameObject.SetActive(false);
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
                        // what the builder aims at to put the floor back: the trim itself (z 2.14 .. 2.20 against the wall,
                        // the slab's height) and 5 cm over the floor level, at the wall's foot, so it is still aimed at
                        // while the floor is drawn closed; nothing over the opening, no sight line through it is blocked
                        Aim(model, D.SideRotation(s), new Vector3(0f, (D.ShaftBottom + D.FloorTop + 0.05f) / 2f, D.WallInner - 0.03f),
                            new Vector3(2f * D.WallInner, D.FloorTop + 0.05f - D.ShaftBottom, 0.06f));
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

        // The two leaves, each under a mover at the art holder's origin with a box collider round its art and a
        // kinematic Rigidbody (our own moving part, not a buildable's root: FittingController moves it with
        // MovePosition so what it meets is pushed); a leaf slides 0.45 m away from the doorway's middle along the
        // kit's segment axis (the art holder's space), into the wall beside it.
        private static void Leaves(Transform art, FittingController controller)
        {
            var leaves = new List<Transform>();
            var open = new List<Vector3>();
            var axis = ModuleParts.SegmentAxis;
            foreach (var part in new[] { ModuleParts.InnerDoorLeafL, ModuleParts.InnerDoorLeafR })
            {
                var mover = new GameObject(part + "_Mover").transform;
                mover.SetParent(art, false);
                ModuleParts.Create(part, mover, -1, out _);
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
                mover.gameObject.AddComponent<DoorLeaf>();   // BuilderSnap refuses any piece placed on it
                var body = mover.gameObject.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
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
