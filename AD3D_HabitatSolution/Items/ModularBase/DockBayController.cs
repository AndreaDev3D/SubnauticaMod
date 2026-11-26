#if SN
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // The Dock Bay (stage 5): a roofed berth for two vehicles against the ground-floor outer walls of a habitat, in the
    // bay frame of Dims ("the Dock Bay": origin in the middle of the footprint at the back modules' origin height, +Z the
    // open front, the back face at z -2.5, slot i centred at x SlotX[i]). No Harmony patch: everything rests on public
    // game members (Vehicle.docked, GetPilotingMode, GetRecentlyUndocked, OnHandClick, upgradesInput, SeaMoth.storageInputs,
    // Player.ToNormalMode / SetCurrentSub / SetPosition, CellManager.UnregisterEntity) and on what the game does with a
    // vehicle whose parents hold a SubRoot and a PowerRelay (the Dock child, see DockBayPrefab).
    //
    // A slot goes Free -> Arriving (a piloted vehicle slow enough in the slot: moved to its parking pose over about 2 s,
    // still undocked, because a piloted vehicle is made non-kinematic every FixedUpdate) -> Docked (in one frame:
    // unregistered from the streamer, parented under the slot, docked = true, the console and storage made reachable,
    // the player seated out behind the nearest Dock Membrane, as the Moonpool does) -> Leaving (boarded from the
    // membrane or the clamp, or boarded by a click on the vehicle itself: docked = false, pushed out of the front) -> Free.
    public class DockBayController : MonoBehaviour, IConstructable
    {
        public static readonly List<DockBayController> All = new List<DockBayController>();

        // set by DockBayPrefab
        public Constructable Constructable;
        public Transform Model;
        public SubRoot Sub;
        public PowerRelay Relay;
        public LiveMixin Live;
        public DockPowerSource Power;
        public Transform[] Slots, Arms, Clamps;
        public Collider[] ClampColliders;
        // dock fix pass (prepared): the shoulder holders (empty without MB_DockShoulder), where the arm hangs from, the
        // clamp's retracted height, and the claw's drop under the clamp's pivot (0: a clamp without jaws)
        public Transform[] Shoulders;
        public float ArmTop = D.BayCarriageBottom, ClampUp = D.ClampRetracted, ClampMax = D.BayCarriageBottom - 0.05f, ClawDrop;

        [NonSerialized] public Habitat Habitat;
        [NonSerialized] public readonly ModuleController[] Back = new ModuleController[2];

        public const float CaptureSpeed = 3.0f;     // m/s: faster and the clamp does not take the vehicle
        public const float CaptureAlign = 45f;      // degrees: the most a vehicle may be turned from the slot's line (nose or tail first)
        public const float PushSpeed = 3.0f, PushMin = 2.0f, PushTime = 4.0f;   // pushed out until clear of the front, at most PushTime s
        public const float VolumeBottom = -0.5f, VolumeTop = 10.5f;   // nothing else in it: the bay, its roof and a storey over it

        public enum SlotState { Free, Arriving, Docked, Leaving }

        private sealed class Slot
        {
            public SlotState State;
            public Vehicle Vehicle;
            public Bounds Size;              // the vehicle's colliders in its own frame
            public Bounds Box;               // what is fitted: x the seen hull's when narrower than Size, y and z Size's
            public bool Measured;            // Size and Box are this vehicle's
            public Vector3 ParkLocal;        // the vehicle's origin in the slot frame when parked
            public Quaternion ParkTurn = Quaternion.identity;   // its turn in the slot frame: facing out, or nose in (180)
            public Vector3 FromPosition;
            public Quaternion FromRotation;
            public float Started, Duration;
            public Vector3 Exit;             // where the player is let off (found at the capture)
            public PanelController ExitMembrane;
            public float LeaveUntil;
            // review D1: while Leaving, the vehicle's depenetration speed is held low (its colliders come back on where
            // they may touch a corner post); the body and its own value, given back when the slot is free
            public Rigidbody HeldBody;
            public float HeldDepenetration;
            public float ClampY = D.ClampRetracted;   // set to the bay's ClampUp in Awake
            public Vector2 ClampXZ;
            // art review (b): the claw's parked height (slot frame), found on the hull at the capture and again at a
            // re-dock (ClawPark); NaN: not found, the vehicle's top + ClampHeadThick as without jaws
            public float ClawY = float.NaN;
        }

        private readonly Slot[] _slots = { new Slot(), new Slot() };
        private readonly Dictionary<string, float> _said = new Dictionary<string, float>();
        private bool _destroyed;
        private bool _stateSeen;
        private float _nextSecond;
        private string _lastRefusal;
        private float _nextRefusalLog;
        private float _nextFitLog;

        public bool IsFinished => !_destroyed && Constructable != null && Constructable.constructed;

        // as a module's (review fix F1): a bay read back from a save starts at the origin before its saved pose arrives
        public bool PoseIsReal => ModularBaseSystem.PoseIsReal(this, _stateSeen, false);

        public string Id
        {
            get
            {
                var identifier = GetComponent<PrefabIdentifier>();
                return identifier != null && !string.IsNullOrEmpty(identifier.Id) ? identifier.Id.Substring(0, Math.Min(8, identifier.Id.Length)) : "(no id)";
            }
        }

        // The number painted on slot i's pad, read from the open front: "1" on the left, which is +X (slot 1), "2" on
        // the right (slot 0). Log lines name a slot by it, with its object (Slot0 / Slot1, the saved hierarchy).
        public static int PadNumber(int i) => i == 0 ? 2 : 1;

        private static string SlotName(int i) => $"pad {PadNumber(i)} (Slot{i})";

        public SlotState StateOf(int i) => i >= 0 && i < 2 ? _slots[i].State : SlotState.Free;
        public Vehicle VehicleIn(int i) => i >= 0 && i < 2 ? _slots[i].Vehicle : null;
        public bool Holds(Vehicle v) => v != null && (_slots[0].Vehicle == v || _slots[1].Vehicle == v);

        // ---------------------------------------------------------------- the bay's place (also for BuilderSnap)

        public static Vector3 CellCentre(Vector3 origin, Quaternion rotation, int j) => origin + rotation * new Vector3(D.SlotX[j], 0f, 0f);
        public static Vector3 BackOrigin(Vector3 origin, Quaternion rotation, int j) => origin + rotation * new Vector3(D.SlotX[j], 0f, -D.Cell);

        // the volume nothing else may take (centre, half extents; turned as the bay)
        public static void Volume(Vector3 origin, Quaternion rotation, out Vector3 centre, out Vector3 half)
        {
            centre = origin + rotation * new Vector3(0f, (VolumeBottom + VolumeTop) / 2f, 0f);
            half = new Vector3(D.BayHalfLength - 0.02f, (VolumeTop - VolumeBottom) / 2f, D.BayHalfDepth - 0.02f);
        }

        // a bay (any state, in place) whose volume a box meets
        public static DockBayController BayOverlapping(Vector3 centre, Vector3 half, Quaternion rotation, DockBayController except = null)
        {
            foreach (var bay in All)
            {
                if (bay == null || bay == except || !bay.PoseIsReal)
                    continue;
                Volume(bay.transform.position, bay.transform.rotation, out var c, out var h);
                if (BuilderSnap.UprightBoxesOverlap(centre, half, rotation, c, h, bay.transform.rotation))
                    return bay;
            }
            return null;
        }

        // a bay whose volume holds this point (the back 0.2 m left out: what is built on the habitat's outer wall)
        public static DockBayController BayAtPoint(Vector3 world)
        {
            foreach (var bay in All)
            {
                if (bay == null || !bay.PoseIsReal)
                    continue;
                var local = bay.transform.InverseTransformPoint(world);
                if (Mathf.Abs(local.x) < D.BayHalfLength && local.z > -D.BayHalfDepth + 0.2f && local.z < D.BayHalfDepth && local.y > VolumeBottom && local.y < VolumeTop)
                    return bay;
            }
            return null;
        }

        private static ModuleController ModuleAt(Vector3 world) =>
            ModuleController.All.FirstOrDefault(m => m != null && (m.transform.position - world).sqrMagnitude < 0.25f);

        private static float Sq(float a, float b) => a * a + b * b;

        // side "side" of module m faces cell "slot" of a bay: m stands right behind that cell
        public static bool FacingBay(ModuleController m, int side, out DockBayController bay, out int slot)
        {
            bay = null;
            slot = -1;
            if (m == null || side < 0 || side > 3)
                return false;
            var cell = m.CellOrigin(side);
            foreach (var b in All)
            {
                if (b == null || !b.PoseIsReal)
                    continue;
                var lc = b.transform.InverseTransformPoint(cell);
                var lm = b.transform.InverseTransformPoint(m.transform.position);
                if (Mathf.Abs(lc.y) > 0.2f || Mathf.Abs(lm.y) > 0.2f)
                    continue;
                for (int j = 0; j < 2; j++)
                    if (Sq(lc.x - D.SlotX[j], lc.z) < 0.04f && Sq(lm.x - D.SlotX[j], lm.z + D.Cell) < 0.04f)
                    {
                        bay = b;
                        slot = j;
                        return true;
                    }
            }
            return false;
        }

        // a bay that has m as its only back module (any state)
        public static DockBayController LeaningOn(ModuleController m)
        {
            foreach (var b in All)
            {
                if (b == null || !b.PoseIsReal)
                    continue;
                bool mine = false, other = false;
                for (int j = 0; j < 2; j++)
                {
                    var o = ModuleAt(BackOrigin(b.transform.position, b.transform.rotation, j));
                    if (o == m)
                        mine = true;
                    else if (o != null)
                        other = true;
                }
                if (mine && !other)
                    return b;
            }
            return null;
        }

        public struct Place
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public int Side, Cell;   // the side of the aimed module, and the bay cell it stands behind
        }

        // The places for a bay against module m: its aimed side (else the next free side clockwise), with m behind the
        // bay's -X cell or its +X cell; the one nearer the aim first. The rotate keys pick among them.
        public static List<Place> Candidates(ModuleController m, Vector3 aim)
        {
            var list = new List<Place>();
            int first = m.SideToward(aim);
            for (int k = 0; k < 4 && list.Count == 0; k++)
            {
                int s = (first + k) % 4;
                if (m.Neighbour[s] != null || ModuleAt(m.CellOrigin(s)) != null)
                    continue;
                var r = m.transform.rotation * D.SideRotation(s);
                for (int j = 0; j < 2; j++)
                    list.Add(new Place { Position = m.transform.position - r * new Vector3(D.SlotX[j], 0f, -D.Cell), Rotation = r, Side = s, Cell = j });
            }
            list.Sort((a, b) => Sq(a.Position.x - aim.x, a.Position.z - aim.z).CompareTo(Sq(b.Position.x - aim.x, b.Position.z - aim.z)));
            return list;
        }

        // the ground points: under both pads and the four corner posts' feet (bay frame)
        private static readonly Vector3[] PadPoints = { new Vector3(-D.Half, 0f, 0f), new Vector3(D.Half, 0f, 0f) };
        private static readonly Vector3[] FootPoints =
        {
            new Vector3(-4.65f, 0f, -2.15f), new Vector3(-4.65f, 0f, 2.15f), new Vector3(4.65f, 0f, -2.15f), new Vector3(4.65f, 0f, 2.15f),
        };

        private static bool GroundBelow(Vector3 point)
        {
            var start = point + Vector3.up * 0.3f;
            foreach (var hit in Physics.RaycastAll(start, Vector3.down, 1.5f, ~((1 << LayerID.Player) | (1 << LayerID.Trigger)), QueryTriggerInteraction.Ignore))
            {
                var c = hit.collider;
                if (c == null || c.GetComponentInParent<ShellPiece>() != null || c.GetComponentInParent<DockBayController>() != null || c.GetComponentInParent<Vehicle>() != null
                    || c.GetComponentInParent<Player>() != null || c.GetComponent<MembraneBlockerTag>() != null)
                    continue;
                return true;
            }
            return false;
        }

        // Why a bay cannot stand at (origin, rotation), or null. BuilderSnap adds the game's space check.
        public static string WhyNotHere(Vector3 origin, Quaternion rotation, DockBayController except, out List<ModuleController> backs)
        {
            backs = new List<ModuleController>();
            for (int j = 0; j < 2; j++)
            {
                var b = ModuleAt(BackOrigin(origin, rotation, j));
                if (b == null)
                    continue;
                backs.Add(b);
                if (!b.IsFinished)
                    return $"Finish module {b.Id} first: the Dock Bay stands against it";
                if (b.Below != null || b.FlatOnDeck)
                    return "The Dock Bay goes against the ground floor: this module stands on another, or on an upper-storey Base Platform";
                int t = b.SideToward(CellCentre(origin, rotation, j));
                var p = b.Panels[t];
                if (p != null && p.Kind == PanelKind.Door)
                    return $"Bubble Door {p.Id} is on the wall behind the bay: remove it first (the bay's way in is a Dock Membrane)";
            }
            if (backs.Count == 0)
                return "The Dock Bay goes against the outer wall of a ground-floor Habitat Module";
            Volume(origin, rotation, out var c, out var h);
            var cellHalf = new Vector3(D.Half - 0.01f, D.Storey / 2f - 0.01f, D.Half - 0.01f);
            foreach (var o in ModuleController.All)
            {
                if (o == null)
                    continue;
                if (BuilderSnap.UprightBoxesOverlap(c, h, rotation, o.transform.TransformPoint(new Vector3(0f, D.Storey / 2f, 0f)), cellHalf, o.transform.rotation))
                    return o.IsFinished ? $"Module {o.Id} stands where the bay goes" : $"Module {o.Id} is being built where the bay goes";
            }
            PanelPrefab.StepsVolume(out var sc, out var sh);
            foreach (var p in PanelController.All)
            {
                if (p == null || p.Kind != PanelKind.Door || p.Module == null || !p.Module.StepsDownOn(p.Side))
                    continue;
                var pr = p.Module.transform.rotation * D.SideRotation(p.Side);
                if (BuilderSnap.UprightBoxesOverlap(c, h, rotation, p.Module.transform.position + pr * sc, sh, pr))
                    return $"The steps of Bubble Door {p.Id} come down where the bay goes: remove that door first";
            }
            var other = BayOverlapping(c, h, rotation, except);
            if (other != null)
                return $"Dock Bay {other.Id} stands there";
            int pads = PadPoints.Count(p => GroundBelow(origin + rotation * p));
            int feet = FootPoints.Count(p => GroundBelow(origin + rotation * p));
            // nothing found where the world is not loaded yet: not judged on "nothing under it"
            if ((pads < 2 || feet < 2) && PadPoints.Concat(FootPoints).Any(p => !PlatformSystem.TerrainBuilt(origin + rotation * p, 0.3f, 1.2f)))
                return "The sea floor here has not loaded yet: wait a moment, or come closer";
            if (pads < 2 || feet < 2)
                return $"The Dock Bay stands on the sea floor: nothing within 1.2 m under {(pads < 2 ? $"{2 - pads} of its pads" : $"{4 - feet} of its corner posts")}";
            return null;
        }

        // ---------------------------------------------------------------- life cycle

        private static readonly HarmonyLib.AccessTools.FieldRef<SubRoot, LiveMixin> SubLive = HarmonyLib.AccessTools.FieldRefAccess<SubRoot, LiveMixin>("live");

        private void Awake()
        {
            All.Add(this);
            try
            {
                if (Sub != null && Live != null && SubLive(Sub) == null)
                    SubLive(Sub) = Live;
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"Dock Bay: setting SubRoot.live failed: {ex.Message}");
            }
            if (Power != null)
                Power.Bay = this;
            foreach (var s in _slots)
                s.ClampY = ClampUp;
        }

        private void Start()
        {
            if (!PoseIsReal)
            {
                ModularBaseSystem.Log($"Dock Bay {Id} started before its saved pose arrived (at {transform.position}): resolved when it is in place");
                return;
            }
            try
            {
                FixParent("start");
                Resolve("start");
                ModularBaseSystem.Log($"Dock Bay {Id} started at {transform.position} yaw {transform.eulerAngles.y:0}: finished {IsFinished}, back modules {BackLine()}, {(Habitat != null ? Habitat.Name : "no habitat")}");
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"dockbay.Start.{GetInstanceID()}", $"Dock Bay {Id} Start failed: {ex}");
            }
        }

        private void OnDestroy()
        {
            _destroyed = true;
            All.Remove(this);
            if (ModularBaseSystem.TearingDown)
                return;   // the vehicles go with the scene: nothing to let go of
            try
            {
                foreach (var s in _slots)
                {
                    if (s.State == SlotState.Arriving && s.Vehicle != null)
                        Grab(s.Vehicle, false);   // never leave a vehicle held
                    GiveBackDepenetration(s);
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"Dock Bay {Id} OnDestroy: {ex}");
            }
            HabitatSystem.MarkDirty();
        }

        // Builder.TryPlace from inside a module parents a piece to it; the bay must stand on its own (its save would nest)
        private void FixParent(string when)
        {
            var parent = transform.parent;
            if (parent == null || parent.GetComponentInParent<SubRoot>() == null)
                return;
            transform.SetParent(null, true);
            LargeWorldEntity.Register(gameObject);
            ModularBaseSystem.Log($"Dock Bay {Id} ({when}) was placed under '{parent.name}' (a sub): moved to the global root");
        }

        private void Resolve(string when)
        {
            if (!PoseIsReal)
                return;
            Habitat habitat = null;
            for (int j = 0; j < 2; j++)
            {
                Back[j] = ModuleAt(BackOrigin(transform.position, transform.rotation, j));
                if (habitat == null && Back[j] != null && Back[j].IsFinished)
                    habitat = Back[j].Habitat;
            }
            Habitat = habitat;
            // logged when it says something new: HabitatSystem makes new Habitat objects at each recompute, so comparing
            // them logged the same line every few seconds (340 lines in his 11:33 log)
            string line = $"{(habitat != null ? $"part of {habitat.Name}" : "in no habitat")} (back modules {BackLine()}); " +
                $"its slots are charged from {(habitat != null ? "that habitat's generators" : "nothing")}";
            if (line != _habitatLine)
            {
                ModularBaseSystem.Log($"Dock Bay {Id} ({when}): {line}");
                _habitatLine = line;
            }
        }

        private string _habitatLine;

        private string BackLine() => $"{(Back[0] != null ? Back[0].Id : "none")} / {(Back[1] != null ? Back[1].Id : "none")}";

        // ---------------------------------------------------------------- IConstructable

        public void OnConstructedChanged(bool constructed)
        {
            _stateSeen = true;
            // review of 40a95b7: never let a throw out (Constructable.NotifyConstructedChanged has no catch: it would reach
            // SetState and OnProtoDeserialize, the save loader). Two parts, so a failed Resolve (made again every second
            // by Update) never costs the slots their power link (made here only)
            try
            {
                ModularBaseSystem.Log($"Dock Bay {Id}: {(constructed ? "FINISHED" : "unfinished (being built or taken down)")} at {transform.position}, loading {WaitScreen.IsWaiting}");
                FixParent(constructed ? "finished" : "placed");
                Resolve(constructed ? "finished" : "placed");
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"dockbay.OnConstructedChanged.{GetInstanceID()}", $"Dock Bay {Id} OnConstructedChanged({constructed}) failed: {ex}");
            }
            try
            {
                if (constructed && Relay != null && Power != null)
                    Relay.AddInboundPower(Power);
                // Constructable.SetupRenderers puts every renderer of the hierarchy on one layer (Default: no SubRoot above
                // the bay): a vehicle already under a slot would have its renderers relayered too (its colliders and
                // triggers keep theirs). Not expected (the save sets the state before the children load, and the bay is never
                // taken down while it holds one), so only said if it happens.
                for (int i = 0; i < 2; i++)
                {
                    var v = VehicleUnder(i);
                    if (v != null)
                        ModularBaseSystem.Warn($"Dock Bay {Id}: its state changed while the {v.GetName()} hung in {SlotName(i)}: the game put the vehicle's renderers on the Default layer");
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"dockbay.OnConstructedChanged.power.{GetInstanceID()}", $"Dock Bay {Id} OnConstructedChanged({constructed}): the power link or the slot check failed: {ex}");
            }
            HabitatSystem.MarkDirty();
        }

        public bool IsDeconstructionObstacle() => true;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            try
            {
                for (int i = 0; i < 2 && reason == null; i++)
                {
                    var v = _slots[i].Vehicle != null ? _slots[i].Vehicle : VehicleUnder(i);
                    if (v != null || _slots[i].State != SlotState.Free)
                        reason = $"The {(v != null ? v.GetName() : "vehicle")} is in this Dock Bay: take it out first";
                }
            }
            catch (Exception ex)
            {
                reason = "Dock Bay: the removal check failed (see the log)";
                ModularBaseSystem.WarnLimited("dockbay.CanDeconstruct", $"Dock Bay {Id} CanDeconstruct: {ex}");
            }
            if (reason != _lastRefusal || (reason != null && Time.time >= _nextRefusalLog))
            {
                if (reason != null)
                    ModularBaseSystem.Log($"Dock Bay {Id}: removal refused: {reason}");
                _lastRefusal = reason;
                _nextRefusalLog = Time.time + 10f;
            }
            return reason == null;
        }

        // ---------------------------------------------------------------- every frame

        private void Update()
        {
            try
            {
                if (!IsFinished || !PoseIsReal)
                    return;
                if (Live != null)
                {
                    Live.invincible = true;
                    if (Live.health < Live.maxHealth)
                        Live.health = Live.maxHealth;
                }
                if (Time.time >= _nextSecond)
                {
                    _nextSecond = Time.time + 1f;
                    Resolve("check");
                    if (Relay != null && Power != null)
                        Relay.AddInboundPower(Power);   // the inbound list is not saved; a repeat is ignored
                }
                for (int i = 0; i < 2; i++)
                    TickSlot(i);
                if (!WaitScreen.IsWaiting)
                    TryCapture();
                AnimateClamps();
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("dockbay.Update", $"Dock Bay {Id} Update failed: {ex}");
            }
        }

        private void LateUpdate()
        {
            try
            {
                for (int i = 0; i < 2; i++)
                    if (_slots[i].State == SlotState.Arriving)
                        MoveArriving(i);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("dockbay.LateUpdate", $"Dock Bay {Id} LateUpdate failed: {ex}");
            }
        }

        private void FixedUpdate()
        {
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    var s = _slots[i];
                    var rb = s.Vehicle != null ? s.Vehicle.useRigidbody : null;
                    if (rb == null || rb.isKinematic)
                        continue;
                    if (s.State == SlotState.Arriving)
                    {
                        rb.velocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                    }
                    else if (s.State == SlotState.Leaving && Time.time < s.LeaveUntil && !ClearOfFront(s))
                    {
                        var forward = transform.forward;
                        float along = Vector3.Dot(rb.velocity, forward);
                        if (along < PushMin)
                            rb.velocity += forward * (PushMin - along);
                        // review D1: no sideways drift out of a post's push towards a parked neighbour (its colliders are
                        // off) until it is clear of the front
                        var right = transform.right;
                        rb.velocity -= right * Vector3.Dot(rb.velocity, right);
                    }
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("dockbay.FixedUpdate", $"Dock Bay {Id} FixedUpdate failed: {ex}");
            }
        }

        private Vehicle VehicleUnder(int i)
        {
            if (Slots == null || i >= Slots.Length || Slots[i] == null)
                return null;
            foreach (Transform child in Slots[i])
            {
                var v = child != null ? child.GetComponent<Vehicle>() : null;
                if (v != null)
                    return v;
            }
            return null;
        }

        // the leaving vehicle's box is out past the open front (it leaves straight, as it was parked)
        private bool ClearOfFront(Slot s)
        {
            if (s.Vehicle == null)
                return true;
            float z = transform.InverseTransformPoint(s.Vehicle.transform.TransformPoint(s.Size.center)).z;
            return z - s.Size.extents.z > D.BayHalfDepth + 0.3f;
        }

        // R2: the glide holds the vehicle as a creature's grab does (Vehicle.SetPhysicsGrabbed: kinematic every step,
        // collision model off); let go when it docks or the capture ends
        private static void Grab(Vehicle v, bool on)
        {
            try
            {
                if (v != null)
                    v.SetPhysicsGrabbed(on);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"Dock Bay: Vehicle.SetPhysicsGrabbed({on}) failed: {ex.Message}");
            }
        }

        private void SetFree(int i, string why)
        {
            var s = _slots[i];
            if (s.State == SlotState.Arriving)
                Grab(s.Vehicle, false);
            GiveBackDepenetration(s);
            ModularBaseSystem.Log($"Dock Bay {Id} {SlotName(i)}: free ({why})");
            s.State = SlotState.Free;
            s.Vehicle = null;
            s.Measured = false;
            s.ExitMembrane = null;
            s.ClawY = float.NaN;
            if (ClampColliders != null && i < ClampColliders.Length && ClampColliders[i] != null)
                ClampColliders[i].enabled = false;
        }

        private void TickSlot(int i)
        {
            var s = _slots[i];
            if (s.State != SlotState.Free && s.Vehicle == null)
            {
                SetFree(i, "its vehicle is gone (destroyed)");
                return;
            }
            switch (s.State)
            {
                case SlotState.Free:
                {
                    // a vehicle saved in the slot: the save brings it back under the slot, undocked (Vehicle._docked is
                    // not saved), and the game makes it non-kinematic at the next FixedUpdate; docked again at once
                    var v = VehicleUnder(i);
                    if (v != null)
                        Redock(i, v, "found under the slot (after a load)");
                    break;
                }
                case SlotState.Docked:
                {
                    var v = s.Vehicle;
                    if (v.transform.parent != Slots[i])
                    {
                        SetFree(i, $"the {v.GetName()} was taken out of the slot by something else (now under '{(v.transform.parent != null ? v.transform.parent.name : "nothing")}', docked {v.docked})");
                        break;
                    }
                    if (!v.docked)
                    {
                        Redock(i, v, "found undocked in the slot");
                        break;
                    }
                    // boarded by a click on the vehicle itself (Vehicle.OnHandClick enters a docked vehicle too)
                    if (v.GetPilotingMode())
                        Release(i, "the player got in by clicking the vehicle");
                    break;
                }
                case SlotState.Leaving:
                {
                    var v = s.Vehicle;
                    float z = transform.InverseTransformPoint(v.transform.position).z;
                    if (v.docked)
                        SetFree(i, $"the {v.GetName()} was docked somewhere else");
                    else if (Time.time >= s.LeaveUntil || ClearOfFront(s))
                        SetFree(i, $"the {v.GetName()} left ({(ClearOfFront(s) ? "clear of the front" : "push time over, NOT clear of the front")}, bay z {z:0.0} m, " +
                            $"speed {(v.useRigidbody != null ? v.useRigidbody.velocity.magnitude : 0f):0.0} m/s, piloted {v.GetPilotingMode()})");
                    break;
                }
            }
        }

        // ---------------------------------------------------------------- arriving

        private void TryCapture()
        {
            var player = Player.main;
            var v = player != null ? player.currentMountedVehicle : null;
            if (v == null || v.docked || !v.GetPilotingMode() || v.GetRecentlyUndocked())
                return;
            if (v.liveMixin != null && !v.liveMixin.IsAlive())
                return;
            foreach (var bay in All)
                if (bay != null && bay.Holds(v))
                    return;
            var rb = v.useRigidbody;
            var centre = rb != null ? rb.worldCenterOfMass : v.transform.position;
            var local = transform.InverseTransformPoint(centre);
            if (Mathf.Abs(local.x) > D.BayHalfLength + 1f || Mathf.Abs(local.z) > D.BayHalfDepth + 1f || local.y < -1f || local.y > D.BayHeight + 1f)
                return;
            for (int i = 0; i < 2; i++)
            {
                if (Mathf.Abs(local.x - D.SlotX[i]) >= 2.2f || Mathf.Abs(local.z) >= 2.3f || local.y <= 0f || local.y >= 6.4f)
                    continue;
                if (_slots[i].State != SlotState.Free || VehicleUnder(i) != null)
                    continue;
                StartCapture(i, v, rb);
                return;
            }
        }

        private void StartCapture(int i, Vehicle v, Rigidbody rb)
        {
            string name = v.GetName();
            float speed = rb != null ? rb.velocity.magnitude : 0f;
            if (speed > CaptureSpeed)
            {
                Say("slow", $"Slow down to dock the {name}: {speed:0.0} m/s, the clamp takes a vehicle at up to {CaptureSpeed:0} m/s");
                return;
            }
            if (Habitat == null)
            {
                Say("habitat", "This Dock Bay stands against no finished Habitat Module: it cannot take a vehicle");
                return;
            }
            if (!MeasureFit(v, out var size, out var box, out string measures))
            {
                Say("measure", $"The Dock Bay cannot take the {name}: it has no colliders to measure");
                return;
            }
            // R2: parked the way it came in (nose first: nose in; tail first: facing out), so it turns at most CaptureAlign
            if (!Facing(v.transform.rotation, out bool noseIn, out float off))
            {
                Say("line", $"Line up with the slot to dock the {name}: nose or tail towards the habitat (now {off:0} degrees off)");
                return;
            }
            // Dugong pass: against the bay's free span now, beside whatever the other slot holds
            string misfit = Fit(box, size, i, noseIn, BesideNow(i), BackLimit, false, out var park, out var turn);
            if (misfit != null)
            {
                Say("fit", $"The {name} does not fit this Dock Bay: {misfit}");
                if (Time.time >= _nextFitLog)
                {
                    _nextFitLog = Time.time + 10f;
                    ModularBaseSystem.Log($"Dock Bay {Id} {SlotName(i)}: the {name} refused: {measures}");
                }
                return;
            }
            if (!FindExit(i, out var membrane, out var exit, out string blocked))
            {
                Say("exit", blocked ?? "Build a Dock Membrane on the wall behind the bay: the clamp lets you into the habitat through it");
                return;
            }
            var s = _slots[i];
            s.State = SlotState.Arriving;
            s.Vehicle = v;
            s.Size = size;
            s.Box = box;
            s.Measured = true;
            s.ParkLocal = park;
            s.ParkTurn = turn;
            s.FromPosition = v.transform.position;
            s.FromRotation = v.transform.rotation;
            s.Started = Time.time;
            var target = Slots[i].TransformPoint(park);
            s.Duration = Mathf.Clamp(Vector3.Distance(target, s.FromPosition) / 2f + Quaternion.Angle(s.FromRotation, Slots[i].rotation * turn) / 60f, 1.0f, 2.5f);
            s.Exit = exit;
            s.ExitMembrane = membrane;
            if (ClampColliders[i] != null)
                ClampColliders[i].enabled = false;
            s.ClawY = ClawPark(i, v, "capture");
            // R2: held kinematic with its collision model off for the glide: no pilot forces, no knocks on the posts
            Grab(v, true);
            ModularBaseSystem.Log($"Dock Bay {Id} {SlotName(i)}: capturing the {name} ({v.GetType().Name}) at {speed:0.0} m/s from {s.FromPosition}, {off:0} degrees off the slot's line; " +
                $"{measures}; parked {(noseIn ? "nose in" : "facing out")} at slot {park} ({SpanLine(i, park, turn, box)}) over {s.Duration:0.0} s " +
                $"(held: kinematic {(rb != null && rb.isKinematic)}); the player will be let off behind Dock Membrane {membrane.Id} at {exit}");
        }

        private void MoveArriving(int i)
        {
            var s = _slots[i];
            var v = s.Vehicle;
            if (v == null)
                return;
            float t = s.Duration > 0f ? Mathf.Clamp01((Time.time - s.Started) / s.Duration) : 1f;
            float e = t * t * (3f - 2f * t);
            var targetPosition = Slots[i].TransformPoint(s.ParkLocal);
            // a straight line inside the slot, turning by the least angle to the pose it came in nearest to (at most
            // CaptureAlign of yaw, plus levelling)
            v.transform.SetPositionAndRotation(Vector3.Lerp(s.FromPosition, targetPosition, e), Quaternion.Slerp(s.FromRotation, Slots[i].rotation * s.ParkTurn, e));
            var rb = v.useRigidbody;
            if (rb != null && !rb.isKinematic)
            {
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            if (t >= 1f)
                Dock(i);
        }

        private void Dock(int i)
        {
            var s = _slots[i];
            var v = s.Vehicle;
            var rb = v.useRigidbody;
            Grab(v, false);   // before docked = true, which makes it kinematic again and turns the collision model off
            if (rb != null && !rb.isKinematic)
            {
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            Park(i, v, true);
            s.State = SlotState.Docked;
            if (ClampColliders[i] != null)
                ClampColliders[i].enabled = true;
            bool piloted = v.GetPilotingMode();
            bool seated = piloted && SeatOut(i, v);
            ModularBaseSystem.Log($"Dock Bay {Id} {SlotName(i)}: the {v.GetName()} is DOCKED at {v.transform.position} (under '{v.transform.parent.name}', docked {v.docked}, kinematic {(rb != null && rb.isKinematic)}); " +
                (piloted ? seated ? "the player was let off into the habitat" : "letting the player off FAILED: he stays in the vehicle (it will be pushed out)" : "nobody in it (the pilot left on the way in)"));
            HabitatDiagnostics.Schedule("a vehicle docked", 1f);
        }

        // unregistered from the streamer, under the slot at its parking pose, docked (kinematic, recharged, saved with
        // the bay), its upgrade console and storage made reachable
        private void Park(int i, Vehicle v, bool atPose)
        {
            var streamer = LargeWorldStreamer.main;
            if (streamer != null && streamer.cellManager != null)
                streamer.cellManager.UnregisterEntity(v.gameObject);
            if (v.transform.parent != Slots[i])
                v.transform.SetParent(Slots[i], true);
            if (atPose)
            {
                v.transform.localPosition = _slots[i].ParkLocal;
                v.transform.localRotation = _slots[i].ParkTurn;
            }
            if (!v.docked)
                v.docked = true;
            ApplyDockType(v);
        }

        // Vehicle.GetDockType finds the Dock's SubRoot (isBase false) and calls it a Cyclops dock: the upgrade console's
        // collider off and its flap closed, the Seamoth's storage colliders off. As a base dock (the Moonpool) they are
        // reachable from outside; docked = false resets both (DockType None).
        private void ApplyDockType(Vehicle v)
        {
            try
            {
                if (v.upgradesInput != null)
                    v.upgradesInput.SetDocked(Vehicle.DockType.Base);
                if (v is SeaMoth seamoth && seamoth.storageInputs != null)
                    foreach (var input in seamoth.storageInputs)
                        if (input != null)
                            input.SetDocked(Vehicle.DockType.Base);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"Dock Bay {Id}: making the {v.GetName()}'s console and storage reachable failed: {ex.Message}");
            }
        }

        // Dugong pass: a re-dock (after a load, or found undocked) places BOTH parked vehicles again in a stable order,
        // whatever order they come back in: slot 0's first (beside nothing, or a vehicle still arriving or leaving in
        // slot 1), then slot 1's beside it; when that leaves no room, slot 1's first and slot 0's beside it; when neither
        // order fits, every vehicle keeps its saved pose. A vehicle arriving or leaving in the other slot is not moved.
        private void Redock(int i, Vehicle v, string why)
        {
            var present = new Vehicle[2];
            var move = new bool[2];
            for (int k = 0; k < 2; k++)
            {
                var sk = _slots[k];
                present[k] = k == i ? v : sk.State == SlotState.Docked ? sk.Vehicle : sk.State == SlotState.Free ? VehicleUnder(k) : null;
                move[k] = present[k] != null;
            }
            var size = new Bounds[2];
            var box = new Bounds[2];
            var noseIn = new bool[2];
            var measured = new bool[2];
            var measures = new string[2];
            for (int k = 0; k < 2; k++)
            {
                if (!move[k])
                    continue;
                var sk = _slots[k];
                var vk = present[k];
                if (sk.Measured && sk.Vehicle == vk)
                {
                    size[k] = sk.Size;
                    box[k] = sk.Box;
                    measured[k] = true;
                    measures[k] = "measured at its capture";
                }
                else
                    measured[k] = MeasureFit(vk, out size[k], out box[k], out measures[k]);
                // the way it was parked: its saved turn in the slot (nose in or facing out)
                noseIn[k] = Vector3.Dot(vk.transform.localRotation * Vector3.forward, Vector3.forward) < 0f;
            }
            var park = new Vector3[2];
            var turn = new Quaternion[2];
            string misfit = null;
            bool fits = false;
            foreach (var order in new[] { new[] { 0, 1 }, new[] { 1, 0 } })
            {
                fits = true;
                var placed = new bool[2];
                foreach (int k in order)
                {
                    if (!move[k])
                        continue;
                    int other = 1 - k;
                    var beside = move[other] ? placed[other] ? BesideOf(other, park[other], turn[other], box[other], present[other]) : new Beside() : BesideNow(k);
                    string why2 = measured[k] ? Fit(box[k], size[k], k, noseIn[k], beside, RedockBack(k, present[k], box[k], noseIn[k]), true, out park[k], out turn[k]) : "not measured";
                    if (why2 != null)
                    {
                        fits = false;
                        misfit = misfit ?? $"{SlotName(k)}: {why2}";
                        break;
                    }
                    placed[k] = true;
                }
                if (fits)
                    break;
            }
            for (int k = 0; k < 2; k++)
            {
                if (!move[k])
                    continue;
                var sk = _slots[k];
                var vk = present[k];
                var rb = vk.useRigidbody;
                if (rb != null && !rb.isKinematic)
                {
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                if (measured[k])
                {
                    sk.Size = size[k];
                    sk.Box = box[k];
                    sk.Measured = true;
                }
                if (fits)
                {
                    sk.ParkLocal = park[k];
                    sk.ParkTurn = turn[k];
                }
                else
                {
                    sk.ParkLocal = vk.transform.localPosition;
                    sk.ParkTurn = vk.transform.localRotation;
                }
                sk.ClawY = ClawPark(k, vk, "re-dock");
                Park(k, vk, fits);
                sk.State = SlotState.Docked;
                sk.Vehicle = vk;
                if (ClampColliders[k] != null)
                    ClampColliders[k].enabled = true;
                ModularBaseSystem.Log($"Dock Bay {Id} {SlotName(k)}: the {vk.GetName()} re-docked ({(k == i ? why : $"placed again with {SlotName(i)}'s re-dock")}): " +
                    (fits ? $"at its parking pose {sk.ParkLocal} {(noseIn[k] ? "nose in" : "facing out")} ({SpanLine(k, sk.ParkLocal, sk.ParkTurn, sk.Box)})" : $"at its saved pose ({misfit})") +
                    $"; {measures[k]}; docked {vk.docked}, kinematic {(rb != null && rb.isKinematic)}, piloted {vk.GetPilotingMode()}");
            }
        }

        // what stands in the other slot of slot i, across the bay (bay-frame x of its near and far sides)
        private struct Beside
        {
            public bool Present;
            public float X0, X1;
            public string Name;
        }

        private Beside BesideNow(int i)
        {
            int j = 1 - i;
            var sj = _slots[j];
            if (sj.State != SlotState.Free && sj.Vehicle != null && sj.Measured)
                return BesideOf(j, sj.ParkLocal, sj.ParkTurn, sj.Box, sj.Vehicle);
            // in the slot but not taken back yet (after a load: re-docked at the next frame), or not measured: where it is
            var v = sj.Vehicle != null ? sj.Vehicle : VehicleUnder(j);
            if (v == null)
                return new Beside();
            if (!MeasureFit(v, out _, out var box, out _))
                box = new Bounds(Vector3.zero, new Vector3(2f * D.Half, 1f, 1f));   // unmeasurable: its whole half
            var local = Slots[j].InverseTransformPoint(v.transform.position);
            var turn = Quaternion.Inverse(Slots[j].rotation) * v.transform.rotation;
            return BesideOf(j, local, turn, box, v);
        }

        private static Beside BesideOf(int j, Vector3 park, Quaternion turn, Bounds box, Vehicle v)
        {
            float x0 = float.MaxValue, x1 = float.MinValue;
            for (int k = 0; k < 8; k++)
            {
                var corner = box.center + Vector3.Scale(box.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                float x = D.SlotX[j] + (park + turn * corner).x;
                x0 = Mathf.Min(x0, x);
                x1 = Mathf.Max(x1, x);
            }
            return new Beside { Present = true, X0 = x0, X1 = x1, Name = v != null ? v.GetName() : "vehicle" };
        }

        // the parked box's span across the bay, for the log
        private static string SpanLine(int i, Vector3 park, Quaternion turn, Bounds box)
        {
            var b = BesideOf(i, park, turn, box, null);
            return $"across the bay x {b.X0:0.00} .. {b.X1:0.00}, {b.X1 - b.X0:0.00} m";
        }

        // ---------------------------------------------------------------- the vehicle's size

        // the vehicle's enabled solid colliders (inactive objects too: the game turns the collision model off while
        // docked), in its own frame, the player's left out
        public static bool Measure(Vehicle v, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            var corners = new Vector3[8];
            foreach (var c in v.GetComponentsInChildren<Collider>(true))
            {
                if (c == null || !c.enabled || c.isTrigger || c.GetComponentInParent<Player>() != null)
                    continue;
                int n = Corners(c, v.transform, corners);
                for (int k = 0; k < n; k++)
                {
                    if (!any)
                    {
                        bounds = new Bounds(corners[k], Vector3.zero);
                        any = true;
                    }
                    else
                        bounds.Encapsulate(corners[k]);
                }
            }
            return any;
        }

        private static int Corners(Collider c, Transform frame, Vector3[] into)
        {
            Vector3 centre, size;
            switch (c)
            {
                case BoxCollider box:
                    centre = box.center;
                    size = box.size;
                    break;
                case SphereCollider sphere:
                    centre = sphere.center;
                    size = Vector3.one * (2f * sphere.radius);
                    break;
                case CapsuleCollider capsule:
                    centre = capsule.center;
                    size = Vector3.one * (2f * capsule.radius);
                    size[Mathf.Clamp(capsule.direction, 0, 2)] = Mathf.Max(capsule.height, 2f * capsule.radius);
                    break;
                case MeshCollider mesh when mesh.sharedMesh != null:
                    centre = mesh.sharedMesh.bounds.center;
                    size = mesh.sharedMesh.bounds.size;
                    break;
                default:
                {
                    // the world box (an enabled collider on an inactive object reports an empty one: left out)
                    var b = c.bounds;
                    if (b.size == Vector3.zero)
                        return 0;
                    int k = 0;
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sy = -1; sy <= 1; sy += 2)
                            for (int sz = -1; sz <= 1; sz += 2)
                                into[k++] = frame.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3(sx, sy, sz)));
                    return 8;
                }
            }
            int n = 0;
            var half = size / 2f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        into[n++] = frame.InverseTransformPoint(c.transform.TransformPoint(centre + Vector3.Scale(half, new Vector3(sx, sy, sz))));
            return 8;
        }

        // Is the vehicle (world turn) lined up with the slots, nose or tail towards the habitat? noseIn: it points into
        // the bay (came in nose first); off: degrees from the nearer of the two lines.
        private bool Facing(Quaternion rotation, out bool noseIn, out float off)
        {
            var f = Quaternion.Inverse(transform.rotation) * (rotation * Vector3.forward);
            f.y = 0f;
            float angle = f.sqrMagnitude > 1e-6f ? Vector3.Angle(f, Vector3.forward) : 0f;
            noseIn = angle > 90f;
            off = noseIn ? 180f - angle : angle;
            return off <= CaptureAlign;
        }

        // the vehicle's mesh renderers (the hull as seen), in its own frame: enabled MeshRenderers and SkinnedMeshRenderers
        // on active objects, from their meshes' bounds; particles, trails, lines, sprites, canvases, light cones
        // (VFXVolumetricLight, a Light, a volumetric or particle shader) and the player left out
        public static bool MeasureSeen(Vehicle v, out Bounds bounds) => MeasureSeen(v, out bounds, null);

        // the layer of the vehicles' water clip proxies (-1 when the game has none by that name)
        private static int _clipProxyLayer = -2;
        private static int ClipProxyLayer => _clipProxyLayer != -2 ? _clipProxyLayer : (_clipProxyLayer = LayerMask.NameToLayer("BaseClipProxy"));

        // parts: when given, each renderer counted and its own box (the "hull as seen" diagnostic)
        private static bool MeasureSeen(Vehicle v, out Bounds bounds, List<(Renderer renderer, Bounds box)> parts)
        {
            bounds = default;
            bool any = false;
            foreach (var r in v.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !(r is MeshRenderer || r is SkinnedMeshRenderer))
                    continue;
                if (r.GetComponentInParent<Player>() != null || r.GetComponentInParent<Canvas>() != null || r.GetComponentInParent<VFXVolumetricLight>() != null
                    || r.GetComponent<Light>() != null)
                    continue;
                var material = r.sharedMaterial;
                string shader = material != null && material.shader != null ? material.shader.name : "";
                if (shader.IndexOf("Volum", StringComparison.OrdinalIgnoreCase) >= 0 || shader.IndexOf("Particle", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                // the water clip proxy (the 20:10 log: the Dugong's 'DistanceFieldProxy', shader
                // Custom/DistanceField/ClipDistanceField, layer BaseClipProxy, about 16 m on every axis, enabled while
                // piloted): it clips the water, it is not the hull
                if (r.gameObject.layer == ClipProxyLayer || shader.IndexOf("DistanceField", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                // review D2: a skinned part by its localBounds (the posed skin, in its root bone's space, else its own),
                // never the bind-pose mesh
                Bounds mb;
                Transform space = r.transform;
                if (r is SkinnedMeshRenderer skin)
                {
                    if (skin.sharedMesh == null)
                        continue;
                    mb = skin.localBounds;
                    if (skin.rootBone != null)
                        space = skin.rootBone;
                }
                else
                {
                    var filter = r.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null)
                        continue;
                    mb = filter.sharedMesh.bounds;
                }
                var own = new Bounds();
                for (int k = 0; k < 8; k++)
                {
                    var corner = v.transform.InverseTransformPoint(space.TransformPoint(mb.center + Vector3.Scale(mb.extents,
                        new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1))));
                    if (k == 0)
                        own = new Bounds(corner, Vector3.zero);
                    else
                        own.Encapsulate(corner);
                    if (!any)
                    {
                        bounds = new Bounds(corner, Vector3.zero);
                        any = true;
                    }
                    else
                        bounds.Encapsulate(corner);
                }
                parts?.Add((r, own));
            }
            return any;
        }

        // Diagnostic (the 1051 log): the hull as seen measured about 16 m on every axis at the captures, all made while
        // piloted, and 3.87 / 2.78 / 4.07 m at the re-docks after a load (not piloted). Once per vehicle and piloting
        // state, the renderers whose own box reaches more than 1 m past the colliders' box: its path under the vehicle,
        // kind, mesh, shader, layer and box, to name what to leave out. Log only: nothing is left out on this.
        private static readonly HashSet<string> _oversizeLogged = new HashSet<string>();

        private static void LogOversizeRenderers(Vehicle v, Bounds colliders, Bounds hull)
        {
            var grow = hull.size - colliders.size;
            if (grow.x <= 2f && grow.y <= 2f && grow.z <= 2f)
                return;
            string key = $"{v.GetInstanceID()}:{v.GetPilotingMode()}";
            if (!_oversizeLogged.Add(key))
                return;
            var parts = new List<(Renderer renderer, Bounds box)>();
            MeasureSeen(v, out _, parts);
            var big = parts.Where(p => p.box.min.x < colliders.min.x - 1f || p.box.min.y < colliders.min.y - 1f || p.box.min.z < colliders.min.z - 1f
                    || p.box.max.x > colliders.max.x + 1f || p.box.max.y > colliders.max.y + 1f || p.box.max.z > colliders.max.z + 1f)
                .OrderByDescending(p => p.box.size.sqrMagnitude).ToList();
            var sb = new System.Text.StringBuilder($"hull as seen of the {v.GetName()} ({v.GetType().Name}, piloted {v.GetPilotingMode()}): {hull.size.x:0.00} x {hull.size.y:0.00} x {hull.size.z:0.00} m " +
                $"against colliders {colliders.size.x:0.00} x {colliders.size.y:0.00} x {colliders.size.z:0.00} m; {parts.Count} renderer(s) counted, {big.Count} reach over 1 m past the colliders:");
            foreach (var (r, box) in big.Take(6))
            {
                string mesh = r is SkinnedMeshRenderer skin ? (skin.sharedMesh != null ? skin.sharedMesh.name : "-") + $" (skinned, root bone '{(skin.rootBone != null ? skin.rootBone.name : "-")}')"
                    : r.GetComponent<MeshFilter>() is MeshFilter f && f.sharedMesh != null ? f.sharedMesh.name : "-";
                var material = r.sharedMaterial;
                sb.Append($" ['{PathUnder(r.transform, v.transform)}' {r.GetType().Name}, mesh {mesh}, shader '{(material != null && material.shader != null ? material.shader.name : "-")}', " +
                    $"layer {LayerMask.LayerToName(r.gameObject.layer)}, box {box.size.x:0.00} x {box.size.y:0.00} x {box.size.z:0.00} at {box.center}]");
            }
            ModularBaseSystem.Log(sb.ToString());
        }

        private static string PathUnder(Transform t, Transform root)
        {
            var names = new List<string>();
            for (var c = t; c != null && c != root; c = c.parent)
                names.Add(c.name);
            names.Reverse();
            return string.Join("/", names);
        }

        // Dugong pass: what is fitted across the bay. The colliders (size) for height and length; for the width the hull
        // as seen when it is narrower (loose collision spheres round the thruster ducts stick out, and the colliders are
        // off while docked, so only looks matter across). measures: both, for the log.
        public static bool MeasureFit(Vehicle v, out Bounds size, out Bounds box, out string measures)
        {
            box = default;
            if (!Measure(v, out size))
            {
                measures = "no colliders to measure";
                return false;
            }
            box = size;
            bool seen = MeasureSeen(v, out var hull);
            if (seen)
            {
                try
                {
                    LogOversizeRenderers(v, size, hull);
                }
                catch (Exception ex)
                {
                    ModularBaseSystem.WarnLimited("dock.oversize", $"hull as seen diagnostic failed: {ex.Message}");
                }
            }
            if (seen && hull.size.x < size.size.x)
                box.SetMinMax(new Vector3(hull.min.x, size.min.y, size.min.z), new Vector3(hull.max.x, size.max.y, size.max.z));
            measures = $"colliders {size.size.x:0.00} x {size.size.y:0.00} x {size.size.z:0.00} m (centre {size.center}), " +
                (seen ? $"hull as seen {hull.size.x:0.00} x {hull.size.y:0.00} x {hull.size.z:0.00} m (centre {hull.center})" : "no hull renderers") +
                $": fitted {box.size.x:0.00} m wide ({(box.size.x < size.size.x ? "as seen" : "colliders")})";
            return true;
        }

        // Art review (d): the furthest back a parked box's back may go (slot frame z): MembraneMargin clear of the Dock
        // Membrane's dome at the deepest of its breath (the dome's depth out of its plane, ModuleParts.DockMembraneDepth,
        // times 1 + MembranePulse, about the plane 2.40 out of the module = bay z -2.60), and never further back than
        // D.SlotBack (the collar). With the v1 membrane (0.12) and the plain dome that is D.SlotBack itself; a 0.25 dome
        // gives -2.21.
        public const float MembraneMargin = 0.05f;

        public static float BackLimit
        {
            get
            {
                float apex = D.Membrane + ModuleParts.DockMembraneDepth * (1f + PanelController.MembranePulse) - 2f * D.Half;
                return Mathf.Max(D.SlotBack, apex + MembraneMargin);
            }
        }

        // At a re-dock the back limit is never forward of where the vehicle's back already is (as loaded): a vehicle
        // parked against an older, shallower membrane stays where it is (the deeper dome then breathes into its back by
        // at most a few cm, no collider), and takes BackLimit at its next capture. Never further back than D.SlotBack.
        private float RedockBack(int k, Vehicle v, Bounds box, bool noseIn)
        {
            if (v == null || Slots == null || k >= Slots.Length || Slots[k] == null)
                return BackLimit;
            var turn = noseIn ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
            float back = Slots[k].InverseTransformPoint(v.transform.position).z + (turn * box.center).z - box.extents.z;
            return Mathf.Max(D.SlotBack, Mathf.Min(BackLimit, back));
        }

        // Does a vehicle of this box fit slot i, beside what the other slot holds? Null when it does, with its origin's
        // place and turn in the slot frame (level, facing out or nose in, its lowest point BayClearance over the pad);
        // else why not.
        //
        // Dugong pass (was R1's fixed 4.15 m per slot): across, the bay's free span. In depth the box is centred (its back
        // at "back" when longer than twice -back, 2 x 2.35 with today's membrane); where its length reaches the corner posts' |z| (BayPostZ) the span
        // ends SlotPostMargin inside the posts' inner faces (|x| BayPostX), else SlotEndMargin inside the bay's ends.
        // Towards the other slot: the far side's limit when that slot is empty, else SlotGap off the neighbour's near
        // side. The vehicle goes as near its slot's centre as that span lets it.
        // Review D3: a vehicle short enough to sit between the posts has the bay's ends as its limit, and there its
        // COLLIDER box (colliders, wider than the hull as seen) stays inside them: a module built against the bay's end
        // stands right behind them.
        // Art review (d): "back" is where a long box's back goes (BackLimit at a capture, RedockBack at a re-dock).
        // Dock fix pass: the tallest vehicle whose top leaves the clamp room under the highest it goes (ClampMax), the
        // plate (ClampHeadThick) or the claw (its drop + ClawGap) over the top, the pad and BayClearance under it:
        // without the sleeve 6.35 - 0.25 - 0.55 = 5.55, so D.SlotMaxHeight 5.5 as before; with the sleeve and the claw
        // 5.80 - 0.77 - 0.55 = 4.48 m (a clamp without jaws under the sleeve: 5.00).
        private float ClampHeightLimit => ClampMax - (ClawDrop > 0f ? ClawDrop + D.ClawGap : D.ClampHeadThick) - D.BayPadTop - D.BayClearance;

        private float MaxHeight => Mathf.Min(D.SlotMaxHeight, ClampHeightLimit);

        // Slack for a tall vehicle (the Prawn Suit clears 4.48 by 8 cm): over the clamp's limit by up to BayClearance -
        // BayClearanceMin (0.25) it sits that much lower over the pad, so its top stays where the clamp's room allows
        // (with the sleeve and the claw up to 4.73 m). Never past D.SlotMaxHeight: without the sleeve the limit is
        // 5.5 either way, as deployed. A vehicle at or under the limit keeps BayClearance exactly.
        private float SlackHeight => Mathf.Min(D.SlotMaxHeight, ClampHeightLimit + D.BayClearance - D.BayClearanceMin);

        // docked: a re-dock. A vehicle taller than the slack is not refused there (it is in the slot already) but not
        // re-fitted either: the misfit keeps its saved pose (Redock), so a saved vehicle never moves (review of 56a0ef0)
        private string Fit(Bounds b, Bounds colliders, int slot, bool noseIn, Beside beside, float back, bool docked, out Vector3 park, out Quaternion turn)
        {
            park = Vector3.zero;
            turn = noseIn ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
            float w = b.size.x, h = b.size.y, l = b.size.z, hw = b.extents.x;
            float maxHeight = MaxHeight, slackHeight = SlackHeight;
            if (h > slackHeight)
                return $"it is {h:0.00} m high, the bay takes {maxHeight:0.00} m" + (slackHeight > maxHeight + 0.001f ? $" ({slackHeight:0.00} m sitting lower over the pad)" : "") +
                    (docked ? ": kept at its saved pose" : "");
            float clearance = D.BayClearance - Mathf.Clamp(h - maxHeight, 0f, D.BayClearance - D.BayClearanceMin);
            if (l > D.SlotMaxLength)
                return $"it is {l:0.0} m long, the bay takes {D.SlotMaxLength:0.0} m";
            float zc = l / 2f <= -back ? 0f : back + l / 2f;
            bool posts = zc + l / 2f > D.BayPostZ || zc - l / 2f < -D.BayPostZ;
            float limit = posts ? D.BayPostX - D.SlotPostMargin : D.BayHalfLength - D.SlotEndMargin;
            float sx = D.SlotX[slot];
            float lo = -limit, hi = limit;
            if (!posts)
            {
                // D3: the colliders' overhang past the fitted box on each side, in the slot frame (a nose-in vehicle is
                // turned half round: its sides swap)
                float overMin = Mathf.Max(0f, b.min.x - colliders.min.x), overMax = Mathf.Max(0f, colliders.max.x - b.max.x);
                lo += noseIn ? overMax : overMin;
                hi -= noseIn ? overMin : overMax;
            }
            if (beside.Present)
            {
                if (sx > 0f)
                    lo = beside.X1 + D.SlotGap;
                else
                    hi = beside.X0 - D.SlotGap;
            }
            float free = hi - lo;
            if (w > free + 0.001f)
                return beside.Present
                    ? $"no room beside the {beside.Name} parked here: needs {w:0.00} m, {Mathf.Max(0f, free):0.00} m free"
                    : $"it is {w:0.00} m wide, the bay has {free:0.00} m {(posts ? "between its corner posts" : "from end to end")}";
            float cx = Mathf.Clamp(sx, lo + hw, hi - hw);
            // the box's centre at (cx - sx, ., zc) in the slot frame, its bottom "clearance" over the pad (BayClearance,
            // less a tall vehicle's slack)
            var c = turn * b.center;
            park = new Vector3(cx - sx - c.x, D.BayPadTop + clearance - b.min.y, zc - c.z);
            return null;
        }

        // ---------------------------------------------------------------- the way in and out

        // the finished Dock Membranes in the walls behind this bay, nearest the slot first
        public List<PanelController> Membranes(int i)
        {
            var slot = Slots[i].position;
            return PanelController.All.Where(p => p != null && p.Kind == PanelKind.DockMembrane && p.IsFinished && p.Module != null && p.Module.IsFinished
                    && FacingBay(p.Module, p.Side, out var b, out _) && b == this)
                .OrderBy(p => Vector3.Distance(p.DoorwayCentre, slot)).ToList();
        }

        // Where the player is let off: a floor spot behind the nearest Dock Membrane (in its side frame, 1.2, 0.6 or 0 m
        // in from the middle of the room's side and 0 or 0.8 m along the wall), clear of furniture (0.4 m round, from
        // 0.15 m over the floor to his eyes) and not on Stairs.
        private bool FindExit(int i, out PanelController membrane, out Vector3 exit, out string blocked)
        {
            membrane = null;
            exit = Vector3.zero;
            blocked = null;
            string what = null;
            foreach (var p in Membranes(i))
            {
                var origin = p.Module.transform.position;
                var r = p.Module.transform.rotation * D.SideRotation(p.Side);
                foreach (float z in new[] { 1.2f, 0.6f, 0f })
                    foreach (float x in new[] { 0f, -0.8f, 0.8f })
                    {
                        var eye = origin + r * new Vector3(x, D.FloorTop + 1.65f, z);
                        if (HabitatSystem.StairsAt(eye, 0f) != null)
                            continue;
                        var low = origin + r * new Vector3(x, D.FloorTop + 0.45f, z);
                        string inTheWay = BuilderSnap.InTheWay(Physics.OverlapCapsule(low, eye, 0.4f, ~0, QueryTriggerInteraction.Ignore), true);
                        if (inTheWay != null)
                        {
                            if (what == null)
                                what = inTheWay;
                            continue;
                        }
                        membrane = p;
                        exit = eye;
                        return true;
                    }
            }
            if (what != null)
                blocked = $"{what} stands behind the Dock Membrane, where the clamp lets you off: move it first";
            return false;
        }

        // as the Moonpool lets the player off a docked vehicle (VehicleDockingBay: parent null, SetCurrentSub, then
        // ToNormalMode(findNewPosition: false)), then onto the floor behind the membrane, looking into the room
        private bool SeatOut(int i, Vehicle v)
        {
            var player = Player.main;
            if (player == null)
                return false;
            if (!FindExit(i, out var membrane, out var exit, out string blocked))
            {
                var s = _slots[i];
                if (s.ExitMembrane != null && s.ExitMembrane.IsFinished && s.ExitMembrane.Module != null && s.ExitMembrane.Module.IsFinished)
                {
                    membrane = s.ExitMembrane;
                    exit = s.Exit;
                    ModularBaseSystem.Warn($"Dock Bay {Id} {SlotName(i)}: {blocked ?? "no free spot behind a Dock Membrane now"}; using the spot found at the capture, {exit}");
                }
                else
                {
                    ModularBaseSystem.Warn($"Dock Bay {Id} {SlotName(i)}: no Dock Membrane to let the player off at ({blocked ?? "none finished"})");
                    return false;
                }
            }
            var module = membrane.Module;
            player.transform.parent = null;
            player.CancelInvoke("ValidateCurrentSub");
            player.SetCurrentSub(module.Sub, true);
            player.ToNormalMode(false);
            player.SetPosition(exit);
            if (MainCameraControl.main != null)
                MainCameraControl.main.LookAt(module.transform.TransformPoint(new Vector3(0f, D.FloorTop + 1.65f, 0f)));
            PanelController.RefreshPlayerIgnores();
            HabitatSystem.TrackNow();
            ModularBaseSystem.Log($"Dock Bay {Id} {SlotName(i)}: the player was let off the {v.GetName()} behind Dock Membrane {membrane.Id} (module {module.Id}) at {exit}: " +
                $"mode {player.GetMode()}, currentSub '{(player.currentSub != null ? player.currentSub.name : "null")}', vehicle {(player.currentMountedVehicle != null ? player.currentMountedVehicle.name : "none")}");
            return true;
        }

        // ---------------------------------------------------------------- leaving

        // boarding from the Dock Membrane or the clamp: undocked our way, the player seated by the game's own
        // Vehicle.OnHandClick (EnterVehicle: current sub null, locked into the seat), the vehicle pushed out of the front
        public void Board(int i, string from)
        {
            if (i < 0 || i > 1)
                return;
            var s = _slots[i];
            var v = s.Vehicle;
            var player = Player.main;
            if (s.State != SlotState.Docked || v == null || player == null || player.currentMountedVehicle != null || player.GetMode() != Player.Mode.Normal)
                return;
            if (v.liveMixin != null && !v.liveMixin.IsAlive())
                return;
            Release(i, $"boarded {from}");
            v.OnHandClick(player.guiHand);
            if (!v.GetPilotingMode())
                ModularBaseSystem.Warn($"Dock Bay {Id} {SlotName(i)}: Vehicle.OnHandClick did not seat the player in the {v.GetName()} (mode {player.GetMode()}); it is pushed out empty");
        }

        private void Release(int i, string why)
        {
            var s = _slots[i];
            var v = s.Vehicle;
            v.docked = false;   // parent null, not kinematic, registered with the streamer again, "recently undocked" for 5 s
            s.State = SlotState.Leaving;
            s.LeaveUntil = Time.time + PushTime;
            if (ClampColliders[i] != null)
                ClampColliders[i].enabled = false;
            var rb = v.useRigidbody;
            if (rb != null)
            {
                // review D1: the collision model comes back on in this frame; a hull touching a corner post is eased out
                // at no more than LeaveDepenetration instead of popped sideways
                GiveBackDepenetration(s);
                s.HeldBody = rb;
                s.HeldDepenetration = rb.maxDepenetrationVelocity;
                rb.maxDepenetrationVelocity = Mathf.Min(rb.maxDepenetrationVelocity, LeaveDepenetration);
                if (rb.isKinematic)
                    UWE.Utils.SetIsKinematicAndUpdateInterpolation(rb, false);
                rb.velocity = transform.forward * PushSpeed;
            }
            ModularBaseSystem.Log($"Dock Bay {Id} {SlotName(i)}: the {v.GetName()} UNDOCKED ({why}): pushed out of the front at {PushSpeed:0} m/s; under '{(v.transform.parent != null ? v.transform.parent.name : "nothing")}', docked {v.docked}");
            HabitatDiagnostics.Schedule("a vehicle undocked", 2f);
        }

        public const float LeaveDepenetration = 0.5f;   // m/s: the most PhysX pushes a leaving vehicle out of a post

        private static void GiveBackDepenetration(Slot s)
        {
            if (s.HeldBody != null)
            {
                try
                {
                    s.HeldBody.maxDepenetrationVelocity = s.HeldDepenetration;
                }
                catch (Exception ex)
                {
                    ModularBaseSystem.Warn($"Dock Bay: giving back maxDepenetrationVelocity failed: {ex.Message}");
                }
            }
            s.HeldBody = null;
        }

        // ---------------------------------------------------------------- the hand targets

        // the docked slot whose vehicle is nearest the middle of the view (the aimed one of two), else -1
        public int AimedSlot()
        {
            var camera = MainCamera.camera;
            int best = -1;
            float bestDot = -2f;
            for (int i = 0; i < 2; i++)
            {
                var s = _slots[i];
                if (s.State != SlotState.Docked || s.Vehicle == null)
                    continue;
                if (camera == null)
                    return i;
                var c = Slots[i].TransformPoint(s.ParkLocal + s.ParkTurn * s.Box.center);   // where it really is (it may reach past the middle)
                float d = Vector3.Dot(camera.transform.forward, (c - camera.transform.position).normalized);
                if (d > bestDot)
                {
                    bestDot = d;
                    best = i;
                }
            }
            return best;
        }

        public void Hover(int i)
        {
            var reticle = HandReticle.main;
            if (reticle == null || !IsFinished)
                return;
            var s = i >= 0 && i < 2 ? _slots[i] : null;
            // R4: nothing at all without a docked vehicle (the membrane is looked at whenever the player walks by it,
            // and the builder shows its own text there)
            if (s == null || s.State != SlotState.Docked || s.Vehicle == null)
                return;
            reticle.SetText(HandReticle.TextType.Hand, $"Board the {s.Vehicle.GetName()}", false, GameInput.Button.LeftHand);
            reticle.SetText(HandReticle.TextType.HandSubscript, Status(s.Vehicle), false);
            reticle.SetIcon(HandReticle.IconType.Hand, 1f);
        }

        private static string Status(Vehicle v)
        {
            float charge = 0f, capacity = 0f;
            var energy = v.GetComponent<EnergyInterface>();
            if (energy != null)
                energy.GetValues(out charge, out capacity);
            float hull = v.liveMixin != null ? v.liveMixin.GetHealthFraction() : 1f;
            return $"Power {(capacity > 0f ? 100f * charge / capacity : 0f):0}%{(capacity > 0f && charge < capacity - 0.5f ? " (charging)" : "")}, hull {100f * hull:0}%";
        }

        // ---------------------------------------------------------------- the clamp

        // where the clamp stands over a parked vehicle (slot frame x, z): over its fitted box's middle
        private static Vector2 ClampXZOver(Slot s)
        {
            var middle = s.ParkLocal + s.ParkTurn * s.Box.center;
            return new Vector2(middle.x, middle.z);
        }

        // Art review (b), the claw (only when ClawDrop > 0): lower the clamp until the lowest of its four jaw tips
        // (edges at x +-ClawTipX, z +-ClawTipZ0 .. +-ClawTipZ1, ClawDrop under its pivot, in the parked pose; cast at
        // both ends of each edge, eight casts) is ClawGap over the highest point of the vehicle's own colliders under them. Found the same way at the capture and at a re-dock, so nothing is
        // saved: the vehicle's colliders are read as shapes (DockCast), not cast against in the physics scene, because
        // the game turns its collision model off while it is docked (Vehicle: collisionModel[i].SetActive(false) for a
        // DockType.Base). NaN when no tip is over the hull (the clamp then parks as without jaws).
        // Never throws (review): at a re-dock it runs before Park, and a throw there would repeat every frame and leave
        // the vehicle under its slot but not parked; a failure parks the clamp as when no tip finds the hull.
        private float ClawPark(int i, Vehicle v, string when)
        {
            try
            {
                return ClawParkSteps(i, v, when);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("dockbay.ClawPark", $"Dock Bay {Id} {SlotName(i)}: finding the claw's height over the {(v != null ? v.GetName() : "vehicle")} ({when}) failed: {ex}");
                return float.NaN;
            }
        }

        private float ClawParkSteps(int i, Vehicle v, string when)
        {
            if (ClawDrop <= 0f || v == null)
                return float.NaN;
            var s = _slots[i];
            var xz = ClampXZOver(s);
            var back = Quaternion.Inverse(s.ParkTurn);
            var down = back * Vector3.down;
            float top = float.NegativeInfinity;
            int hits = 0;
            var tips = new List<string>();
            // at the capture the colliders are still on: the physics scene's answer is logged beside, to check the shapes
            bool check = when == "capture";
            var physics = new List<string>();
            foreach (float tx in new[] { -D.ClawTipX, D.ClawTipX })
                foreach (float tz in new[] { -D.ClawTipZ1, -D.ClawTipZ0, D.ClawTipZ0, D.ClawTipZ1 })
                {
                    // from the carriage down, in the vehicle's own frame as it is parked
                    var from = back * (new Vector3(xz.x + tx, D.BayCarriageBottom, xz.y + tz) - s.ParkLocal);
                    if (DockCast.Down(v, from, down, D.BayCarriageBottom + 1f, out var hit))
                    {
                        float y = s.ParkLocal.y + (s.ParkTurn * hit).y;
                        top = Mathf.Max(top, y);
                        hits++;
                        tips.Add($"{y:0.000}");
                    }
                    else
                        tips.Add("-");
                    if (check)
                        physics.Add(DockCast.PhysicsDown(v, from, down, D.BayCarriageBottom + 1f, out var ph) ? $"{s.ParkLocal.y + (s.ParkTurn * ph).y:0.000}" : "-");
                }
            float clampY = hits > 0 ? top + D.ClawGap + ClawDrop : float.NaN;
            ModularBaseSystem.Log($"Dock Bay {Id} {SlotName(i)}: the claw over the {v.GetName()} ({when}): hull under the tips at y {string.Join(" / ", tips.ToArray())}" +
                (check ? $" (physics scene: {string.Join(" / ", physics.ToArray())})" : "") + "; " +
                (hits > 0 ? $"the clamp parks at {clampY:0.000} (its tips {D.ClawGap:0.00} over {top:0.000})" : $"no tip over the hull: its tips {D.ClawGap:0.00} over the vehicle's top") +
                (hits > 0 && clampY > ClampMax ? $" -- WARNING: held at {ClampMax:0.000}, the highest the clamp goes" : ""));
            return clampY;
        }

        private void AnimateClamps()
        {
            if (Clamps == null || Arms == null)
                return;
            for (int i = 0; i < 2 && i < Clamps.Length && i < Arms.Length; i++)
            {
                var s = _slots[i];
                float y = ClampUp;
                var xz = Vector2.zero;
                if ((s.State == SlotState.Arriving || s.State == SlotState.Docked) && s.Vehicle != null)
                {
                    // onto the vehicle's top, over its middle (its parking pose, shifted and turned: the arm follows a
                    // vehicle parked off its slot's centre, past the bay's middle too); a claw with its tips on the
                    // hull under them (ClawPark) when it found the hull there
                    // no tip over the hull: on its top, the plate ClampHeadThick over it, a claw its drop + ClawGap
                    float over = ClawDrop > 0f ? ClawDrop + D.ClawGap : D.ClampHeadThick;
                    y = Mathf.Min(ClampMax, float.IsNaN(s.ClawY) ? s.ParkLocal.y + s.Box.max.y + over : s.ClawY);
                    xz = ClampXZOver(s);
                }
                float step = 2f * Time.deltaTime;
                s.ClampY = Mathf.MoveTowards(s.ClampY, y, step);
                s.ClampXZ = Vector2.MoveTowards(s.ClampXZ, xz, step);
                if (Clamps[i] != null)
                    Clamps[i].localPosition = new Vector3(s.ClampXZ.x, s.ClampY, s.ClampXZ.y);
                if (Arms[i] != null)
                {
                    Arms[i].localPosition = new Vector3(s.ClampXZ.x, ArmTop, s.ClampXZ.y);
                    Arms[i].localScale = new Vector3(1f, Mathf.Max(0.01f, ArmTop - s.ClampY), 1f);
                }
                // the shoulder sleeve rides the carriage over the arm (its pivot on the carriage's underside)
                var sleeve = Shoulders != null && i < Shoulders.Length ? Shoulders[i] : null;
                if (sleeve != null)
                    sleeve.localPosition = new Vector3(s.ClampXZ.x, D.BayCarriageBottom, s.ClampXZ.y);
            }
        }

        // ---------------------------------------------------------------- messages and the report

        private void Say(string key, string text)
        {
            if (_said.TryGetValue(key, out float until) && Time.time < until)
                return;
            _said[key] = Time.time + 6f;
            ErrorMessage.AddMessage(text);
            ModularBaseSystem.Log($"Dock Bay {Id}: {text}");
        }

        public string Describe()
        {
            string power = "no relay";
            try
            {
                if (Relay != null)
                    power = $"{Relay.GetPower():0}/{Relay.GetMaxPower():0} ({Relay.GetPowerStatus()})";
            }
            catch (Exception ex)
            {
                power = "failed: " + ex.Message;
            }
            var membranes = new List<string>();
            foreach (var p in PanelController.All)
                if (p != null && p.Kind == PanelKind.DockMembrane && FacingBay(p.Module, p.Side, out var b, out int cell) && b == this)
                    membranes.Add($"{p.Id} (module {p.Module.Id} side {p.Side}, cell {cell}{(p.IsFinished ? "" : ", unfinished")})");
            return $"Dock Bay {Id} at {transform.position} yaw {transform.eulerAngles.y:0}: {(IsFinished ? "finished" : "UNFINISHED")}, pose {(PoseIsReal ? "in place" : "not arrived yet")}, " +
                $"parent '{(transform.parent != null ? transform.parent.name : "none")}', back modules {BackLine()}, {(Habitat != null ? Habitat.Name : "no habitat")}; " +
                $"Dock Membranes {(membranes.Count > 0 ? string.Join(", ", membranes) : "none")}; relay power {power}; {SlotName(0)}: {SlotLine(0)}; {SlotName(1)}: {SlotLine(1)}";
        }

        private string SlotLine(int i)
        {
            var s = _slots[i];
            var v = s.Vehicle != null ? s.Vehicle : VehicleUnder(i);
            if (v == null)
                return s.State.ToString();
            var rb = v.useRigidbody;
            return $"{s.State}, the {v.GetName()} ({v.GetType().Name}) docked {v.docked}, under '{(v.transform.parent != null ? v.transform.parent.name : "nothing")}', " +
                $"kinematic {(rb != null && rb.isKinematic)}, piloted {v.GetPilotingMode()}, at slot {Slots[i].InverseTransformPoint(v.transform.position)}, {Status(v)}";
        }
    }

    // The Dock relay's one inbound source: the generators the game linked to the modules of the bay's habitat (their
    // own sources, as HabitatPowerPool takes them; a pool is never counted). A vehicle docked here recharges from it
    // through Vehicle.UpdateEnergyRecharge (GetComponentInParent<PowerRelay>().ConsumeEnergy).
    public class DockPowerSource : MonoBehaviour, IPowerInterface
    {
        public DockBayController Bay;

        private static int _depth;

        private List<IPowerInterface> Sources()
        {
            var list = new List<IPowerInterface>();
            if (Bay == null || Bay.Habitat == null || !Bay.IsFinished)
                return list;
            foreach (var m in Bay.Habitat.Modules)
                if (m != null && m.IsFinished && m.Relay != null)
                    HabitatPowerPool.OwnSources(m.Relay, list);
            return list;
        }

        public float GetPower()
        {
            if (_depth > 0)
                return 0f;
            _depth++;
            try
            {
                float sum = 0f;
                foreach (var source in Sources())
                    sum += source.GetPower();
                return sum;
            }
            finally
            {
                _depth--;
            }
        }

        public float GetMaxPower()
        {
            if (_depth > 0)
                return 0f;
            _depth++;
            try
            {
                float sum = 0f;
                foreach (var source in Sources())
                    sum += source.GetMaxPower();
                return sum;
            }
            finally
            {
                _depth--;
            }
        }

        public bool ModifyPower(float amount, out float modified)
        {
            modified = 0f;
            if (_depth > 0)
                return false;
            _depth++;
            try
            {
                bool done = false;
                foreach (var source in Sources())
                {
                    done = source.ModifyPower(amount, out float part);
                    modified += part;
                    amount -= part;
                    if (done)
                        break;
                }
                return done;
            }
            finally
            {
                _depth--;
            }
        }

        public bool HasInboundPower(IPowerInterface powerInterface)
        {
            if (ReferenceEquals(powerInterface, this))
                return true;
            if (_depth > 0)
                return false;
            _depth++;
            try
            {
                foreach (var source in Sources())
                    if (source.HasInboundPower(powerInterface))
                        return true;
                return false;
            }
            finally
            {
                _depth--;
            }
        }

        public bool GetInboundHasSource(IPowerInterface powerInterface)
        {
            if (_depth > 0)
                return false;
            _depth++;
            try
            {
                foreach (var source in Sources())
                    if (source.GetInboundHasSource(powerInterface))
                        return true;
                return false;
            }
            finally
            {
                _depth--;
            }
        }
    }

    // On a Dock Membrane's aim trigger (Useable layer, the only triggers Targeting takes): the status of the docked
    // vehicle the player looks towards and, on a click, boarding it.
    public class DockMembraneUse : MonoBehaviour, IHandTarget
    {
        public PanelController Panel;

        private DockBayController Bay()
        {
            if (Panel == null || !Panel.IsFinished || Panel.Module == null)
                return null;
            return DockBayController.FacingBay(Panel.Module, Panel.Side, out var bay, out _) && bay.IsFinished ? bay : null;
        }

        public void OnHandHover(GUIHand hand)
        {
            var bay = Bay();
            if (bay != null)
                bay.Hover(bay.AimedSlot());
        }

        public void OnHandClick(GUIHand hand)
        {
            var bay = Bay();
            if (bay == null)
                return;
            int i = bay.AimedSlot();
            if (i >= 0)
                bay.Board(i, $"from Dock Membrane {Panel.Id}");
        }
    }

    // On a clamp head (its collider is on only while the slot holds a docked vehicle, whose own colliders the game turns
    // off): the vehicle's status and boarding, from outside.
    public class DockClampUse : MonoBehaviour, IHandTarget
    {
        public DockBayController Bay;
        public int Slot;

        public void OnHandHover(GUIHand hand)
        {
            if (Bay != null)
                Bay.Hover(Slot);
        }

        public void OnHandClick(GUIHand hand)
        {
            if (Bay != null)
                Bay.Board(Slot, "from the clamp");
        }
    }

    // Art review (b): a ray against a vehicle's own colliders read as shapes (box, sphere, capsule, mesh), active or
    // not: the game turns a docked vehicle's collision model off, so the physics scene cannot answer at a re-dock, and
    // one rule for the capture and the re-dock gives the same claw height both times. The colliders are those the
    // fit measures (DockBayController.MeasureColliders: enabled, solid, not the player's). A MeshCollider whose mesh
    // cannot be read (no Read/Write) counts as its mesh's box. All in the vehicle's own frame.
    internal static class DockCast
    {
        public static bool Down(Vehicle v, Vector3 fromLocal, Vector3 dirLocal, float maxDistance, out Vector3 hitLocal)
        {
            hitLocal = Vector3.zero;
            var origin = v.transform.TransformPoint(fromLocal);
            var dir = v.transform.TransformDirection(dirLocal).normalized;
            float best = float.PositiveInfinity;
            foreach (var c in v.GetComponentsInChildren<Collider>(true))
            {
                if (c == null || !c.enabled || c.isTrigger || c.GetComponentInParent<Player>() != null)
                    continue;
                var t = c.transform;
                var o = t.InverseTransformPoint(origin);
                var d = t.InverseTransformPoint(origin + dir) - o;   // a world metre per unit of the ray parameter
                float hit = Shape(c, o, d);
                if (hit >= 0f && hit <= maxDistance && hit < best)
                    best = hit;
            }
            if (float.IsInfinity(best))
                return false;
            hitLocal = v.transform.InverseTransformPoint(origin + dir * best);
            return true;
        }

        // the same ray in the physics scene (the capture's cross-check, while the colliders are still on)
        public static bool PhysicsDown(Vehicle v, Vector3 fromLocal, Vector3 dirLocal, float maxDistance, out Vector3 hitLocal)
        {
            hitLocal = Vector3.zero;
            var ray = new Ray(v.transform.TransformPoint(fromLocal), v.transform.TransformDirection(dirLocal).normalized);
            float best = float.PositiveInfinity;
            foreach (var c in v.GetComponentsInChildren<Collider>(false))
            {
                if (c == null || !c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy || c.GetComponentInParent<Player>() != null)
                    continue;
                if (c.Raycast(ray, out var hit, maxDistance) && hit.distance < best)
                    best = hit.distance;
            }
            if (float.IsInfinity(best))
                return false;
            hitLocal = v.transform.InverseTransformPoint(ray.GetPoint(best));
            return true;
        }

        // the ray's first entry into the collider's shape (its own space), or -1
        private static float Shape(Collider c, Vector3 o, Vector3 d)
        {
            switch (c)
            {
                case BoxCollider box:
                    return Box(o, d, box.center - box.size / 2f, box.center + box.size / 2f);
                case SphereCollider sphere:
                    return Sphere(o, d, sphere.center, sphere.radius);
                case CapsuleCollider capsule:
                {
                    var axis = capsule.direction == 0 ? Vector3.right : capsule.direction == 2 ? Vector3.forward : Vector3.up;
                    float half = Mathf.Max(0f, capsule.height / 2f - capsule.radius);
                    return Capsule(o, d, capsule.center - axis * half, capsule.center + axis * half, capsule.radius);
                }
                case MeshCollider mesh when mesh.sharedMesh != null:
                {
                    var m = mesh.sharedMesh;
                    if (!m.isReadable)
                        return Box(o, d, m.bounds.min, m.bounds.max);
                    var vertices = m.vertices;
                    var triangles = m.triangles;
                    float best = -1f;
                    for (int k = 0; k + 2 < triangles.Length; k += 3)
                    {
                        float t = Triangle(o, d, vertices[triangles[k]], vertices[triangles[k + 1]], vertices[triangles[k + 2]]);
                        if (t >= 0f && (best < 0f || t < best))
                            best = t;
                    }
                    return best;
                }
                default:
                    return -1f;
            }
        }

        private static float Box(Vector3 o, Vector3 d, Vector3 min, Vector3 max)
        {
            float t0 = float.NegativeInfinity, t1 = float.PositiveInfinity;
            for (int a = 0; a < 3; a++)
            {
                if (Mathf.Abs(d[a]) < 1e-9f)
                {
                    if (o[a] < min[a] || o[a] > max[a])
                        return -1f;
                    continue;
                }
                float ta = (min[a] - o[a]) / d[a], tb = (max[a] - o[a]) / d[a];
                if (ta > tb)
                {
                    float x = ta;
                    ta = tb;
                    tb = x;
                }
                t0 = Mathf.Max(t0, ta);
                t1 = Mathf.Min(t1, tb);
                if (t0 > t1)
                    return -1f;
            }
            return t1 < 0f ? -1f : Mathf.Max(0f, t0);
        }

        private static float Sphere(Vector3 o, Vector3 d, Vector3 centre, float r)
        {
            var w = o - centre;
            float a = Vector3.Dot(d, d), b = 2f * Vector3.Dot(d, w), q = Vector3.Dot(w, w) - r * r;
            float disc = b * b - 4f * a * q;
            if (a < 1e-12f || disc < 0f)
                return -1f;
            float s = Mathf.Sqrt(disc);
            float t = (-b - s) / (2f * a);
            if (t < 0f)
                t = (-b + s) / (2f * a) >= 0f ? 0f : -1f;   // from inside: at once
            return t;
        }

        private static float Capsule(Vector3 o, Vector3 d, Vector3 p0, Vector3 p1, float r)
        {
            float best = -1f;
            void Take(float t)
            {
                if (t >= 0f && (best < 0f || t < best))
                    best = t;
            }
            Take(Sphere(o, d, p0, r));
            Take(Sphere(o, d, p1, r));
            var axis = p1 - p0;
            float length = axis.magnitude;
            if (length > 1e-6f)
            {
                var u = axis / length;
                var w = o - p0;
                var dp = d - Vector3.Dot(d, u) * u;
                var wp = w - Vector3.Dot(w, u) * u;
                float a = Vector3.Dot(dp, dp), b = 2f * Vector3.Dot(dp, wp), q = Vector3.Dot(wp, wp) - r * r;
                float disc = b * b - 4f * a * q;
                if (a > 1e-12f && disc >= 0f)
                {
                    float t = (-b - Mathf.Sqrt(disc)) / (2f * a);
                    float s = Vector3.Dot(w + d * t, u);
                    if (t >= 0f && s >= 0f && s <= length)
                        Take(t);
                }
            }
            return best;
        }

        // Moller-Trumbore, both faces
        private static float Triangle(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
        {
            var e1 = b - a;
            var e2 = c - a;
            var p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-12f)
                return -1f;
            float inv = 1f / det;
            var s = o - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f)
                return -1f;
            var q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(d, q) * inv;
            if (v < 0f || u + v > 1f)
                return -1f;
            float t = Vector3.Dot(e2, q) * inv;
            return t >= 0f ? t : -1f;
        }
    }
}
#endif
