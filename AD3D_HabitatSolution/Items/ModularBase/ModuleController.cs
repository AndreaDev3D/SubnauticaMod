#if SN
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // One Habitat Module. Each module is its own SubRoot with its own PowerRelay (see HabitatSystem for why); the
    // habitat it belongs to is worked out by HabitatSystem from the grid and handed to it (Habitat, Neighbour, Panels,
    // Sides). This class keeps the module's own things in step with that: the shell colliders, the visible wall parts,
    // the water clip, the lights, the sky, the power pool, the furniture's "inside" flag, and the rules for removing it.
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
        public GameObject[] Solid;
        public GameObject[] Connection;
        public GameObject Feet;
        public GameObject Lights;
        public GameObject BuildTarget;
        public HabitatPowerPool Pool;

        // set by HabitatSystem.Recompute
        [NonSerialized] public Habitat Habitat;
        [NonSerialized] public readonly ModuleController[] Neighbour = new ModuleController[4];
        [NonSerialized] public readonly PanelController[] Panels = new PanelController[4];
        [NonSerialized] public readonly SideState[] Sides = new SideState[4];

        public HabitatShell Shell { get; private set; }
        public WaterClipProxy Clip { get; private set; }
        public string ClipState { get; private set; } = "not made yet";
        public string SkyState { get; private set; } = "not set yet";
        public bool InteriorSkyShown { get; private set; }
        public string FeetState { get; private set; } = "not checked";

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

        public string Id
        {
            get
            {
                var identifier = GetComponent<PrefabIdentifier>();
                return identifier != null && !string.IsNullOrEmpty(identifier.Id) ? identifier.Id.Substring(0, Math.Min(8, identifier.Id.Length)) : "(no id)";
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

        private void Start()
        {
            FixParent("start");
            EnsureShell();
            CheckFeet();
            Pool?.Attach();
            if (BuildTarget != null)
                BuildTarget.SetActive(false);
            HabitatSystem.MarkDirty();
            ModularBaseSystem.Log($"module {Id} started at {transform.position}, yaw {transform.eulerAngles.y:0}, finished {IsFinished}, loading {WaitScreen.IsWaiting}, feet {FeetState}");
        }

        private void OnDestroy()
        {
            _destroyed = true;
            All.Remove(this);
            if (Shell != null)
                Destroy(Shell.gameObject);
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

        // would this module, once finished, be part of a habitat with a finished Bubble Door (through a finished neighbour)?
        public bool WouldHaveADoor()
        {
            if (Habitat != null && Habitat.FinishedDoors() > 0)
                return true;
            foreach (var n in All)
                if (n != null && n != this && n.IsFinished && n.Habitat != null && n.Habitat.FinishedDoors() > 0 && HabitatSystem.NeighbourSide(this, n) >= 0)
                    return true;
            return false;
        }

        // ---------------------------------------------------------------- IConstructable

        public void OnConstructedChanged(bool constructed)
        {
            ModularBaseSystem.Log($"module {Id}: {(constructed ? "FINISHED" : "unfinished (being built or taken down)")}, loading {WaitScreen.IsWaiting}");
            FixParent(constructed ? "finished" : "placed");
            if (BuildTarget != null)
                BuildTarget.SetActive(!constructed);
            if (constructed)
            {
                EnsureShell();
                Pool?.Attach();
                if (!WaitScreen.IsWaiting)
                    HabitatSystem.OnModuleFinished(this);
            }
            else
            {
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

        private string WhyNotRemovable()
        {
            var player = Player.main;
            // the way out of a habitat with no door: the player may take down the module he is in (it opens to the sea)
            bool noDoor = IsFinished && Habitat != null && Habitat.FinishedDoors() == 0;
            if (player != null)
            {
                var pos = player.transform.position;
                if (!noDoor && (player.currentSub == Sub || Contains(pos, 0.3f)))
                    return "Leave this module before removing it";
                for (int s = 0; s < 4; s++)
                {
                    if (Sides[s] != SideState.Connection)
                        continue;
                    var local = Quaternion.Inverse(D.SideRotation(s)) * transform.InverseTransformPoint(pos);
                    if (Mathf.Abs(local.x) < D.Post && local.z > 1.6f && local.z < 3.4f && local.y > -0.5f && local.y < D.RoofTop)
                        return "Step out of the connection first: its wall would close on you";
                }
            }
            var pieces = Pieces();
            if (pieces.Count > 0)
                return $"Remove the {pieces.Count} thing(s) in this module first (furniture, windows, doors)";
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
            if (BuildTarget != null && BuildTarget.activeSelf)
                BuildTarget.SetActive(false);
            if (Shell == null)
                EnsureShell();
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

        // called by HabitatSystem.Recompute with Sides filled in
        public void ApplySides()
        {
            for (int s = 0; s < 4; s++)
            {
                var state = IsFinished ? Sides[s] : SideState.Solid;
                if (Solid != null && Solid[s] != null)
                    Solid[s].SetActive(state == SideState.Solid);
                if (Connection != null && Connection[s] != null)
                    Connection[s].SetActive(state == SideState.Connection);
                if (Shell != null)
                    Shell.SetSide(s, state);
            }
            FitClip();
        }

        private void EnsureShell()
        {
            if (Shell != null || !IsFinished)
                return;
            Shell = HabitatShell.Create(this);
            ApplySides();
        }

        // how far the inside reaches towards each side: the cell face at a connection, else the membrane / skin plane
        public float Reach(int side) => Sides[side] == SideState.Connection ? D.Half : D.Membrane;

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

        // direct children with a saved identity: furniture, items, panels
        public List<Transform> Pieces()
        {
            var list = new List<Transform>();
            foreach (Transform child in transform)
                if (child != null && child.GetComponent<UniqueIdentifier>() != null)
                    list.Add(child);
            return list;
        }

        // Furniture: Builder.TryPlace marks a piece "inside" only in a base or the Cyclops (SetIsInside(isBase ||
        // isCyclops)), and it parents to the module the player stands in, which may not be the one the piece stands in.
        private void ScanPieces()
        {
            foreach (var piece in Pieces())
            {
                if (piece.GetComponent<PanelController>() != null)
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

        // a module on the ground shows its feet; one standing on another or over a drop does not
        private void CheckFeet()
        {
            if (Feet == null)
                return;
            bool ground = false;
            string what = "nothing within 0.6 m below";
            var start = transform.position - transform.up * 0.01f;
            foreach (var hit in Physics.RaycastAll(start, -transform.up, 0.6f, ~((1 << LayerID.Player) | (1 << LayerID.Trigger)), QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.GetComponentInParent<ShellPiece>() != null || hit.collider.transform.IsChildOf(transform))
                    continue;
                ground = true;
                what = $"'{hit.collider.name}' {hit.distance:0.00} m below";
                break;
            }
            Feet.SetActive(ground);
            FeetState = (ground ? "shown: " : "hidden: ") + what;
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

        // the inside only, up to the membrane plane at a door, to the cell face at a connection
        private void FitClip()
        {
            if (Clip == null)
                return;
            float zp = Reach(0), xp = Reach(1), zn = Reach(2), xn = Reach(3);
            var t = Clip.transform;
            var position = new Vector3((xp - xn) / 2f, (D.FloorTop + D.Ceiling) / 2f, (zp - zn) / 2f);
            var scale = new Vector3(xp + xn, D.Ceiling - D.FloorTop, zp + zn);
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
    }

    // On the module's BuildTarget (a child, live only while the module is unfinished). A module must not be finished
    // around the player when its habitat would have no Bubble Door: he would be walled in. Constructable.Construct
    // calls SetState(true) inside the same call in which constructedAmount reaches 1, and there is no hook to refuse
    // that without a patch, so this holds the amount from LateUpdate at a point far below the end: just past the last
    // resource boundary. Construct takes resource k when CeilToInt(amount x count) changes, so any amount above
    // (count - 1) / count has already paid for everything; holding there never takes or returns a resource twice, and
    // the builder's step would have to exceed 1 / count - 0.02 (0.48 for the module's two Titanium) in ONE frame to
    // finish anyway. Only the fastbuild cheat does that; the no-door removal valve (WhyNotRemovable) covers it.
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
            bool hold = Module.PlayerInCell(0.3f) && !Module.WouldHaveADoor();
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
                ModularBaseSystem.Log($"module {Module.Id}: held at {hold0:0.00} of the build: the player stands in its cell and the habitat it would join has no Bubble Door");
            _holding = true;
            if (Time.time >= _nextMessage)
            {
                _nextMessage = Time.time + 4f;
                ErrorMessage.AddMessage("Step out of the module's space to finish it: it has no Bubble Door yet, so it would close you in");
            }
        }
    }
}
#endif
