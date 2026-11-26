#if SN
using System;
using System.Collections.Generic;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // A Module Arch, Inner Wall, Inner Door, Ladder Hatch or Open Floor. Like a panel, nothing about its place is saved:
    // it is read back from where the piece stands, relative to the module it belongs to (its owner), and it is saved as
    // a child of that module.
    //   Arch        origin at the owner's origin, turned to the owner's side (shown on both modules of that side)
    //   Ladder      origin at the UPPER module's origin, turned to the quadrant of the opening
    //   Open Floor  stage 4: origin at the centre of the UPPER module's quarter (Dims.HatchCentre(q)), turned to it;
    //               one saved before stage 4 stands at the module's origin: it is read back as all four quarters (Side -1)
    //   Stairs      origin at the middle of the half's field (Dims.HalfCentre towards side h) in the UPPER module, at its
    //               slab bottom, +Z the way the first flight climbs (along the half); the stairs' hand (which side the
    //               player gets on) follows from the half, so the art is mirrored for one of the two directions
    //   Railing     a divider (below) that is 1.1 m high
    //   dividers    origin at the segment's NODE (the line's midpoint: the module's centre or a side's middle), at
    //               floor level, turned so the fixed piece axis Dims.SegmentDir (Unity -X) runs along the segment
    //               (the art under it is turned from the kit's own measured axis onto that one).
    //               A segment on a module line (a shared side) belongs to one of its two modules: a finished one, and
    //               of two the one with the smaller identifier (HabitatSystem.Owner); both count it.
    // The static colliders of a divider are in its owner's HabitatShell (so wall furniture hangs on it); the door's
    // two leaves carry their own colliders and kinematic rigidbodies and slide open when the player comes within 2 m.
    public class FittingController : MonoBehaviour, IConstructable
    {
        public static readonly List<FittingController> All = new List<FittingController>();

        // set by FittingPrefab
        public FittingKind Kind;
        public Constructable Constructable;
        public SkyApplier Sky;
        public Transform Model;
        public GameObject Tail, NearPost, FarPost;   // dividers
        public Transform[] Leaves;                    // inner door: the movers, each with a kinematic Rigidbody
        public Vector3[] LeafOpen;                    // each leaf's open offset, in its parent's (the art holder's) space
        public GameObject Art;                        // ladder hatch: its art (hatch frame, ladder, the roof hatch below)
        public GameObject ClosedAim;                  // ladder hatch: the aim target over the closed hatch while floating
        public GameObject AimWhole, AimQuarter;       // open floor: the aim targets of a whole (pre stage 4) or a quarter piece
        public GameObject GhostOnly;                  // drawn on the builder's ghost only (an Open Floor has no art of its own)

        // read back from where it stands
        [NonSerialized] public ModuleController Module;
        [NonSerialized] public PlatformController Platform;   // stage 6: a Railing on a Base Platform's deck (Module null)
        [NonSerialized] public int Side = -1;          // Arch: the owner's side; Ladder, Open Floor: the quadrant (Open
                                                       // Floor -1: all four, a piece from before stage 4); Stairs: the half
        [NonSerialized] public int StairsDir = -1;     // Stairs: the module side the first flight climbs towards
        [NonSerialized] public bool Mirror;            // Stairs: the art mirrored (the player's side is the frame's -X)
        [NonSerialized] public int Edge;               // Ladder: the opening's edge the ladder stands on (see LadderRotation)
        [NonSerialized] public int LineSide = -1;      // divider on a module line: the owner's side it lies on
        [NonSerialized] public int FarSide = -1;       // divider on a half line: the owner's side whose middle it ends at
        [NonSerialized] public Vector3 NodeLocal;      // divider: the node in the owner's space
        [NonSerialized] public int Dir = -1;           // divider: SideDir index of its direction, owner's space

        // derived by HabitatSystem.Recompute
        [NonSerialized] public bool ShowTail, ShowNearPost, ShowFarPost;
        // a Railing on a deck (PlatformSystem.DeriveRailings): where it is drawn against its saved segment, in its own
        // frame: moved DeckShift across (onto the rim's flat top of an outer side) and DeckLength long; a module's
        // railing always (0, 0, 0) and D.Half, as saved
        [NonSerialized] public Vector3 DeckShift;
        [NonSerialized] public float DeckLength = D.Half;

        public bool DeckPosed => DeckShift != Vector3.zero || Mathf.Abs(DeckLength - D.Half) > 1e-4f;
        public Vector3 DrawnNodeWorld => transform.position + transform.rotation * DeckShift;
        public Vector3 DrawnFarWorld => transform.position + transform.rotation * (DeckShift + D.SegmentDir * DeckLength);

        // the railing drawn moved and stretched along its run (the model, the Constructable's build copy while it is
        // being built, or the builder's ghost): the art and the near post moved across, the rail scaled along its run
        // about the node, the far post at the end, the aim target with them. (0, 0, 0) and D.Half: the prefab's layout.
        public static void PoseRailing(Transform model, Vector3 shift, float length)
        {
            if (model == null)
                return;
            var art = model.Find("Art");
            if (art != null)
            {
                art.localPosition = shift;
                var rail = art.Find(ModuleParts.Railing);
                if (rail != null)
                {
                    // the rail's run in the art's frame is the kit's own axis (the art is turned from it onto SegmentDir)
                    var a = ModuleParts.SegmentAxis;
                    float s = length / D.Half - 1f;
                    rail.localScale = new Vector3(1f + s * Mathf.Abs(a.x), 1f + s * Mathf.Abs(a.y), 1f + s * Mathf.Abs(a.z));
                }
            }
            var far = model.Find("Far");
            if (far != null)
                far.localPosition = shift + D.SegmentDir * length;
            foreach (Transform child in model)
                if (child.name == "AimTarget")
                    child.localPosition = shift;
        }

        public void SetDeckPose(Vector3 shift, float length)
        {
            DeckShift = shift;
            DeckLength = length;
            PoseRailing(Model, shift, length);
            PoseRailing(BuildCopy, shift, length);
        }

        private bool _destroyed;
        private float _nextSecond;
        private string _lastRefusal;
        private float _nextRefusalLog;
        private float _open;

        public bool IsFinished => !_destroyed && Constructable != null && Constructable.constructed;
        public bool IsDivider => Kind == FittingKind.InnerWall || Kind == FittingKind.InnerDoor;
        // a piece on a 2.5 m segment of the line grid: the dividers and the railing
        public bool IsSegment => IsDivider || Kind == FittingKind.Railing;
        // a piece in the slab between a module and the one under it
        public bool IsFloorPiece => Kind == FittingKind.Ladder || Kind == FittingKind.OpenFloor || Kind == FittingKind.Stairs;
        // L1: an Open Floor or Stairs in a floor whose finished Ladder Hatch HabitatSystem keeps (FloorState Hatch): it
        // opens nothing; it is drawn, aimed at and removed (refunded) as usual
        public bool IdleUnderHatch => (Kind == FittingKind.OpenFloor || Kind == FittingKind.Stairs) && Module != null && Module.FloorState == SlabState.Hatch;
        // the upper module's quarters this piece opens (module space)
        public int[] OpenQuarters => Kind == FittingKind.OpenFloor ? (Side >= 0 ? new[] { Side } : new[] { 0, 1, 2, 3 })
            : Kind == FittingKind.Stairs && Side >= 0 ? D.HalfQuadrants(Side) : new int[0];
        public bool OnModuleLine => LineSide >= 0;

        public string FullId
        {
            get
            {
                var identifier = GetComponent<PrefabIdentifier>();
                return identifier != null && !string.IsNullOrEmpty(identifier.Id) ? identifier.Id : "";
            }
        }

        public string Id
        {
            get
            {
                var id = FullId;
                return id.Length > 0 ? id.Substring(0, Math.Min(8, id.Length)) : "(no id)";
            }
        }

        public string Name
        {
            get
            {
                switch (Kind)
                {
                    case FittingKind.Arch: return "Module Arch";
                    case FittingKind.InnerWall: return "Inner Wall";
                    case FittingKind.InnerDoor: return "Inner Door";
                    case FittingKind.Ladder: return "Ladder Hatch";
                    case FittingKind.Railing: return "Railing";
                    case FittingKind.Stairs: return "Stairs";
                    case FittingKind.RoofHatch: return "Roof Hatch";
                    default: return "Open Floor";
                }
            }
        }

        // the Constructable's copy of the model ("Model(Clone)" under the root), drawn while unfinished; null otherwise
        public Transform BuildCopy => Model != null ? transform.Find(Model.name + "(Clone)") : null;

        // world ends of a divider's segment
        public Vector3 NodeWorld => transform.position;
        public Vector3 FarWorld => transform.position + transform.rotation * D.SegmentDir * D.Half;

        // ---------------------------------------------------------------- the ladder's edge (stage 4)
        // A Ladder Hatch's ladder stands on one of the opening's four edges: edge 0 is the one towards the module's
        // middle (as MB_Ladder is modelled), edge e the ladder turned by e quarter turns (D.SideRotation(e)) about the
        // opening's centre. Nothing but the transform is saved, so the edge is kept in the piece's rotation: the piece
        // is turned to the quadrant and then a further EdgeStep degrees per edge (0, 4, 8 or 12). The quadrant (the
        // nearest quarter turn) reads back as before and a hatch saved before stage 4 reads back as edge 0, as it was.
        // Everything inside is drawn and measured in the clean quadrant frame (Frame): the piece's model is turned back
        // by the small angle (ShowEdge).
        public const float EdgeStep = 4f;

        public static Quaternion LadderRotation(Quaternion upper, int quadrant, int edge) =>
            upper * D.SideRotation(quadrant) * Quaternion.Euler(0f, EdgeStep * edge, 0f);

        // the edge kept in a rotation relative to the module, read against its quadrant
        public static int EdgeOf(Quaternion relative, int quadrant) =>
            Mathf.Clamp(Mathf.RoundToInt(Mathf.DeltaAngle(90f * quadrant, relative.eulerAngles.y) / EdgeStep), 0, 3);

        // the quadrant frame (module turned to the quadrant): what ExitLocal, the ladder art and the opening are in
        public Quaternion Frame => (Kind == FittingKind.Ladder || Kind == FittingKind.RoofHatch) && Module != null && Side >= 0
            ? Module.transform.rotation * D.SideRotation(Side) : transform.rotation;

        // A Ladder Hatch's model (or the builder's ghost copy of it) drawn for this edge: the model turned back by the
        // small angle, the ladder and its use trigger turned about the opening's centre
        // Kit last pass: in quadrants 1 and 3 the hatch floor and roof (only those: not the ladder, its use trigger or
        // the colliders) are mirrored across the quadrant frame's diagonal (x <-> z) instead of standing a quarter turn
        // off, so the floor's hexagons and the ceiling's oblong fixtures run as in the other modules (the module frame
        // then sees quadrant 0's art mirrored in z, or in x, as ModulePrefab's quarters). The opening is centred on
        // that diagonal and both parts are symmetric across it (checked on the kit: the hatch floor exactly, the hatch
        // roof but for its fixtures), so the opening, its hazard rim and the ladder's four edges stay where they were.
        public static void ShowEdge(Transform model, int edge, int quadrant)
        {
            if (model == null)
                return;
            var square = model.Find(FittingPrefab.LadderSquare);
            if (square == null)
                return;
            square.localRotation = Quaternion.Euler(0f, -EdgeStep * edge, 0f);
            bool swap = quadrant == 1 || quadrant == 3;
            foreach (var t in square.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == FittingPrefab.LadderTurn)
                    t.localRotation = D.SideRotation(edge);
                else if (t.name == FittingPrefab.HatchArt)
                {
                    // x <-> z: a quarter turn of a copy mirrored in x
                    t.localRotation = swap ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
                    t.localScale = swap ? new Vector3(-1f, 1f, 1f) : Vector3.one;
                }
            }
        }

        // Stage 7: a Roof Hatch's roof with the opening (MB_RoofHatch) mirrored across the quadrant frame's diagonal in
        // quadrants 1 and 3, as the Ladder Hatch's (ShowEdge), so its ceiling fixtures run as in the other modules; the
        // collar, the ladder and the triggers stay as they are (the opening is centred on that diagonal)
        // drawRoof false (the unfinished piece's build copy and the builder's ghost, reviews of 40a95b7 and 46ec1f2): no
        // roof of its own, since the room
        // still draws MB_Roof in the same place until the hatch is finished and the two would flicker; the collar and
        // the ladder are drawn
        public static void ShowRoofHatch(Transform model, int quadrant, bool drawRoof = true)
        {
            if (model == null)
                return;
            bool swap = quadrant == 1 || quadrant == 3;
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name == FittingPrefab.HatchArt)
                {
                    t.localRotation = swap ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
                    t.localScale = swap ? new Vector3(-1f, 1f, 1f) : Vector3.one;
                    if (t.gameObject.activeSelf != drawRoof)
                        t.gameObject.SetActive(drawRoof);
                }
        }

        public string Slot
        {
            get
            {
                if (Module == null)
                    return Platform != null ? $"on Base Platform {Platform.Id} (outdoors)" : "no module";
                switch (Kind)
                {
                    case FittingKind.Arch: return $"module {Module.Id} side {Side}";
                    case FittingKind.Ladder: return $"upper module {Module.Id} quadrant {Side}, ladder edge {Edge}";
                    case FittingKind.OpenFloor: return Side >= 0 ? $"upper module {Module.Id} quarter {Side}" : $"upper module {Module.Id}, the whole floor (saved before stage 4)";
                    case FittingKind.Stairs: return $"upper module {Module.Id} half {Side}, climbing towards side {StairsDir}{(Mirror ? ", mirrored" : "")}";
                    case FittingKind.RoofHatch: return $"module {Module.Id} roof quadrant {Side}{(Module.Above != null ? ", a module stacked on it (the hatch is closed)" : "")}";
                    default:
                        return $"module {Module.Id} " + (OnModuleLine ? $"module line on side {LineSide}" : $"half line to side {FarSide}") +
                            $", node ({NodeLocal.x:0.0}, {NodeLocal.z:0.0}) dir {Dir}";
                }
            }
        }

        private void Awake()
        {
            All.Add(this);
            HabitatSystem.MarkDirty();
        }

        // The Stairs' art (or the builder's ghost copy of it) for this hand: the frame's +X is the side the player gets
        // on and off; mirrored, the art is turned over in X (the colliders are worked out mirrored, never scaled)
        public static void ShowStairs(Transform model, bool mirror)
        {
            if (model == null)
                return;
            var art = model.Find(FittingPrefab.StairsArt);
            if (art != null)
                art.localScale = new Vector3(mirror ? -1f : 1f, 1f, 1f);
            var aim = model.Find(FittingPrefab.StairsAim);
            var aimMirror = model.Find(FittingPrefab.StairsAimMirror);
            if (aim != null && aim.gameObject.activeSelf == mirror)
                aim.gameObject.SetActive(!mirror);
            if (aimMirror != null && aimMirror.gameObject.activeSelf != mirror)
                aimMirror.gameObject.SetActive(mirror);
        }

        // the Stairs' hand: is the side the player gets on (the module's middle, away from side h) the frame's -X?
        public static bool StairsMirror(Quaternion relative, int half) =>
            Vector3.Dot(relative * Vector3.right, -D.SideDir[half]) < 0f;

        // Review fix F1: a fitting read back from a save starts active, unparented, at the world origin, maybe before the
        // saver puts it in place: nothing is resolved from the transform until the pose is real
        [NonSerialized] private bool _stateSeen;

        public bool PoseIsReal => ModularBaseSystem.PoseIsReal(this, _stateSeen, true);

        private void Start()
        {
            // the outline an Open Floor's ghost shows: never on the piece itself
            try
            {
                if (GhostOnly != null)
                    GhostOnly.SetActive(false);
                if (!PoseIsReal)
                {
                    ModularBaseSystem.Log($"{Name} {Id} started before its saved pose arrived (at {transform.position}, no parent): resolved when it is in place");
                    return;
                }
                Resolve("start");
                ApplyDerived();
                ModularBaseSystem.Log($"{Name} {Id} started at {transform.position}: {Slot}, finished {IsFinished}");
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"fitting.Start.{GetInstanceID()}", $"{Name} {Id} Start failed: {ex}");
            }
        }

        private void OnDestroy()
        {
            _destroyed = true;
            All.Remove(this);
            if (Platform != null)
                PlatformSystem.MarkDirty();
            HabitatSystem.MarkDirty();
        }

        // ---------------------------------------------------------------- where it stands

        public bool Resolve(string when)
        {
            if (!PoseIsReal)
                return false;   // F1: at the origin before the saved pose arrives it could only find a wrong module
            ModuleController found = null;
            int side = -1, lineSide = -1, farSide = -1, dir = -1, edge = 0, stairsDir = -1;
            bool mirror = false;
            Vector3 node = Vector3.zero;
            if (IsSegment)
            {
                // the stable owner among the modules whose segment this is (two on a module line): a finished one
                // before an unfinished one, then the smaller identifier. Checked again every second, so a piece read
                // back before its second module has loaded ends up under the same owner as before the save.
                foreach (var m in ModuleController.All)
                {
                    if (m == null || !SegmentIn(m, out var n, out var d, out var ls, out var fs))
                        continue;
                    if (found == null || (m.IsFinished && !found.IsFinished) || (m.IsFinished == found.IsFinished && HabitatSystem.Owner(m, found) == m))
                    {
                        found = m;
                        node = n;
                        dir = d;
                        lineSide = ls;
                        farSide = fs;
                    }
                }
            }
            else
            {
                float best = 0.1f;
                foreach (var m in ModuleController.All)
                {
                    if (m == null)
                        continue;
                    float dist = Vector3.Distance(m.transform.position, transform.position);
                    if (dist < best)
                    {
                        best = dist;
                        found = m;
                    }
                }
                if (found != null)
                {
                    var relative = Quaternion.Inverse(found.transform.rotation) * transform.rotation;
                    side = ((Mathf.RoundToInt(relative.eulerAngles.y / 90f) % 4) + 4) % 4;
                    if (Kind == FittingKind.Ladder)
                        edge = EdgeOf(relative, side);
                    else if (Kind == FittingKind.OpenFloor || Kind == FittingKind.Stairs)
                        side = -1;   // at the module's origin: an Open Floor saved before stage 4, the whole floor
                }
                else if (Kind == FittingKind.OpenFloor || Kind == FittingKind.Stairs)
                {
                    // stage 4: at a quarter's centre (Open Floor) or a half's middle (Stairs), at the slab bottom
                    foreach (var m in ModuleController.All)
                    {
                        if (m == null)
                            continue;
                        var local = m.LocalOf(transform.position);
                        if (Mathf.Abs(local.y) > 0.1f)
                            continue;
                        for (int i = 0; i < 4 && found == null; i++)
                        {
                            var at = Kind == FittingKind.OpenFloor ? D.HatchCentre(i) : D.SideDir[i] * D.HalfCentre;
                            if (new Vector2(local.x - at.x, local.z - at.z).sqrMagnitude < 0.01f)
                            {
                                found = m;
                                side = i;
                            }
                        }
                        if (found != null)
                            break;
                    }
                    if (found != null && Kind == FittingKind.Stairs)
                    {
                        var relative = Quaternion.Inverse(found.transform.rotation) * transform.rotation;
                        stairsDir = D.SideOf(relative * Vector3.forward);
                        mirror = StairsMirror(relative, side);
                        if (stairsDir == side || stairsDir == D.Opposite(side))
                            ModularBaseSystem.WarnLimited("stairs.dir", $"Stairs {Id}: turned across its half (climbing towards side {stairsDir} in half {side})");
                    }
                }
            }
            if (found == null)
            {
                if (Module != null)
                    ModularBaseSystem.Warn($"{Name} {Id} ({when}): its module is gone");
                Module = null;
                Side = LineSide = FarSide = Dir = StairsDir = -1;
                // stage 6: a railing on a Base Platform's deck stands on its own, outdoors
                if (Kind == FittingKind.Railing)
                    return PlatformSystem.TakeRailing(this, when);
                return false;
            }
            if (Platform != null)
            {
                ModularBaseSystem.Log($"{Name} {Id} ({when}): now in module {found.Id}, no longer on Base Platform {Platform.Id}");
                Platform = null;
                PlatformSystem.KeepRailColliders(this);
                PlatformSystem.MarkDirty();
            }
            // the model and the build copy of it (Constructable.InitializeModelCopy copies the model in SetState(false),
            // before this piece's Start and before this call: the copy is drawn while it is being built or taken down,
            // and after loading a half-built piece; fix pass A1, B10). Cheap, so always.
            if (Kind == FittingKind.Ladder)
            {
                ShowEdge(Model, edge, side);
                ShowEdge(BuildCopy, edge, side);
            }
            if (Kind == FittingKind.Stairs)
            {
                ShowStairs(Model, mirror);
                ShowStairs(BuildCopy, mirror);
            }
            if (Kind == FittingKind.RoofHatch)
            {
                ShowRoofHatch(Model, side);
                ShowRoofHatch(BuildCopy, side, false);
            }
            if (Kind == FittingKind.OpenFloor)
            {
                if (AimWhole != null && AimWhole.activeSelf != (side < 0))
                    AimWhole.SetActive(side < 0);
                if (AimQuarter != null && AimQuarter.activeSelf != (side >= 0))
                    AimQuarter.SetActive(side >= 0);
            }
            if (found != Module || side != Side || lineSide != LineSide || farSide != FarSide || dir != Dir || node != NodeLocal || edge != Edge
                || stairsDir != StairsDir || mirror != Mirror)
            {
                Module = found;
                Side = side;
                Edge = edge;
                StairsDir = stairsDir;
                Mirror = mirror;
                LineSide = lineSide;
                FarSide = farSide;
                Dir = dir;
                NodeLocal = node;
                HabitatSystem.MarkDirty();
            }
            if (transform.parent != found.transform)
            {
                string from = transform.parent != null ? transform.parent.name : "nothing";
                transform.SetParent(found.transform, true);
                ModularBaseSystem.Log($"{Name} {Id} ({when}): moved from '{from}' under module {found.Id} ({Slot}); it is saved with it");
            }
            if (Constructable != null && !Constructable.IsInside())
                Constructable.SetIsInside(true);
            return true;
        }

        // Is this divider's segment one of module m's? Its node must be m's centre or the middle of one of m's sides,
        // on m's floor level; from the centre it runs to a side's middle (a half line), from a side's middle along that
        // side to a corner (a module line).
        public bool SegmentIn(ModuleController m, out Vector3 node, out int dir, out int lineSide, out int farSide)
        {
            node = Vector3.zero;
            dir = lineSide = farSide = -1;
            var local = m.transform.InverseTransformPoint(transform.position);
            if (Mathf.Abs(local.y) > 0.1f)
                return false;
            float gx = Mathf.Round(local.x / D.Half), gz = Mathf.Round(local.z / D.Half);
            if (Mathf.Abs(local.x - gx * D.Half) > 0.1f || Mathf.Abs(local.z - gz * D.Half) > 0.1f || Mathf.Abs(gx) > 1f || Mathf.Abs(gz) > 1f)
                return false;
            if (gx != 0f && gz != 0f)
                return false;   // a corner is never a segment's node (the node is a line's midpoint)
            var axis = m.transform.InverseTransformDirection(transform.rotation * D.SegmentDir);
            for (int s = 0; s < 4; s++)
                if (Vector3.Dot(axis, D.SideDir[s]) > 0.99f)
                    dir = s;
            if (dir < 0)
                return false;
            node = new Vector3(gx * D.Half, 0f, gz * D.Half);
            if (gx == 0f && gz == 0f)
            {
                farSide = dir;
                return true;
            }
            int face = D.SideOf(node);
            if (dir == face || dir == D.Opposite(face))
                return false;
            lineSide = face;
            return true;
        }

        // the divider's far end in module m's space, and what it is there: 0 centre, 1 a side's middle (side), 2 a corner (k)
        public static int Classify(Vector3 local, out int index)
        {
            index = -1;
            float gx = Mathf.Round(local.x / D.Half), gz = Mathf.Round(local.z / D.Half);
            if (gx == 0f && gz == 0f)
                return 0;
            if (gx == 0f || gz == 0f)
            {
                index = D.SideOf(new Vector3(gx, 0f, gz));
                return 1;
            }
            for (int k = 0; k < 4; k++)
            {
                var c = D.SideRotation(k) * new Vector3(1f, 0f, 1f);
                if (Mathf.Abs(c.x - gx) < 0.1f && Mathf.Abs(c.z - gz) < 0.1f)
                    index = k;
            }
            return 2;
        }

        // ---------------------------------------------------------------- IConstructable

        public void OnConstructedChanged(bool constructed)
        {
            _stateSeen = true;   // the pose is set before SetState (Builder.TryPlace, Constructable.OnProtoDeserialize)
            // stage 7 review: never let a throw out (Constructable.NotifyConstructedChanged has no catch: it would reach
            // SetState and OnProtoDeserialize, the save loader); Resolve runs again every second
            try
            {
                ModularBaseSystem.Log($"{Name} {Id}: {(constructed ? "FINISHED" : "unfinished")} ({Slot})");
                Resolve(constructed ? "finished" : "placed");
                if (constructed && Kind == FittingKind.InnerDoor && PlayerAtDoor(2.0f))
                {
                    // finished round the player: the leaves start open, never shut on him
                    _open = 1f;
                    for (int i = 0; Leaves != null && LeafOpen != null && i < Mathf.Min(Leaves.Length, LeafOpen.Length); i++)
                        if (Leaves[i] != null)
                            Leaves[i].localPosition = LeafOpen[i];
                }
                SetLeafColliders(constructed);
                if (Kind == FittingKind.Railing)
                    PlatformSystem.RailingChanged(this);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"fitting.OnConstructedChanged.{GetInstanceID()}", $"{Name} {Id} OnConstructedChanged({constructed}) failed: {ex}");
            }
            HabitatSystem.MarkDirty();
        }

        // the player within "radius" of the doorway's middle, or in the doorway, at this storey
        private bool PlayerAtDoor(float radius)
        {
            var player = Player.main;
            if (player == null)
                return false;
            var p = transform.InverseTransformPoint(player.transform.position);
            var axis = D.SegmentDir;
            var across = Vector3.Cross(Vector3.up, axis);
            float along = Vector3.Dot(p, axis) - D.InnerDoorMiddle, side = Vector3.Dot(p, across);
            bool level = p.y > -0.5f && p.y < D.Storey + 0.5f;
            bool near = along * along + side * side < radius * radius;
            bool inDoorway = Mathf.Abs(along) < (D.InnerDoorTo - D.InnerDoorFrom) / 2f + 0.45f && Mathf.Abs(side) < 0.7f;
            return level && (near || inDoorway);
        }

        public bool IsDeconstructionObstacle() => true;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            try
            {
                reason = WhyNotRemovable();
            }
            catch (Exception ex)
            {
                reason = $"{Name}: the removal check failed (see the log)";
                ModularBaseSystem.WarnLimited("fitting.CanDeconstruct", $"{Name} {Id} CanDeconstruct: {ex}");
            }
            if (reason != _lastRefusal || (reason != null && Time.time >= _nextRefusalLog))
            {
                if (reason != null)
                    ModularBaseSystem.Log($"{Name} {Id}: removal refused: {reason}");
                _lastRefusal = reason;
                _nextRefusalLog = Time.time + 10f;
            }
            return reason == null;
        }

        // An arch, inner wall or inner door may always be removed: it only ever opens things up (and it is the way out
        // of a part an inner wall has closed). A ladder or an open floor closes the slab when it goes.
        private string WhyNotRemovable()
        {
            if (!IsFinished || Module == null)
                return null;
            var player = Player.main;
            if (player == null)
                return null;
            var local = Quaternion.Inverse(Frame) * (player.transform.position - transform.position);
            if (Kind == FittingKind.Ladder)
            {
                var c = D.HatchCentre0;
                if (Mathf.Abs(local.x - c.x) < D.HatchHalf + 0.35f && Mathf.Abs(local.z - c.z) < D.HatchHalf + 0.35f && local.y > -D.Storey - 0.5f && local.y < 1.0f)
                    return "Step off the ladder first";
                // review fix F2: Stairs or an Open Floor kept idle by this hatch (a save from before L1) would wake with
                // none of their own checks (furniture, the player, the stairs' rules): they go first
                var idle = new List<string>();
                foreach (var o in Module.FloorFittings)
                    if (o != null && o != this && o.Kind != FittingKind.Ladder && !idle.Contains(o.Name))
                        idle.Add(o.Name);
                if (idle.Count > 0)
                    return $"{string.Join(" and ", idle.ToArray())} share this floor with the hatch: remove the stairs / open floor first";
                if (!HabitatSystem.PlayerKeepsAWayOut(this))
                    return "Removing this ladder would leave you with no way out: build a Bubble Door on this storey first";
            }
            else if (Kind == FittingKind.OpenFloor)
            {
                // L1: kept idle by a finished Ladder Hatch in the same floor (a save from before that was refused): the
                // floor is closed already, so taking it away changes nothing
                if (IdleUnderHatch)
                    return null;
                string inside = SomethingInTheSlab();
                if (inside != null)
                    return inside;
                if (!HabitatSystem.PlayerKeepsAWayOut(this))
                    return "Putting the floor back would leave you with no way out: build a Bubble Door on this storey first";
            }
            else if (Kind == FittingKind.Stairs)
            {
                // anywhere on the flights or the landings, or beside them in the half, either storey; but not when he
                // is shut in the closed space under them (fix pass B1: then taking them away is his way out)
                if (PlayerInStairsSpace(0.4f) && !PlayerInStairsPocket())
                    return "Step off the stairs first";
                // fix pass B6: nothing built (furniture, items) may stand on a flight or a landing: it would float
                string on = SomethingOnTheStairs();
                if (on != null)
                    return on;
                // L1: idle under a finished Ladder Hatch (the floor is closed already): nothing else to check
                if (IdleUnderHatch)
                    return null;
                string inside = SomethingInTheSlab();
                if (inside != null)
                    return inside;
                if (!HabitatSystem.PlayerKeepsAWayOut(this))
                    return "Removing the stairs would leave you with no way out: build a Bubble Door on this storey first";
            }
            else if (Kind == FittingKind.RoofHatch)
            {
                // stage 7: not while he is on the ladder or by the collar; and not when it is his part's only way out
                if (RoofHatchUse.PlayerAt(this))
                    return "Step away from the hatch first";
                if (!HabitatSystem.PlayerKeepsAWayOut(this))
                    return "Removing this hatch would leave you with no way out: build a Bubble Door in your part of the habitat first";
            }
            return null;
        }

        // a piece of either module (not a fitting or a panel) standing in the Stairs' box: the half, from the lower floor
        // to just over the upper one
        private string SomethingOnTheStairs()
        {
            var modules = new List<ModuleController> { Module };
            if (Module.Below != null)
                modules.Add(Module.Below);
            foreach (var m in modules)
                foreach (var piece in m.Pieces())
                {
                    if (piece.GetComponent<FittingController>() != null || piece.GetComponent<PanelController>() != null)
                        continue;
                    // by its renderers' bounds (fix pass 2: a large piece standing over the box's edge counts), else
                    // its origin
                    var renderers = piece.GetComponentsInChildren<Renderer>();
                    var boxes = new List<Bounds>();
                    foreach (var r in renderers)
                        if (r != null && r.enabled)
                            boxes.Add(r.bounds);
                    if (boxes.Count == 0)
                        boxes.Add(new Bounds(piece.position, Vector3.zero));
                    foreach (var b in boxes)
                    {
                        var p = Quaternion.Inverse(transform.rotation) * (b.center - transform.position);
                        float reach = Mathf.Max(b.extents.x, b.extents.z);
                        if (Mathf.Abs(p.x) < StairsLayout.LaneWidth + reach && Mathf.Abs(p.z) < StairsLayout.HalfLength + reach
                            && p.y + b.extents.y > D.FloorTop - D.Storey + 0.05f && p.y - b.extents.y < D.FloorTop + 0.5f)
                            return $"'{piece.name.Replace("(Clone)", "")}' stands on the stairs: move it first";
                    }
                }
            return null;
        }

        // the upper module's quarters (module space) are inside this horizontal point's reach (margin round the field)
        private bool InQuarters(Vector3 local, float margin)
        {
            foreach (int q in OpenQuarters)
            {
                var c = D.HatchCentre(q);
                if (Mathf.Abs(local.x - c.x) < D.HatchOffset + margin && Mathf.Abs(local.z - c.z) < D.HatchOffset + margin)
                    return true;
            }
            return false;
        }

        // the floor comes back from -0.30 to 0.30 (upper module space) over the quarters this piece opens: nothing may
        // stand in that slice there
        private string SomethingInTheSlab()
        {
            var player = Player.main;
            if (player != null)
            {
                var p = Module.transform.InverseTransformPoint(player.transform.position);
                if (InQuarters(p, 0.3f) && p.y > -0.6f && p.y < 2.0f)
                    return "Move out of the floor's height first: it would close on you";
            }
            float bottom = Module.transform.TransformPoint(new Vector3(0f, D.ShaftBottom + 0.02f, 0f)).y;
            float top = Module.transform.TransformPoint(new Vector3(0f, D.FloorTop - 0.02f, 0f)).y;
            var modules = new List<ModuleController> { Module };
            if (Module.Below != null)
                modules.Add(Module.Below);
            foreach (var m in modules)
                foreach (var piece in m.Pieces())
                {
                    if (piece.GetComponent<FittingController>() != null || piece.GetComponent<PanelController>() != null)
                        continue;
                    foreach (var renderer in piece.GetComponentsInChildren<Renderer>())
                    {
                        var b = renderer.bounds;
                        if (b.min.y >= top || b.max.y <= bottom)
                            continue;
                        float reach = Mathf.Max(b.extents.x, b.extents.z);
                        if (InQuarters(Module.LocalOf(b.center), reach))
                            return $"'{piece.name.Replace("(Clone)", "")}' reaches into the floor's slab: move it first";
                    }
                }
            return null;
        }

        // ---------------------------------------------------------------- every frame

        private void Update()
        {
            try
            {
                if (!IsFinished)
                    return;
                if (Time.time >= _nextSecond)
                {
                    _nextSecond = Time.time + 1f;
                    if (Module == null || transform.parent != Module.transform || IsSegment)
                        Resolve("check");
                    KeepLayers();
                    SetLeafColliders(true);
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("fitting.Update", $"{Name} {Id} Update failed: {ex}");
                _nextSecond = Time.time + 1f;
            }
        }

        // The leaves open while the player is within 2 m of the doorway (a running player does not bump them), and never
        // close while he, or anything with a rigidbody (a dropped item, a small creature), is in the doorway. Each leaf
        // has a kinematic Rigidbody moved with MovePosition, so what it meets is pushed, not jumped into.
        private void FixedUpdate()
        {
            try
            {
                if (!IsFinished || Kind != FittingKind.InnerDoor || Leaves == null || LeafOpen == null)
                    return;
                // the doorway is only looked into while the door is not fully closed: it only holds an open door open
                float target = PlayerAtDoor(2.0f) || (_open > 0f && SomethingInDoorway()) ? 1f : 0f;
                if (Mathf.Approximately(_open, target))
                    return;
                _open = Mathf.MoveTowards(_open, target, Time.fixedDeltaTime / 0.4f);
                for (int i = 0; i < Mathf.Min(Leaves.Length, LeafOpen.Length); i++)
                {
                    var leaf = Leaves[i];
                    if (leaf == null)
                        continue;
                    var local = LeafOpen[i] * _open;
                    var body = leaf.GetComponent<Rigidbody>();
                    if (body != null && leaf.parent != null)
                        body.MovePosition(leaf.parent.TransformPoint(local));
                    else
                        leaf.localPosition = local;
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("fitting.FixedUpdate", $"{Name} {Id} FixedUpdate failed: {ex}");
            }
        }

        // a non-kinematic rigidbody (not ours, not the player's) in the doorway, from wall face to wall face plus 0.3 m
        private static readonly Collider[] _doorwayHits = new Collider[32];

        private bool SomethingInDoorway()
        {
            var turn = transform.rotation * Quaternion.LookRotation(D.SegmentDir);
            var centre = transform.position + transform.rotation * (D.SegmentDir * D.InnerDoorMiddle) + transform.up * ((D.FloorTop + D.InnerDoorTop) / 2f);
            var half = new Vector3(D.InnerHalfThick + 0.3f, (D.InnerDoorTop - D.FloorTop) / 2f, (D.InnerDoorTo - D.InnerDoorFrom) / 2f);
            int count = Physics.OverlapBoxNonAlloc(centre, half, _doorwayHits, turn, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var c = _doorwayHits[i];
                if (c == null)
                    continue;
                var body = c.attachedRigidbody;
                if (body == null || body.isKinematic || c.GetComponentInParent<Player>() != null || c.transform.IsChildOf(transform))
                    continue;
                return true;
            }
            return false;
        }

        private void SetLeafColliders(bool on)
        {
            if (Leaves == null)
                return;
            foreach (var leaf in Leaves)
                if (leaf != null)
                    foreach (var collider in leaf.GetComponents<Collider>())
                        collider.enabled = on;
        }

        // Constructable.SetupRenderers puts renderers under a SubRoot on the Viewmodel layer
        private void KeepLayers()
        {
            if (Model == null)
                return;
            foreach (var renderer in Model.GetComponentsInChildren<Renderer>(true))
                if (renderer.gameObject.layer != LayerID.Default)
                    renderer.gameObject.layer = LayerID.Default;
        }

        // ---------------------------------------------------------------- what the habitat decided

        public void ApplyDerived()
        {
            bool finished = IsFinished;
            if (Tail != null)
                Tail.SetActive(finished && ShowTail);
            if (NearPost != null)
                NearPost.SetActive(finished && ShowNearPost);
            if (FarPost != null)
                FarPost.SetActive(finished && ShowFarPost);
            // a Ladder Hatch, Open Floor or Stairs whose upper module is left floating (no module below): kept, but drawn
            // as the closed floor the module now draws itself (no art; the ladder's aim target moves onto the floor). An
            // Open Floor has no art of its own (stage 4: the upper module draws the slab's trims and caps).
            bool floating = Module != null && Module.Below == null;
            // stage 7: a Roof Hatch is drawn while nothing stands on its room (the builder refuses a module there; a save
            // that has one anyway shows the module's floor and the room's own roof, and the hatch does nothing)
            bool hidden = Kind == FittingKind.RoofHatch ? Module != null && Module.Above != null : floating;
            if (Art != null && Art.activeSelf == hidden)
                Art.SetActive(!hidden);
            if (ClosedAim != null && ClosedAim.activeSelf != (floating && finished))
                ClosedAim.SetActive(floating && finished);
        }

        public void SetSky(mset.Sky sky)
        {
            if (Sky != null && sky != null)
                Sky.SetCustomSky(sky);
        }

        // the player stands in the Stairs' space: the half's box, either storey (the stairs frame, with a margin)
        public bool PlayerInStairsSpace(float margin)
        {
            var player = Player.main;
            if (player == null)
                return false;
            var p = Quaternion.Inverse(transform.rotation) * (player.transform.position - transform.position);
            return Mathf.Abs(p.x) < StairsLayout.LaneWidth + margin && Mathf.Abs(p.z) < StairsLayout.HalfLength + margin
                && p.y > D.FloorTop - D.Storey - 0.5f && p.y < D.FloorTop + 2.0f;
        }

        // the player is in one of the closed spaces under the Stairs' flights and landings (stairs frame, this hand)
        public bool PlayerInStairsPocket()
        {
            var player = Player.main;
            if (player == null)
                return false;
            var p = Quaternion.Inverse(transform.rotation) * (player.transform.position - transform.position);
            if (Mirror)
                p.x = -p.x;
            return StairsLayout.Shared.InPocket(p);
        }
    }

    // On a Stairs piece's child (live while it is unfinished: Constructable.SetState(false) disables only the root's
    // behaviours). Stage 4 fix pass B11: the Stairs' colliders must not appear round the player, so, like the module's
    // BuildGuard, the build is held just past the last resource boundary while he stands in the stairs' space.
    public class StairsBuildGuard : MonoBehaviour
    {
        public FittingController Fitting;
        private static readonly HarmonyLib.AccessTools.FieldRef<Constructable, List<TechType>> ResourceMap =
            HarmonyLib.AccessTools.FieldRefAccess<Constructable, List<TechType>>("resourceMap");
        private float _nextMessage;
        private bool _holding;
        private float _lastAmount;

        private float Hold(Constructable c)
        {
            int count = 2;
            try
            {
                var map = ResourceMap(c);
                if (map != null && map.Count > 0)
                    count = map.Count;
            }
            catch (Exception)
            {
            }
            return (count - 1) / (float)count + 0.02f;
        }

        private void LateUpdate()
        {
            try
            {
                var c = Fitting != null ? Fitting.Constructable : null;
                float last = _lastAmount;
                _lastAmount = c != null ? c.constructedAmount : 0f;
                float hold0 = c != null ? Hold(c) : 1f;
                // only while it is being built up (never while it is taken down)
                if (c == null || c.constructed || c.constructedAmount <= hold0 || (c.constructedAmount <= last && !_holding))
                {
                    _holding = false;
                    return;
                }
                if (!Fitting.PlayerInStairsSpace(0.3f))
                {
                    if (_holding)
                        ModularBaseSystem.Log($"Stairs {Fitting.Id}: no longer held unfinished");
                    _holding = false;
                    return;
                }
                c.constructedAmount = hold0;
                _lastAmount = c.constructedAmount;
                if (!_holding)
                    ModularBaseSystem.Log($"Stairs {Fitting.Id}: held at {hold0:0.00} of the build: the player stands in their space");
                _holding = true;
                if (Time.time >= _nextMessage)
                {
                    _nextMessage = Time.time + 4f;
                    ErrorMessage.AddMessage("Step out of the stairs' space to finish them");
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("stairs.guard", $"Stairs build guard failed: {ex}");
            }
        }
    }

    // Marks an inner door's leaf mover (the object that carries the leaf's collider): the Builder postfix refuses any
    // placement whose target is one, vanilla pieces included, because the leaf slides away from under it.
    public class DoorLeaf : MonoBehaviour
    {
    }

    // The ladder of a Ladder Hatch: click to climb to the other storey (as the game's BaseLadder does: Player.SetPosition
    // to a point beside the opening), the current sub switched at once by position.
    public class LadderUse : MonoBehaviour, IHandTarget
    {
        public FittingController Fitting;

        private float _nextMessage;

        // where a climb lets the player off, in the quadrant frame (quadrant 0), 1.65 m over the floor of the storey he
        // climbs to: beside the opening on the ladder's side when the ladder stands on an edge towards the module's
        // middle (edge 0: +X, as before stage 4; edge 3: +Z). On an edge towards the walls (1: -Z, 2: -X) there are only
        // 0.45 m between the opening and the wall: then beside the opening's middle-side edge next to the ladder, 0.30 m
        // along it towards the ladder.
        public static Vector3 ExitLocal(bool up, int edge)
        {
            float a = D.HatchHalf + 0.35f, s = 0.30f;
            Vector3 offset;
            switch (edge)
            {
                case 1: offset = new Vector3(a, 0f, -s); break;
                case 2: offset = new Vector3(-s, 0f, a); break;
                case 3: offset = new Vector3(0f, 0f, a); break;
                default: offset = new Vector3(a, 0f, 0f); break;
            }
            var c = D.HatchCentre0 + offset;
            return new Vector3(c.x, (up ? D.FloorTop : D.FloorTop - D.Storey) + 1.65f, c.z);
        }

        // what stands within 0.4 m of that spot (from 0.05 m over the floor to the player's origin), or null; origin and
        // rotation: the piece's origin and its quadrant frame
        public static string ExitBlocked(Vector3 origin, Quaternion rotation, bool up, int edge, bool ignorePlayer)
        {
            var e = ExitLocal(up, edge);
            float floor = up ? D.FloorTop : D.FloorTop - D.Storey;
            var a = origin + rotation * new Vector3(e.x, floor + 0.45f, e.z);
            var b = origin + rotation * e;
            return BuilderSnap.InTheWay(Physics.OverlapCapsule(a, b, 0.4f, ~0, QueryTriggerInteraction.Ignore), ignorePlayer);
        }

        private bool Below(out Vector3 exit)
        {
            var player = Player.main;
            var t = Fitting.transform;
            bool below = player != null && t.InverseTransformPoint(player.transform.position).y < 0f;
            exit = t.position + Fitting.Frame * ExitLocal(below, Fitting.Edge);
            return below;
        }

        // left floating (the module below taken down), the hatch is drawn closed and the ladder does nothing
        private bool Floating => Fitting.Module != null && Fitting.Module.Below == null;

        public void OnHandHover(GUIHand hand)
        {
            if (Fitting == null || !Fitting.IsFinished || HandReticle.main == null || Floating)
                return;
            bool below = Below(out _);
            HandReticle.main.SetText(HandReticle.TextType.Hand, below ? "ClimbUp" : "ClimbDown", true, GameInput.Button.LeftHand);
            HandReticle.main.SetText(HandReticle.TextType.HandSubscript, string.Empty, false);
            HandReticle.main.SetIcon(HandReticle.IconType.Hand, 1f);
        }

        public void OnHandClick(GUIHand hand)
        {
            if (Fitting == null || !Fitting.IsFinished || hand == null || hand.player == null || Floating)
                return;
            bool below = Below(out var exit);
            // something built on the spot since (furniture is not refused there): say so rather than put him into it
            string blocked = ExitBlocked(Fitting.transform.position, Fitting.Frame, below, Fitting.Edge, true);
            if (blocked != null)
            {
                if (Time.time >= _nextMessage)
                {
                    _nextMessage = Time.time + 2f;
                    ErrorMessage.AddMessage($"{blocked} stands where the ladder lets you off {(below ? "upstairs" : "downstairs")}: move it first");
                    ModularBaseSystem.Log($"{Fitting.Name} {Fitting.Id}: climb {(below ? "up" : "down")} refused, {blocked} at the exit");
                }
                return;
            }
            hand.player.SetPosition(exit);
            ModularBaseSystem.Log($"{Fitting.Name} {Fitting.Id}: climbed {(below ? "up" : "down")} to {exit}");
            HabitatSystem.TrackNow();
        }
    }

    // Stage 7: the Roof Hatch's two use triggers, the ladder in the room (climb up onto the roof) and the lid on the roof
    // (climb down into the room). As the Ladder Hatch: Player.SetPosition to a spot beside the opening, the current sub
    // switched at once by position (HabitatSystem.TrackNow), which is the Bubble Door's own switch: currentSub, and with
    // it the game's water state and motor (Player.Update), on land and under water.
    public class RoofHatchUse : MonoBehaviour, IHandTarget
    {
        public FittingController Fitting;
        public bool Inside;   // the ladder in the room; else the lid on the roof

        // the collar's half width round the opening's centre (MB_RoofHatchCollar, quadrant 0)
        public const float CollarHalf = D.HatchHalf + 0.15f;

        private float _nextMessage;

        // where a climb lets the player off, in the quadrant frame (quadrant 0), 1.65 m over what he stands on: in the
        // room beside the ladder (the Ladder Hatch's lower spot, edge 0); on the roof beside the collar towards the
        // room's middle (the roof's walk level RoofTop; a cap's is 5 mm over it)
        public static Vector3 ExitLocal(bool toRoof)
        {
            var c = D.HatchCentre0;
            return toRoof ? new Vector3(c.x + CollarHalf + 0.45f, D.RoofTop + 1.65f, c.z) : new Vector3(c.x + D.HatchHalf + 0.35f, D.FloorTop + 1.65f, c.z);
        }

        // what stands within 0.4 m of that spot (from 0.45 m over the floor or roof to the player's origin), or null; in
        // the room what is built there, on the roof anything solid but the room's shell, a cap's deck and the hatch itself
        public static string ExitBlocked(Transform hatch, Vector3 origin, Quaternion frame, bool toRoof)
        {
            var e = ExitLocal(toRoof);
            float floor = toRoof ? D.RoofTop : D.FloorTop;
            var a = origin + frame * new Vector3(e.x, floor + 0.45f, e.z);
            var b = origin + frame * e;
            var hits = Physics.OverlapCapsule(a, b, 0.4f, ~0, QueryTriggerInteraction.Ignore);
            if (!toRoof)
                return BuilderSnap.InTheWay(hits, true);
            foreach (var c in hits)
            {
                if (c == null || c.GetComponentInParent<Player>() != null || (hatch != null && c.transform.IsChildOf(hatch)))
                    continue;
                if (c.GetComponentInParent<ShellPiece>() != null)
                    continue;
                var piece = c.GetComponent<PlatformPiece>();
                if (piece != null && piece.Part == PlatformPart.Deck)
                    continue;
                // a fish or a dropped item (the game makes one lying still kinematic): pushed aside, as InTheWay
                if (c.GetComponentInParent<Creature>() != null || c.GetComponentInParent<Pickupable>() != null)
                    continue;
                var vehicle = c.GetComponentInParent<Vehicle>();
                if (vehicle != null)
                    return $"the {vehicle.GetName()}";
                var body = c.attachedRigidbody;
                if (body != null && !body.isKinematic)
                    continue;   // a fish, a dropped item: pushed aside
                var tag = c.GetComponentInParent<TechTag>();
                return tag != null && tag.type != TechType.None && Language.main != null ? $"'{Language.main.Get(tag.type)}'" : $"'{c.name.Replace("(Clone)", "")}'";
            }
            return null;
        }

        // the player on the ladder in the room or by the collar on the roof (the hatch's quadrant frame)
        public static bool PlayerAt(FittingController f)
        {
            var player = Player.main;
            if (player == null || f == null)
                return false;
            var c = D.HatchCentre0;
            var p = Quaternion.Inverse(f.Frame) * (player.transform.position - f.transform.position);
            float dx = Mathf.Abs(p.x - c.x), dz = Mathf.Abs(p.z - c.z);
            bool inRoom = dx < D.HatchHalf + 0.35f && dz < D.HatchHalf + 0.35f && p.y > D.FloorTop && p.y < D.RoofTop;
            bool onRoof = dx < CollarHalf + 0.5f && dz < CollarHalf + 0.5f && p.y > D.RoofTop && p.y < D.RoofTop + 2.5f;
            return inRoom || onRoof;
        }

        // the hatch does nothing while a module stands on its room (a save from before the builder refused that)
        private bool Usable => Fitting != null && Fitting.IsFinished && Fitting.Module != null && Fitting.Module.IsFinished && Fitting.Module.Above == null;

        // GUIHand calls these every frame / on a click: never let a throw out
        public void OnHandHover(GUIHand hand)
        {
            try
            {
                if (!Usable || HandReticle.main == null)
                    return;
                HandReticle.main.SetText(HandReticle.TextType.Hand, Inside ? "ClimbUp" : "ClimbDown", true, GameInput.Button.LeftHand);
                HandReticle.main.SetText(HandReticle.TextType.HandSubscript, string.Empty, false);
                HandReticle.main.SetIcon(HandReticle.IconType.Hand, 1f);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("roofhatch.hover", $"Roof Hatch hover failed: {ex}");
            }
        }

        public void OnHandClick(GUIHand hand)
        {
            try
            {
                Climb(hand);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("roofhatch.click", $"Roof Hatch climb failed: {ex}");
            }
        }

        private void Climb(GUIHand hand)
        {
            if (!Usable || hand == null || hand.player == null)
                return;
            bool toRoof = Inside;
            var frame = Fitting.Frame;
            string blocked = ExitBlocked(Fitting.transform, Fitting.transform.position, frame, toRoof);
            if (blocked != null)
            {
                if (Time.time >= _nextMessage)
                {
                    _nextMessage = Time.time + 2f;
                    ErrorMessage.AddMessage($"{char.ToUpper(blocked[0])}{blocked.Substring(1)} stands where the hatch lets you off {(toRoof ? "on the roof" : "in the room")}: move it first");
                    ModularBaseSystem.Log($"Roof Hatch {Fitting.Id}: climb {(toRoof ? "out onto the roof" : "down into the room")} refused, {blocked} at the exit");
                }
                return;
            }
            var exit = Fitting.transform.position + frame * ExitLocal(toRoof);
            hand.player.SetPosition(exit);
            ModularBaseSystem.Log($"Roof Hatch {Fitting.Id}: climbed {(toRoof ? "out onto the roof" : "down into the room")} to {exit}");
            HabitatSystem.HatchCrossing();
            HabitatSystem.TrackNow();
        }
    }
}
#endif
