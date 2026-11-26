#if SN
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // One Habitat Module. Each module is its own SubRoot with its own PowerRelay (see HabitatSystem for why); the
    // habitat it belongs to is worked out by HabitatSystem from the grid and handed to it (Habitat, neighbours, panels,
    // fittings, sides, corners, slabs). This class keeps the module's own things in step with that: the shell
    // colliders, the visible parts, the water clip, the lights, the sky, the power pool, the furniture's "inside" flag,
    // and the rules for removing it.
    //
    // Unity note: Constructable.SetState disables every MonoBehaviour on the root while the module is not finished, so
    // Update and Start run only on a finished module; OnConstructedChanged and CanDeconstruct are called either way.
    public class ModuleController : MonoBehaviour, IConstructable
    {
        public static readonly List<ModuleController> All = new List<ModuleController>();

        // set by ModulePrefab
        public SubRoot Sub;
        public PowerRelay Relay;
        public LiveMixin Live;
        public Constructable Constructable;
        public SkyApplier Sky;
        public Transform Model;
        public GameObject[] Posts, StubLow, StubHigh;           // per corner (StubHigh null when the kit's stub is one part)
        public GameObject[] Frames, JointLow, JointHigh, Solid;  // per side (JointHigh null when the joint is one part)
        public GameObject[] Edges;                               // per side, the slab-edge cap (kit only), may be null
        public GameObject[] EdgeEndL, EdgeEndR;                  // per side, the cap's ends over a stub corner (kit 3.1 only; L at corner s, R at s-1)
        public GameObject[] SaddleL, SaddleR;                    // per side, MB_JointSaddleL / R: an Open side's ends at a post corner (optional, kit only; L at corner s, R at s-1)
        public GameObject[] Seals;                               // per side, MB_StoreySeal: a walled side under a stacked module (kit 3.1 only)
        public GameObject[] Collars;                             // per corner, MB_StoreyCollar: a cap under a stacked post (kit 3.1 only)
        public GameObject[] PostsUpper;                          // per corner, MB_PostUpper: a post on the post below (optional, kit only)
        public GameObject[] Sleeves;                             // per corner, MB_PostSleeve: a post's storey joint beside an open ceiling quarter (optional, kit only)
        // stage 4, a partly open floor (SlabState.Partial): per quadrant the floor and the ceiling of a closed quarter,
        // the caps on an open quarter's cut edges (4 per quadrant: its +X and +Z half-line edges in quadrant 0's frame,
        // then the lips on its two outer sides where they are shared), the trims on its walled outer sides (2 per
        // quadrant: side q + 3, side q + 2); and the full trims of a wholly open floor (per side, as the pre stage 4
        // Open Floor drew them)
        public GameObject[] FloorQuarters, RoofQuarters, FloorCuts, TrimHalves, OpenTrims;
        public GameObject FloorArt, RoofArt;
        public GameObject PlateCorner, PlateCeiling;
        public GameObject[] PlatesOutside;
        public GameObject Feet;
        public GameObject Lights;
        public GameObject BuildTarget;
        public HabitatPowerPool Pool;
        public Transform Spawn;                                  // the RespawnPoint (placed by PlaceSpawn)

        // set by HabitatSystem.Recompute (finished neighbours only)
        [NonSerialized] public Habitat Habitat;
        [NonSerialized] public readonly ModuleController[] Neighbour = new ModuleController[4];
        [NonSerialized] public ModuleController Above, Below;
        [NonSerialized] public readonly PanelController[] Panels = new PanelController[4];
        [NonSerialized] public readonly FittingController[] ArchOn = new FittingController[4];   // any state
        [NonSerialized] public FittingController FloorFitting;   // this module's Ladder Hatch (any state)
        [NonSerialized] public FittingController RoofFitting;    // the one of the module above
        [NonSerialized] public readonly List<FittingController> FloorFittings = new List<FittingController>();   // Ladder Hatch, Open Floors, Stairs (any state)
        [NonSerialized] public readonly bool[] FloorOpenQ = new bool[4], RoofOpenQ = new bool[4];                // per quadrant, this module's frame
        [NonSerialized] public readonly List<FittingController> Dividers = new List<FittingController>();       // on this module (own and shared), any state
        [NonSerialized] public readonly List<FittingController> ShellDividers = new List<FittingController>();  // owned and finished: in this shell
        [NonSerialized] public readonly List<FittingController> SharedFittings = new List<FittingController>(); // another module's, standing on this one
        [NonSerialized] public readonly SideState[] Sides = new SideState[4];
        [NonSerialized] public readonly bool[] CornerPost = { true, true, true, true };
        [NonSerialized] public SlabState FloorState, RoofState;
        [NonSerialized] public int FloorQuadrant = -1, RoofQuadrant = -1;
        // stage 7: the Roof Hatch on this room's roof (HabitatSystem.Recompute), any state; open (drawn, used, a way
        // out) while it is finished and nothing stands on the room
        [NonSerialized] public FittingController RoofHatch;
        public bool RoofHatchOpen => IsFinished && Above == null && RoofHatch != null && RoofHatch.IsFinished && RoofHatch.Side >= 0;

        public HabitatShell Shell { get; private set; }
        public WaterClipProxy Clip { get; private set; }
        public string ClipState { get; private set; } = "not made yet";
        public string SkyState { get; private set; } = "not set yet";
        public bool InteriorSkyShown { get; private set; }
        public string FeetState { get; private set; } = "not checked";
        private bool _onGround;
        private bool _flatOnDeck;   // standing flat on an upper deck (CheckFeet): no feet
        // standing flat on an upper deck with no module under it: an upstairs module for the builder's rules
        public bool FlatOnDeck => _flatOnDeck && Below == null;
        private Vector3 _feetCheckedAt = Vector3.positiveInfinity;
        // CheckFeet: the world under the module is not loaded, and nothing was found (FeetPending); _feetKnownAt: where
        // the last real answer was found (kept while the world under the same pose is not loaded)
        private bool _feetPending;
        private float _feetPendingSince;
        private Vector3 _feetKnownAt = Vector3.positiveInfinity;
        private bool _wasFinished;   // seen finished: a change to unfinished after that is a take-down

        private static Material _clipMaterial;
        private static bool _clipSearchStarted;
        public static string ClipMaterialSource { get; private set; } = "not searched yet";

        private bool _destroyed;
        private float _nextSecond;
        private string _lastRefusal;
        private float _nextRefusalLog;
        private bool _layerLogged;
        private readonly HashSet<int> _knownPieces = new HashSet<int>();

        public bool IsFinished => !_destroyed && Constructable != null && Constructable.constructed;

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

        // ---------------------------------------------------------------- life cycle

        private static readonly HarmonyLib.AccessTools.FieldRef<SubRoot, LiveMixin> SubLive = HarmonyLib.AccessTools.FieldRefAccess<SubRoot, LiveMixin>("live");

        private void Awake()
        {
            All.Add(this);
            // SubRoot.Start sets its private "live"; a module that loads unfinished has its SubRoot disabled
            // (Constructable.SetState(false)), so Start never runs and SubRoot.OnPlayerExited would throw inside the
            // Player.currentSub setter before the value changes, leaving the player "inside" for ever
            try
            {
                if (Sub != null && Live != null && SubLive(Sub) == null)
                    SubLive(Sub) = Live;
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"module: setting SubRoot.live failed: {ex.Message}");
            }
            HabitatSystem.MarkDirty();
        }

        // Review fix F1: a module read back from a save starts active, unparented, at the world origin, maybe before the
        // saver puts it in place (L2): no shell is made and no ground check is done from that pose (KeepPose stays as
        // the safety net). A module hangs under the streamer's global root, so a parent proves nothing here.
        [NonSerialized] private bool _stateSeen;

        public bool PoseIsReal => ModularBaseSystem.PoseIsReal(this, _stateSeen, false);

        // Review of 40a95b7: Start and OnConstructedChanged never let a throw out (Constructable.NotifyConstructedChanged
        // has no catch: it would reach SetState and OnProtoDeserialize, the save loader). The dirty flag is set outside
        // the try, so the habitat is derived again next tick; EverySecond makes what is missing again.
        private void Start()
        {
            try
            {
                FixParent("start");
                EnsureShell();
                if (PoseIsReal)
                    CheckFeet();
                Pool?.Attach();
                if (BuildTarget != null)
                    BuildTarget.SetActive(false);
                ModularBaseSystem.Log($"module {Id} started at {transform.position}, yaw {transform.eulerAngles.y:0}, finished {IsFinished}, loading {WaitScreen.IsWaiting}, ground {FeetState}");
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"module.Start.{GetInstanceID()}", $"module {Id} Start failed: {ex}");
            }
            HabitatSystem.MarkDirty();
        }

        private void OnDestroy()
        {
            _destroyed = true;
            All.Remove(this);
            if (Shell != null)
                Destroy(Shell.gameObject);
            // at a scene teardown the player and the habitat go too: nothing to give back (his 12:20 log: clearing the
            // current sub then threw inside Player.currentSub's setter, its listeners already gone)
            if (ModularBaseSystem.TearingDown)
                return;
            try
            {
                Pool?.Detach();
                var player = Player.main;
                if (player != null && Sub != null && player.currentSub == Sub)
                {
                    ModularBaseSystem.Warn($"module {Id} destroyed while it was the player's current sub: clearing it");
                    player.SetCurrentSub(null, true);
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"module {Id} OnDestroy: {ex.Message}");
            }
            HabitatSystem.MarkDirty();
        }

        // SubRoot.OnPlayerEntered: BroadcastMessage("RestoreEngineState", false, RequireReceiver). There is no engine.
        public void RestoreEngineState(bool state)
        {
        }

        // A module built from inside another one is parented to it by Builder.TryPlace (to the current sub's modulesRoot),
        // and one placed against a vanilla Base or Cyclops could be parented to that. A module must stand on its own:
        // removing the parent would take it along, and the save would nest it. Any SubRoot above it: out it goes.
        private void FixParent(string when)
        {
            var parent = transform.parent;
            if (parent == null || parent.GetComponentInParent<SubRoot>() == null)
                return;
            transform.SetParent(null, true);
            LargeWorldEntity.Register(gameObject);   // a Global entity: back under the streamer's global root
            ModularBaseSystem.Log($"module {Id} ({when}) was placed under '{parent.name}' (a sub): moved to the global root, now under '{(transform.parent != null ? transform.parent.name : "nothing")}'");
        }

        // the player stands in this module's cell (the whole 5 x 5 x 3.5, with a margin)
        public bool PlayerInCell(float margin)
        {
            var player = Player.main;
            if (player == null)
                return false;
            var local = transform.InverseTransformPoint(player.transform.position);
            return Mathf.Abs(local.x) < D.Half + margin && Mathf.Abs(local.z) < D.Half + margin && local.y > -margin && local.y < D.Storey + margin;
        }

        // Would this module, once finished, give the player a way out? Through its finished neighbours on the same
        // storey (every shared side is open), whose part of the habitat reaches a finished Bubble Door. A module stacked
        // on another has a solid slab under it until a Ladder Hatch is built: no way out that way.
        public bool WouldHaveAWayOut()
        {
            foreach (var n in All)
                if (n != null && n != this && n.IsFinished && HabitatSystem.NeighbourSide(this, n) >= 0 && HabitatSystem.ReachesDoor(n))
                    return true;
            return false;
        }

        // ---------------------------------------------------------------- IConstructable

        public void OnConstructedChanged(bool constructed)
        {
            _stateSeen = true;   // the pose is set before SetState (Builder.TryPlace, Constructable.OnProtoDeserialize)
            try
            {
                ModularBaseSystem.Log($"module {Id}: {(constructed ? "FINISHED" : "unfinished (being built or taken down)")}, loading {WaitScreen.IsWaiting}");
                FixParent(constructed ? "finished" : "placed");
                if (BuildTarget != null)
                    BuildTarget.SetActive(!constructed);
                if (constructed)
                {
                    _wasFinished = true;
                    EnsureShell();
                    Pool?.Attach();
                    if (!WaitScreen.IsWaiting)
                        HabitatSystem.OnModuleFinished(this);
                }
                else
                {
                    if (_wasFinished)
                    {
                        _wasFinished = false;
                        try
                        {
                            RemoveFloatingFloorFitting();
                        }
                        catch (Exception ex)
                        {
                            ModularBaseSystem.Warn($"module {Id}: removing its floating floor fitting failed: {ex}");
                        }
                    }
                    if (Shell != null)
                    {
                        Destroy(Shell.gameObject);
                        Shell = null;
                    }
                    DestroyClip();
                    if (Lights != null)
                        Lights.SetActive(false);
                    var player = Player.main;
                    if (player != null && Sub != null && player.currentSub == Sub)
                    {
                        ModularBaseSystem.Warn($"module {Id} became unfinished while it was the player's current sub: clearing it");
                        player.SetCurrentSub(null, true);
                    }
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"module.OnConstructedChanged.{GetInstanceID()}", $"module {Id} OnConstructedChanged({constructed}) failed: {ex}");
            }
            HabitatSystem.MarkDirty();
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
                reason = "Habitat Module: the removal check failed (see the log)";
                ModularBaseSystem.WarnLimited("module.CanDeconstruct", $"module {Id} CanDeconstruct: {ex}");
            }
            // BuilderTool asks every frame while the builder points at the module: log changes only
            if (reason != _lastRefusal || (reason != null && Time.time >= _nextRefusalLog))
            {
                if (reason != null)
                    ModularBaseSystem.Log($"module {Id}: removal refused: {reason}");
                _lastRefusal = reason;
                _nextRefusalLog = Time.time + 10f;
            }
            return reason == null;
        }

        // any module standing on this one, finished or not
        public ModuleController ModuleOnTop()
        {
            var up = transform.TransformPoint(new Vector3(0f, D.Storey, 0f));
            foreach (var m in All)
                if (m != null && m != this && (m.transform.position - up).sqrMagnitude < 0.25f)
                    return m;
            return null;
        }

        // what has to go before the module: its own children (furniture, panels, fittings) and the fittings of another
        // module that stand on it (an arch on a shared side, an inner wall on a shared module line)
        public int ThingsToRemove(out string what)
        {
            var pieces = Pieces();
            int count = 0;
            int fittings = 0;
            foreach (var p in pieces)
            {
                var f = p.GetComponent<FittingController>();
                if (GoesWithModule(f))
                    continue;
                count++;
                if (f != null)
                    fittings++;
            }
            foreach (var f in SharedFittings)
                if (f != null)
                {
                    count++;
                    fittings++;
                }
            what = fittings > 0 ? "furniture, windows, doors, inner walls, arches, ladders" : "furniture, windows, doors";
            return count;
        }

        // A floating module's own Ladder Hatch or Open Floor (no module below: drawn closed, its aim targets inside the
        // closed shell, out of reach from outside) is not a thing to remove first: it goes with the module, refunded.
        private bool GoesWithModule(FittingController f) =>
            f != null && f.Module == this && Below == null && f.IsFloorPiece;

        // Called when the module turns unfinished after it was finished (the builder starts taking it down): a floating
        // floor fitting is taken away at once and its materials are given back (dropped at the module if they do not fit).
        private void RemoveFloatingFloorFitting()
        {
            foreach (var p in Pieces())
            {
                var f = p.GetComponent<FittingController>();
                if (!GoesWithModule(f))
                    continue;
                var ingredients = TechData.GetIngredients(CraftData.GetTechType(f.gameObject));
                float share = f.IsFinished ? 1f : Mathf.Clamp01(f.Constructable != null ? f.Constructable.constructedAmount : 0f);
                var refund = new List<TechType>();
                if (ingredients != null && GameModeUtils.RequiresIngredients())
                    foreach (var ingredient in ingredients)
                        for (int i = 0; i < Mathf.FloorToInt(ingredient.amount * share); i++)
                            refund.Add(ingredient.techType);
                ModularBaseSystem.Log($"module {Id}: taken down while floating; its {f.Name} {f.Id} goes with it ({(f.IsFinished ? "finished" : $"{share:P0} built")}), " +
                    $"giving back {(refund.Count > 0 ? string.Join(", ", refund.ConvertAll(t => t.ToString()).ToArray()) : "nothing")}");
                Destroy(f.gameObject);
                if (refund.Count > 0 && Player.main != null)
                    Player.main.StartCoroutine(GiveBack(refund, transform.TransformPoint(new Vector3(0f, D.FloorTop + 1.0f, 0f)), Id));
            }
        }

        private static IEnumerator GiveBack(List<TechType> items, Vector3 dropAt, string moduleId)
        {
            int dropped = 0;
            foreach (var type in items)
            {
                var result = new TaskResult<GameObject>();
                yield return CraftData.InstantiateFromPrefabAsync(type, result);
                var go = result.Get();
                var pickupable = go != null ? go.GetComponent<Pickupable>() : null;
                if (pickupable == null)
                {
                    ModularBaseSystem.Warn($"module {moduleId}: could not give back a {type} (no pickupable prefab)");
                    if (go != null)
                        Destroy(go);
                    continue;
                }
                if (Inventory.main != null && Inventory.main.HasRoomFor(type) && Inventory.main.Pickup(pickupable))
                    continue;
                pickupable.Drop(dropAt, Vector3.zero, false);
                dropped++;
            }
            if (dropped > 0)
            {
                ErrorMessage.AddMessage(Language.main != null ? Language.main.Get("InventoryFull") : "Inventory full");
                ModularBaseSystem.Log($"module {moduleId}: inventory full, {dropped} item(s) dropped at the module");
            }
        }

        private string WhyNotRemovable()
        {
            var player = Player.main;
            // the way out of a part with no door: the player may take down the module he is in (it opens to the sea),
            // even with a module stacked on it (when in doubt, the player gets out)
            bool sealedIn = IsFinished && HabitatSystem.PlayerModule == this && !HabitatSystem.ReachesDoor(this);
            if (!sealedIn)
            {
                var top = ModuleOnTop();
                if (top != null)
                    return $"Module {top.Id} stands on this one: remove it first";
                // upper-storey decks: a Base Platform on its roof (it would hang in the water)
                if (PlatformSystem.DeckOnRoof(this) != null)
                    return "A Base Platform lies on this module's roof: remove the platform first";
                if (PlatformSystem.LegsOnRoof(this) != null)
                    return "A Base Platform stands on this module's roof with its legs: remove the platform first";
            }
            if (player != null)
            {
                var pos = player.transform.position;
                if (!sealedIn && (player.currentSub == Sub || Contains(pos, 0.3f)))
                    return "Leave this module before removing it";
                for (int s = 0; s < 4; s++)
                {
                    if (Sides[s] != SideState.Arch)
                        continue;
                    var local = Quaternion.Inverse(D.SideRotation(s)) * transform.InverseTransformPoint(pos);
                    if (Mathf.Abs(local.x) < D.Post && local.z > 1.6f && local.z < 3.4f && local.y > -0.5f && local.y < D.RoofTop)
                        return "Step out of the arch first: its wall would close on you";
                }
            }
            int count = ThingsToRemove(out string what);
            if (count > 0)
                return $"Remove the {count} thing(s) in this module first ({what})";
            // stage 5: a Dock Bay stands against this module and no other
            var bay = DockBayController.LeaningOn(this);
            if (bay != null)
                return $"Dock Bay {bay.Id} stands against this module only: remove the bay first";
            if (player != null && !HabitatSystem.PlayerKeepsAWayOut(this))
                return "Removing this module would leave you with no way out: build a Bubble Door in your part of the habitat first";
            return null;
        }

        // ---------------------------------------------------------------- every frame

        private void Update()
        {
            try
            {
                if (!IsFinished)
                    return;
                HabitatSystem.Tick();
                HabitatLighting.Tick();
                // SubRoot.OnPlayerEntered sets live.invincible = false; SubRoot.OnTakeDamage needs a Cyclops voice
                if (Live != null)
                {
                    Live.invincible = true;
                    if (Live.health < Live.maxHealth)
                        Live.health = Live.maxHealth;
                }
                EnsureSky();
                EnsureClip();
                if (Time.time >= _nextSecond)
                {
                    _nextSecond = Time.time + 1f;
                    EverySecond();
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("module.Update", $"module {Id} Update failed: {ex}");
                _nextSecond = Time.time + 1f;
            }
        }

        private void EverySecond()
        {
            if (Lights != null && Relay != null)
                Lights.SetActive(Relay.GetPowerStatus() != PowerSystem.Status.Offline);
            HabitatLighting.ApplyTo(this);
            if (BuildTarget != null && BuildTarget.activeSelf)
                BuildTarget.SetActive(false);
            if (Shell == null)
                EnsureShell();
            KeepPose();
            Pool?.Attach();
            KeepLayers();
            ScanPieces();
        }

        // Constructable.SetupRenderers puts the renderers of a constructable under a SubRoot (its own included) on the
        // Viewmodel layer; the shell art belongs on Default, as the game's base pieces
        private void KeepLayers()
        {
            int moved = 0;
            if (Model != null)
                foreach (var renderer in Model.GetComponentsInChildren<Renderer>(true))
                    if (renderer.gameObject.layer != LayerID.Default)
                    {
                        renderer.gameObject.layer = LayerID.Default;
                        moved++;
                    }
            if (moved > 0 && !_layerLogged)
            {
                _layerLogged = true;
                ModularBaseSystem.Log($"module {Id}: {moved} renderer(s) were moved to the Viewmodel layer by Constructable.SetupRenderers: back on Default");
            }
            if (Clip != null && Clip.gameObject.layer != LayerID.BaseClipProxy)
                Clip.gameObject.layer = LayerID.BaseClipProxy;
        }

        // ---------------------------------------------------------------- what the habitat decided

        // An entry of a part array, or null. Unity hands a prefab's null array to the instance as an EMPTY one, so a
        // null test is not enough: the length is tested too (fix pass 2 audit, after aa46e4f).
        private static GameObject At(GameObject[] parts, int i) => parts != null && i >= 0 && i < parts.Length ? parts[i] : null;

        private static void Show(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on)
                go.SetActive(on);
        }

        // called by HabitatSystem.Recompute with Sides, CornerPost and the slab states filled in (an unfinished module
        // looks like a lone one: every side solid, every corner a post, both slabs solid)
        public void ApplyLayout()
        {
            bool finished = IsFinished;
            bool floorOpen = finished && FloorState == SlabState.Open, roofOpen = finished && RoofState == SlabState.Open;
            // upper-storey decks: a Base Platform's cap on the roof (no module on top) closes the storey slot as a module
            // on top would: the seals on the walled sides, and on an Open side whose neighbour has no cap of its own
            bool capped = finished && Above == null && PlatformSystem.CapOn(this) != null;
            for (int s = 0; s < 4; s++)
            {
                var state = finished ? Sides[s] : SideState.Solid;
                bool open = state == SideState.Open;
                Show(At(Frames, s), !open);
                Show(At(Solid, s), state == SideState.Solid);
                bool split = At(JointHigh, s) != null;
                Show(At(JointLow, s), open && !floorOpen && (split || !roofOpen));
                if (split)
                    Show(At(JointHigh, s), open && !roofOpen);
                // the cap on the edge of a removed floor, where the neighbour keeps its own
                var n = Neighbour[s];
                bool edge = finished && open && floorOpen && n != null && n.FloorState != SlabState.Open;
                Show(At(Edges, s), edge);
                // kit 3.1: the edge's ends over a four-way stub corner (L at the side's +x end, corner s; R at corner s-1)
                Show(At(EdgeEndL, s), edge && !CornerPost[s]);
                Show(At(EdgeEndR, s), edge && !CornerPost[(s + 3) % 4]);
                // kit detail pass (delivery 2): an Open side's ends whose corner keeps its post get the saddle that
                // closes the reveal between the two paired posts at the floor (skirting) and under the ceiling (the
                // same corner test and turn as the edge ends); not where the slab is open there, up or down (its
                // strips would float over an opened floor or under an opened ceiling)
                Show(At(SaddleL, s), open && CornerPost[s] && SlabsClosedAt(s));
                Show(At(SaddleR, s), open && CornerPost[(s + 3) % 4] && SlabsClosedAt((s + 3) % 4));
                // kit 3.1: a walled side (it has a SideFrame) under a module on top closes the slot between the beams;
                // kit fix pass 3: an Open side too, where the module on top is walled over it (it has no neighbour
                // there: one module stacked on a pair or a square), else the storey void between the joint's top (3.30)
                // and the upper module (3.50) is open to the sea. Lower open + upper open: no seal.
                Show(At(Seals, s), (finished && Above != null && (!open || UpperWalledOver(s)))
                    || (capped && (!open || n == null || PlatformSystem.CapOn(n) == null)));
                Show(At(PlatesOutside, s), state == SideState.Solid || state == SideState.Window || state == SideState.Door);
            }
            // kit last pass: the corners a lined stair's lining stands at (both ends of its outer side): it brings its own
            // sleeve round the post's storey joint there
            var linedCorner = new bool[4];
            if (finished && Above != null && StairsLayout.Lined)
                foreach (var f in Above.FloorFittings)
                {
                    if (f == null || f.Kind != FittingKind.Stairs || !f.IsFinished || f.Side < 0 || f.Module == null)
                        continue;
                    int s = SideToward(f.Module.transform.TransformPoint(D.SideDir[f.Side] * D.Half));
                    linedCorner[s] = linedCorner[(s + 3) % 4] = true;   // corner s (sides s, s + 1) and corner s - 1
                }
            for (int k = 0; k < 4; k++)
            {
                bool post = !finished || CornerPost[k];
                // stage 4: a post standing on the post of the module below is MB_PostUpper (no swelling foot) when the
                // kit has it
                var upper = At(PostsUpper, k);   // an array may arrive empty
                // kit fix pass 3: whenever the corner below shows a cap (its post, or a four-way stub's high half), not
                // only over a full post (the foot on a stub's cap was the "foot vs cap" mismatch, screenshot 02)
                bool onPost = post && upper != null && Below != null && CornerShowsCap(Below, k);
                Show(At(Posts, k), post && !onPost);
                Show(upper, onPost);
                // the post of the module on top standing on this corner's cap (any corner: the two may be turned)
                bool postOnTop = finished && Above != null && Above.IsFinished && UpperCornerIsPost(k);
                // kit 3.1 edge case: a stub corner under an upper POST keeps its high half (a small ledge the post
                // stands on) even where an Open Floor removed the slab, instead of leaving the post hanging
                bool ledge = !post && roofOpen && postOnTop;
                bool split = At(StubHigh, k) != null;
                Show(At(StubLow, k), !post && !floorOpen && (split || !roofOpen || ledge));
                bool high = split && !post && (!roofOpen || ledge);
                if (split)
                    Show(At(StubHigh, k), high);
                // kit 3.1: the collar round the cap where a stacked post stands on it (this corner's post, or its high stub)
                Show(At(Collars, k), postOnTop && (post || high || (!split && !post && !floorOpen)));
                // kit last pass: the sleeve round this corner post's storey joint (3.20 .. 3.80) where the ceiling
                // quarter at the corner is open to the module on top (an Open Floor gallery), so the cap, the collar and
                // the upper post's base are not seen from the room; not where a lined stair's lining has its own
                bool cornerOpenUp = roofOpen || (finished && RoofState == SlabState.Partial && RoofOpenQ[(k + 2) % 4]);
                Show(At(Sleeves, k), finished && CornerPost[k] && Above != null && cornerOpenUp && !linedCorner[k]);
            }
            // the floor and the roof: drawn by the Ladder Hatch (with its opening) while one exists, gone where Open
            // Floors and Stairs open them (per quarter, stage 4); with no module below (left floating) the module draws
            // its own closed floor and the fittings hide their art
            bool floorLadder = finished && FloorFitting != null && Below != null;
            bool roofLadder = finished && RoofFitting != null;
            bool floorPartial = finished && FloorState == SlabState.Partial, roofPartial = finished && RoofState == SlabState.Partial;
            Show(FloorArt, !floorLadder && !floorOpen && !floorPartial);
            // stage 7: a finished Roof Hatch draws the roof with its opening (MB_RoofHatch) in place of MB_Roof
            Show(RoofArt, !roofLadder && !roofOpen && !roofPartial && !(finished && RoofHatchOpen));
            ApplyQuarters(floorPartial, roofPartial, floorOpen);
            PlaceInsidePlate(finished);
            Show(PlateCeiling, !roofOpen);
            PlaceCeilingPlate(roofPartial);
            PlaceLights(roofPartial);
            KeepPose();
            Show(Feet, _onGround && Below == null && !_flatOnDeck);
            if (Shell != null)
                Shell.Rebuild();
            FitClip();
            PlaceSpawn();
        }

        // Stage 4, a partly open floor or roof: the closed quarters' floor and ceiling, and round each open quarter of
        // the floor its cut edges (a cap where the quarter beside it is closed or on a shared side's lip, a trim on a
        // walled side). This module draws the caps and trims of its own floor over both slabs' depth; the module below
        // draws only its ceiling quarters. A wholly open floor gets the full trims on its walled sides.
        private void ApplyQuarters(bool floorPartial, bool roofPartial, bool floorOpen)
        {
            // Kit detail fix 2: a LINED stair's walls get no trim (habitat-solution.md, "Detail fix 2 in short"): the
            // outer lining covers the slab's edge along the whole outer side and the end lining the far end's half,
            // both up to this floor's top, and the top landing (x -0.895 .. 1.10, to the wall) the start end's half,
            // where a trim's top would lie in the landing's top. Per trim half (2q + j, as TrimHalves); a wholly open
            // floor swaps a side's full trim for the half the stairs leave bare.
            var covered = new bool[8];
            var sideCovered = new bool[4];
            if (StairsLayout.Lined)
                foreach (var f in FloorFittings)
                {
                    if (f == null || f.Kind != FittingKind.Stairs || !f.IsFinished || f.Side < 0 || f.StairsDir < 0)
                        continue;
                    var module = f.Module != null ? f.Module.transform : transform;
                    int outer = SideToward(module.TransformPoint(D.SideDir[f.Side] * D.Half));
                    int far = SideToward(module.TransformPoint(D.SideDir[f.StairsDir] * D.Half));
                    int start = SideToward(module.TransformPoint(-D.SideDir[f.StairsDir] * D.Half));
                    for (int q = 0; q < 4; q++)
                    {
                        int a = (q + 3) % 4, b = (q + 2) % 4;
                        if (a != outer && b != outer)
                            continue;   // not one of the stairs' two quadrants (both touch the outer side)
                        for (int j = 0; j < 2; j++)
                        {
                            int s = j == 0 ? a : b;
                            if (s == outer || s == far || s == start)
                                covered[2 * q + j] = sideCovered[s] = true;
                        }
                    }
                }
            for (int q = 0; q < 4; q++)
            {
                Show(At(FloorQuarters, q), floorPartial && !FloorOpenQ[q]);
                Show(At(RoofQuarters, q), roofPartial && !RoofOpenQ[q]);
                bool open = floorPartial && FloorOpenQ[q];
                int sideA = (q + 3) % 4, sideB = (q + 2) % 4;   // the quadrant's outer sides: its frame's -X and -Z
                bool sharedA = Sides[sideA] == SideState.Open || Sides[sideA] == SideState.Arch;
                bool sharedB = Sides[sideB] == SideState.Open || Sides[sideB] == SideState.Arch;
                Show(At(FloorCuts, 4 * q), open && !FloorOpenQ[(q + 3) % 4]);
                Show(At(FloorCuts, 4 * q + 1), open && !FloorOpenQ[(q + 1) % 4]);
                Show(At(FloorCuts, 4 * q + 2), open && sharedA);
                Show(At(FloorCuts, 4 * q + 3), open && sharedB);
                bool restA = floorOpen && Sides[sideA] != SideState.Open && sideCovered[sideA];
                bool restB = floorOpen && Sides[sideB] != SideState.Open && sideCovered[sideB];
                Show(At(TrimHalves, 2 * q), ((open && !sharedA) || restA) && !covered[2 * q]);
                Show(At(TrimHalves, 2 * q + 1), ((open && !sharedB) || restB) && !covered[2 * q + 1]);
            }
            for (int s = 0; s < 4; s++)
                Show(At(OpenTrims, s), floorOpen && Sides[s] != SideState.Open && !sideCovered[s]);
        }

        // The inside plate on a corner column's room face: corner 2 (-X/-Z) unless Stairs stand there (stage 4 fix pass
        // B3: in either storey they close the corner in, under a landing or over the well), else the next post corner
        // that is free of Stairs (3, 1, 0); hidden when none is (the ceiling plate remains).
        private void PlaceInsidePlate(bool finished)
        {
            if (PlateCorner == null)
                return;
            var covered = new bool[4];
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Kind != FittingKind.Stairs || f.Module == null || f.Side < 0)
                    continue;
                if (f.Module != this && f.Module.Below != this)
                    continue;
                int s = SideToward(f.Module.transform.TransformPoint(D.SideDir[f.Side] * D.Half));
                covered[s] = true;              // corner s, between sides s and s + 1
                covered[(s + 3) % 4] = true;    // corner s - 1, between sides s - 1 and s
            }
            int pick = -1;
            foreach (int k in new[] { 2, 3, 1, 0 })
                if (pick < 0 && (!finished ? k == 2 : CornerPost[k] && !covered[k]))
                    pick = k;
            Show(PlateCorner, pick >= 0);
            if (pick < 0)
                return;
            var turn = D.SideRotation((pick + 2) % 4);
            var position = turn * ModulePrefab.InsidePlatePosition;
            if ((PlateCorner.transform.localPosition - position).sqrMagnitude > 0.0001f)
            {
                PlateCorner.transform.localPosition = position;
                PlateCorner.transform.localRotation = turn * ModulePrefab.InsidePlateRotation;
            }
        }

        // the ceiling's control plate stays on a closed ceiling quarter (quadrant 2 unless that one is open)
        private void PlaceCeilingPlate(bool roofPartial)
        {
            if (PlateCeiling == null)
                return;
            int pick = 2;
            if (roofPartial)
                foreach (int q in new[] { 2, 3, 1, 0 })
                    if (!RoofOpenQ[q])
                    {
                        pick = q;
                        break;
                    }
            var turn = D.SideRotation((pick + 2) % 4);
            var position = turn * ModulePrefab.CeilingPlatePosition;
            if ((PlateCeiling.transform.localPosition - position).sqrMagnitude > 0.0001f)
            {
                PlateCeiling.transform.localPosition = position;
                PlateCeiling.transform.localRotation = turn * ModulePrefab.CeilingPlateRotation;
            }
        }

        // Is the floor and the ceiling closed at corner k (the quarter at that corner: quadrant k + 2)?
        private bool SlabsClosedAt(int k)
        {
            int q = (k + 2) % 4;
            if (FloorState == SlabState.Open || RoofState == SlabState.Open)
                return false;
            return !(FloorState == SlabState.Partial && FloorOpenQ[q]) && !(RoofState == SlabState.Partial && RoofOpenQ[q]);
        }

        // The point lamps, one under each of the ceiling's four light fixtures (ModulePrefab.FixturePosition: the kit's
        // fixture empties, else by kit version). Quadrant layout: fixture q is quadrant q's, gone where that roof
        // quarter is open or the Ladder Hatch sits in it. Edge layout (delivery 2): a fixture is whole where the
        // ceiling quarters on both sides of it are closed, and half where only one is (a roof quarter carries the
        // fixture's half on its edge: the lamp then goes under that half); none under an open quarter pair. A lamp with
        // no fixture left is off and the others share the module's light (HabitatLighting.ApplyTo); with none left at
        // all every lamp stays on (a wholly open roof: the tall room's middle height, as before).
        private void PlaceLights(bool roofPartial)
        {
            if (Lights == null)
                return;
            bool hatch = !ModuleParts.FixturesAtEdges && RoofState == SlabState.Hatch && RoofQuadrant >= 0;
            int hatchQuadrant = RoofQuadrant;
            // stage 7: the Roof Hatch's roof is the Ladder Hatch's: no fixture in its quadrant either
            if (!ModuleParts.FixturesAtEdges && RoofHatchOpen)
            {
                hatch = true;
                hatchQuadrant = RoofHatch.Side;
            }
            var on = new bool[4];
            var at = new Vector3[4];
            bool any = false;
            for (int f = 0; f < 4; f++)
            {
                at[f] = ModulePrefab.FixturePosition(f, -1);
                ModulePrefab.FixtureQuadrants(f, out int qa, out int qb);
                bool a = !(roofPartial && RoofOpenQ[qa]) && !(hatch && hatchQuadrant == qa);
                bool b = !(roofPartial && RoofOpenQ[qb]) && !(hatch && hatchQuadrant == qb);
                on[f] = a || b;
                any |= on[f];
                if (a != b)
                    at[f] = ModulePrefab.FixturePosition(f, a ? qa : qb);
            }
            var t = Lights.transform;
            bool changed = false;
            for (int i = 0; i < t.childCount && i < 4; i++)
            {
                var light = t.GetChild(i);
                if ((light.localPosition - at[i]).sqrMagnitude > 0.0001f)
                    light.localPosition = at[i];
                bool show = on[i] || !any;
                if (light.gameObject.activeSelf != show)
                {
                    light.gameObject.SetActive(show);
                    changed = true;
                }
            }
            if (changed)
                HabitatLighting.ApplyTo(this);
        }

        // Is the corner of the module on top that stands over this module's corner k a full post? Found by position,
        // so the two modules may differ by quarter turns.
        private bool UpperCornerIsPost(int k) => CornerIsPost(Above, k);

        // Is the corner of the stacked module "other" (on top or below) over or under this module's corner k a full
        // post? Found by position, so the two modules may differ by quarter turns.
        private bool CornerIsPost(ModuleController other, int k)
        {
            int j = CornerOf(other, k);
            return j >= 0 && other.CornerPost[j];
        }

        // the corner of the stacked module "other" over or under this module's corner k, or -1
        private int CornerOf(ModuleController other, int k)
        {
            if (other == null)
                return -1;
            var world = transform.TransformPoint(D.SideRotation(k) * new Vector3(D.Half, 0f, D.Half));
            var local = other.LocalOf(world);
            for (int j = 0; j < 4; j++)
            {
                var c = D.SideRotation(j) * new Vector3(D.Half, 0f, D.Half);
                if (Mathf.Abs(c.x - local.x) < 0.5f && Mathf.Abs(c.z - local.z) < 0.5f)
                    return j;
            }
            return -1;
        }

        // Does the corner of the module below under this module's corner k show a cap on top? Its post, or a four-way
        // stub's high half (the same puck), as that module's ApplyLayout decides it (any order of the two calls: it is
        // worked out from the states, not read from what is shown).
        private bool CornerShowsCap(ModuleController below, int k)
        {
            int j = CornerOf(below, k);
            return j >= 0 && below.ShowsCap(j);
        }

        private bool ShowsCap(int k)
        {
            bool finished = IsFinished;
            if (!finished || CornerPost[k])
                return true;
            bool roofOpen = RoofState == SlabState.Open, floorOpen = FloorState == SlabState.Open;
            bool ledge = roofOpen && Above != null && Above.IsFinished && UpperCornerIsPost(k);
            if (At(StubHigh, k) != null)
                return !roofOpen || ledge;
            // a one-piece stub (a kit without the halves): its cap goes with the piece
            return !floorOpen && (!roofOpen || ledge);
        }

        // Is the module on top walled over this module's side s (no neighbour on its side above s)? Found by position.
        private bool UpperWalledOver(int s)
        {
            if (Above == null)
                return false;
            int t = Above.SideToward(transform.TransformPoint(D.SideDir[s] * D.Half));
            return Above.Neighbour[t] == null;
        }

        // the module stands on the ground (its feet shown): no module below and something under its feet
        public bool StandsOnGround => IsFinished && _onGround && Below == null;

        // stage 6: the Base Platform under this module's feet (null: none, or the ground is something else)
        public PlatformController Platform { get; private set; }

        // a Bubble Door on side "side" may bring its steps down: the module is on the ground, and when that ground is a
        // platform's deck, the cell in front is a deck at the same height or real ground within the steps' reach
        // Upper-storey decks: a module standing flat on an upper deck takes the same rule (StepsLand knows the deck's
        // level); a stacked module's door has steps only onto an upper deck in front at its floor's level. The steps are
        // the same either way, placed from the door: they drop 0.30 to an upper deck, their bottom tread under it.
        public bool StepsDownOn(int side) => StepsDownOn(side, out _);

        // unknown: the answer depends on ground whose world is not loaded (the feet pending, or nothing at the steps' foot
        // in front of a deck there); it is then true, so every space check counts the steps as there, and
        // PanelController.KeepSteps keeps the steps as they are
        public bool StepsDownOn(int side, out bool unknown)
        {
            unknown = false;
            if (IsFinished && Below == null && _feetPending)
            {
                unknown = true;
                return true;
            }
            if (StandsOnGround)
            {
                if (Platform == null || PlatformSystem.StepsLand(this, side, out unknown))
                    return true;
                if (unknown)
                    return true;
            }
            return IsFinished && Below != null && PlatformSystem.UpperDeckInFront(this, side);
        }

        // CheckFeet found nothing under the module where the world is not loaded yet: asked again every second
        // (KeepPose) until it is, never settled on "no ground" meanwhile
        public bool FeetPending => IsFinished && Below == null && _feetPending;

        // a platform under it was built, changed or removed: its feet are looked at again (KeepPose, within a second)
        public void RecheckFeet() => _feetCheckedAt = Vector3.positiveInfinity;

        // Player.MovePlayerToRespawnPoint puts the player at the sub's RespawnPoint. Stand him on a floor: where this
        // module's floor is open, on the storey below (down through every open floor), and clear of a ladder opening
        // (in the quadrant opposite it) and of the centre node post and the half-line dividers (0.42 m off both axes).
        private void PlaceSpawn()
        {
            if (Spawn == null)
                return;
            // Stage 4 (fix pass B1, fix pass 2 N1): the quarter from the fittings themselves, whatever the slab states say;
            // when no quarter of this floor is free, the storey below, and so on down to the ground; never a quarter
            // that is opened or that Stairs stand on, except when nothing anywhere down the stack is free (then the
            // lowest module's least bad quarter, with a log line)
            const float off = 0.42f;
            var m = this;
            int pick = -1;
            for (int i = 0; i < 8; i++)
            {
                pick = SpawnQuarter(m, false);
                if (pick >= 0 || m.Below == null || !m.Below.IsFinished)
                    break;
                m = m.Below;
            }
            if (pick < 0)
            {
                pick = SpawnQuarter(m, true);
                ModularBaseSystem.WarnLimited("spawn.blocked", $"module {Id}: no free quarter on its floor or on any floor below it (down to module {m.Id}): " +
                    $"the respawn point stands on module {m.Id}'s quarter {pick}");
            }
            var spot = D.HatchCentre(pick) * (off / D.HatchOffset);
            var world = m.transform.TransformPoint(new Vector3(spot.x, D.FloorTop + 1.7f, spot.z));
            if ((Spawn.position - world).sqrMagnitude > 0.0001f)
            {
                Spawn.position = world;
                if (m != this)
                    ModularBaseSystem.Log($"module {Id}: no free quarter on its floor, so its respawn point stands on module {m.Id}'s floor below (quarter {pick})");
            }
        }

        // The quarter of module m's floor to stand on: never one the floor is opened over (Open Floor, Stairs' well, the
        // Ladder Hatch's opening), never one where Stairs or a ladder from this floor up stand (their flights and the
        // closed space under them), best one with a closed ceiling too; -1 when none (anyway: the least bad one, a
        // quarter only opened before one with Stairs on it). PDA Unstuck uses the same point.
        private static int SpawnQuarter(ModuleController m, bool anyway)
        {
            var blocked = new bool[4];
            var stairsOn = new bool[4];
            var roofOpen = new bool[4];
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Module == null || !f.IsFloorPiece)
                    continue;
                if (f.Module == m && m.Below != null)
                {
                    foreach (int q in f.OpenQuarters)
                        blocked[q] = true;
                    if (f.Kind == FittingKind.Ladder && f.Side >= 0)
                        blocked[f.Side] = true;
                }
                if (f.Module.Below == m)
                {
                    var quarters = new List<int>(f.OpenQuarters);
                    if (f.Kind == FittingKind.Ladder && f.Side >= 0)
                        quarters.Add(f.Side);
                    foreach (int q in quarters)
                    {
                        int lq = D.QuadrantOf(m.LocalOf(f.Module.transform.TransformPoint(D.HatchCentre(q))));
                        roofOpen[lq] = true;
                        if (f.Kind != FittingKind.OpenFloor)
                        {
                            blocked[lq] = true;   // the stairs stand there, or the ladder
                            if (f.Kind == FittingKind.Stairs)
                                stairsOn[lq] = true;
                        }
                    }
                }
            }
            foreach (bool roofToo in new[] { true, false })
                foreach (int q in new[] { 2, 3, 1, 0 })
                    if (!blocked[q] && (!roofToo || !roofOpen[q]))
                        return q;
            if (!anyway)
                return -1;
            foreach (int q in new[] { 2, 3, 1, 0 })
                if (!stairsOn[q])
                    return q;
            return 2;
        }

        // L2 (stage 4c log): Nautilus instantiates a mod prefab ACTIVE, at the origin and with no parent
        // (PrefabDatabasePatcher.InstantiatePrefabAsync_Postfix: Object.Instantiate(prefab)). When the load coroutine
        // gives up the frame before ProtobufSerializer.DeserializeIntoGameObject sets the saved parent, pose and id,
        // Start runs out there: LargeWorldEntity.Start logs "Registering stray entity" and throws in
        // RegisterGlobalEntity (the streamer's globalRoot is null while LoadGlobalRootAsync runs), and this Start made
        // the shell and checked the feet at (0, 0, 0). The shell is not a child of the module (it is set only when made),
        // so it is brought to the module's real pose here, and the feet are checked again where the module now stands.
        private void KeepPose()
        {
            if (Shell != null)
            {
                var st = Shell.transform;
                if ((st.position - transform.position).sqrMagnitude > 1e-6f || Quaternion.Angle(st.rotation, transform.rotation) > 0.01f)
                {
                    ModularBaseSystem.Log($"module {Id}: its shell was made at {st.position} (the module started before the save put it in place, at the origin): moved to {transform.position}");
                    st.SetPositionAndRotation(transform.position, transform.rotation);
                    Shell.gameObject.name = $"HabitatShell {Id}";
                }
            }
            if (PoseIsReal && (_feetPending || !(_feetCheckedAt.x < float.PositiveInfinity) || (_feetCheckedAt - transform.position).sqrMagnitude > 1e-4f))
                CheckFeet();
        }

        private void EnsureShell()
        {
            if (Shell != null || !IsFinished || !PoseIsReal)
                return;
            Shell = HabitatShell.Create(this);
            HabitatSystem.MarkDirty();
            Shell.Rebuild(true);
        }

        // how far the inside reaches towards each side: the cell face where the side is shared, else the membrane / skin plane
        public float Reach(int side) => Sides[side] == SideState.Open || Sides[side] == SideState.Arch ? D.Half : D.Membrane;

        public bool Contains(Vector3 world, float margin)
        {
            var local = transform.InverseTransformPoint(world);
            return local.z <= Reach(0) + margin && local.x <= Reach(1) + margin && local.z >= -Reach(2) - margin && local.x >= -Reach(3) - margin
                && local.y >= D.InsideLow - margin && local.y <= D.InsideHigh + margin;
        }

        public Vector3 CellOrigin(int side) => transform.TransformPoint(D.SideDir[side] * D.Cell);

        public Vector3 LocalOf(Vector3 world) => transform.InverseTransformPoint(world);

        // the side of this module that faces a point (in module space, by the larger horizontal coordinate)
        public int SideToward(Vector3 world) => D.SideOf(transform.InverseTransformPoint(world));

        // direct children with a saved identity: furniture, items, panels, fittings
        public List<Transform> Pieces()
        {
            var list = new List<Transform>();
            foreach (Transform child in transform)
                if (child != null && child.GetComponent<UniqueIdentifier>() != null)
                    list.Add(child);
            return list;
        }

        // Furniture: Builder.TryPlace marks a piece "inside" only in a base or the Cyclops (SetIsInside(isBase ||
        // isCyclops)), and it parents to the module the player stands in, which may not be the one the piece stands in
        // (another module of the habitat, or the storey above or below across an Open Floor).
        private void ScanPieces()
        {
            foreach (var piece in Pieces())
            {
                if (piece.GetComponent<PanelController>() != null || piece.GetComponent<FittingController>() != null)
                    continue;
                var constructable = piece.GetComponent<Constructable>();
                bool marked = false;
                if (constructable != null && !constructable.IsInside())
                {
                    constructable.SetIsInside(true);
                    SkyEnvironmentChanged.Send(piece.gameObject, Sub);
                    marked = true;
                }
                // standing in another module of the habitat: move it there, so each module holds what stands in it
                if (Habitat != null && !Contains(piece.position, 0.05f))
                {
                    foreach (var other in Habitat.Modules)
                    {
                        if (other != this && other != null && other.IsFinished && other.Contains(piece.position, 0f))
                        {
                            piece.SetParent(other.transform, true);
                            SkyEnvironmentChanged.Send(piece.gameObject, other.Sub);
                            ModularBaseSystem.Log($"module {Id}: '{piece.name}' stands in module {other.Id}: moved there");
                            break;
                        }
                    }
                }
                if (_knownPieces.Add(piece.gameObject.GetInstanceID()))
                {
                    var relay = SafeFindRelay(piece);
                    ModularBaseSystem.Log($"module {Id}: piece inside: {HabitatDiagnostics.Describe(piece)}; parent '{(piece.parent != null ? piece.parent.name : "none")}', " +
                        $"PowerSource.FindRelay -> {(relay == null ? "NONE" : relay == Relay ? "this module's relay" : "'" + relay.name + "'")}" +
                        (marked ? "; it was not marked inside (Builder.TryPlace: base or Cyclops only): marked now, interior sky sent" : ""));
                }
                else if (marked)
                {
                    ModularBaseSystem.Log($"module {Id}: '{piece.name}' was not marked inside (after a load?): marked, interior sky sent");
                }
            }
        }

        public static PowerRelay SafeFindRelay(Transform piece)
        {
            try
            {
                return PowerSource.FindRelay(piece);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // a module on the ground shows its feet; one standing on another (Below) or over a drop does not
        private void CheckFeet()
        {
            if (Feet == null)
                return;
            bool ground = false, flat = false;
            string what = "nothing within 0.6 m below";
            PlatformController platform = null;
            // a finished deck this module stands on, first (review of f612295: the ray below starts inside an upper
            // deck's box and would find whatever lies under its underside instead): flat on it, its origin on the deck
            // top (an upper deck: no feet), or on its feet on a ground deck
            var deck = PlatformSystem.DeckForModuleAt(transform.position, out bool onTop);
            if (deck != null)
            {
                ground = true;
                flat = onTop;
                platform = deck;
                what = onTop ? $"flat on the upper-storey deck of Base Platform {deck.Id} (no feet)" : $"the deck of Base Platform {deck.Id} {D.GroundLift:0.00} m below";
            }
            else
            {
                var start = transform.position - transform.up * 0.01f;
                var hits = Physics.RaycastAll(start, -transform.up, 0.6f, ~((1 << LayerID.Player) | (1 << LayerID.Trigger)), QueryTriggerInteraction.Ignore);
                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                foreach (var hit in hits)
                {
                    if (hit.collider.GetComponentInParent<ShellPiece>() != null || hit.collider.transform.IsChildOf(transform))
                        continue;
                    ground = true;
                    var piece = hit.collider.GetComponent<PlatformPiece>();
                    if (piece != null)
                        platform = piece.Platform;
                    what = platform != null ? $"the deck of Base Platform {platform.Id} {hit.distance:0.00} m below" : $"'{hit.collider.name}' {hit.distance:0.00} m below";
                    break;
                }
                // nothing found where the world is not loaded (far from the player, or the load): not "no ground". The
                // last real answer at this pose is kept; with none, the feet are pending (no feet, the door steps kept as
                // they are: StepsDownOn) and asked again every second (KeepPose) until the world here is built
                // (a module standing on another needs no ground: never pending)
                if (!ground && Below == null && !PlatformSystem.TerrainBuilt(transform.position, 0.3f, 0.6f))
                {
                    _feetCheckedAt = transform.position;
                    // the answer found before at this pose stands (a recheck asked while the world here is unloaded)
                    if (!_feetPending && (_feetKnownAt - transform.position).sqrMagnitude <= 1e-4f)
                        return;
                    bool wasPending = _feetPending;
                    _feetPending = true;
                    if (!wasPending)
                        _feetPendingSince = Time.time;
                    Platform = null;
                    _onGround = false;
                    _flatOnDeck = false;
                    Feet.SetActive(false);
                    FeetState = "pending: nothing within 0.6 m below yet, and the world here is not loaded (asked again every second)";
                    if (!wasPending)
                        ModularBaseSystem.Log($"module {Id}: its feet wait for the world under it to load (nothing found within 0.6 m below at {transform.position}); no feet and no new door steps meanwhile");
                    PlatformSystem.WarnIfStillWaiting(transform.position, Time.time - _feetPendingSince, $"module {Id}: the world under its feet");
                    return;
                }
            }
            if (_feetPending && Below == null)
                ModularBaseSystem.Log($"module {Id}: the world under it has loaded: {(ground ? "ground: " : "no ground: ") + what}");
            _feetPending = false;
            _feetKnownAt = transform.position;
            Platform = platform;
            _onGround = ground;
            _flatOnDeck = flat;
            _feetCheckedAt = transform.position;
            Feet.SetActive(ground && Below == null && !flat);
            FeetState = (ground ? "ground: " : "no ground: ") + what;
        }

        // ---------------------------------------------------------------- sky

        private void EnsureSky()
        {
            if (SkyState.StartsWith("set"))
                return;
            if (MarmoSkies.main == null)
            {
                SkyState = "waiting: MarmoSkies.main is null";
                return;
            }
            var interior = MarmoSkies.main.GetSky(Skies.BaseInterior);
            if (interior == null)
            {
                SkyState = "waiting: no BaseInterior sky yet";
                return;
            }
            var glass = MarmoSkies.main.GetSky(Skies.BaseGlass);
            // the habitats' own copy of the base-interior sky, dimmed by the room light setting (HabitatLighting)
            var own = HabitatLighting.InteriorSky(interior);
            if (own != null)
                interior = own;
            Sub.interiorSky = interior;
            Sub.glassSky = glass != null ? glass : interior;
            SkyState = $"set: interior '{interior.name}'";
            SetSkyMode(HabitatSystem.PlayerHabitat != null && HabitatSystem.PlayerHabitat == Habitat, true);
            var player = Player.main;
            if (player != null && player.currentSub == Sub)
                SkyEnvironmentChanged.Broadcast(player.gameObject, Sub);
        }

        // The parts are seen from inside or from outside, never both at once: the base-interior sky while the player is
        // in this habitat, the biome's sky otherwise (the game's own base pieces use separate inside and outside meshes).
        public void SetSkyMode(bool interior, bool force = false)
        {
            if (!force && interior == InteriorSkyShown)
                return;
            InteriorSkyShown = interior;
            if (Sky == null)
                return;
            var sky = interior ? Sub.interiorSky : (WaterBiomeManager.main != null ? WaterBiomeManager.main.GetBiomeEnvironment(transform.position) : null);
            if (sky != null)
                Sky.SetCustomSky(sky);
            foreach (var panel in Panels)
                if (panel != null)
                    panel.SetSky(sky);
            foreach (var piece in Pieces())
            {
                var fitting = piece.GetComponent<FittingController>();
                if (fitting != null)
                    fitting.SetSky(sky);
            }
        }

        // ---------------------------------------------------------------- water clip

        private void EnsureClip()
        {
            if (Clip != null)
                return;
            if (_clipMaterial == null)
            {
                if (!_clipSearchStarted)
                {
                    _clipSearchStarted = true;
                    UWE.CoroutineHost.StartCoroutine(FindClipMaterial());
                }
                ClipState = "waiting for the clip material (" + ClipMaterialSource + ")";
                return;
            }
            var go = new GameObject("WaterClip");
            go.SetActive(false);
            go.layer = LayerID.BaseClipProxy;   // the only layer WaterSurface's clip camera draws
            go.transform.SetParent(transform, false);
            var clip = go.AddComponent<WaterClipProxy>();
            clip.shape = WaterClipProxy.Shape.Box;
            clip.immovable = false;             // an immovable clip switches itself off unless it touches the sea surface
            clip.clipMaterial = _clipMaterial;  // its first Update builds the mesh with it; a null material throws
            Clip = clip;
            FitClip();
            go.SetActive(true);
            ClipState = $"made ({ClipMaterialSource})";
        }

        // The inside only: up to the membrane plane at a door, to the cell face where the side is shared (the
        // neighbour's clip begins there: one continuous clip through the joint), and through the slab where it is open.
        private void FitClip()
        {
            if (Clip == null)
                return;
            float zp = Reach(0), xp = Reach(1), zn = Reach(2), xn = Reach(3);
            // a partly open slab: the clip goes through it everywhere (inside the closed quarters' slab it clips nothing
            // that shows), so the open quarters have no unclipped band between the two modules' clips
            bool floorThrough = FloorState == SlabState.Open || FloorState == SlabState.Partial;
            bool roofThrough = RoofState == SlabState.Open || RoofState == SlabState.Partial;
            float y0 = floorThrough ? 0f : D.FloorTop, y1 = roofThrough ? D.RoofTop : D.Ceiling;
            var t = Clip.transform;
            var position = new Vector3((xp - xn) / 2f, (y0 + y1) / 2f, (zp - zn) / 2f);
            var scale = new Vector3(xp + xn, y1 - y0, zp + zn);
            if (t.localPosition != position || t.localScale != scale)
            {
                t.localPosition = position;
                t.localRotation = Quaternion.identity;
                t.localScale = scale;
                Clip.Rebuild();   // the shader takes the scale when the mesh is made
            }
        }

        private void DestroyClip()
        {
            if (Clip != null)
            {
                Destroy(Clip.gameObject);
                Clip = null;
                ClipState = "removed (module unfinished)";
            }
        }

        // the game's own clip material from a loaded WaterClipProxy, else a new one on the clip shader the builder loads
        private static IEnumerator FindClipMaterial()
        {
            ClipMaterialSource = "searching";
            for (int attempt = 0; attempt < 3 && _clipMaterial == null; attempt++)
            {
                foreach (var proxy in Resources.FindObjectsOfTypeAll<WaterClipProxy>())
                {
                    if (proxy != null && proxy.clipMaterial != null && proxy.GetComponentInParent<ModuleController>() == null)
                    {
                        _clipMaterial = new Material(proxy.clipMaterial) { name = "HabitatWaterClip", hideFlags = HideFlags.DontUnloadUnusedAsset };
                        ClipMaterialSource = $"copied from '{proxy.gameObject.name}', shader '{proxy.clipMaterial.shader.name}'";
                        break;
                    }
                }
                if (_clipMaterial != null)
                    break;
                var op = AddressablesUtility.LoadAsync<Shader>("Assets/Waterscape/Clip/WaterClip.shader");
                yield return op;
                if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                {
                    _clipMaterial = new Material(op.Result) { name = "HabitatWaterClip", hideFlags = HideFlags.DontUnloadUnusedAsset };
                    ClipMaterialSource = $"new material on '{op.Result.name}' (Addressables)";
                    break;
                }
                ClipMaterialSource = $"attempt {attempt + 1} found nothing";
                yield return new WaitForSeconds(5f);
            }
            if (_clipMaterial == null)
            {
                ClipMaterialSource = "FAILED: no clip material: near the surface the sea surface shows inside (trying again)";
                ModularBaseSystem.WarnLimited("clip.material", ClipMaterialSource);
            }
            else
                ModularBaseSystem.Log("water clip material: " + ClipMaterialSource);
            _clipSearchStarted = false;   // a later EnsureClip searches again if it is (still, or again) missing
        }

        // ---------------------------------------------------------------- status

        public string PowerLine()
        {
            if (Relay == null)
                return "no relay";
            float max = Relay.GetMaxPower();
            var status = Relay.GetPowerStatus();
            return $"Power {Relay.GetPower():0}/{max:0} ({status})" + (max <= 0f ? ", no generator linked" : "") +
                (status == PowerSystem.Status.Offline ? ", air OFF" : ", air on");
        }

        public string LayoutLine()
        {
            var corners = new string[4];
            for (int k = 0; k < 4; k++)
                corners[k] = $"{k}:{(CornerPost[k] ? "post" : "stub")}";
            string Quarters(bool[] open) => " open quarters " + string.Join("", Enumerable.Range(0, 4).Where(q => open[q]).Select(q => q.ToString()).ToArray());
            return $"corners {string.Join(" ", corners)}; floor {FloorState}{(FloorState == SlabState.Hatch ? " q" + FloorQuadrant : FloorState == SlabState.Partial ? Quarters(FloorOpenQ) : "")}, " +
                $"roof {RoofState}{(RoofState == SlabState.Hatch ? " q" + RoofQuadrant : RoofState == SlabState.Partial ? Quarters(RoofOpenQ) : "")}; below {(Below != null ? Below.Id : "none")}, above {(Above != null ? Above.Id : "none")}; " +
                $"dividers {Dividers.Count} ({ShellDividers.Count} in this shell)";
        }
    }

    // On the module's BuildTarget (a child, live only while the module is unfinished). A module must not be finished
    // around the player when it would give him no way out (no Bubble Door reached through its finished neighbours on
    // the same storey; a stacked module's slab is solid): he would be walled in. Constructable.Construct calls
    // SetState(true) inside the same call in which constructedAmount reaches 1, and there is no hook to refuse that
    // without a patch, so this holds the amount from LateUpdate at a point far below the end: just past the last
    // resource boundary. Construct takes resource k when CeilToInt(amount x count) changes, so any amount above
    // (count - 1) / count has already paid for everything; holding there never takes or returns a resource twice, and
    // the builder's step would have to exceed 1 / count - 0.02 (0.48 for the module's two Titanium) in ONE frame to
    // finish anyway. Only the fastbuild cheat does that; the no-way-out removal valve (WhyNotRemovable) covers it.
    public class BuildGuard : MonoBehaviour
    {
        public ModuleController Module;
        private static readonly HarmonyLib.AccessTools.FieldRef<Constructable, List<TechType>> ResourceMap =
            HarmonyLib.AccessTools.FieldRefAccess<Constructable, List<TechType>>("resourceMap");
        private float Hold
        {
            get
            {
                int count = 2;
                try
                {
                    var map = ResourceMap(Module.Constructable);
                    if (map != null && map.Count > 0)
                        count = map.Count;
                }
                catch (Exception)
                {
                }
                return (count - 1) / (float)count + 0.02f;
            }
        }
        private float _nextMessage;
        private bool _holding;
        private float _lastAmount;

        private void LateUpdate()
        {
            var c = Module != null ? Module.Constructable : null;
            float last = _lastAmount;
            _lastAmount = c != null ? c.constructedAmount : 0f;
            // only while it is being built up (never while it is taken down: no resource is handed back twice)
            float hold0 = c != null ? Hold : 1f;
            if (c == null || c.constructed || c.constructedAmount <= hold0 || (c.constructedAmount <= last && !_holding))
            {
                _holding = false;
                return;
            }
            // stage 4 fix pass B5: a module finished beside a wall that Stairs stand against would open that wall
            bool stairs = BuilderSnap.StairsBehindWalls(Module);
            bool hold = stairs || (Module.PlayerInCell(0.3f) && !Module.WouldHaveAWayOut());
            if (!hold)
            {
                if (_holding)
                    ModularBaseSystem.Log($"module {Module.Id}: no longer held unfinished");
                _holding = false;
                return;
            }
            c.constructedAmount = hold0;
            _lastAmount = c.constructedAmount;
            if (!_holding)
                ModularBaseSystem.Log($"module {Module.Id}: held at {hold0:0.00} of the build: " +
                    (stairs ? "Stairs stand against the wall it would open" : "the player stands in its cell and it would give him no way out"));
            _holding = true;
            if (Time.time >= _nextMessage)
            {
                _nextMessage = Time.time + 4f;
                ErrorMessage.AddMessage(stairs ? "Stairs stand against the wall this module would open: remove them to finish it"
                    : "Step out of the module's space to finish it: it would close you in with no way out");
            }
        }
    }
}
#endif
