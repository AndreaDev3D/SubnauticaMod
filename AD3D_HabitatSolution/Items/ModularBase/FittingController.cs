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
    //   Open Floor  origin at the UPPER module's origin
    //   dividers    origin at the segment's NODE (the line's midpoint: the module's centre or a side's middle), at
    //               floor level, turned so the kit's segment axis (ModuleParts.SegmentAxis) runs along the segment.
    //               A segment on a module line (a shared side) belongs to one of its two modules: a finished one, and
    //               of two the one with the smaller identifier (HabitatSystem.Owner); both count it.
    // The static colliders of a divider are in its owner's HabitatShell (so wall furniture hangs on it); the door's
    // two leaves carry their own colliders and slide open when the player comes within 1.5 m.
    public class FittingController : MonoBehaviour, IConstructable
    {
        public static readonly List<FittingController> All = new List<FittingController>();

        // set by FittingPrefab
        public FittingKind Kind;
        public Constructable Constructable;
        public SkyApplier Sky;
        public Transform Model;
        public GameObject Tail, NearPost, FarPost;   // dividers
        public Transform[] Leaves;                    // inner door
        public Vector3[] LeafOpen;                    // each leaf's open offset, piece space
        public GameObject[] Edges;                    // open floor: the slab-edge trim per side

        // read back from where it stands
        [NonSerialized] public ModuleController Module;
        [NonSerialized] public int Side = -1;          // Arch: the owner's side; Ladder: the quadrant
        [NonSerialized] public int LineSide = -1;      // divider on a module line: the owner's side it lies on
        [NonSerialized] public int FarSide = -1;       // divider on a half line: the owner's side whose middle it ends at
        [NonSerialized] public Vector3 NodeLocal;      // divider: the node in the owner's space
        [NonSerialized] public int Dir = -1;           // divider: SideDir index of its direction, owner's space

        // derived by HabitatSystem.Recompute
        [NonSerialized] public bool ShowTail, ShowNearPost, ShowFarPost;

        private bool _destroyed;
        private float _nextSecond;
        private string _lastRefusal;
        private float _nextRefusalLog;
        private float _open;

        public bool IsFinished => !_destroyed && Constructable != null && Constructable.constructed;
        public bool IsDivider => Kind == FittingKind.InnerWall || Kind == FittingKind.InnerDoor;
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
                    default: return "Open Floor";
                }
            }
        }

        // world ends of a divider's segment
        public Vector3 NodeWorld => transform.position;
        public Vector3 FarWorld => transform.position + transform.rotation * ModuleParts.SegmentAxis * D.Half;

        public string Slot
        {
            get
            {
                if (Module == null)
                    return "no module";
                switch (Kind)
                {
                    case FittingKind.Arch: return $"module {Module.Id} side {Side}";
                    case FittingKind.Ladder: return $"upper module {Module.Id} quadrant {Side}";
                    case FittingKind.OpenFloor: return $"upper module {Module.Id}";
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

        private void Start()
        {
            Resolve("start");
            ApplyDerived();
            ModularBaseSystem.Log($"{Name} {Id} started at {transform.position}: {Slot}, finished {IsFinished}");
        }

        private void OnDestroy()
        {
            _destroyed = true;
            All.Remove(this);
            HabitatSystem.MarkDirty();
        }

        // ---------------------------------------------------------------- where it stands

        public bool Resolve(string when)
        {
            ModuleController found = null;
            int side = -1, lineSide = -1, farSide = -1, dir = -1;
            Vector3 node = Vector3.zero;
            if (IsDivider)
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
                }
            }
            if (found == null)
            {
                if (Module != null)
                    ModularBaseSystem.Warn($"{Name} {Id} ({when}): its module is gone");
                Module = null;
                Side = LineSide = FarSide = Dir = -1;
                return false;
            }
            if (found != Module || side != Side || lineSide != LineSide || farSide != FarSide || dir != Dir || node != NodeLocal)
            {
                Module = found;
                Side = side;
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
            var axis = m.transform.InverseTransformDirection(transform.rotation * ModuleParts.SegmentAxis);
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
            ModularBaseSystem.Log($"{Name} {Id}: {(constructed ? "FINISHED" : "unfinished")} ({Slot})");
            Resolve(constructed ? "finished" : "placed");
            if (constructed && Kind == FittingKind.InnerDoor && PlayerAtDoor(2.0f))
            {
                // finished round the player: the leaves start open, never shut on him
                _open = 1f;
                for (int i = 0; Leaves != null && LeafOpen != null && i < Leaves.Length; i++)
                    if (Leaves[i] != null)
                        Leaves[i].localPosition = LeafOpen[i];
            }
            SetLeafColliders(constructed);
            HabitatSystem.MarkDirty();
        }

        // the player within "radius" of the doorway's middle, or in the doorway, at this storey
        private bool PlayerAtDoor(float radius)
        {
            var player = Player.main;
            if (player == null)
                return false;
            var p = transform.InverseTransformPoint(player.transform.position);
            var axis = ModuleParts.SegmentAxis;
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
            var local = transform.InverseTransformPoint(player.transform.position);
            if (Kind == FittingKind.Ladder)
            {
                var c = D.HatchCentre0;
                if (Mathf.Abs(local.x - c.x) < D.HatchHalf + 0.35f && Mathf.Abs(local.z - c.z) < D.HatchHalf + 0.35f && local.y > -D.Storey - 0.5f && local.y < 1.0f)
                    return "Step off the ladder first";
                if (!HabitatSystem.PlayerKeepsAWayOut(this))
                    return "Removing this ladder would leave you with no way out: build a Bubble Door on this storey first";
            }
            else if (Kind == FittingKind.OpenFloor)
            {
                string inside = SomethingInTheSlab();
                if (inside != null)
                    return inside;
                if (!HabitatSystem.PlayerKeepsAWayOut(this))
                    return "Putting the floor back would leave you with no way out: build a Bubble Door on this storey first";
            }
            return null;
        }

        // the floor comes back from -0.30 to 0.30 (upper module space): nothing may stand in that slice
        private string SomethingInTheSlab()
        {
            var player = Player.main;
            if (player != null)
            {
                var p = Module.transform.InverseTransformPoint(player.transform.position);
                if (Mathf.Abs(p.x) < D.Half && Mathf.Abs(p.z) < D.Half && p.y > -0.6f && p.y < 2.0f)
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
                        if (renderer.bounds.min.y < top && renderer.bounds.max.y > bottom)
                            return $"'{piece.name.Replace("(Clone)", "")}' reaches into the floor's slab: move it first";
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
                if (Kind == FittingKind.InnerDoor)
                    MoveLeaves();
                if (Time.time >= _nextSecond)
                {
                    _nextSecond = Time.time + 1f;
                    if (Module == null || transform.parent != Module.transform || IsDivider)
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

        // The leaves open while the player is within 1.5 m of the doorway, and never close while he is in it.
        private void MoveLeaves()
        {
            if (Leaves == null || LeafOpen == null)
                return;
            float target = PlayerAtDoor(1.5f) ? 1f : 0f;
            if (Mathf.Approximately(_open, target))
                return;
            _open = Mathf.MoveTowards(_open, target, Time.deltaTime / 0.4f);
            for (int i = 0; i < Leaves.Length; i++)
                if (Leaves[i] != null)
                    Leaves[i].localPosition = LeafOpen[i] * _open;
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
            if (Edges != null && Module != null)
                for (int s = 0; s < 4 && s < Edges.Length; s++)
                    if (Edges[s] != null)
                        Edges[s].SetActive(Module.Sides[s] != SideState.Open);
        }

        public void SetSky(mset.Sky sky)
        {
            if (Sky != null && sky != null)
                Sky.SetCustomSky(sky);
        }
    }

    // The ladder of a Ladder Hatch: click to climb to the other storey (as the game's BaseLadder does: Player.SetPosition
    // to a point beside the opening), the current sub switched at once by position.
    public class LadderUse : MonoBehaviour, IHandTarget
    {
        public FittingController Fitting;

        private bool Below(out Vector3 exit)
        {
            var player = Player.main;
            var t = Fitting.transform;
            bool below = player != null && t.InverseTransformPoint(player.transform.position).y < 0f;
            // beside the opening, on its edge towards the module's middle (piece space: quadrant 0)
            var c = D.HatchCentre0 + new Vector3(D.HatchHalf + 0.35f, 0f, 0f);
            float y = below ? D.FloorTop + 1.65f : D.FloorTop - D.Storey + 1.65f;
            exit = t.TransformPoint(new Vector3(c.x, y, c.z));
            return below;
        }

        public void OnHandHover(GUIHand hand)
        {
            if (Fitting == null || !Fitting.IsFinished || HandReticle.main == null)
                return;
            bool below = Below(out _);
            HandReticle.main.SetText(HandReticle.TextType.Hand, below ? "ClimbUp" : "ClimbDown", true, GameInput.Button.LeftHand);
            HandReticle.main.SetText(HandReticle.TextType.HandSubscript, string.Empty, false);
            HandReticle.main.SetIcon(HandReticle.IconType.Hand, 1f);
        }

        public void OnHandClick(GUIHand hand)
        {
            if (Fitting == null || !Fitting.IsFinished || hand == null || hand.player == null)
                return;
            bool below = Below(out var exit);
            hand.player.SetPosition(exit);
            ModularBaseSystem.Log($"{Fitting.Name} {Fitting.Id}: climbed {(below ? "up" : "down")} to {exit}");
            HabitatSystem.TrackNow();
        }
    }
}
#endif
