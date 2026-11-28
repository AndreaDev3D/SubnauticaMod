#if SN
using System;
using System.Collections.Generic;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // A Module Window or Bubble Door. Its slot is never saved: the panel's origin is its module's origin and its turn is
    // the side (BuilderSnap places it so), so the module is the one whose origin it stands on and the side is the
    // panel's yaw relative to the module, in quarter turns.
    //
    // The door's membrane is a look and a blocker, never a push: whether the player is inside is decided by
    // HabitatSystem from his position (inside up to the membrane plane). The MembraneBlocker is a collider in the
    // doorway that everything hits except the player's own colliders (Physics.IgnoreCollision), so fish, items and
    // vehicles stay out while the player swims or walks through.
    public class PanelController : MonoBehaviour, IConstructable
    {
        public static readonly List<PanelController> All = new List<PanelController>();

        // set by PanelPrefab
        public PanelKind Kind;
        public Constructable Constructable;
        public SkyApplier Sky;
        public Transform Membrane;

        [NonSerialized] public ModuleController Module;
        [NonSerialized] public int Side = -1;

        public Collider Blocker { get; private set; }
        public int IgnoredPlayerColliders { get; private set; }
        public GameObject Steps { get; private set; }   // a Bubble Door of a module on the ground: its steps (PanelPrefab.BuildSteps)

        private bool _destroyed;
        private float _nextSecond;
        private string _lastRefusal;
        private float _nextRefusalLog;
        private string _stepsRefusal;
        private readonly List<Material> _membraneMaterials = new List<Material>();
        private float _baseAlpha = -1f;
        private Vector3 _membraneScale = Vector3.one;
        // pilot (MembraneLook): the membrane's renderers, each one's own materials (this door's copies) and the look
        // version they show
        private Renderer[] _membraneRenderers;
        private Material[][] _ownMaterials;
        private int _lookVersion = -1;

        public bool IsFinished => !_destroyed && Constructable != null && Constructable.constructed;

        public string Id
        {
            get
            {
                var identifier = GetComponent<PrefabIdentifier>();
                return identifier != null && !string.IsNullOrEmpty(identifier.Id) ? identifier.Id.Substring(0, Math.Min(8, identifier.Id.Length)) : "(no id)";
            }
        }

        public string Name => Kind == PanelKind.Door ? "Bubble Door" : Kind == PanelKind.DockMembrane ? "Dock Membrane" : "Module Window";

        // stage 5: a Bubble Door or a Dock Membrane, the way in and out in every rule (the side state Door, the crossing,
        // the blocker, the way-out and removal rules); only the Bubble Door has steps
        public bool IsDoorway => Kind == PanelKind.Door || Kind == PanelKind.DockMembrane;

        // the opening in the side frame: half width, bottom and top
        public static void Opening(PanelKind kind, out float halfWidth, out float bottom, out float top)
        {
            switch (kind)
            {
                case PanelKind.DockMembrane: halfWidth = D.DockHalfWidth; bottom = D.DockBottom; top = D.DockTop; break;
                case PanelKind.Window: halfWidth = D.WindowHalfWidth; bottom = D.WindowBottom; top = D.WindowTop; break;
                default: halfWidth = D.DoorHalfWidth; bottom = D.DoorBottom; top = D.DoorTop; break;
            }
        }

        public static Vector3 MembranePivot(PanelKind kind)
        {
            Opening(kind, out _, out float y0, out float y1);
            return new Vector3(0f, (y0 + y1) / 2f, D.Membrane);
        }

        private void Awake()
        {
            All.Add(this);
            HabitatSystem.MarkDirty();
        }

        // Review fix F1: a panel read back from a save is made by Nautilus active, unparented, at the world origin, and its
        // Start can run before the saver gives it its parent and pose. Nothing is resolved or made from the transform
        // until the pose is real (ModularBaseSystem.PoseIsReal); the blocker follows the pose afterwards (KeepBlocker).
        [NonSerialized] private bool _stateSeen;

        public bool PoseIsReal => ModularBaseSystem.PoseIsReal(this, _stateSeen, true);

        // Review of 40a95b7: Start and OnConstructedChanged never let a throw out (Constructable.NotifyConstructedChanged
        // has no catch: it would reach SetState and OnProtoDeserialize, the save loader); Update resolves again
        private void Start()
        {
            try
            {
                if (Membrane != null)
                    _membraneScale = Membrane.localScale;
                if (!PoseIsReal)
                {
                    ModularBaseSystem.Log($"{Name} {Id} started before its saved pose arrived (at {transform.position}, no parent): resolved when it is in place");
                    return;
                }
                Resolve("start");
                if (IsFinished)
                    EnsureBlocker();
                ModularBaseSystem.Log($"{Name} {Id} started at {transform.position}: module {(Module != null ? Module.Id : "NONE")}, side {Side}, finished {IsFinished}");
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"panel.Start.{GetInstanceID()}", $"{Name} {Id} Start failed: {ex}");
            }
        }

        private void OnDestroy()
        {
            _destroyed = true;
            All.Remove(this);
            if (Blocker != null)
                Destroy(Blocker.gameObject);
            if (Steps != null)
                Destroy(Steps);
            foreach (var material in _membraneMaterials)
                if (material != null)
                    Destroy(material);
            HabitatSystem.MarkDirty();
        }

        // Find the module and side from where the panel stands; reparent to the module if needed (a panel placed from
        // outside has no sub to land in; from inside it lands in the module the player stands in, maybe a neighbour).
        public bool Resolve(string when)
        {
            if (!PoseIsReal)
                return false;   // F1: at the origin before the saved pose arrives it could only find a wrong module
            ModuleController found = null;
            float best = 0.1f;
            foreach (var module in ModuleController.All)
            {
                if (module == null)
                    continue;
                float d = Vector3.Distance(module.transform.position, transform.position);
                if (d < best)
                {
                    best = d;
                    found = module;
                }
            }
            if (found == null)
            {
                if (Module != null)
                    ModularBaseSystem.Warn($"{Name} {Id} ({when}): its module is gone");
                Module = null;
                Side = -1;
                return false;
            }
            var relative = Quaternion.Inverse(found.transform.rotation) * transform.rotation;
            int side = ((Mathf.RoundToInt(relative.eulerAngles.y / 90f) % 4) + 4) % 4;
            if (found != Module || side != Side)
            {
                Module = found;
                Side = side;
                HabitatSystem.MarkDirty();
            }
            if (transform.parent != found.transform)
            {
                string from = transform.parent != null ? transform.parent.name : "nothing";
                transform.SetParent(found.transform, true);
                ModularBaseSystem.Log($"{Name} {Id} ({when}): moved from '{from}' under module {found.Id} (side {side}); it is saved with it");
            }
            var constructable = Constructable;
            if (constructable != null && !constructable.IsInside())
                constructable.SetIsInside(true);
            return true;
        }

        // ---------------------------------------------------------------- IConstructable

        public void OnConstructedChanged(bool constructed)
        {
            _stateSeen = true;   // Builder.TryPlace and Constructable.OnProtoDeserialize call SetState after the pose is set
            _lookVersion = -1;   // the builder may have put back the materials it stored: the look is applied again
            try
            {
                ModularBaseSystem.Log($"{Name} {Id}: {(constructed ? "FINISHED" : "unfinished")} (module {(Module != null ? Module.Id : "?")}, side {Side})");
                Resolve(constructed ? "finished" : "placed");
                if (constructed)
                    EnsureBlocker();
                else if (Blocker != null)
                {
                    Destroy(Blocker.gameObject);
                    Blocker = null;
                }
                KeepSteps();
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"panel.OnConstructedChanged.{GetInstanceID()}", $"{Name} {Id} OnConstructedChanged({constructed}) failed: {ex}");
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
                reason = $"{Name}: the removal check failed (see the log)";
                ModularBaseSystem.WarnLimited("panel.CanDeconstruct", $"{Name} {Id} CanDeconstruct: {ex}");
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

        private string WhyNotRemovable()
        {
            if (!IsDoorway || !IsFinished || Module == null)
                return null;
            var player = Player.main;
            if (player == null)
                return null;
            if (InDoorway(player.transform.position))
                return "Step out of the doorway first";
            // from inside: the player's part of the habitat (through open sides, arches and ladders) must still reach
            // another door; when it reached none to begin with, this door is not his way out
            var habitat = Module.Habitat;
            var at = HabitatSystem.PlayerModule;
            if (habitat != null && HabitatSystem.PlayerHabitat == habitat && at != null && HabitatSystem.ReachesDoor(at) && !HabitatSystem.ReachesDoor(at, null, null, this))
                return "This is your only way out of this habitat: build another Bubble Door you can reach first, or remove it from outside";
            return null;
        }

        // the doorway's own volume, a little either side of the wall
        public bool InDoorway(Vector3 world)
        {
            if (Module == null)
                return false;
            var local = Quaternion.Inverse(D.SideRotation(Side)) * Module.transform.InverseTransformPoint(world);
            Opening(Kind, out float hw, out _, out float top);
            return Mathf.Abs(local.x) < hw + 0.3f && local.z > D.WallInner - 0.6f && local.z < D.Half + 0.6f && local.y > -0.5f && local.y < top + 0.3f;
        }

        // the point on the membrane plane at the doorway's middle, in world space
        public Vector3 DoorwayCentre => transform.TransformPoint(MembranePivot(Kind));

        // ---------------------------------------------------------------- the membrane

        private void EnsureBlocker()
        {
            if (!IsDoorway)
                return;
            if (Blocker != null)
            {
                KeepBlocker();
                return;
            }
            // only in place, under its module (F1: never at the origin before the saved pose arrives)
            if (!PoseIsReal || Module == null || transform.parent != Module.transform)
                return;
            // NOT under the panel, so nothing of the panel's (its layer fixes, the builder's aim at its Constructable)
            // touches it: it stays on Default, the layer creatures, items and vehicles collide with, as the HabitatShell.
            // Never saved; made and destroyed here.
            var go = new GameObject($"MembraneBlocker {Id}");
            go.layer = LayerID.Default;
            go.transform.SetPositionAndRotation(BlockerPosition, transform.rotation);
            var box = go.AddComponent<BoxCollider>();
            Opening(Kind, out float hw, out float y0, out float y1);
            box.size = new Vector3(2f * hw, y1 - y0, 0.10f);
            go.AddComponent<MembraneBlockerTag>().Panel = this;
            Blocker = box;
            IgnoredPlayerColliders = 0;
            IgnorePlayer();
            ModularBaseSystem.Log($"{Name} {Id}: membrane blocker made at {go.transform.position} (player motor collider ignores applied: {IgnoredPlayerColliders})");
        }

        private Vector3 BlockerPosition => transform.TransformPoint(MembranePivot(Kind) + new Vector3(0f, 0f, 0.05f));

        // the blocker is not under the panel: it follows the door's pose (checked every second, as the steps)
        private void KeepBlocker()
        {
            if (Blocker == null)
                return;
            var t = Blocker.transform;
            var at = BlockerPosition;
            if ((t.position - at).sqrMagnitude > 1e-6f || Quaternion.Angle(t.rotation, transform.rotation) > 0.01f)
            {
                ModularBaseSystem.Log($"{Name} {Id}: membrane blocker was at {t.position}: moved into the doorway at {at}");
                t.SetPositionAndRotation(at, transform.rotation);
            }
        }

        // A finished Bubble Door of a module standing on the ground (no module below, something under its feet: the
        // feet check) has steps down to the sea floor; any other door has none. Checked when the door is finished or
        // taken down and every second (the module's feet are checked again when it moves, ModuleController.KeepPose).
        // The steps follow the door's pose; on land the player walks up their ramp onto the threshold (floor level) and
        // through the membrane as on any floor, under water he swims over them: the crossing is decided from his
        // position at the membrane plane (HabitatSystem), which the steps, all outside it, never change.
        public void KeepSteps()
        {
            // stage 6: on a Base Platform, only where the cell in front is a deck at that height or ground within reach
            bool unknown = false;
            bool show = Kind == PanelKind.Door && IsFinished && PoseIsReal && Module != null && Module.StepsDownOn(Side, out unknown);
            // the ground they depend on is not loaded (the module's feet pending, or the foot in front of a deck): the
            // steps stay as they are, neither made nor taken away, until it is
            if (show && unknown)
            {
                if (Steps != null && ((Steps.transform.position - transform.position).sqrMagnitude > 1e-6f || Quaternion.Angle(Steps.transform.rotation, transform.rotation) > 0.01f))
                    Steps.transform.SetPositionAndRotation(transform.position, transform.rotation);
                return;
            }
            if (!show)
            {
                if (Steps != null)
                {
                    Destroy(Steps);
                    Steps = null;
                    ModularBaseSystem.Log($"{Name} {Id}: steps removed (module {(Module != null ? Module.Id : "none")}{(Module != null && Module.Below != null ? " stands on another" : Module != null && !Module.StandsOnGround ? " is not on the ground" : Module != null && Module.Platform != null ? $" stands on Base Platform {Module.Platform.Id} and nothing is in front at the steps' foot" : "")})");
                }
                return;
            }
            if (Steps == null)
            {
                // review fix F4: the door may have been placed before its module was "on the ground" (unfinished, feet
                // not checked yet), so the builder's space check never ran for these steps; and a vehicle may stand
                // there since. Checked again here: in the way, no steps (tried again every second), and the reason logged
                string blocked = BuilderSnap.StepsBlocked(Module, Side);
                if (blocked != null)
                {
                    if (blocked != _stepsRefusal)
                        ModularBaseSystem.Warn($"{Name} {Id}: no steps down to the ground: {blocked} stands where they go (module {Module.Id} side {Side}); they are made once it is gone");
                    _stepsRefusal = blocked;
                    return;
                }
                _stepsRefusal = null;
                Steps = PanelPrefab.BuildSteps($"BubbleDoorSteps {Id}");
                Steps.AddComponent<DoorStepsTag>().Panel = this;
                Steps.transform.SetPositionAndRotation(transform.position, transform.rotation);
                Steps.SetActive(true);
                ModularBaseSystem.Log($"{Name} {Id}: steps down to the ground made (module {Module.Id} side {Side}; {(ModuleParts.HasArt(ModuleParts.DoorSteps) ? "kit art" : "plain boxes")}; ramp {PanelPrefab.StepsLayout.SlopeDegrees:0.0} degrees)");
            }
            else if ((Steps.transform.position - transform.position).sqrMagnitude > 1e-6f || Quaternion.Angle(Steps.transform.rotation, transform.rotation) > 0.01f)
                Steps.transform.SetPositionAndRotation(transform.position, transform.rotation);
        }

        // The player collides through his two motor colliders only, the walk motor's CharacterController and the swim
        // motor's capsule (PlayerController.IgnoreCollisions, as the game's DiveReelNode uses, covers exactly these two).
        // The motors switch them with collider.enabled, and IgnoreCollision fails (with an error) on a disabled
        // collider. PlayerController.HandleControllerState can switch a collider off and on again inside one call (at
        // the FixedUpdate after an IN crossing, when underWater goes false), which no "was it off?" check would see, and
        // a disabled collider may lose its ignored pairs. So the pair is simply applied again, for each motor collider
        // that is enabled, every Update and every FixedUpdate (MembraneBlockerTag, early in the frame) and right after
        // every crossing. Two cheap calls per door.
        public void IgnorePlayer()
        {
            var controller = Player.main != null ? Player.main.playerController : null;
            if (Blocker == null || controller == null)
                return;
            Ignore(controller.groundController);
            Ignore(controller.underWaterController);
        }

        private void Ignore(PlayerMotor motor)
        {
            var collider = motor != null ? motor.GetCollider() : null;
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
                return;
            Physics.IgnoreCollision(Blocker, collider, true);
            if (IgnoredPlayerColliders < int.MaxValue)
                IgnoredPlayerColliders++;
        }

        public static void RefreshPlayerIgnores()
        {
            foreach (var panel in All)
                if (panel != null && panel.Blocker != null)
                    panel.IgnorePlayer();
        }

        private void Update()
        {
            try
            {
                if (!IsFinished)
                    return;
                if (IsDoorway)
                {
                    Pulse();   // (the membrane's player ignores run on the blocker: MembraneBlockerTag)
                    KeepLook();
                }
                if (Time.time >= _nextSecond)
                {
                    _nextSecond = Time.time + 1f;
                    if (IsDoorway && _membraneRenderers != null && _lookVersion == MembraneLook.Version && !MembraneLook.Matches(_membraneRenderers, _ownMaterials))
                    {
                        ModularBaseSystem.WarnLimited("panel.look.reset", $"{Name} {Id}: its membrane's materials were changed from outside: the look '{MembraneLook.LookName(MembraneLook.Chosen)}' is applied again");
                        _lookVersion = -1;
                    }
                    if (!PoseIsReal)
                        return;
                    if (Module == null || transform.parent != Module.transform)
                        Resolve("check");
                    EnsureBlocker();
                    KeepSteps();
                    KeepLayers();
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("panel.Update", $"{Name} {Id} Update failed: {ex}");
                _nextSecond = Time.time + 1f;
            }
        }

        // Constructable.SetupRenderers (at SetState) puts renderers under a SubRoot on the Viewmodel layer; the wall
        // art belongs on Default, as the module's own (ModuleController.KeepLayers)
        private void KeepLayers()
        {
            var model = Constructable != null && Constructable.model != null ? Constructable.model.transform : null;
            if (model == null)
                return;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
                if (renderer.gameObject.layer != LayerID.Default)
                    renderer.gameObject.layer = LayerID.Default;
        }

        // a slow breath: the dome bulges a little more and less (its depth out of the membrane plane times 1 +- MembranePulse;
        // the Dock Bay keeps a parked vehicle clear of the deepest, DockBayController.BackLimit), and its colour comes and
        // goes a little
        public const float MembranePulse = 0.35f;

        // the membrane's renderers and this door's own copies of their materials, once (the first finished frame)
        private bool CollectMembrane()
        {
            if (_membraneRenderers != null)
                return true;
            if (Membrane == null)
                return false;
            _membraneRenderers = Membrane.GetComponentsInChildren<Renderer>(true);
            _ownMaterials = new Material[_membraneRenderers.Length][];
            for (int i = 0; i < _membraneRenderers.Length; i++)
            {
                var materials = _membraneRenderers[i].materials;   // this door's own copies
                _ownMaterials[i] = materials;
                foreach (var material in materials)
                {
                    if (material == null)
                        continue;
                    _membraneMaterials.Add(material);
                    if (_baseAlpha < 0f && material.HasProperty("_Color"))
                        _baseAlpha = material.color.a;
                }
            }
            if (_baseAlpha < 0f)
                _baseAlpha = 0f;
            return true;
        }

        // pilot: the look chosen in the options (MembraneLook), applied when it changed; MembraneLook.Tick once a frame
        private void KeepLook()
        {
            try
            {
                MembraneLook.Tick();
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("membrane.look.tick", "membrane look: Tick failed: " + ex);
            }
            if (_lookVersion == MembraneLook.Version || !CollectMembrane())
                return;
            _lookVersion = MembraneLook.Version;
            MembraneLook.Apply(_membraneRenderers, _ownMaterials);
        }

        private void Pulse()
        {
            if (!CollectMembrane())
                return;
            float wave = Mathf.Sin(Time.time * 2f * Mathf.PI / 4f);   // one breath in 4 s
            Membrane.localScale = new Vector3(_membraneScale.x, _membraneScale.y, _membraneScale.z * (1f + MembranePulse * wave));
            // the colour's breath is on the door's own material: not while a borrowed look is shown
            if (_baseAlpha > 0f && MembraneLook.ShowsOwn)
                foreach (var material in _membraneMaterials)
                    if (material != null && material.HasProperty("_Color"))
                    {
                        var c = material.color;
                        c.a = _baseAlpha * (1f + 0.25f * wave);
                        material.color = c;
                    }
        }

        public void SetSky(mset.Sky sky)
        {
            if (Sky != null && sky != null)
                Sky.SetCustomSky(sky);
        }
    }

    // On a door's membrane blocker (which is not under the panel): which door it belongs to; it keeps the player's
    // motor colliders ignored, early in every Update and FixedUpdate (before the motors move: negative execution
    // order). An IObstacle, so that a vanilla base piece finishing over the doorway does not destroy it
    // (ConstructableBase.SetState(true) destroys overlapping roots for which Builder.CanDestroyObject is true).
    [DefaultExecutionOrder(-10000)]
    public class MembraneBlockerTag : MonoBehaviour, IObstacle
    {
        public PanelController Panel;

        private void Update()
        {
            if (Panel != null)
                Panel.IgnorePlayer();
        }

        private void FixedUpdate()
        {
            if (Panel != null)
                Panel.IgnorePlayer();
        }

        public bool IsDeconstructionObstacle() => false;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            return true;
        }
    }

    // On a Bubble Door's steps (not under the door): which door they belong to. An IObstacle for the same reason as
    // the membrane blocker: a vanilla base piece finishing over them must not destroy them.
    public class DoorStepsTag : MonoBehaviour, IObstacle
    {
        public PanelController Panel;

        public bool IsDeconstructionObstacle() => false;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            return true;
        }
    }
}
#endif
