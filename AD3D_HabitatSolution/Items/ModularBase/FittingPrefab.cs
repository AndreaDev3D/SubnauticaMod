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
        public const string HatchArt = "HatchArt";   // the holders of MB_FloorHatch and MB_RoofHatch (FittingController.ShowEdge)
        public const string StairsArt = "StairsArt";   // the Stairs' art, mirrored in X for one hand (FittingController.ShowStairs)
        public const string StairsAim = "StairsAim", StairsAimMirror = "StairsAimMirror";   // the aim targets of each hand
        private const float AimProud = 0.05f;

        private static Transform Pivot(Transform parent, Vector3 at)
        {
            var pivot = new GameObject(LadderTurn).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = at;
            return pivot;
        }

        public static GameObject Build(string classId, TechType techType, FittingKind kind)
        {
            var root = ModularBaseSystem.NewPrefabRoot(classId);   // inactive; destroyed if the build throws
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
                    // the hatch floor and roof under holders FittingController.ShowEdge mirrors in quadrants 1 and 3
                    ModuleParts.Create(ModuleParts.FloorHatch, art, -1, out _).name = HatchArt;
                    var ladderTurn = Pivot(art, c);
                    var ladder = ModuleParts.Create(ModuleParts.Ladder, ladderTurn, -1, out _);
                    ladder.transform.localPosition = -c;
                    var lower = new GameObject("LowerModule").transform;
                    lower.SetParent(art, false);
                    lower.localPosition = new Vector3(0f, -D.Storey, 0f);
                    ModuleParts.Create(ModuleParts.RoofHatch, lower, -1, out _).name = HatchArt;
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
                case FittingKind.RoofHatch:
                {
                    // Stage 7: origin at the ROOM's origin, turned to the quadrant (as a Ladder Hatch's, one storey
                    // down): the room's roof with the opening (MB_RoofHatch, in its place; the module hides MB_Roof while
                    // the hatch is finished), mirrored in quadrants 1 and 3 (FittingController.ShowRoofHatch); the
                    // collar with its closed lid over the opening; the short ladder in the room. The art is hidden if a
                    // module stands on the room (FittingController.ApplyDerived).
                    var c = D.HatchCentre0;
                    var art = new GameObject("Art").transform;
                    art.SetParent(model, false);
                    controller.Art = art.gameObject;
                    ModuleParts.Create(ModuleParts.RoofHatch, art, -1, out _).name = HatchArt;
                    ModuleParts.Create(ModuleParts.RoofHatchCollar, art, -1, out _);
                    var ladder = ModuleParts.Create(ModuleParts.RoofLadder, art, -1, out _);
                    // the collar's solid box over the roof (the player bumps into it and stands on it)
                    var solid = new GameObject("CollarCollider");
                    solid.transform.SetParent(art, false);
                    solid.layer = LayerID.Default;
                    var collar = solid.AddComponent<BoxCollider>();
                    collar.center = new Vector3(c.x, (D.RoofTop + RoofHatchCollarTop) / 2f, c.z);
                    collar.size = new Vector3(2f * RoofHatchUse.CollarHalf, RoofHatchCollarTop - D.RoofTop, 2f * RoofHatchUse.CollarHalf);
                    // in the room: the ladder to click (and to aim the builder at), from the floor to the ceiling
                    Vector3 centre = new Vector3(c.x + D.HatchHalf - 0.05f, 0f, c.z), size = new Vector3(0.12f, 0f, 0.6f);
                    if (ModuleParts.MeshBounds(ladder.transform, model.worldToLocalMatrix, out var lb))
                    {
                        centre = new Vector3(lb.center.x, 0f, lb.center.z);
                        size = new Vector3(Mathf.Max(lb.size.x, 0.08f) + 0.06f, 0f, Mathf.Max(lb.size.z, 0.08f) + 0.06f);
                    }
                    var insideUse = UseBox(art, "RoofHatchInside", new Vector3(centre.x, (D.FloorTop + D.Ceiling) / 2f, centre.z), new Vector3(size.x, D.Ceiling - D.FloorTop, size.z))
                        .AddComponent<RoofHatchUse>();
                    insideUse.Fitting = controller;
                    insideUse.Inside = true;
                    // on the roof: round the collar and its lid, a little proud of the solid box
                    var outside = UseBox(art, "RoofHatchOutside", new Vector3(c.x, (D.RoofTop + RoofHatchCollarTop + 0.05f) / 2f, c.z),
                        new Vector3(2f * RoofHatchUse.CollarHalf + 0.06f, RoofHatchCollarTop + 0.05f - D.RoofTop, 2f * RoofHatchUse.CollarHalf + 0.06f));
                    var outsideUse = outside.AddComponent<RoofHatchUse>();
                    outsideUse.Fitting = controller;
                    outsideUse.Inside = false;
                    break;
                }
                case FittingKind.OpenFloor:
                {
                    // Stage 4: no art of its own (the upper module draws the slab's trims and cut caps from what is
                    // open). What the builder aims at to put the floor back, 5 cm over the floor level and the slab's
                    // depth, so it is still aimed at while the floor is drawn closed; nothing over the opening.
                    // A whole Open Floor (saved before stage 4, origin at the module's origin): at each wall's foot.
                    var whole = new GameObject("AimWhole").transform;
                    whole.SetParent(model, false);
                    for (int s = 0; s < 4; s++)
                        Aim(whole, D.SideRotation(s), new Vector3(0f, (D.ShaftBottom + D.FloorTop + 0.05f) / 2f, D.WallInner - 0.03f),
                            new Vector3(2f * D.WallInner, D.FloorTop + 0.05f - D.ShaftBottom, 0.06f));
                    whole.gameObject.SetActive(false);
                    controller.AimWhole = whole.gameObject;
                    // a quarter (origin at its centre, quadrant 0's frame): round the opening's field, -0.95 .. 1.25 on
                    // both axes (the module's -2.20 .. 0)
                    var quarter = new GameObject("AimQuarter").transform;
                    quarter.SetParent(model, false);
                    controller.AimQuarter = quarter.gameObject;
                    // and the outline the ghost shows (hidden on the piece itself)
                    var ghost = new GameObject("GhostOnly").transform;
                    ghost.SetParent(model, false);
                    controller.GhostOnly = ghost.gameObject;
                    var outline = new KitMesh();
                    float lo = D.HatchOffset - D.WallInner, hi = D.HatchOffset, mid = (lo + hi) / 2f, span = hi - lo;
                    float aimY = (D.ShaftBottom + D.FloorTop + 0.05f) / 2f, aimH = D.FloorTop + 0.05f - D.ShaftBottom;
                    for (int e = 0; e < 4; e++)
                    {
                        var r = D.SideRotation(e);
                        // edge e: the side of the field the quarter frame's side e faces (+Z, +X, -Z, -X)
                        var c = r * new Vector3(0f, 0f, 1f);
                        var centre = new Vector3(mid, 0f, mid) + new Vector3(c.x * span / 2f, 0f, c.z * span / 2f);
                        Aim(quarter, r, Quaternion.Inverse(r) * new Vector3(centre.x, aimY, centre.z), new Vector3(span, aimH, 0.10f));
                        outline.Box(ModuleParts.Navy(), Quaternion.Inverse(r) * new Vector3(centre.x, D.FloorTop + 0.03f, centre.z), new Vector3(span, 0.06f, 0.06f), r);
                    }
                    outline.Build(ghost, "Outline");
                    break;
                }
                case FittingKind.Railing:
                {
                    // as an inner wall: the art turned from the kit's own axis onto the fixed one; posts at the node and
                    // at the far end, shown where HabitatSystem decides
                    var art = new GameObject("Art").transform;
                    art.SetParent(model, false);
                    art.localRotation = Quaternion.Euler(0f, Vector3.SignedAngle(ModuleParts.SegmentAxis, D.SegmentDir, Vector3.up), 0f);
                    ModuleParts.Create(ModuleParts.Railing, art, -1, out _);
                    controller.NearPost = ModuleParts.Create(ModuleParts.RailingPost, art, -1, out _);
                    var farHolder = new GameObject("Far").transform;
                    farHolder.SetParent(model, false);
                    farHolder.localPosition = D.SegmentDir * D.Half;
                    farHolder.localRotation = art.localRotation;
                    ModuleParts.Create(ModuleParts.RailingPost, farHolder, -1, out _);
                    controller.FarPost = farHolder.gameObject;
                    controller.NearPost.SetActive(false);
                    controller.FarPost.SetActive(false);
                    Aim(model, axisTurn, new Vector3(0f, D.FloorTop + D.RailingHeight / 2f, D.Half / 2f),
                        new Vector3(0.14f, D.RailingHeight, D.Half - 0.1f));
                    break;
                }
                case FittingKind.Stairs:
                {
                    // the stairs frame (StairsLayout): origin at the half's middle at the upper module's slab bottom, +Z
                    // the first flight's climb, +X the player's side; mirrored in X for the other direction (ShowStairs)
                    var layout = StairsLayout.Interior();
                    var art = new GameObject(StairsArt).transform;
                    art.SetParent(model, false);
                    controller.Art = art.gameObject;
                    foreach (var (part, plainPart) in new[] { (ModuleParts.Stairs, StairsLayout.PartStairs), (ModuleParts.StairsGuard, StairsLayout.PartGuard), (ModuleParts.StairsLining, (string)null) })
                    {
                        if (plainPart == null && !ModuleParts.HasArt(part))
                            continue;   // the lining: kit only (StairsLayout.Lined only with it, or inside MB_Stairs)
                        if (ModuleParts.HasArt(part))
                        {
                            // the kit models them in the LOWER module's space, as the stairs in side 0's half climbing
                            // towards +X (stage4-report.md): that frame is the stairs frame at (0, 3.5, 1.1) turned to +X
                            var holder = new GameObject(part + "_Frame").transform;
                            holder.SetParent(art, false);
                            var kitFrame = Quaternion.LookRotation(Vector3.right);
                            holder.localRotation = Quaternion.Inverse(kitFrame);
                            holder.localPosition = Quaternion.Inverse(kitFrame) * -new Vector3(0f, D.Storey, D.HalfCentre);
                            ModuleParts.Create(part, holder, -1, out _);
                        }
                        else
                            ModuleParts.PlainStairs(layout, plainPart, art);
                    }
                    // the builder's aim (fix pass B2): the walk surfaces only (ramps and landings, as thick as their
                    // colliders), one set per hand (ShowStairs switches them; triggers are never mirrored by scale), so
                    // the hand and the builder reach through the well and past the flights
                    foreach (bool mirrored in new[] { false, true })
                    {
                        var set = new GameObject(mirrored ? StairsAimMirror : StairsAim).transform;
                        set.SetParent(model, false);
                        foreach (var box in layout.Boxes)
                            if (box.Walk)
                            {
                                // fix pass 2 N2: 5 cm proud of the walk surface and of the underside, so the trigger
                                // wins Targeting's equal-distance tie with the still solid upper floor (an unfinished
                                // piece seen from upstairs) and with the lower ceiling (from below)
                                var c = new Vector3(mirrored ? -box.Centre.x : box.Centre.x, box.Centre.y, box.Centre.z);
                                Aim(set, box.Rotation, Quaternion.Inverse(box.Rotation) * c, box.Size + new Vector3(0f, 2f * AimProud, 0f));
                            }
                        set.gameObject.SetActive(!mirrored);
                    }
                    // fix pass B11: holds the build short of the end while the player is in the stairs' space (a child,
                    // so Constructable.SetState(false) leaves it running)
                    var guardHolder = new GameObject("StairsBuildGuard");
                    guardHolder.transform.SetParent(root.transform, false);
                    guardHolder.AddComponent<StairsBuildGuard>().Fitting = controller;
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

        // stage 7: the top of the Roof Hatch's collar with its lid (MB_RoofHatchCollar, room frame; the kit's first model:
        // the crown at 3.70, the lid to 3.755, its grab bars to 3.777)
        public const float RoofHatchCollarTop = 3.755f;

        // a use trigger (Useable layer: Targeting takes it, the builder aims at it to take the piece down)
        private static GameObject UseBox(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.layer = LayerID.Useable;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = center;
            box.size = size;
            return go;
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
