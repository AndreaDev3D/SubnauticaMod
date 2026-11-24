using FMODUnity;
using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Laboratory's moving and glowing parts. The crafting itself is the game's GhostCrafter (see LaboratoryStation).
    //  - centrifuge lid: open while the menu is open, shut while it works
    //  - rotor: spins up to speed while it works and runs down after
    //  - arm (upper > lower > lens): its working pose while it works, the modelled pose otherwise
    //  - gauge needle: the progress of what is being made
    //  - cupboard door: open while the cupboard is open
    //  - glow: off without power, pulsing while it works
    public class LaboratoryController : MonoBehaviour, ICraftPantry
    {
        public static readonly List<LaboratoryController> All = new List<LaboratoryController>();

        // set on the prefab in LaboratoryStation
        public StorageContainer Cupboard;
        public FMODAsset OpenSound;
        public FMODAsset CloseSound;
        public StudioEventEmitter WorkLoop;

        public string BodyName = "HL_Body";
        public string DoorName = "HL_Door";
        public string LidName = "HL_Lid";
        public string RotorName = "HL_Rotor";
        public string ArmUpperName = "HL_ArmUpper";
        public string ArmLowerName = "HL_ArmLower";
        public string LensName = "HL_Lens";
        public string NeedleName = "HL_Needle";
        public string PadName = "HL_Pad";

        public float DoorAngle = 100f;
        public float LidAngle = 70f;
        public float DoorSpeed = 6f;
        public float RotorTopSpeed = 900f;      // degrees a second
        public float RotorSpinUp = 600f;        // degrees a second, per second
        public float RotorRunDown = 300f;
        public float ArmSeconds = 0.9f;         // rest to working
        public float NeedleSweep = 240f;
        public Color GlassTint = new Color(0.75f, 0.92f, 1f, 0.10f);

        // The arm's working pose, as degrees turned from the modelled (rest) pose about the bench's front-to-back
        // axis, joint by joint. From the model (Laboratory v1, fix pass 1, "arm_work_turns_y_deg"): the lens comes down
        // level over the centrifuge's dome, 80 mm above it, and watches the spin. A turn about the model's +Y in
        // Blender is the same turn about the bench's forward.
        public float ArmUpperAngle = -56.59f;
        public float ArmLowerAngle = 66.91f;
        public float LensAngle = -50.32f;
        // The shoulder and the lens's wrist start first and the elbow follows this much later (as a share of the whole
        // move): turned all together, the lens passes 16 mm from the centrifuge's lid; this way it keeps 78 mm
        // (measured on the model, "arm_shoulder_lead").
        public float ArmShoulderLead = 0.15f;
        // Only the last tenth of the move is inside the space the open lid needs: the lid may be open below this.
        public float LidFreeBelow = 0.85f;
        // The arm waits this long after the lid starts to shut.
        public float ArmWaitsForLid = 0.1f;

        // The gauge faces 40 degrees to the side, so its needle turns about the dial's own outward direction, given
        // here against the bench (x right, y up, z forward). From the model (Laboratory v1).
        public Vector3 NeedleAxis = new Vector3(-0.6428f, 0f, 0.7660f);

        private static readonly AccessTools.FieldRef<GhostCrafter, bool> Opened =
            AccessTools.FieldRefAccess<GhostCrafter, bool>("_opened");

        private GhostCrafter _crafter;
        private CrafterLogic _logic;
        private Constructable _constructable;
        private PowerRelay _relay;
        private HingedDoor _door;
        private LiftingPart _lid;
        private Transform _rotor, _needle, _upper, _lower, _lens;
        private Vector3 _rotorAxis, _needleAxis, _upperAxis, _lowerAxis, _lensAxis;
        private Quaternion _needleRest, _upperRest, _lowerRest, _lensRest;
        private float _rotorSpeed, _armNow, _needleNow, _lidShutFor;
        private GlowControl _glow;
        private bool _wasOpened;
        private readonly List<ItemsContainer> _pantry = new List<ItemsContainer>();

        // Where the Laboratory's own crafting may take ingredients from besides the inventory: its cupboard
        public List<ItemsContainer> Pantry()
        {
            _pantry.Clear();
            if (Cupboard != null && Cupboard.container != null)
                _pantry.Add(Cupboard.container);
            return _pantry;
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        private void Start()
        {
            _crafter = GetComponent<GhostCrafter>();
            _logic = GetComponent<CrafterLogic>();
            _constructable = GetComponent<Constructable>();
            Items.Lab.ChemicalBatches.RegisterIcons();

            var model = PartTools.ModelOf(transform);
            // "outward" and "up" are measured against the Laboratory itself: the model child is turned by the import
            _door = HingedDoor.Find(transform, DoorName, transform.up, DoorAngle);
            var lid = PartTools.Find(model, LidName);
            if (lid != null)
                _lid = new LiftingPart(transform, lid, transform.right, LidAngle);
            _rotor = PartTools.Find(model, RotorName);
            if (_rotor != null)
                _rotorAxis = _rotor.InverseTransformDirection(transform.up);
            _needle = PartTools.Find(model, NeedleName);
            if (_needle != null)
            {
                _needleRest = _needle.localRotation;
                // clockwise as seen from in front of the dial
                _needleAxis = _needle.InverseTransformDirection(transform.TransformDirection(NeedleAxis.normalized));
            }
            _upper = PartTools.Find(model, ArmUpperName);
            _lower = PartTools.Find(model, ArmLowerName);
            _lens = PartTools.Find(model, LensName);
            if (_upper != null && _lower != null && _lens != null)
            {
                _upperRest = _upper.localRotation;
                _lowerRest = _lower.localRotation;
                _lensRest = _lens.localRotation;
                // every joint turns about the bench's front-to-back axis
                _upperAxis = _upper.InverseTransformDirection(transform.forward);
                _lowerAxis = _lower.InverseTransformDirection(transform.forward);
                _lensAxis = _lens.InverseTransformDirection(transform.forward);
            }
            else
                _upper = null;
            if (model != null)
            {
                _glow = new GlowControl(model.gameObject);
                PartTools.TintGlass(model.gameObject, GlassTint);
            }
        }

        private void Update()
        {
            Items.Lab.ChemicalBatches.RegisterIcons();
            var built = _constructable == null || _constructable.constructed;
            if (Cupboard != null)
                Cupboard.enabled = built;

            var opened = built && _crafter != null && Opened(_crafter);
            var working = built && _logic != null && _logic.inProgress;

            if (_door != null) { _door.Open = Cupboard != null && Cupboard.GetOpen(); _door.Update(DoorSpeed); }
            // the lens works right above the centrifuge: the lid stays shut until the arm is most of the way back
            if (_lid != null)
            {
                _lid.Open = opened && !working && (_upper == null || _armNow < LidFreeBelow);
                _lid.Update(DoorSpeed);
                _lidShutFor = _lid.Open ? 0f : _lidShutFor + Time.deltaTime;
            }
            else
                _lidShutFor = ArmWaitsForLid;

            if (opened != _wasOpened)
            {
                _wasOpened = opened;
                var sound = opened ? OpenSound : CloseSound;
                if (sound != null)
                    FMODUWE.PlayOneShot(sound, transform.position);
            }
            if (WorkLoop != null && WorkLoop.IsPlaying() != working)
            {
                if (working) WorkLoop.Play();
                else WorkLoop.Stop();
            }

            var dt = Time.deltaTime;
            if (_rotor != null)
            {
                _rotorSpeed = Mathf.MoveTowards(_rotorSpeed, working ? RotorTopSpeed : 0f, (working ? RotorSpinUp : RotorRunDown) * dt);
                if (_rotorSpeed > 0.01f)
                    _rotor.Rotate(_rotorAxis, _rotorSpeed * dt, Space.Self);
            }

            if (_upper != null)
            {
                _armNow = Mathf.MoveTowards(_armNow, working && _lidShutFor >= ArmWaitsForLid ? 1f : 0f, dt / Mathf.Max(ArmSeconds, 0.1f));
                var lead = Mathf.Clamp(ArmShoulderLead, 0f, 0.9f);
                var first = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_armNow / (1f - lead)));            // shoulder, wrist
                var second = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((_armNow - lead) / (1f - lead)));  // elbow
                _upper.localRotation = _upperRest * Quaternion.AngleAxis(ArmUpperAngle * first, _upperAxis);
                _lower.localRotation = _lowerRest * Quaternion.AngleAxis(ArmLowerAngle * second, _lowerAxis);
                _lens.localRotation = _lensRest * Quaternion.AngleAxis(LensAngle * first, _lensAxis);
            }

            if (_needle != null)
            {
                var target = working ? Mathf.Clamp01(_logic.progress) : 0f;
                _needleNow = Mathf.Lerp(_needleNow, target, 1f - Mathf.Exp(-4f * dt));
                _needle.localRotation = _needleRest * Quaternion.AngleAxis(NeedleSweep * _needleNow, _needleAxis);
            }

            if (_relay == null)
                _relay = GetComponentInParent<PowerRelay>();
            var powered = !PartTools.NeedsPower() || (_relay != null && _relay.IsPowered());
            if (_glow != null)
            {
                if (!powered)
                    _glow.Set(0f);
                else
                    _glow.Set(working ? 1.5f + 0.5f * Mathf.Sin(Time.time * 5f) : 1f, 1f);
            }
        }
    }
}
