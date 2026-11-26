#if SN
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // One Base Platform piece (stage 6): one 5 x 5 m grid cell of deck, outdoors (no SubRoot, no power), saved as its own
    // global object with nothing but its pose (the monorail rule). Everything else is derived from where the pieces
    // stand (PlatformSystem): the joins with the pieces beside it (same yaw by quarter turns, same deck height, 5 m
    // apart), its rims and joint strips, its corners, and one leg per grid point of a group, measured down to the ground.
    //
    // Unity note: Constructable.SetState disables every MonoBehaviour on the root while the piece is not finished, so
    // Update runs only on a finished piece; OnConstructedChanged and CanDeconstruct are called either way.
    public class PlatformController : MonoBehaviour, IConstructable
    {
        public static readonly List<PlatformController> All = new List<PlatformController>();

        // set by PlatformPrefab
        public Constructable Constructable;
        public Transform Model;
        public SkyApplier Sky;
        public GameObject[] Rims, Joints, RimEndL, RimEndR;            // per side
        public GameObject[] CornerOuter, CornerInner, CornerFlat;      // per corner
        public Transform[] Legs, Shafts, Feet;                         // per corner: the leg's pivot, its shaft, its foot pad
        public GameObject Utility;                                     // PF_Utility, when the kit has it (else none)
        public GameObject Deck, Cap;                                   // PF_Deck; PF_DeckCap (a piece over a room)
        public GameObject[] Drums;                                     // PF_LegDrum per corner, kit only (entries may be null)

        public const float LegNone = -1f, LegUnmeasured = -2f;

        // what a corner shows: both sides outer; side k outer and side k + 1 shared (side k's rim runs on: RimEndL[k]);
        // side k + 1 outer and side k shared (RimEndR[k + 1]); both shared with no piece on the diagonal; or all four
        public enum CornerKind { Outer, RimAlongK, RimAlongNext, Inner, Flat }

        // derived by PlatformSystem.Recompute (finished pieces only)
        [NonSerialized] public readonly PlatformController[] Neighbour = new PlatformController[4];
        [NonSerialized] public PlatformGroup Group;
        [NonSerialized] public readonly CornerKind[] Corners = new CornerKind[4];
        [NonSerialized] public readonly bool[] OwnsLeg = new bool[4];
        [NonSerialized] public readonly Vector3[] LegLocal = { LoneLegSpot(0), LoneLegSpot(1), LoneLegSpot(2), LoneLegSpot(3) };
        // measured: from the deck's underside down to the ground under each corner's leg spot (LegNone: nothing within
        // LegReach; 0: the ground is up in the deck there), and what it is
        [NonSerialized] public readonly float[] LegLength = { LegUnmeasured, LegUnmeasured, LegUnmeasured, LegUnmeasured };
        [NonSerialized] public readonly string[] LegGround = { "not measured", "not measured", "not measured", "not measured" };
        [NonSerialized] public float NextLegs;
        // upper-storey decks (derived by PlatformSystem.Recompute, never saved): the deck top is on a storey line of a
        // habitat (Upper); the room whose roof top is the deck top, in this cell (Room: the piece draws only its cap and
        // stands on it); per side, a room or Dock Bay beside at the slab's height, on any deck (AgainstRoom: a joint, no
        // rim; RoomBeside); per corner, the drum on this piece's leg there (DrumAt)
        [NonSerialized] public bool Upper;
        [NonSerialized] public ModuleController Room;
        [NonSerialized] public readonly bool[] AgainstRoom = new bool[4];
        [NonSerialized] public readonly bool[] DrumAt = new bool[4];

        public PlatformShell Shell { get; private set; }

        private bool _destroyed;
        private bool _stateSeen;
        private float _nextSecond;
        private string _lastRefusal;
        private float _nextRefusalLog;

        public bool IsFinished => !_destroyed && Constructable != null && Constructable.constructed;

        // as a module's (review fix F1): a piece read back from a save starts at the origin before its saved pose arrives
        public bool PoseIsReal => ModularBaseSystem.PoseIsReal(this, _stateSeen, false);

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

        public float DeckTop => transform.position.y;

        // a lone piece's leg spot at corner k: LegInset in from both outer faces
        public static Vector3 LoneLegSpot(int k) => D.SideRotation(k) * new Vector3(D.Half - D.LegInset, 0f, D.Half - D.LegInset);

        public Vector3 CornerWorld(int k) => transform.TransformPoint(D.SideRotation(k) * new Vector3(D.Half, 0f, D.Half));
        public Vector3 CellCentre(int s) => transform.position + transform.rotation * (D.SideDir[s] * D.Cell);
        public int SideToward(Vector3 world) => D.SideOf(transform.InverseTransformPoint(world));
        public bool AnyGrounded => LegLength.Any(l => l >= 0f);
        public bool Capped => Room != null;
        // it holds itself up: on a room's roof, or a leg on the ground
        public bool Stands => Capped || AnyGrounded;
        // how far over the deck top a module on it has its origin: on its feet on a ground deck, flat on an upper one
        public float ModuleLift => Upper ? 0f : D.GroundLift;

        // a world point over (or under) this piece's footprint, "margin" outside its faces (negative: inside)
        public bool Over(Vector3 world, float margin)
        {
            var local = transform.InverseTransformPoint(world);
            return Mathf.Abs(local.x) < D.Half + margin && Mathf.Abs(local.z) < D.Half + margin;
        }

        // ---------------------------------------------------------------- life cycle

        private void Awake()
        {
            All.Add(this);
            PlatformSystem.MarkDirty();
        }

        private void Start()
        {
            if (!PoseIsReal)
            {
                ModularBaseSystem.Log($"Base Platform {Id} started before its saved pose arrived (at {transform.position}): resolved when it is in place");
                return;
            }
            try
            {
                FixParent("start");
                ModularBaseSystem.Log($"Base Platform {Id} started at {transform.position} yaw {transform.eulerAngles.y:0}: finished {IsFinished}, loading {WaitScreen.IsWaiting}");
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"platform.Start.{GetInstanceID()}", $"Base Platform {Id} Start failed: {ex}");
            }
            PlatformSystem.MarkDirty();
        }

        private void OnDestroy()
        {
            _destroyed = true;
            All.Remove(this);
            DestroyShell();
            if (ModularBaseSystem.TearingDown)
                return;   // what stood on it goes with the scene too
            try
            {
                PlatformSystem.MarkDirty();
                PlatformSystem.FeetAbove(this);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"Base Platform {Id} OnDestroy: {ex}");
            }
            HabitatSystem.MarkDirty();
        }

        // Builder.TryPlace from inside a sub parents a piece to it (the snap refuses that, a console spawn may not): the
        // platform must stand on its own
        private void FixParent(string when)
        {
            var parent = transform.parent;
            if (parent == null || parent.GetComponentInParent<SubRoot>() == null)
                return;
            transform.SetParent(null, true);
            LargeWorldEntity.Register(gameObject);
            ModularBaseSystem.Log($"Base Platform {Id} ({when}) was placed under '{parent.name}' (a sub): moved to the global root");
        }

        public void OnConstructedChanged(bool constructed)
        {
            _stateSeen = true;
            // review of 40a95b7: never let a throw out (Constructable.NotifyConstructedChanged has no catch: it would reach
            // SetState and OnProtoDeserialize, the save loader); the dirty flags are set outside the try
            try
            {
                ModularBaseSystem.Log($"Base Platform {Id}: {(constructed ? "FINISHED" : "unfinished (being built or taken down)")} at {transform.position}, loading {WaitScreen.IsWaiting}");
                FixParent(constructed ? "finished" : "placed");
                if (!constructed)
                {
                    // review S3: a deconstruction stopped halfway (BuilderTool starts it with SetState(false, false), so the
                    // amount is still about 1) keeps the deck box, so nothing on it falls through; its legs go with the
                    // drawn legs. A new placement (Builder.TryPlace: SetState(false), amount 0) has none until finished.
                    if (Constructable != null && Constructable.constructedAmount > 0f && PoseIsReal)
                    {
                        if (Shell == null)
                            Shell = PlatformShell.Create(this);
                        Shell.Rebuild(true);
                    }
                    else
                        DestroyShell();
                    ShowLone();
                }
                else
                    NextLegs = 0f;
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"platform.OnConstructedChanged.{GetInstanceID()}", $"Base Platform {Id} OnConstructedChanged({constructed}) failed: {ex}");
                NextLegs = 0f;
            }
            PlatformSystem.MarkDirty();
            try
            {
                PlatformSystem.FeetAbove(this);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"platform.FeetAbove.{GetInstanceID()}", $"Base Platform {Id}: the feet above it failed: {ex}");
            }
            HabitatSystem.MarkDirty();
        }

        public bool IsDeconstructionObstacle() => true;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            try
            {
                reason = PlatformSystem.WhyNotRemovable(this);
            }
            catch (Exception ex)
            {
                reason = "Base Platform: the removal check failed (see the log)";
                ModularBaseSystem.WarnLimited("platform.CanDeconstruct", $"Base Platform {Id} CanDeconstruct: {ex}");
            }
            if (reason != _lastRefusal || (reason != null && Time.time >= _nextRefusalLog))
            {
                if (reason != null)
                    ModularBaseSystem.Log($"Base Platform {Id}: removal refused: {reason}");
                _lastRefusal = reason;
                _nextRefusalLog = Time.time + 10f;
            }
            return reason == null;
        }

        private void Update()
        {
            try
            {
                if (!IsFinished || !PoseIsReal)
                    return;
                PlatformSystem.Tick();
                if (Time.time >= _nextSecond)
                {
                    _nextSecond = Time.time + 1f;
                    KeepShellPose();
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("platform.Update", $"Base Platform {Id} Update failed: {ex}");
                _nextSecond = Time.time + 1f;
            }
        }

        // ---------------------------------------------------------------- what is shown

        // the prefab's look: a lone piece, no legs (unfinished: the model is hidden and its build copy drawn)
        public void ShowLone()
        {
            for (int s = 0; s < 4; s++)
            {
                Neighbour[s] = null;
                Corners[s] = CornerKind.Outer;
                OwnsLeg[s] = false;
                AgainstRoom[s] = false;
                DrumAt[s] = false;
            }
            Group = null;
            // a piece being built over a room already shows its cap, not a deck in the room's roof
            bool real = PoseIsReal;
            Upper = real && PlatformSystem.UpperAt(transform.position, transform.rotation);
            Room = real ? PlatformSystem.RoomUnder(transform.position, transform.rotation) : null;
            ShowUtility(false);
            ApplyLayout();
            // the build copy (Constructable.InitializeModelCopy, made in SetState(false) before this call, as a
            // railing's): over a room it shows the cap alone too, not the slab and rims in the room's ceiling (review
            // of f612295). Elsewhere the copy is left as the game made it (a piece in a group keeps its joints).
            if (Capped)
                ShowGhostCap(BuildCopy, true);
        }

        public Transform BuildCopy => Model != null ? transform.Find(Model.name + "(Clone)") : null;

        public void ShowUtility(bool on)
        {
            if (Utility != null && Utility.activeSelf != on)
                Utility.SetActive(on);
        }

        // room for PF_Utility under this piece (MeasureLegs): at every point of the box's own footprint (its four corners
        // and middle) the ground between UtilityClearance and UtilityGroundWithin under the deck's underside, on any
        // deck (the art re-check: on a high deck the box hung in mid-air); nothing within reach is no room. Never on a
        // piece over a room.
        [NonSerialized] public bool UtilityRoom;

        // the box's footprint in the platform frame (the kit: x -1.665 .. 1.41, z 0.35 .. 1.25)
        private static readonly Vector3[] UtilityFootprint =
        {
            new Vector3(-1.665f, 0f, 0.35f), new Vector3(1.41f, 0f, 0.35f), new Vector3(-1.665f, 0f, 1.25f), new Vector3(1.41f, 0f, 1.25f),
            new Vector3(-0.1275f, 0f, 0.80f)
        };

        // waiting: a footprint point's world is not loaded; the caller keeps UtilityRoom as it is
        private bool MeasureUtilityRoom(out bool waiting)
        {
            waiting = false;
            if (Utility == null || Capped)
                return false;
            foreach (var at in UtilityFootprint)
                if (!PlatformSystem.ColumnBuilt(transform.TransformPoint(at)))
                {
                    waiting = true;
                    return UtilityRoom;
                }
            foreach (var at in UtilityFootprint)
            {
                float length = PlatformSystem.GroundUnder(this, transform.TransformPoint(at), out _);
                if (length < D.UtilityClearance || length > D.UtilityGroundWithin)
                    return false;   // LegNone (nothing within reach) is negative: no room
            }
            return true;
        }

        // A side against a room (upper decks) is drawn as a joint: the room's wall is there, no rim. A piece over a room
        // (Capped) draws only its cap, and nothing at all while a module stands on it (that module's floor is there).
        public void ApplyLayout()
        {
            bool cap = Capped, carried = cap && PlatformSystem.ModuleOnDeck(this);
            Show(Deck, !cap);
            Show(Cap, cap && !carried);
            for (int s = 0; s < 4; s++)
            {
                bool outer = Neighbour[s] == null && !AgainstRoom[s];
                Set(Rims, s, !cap && outer);
                Set(Joints, s, !cap && !outer);
                Set(RimEndL, s, !cap && Corners[s] == CornerKind.RimAlongK);
                Set(RimEndR, s, !cap && Corners[(s + 3) % 4] == CornerKind.RimAlongNext);
            }
            for (int k = 0; k < 4; k++)
            {
                Set(CornerOuter, k, !cap && Corners[k] == CornerKind.Outer);
                Set(CornerInner, k, !cap && Corners[k] == CornerKind.Inner);
                Set(CornerFlat, k, !cap && Corners[k] == CornerKind.Flat);
                if (Legs != null && k < Legs.Length)
                    PoseLeg(Legs[k], Shafts != null && k < Shafts.Length ? Shafts[k] : null, Feet != null && k < Feet.Length ? Feet[k] : null,
                        LegLocal[k], IsFinished && OwnsLeg[k] && !cap ? LegLength[k] : LegNone);
                var drum = Drums != null && k < Drums.Length ? Drums[k] : null;
                if (drum != null)
                {
                    bool on = IsFinished && DrumAt[k] && !cap;
                    if (on)
                        drum.transform.localPosition = new Vector3(LegLocal[k].x, 0f, LegLocal[k].z);
                    Show(drum, on);
                }
            }
            FitAimTarget(cap, carried);
        }

        private static void Show(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on)
                go.SetActive(on);
        }

        // the builder's aim target (a Useable trigger round the deck): over a room only round the cap, never down in the
        // room under it (from inside, the ceiling must not aim at the piece); none under a module standing on it (the
        // module's floor and its Ladder Hatch are aimed at there)
        private void FitAimTarget(bool cap, bool carried)
        {
            var aim = Model != null ? Model.Find("AimTarget") : null;
            var box = aim != null ? aim.GetComponent<BoxCollider>() : null;
            if (box == null)
                return;
            if (box.enabled == carried)
                box.enabled = !carried;
            float bottom = cap ? D.CapColliderBottom : D.RimBottom;
            var center = new Vector3(0f, (bottom + 0.02f) / 2f, 0f);
            if ((box.center - center).sqrMagnitude > 1e-6f)
            {
                box.center = center;
                box.size = new Vector3(D.Cell, 0.02f - bottom, D.Cell);
            }
        }

        // the builder's ghost (a copy of the model): the lone deck, or the cap alone for a piece over a room
        public static void ShowGhostCap(Transform ghost, bool cap)
        {
            if (ghost == null)
                return;
            for (int i = 0; i < ghost.childCount; i++)
            {
                var c = ghost.GetChild(i);
                string n = c.name;
                bool on;
                if (n.StartsWith(ModuleParts.PlatformCap))
                    on = cap;
                else if (n.StartsWith(ModuleParts.PlatformDeck) || n.StartsWith(ModuleParts.PlatformRim + "_") || n.StartsWith(ModuleParts.PlatformCornerOuter))
                    on = !cap;
                else
                    continue;
                if (c.gameObject.activeSelf != on)
                    c.gameObject.SetActive(on);
            }
        }

        private static void Set(GameObject[] parts, int i, bool on)
        {
            if (parts != null && i < parts.Length && parts[i] != null && parts[i].activeSelf != on)
                parts[i].SetActive(on);
        }

        // A leg at "local" (platform space, the deck top's level) reaching "length" under the deck's underside: the top
        // collar under the deck, the foot pad's underside LegSink into the ground, the shaft between them (its art is
        // 1 m long downwards from its pivot, scaled in y). Hidden for no ground or ground up in the deck. A leg shorter
        // than LegShortest has no collar: the shaft runs from the deck's underside (inside the rim under a rim) to the
        // pad. Drawing only: the length, the colliders and the support rule are the same either way.
        public static void PoseLeg(Transform leg, Transform shaft, Transform foot, Vector3 local, float length)
        {
            if (leg == null)
                return;
            leg.localPosition = new Vector3(local.x, -D.DeckThick, local.z);
            bool show = length > 0.005f;
            if (leg.gameObject.activeSelf != show)
                leg.gameObject.SetActive(show);
            if (!show)
                return;
            bool collar = length >= D.LegShortest;
            var top = leg.Find(ModuleParts.PlatformLegTop);
            if (top != null && top.gameObject.activeSelf != collar)
                top.gameObject.SetActive(collar);
            if (foot != null)
                foot.localPosition = new Vector3(0f, -(length + D.LegSink), 0f);
            float shaftTop = collar ? -D.LegTopHeight : 0f;
            float shaftLength = length + D.LegSink - D.LegFootHeight + shaftTop;
            if (shaft != null)
            {
                bool any = shaftLength > 0.01f;
                if (shaft.gameObject.activeSelf != any)
                    shaft.gameObject.SetActive(any);
                shaft.localPosition = new Vector3(0f, shaftTop, 0f);
                shaft.localScale = new Vector3(1f, Mathf.Max(shaftLength, 0.01f), 1f);
            }
        }

        // the builder's ghost (a copy of the model): its four legs at these spots and lengths
        public static void ShowGhostLegs(Transform ghost, Vector3[] spots, float[] lengths)
        {
            if (ghost == null)
                return;
            for (int k = 0; k < 4; k++)
            {
                var leg = ghost.Find(PlatformPrefab.LegName + k);
                if (leg == null)
                    continue;
                PoseLeg(leg, leg.Find(PlatformPrefab.ShaftName), leg.Find(PlatformPrefab.FootName), spots[k], lengths[k]);
            }
        }

        // the ground under the four leg spots; true when any of them changed. Where the world under a spot is not loaded
        // (PlatformSystem.ColumnBuilt) the leg keeps its last measure (LegKept: no change, so no REPORT), and a leg never
        // measured stays "not measured", not drawn. LegsWaiting: the piece is measured again within a second (PlatformSystem.Tick),
        // not only at the 5 s tick, so the leg comes as soon as its ground is built.
        public bool MeasureLegs()
        {
            bool changed = false, waiting = false;
            for (int k = 0; k < 4; k++)
            {
                LegKept[k] = false;
                string what;
                float length;
                if (Capped)
                {
                    what = $"none: on the roof of module {Room.Id}";
                    length = LegNone;
                }
                else
                {
                    var spot = transform.TransformPoint(LegLocal[k]);
                    if (!PlatformSystem.ColumnBuilt(spot))
                    {
                        waiting = true;
                        LegKept[k] = LegLength[k] != LegUnmeasured;
                        if (!LegKept[k])
                            LegGround[k] = "not measured: the world under it is not loaded yet";
                        continue;
                    }
                    length = PlatformSystem.GroundUnder(this, spot, out what);
                }
                LegGround[k] = what;
                float before = LegLength[k];
                if ((before < 0f) != (length < 0f) || Mathf.Abs(before - length) > 0.02f)
                {
                    LegLength[k] = length;
                    changed = true;
                }
            }
            bool room = MeasureUtilityRoom(out bool roomWaiting);
            if (roomWaiting)
                waiting = true;
            else if (room != UtilityRoom)
            {
                UtilityRoom = room;
                changed = true;
            }
            if (waiting && !LegsWaiting)
                _waitingSince = Time.time;
            LegsWaiting = waiting;
            return changed;
        }

        // the leg kept its last measure: the world under it is not loaded (MeasureLegs)
        [NonSerialized] public readonly bool[] LegKept = new bool[4];
        // some leg or the utility box's footprint waits for the world under it to load (MeasureLegs)
        public bool LegsWaiting { get; private set; }
        [NonSerialized] private float _waitingSince;
        public float WaitingFor => LegsWaiting ? Time.time - _waitingSince : 0f;

        // A piece in the group whose own ground is not known yet (a leg never measured, its world not loaded): the
        // support rule cannot be asked of it (placing beside it, removing a piece of its group)
        public bool GroundUnknown => LegsWaiting && !Stands;

        // ---------------------------------------------------------------- the colliders

        public void BuildShell()
        {
            if (!IsFinished || !PoseIsReal)
                return;
            if (Shell == null)
                Shell = PlatformShell.Create(this);
            if (Shell.Rebuild())
                PlatformSystem.FeetAbove(this);
        }

        private void DestroyShell()
        {
            if (Shell != null)
                Destroy(Shell.gameObject);
            Shell = null;
        }

        private void KeepShellPose()
        {
            if (Shell == null)
            {
                BuildShell();
                return;
            }
            var t = Shell.transform;
            if ((t.position - transform.position).sqrMagnitude > 1e-6f || Quaternion.Angle(t.rotation, transform.rotation) > 0.01f)
            {
                ModularBaseSystem.Log($"Base Platform {Id}: its colliders were made at {t.position}: moved to {transform.position}");
                t.SetPositionAndRotation(transform.position, transform.rotation);
                t.gameObject.name = $"PlatformShell {Id}";
                PlatformSystem.MarkDirty();
            }
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append($"Base Platform {Id} at {transform.position} yaw {transform.eulerAngles.y:0}: {(IsFinished ? "finished" : "UNFINISHED")}");
            sb.Append(Capped ? $"; upper storey, on the roof of module {Room.Id} (cap {(Cap != null && Cap.activeSelf ? "shown" : "hidden: a module stands on it")})" : Upper ? "; upper storey" : "; ground deck");
            if (!IsFinished)
                return sb.ToString();
            sb.Append("; sides ");
            for (int s = 0; s < 4; s++)
                sb.Append($"{s}:{(Neighbour[s] != null ? "joint->" + Neighbour[s].Id : AgainstRoom[s] ? "against a room" : "rim")} ");
            sb.Append("; corners ");
            for (int k = 0; k < 4; k++)
                sb.Append($"{k}:{Corners[k]} ");
            sb.Append("; legs ");
            for (int k = 0; k < 4; k++)
            {
                float l = LegLength[k];
                string length = l == LegUnmeasured ? "not measured" : l < 0f ? "no ground within reach" : l == 0f ? "the ground is in the deck" : $"{l:0.00} m";
                sb.Append($"{k}:{(OwnsLeg[k] ? "own" : "shared")} {length} ({LegGround[k]}){(LegKept[k] ? " kept: the world under it is not loaded" : "")}{(DrumAt[k] ? " drum" : "")} ");
            }
            sb.Append($"; colliders {(Shell != null ? Shell.Pieces.ToString() : "none")}");
            if (Utility != null)
                sb.Append($"; utility box {(Utility.activeSelf ? "shown" : Capped ? "hidden (on a room's roof)" : UtilityRoom ? "on another piece" : $"hidden (the ground under its footprint not {D.UtilityClearance:0.00} .. {D.UtilityGroundWithin:0.00} m under the deck's underside)")}");
            return sb.ToString().TrimEnd();
        }
    }

    public class PlatformGroup
    {
        public int Id;
        public readonly List<PlatformController> Pieces = new List<PlatformController>();
        // the lift the modules standing on its (uncapped) pieces hold it at: 0 flat (upper), GroundLift on their feet
        // (ground), NaN when none stands on it (Recompute)
        public float HeldLift = float.NaN;
        public string Name => $"platform group #{Id}";
    }

    // The colliders of a finished piece, apart from it (see PlatformPrefab): the deck, and each drawn leg and its foot
    // pad. Made and destroyed by its PlatformController, rebuilt when the legs change, never saved.
    public class PlatformShell : MonoBehaviour
    {
        public PlatformController Platform;
        private string _key;
        private Transform _content;
        public int Pieces { get; private set; }

        public static PlatformShell Create(PlatformController platform)
        {
            var go = new GameObject($"PlatformShell {platform.Id}");
            go.transform.SetPositionAndRotation(platform.transform.position, platform.transform.rotation);
            var shell = go.AddComponent<PlatformShell>();
            shell.Platform = platform;
            return shell;
        }

        // true when it was rebuilt; deckOnly: the deck box alone (an unfinished piece, review S3)
        public bool Rebuild(bool deckOnly = false)
        {
            var p = Platform;
            if (p == null)
                return false;
            bool cap = p.Capped, carried = cap && PlatformSystem.ModuleOnDeck(p);
            var sb = new StringBuilder(carried ? "cap under a module;" : cap ? "cap;" : deckOnly ? "deck only;" : "");
            for (int k = 0; k < 4 && !deckOnly && !cap; k++)
                sb.Append(p.OwnsLeg[k] ? $"{p.LegLength[k]:0.00}@{p.LegLocal[k].x:0.00},{p.LegLocal[k].z:0.00};" : "-;");
            string key = sb.ToString();
            if (key == _key && _content != null)
                return false;
            _key = key;
            if (_content != null)
                Destroy(_content.gameObject);
            _content = new GameObject("Colliders").transform;
            _content.SetParent(transform, false);
            Pieces = 0;
            // over a room: the cap's thin box, its top over the room's roof collider (an aim from above meets the cap);
            // none under a module standing on it (a Ladder Hatch between the two must stay open)
            if (carried)
                return true;
            if (cap)
            {
                Box("Deck", PlatformPart.Deck, new Vector3(0f, (D.CapColliderBottom + D.CapTop) / 2f, 0f), new Vector3(D.Cell, D.CapTop - D.CapColliderBottom, D.Cell));
                return true;
            }
            Box("Deck", PlatformPart.Deck, new Vector3(0f, -D.DeckThick / 2f, 0f), new Vector3(D.Cell, D.DeckThick, D.Cell));
            for (int k = 0; k < 4 && !deckOnly; k++)
            {
                float length = p.LegLength[k];
                if (!p.OwnsLeg[k] || length <= 0.005f)
                    continue;
                var at = p.LegLocal[k];
                float top = -D.DeckThick, bottom = top - length;
                Box("Leg", PlatformPart.Leg, new Vector3(at.x, (top + bottom) / 2f, at.z), new Vector3(D.LegColliderWidth, length, D.LegColliderWidth));
                Box("Foot", PlatformPart.Foot, new Vector3(at.x, bottom - D.LegSink + D.LegFootHeight / 2f, at.z), new Vector3(2f * D.LegFootHalf, D.LegFootHeight, 2f * D.LegFootHalf));
            }
            return true;
        }

        private void Box(string name, PlatformPart part, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_content, false);
            go.transform.localPosition = center;
            go.layer = LayerID.Default;
            var collider = go.AddComponent<BoxCollider>();
            collider.size = size;
            var piece = go.AddComponent<PlatformPiece>();
            piece.Platform = Platform;
            piece.Part = part;
            Pieces++;
        }
    }

    public enum PlatformPart { Deck, Leg, Foot }

    // On every platform collider: which piece and what it is. An IObstacle, as a module's ShellPiece, so the game's base
    // pieces cannot be built through the deck (Builder.FindObstacle); it never blocks a deconstruction.
    public class PlatformPiece : MonoBehaviour, IObstacle
    {
        public PlatformController Platform;
        public PlatformPart Part;

        public bool IsDeconstructionObstacle() => false;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            return true;
        }
    }

    // The platforms as a whole: joins, groups, rims and corners, the legs (one per grid point), the railings on decks,
    // what stands on a deck, and the REPORT lines. Ticked once a frame by any finished piece.
    public static class PlatformSystem
    {
        public static readonly List<PlatformGroup> Groups = new List<PlatformGroup>();
        public const string RailCollidersName = "PlatformRailColliders";

        private static bool _dirty = true;
        private static int _lastFrame = -1;
        private static int _nextGroupId = 1;
        private static float _nextRecompute;
        private static float _reportAt = -1f;
        private static string _reportReason;
        private static readonly Dictionary<int, string> _lastLines = new Dictionary<int, string>();

        public static void MarkDirty() => _dirty = true;

        public static void Tick()
        {
            if (_lastFrame == Time.frameCount)
                return;
            _lastFrame = Time.frameCount;
            try
            {
                if (WaitScreen.IsWaiting)
                    return;
                if (_dirty || Time.time >= _nextRecompute)
                    Recompute();
                // the ground under the legs, each piece every 5 s (terrain that loads late or changes); never from a pose
                // that is not real yet (a piece read back at the origin)
                bool legsChanged = false;
                foreach (var p in PlatformController.All)
                {
                    if (p == null || !p.IsFinished || !p.PoseIsReal || Time.time < p.NextLegs)
                        continue;
                    p.NextLegs = Time.time + 5f + (Mathf.Abs(p.GetInstanceID()) % 10) * 0.1f;
                    if (p.MeasureLegs())
                    {
                        p.ApplyLayout();
                        p.BuildShell();
                        ScheduleReport($"the legs of Base Platform {p.Id} changed");
                        legsChanged = true;
                    }
                    // the world under a leg is not loaded: asked again within a second, measured once it is built
                    if (p.LegsWaiting)
                    {
                        p.NextLegs = Mathf.Min(p.NextLegs, Time.time + 1f);
                        WarnIfStillWaiting(p.transform.position, p.WaitingFor, $"Base Platform {p.Id}: the world under its legs");
                    }
                }
                if (legsChanged)
                    PlaceUtility();
                if (_reportAt >= 0f && Time.time >= _reportAt)
                {
                    _reportAt = -1f;
                    Report(_reportReason);
                    _reportReason = null;
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("platform.Tick", $"PlatformSystem.Tick failed: {ex}");
            }
        }

        private static void ScheduleReport(string reason)
        {
            _reportReason = _reportReason == null ? reason : _reportReason.Contains(reason) ? _reportReason : _reportReason + "; " + reason;
            _reportAt = Time.time + 1.5f;
        }

        // ---------------------------------------------------------------- the grid

        private static bool QuarterTurns(Quaternion a, Quaternion b)
        {
            float dy = Mathf.DeltaAngle(a.eulerAngles.y, b.eulerAngles.y);
            return Mathf.Abs(dy - 90f * Mathf.Round(dy / 90f)) <= 1f;
        }

        // the side of a cell at (position, rotation) that piece q stands beside, on the same grid and deck height; else -1
        public static int NeighbourSide(Vector3 position, Quaternion rotation, PlatformController q)
        {
            if (q == null || !QuarterTurns(rotation, q.transform.rotation))
                return -1;
            var local = Quaternion.Inverse(rotation) * (q.transform.position - position);
            if (Mathf.Abs(local.y) > 0.05f)
                return -1;
            for (int s = 0; s < 4; s++)
            {
                var e = D.SideDir[s] * D.Cell;
                if (new Vector2(local.x - e.x, local.z - e.z).sqrMagnitude < 0.01f)
                    return s;
            }
            return -1;
        }

        // a piece (any state, in place) in the cell centred here, at about this deck height
        public static PlatformController PieceAt(Vector3 centre, PlatformController except)
        {
            foreach (var q in PlatformController.All)
            {
                if (q == null || q == except || !q.PoseIsReal)
                    continue;
                var d = q.transform.position - centre;
                if (new Vector2(d.x, d.z).sqrMagnitude < 0.25f && Mathf.Abs(d.y) < 0.6f)
                    return q;
            }
            return null;
        }

        // the piece a collider belongs to (its colliders, or anything under it)
        public static PlatformController PlatformOf(Collider c)
        {
            if (c == null)
                return null;
            var piece = c.GetComponent<PlatformPiece>();
            if (piece != null)
                return piece.Platform;
            return c.GetComponentInParent<PlatformController>();
        }

        // a finished piece whose deck is under (or at) this point: over its footprint, within 0.6 m of its deck top
        public static PlatformController DeckUnder(Vector3 world)
        {
            foreach (var p in PlatformController.All)
                if (p != null && p.IsFinished && p.PoseIsReal && p.Over(world, 0f) && Mathf.Abs(world.y - p.DeckTop) < 0.6f)
                    return p;
            return null;
        }

        // ---------------------------------------------------------------- storeys (upper-storey decks)

        // Is a deck top at (position, rotation) on a storey line of a habitat: a module (any state, in place) on the same
        // grid (quarter turns, the cell's centre on its 5 m grid) whose origin is k storeys (k >= 1) under the deck top.
        // A ground-floor module's storey lines are those of its whole habitat, so a deck beside an upper module or a
        // module on an upper deck finds them through the modules under them. Derived, never saved; a ground deck (its
        // top GroundLift under a module's origin) never is one. Only modules within StoreyLineReach across the floor
        // count (review of f612295: a module built far off on the grid must not turn a deck upper).
        public static bool OnStoreyLine(Vector3 position, Quaternion rotation)
        {
            foreach (var m in ModuleController.All)
            {
                if (m == null || !m.PoseIsReal || !QuarterTurns(rotation, m.transform.rotation))
                    continue;
                var flat = m.transform.position - position;
                if (new Vector2(flat.x, flat.z).magnitude > D.StoreyLineReach)
                    continue;
                var local = m.transform.InverseTransformPoint(position);
                if (Mathf.Abs(local.x - D.Cell * Mathf.Round(local.x / D.Cell)) > 0.1f || Mathf.Abs(local.z - D.Cell * Mathf.Round(local.z / D.Cell)) > 0.1f)
                    continue;
                float rise = position.y - m.transform.position.y;
                int k = Mathf.RoundToInt(rise / D.Storey);
                if (k >= 1 && Mathf.Abs(rise - k * D.Storey) < 0.05f)
                    return true;
            }
            return false;
        }

        // Is a piece at (position, rotation) upper before Recompute has judged it (the builder, a piece being built): as
        // the finished piece beside it, whose group is judged as one (Recompute); with none beside, by the storey line.
        // On a room's roof always upper (a capped piece is, whatever its group); a capped piece beside says nothing
        // about its group.
        public static bool UpperAt(Vector3 position, Quaternion rotation)
        {
            if (RoomUnder(position, rotation) != null)
                return true;
            foreach (var q in PlatformController.All)
                if (q != null && q.IsFinished && q.PoseIsReal && q.Group != null && !q.Capped && NeighbourSide(position, rotation, q) >= 0)
                    return q.Upper;
            return OnStoreyLine(position, rotation);
        }

        // the groups beside a new piece at (position, rotation) held at different lifts (modules on their feet on one,
        // flat on the other): the piece would join them into one group judged one way, and a module would lose its
        // footing (re-check of d8200bd)
        public static bool JoinsHeldGroups(Vector3 position, Quaternion rotation)
        {
            float seen = float.NaN;
            foreach (var q in PlatformController.All)
            {
                if (q == null || !q.IsFinished || !q.PoseIsReal || q.Group == null || float.IsNaN(q.Group.HeldLift) || NeighbourSide(position, rotation, q) < 0)
                    continue;
                if (!float.IsNaN(seen) && seen != q.Group.HeldLift)
                    return true;
                seen = q.Group.HeldLift;
            }
            return false;
        }

        // the lift of a module on a deck at (position, rotation) before the piece is there (the builder)
        public static float ModuleLiftAt(Vector3 position, Quaternion rotation) => UpperAt(position, rotation) ? 0f : D.GroundLift;

        // the module (any state, in place) in this cell whose roof top is the deck top here: the piece lies on its roof
        public static ModuleController RoomUnder(Vector3 position, Quaternion rotation)
        {
            foreach (var m in ModuleController.All)
            {
                if (m == null || !m.PoseIsReal || !QuarterTurns(rotation, m.transform.rotation))
                    continue;
                var d = m.transform.position - position;
                if (new Vector2(d.x, d.z).sqrMagnitude < 0.01f && Mathf.Abs(m.transform.position.y + D.Storey - position.y) < 0.05f)
                    return m;
            }
            return null;
        }

        // A module's (any state, in place) height: from the ground its feet stand on (GroundLift under its origin) to
        // its roof top. TouchesSlab: it reaches the height of a deck's slab with this top (its rim, -0.55 .. +0.005):
        // the room under a cap or beside an upper deck (its roof at the deck top), a ground module at the deck's level
        // (its feet on the deck top), one standing higher or lower whose storey spans the slab.
        public static bool TouchesSlab(ModuleController m, float deckTop) =>
            m != null && m.transform.position.y - D.GroundLift < deckTop + D.RimProud + 0.015f && m.transform.position.y + D.Storey > deckTop + D.RimBottom;

        // a Dock Bay's structure (VolumeBottom up to its roof, BayHeight) reaches the slab's height: the rim and drum
        // test. Not the reserved volume's top (review of 23cf90b: a deck over open water a storey over the bay's roof
        // lost its rims); the legs keep out of the whole volume (ClearOfRooms)
        private static bool TouchesSlab(DockBayController b, float deckTop) =>
            b != null && b.transform.position.y + DockBayController.VolumeBottom < deckTop + D.RimProud + 0.015f && b.transform.position.y + D.BayHeight > deckTop + D.RimBottom;

        // LegsBeside: a module reaching under the deck's underside, within the legs' reach: a leg beside it runs past
        // its walls, posts and feet (a ground module wholly over the deck top does not)
        private static bool LegsBeside(ModuleController m, float deckTop) =>
            m != null && m.transform.position.y - D.GroundLift < deckTop - D.DeckThick - 0.01f && m.transform.position.y + D.Storey > deckTop - D.DeckThick - D.LegReach;

        // Side s of a deck at (position, rotation) stands against a room: a module in the cell beside, or a Dock Bay
        // over that cell, at the slab's height (kit fix pass 1: the rim and its band reach 68 mm past the cell line, so
        // a rim is drawn only on a side with nothing beside it; against a room the side is a joint)
        public static bool RoomBeside(Vector3 position, Quaternion rotation, int s)
        {
            var cell = position + rotation * (D.SideDir[s] * D.Cell);
            foreach (var m in ModuleController.All)
            {
                if (m == null || !m.PoseIsReal || !QuarterTurns(rotation, m.transform.rotation))
                    continue;
                var d = m.transform.position - cell;
                if (new Vector2(d.x, d.z).sqrMagnitude < 0.01f && TouchesSlab(m, position.y))
                    return true;
            }
            foreach (var b in DockBayController.All)
            {
                if (b == null || !b.PoseIsReal || !TouchesSlab(b, position.y))
                    continue;
                for (int j = 0; j < 2; j++)
                {
                    var d = DockBayController.CellCentre(b.transform.position, b.transform.rotation, j) - cell;
                    if (new Vector2(d.x, d.z).sqrMagnitude < 0.01f)
                        return true;
                }
            }
            return false;
        }

        // A room (a module, a cap's room, a Dock Bay) at the slab's height in one of the four cells round a grid point
        // (world): the point gets no drum (it would stand in the room's beam; kit fix pass 1)
        public static bool RoomAtPoint(Vector3 point, float deckTop)
        {
            foreach (var m in ModuleController.All)
            {
                if (m == null || !m.PoseIsReal || !TouchesSlab(m, deckTop))
                    continue;
                var l = m.transform.InverseTransformPoint(point);
                if (Mathf.Abs(l.x) < D.Half + 0.1f && Mathf.Abs(l.z) < D.Half + 0.1f)
                    return true;
            }
            foreach (var b in DockBayController.All)
            {
                if (b == null || !b.PoseIsReal || !TouchesSlab(b, deckTop))
                    continue;
                var l = b.transform.InverseTransformPoint(point);
                if (Mathf.Abs(l.x) < D.BayHalfLength + 0.1f && Mathf.Abs(l.z) < D.BayHalfDepth + 0.1f)
                    return true;
            }
            return false;
        }

        // A deck's leg spot (world) kept LegInsetWall from the wall of any room a leg beside it would run past
        // (LegsBeside; any deck, ground or upper): the spot is pushed straight out from a wall it is closer to than
        // that (outside the room's cell, beside one of its sides). The same world point for every piece that shares it.
        // moved: it was pushed.
        public static Vector3 ClearOfRooms(Vector3 spot, float deckTop, out bool moved)
        {
            moved = false;
            foreach (var m in ModuleController.All)
            {
                if (m == null || !m.PoseIsReal || !LegsBeside(m, deckTop))
                    continue;
                // a room whose roof is under the deck's underside: a spot on its cell line stands on that roof's edge,
                // it is not pushed off (only a spot beside it is)
                if (m.transform.position.y + D.Storey <= deckTop - D.DeckThick + 0.01f)
                {
                    var l = m.transform.InverseTransformPoint(spot);
                    if (Mathf.Abs(l.x) <= D.Half + 0.01f && Mathf.Abs(l.z) <= D.Half + 0.01f)
                        continue;
                }
                moved |= PushOut(m.transform, D.Half, D.Half, ref spot);
            }
            // a Dock Bay's reserved volume (no leg in it, the collar and foot included)
            foreach (var b in DockBayController.All)
                if (b != null && b.PoseIsReal && b.transform.position.y + DockBayController.VolumeBottom < deckTop - D.DeckThick - 0.01f
                    && b.transform.position.y + DockBayController.VolumeTop > deckTop - D.DeckThick - D.LegReach)
                    moved |= PushOut(b.transform, D.BayHalfLength, D.BayHalfDepth, ref spot);
            return spot;
        }

        // two quadrants of a grid point (bit 0: +x, bit 1: +z) side by side, not diagonal
        private static bool SideBySide(HashSet<int> two)
        {
            var q = two.ToArray();
            return (q[0] & 1) == (q[1] & 1) || (q[0] & 2) == (q[1] & 2);
        }

        // a spot within LegInsetWall of a side of the footprint (half extents hx, hz about t) and beside it (the other
        // axis within the footprint's span): pushed straight out from that side
        private static bool PushOut(Transform t, float hx, float hz, ref Vector3 spot)
        {
            var l = t.InverseTransformPoint(spot);
            float ax = Mathf.Abs(l.x), az = Mathf.Abs(l.z);
            if (ax >= hx + D.LegInsetWall - 0.001f || az >= hz + D.LegInsetWall - 0.001f)
                return false;
            if (ax >= hx - 0.01f && az < hz + 0.02f)
                l.x = Mathf.Sign(l.x) * (hx + D.LegInsetWall);
            else if (az >= hz - 0.01f && ax < hx + 0.02f)
                l.z = Mathf.Sign(l.z) * (hz + D.LegInsetWall);
            else
                return false;
            spot = t.TransformPoint(l);
            return true;
        }

        // a finished deck a module at this origin stands on: flat on it (the origin on the deck top: an upper deck) or
        // on its feet (GroundLift over it: a ground deck). Either lift, whatever the piece is judged now (review of
        // f612295: a module must not lose its deck when the piece's storey changes); flat: the first.
        public static PlatformController DeckForModuleAt(Vector3 origin) => DeckForModuleAt(origin, out _);

        public static PlatformController DeckForModuleAt(Vector3 origin, out bool flat)
        {
            flat = false;
            foreach (var p in PlatformController.All)
            {
                if (p == null || !p.IsFinished || !p.PoseIsReal || !p.Over(origin, -0.5f))
                    continue;
                float rise = origin.y - p.DeckTop;
                if (Mathf.Abs(rise) < 0.05f || Mathf.Abs(rise - D.GroundLift) < 0.05f)
                {
                    flat = Mathf.Abs(rise) < 0.05f;
                    return p;
                }
            }
            return null;
        }

        // the piece (finished, in place) lying on module m's roof with its cap shown (no module stands on it): the room
        // looks as under a stacked module (its storey seals)
        public static PlatformController CapOn(ModuleController m)
        {
            if (m == null)
                return null;
            var top = m.transform.TransformPoint(new Vector3(0f, D.Storey, 0f));
            foreach (var p in PlatformController.All)
                if (p != null && p.IsFinished && p.PoseIsReal && p.Over(top, -0.5f) && Mathf.Abs(p.DeckTop - top.y) < 0.05f && !ModuleOnDeck(p))
                    return p;
            return null;
        }

        // the piece (any state, in place) on module m's roof: m cannot be taken down under it
        public static PlatformController DeckOnRoof(ModuleController m)
        {
            if (m == null)
                return null;
            var top = m.transform.TransformPoint(new Vector3(0f, D.Storey, 0f));
            foreach (var p in PlatformController.All)
                if (p != null && p.PoseIsReal && p.Over(top, -0.5f) && Mathf.Abs(p.DeckTop - top.y) < 0.05f)
                    return p;
            return null;
        }

        // what a leg standing on module m's roof says it stands on (GroundUnder, LegGround)
        public static string RoofName(ModuleController m) => $"the roof of module {m.Id}";

        // a finished piece with a leg of its own standing on module m's roof (review of f612295: m cannot be taken
        // down from under it either)
        public static PlatformController LegsOnRoof(ModuleController m)
        {
            if (m == null)
                return null;
            string name = RoofName(m);
            foreach (var p in PlatformController.All)
            {
                if (p == null || !p.IsFinished || !p.PoseIsReal)
                    continue;
                for (int k = 0; k < 4; k++)
                    if (p.OwnsLeg[k] && p.LegLength[k] >= 0f && p.LegGround[k] == name)
                        return p;
            }
            return null;
        }

        // a finished upper deck in front of module m's side s at its floor's level (the module's origin): a Bubble Door
        // of an upper room has its steps down onto it (their bottom tread under the deck: they drop 0.30, not 0.45)
        public static bool UpperDeckInFront(ModuleController m, int s)
        {
            if (m == null)
                return false;
            var cell = m.CellOrigin(s);
            foreach (var p in PlatformController.All)
                if (p != null && p.IsFinished && p.PoseIsReal && p.Upper && p.Over(cell, -0.5f) && Mathf.Abs(p.DeckTop - cell.y) < 0.05f)
                    return true;
            return false;
        }

        public static void Recompute()
        {
            _dirty = false;
            _nextRecompute = Time.time + 5f;
            PlatformController.All.RemoveAll(p => p == null);
            var pieces = PlatformController.All.Where(p => p.IsFinished && p.PoseIsReal).ToList();
            foreach (var p in PlatformController.All)
            {
                for (int s = 0; s < 4; s++)
                    p.Neighbour[s] = null;
                p.Group = null;
            }

            // joins and groups (finished pieces only)
            var parent = new Dictionary<PlatformController, PlatformController>();
            foreach (var p in pieces)
                parent[p] = p;
            PlatformController Find(PlatformController p)
            {
                while (parent[p] != p)
                    p = parent[p] = parent[parent[p]];
                return p;
            }
            for (int i = 0; i < pieces.Count; i++)
                for (int j = i + 1; j < pieces.Count; j++)
                {
                    var a = pieces[i];
                    var b = pieces[j];
                    int s = NeighbourSide(a.transform.position, a.transform.rotation, b);
                    int t = s >= 0 ? NeighbourSide(b.transform.position, b.transform.rotation, a) : -1;
                    if (s < 0 || t < 0)
                        continue;
                    a.Neighbour[s] = b;
                    b.Neighbour[t] = a;
                    parent[Find(a)] = Find(b);
                }
            var lists = new Dictionary<PlatformController, List<PlatformController>>();
            foreach (var p in pieces)
            {
                var root = Find(p);
                if (!lists.TryGetValue(root, out var list))
                    lists[root] = list = new List<PlatformController>();
                list.Add(p);
            }
            var old = Groups.ToDictionary(g => g, g => g.Id);
            var oldOf = new Dictionary<PlatformController, int>();
            foreach (var g in Groups)
                foreach (var p in g.Pieces)
                    if (p != null)
                        oldOf[p] = g.Id;
            Groups.Clear();
            var taken = new HashSet<int>();
            foreach (var list in lists.Values.OrderByDescending(l => l.Count))
            {
                int id = 0;
                foreach (var p in list)
                    if (oldOf.TryGetValue(p, out int previous) && !taken.Contains(previous))
                    {
                        id = previous;
                        break;
                    }
                if (id == 0)
                    id = _nextGroupId++;
                taken.Add(id);
                var group = new PlatformGroup { Id = id };
                group.Pieces.AddRange(list.OrderBy(p => p.FullId, StringComparer.Ordinal));
                foreach (var p in group.Pieces)
                    p.Group = group;
                Groups.Add(group);
            }

            // the storeys: an upper deck, the room under a piece, the rooms beside its sides (any deck, kit fix pass 1: a
            // rim only on a side with nothing beside it)
            // A group is judged as one (its pieces share a deck top): held by a module standing on one of its pieces
            // (flat on it: upper; on its feet: ground), so a storey line coming or going never changes what a module
            // stands on (review of f612295); else upper when any of its pieces is on a storey line. A piece on a room's
            // roof (capped) is always upper, whatever its group: a module on it stacks on that room (re-check of
            // d8200bd: a ground deck at a roof's height beside it must not lift that module 0.15 off the room)
            foreach (var p in pieces)
                p.Room = RoomUnder(p.transform.position, p.transform.rotation);
            foreach (var group in Groups)
            {
                bool upper = false, held = false;
                foreach (var p in group.Pieces)
                {
                    float lift = LiftOfModuleOn(p);
                    if (float.IsNaN(lift) || p.Capped)
                        continue;
                    upper = held ? upper || lift == 0f : lift == 0f;
                    held = true;
                }
                group.HeldLift = held ? (upper ? 0f : D.GroundLift) : float.NaN;
                if (!held)
                    upper = group.Pieces.Any(p => OnStoreyLine(p.transform.position, p.transform.rotation));
                foreach (var p in group.Pieces)
                {
                    bool wasUpper = p.Upper;
                    p.Upper = upper || p.Capped;
                    if (p.Upper != wasUpper)
                        FeetAbove(p);   // a module on it stands flat (upper) or on its feet (ground): looked at again
                }
            }
            foreach (var p in pieces)
            {
                for (int s = 0; s < 4; s++)
                    p.AgainstRoom[s] = !p.Capped && RoomBeside(p.transform.position, p.transform.rotation, s);
            }

            // the corners (a side against a room counts as shared: no rim along it)
            foreach (var p in pieces)
                for (int k = 0; k < 4; k++)
                {
                    bool a = p.Neighbour[k] == null && !p.AgainstRoom[k], b = p.Neighbour[(k + 1) % 4] == null && !p.AgainstRoom[(k + 1) % 4];
                    if (a && b)
                        p.Corners[k] = PlatformController.CornerKind.Outer;
                    else if (a)
                        p.Corners[k] = PlatformController.CornerKind.RimAlongK;
                    else if (b)
                        p.Corners[k] = PlatformController.CornerKind.RimAlongNext;
                    else if (p.Neighbour[k] == null || p.Neighbour[(k + 1) % 4] == null)
                        p.Corners[k] = PlatformController.CornerKind.Flat;   // a room on one side or both: the joint strips meet
                    else
                    {
                        var diagonal = p.transform.TransformPoint((D.SideDir[k] + D.SideDir[(k + 1) % 4]) * D.Cell);
                        var n = p.Neighbour[k];
                        var d = n.Neighbour[n.SideToward(diagonal)];
                        p.Corners[k] = d != null && (d.transform.position - diagonal).sqrMagnitude < 0.04f ? PlatformController.CornerKind.Flat : PlatformController.CornerKind.Inner;
                    }
                }

            // the legs: one per grid point of a group, owned by the piece with the smallest identifier among those that
            // share the point; on the point where pieces stand all round it, else LegInset in from the deck's outline
            foreach (var group in Groups)
            {
                var anchor = group.Pieces[0].transform;
                Vector2Int Key(Vector3 world)
                {
                    var l = anchor.InverseTransformPoint(world);
                    return new Vector2Int(Mathf.RoundToInt(l.x / D.Half), Mathf.RoundToInt(l.z / D.Half));
                }
                // a piece on a room's roof has no legs and is no quadrant of a point: its neighbours' legs stand clear of
                // the room (ClearOfRooms)
                foreach (var p in group.Pieces)
                    for (int k = 0; k < 4; k++)
                    {
                        p.DrumAt[k] = false;
                        if (p.Capped)
                            p.OwnsLeg[k] = false;
                    }
                var points = new Dictionary<Vector2Int, List<(PlatformController piece, int corner)>>();
                foreach (var p in group.Pieces.Where(q => !q.Capped))
                    for (int k = 0; k < 4; k++)
                    {
                        var key = Key(p.CornerWorld(k));
                        if (!points.TryGetValue(key, out var sharers))
                            points[key] = sharers = new List<(PlatformController, int)>();
                        sharers.Add((p, k));
                    }
                foreach (var sharers in points.Values)
                {
                    var owner = sharers.OrderBy(x => x.piece.FullId, StringComparer.Ordinal).First().piece;
                    foreach (var (p, k) in sharers)
                    {
                        var point = p.CornerWorld(k);
                        var quadrants = new HashSet<int>();
                        foreach (var (q, _) in sharers)
                        {
                            var d = p.transform.InverseTransformDirection(q.transform.position - point);
                            quadrants.Add((d.x > 0f ? 1 : 0) + (d.z > 0f ? 2 : 0));
                        }
                        float ox = 0f, oz = 0f;
                        if (quadrants.Count == 1)
                        {
                            int only = quadrants.First();
                            ox = (only & 1) != 0 ? D.LegInset : -D.LegInset;
                            oz = (only & 2) != 0 ? D.LegInset : -D.LegInset;
                        }
                        else if (quadrants.Count == 2)
                        {
                            var two = quadrants.ToArray();
                            if ((two[0] & 1) == (two[1] & 1))
                                ox = (two[0] & 1) != 0 ? D.LegInset : -D.LegInset;
                            if ((two[0] & 2) == (two[1] & 2))
                                oz = (two[0] & 2) != 0 ? D.LegInset : -D.LegInset;
                        }
                        else if (quadrants.Count == 3)
                        {
                            int missing = Enumerable.Range(0, 4).First(i => !quadrants.Contains(i));
                            ox = (missing & 1) != 0 ? -D.LegInset : D.LegInset;
                            oz = (missing & 2) != 0 ? -D.LegInset : D.LegInset;
                        }
                        var spot = p.transform.InverseTransformPoint(point) + new Vector3(ox, 0f, oz);
                        spot.y = 0f;
                        // any deck: clear of the rooms a leg beside them would run past (their posts, side frames and
                        // feet; kit fix pass 1: the fat collar and foot)
                        spot = p.transform.InverseTransformPoint(ClearOfRooms(p.transform.TransformPoint(spot), p.DeckTop, out bool moved));
                        spot.y = 0f;
                        if ((p.LegLocal[k] - spot).sqrMagnitude > 1e-4f)
                        {
                            p.LegLocal[k] = spot;
                            p.LegLength[k] = PlatformController.LegUnmeasured;
                            p.NextLegs = 0f;   // measured again at once (this Tick)
                        }
                        p.OwnsLeg[k] = p == owner;
                        // the drum on the leg axis at an outer grid point (kit fix pass 1, mk_scene.platform_plan): a lone
                        // corner (one piece) or an edge joint of two pieces side by side; not at an inner corner (three),
                        // a middle point (four) or between two diagonal pieces (the leg on the point); not where a room, a
                        // cap's room or a Dock Bay touches the point; not on a leg pushed clear of a room
                        bool outerPoint = quadrants.Count == 1 || (quadrants.Count == 2 && SideBySide(quadrants));
                        // stage 7 fix pass: nor at a lone corner where Exterior Stairs come down beside it (their bracket
                        // is cut into that drum; at an edge joint it stays clear of the drum, kit 1cafb9ed)
                        p.DrumAt[k] = p == owner && outerPoint && !moved && !RoomAtPoint(point, p.DeckTop)
                            && !(quadrants.Count == 1 && ExteriorStairsController.CutsDrum(p.transform.TransformPoint(spot), p.DeckTop));
                    }
                }
            }

            foreach (var p in PlatformController.All)
            {
                if (pieces.Contains(p))
                {
                    p.ApplyLayout();
                    p.BuildShell();
                }
                else
                    p.ShowLone();
            }
            PlaceUtility();

            DeriveRailings();
            foreach (var f in FittingController.All)
                if (f != null && f.Kind == FittingKind.Railing && f.Module == null)
                {
                    f.ApplyDerived();
                    KeepRailColliders(f);
                }
            // stage 7: the Exterior Stairs on the decks look at their platform and their ground again
            ExteriorStairsController.MarkAllDirty();

            // a line per group, logged when it changes
            var seen = new HashSet<int>();
            foreach (var group in Groups)
            {
                seen.Add(group.Id);
                string line = GroupLine(group);
                if (!_lastLines.TryGetValue(group.Id, out var before) || before != line)
                {
                    _lastLines[group.Id] = line;
                    ModularBaseSystem.Log(line + (before != null ? "" : " (new)"));
                    ScheduleReport("the platforms changed");
                }
            }
            foreach (var id in _lastLines.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                ModularBaseSystem.Log($"platform group #{id}: gone");
                _lastLines.Remove(id);
                ScheduleReport("the platforms changed");
            }
        }

        // PF_Utility (the machinery box, kit only) under one piece per group: the first of its pieces (by identifier,
        // the group's own order) with room under its footprint (UtilityRoom); none when no piece has the room.
        // Derived, never saved.
        public static void PlaceUtility()
        {
            foreach (var group in Groups)
            {
                var chosen = group.Pieces.FirstOrDefault(p => p != null && p.Utility != null && !p.Capped && p.UtilityRoom);
                foreach (var p in group.Pieces)
                    if (p != null)
                        p.ShowUtility(p == chosen);
            }
        }

        // ---------------------------------------------------------------- the ground

        // TerrainInDeck looks from this far over the deck top
        public const float GroundAbove = 4.5f;

        // Is the world at this column (from "above" over the point to "below" under it) loaded and built, so a ray there
        // tells the truth? It uses the game's own test, LargeWorldStreamer.IsRangeActiveAndBuilt: the terrain's collision
        // level is built there and its Medium, Far and VeryFar entity cells are loaded. DescendToGround and
        // JumperWalkOnGround ask it the same way before they trust the ground. Far from the player, the sea floor under a
        // platform or a module is unloaded and a ray finds nothing (the 20:44 log: the legs of ba55fe41 came and went
        // as he swam away and back). "Cannot tell" (the streamer missing or not ready: the main menu, the load) counts as
        // not built, and this never throws.
        public static bool TerrainBuilt(Vector3 point, float above, float below)
        {
            try
            {
                var streamer = LargeWorldStreamer.main;
                if (streamer == null || !streamer.IsReady())
                    return false;
                var centre = new Vector3(point.x, point.y + (above - below) / 2f, point.z);
                return streamer.IsRangeActiveAndBuilt(new Bounds(centre, new Vector3(0.2f, above + below, 0.2f)));
            }
            catch (Exception)
            {
                return false;
            }
        }

        // a test that stays "not built" near the player would leave legs, feet or steps waiting for ever: said once
        private static readonly HashSet<string> _waitWarned = new HashSet<string>();

        public static void WarnIfStillWaiting(Vector3 at, float waited, string what)
        {
            var player = Player.main;
            if (waited < 15f || player == null || WaitScreen.IsWaiting || (player.transform.position - at).sqrMagnitude > 25f * 25f || !_waitWarned.Add(what))
                return;
            ModularBaseSystem.Warn($"{what} still counts as not loaded after {waited:0} s with the player {Vector3.Distance(player.transform.position, at):0} m away " +
                "(LargeWorldStreamer.IsRangeActiveAndBuilt false): it keeps its last state meanwhile");
        }

        // the column a leg's measure (GroundUnder) looks at, from GroundAbove over the deck top down to LegReach under
        // the deck's underside
        public static bool ColumnBuilt(Vector3 deckPoint) => TerrainBuilt(deckPoint, GroundAbove, D.DeckThick + D.LegReach);

        // From the deck top at this point down: the length of a leg from the deck's underside to the ground (0: the ground
        // is up in the deck here; LegNone: nothing within LegReach), and what it stands on. The ground is anything
        // static: terrain, rocks, a vanilla base, another group's deck, a module's roof under the deck (upper-storey
        // decks); never the player, a vehicle, a creature, an item, a moving body, bays, steps, railings or this group's
        // own colliders. A deck's column never holds a Dock Bay's volume (BuilderSnap refuses it).
        public static float GroundUnder(PlatformController self, Vector3 deckPoint, out string what)
        {
            var from = deckPoint + Vector3.up * 0.3f;
            float bottom = deckPoint.y - D.DeckThick;
            var hits = Physics.RaycastAll(from, Vector3.down, 0.3f + D.DeckThick + D.LegReach, ~((1 << LayerID.Player) | (1 << LayerID.Trigger)), QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var hit in hits)
            {
                // upper-storey decks: a leg never runs through a module; under the deck's underside one stands on it
                // (its roof: the ray comes down onto it from above)
                if (hit.point.y < bottom - 0.01f && !hit.collider.isTrigger)
                {
                    var shell = hit.collider.GetComponentInParent<ShellPiece>();
                    var module = shell != null ? shell.Module : hit.collider.GetComponentInParent<ModuleController>();
                    if (module != null)
                    {
                        what = RoofName(module);
                        return bottom - hit.point.y;
                    }
                }
                if (!Counts(self, hit.collider))
                    continue;
                if (hit.point.y >= bottom - 0.01f)
                {
                    // review S1: only the sea floor may be up in the deck; anything else there (a planter on the deck, a
                    // vanilla piece, a kinematic body) is not what the leg stands on: the ray looks on below it
                    if (hit.collider.gameObject.layer != LayerID.TerrainCollider)
                        continue;
                    what = GroundName(hit.collider);
                    return 0f;
                }
                // review S2: a spot buried deeper than the ray's 0.3 m start began inside the terrain and missed its
                // surface: the terrain alone, from 4.5 m over the deck top, says whether it is up in the deck here
                if (TerrainInDeck(deckPoint, bottom))
                {
                    what = "the sea floor";
                    return 0f;
                }
                what = GroundName(hit.collider);
                return bottom - hit.point.y;
            }
            if (TerrainInDeck(deckPoint, bottom))
            {
                what = "the sea floor";
                return 0f;
            }
            what = $"nothing within {D.LegReach:0} m";
            return PlatformController.LegNone;
        }

        // The terrain only (LayerID.TerrainCollider: the layer the game's foundation ghost casts against, BaseGhost, and
        // the one Voxeland gives its chunk colliders), from 4.5 m over the deck top down to the deck's underside: its
        // surface is up in the deck at this point. Not when that surface is the top of an overhang over open water: a
        // ray up from just over the deck's underside meets the overhang's underside then (from inside the terrain, a
        // buried spot, it meets nothing: mesh colliders are hit from their front only)
        private static bool TerrainInDeck(Vector3 deckPoint, float bottom)
        {
            const float above = GroundAbove;
            int terrain = 1 << LayerID.TerrainCollider;
            if (!Physics.Raycast(deckPoint + Vector3.up * above, Vector3.down, out var hit, above + (deckPoint.y - bottom) + 0.01f, terrain, QueryTriggerInteraction.Ignore)
                || hit.point.y < bottom - 0.01f)
                return false;
            var from = new Vector3(deckPoint.x, bottom + 0.02f, deckPoint.z);
            float up = hit.point.y - from.y - 0.02f;
            return up <= 0f || !Physics.Raycast(from, Vector3.up, up, terrain, QueryTriggerInteraction.Ignore);
        }

        // stage 7: what the Exterior Stairs land on is what a leg stands on
        public static bool CountsAsGround(Collider c) => Counts(null, c);

        private static bool Counts(PlatformController self, Collider c)
        {
            if (c == null || c.isTrigger)
                return false;
            var piece = c.GetComponent<PlatformPiece>();
            if (piece != null)
                return piece.Part == PlatformPart.Deck && piece.Platform != null && piece.Platform != self
                    && (self == null || self.Group == null || piece.Platform.Group != self.Group);
            if (c.GetComponentInParent<PlatformController>() != null || c.GetComponentInParent<Player>() != null || c.GetComponentInParent<Vehicle>() != null
                || c.GetComponentInParent<Creature>() != null || c.GetComponentInParent<Pickupable>() != null || c.GetComponentInParent<ShellPiece>() != null
                || c.GetComponentInParent<DockBayController>() != null || c.GetComponentInParent<DoorStepsTag>() != null || c.GetComponentInParent<FittingController>() != null
                || c.GetComponentInParent<ExteriorStairsController>() != null
                || c.GetComponent<MembraneBlockerTag>() != null)
                return false;
            var body = c.attachedRigidbody;
            return body == null || body.isKinematic;
        }

        private static string GroundName(Collider c)
        {
            if (c.gameObject.layer == LayerID.TerrainCollider)
                return "the sea floor";
            var piece = c.GetComponent<PlatformPiece>();
            if (piece != null && piece.Platform != null)
                return $"the deck of Base Platform {piece.Platform.Id}";
            var identifier = c.GetComponentInParent<PrefabIdentifier>();
            return $"'{(identifier != null ? identifier.name : c.name).Replace("(Clone)", "")}'";
        }

        // ---------------------------------------------------------------- what stands on a deck

        // a Bubble Door on side s of module m, which stands on a platform: its steps come down onto a deck in front at
        // the same height, else onto the ground within their reach at their foot (0.3 m over to 0.35 m under it); else none
        public static bool StepsLand(ModuleController m, int s) => StepsLand(m, s, out _);

        // unknown: no deck in front and nothing found at the foot, but the world there is not loaded (TerrainBuilt): the
        // answer is not known, and the caller keeps the steps as they are (PanelController.KeepSteps)
        public static bool StepsLand(ModuleController m, int s, out bool unknown)
        {
            unknown = false;
            if (m == null)
                return false;
            var cell = m.CellOrigin(s);
            // a deck in front at the module's level: GroundLift under its origin (a ground deck), or at it (an upper one)
            foreach (var p in PlatformController.All)
                if (p != null && p.IsFinished && p.PoseIsReal && Mathf.Abs(p.DeckTop + p.ModuleLift - cell.y) < 0.05f && p.Over(cell, -0.5f))
                    return true;
            var r = m.transform.rotation * D.SideRotation(s);
            var foot = m.transform.position + r * new Vector3(0f, D.FeetBottom, D.StepsFoot);
            var hits = Physics.RaycastAll(foot + Vector3.up * 0.3f, Vector3.down, 0.65f, ~((1 << LayerID.Player) | (1 << LayerID.Trigger)), QueryTriggerInteraction.Ignore);
            foreach (var hit in hits)
                if (Counts(null, hit.collider) && hit.collider.GetComponentInParent<PanelController>() == null)
                    return true;
            unknown = !TerrainBuilt(foot, 0.3f, 0.35f);
            return false;
        }

        // the modules standing on any piece below them: their feet are looked at again
        public static void FeetAbove(PlatformController p)
        {
            if (p == null)
                return;
            foreach (var m in ModuleController.All)
            {
                if (m == null)
                    continue;
                var ground = m.transform.position - Vector3.up * D.GroundLift;
                if (p.Over(ground, 0.1f) && ground.y - p.DeckTop < 0.6f && ground.y - p.DeckTop > -0.6f - D.GroundLift)
                    m.RecheckFeet();
            }
        }

        private static bool OnDeck(PlatformController p, Vector3 groundPoint) => p.Over(groundPoint, -0.5f) && Mathf.Abs(groundPoint.y - p.DeckTop) < 0.1f;

        // a module with its origin here stands on piece p: on its feet on a ground deck, flat on an upper one. Either
        // lift, whatever the piece is judged now (review of f612295: a storey line coming or going must not take the
        // piece from under the module standing on it)
        public static bool ModuleOn(PlatformController p, Vector3 origin) =>
            p != null && p.Over(origin, -0.5f) && origin.y - p.DeckTop > -0.1f && origin.y - p.DeckTop < D.GroundLift + 0.1f;

        // the lift of the module standing on piece p (0: flat, an upper deck; GroundLift: on its feet), or NaN for none
        private static float LiftOfModuleOn(PlatformController p)
        {
            foreach (var m in ModuleController.All)
                if (m != null && m.PoseIsReal && ModuleOn(p, m.transform.position))
                    return m.transform.position.y - p.DeckTop < D.GroundLift / 2f ? 0f : D.GroundLift;
            return float.NaN;
        }

        // why a finished piece cannot be taken down, or null
        public static string WhyNotRemovable(PlatformController p)
        {
            if (p == null || !p.IsFinished || !p.PoseIsReal)
                return null;
            foreach (var m in ModuleController.All)
                if (m != null && ModuleOn(p, m.transform.position))
                    return "A Habitat Module stands on this Base Platform: remove the module first";
            foreach (var bay in DockBayController.All)
            {
                if (bay == null || !bay.PoseIsReal)
                    continue;
                for (int j = 0; j < 2; j++)
                    if (OnDeck(p, DockBayController.CellCentre(bay.transform.position, bay.transform.rotation, j) - Vector3.up * D.GroundLift))
                        return $"Dock Bay {bay.Id} stands on this platform: remove it first";
            }
            foreach (var f in FittingController.All)
                if (f != null && f.Kind == FittingKind.Railing && f.Module == null && f.Platform == p && !PlatformController.All.Any(q => q != null && q != p && q.IsFinished && SegmentOn(q, f)))
                    return "A Railing stands on this platform: remove it first";
            // stage 7: Exterior Stairs come down from its edge
            if (ExteriorStairsController.All.Any(e => e != null && e.PoseIsReal && e.StandsOn(p)))
                return "Exterior Stairs come down from this platform: remove them first";
            // anything built on the deck (the game's outdoor pieces): it would float
            var centre = p.transform.position + Vector3.up * 0.25f;
            foreach (var c in Physics.OverlapBox(centre, new Vector3(D.Half - 0.1f, 0.22f, D.Half - 0.1f), p.transform.rotation, ~((1 << LayerID.Player) | (1 << LayerID.Trigger)), QueryTriggerInteraction.Ignore))
            {
                var built = c != null ? c.GetComponentInParent<Constructable>() : null;
                if (built == null || built.gameObject == p.gameObject || built.GetComponent<PlatformController>() != null || built.GetComponent<FittingController>() != null
                    || built.GetComponent<ModuleController>() != null || built.GetComponent<DockBayController>() != null || built.GetComponent<PanelController>() != null)
                    continue;
                return $"'{built.name.Replace("(Clone)", "")}' stands on this platform: take it away first";
            }
            // the rest of the group must still stand: each piece on the ground, or beside one that is. Not judged while
            // the ground of a piece is not known yet (the world under it not loaded): refused until it is
            if (p.Group != null && p.Group.Pieces.Any(q => q != null && q != p && q.GroundUnknown))
                return "Part of this platform stands where the sea floor has not loaded yet: come closer to it and try again";
            if (p.Group != null)
                foreach (var q in p.Group.Pieces)
                {
                    if (q == null || q == p || q.Stands)
                        continue;
                    if (!q.Neighbour.Any(n => n != null && n != p && n.Stands))
                        return "Removing it would leave the piece beside it hanging (no leg of its own on the ground or a roof, and no other piece beside it that stands): remove that piece first";
                }
            return null;
        }

        // ---------------------------------------------------------------- railings on decks

        // Is this railing's segment one of piece p's? Its origin FloorTop under p's deck top, at p's centre or the middle
        // of one of p's sides; from the centre to a side's middle (a half line), or from a side's middle along that side
        // to a corner (an edge, shared with the piece beside when there is one).
        public static bool SegmentOn(PlatformController p, FittingController f)
        {
            if (p == null || f == null)
                return false;
            var local = p.transform.InverseTransformPoint(f.transform.position);
            if (Mathf.Abs(local.y + D.FloorTop) > 0.1f)
                return false;
            float gx = Mathf.Round(local.x / D.Half), gz = Mathf.Round(local.z / D.Half);
            if (Mathf.Abs(local.x - gx * D.Half) > 0.1f || Mathf.Abs(local.z - gz * D.Half) > 0.1f || Mathf.Abs(gx) > 1f || Mathf.Abs(gz) > 1f)
                return false;
            if (gx != 0f && gz != 0f)
                return false;
            var axis = p.transform.InverseTransformDirection(f.transform.rotation * D.SegmentDir);
            int dir = -1;
            for (int s = 0; s < 4; s++)
                if (Vector3.Dot(axis, D.SideDir[s]) > 0.99f)
                    dir = s;
            if (dir < 0)
                return false;
            if (gx == 0f && gz == 0f)
                return true;
            int face = D.SideOf(new Vector3(gx, 0f, gz));
            return dir != face && dir != D.Opposite(face);
        }

        // FittingController.Resolve for a railing on no module: the piece whose segment it is (a finished one before an
        // unfinished one, then the smaller identifier); it stands on its own, outdoors. False when it is on no deck.
        public static bool TakeRailing(FittingController f, string when)
        {
            PlatformController best = null;
            foreach (var p in PlatformController.All)
            {
                if (p == null || !p.PoseIsReal || !SegmentOn(p, f))
                    continue;
                if (best == null || (p.IsFinished && !best.IsFinished) || (p.IsFinished == best.IsFinished && string.CompareOrdinal(p.FullId, best.FullId) < 0))
                    best = p;
            }
            if (best == null)
            {
                if (f.Platform != null)
                {
                    ModularBaseSystem.Warn($"Railing {f.Id} ({when}): its Base Platform is gone");
                    f.Platform = null;
                    KeepRailColliders(f);
                    MarkDirty();
                }
                return false;
            }
            if (f.Platform != best)
            {
                f.Platform = best;
                ModularBaseSystem.Log($"Railing {f.Id} ({when}): on Base Platform {best.Id} (outdoors)");
                MarkDirty();
            }
            var parent = f.transform.parent;
            if (parent != null && parent.GetComponentInParent<SubRoot>() != null)
            {
                f.transform.SetParent(null, true);
                LargeWorldEntity.Register(f.gameObject);
                ModularBaseSystem.Log($"Railing {f.Id} ({when}): was placed under '{parent.name}' (a sub): moved to the global root, it stands on Base Platform {best.Id}");
            }
            if (f.Constructable != null && f.Constructable.IsInside())
                f.Constructable.SetIsInside(false);
            KeepRailColliders(f);
            return true;
        }

        // a railing on a deck was finished or taken down
        public static void RailingChanged(FittingController f)
        {
            KeepRailColliders(f);
            MarkDirty();
        }

        // The posts of the railings on decks (HabitatSystem.DeriveDividers clears them with the others first): a post at
        // each end, one per node, the railing with the smaller identifier showing it
        // Each railing is drawn where DeckRailPose puts it (its saved segment is on the cell line), and the posts are
        // shared by the points as drawn: rails that meet there agree on the point by that rule.
        public static void DeriveRailings()
        {
            var claimed = new HashSet<Vector3Int>();
            Vector3Int Key(Vector3 w) => new Vector3Int(Mathf.RoundToInt(w.x * 10f), Mathf.RoundToInt(w.y * 10f), Mathf.RoundToInt(w.z * 10f));
            foreach (var f in FittingController.All.Where(f => f != null && f.Kind == FittingKind.Railing && f.Module == null && f.Platform != null)
                .OrderBy(f => f.FullId, StringComparer.Ordinal).ToList())
            {
                f.ShowTail = f.ShowNearPost = f.ShowFarPost = false;
                DeckRailPose(f.Platform, f.NodeWorld, f.transform.rotation * D.SegmentDir, out var shift, out float length);
                f.SetDeckPose(Quaternion.Inverse(f.transform.rotation) * shift, length);
                if (!f.IsFinished)
                    continue;
                f.ShowNearPost = claimed.Add(Key(f.DrawnNodeWorld));
                f.ShowFarPost = claimed.Add(Key(f.DrawnFarWorld));
            }
        }

        // Where a railing on piece p's segment (from nodeWorld along dirWorld, on the cell lines) is drawn: on an outer
        // side, DeckRailInset in from the cell line (shift, world), so its posts stand on the rim's flat top; and its
        // length to the far end:
        //   a half line (the centre to a side's middle): 2.38 when that side is outer, else 2.50;
        //   an edge on an outer side, to the corner: 2.38 at an outer corner (the next side outer), 2.50 where the
        //   outline runs straight on along the next piece's rim, 2.62 at an inner corner (the next piece has a piece
        //   beside it across this side: the rail goes on 0.12 into its deck to meet the rail coming the other way on
        //   that piece's side, unless a module stands on it);
        //   an edge on a shared side (on the joint): 2.38 where the joint meets a straight outer edge (the next side of
        //   both pieces outer), else to the grid point.
        // The drawn far point is the same for every rail that meets there by this rule, so the posts are shared by it.
        public static void DeckRailPose(PlatformController p, Vector3 nodeWorld, Vector3 dirWorld, out Vector3 shift, out float length)
        {
            shift = Vector3.zero;
            length = D.Half;
            if (p == null)
                return;
            var local = p.transform.InverseTransformPoint(nodeWorld);
            float gx = Mathf.Round(local.x / D.Half), gz = Mathf.Round(local.z / D.Half);
            var u = p.transform.InverseTransformDirection(dirWorld);
            int dir = -1;
            for (int s = 0; s < 4; s++)
                if (Vector3.Dot(u, D.SideDir[s]) > 0.99f)
                    dir = s;
            if (dir < 0)
                return;
            float inset = D.DeckRailInset;
            if (gx == 0f && gz == 0f)
            {
                if (p.Neighbour[dir] == null)
                    length = D.Half - inset;
                return;
            }
            int face = D.SideOf(new Vector3(gx, 0f, gz));
            var across = p.Neighbour[face];
            var next = p.Neighbour[dir];
            var faceWorld = p.transform.TransformDirection(D.SideDir[face]);
            if (across == null)
            {
                shift = -faceWorld * inset;
                if (next == null)
                    length = D.Half - inset;
                else if (SideNeighbour(next, faceWorld) != null && !ModuleOnDeck(next))
                    length = D.Half + inset;
            }
            else if (next == null && SideNeighbour(across, p.transform.TransformDirection(D.SideDir[dir])) == null)
                length = D.Half - inset;
        }

        // the piece beside p in that world direction (its derived neighbour)
        private static PlatformController SideNeighbour(PlatformController p, Vector3 worldDir) =>
            p == null ? null : p.Neighbour[p.SideToward(p.transform.position + worldDir * D.Half)];

        public static bool ModuleOnDeck(PlatformController p) =>
            p != null && ModuleController.All.Any(m => m != null && ModuleOn(p, m.transform.position));

        // A finished railing on a deck carries its own colliders (on a module they are in the owner's HabitatShell): as
        // HabitatShell.Guard, the part up to the art's height on Default and the part above it, to 1.5 m, on the guard
        // layer; a child of the railing, so the builder aims at it to take it down
        public static void KeepRailColliders(FittingController f)
        {
            if (f == null)
                return;
            var holder = f.transform.Find(RailCollidersName);
            // off a deck (into a module, or on no deck): drawn as saved again (a module's railing is never posed)
            if (f.Platform == null && f.DeckPosed)
                f.SetDeckPose(Vector3.zero, D.Half);
            bool want = f.IsFinished && f.Module == null && f.Platform != null;
            if (!want)
            {
                if (holder != null)
                    UnityEngine.Object.Destroy(holder.gameObject);
                return;
            }
            // with the rail as drawn (DeckShift across, DeckLength long): kept while that is unchanged
            if (holder != null)
            {
                var first = holder.childCount > 0 ? holder.GetChild(0).GetComponent<BoxCollider>() : null;
                if ((holder.localPosition - f.DeckShift).sqrMagnitude < 1e-6f && first != null && Mathf.Abs(first.size.z - f.DeckLength) < 1e-3f)
                    return;
                holder.name = RailCollidersName + " (old)";
                UnityEngine.Object.Destroy(holder.gameObject);
            }
            holder = new GameObject(RailCollidersName).transform;
            holder.SetParent(f.transform, false);
            holder.localPosition = f.DeckShift;
            holder.localRotation = Quaternion.LookRotation(D.SegmentDir);
            int top = HabitatShell.GuardTopLayer;
            float low = top >= 0 ? D.RailingHeight : D.RailingFallbackHeight;
            float run = f.DeckLength;
            RailBox(holder, "Railing", new Vector3(0f, D.FloorTop + low / 2f, run / 2f), new Vector3(2f * D.RailingHalfThick, low, run), LayerID.Default);
            if (top >= 0)
            {
                float high = D.RailingColliderHeight - D.RailingHeight;
                RailBox(holder, "RailingTop", new Vector3(0f, D.FloorTop + D.RailingHeight + high / 2f, run / 2f), new Vector3(2f * D.RailingHalfThick, high, run), top);
            }
        }

        private static void RailBox(Transform holder, string name, Vector3 centre, Vector3 size, int layer)
        {
            var go = new GameObject(name);
            go.transform.SetParent(holder, false);
            go.transform.localPosition = centre;
            go.layer = layer;
            go.AddComponent<BoxCollider>().size = size;
        }

        // ---------------------------------------------------------------- the report

        private static string GroupLine(PlatformGroup g)
        {
            var first = g.Pieces[0];
            int drawn = 0, onGround = 0, inDeck = 0, none = 0, unmeasured = 0, kept = 0;
            // a piece on a room's roof has no legs: its corners are not counted (the 20:10 log counted its four as "over
            // nothing")
            foreach (var p in g.Pieces.Where(q => !q.Capped))
                for (int k = 0; k < 4; k++)
                {
                    float l = p.LegLength[k];
                    if (p.LegKept[k])
                        kept++;
                    if (l == PlatformController.LegUnmeasured)
                        unmeasured++;
                    else if (l < 0f)
                        none++;
                    else if (l == 0f)
                        inDeck++;
                    if (!p.OwnsLeg[k])
                        continue;
                    if (l > 0.005f)
                    {
                        drawn++;
                        onGround++;
                    }
                }
            var modules = ModuleController.All.Where(m => m != null && g.Pieces.Any(p => ModuleOn(p, m.transform.position))).Select(m => m.Id).ToList();
            var bays = DockBayController.All.Where(b => b != null && b.PoseIsReal && g.Pieces.Any(p => Enumerable.Range(0, 2).Any(j =>
                OnDeck(p, DockBayController.CellCentre(b.transform.position, b.transform.rotation, j) - Vector3.up * D.GroundLift)))).Select(b => b.Id).ToList();
            int railings = FittingController.All.Count(f => f != null && f.Kind == FittingKind.Railing && f.Module == null && f.Platform != null && g.Pieces.Contains(f.Platform));
            bool supported = g.Pieces.All(p => p.Stands || p.Neighbour.Any(n => n != null && n.Stands));
            int capped = g.Pieces.Count(p => p.Capped);
            return $"{g.Name}: {g.Pieces.Count} piece(s) ({string.Join(", ", g.Pieces.Select(p => p.Id))}), deck top y {first.DeckTop:0.00}, yaw {first.transform.eulerAngles.y:0}, " +
                $"{(first.Upper ? $"upper storey ({capped} on a room's roof)" : "ground")}; " +
                $"{drawn} leg(s) drawn (one per grid point on the ground; corner rays: {inDeck} with the ground up in the deck, {none} over nothing within {D.LegReach:0} m" +
                (unmeasured > 0 ? $", {unmeasured} not measured yet" : "") + (kept > 0 ? $", {kept} kept from the last measure (the world under them is not loaded)" : "") +
                // a corner not measured yet (at the load) is not known either (his 11:33 log said NOT before the measure)
                $"); {(supported ? "every piece stands" : g.Pieces.Any(p => p.GroundUnknown) || unmeasured > 0 ? "not known yet whether every piece stands " + (unmeasured > 0 ? "(some corners are not measured yet)" : "(the world under some is not loaded)") :"NOT every piece has ground under it or beside it")}; " +
                $"modules on it: {(modules.Count > 0 ? string.Join(", ", modules) : "none")}; Dock Bays on it: {(bays.Count > 0 ? string.Join(", ", bays) : "none")}; railings: {railings}";
        }

        // the REPORT lines (also in HabitatDiagnostics' report): a line per group, then each piece
        public static List<string> ReportLines()
        {
            var lines = new List<string>();
            foreach (var g in Groups)
            {
                if (g.Pieces.Count == 0 || g.Pieces.Any(p => p == null))
                    continue;
                lines.Add(GroupLine(g));
                foreach (var p in g.Pieces)
                    lines.Add("  " + p.Describe());
            }
            foreach (var p in PlatformController.All)
                if (p != null && p.Group == null)
                    lines.Add(p.Describe() + (p.PoseIsReal ? "" : " (its saved pose has not arrived)"));
            foreach (var f in FittingController.All)
                if (f != null && f.Kind == FittingKind.Railing && f.Module == null)
                    lines.Add($"Railing {f.Id} at {f.transform.position}: {(f.Platform != null ? $"on Base Platform {f.Platform.Id}" : "on no deck and in no module")}, {(f.IsFinished ? "finished" : "UNFINISHED")}, " +
                        $"posts near {f.ShowNearPost} far {f.ShowFarPost}, colliders {(f.transform.Find(RailCollidersName) != null ? "yes" : "no")}");
            return lines;
        }

        private static void Report(string reason)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"REPORT platforms ({reason}) at {DateTime.Now:HH:mm:ss}, game time {Time.time:0.0}: {Groups.Count} group(s), {PlatformController.All.Count} piece(s); last snap: {BuilderSnap.LastResult}");
            try
            {
                foreach (var line in ReportLines())
                    sb.AppendLine("  " + line);
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  (the report stopped: {ex})");
            }
            ModularBaseSystem.Log(sb.ToString().TrimEnd());
        }
    }
}
#endif
