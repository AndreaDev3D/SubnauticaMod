#if SN
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using S = AD3D_HabitatSolution.Experiments.TestBoxSettings;

namespace AD3D_HabitatSolution.Experiments
{
    // Runs the test box: entering and leaving through the hatch (E1), the interior sky and the water clip (E1), what is
    // built inside and what the builder decides there (E2), the lights and the air with the box's own power (E3), the
    // refusal to deconstruct while anything is inside, and the diagnostics reports. It patches nothing in the game: it only
    // acts on its own box.
    //
    // Unity note: Constructable.SetState disables every MonoBehaviour on the root while the box is not finished, so
    // Update and Start run only on a finished box; OnConstructedChanged and CanDeconstruct are called either way.
    public class TestBoxController : MonoBehaviour, IConstructable
    {
        public static readonly List<TestBoxController> All = new List<TestBoxController>();

        // set by TestBoxFactory on the prefab (references inside the prefab survive Instantiate)
        public SubRoot Sub;
        public PowerRelay Relay;
        public LiveMixin Live;
        public Constructable Constructable;
        public SkyApplier InsideSky;
        public Transform Structure;
        public GameObject Lights;
        public Transform InsideSpawn;
        public Transform OutsideExit;
        public TestBoxHatch Hatch;
        public string PaneSource;

        public WaterClipProxy Clip { get; private set; }
        public bool PlayerInside { get; private set; }
        public string SkyState { get; private set; } = "not set yet";
        public string ClipState { get; private set; } = "not made yet";

        private static Material _clipMaterial;
        private static bool _clipSearchStarted;
        public static string ClipMaterialSource { get; private set; } = "not searched yet";

        private readonly HashSet<int> _knownPieces = new HashSet<int>();
        private float _nextSecond;
        private float _nextProbe;
        private float _reportAt = -1f;
        private string _reportWhy;
        private string _lastProbe;
        private PowerSystem.Status _lastStatus = (PowerSystem.Status)(-1);
        private int _lastBreathe = -1;
        private float _strayTime;
        private bool _strayWarned;
        private bool _outsideFlagWarned;
        private bool _layerWarned;
        private string _lastRefusal;
        private float _nextRefusalLog;

        public string Id
        {
            get
            {
                var identifier = GetComponent<PrefabIdentifier>();
                return identifier != null ? identifier.Id : "(no id)";
            }
        }

        private void Awake()
        {
            All.Add(this);
        }

        private void Start()
        {
            ModularBaseExperiment.Log($"box {Id} started at {transform.position}, finished {Constructable != null && Constructable.constructed}, " +
                $"loading {WaitScreen.IsWaiting}");
            if (WaitScreen.IsWaiting)
                StartCoroutine(ReportAfterLoad());
        }

        private IEnumerator ReportAfterLoad()
        {
            while (WaitScreen.IsWaiting)
                yield return null;
            yield return new WaitForSeconds(S.LoadReportDelay);
            TestBoxDiagnostics.Report(this, $"{S.LoadReportDelay:0} s after the save loaded");
        }

        private void OnDestroy()
        {
            All.Remove(this);
            try
            {
                var player = Player.main;
                if (player != null && player.currentSub == Sub && Sub != null)
                {
                    ModularBaseExperiment.Warn($"box {Id} destroyed while it was the player's current sub: clearing it");
                    player.SetCurrentSub(null, true);
                }
            }
            catch (Exception ex)
            {
                ModularBaseExperiment.Warn($"OnDestroy: {ex.Message}");
            }
        }

        // SubRoot.OnPlayerEntered calls BroadcastMessage("RestoreEngineState", false, RequireReceiver): without a receiver
        // Unity logs an error every time the player enters. This is the receiver; there is no engine.
        public void RestoreEngineState(bool state)
        {
        }

        // ---------------------------------------------------------------- IConstructable

        public void OnConstructedChanged(bool constructed)
        {
            ModularBaseExperiment.Log($"box {Id}: {(constructed ? "FINISHED" : "unfinished (being built or deconstructed)")}, loading {WaitScreen.IsWaiting}");
            if (constructed)
            {
                if (!WaitScreen.IsWaiting)
                    Schedule("just built", 1f);
            }
            else
            {
                if (Lights != null)
                    Lights.SetActive(false);
                DestroyClip();
            }
        }

        public bool IsDeconstructionObstacle() => true;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            try
            {
                var player = Player.main;
                if (player != null && (player.currentSub == Sub || IsInsideVolume(player.transform.position, 0.3f)))
                {
                    reason = "Leave the test box before deconstructing it";
                }
                else
                {
                    var pieces = Pieces();
                    if (pieces.Count > 0)
                        reason = $"Remove the {pieces.Count} thing(s) built inside the test box first";
                }
            }
            catch (Exception ex)
            {
                reason = "Test box: deconstruction check failed (see log)";
                ModularBaseExperiment.Warn($"CanDeconstruct: {ex}");
            }
            // BuilderTool asks every frame while the builder points at the box: log changes only
            if (reason != _lastRefusal || (reason != null && Time.time >= _nextRefusalLog))
            {
                if (reason != null)
                    ModularBaseExperiment.Log($"box {Id}: deconstruction refused: {reason}");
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
                Tick();
            }
            catch (Exception ex)
            {
                // never let one bad frame spam: log, then wait a second
                ModularBaseExperiment.Warn($"box {Id} Update failed: {ex}");
                _nextSecond = Time.time + 1f;
            }
        }

        private void Tick()
        {
            if (Constructable != null && !Constructable.constructed)
                return;

            // SubRoot.OnPlayerEntered sets live.invincible = false; anything that damages the box would then reach
            // SubRoot.OnTakeDamage, which needs a Cyclops voice manager
            if (Live != null)
            {
                Live.invincible = true;
                if (Live.health < S.Health)
                    Live.health = S.Health;
            }

            EnsureSky();
            EnsureClip();

            var player = Player.main;
            bool inside = player != null && Sub != null && player.currentSub == Sub;
            if (inside != PlayerInside)
            {
                PlayerInside = inside;
                _strayTime = 0f;
                _strayWarned = false;
                _lastProbe = null;
                ModularBaseExperiment.Log($"box {Id}: the player's current sub is {(inside ? "NOW THIS BOX (entered)" : "no longer this box (left)")}; " +
                    $"current sub {Name(player != null ? player.currentSub : null)}, motor {(player != null ? player.motorMode.ToString() : "?")}");
                Schedule(inside ? "entered" : "left", S.EnterReportDelay);
            }

            if (_reportAt >= 0f && Time.time >= _reportAt)
            {
                _reportAt = -1f;
                TestBoxDiagnostics.Report(this, _reportWhy);
            }

            if (Time.time >= _nextSecond)
            {
                _nextSecond = Time.time + 1f;
                EverySecond(player, inside);
            }

            if (inside && Builder.isPlacing && Time.time >= _nextProbe)
            {
                _nextProbe = Time.time + 0.25f;
                ProbeBuilder();
            }
            else if (!Builder.isPlacing)
            {
                _lastProbe = null;
            }
        }

        private void EverySecond(Player player, bool inside)
        {
            // E3: lights follow the box's own power
            var status = Relay != null ? Relay.GetPowerStatus() : PowerSystem.Status.Offline;
            if (Lights != null)
                Lights.SetActive(status != PowerSystem.Status.Offline);
            if (status != _lastStatus)
            {
                ModularBaseExperiment.Log($"box {Id}: power {PowerLine()}");
                _lastStatus = status;
            }
            if (inside && player != null)
            {
                int breathe = player.CanBreathe() ? 1 : 0;
                if (breathe != _lastBreathe)
                    ModularBaseExperiment.Log($"box {Id}: Player.CanBreathe() = {breathe == 1} (power status {status}, oxygen {player.GetOxygenAvailable():0.0})");
                _lastBreathe = breathe;
            }
            else
            {
                _lastBreathe = -1;
            }

            KeepLayers();
            ScanPieces();
            CheckStray(player, inside);
        }

        // Constructable.SetupRenderers moved every renderer of the box to the Viewmodel layer (a constructable with a
        // SubRoot above it, the box's own SubRoot included). Put the shell back on Default and the clip on its own layer.
        private void KeepLayers()
        {
            if (Structure == null)
                return;
            int moved = 0;
            foreach (var renderer in Structure.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.gameObject.layer != LayerID.Default)
                {
                    renderer.gameObject.layer = LayerID.Default;
                    moved++;
                }
            }
            if (moved > 0 && !_layerWarned)
            {
                ModularBaseExperiment.Log($"box {Id}: {moved} shell renderer(s) were on another layer (Constructable.SetupRenderers puts them on Viewmodel); moved back to Default");
                _layerWarned = true;
            }
            if (Clip != null && Clip.gameObject.layer != LayerID.BaseClipProxy)
                Clip.gameObject.layer = LayerID.BaseClipProxy;
        }

        // flagged inside but clearly outside the walls (or the reverse): the game would only notice at 35 m
        private void CheckStray(Player player, bool inside)
        {
            if (player == null)
                return;
            bool inVolume = IsInsideVolume(player.transform.position, S.StrayExitMargin);
            if (inside && !inVolume)
            {
                _strayTime += 1f;
                if (_strayTime >= 2f && !_strayWarned)
                {
                    _strayWarned = true;
                    ModularBaseExperiment.Warn($"box {Id}: the player is flagged inside but stands {LocalOf(player.transform.position)} (box space) outside the walls: " +
                        "clearing the current sub (the game alone would wait until 35 m)");
                    player.SetCurrentSub(null, true);
                }
            }
            else
            {
                _strayTime = 0f;
            }

            bool reallyInside = IsInsideVolume(player.transform.position, -0.1f);
            if (!inside && reallyInside && player.currentSub == null)
            {
                if (!_outsideFlagWarned)
                {
                    _outsideFlagWarned = true;
                    ModularBaseExperiment.Warn($"box {Id}: the player is inside the walls at {LocalOf(player.transform.position)} but the current sub is NONE " +
                        "(he got in without the hatch, or the sub was cleared): he swims in an air-filled room");
                }
            }
            else
            {
                _outsideFlagWarned = false;
            }
        }

        // ---------------------------------------------------------------- sky and water clip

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
                SkyState = "waiting: MarmoSkies has no BaseInterior sky yet";
                return;
            }
            var glass = MarmoSkies.main.GetSky(Skies.BaseGlass);
            Sub.interiorSky = interior;
            Sub.glassSky = glass != null ? glass : interior;
            if (InsideSky != null)
                InsideSky.SetCustomSky(interior);
            SkyState = $"set: interior '{interior.name}', glass '{(glass != null ? glass.name : "none, interior used")}'";
            ModularBaseExperiment.Log($"box {Id}: sky {SkyState}");
            var player = Player.main;
            if (player != null && player.currentSub == Sub)
                SkyEnvironmentChanged.Broadcast(player.gameObject, Sub);
        }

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
            go.transform.localPosition = new Vector3(0f, S.Top / 2f, 0f);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(2f * S.OuterHalf, S.Top, 2f * S.OuterHalf);   // Shape.Box is a unit cube
            var clip = go.AddComponent<WaterClipProxy>();
            clip.shape = WaterClipProxy.Shape.Box;
            clip.immovable = false;             // immovable clips switch themselves off unless they touch the sea surface
            clip.clipMaterial = _clipMaterial;  // its first Update builds the mesh with it; a null material throws
            go.SetActive(true);
            Clip = clip;
            ClipState = $"made ({ClipMaterialSource})";
            ModularBaseExperiment.Log($"box {Id}: water clip {ClipState}, layer {LayerMask.LayerToName(go.layer)}");
        }

        private void DestroyClip()
        {
            if (Clip != null)
            {
                Destroy(Clip.gameObject);
                Clip = null;
                ClipState = "removed (box unfinished)";
            }
        }

        // the game's own clip material from any loaded WaterClipProxy (bases, Cyclops, lifepod); else a new material on
        // the clip shader the builder itself loads ("Assets/Waterscape/Clip/WaterClip.shader", Builder.InitializeAsync)
        private static IEnumerator FindClipMaterial()
        {
            ClipMaterialSource = "searching";
            for (int attempt = 0; attempt < 3 && _clipMaterial == null; attempt++)
            {
                foreach (var proxy in Resources.FindObjectsOfTypeAll<WaterClipProxy>())
                {
                    if (proxy != null && proxy.clipMaterial != null)
                    {
                        _clipMaterial = new Material(proxy.clipMaterial) { name = "TestBoxWaterClip" };
                        ClipMaterialSource = $"copied from the WaterClipProxy of '{proxy.gameObject.name}', shader '{proxy.clipMaterial.shader.name}'";
                        break;
                    }
                }
                if (_clipMaterial != null)
                    break;
                var op = AddressablesUtility.LoadAsync<Shader>("Assets/Waterscape/Clip/WaterClip.shader");
                yield return op;
                if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                {
                    _clipMaterial = new Material(op.Result) { name = "TestBoxWaterClip" };
                    ClipMaterialSource = $"new material on the shader '{op.Result.name}' (Addressables)";
                    break;
                }
                ClipMaterialSource = $"attempt {attempt + 1}: no WaterClipProxy with a material loaded, and the shader did not load";
                yield return new WaitForSeconds(5f);
            }
            if (_clipMaterial == null)
            {
                ClipMaterialSource = "FAILED: no clip material: the sea surface will show inside the box near the surface";
                ModularBaseExperiment.Warn(ClipMaterialSource);
            }
            else
            {
                ModularBaseExperiment.Log("water clip material: " + ClipMaterialSource);
            }
        }

        // ---------------------------------------------------------------- the hatch (E1)

        public void UseHatch(Player player)
        {
            if (player == null)
                return;
            try
            {
                if (Constructable != null && !Constructable.constructed)
                {
                    ErrorMessage.AddMessage("The test box is not finished");
                    return;
                }
                if (player.currentSub == Sub)
                    Leave(player);
                else
                    Enter(player);
            }
            catch (Exception ex)
            {
                ModularBaseExperiment.Warn($"box {Id}: the hatch failed: {ex}");
                ErrorMessage.AddMessage("Test box hatch failed, see the log");
            }
        }

        private void Enter(Player player)
        {
            var before = Name(player.currentSub);
            player.SetPosition(InsideSpawn.position);
            // EnterExitHelper.Enter finds the SubRoot above the hatch (this box) and calls SetCurrentSub(box, forced)
            EnterExitHelper.Enter(Hatch.gameObject, player, false, true);
            try
            {
                MainCameraControl.main.LookAt(transform.TransformPoint(new Vector3(0f, S.FloorTop + 1.5f, -S.InnerHalf)));
            }
            catch (Exception)
            {
            }
            SecureItems();
            ModularBaseExperiment.Log($"box {Id}: HATCH ENTER: put at {InsideSpawn.position}; current sub {before} -> {Name(player.currentSub)}, motor {player.motorMode}");
        }

        private void Leave(Player player)
        {
            Vector3 from = InsideSpawn.position;
            Vector3 exit = OutsideExit.position;
            bool clear = player.playerController.WayToPositionClear(exit, PlayerController.ControllerSize.Swim, gameObject, true, from);
            if (!clear)
            {
                // as UseableDiveHatch: a few random spots round the exit, on the outer side of the hatch
                for (int i = 0; i < 10 && !clear; i++)
                {
                    var offset = UnityEngine.Random.insideUnitSphere * S.ExitSearchRadius;
                    offset.z = Mathf.Abs(offset.z);
                    var candidate = OutsideExit.TransformPoint(offset);
                    if (player.playerController.WayToPositionClear(candidate, PlayerController.ControllerSize.Swim, gameObject, true, from))
                    {
                        exit = candidate;
                        clear = true;
                    }
                }
            }
            if (!clear)
            {
                ModularBaseExperiment.Warn($"box {Id}: HATCH LEAVE refused: no free space outside the hatch (around {OutsideExit.position})");
                ErrorMessage.AddMessage("No room outside the hatch");
                return;
            }
            var before = Name(player.currentSub);
            player.SetPosition(exit);
            EnterExitHelper.Exit(transform, player, false, false);   // SetCurrentSub(null)
            try
            {
                MainCameraControl.main.LookAt(exit + (exit - transform.TransformPoint(new Vector3(0f, S.FloorTop + 1.5f, 0f))).normalized * 5f);
            }
            catch (Exception)
            {
            }
            SecureItems();
            ModularBaseExperiment.Log($"box {Id}: HATCH LEAVE: put at {exit}; current sub {before} -> {Name(player.currentSub)}, motor {player.motorMode}");
        }

        private static void SecureItems()
        {
            try
            {
                Inventory.Get()?.SecureItems(true);
            }
            catch (Exception)
            {
            }
        }

        public string PowerLine()
        {
            if (Relay == null)
                return "no relay";
            float power = Relay.GetPower();
            float max = Relay.GetMaxPower();
            var status = Relay.GetPowerStatus();
            string line = $"Power {power:0}/{max:0} ({status})";
            if (max <= 0f)
                line += ", no generator linked";
            line += status == PowerSystem.Status.Offline ? ", air OFF" : ", air on";
            return line;
        }

        // ---------------------------------------------------------------- what is built inside (E2)

        // the box's own children are Model, Lights, InsideSpawn, OutsideExit, WaterClip and the relay's preview;
        // anything else with an identifier was put here by the game (Builder.TryPlace parents to SubRoot.GetModulesRoot)
        public List<Transform> Pieces()
        {
            var list = new List<Transform>();
            foreach (Transform child in transform)
            {
                if (child == null || child == Structure || (Lights != null && child == Lights.transform) || child == InsideSpawn || child == OutsideExit
                    || (Clip != null && child == Clip.transform))
                    continue;
                if (child.GetComponent<UniqueIdentifier>() != null)
                    list.Add(child);
            }
            return list;
        }

        private void ScanPieces()
        {
            foreach (var piece in Pieces())
            {
                int key = piece.gameObject.GetInstanceID();
                var constructable = piece.GetComponent<Constructable>();
                bool fixedSky = false;
                // Builder.TryPlace marks a piece "inside" only in a base or the Cyclops; SkyApplier then gives it the
                // biome's sky (after a reload too). The box says it is inside and hands it its interior sky.
                if (constructable != null && !constructable.IsInside())
                {
                    constructable.SetIsInside(true);
                    SkyEnvironmentChanged.Send(piece.gameObject, Sub);
                    fixedSky = true;
                }
                if (_knownPieces.Add(key))
                {
                    var relay = SafeFindRelay(piece);
                    ModularBaseExperiment.Log($"box {Id}: piece inside: {TestBoxDiagnostics.Describe(piece)}; parent '{(piece.parent != null ? piece.parent.name : "none")}', " +
                        $"PowerSource.FindRelay -> {(relay == null ? "NONE" : relay == Relay ? "THIS BOX's relay" : "'" + relay.name + "'")}" +
                        (fixedSky ? "; it was NOT marked inside (Builder.TryPlace: base or Cyclops only): marked inside now, interior sky sent" : ""));
                }
                else if (fixedSky)
                {
                    ModularBaseExperiment.Log($"box {Id}: piece '{piece.name}' was not marked inside (after a load?): marked inside, interior sky sent");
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

        // ---------------------------------------------------------------- the builder inside the box (E2)

        private static T BuilderField<T>(string name, T fallback)
        {
            try
            {
                var field = AccessTools.Field(typeof(Builder), name);
                if (field == null)
                    return fallback;
                var value = field.GetValue(null);
                return value is T typed ? typed : fallback;
            }
            catch (Exception)
            {
                return fallback;
            }
        }

        private void ProbeBuilder()
        {
            string piece = Builder.lastTechType.ToString();
            var prefab = BuilderField<GameObject>("prefab", null);
            if (prefab != null)
            {
                var identifier = prefab.GetComponent<TechTag>();
                if (identifier != null)
                    piece = identifier.type.ToString();
            }
            bool can = Builder.canPlace;
            string reason = can ? "" : WhyRefused();
            string line = $"{piece}: {(can ? "CAN be placed" : "REFUSED")}{(can ? "" : " - " + reason)}";
            if (line == _lastProbe)
                return;
            _lastProbe = line;
            var player = Player.main;
            var sub = player != null ? player.GetCurrentSub() : null;
            string flags = $"allowedInSub {BuilderField("allowedInSub", false)}, allowedInBase {BuilderField("allowedInBase", false)}, " +
                $"allowedOnConstructables {BuilderField("allowedOnConstructables", false)}, attachedToBase {BuilderField("attachedToBase", false)}";
            ModularBaseExperiment.Log($"box {Id}: BUILDER inside the box: {line}. Piece flags: {flags}. " +
                $"Once placed it would be parented to '{(sub != null && sub.GetModulesRoot() != null ? sub.GetModulesRoot().name : "nothing")}' " +
                $"and marked inside = {(sub != null && (sub.isBase || sub.isCyclops))} (Builder.TryPlace: isBase || isCyclops)");
        }

        // the first rule of Builder.CheckAsSubModule + CheckSpace that refuses, replicated (read-only)
        private string WhyRefused()
        {
            try
            {
                var aim = MainCamera.camera.transform;
                float maxDistance = BuilderField("placeMaxDistance", 5f);
                var mask = BuilderField("placeLayerMask", (LayerMask)~0);
                if (!Physics.Raycast(aim.position, aim.forward, out var hit, maxDistance, mask.value, QueryTriggerInteraction.Ignore))
                    return $"aim hits nothing within the piece's reach ({maxDistance} m)";
                string target = $"'{hit.collider.name}' (of '{(UWE.Utils.GetEntityRoot(hit.collider.gameObject) ?? hit.collider.gameObject).name}')";
                bool inBase = BuilderField("allowedInBase", false);
                bool inSub = BuilderField("allowedInSub", false);
                bool outside = BuilderField("allowedOutside", false);
                bool underwater = BuilderField("allowedUnderwater", false);
                if (!Constructable.CheckFlags(inBase, inSub, outside, underwater, hit.point))
                    return $"Constructable.CheckFlags: in a sub that is not a base the piece needs allowedInSub (it has {inSub})" +
                        (Player.main.currentWaterPark != null ? ", and the player is in a water park" : "");
                if (hit.collider.gameObject.CompareTag("DenyBuilding"))
                    return $"the surface {target} is tagged DenyBuilding";
                var surface = Builder.GetSurfaceType(hit.normal);
                var allowedSurfaces = BuilderField<List<SurfaceType>>("allowedSurfaceTypes", null);
                if (allowedSurfaces != null && !allowedSurfaces.Contains(surface))
                    return $"surface {surface} of {target} is not one the piece accepts ({string.Join(", ", allowedSurfaces)})";
                float minDistance = BuilderField("placeMinDistance", 0f);
                if ((hit.point - aim.position).magnitude < minDistance)
                    return $"too close (under {minDistance} m)";
                var underConstructable = hit.collider.GetComponentInParent<Constructable>();
                if (!BuilderField("allowedOnConstructables", false) && underConstructable != null)
                    return $"the surface {target} is part of the Constructable '{underConstructable.name}' and the piece is not allowedOnConstructables " +
                        "(the test box itself is a Constructable: vanilla furniture cannot stand on its floor)";
                if (BuilderField("attachedToBase", false) && hit.collider.GetComponentInParent<Base>() == null)
                    return $"the piece must attach to a Base and {target} is not one";
                var bounds = BuilderField<List<OrientedBounds>>("bounds", null);
                if (bounds != null)
                {
                    var obstacles = new List<GameObject>();
                    Builder.CheckSpace(BuilderField("placePosition", hit.point), BuilderField("placeRotation", Quaternion.identity), bounds, mask.value, hit.collider, obstacles);
                    if (obstacles.Count > 0)
                    {
                        var names = new List<string>();
                        foreach (var obstacle in obstacles)
                            names.Add(obstacle != null ? obstacle.name : "null");
                        return $"no room on {target} (Builder.CheckSpace): in the way: {string.Join(", ", names.ToArray())}";
                    }
                }
                return $"aiming at {target} ({surface}): the replicated rules all pass; the refusal comes from the piece's own ghost check or a mount";
            }
            catch (Exception ex)
            {
                return "could not replicate the rules: " + ex.Message;
            }
        }

        // ---------------------------------------------------------------- helpers

        public bool IsInsideVolume(Vector3 world, float margin)
        {
            var local = transform.InverseTransformPoint(world);
            float half = S.InnerHalf + margin;
            return Mathf.Abs(local.x) <= half && Mathf.Abs(local.z) <= half && local.y >= S.FloorTop - margin - 0.3f && local.y <= S.CeilingBottom + margin + 0.5f;
        }

        public Vector3 LocalOf(Vector3 world) => transform.InverseTransformPoint(world);

        private void Schedule(string why, float delay)
        {
            _reportWhy = why;
            _reportAt = Time.time + delay;
        }

        public static string Name(Component c) => c == null ? "none" : $"'{c.gameObject.name}'";
    }
}
#endif
