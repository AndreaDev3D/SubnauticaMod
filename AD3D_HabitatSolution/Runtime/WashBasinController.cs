using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Wash Basin.
    //  - tap: a sip of water from the base's power (nothing to do with the desalinators): +10 water, 1 energy
    //  - mirror cabinet: a 3 x 3 storage behind the mirror door; its first items stand on the three shelves
    //  - needle: the base's power, as a share of what it can hold
    public class WashBasinController : MonoBehaviour
    {
        public float SipWater = 10f;
        public float SipEnergy = 1f;
        public float PowerReserve = 25f;      // the tap gives nothing while the base holds less than this
        public float TapAngle = 30f;
        public float TapSeconds = 1f;
        public float DoorAngle = 100f;
        public float DoorSpeed = 6f;
        public float NeedleSweep = 240f;
        public float ItemSize = 0.9f;         // the biggest a stored item is shown, as a share of the room between two shelf spots

        public string TapName = "HW_Tap";
        public string MirrorDoorName = "HW_MirrorDoor";
        public string NeedleName = "HW_Needle";
        public string ShelfPrefix = "HW_Shelf";   // HW_Shelf1 .. HW_Shelf3

        // set on the prefab in BathroomSet
        public StorageContainer Cabinet;

        private Constructable _constructable;
        private PowerRelay _relay;
        private HingedDoor _door;
        private LiftingPart _tap;
        private float _tapLeft;
        private Transform _needle;
        private Quaternion _needleRest;
        private Vector3 _needleAxis;
        private float _needleNow;
        private readonly List<Transform> _shelfSpots = new List<Transform>();
        private StoredItemDisplay _display;
        private GlowControl _glow;

        private void Start()
        {
            _constructable = GetComponent<Constructable>();
            var model = PartTools.ModelOf(transform);
            _door = HingedDoor.Find(transform, MirrorDoorName, transform.up, DoorAngle);
            var tap = PartTools.Find(model, TapName);
            if (tap != null)
                _tap = new LiftingPart(transform, tap, transform.right, TapAngle);
            _needle = PartTools.Find(model, NeedleName);
            if (_needle != null)
            {
                _needleRest = _needle.localRotation;
                _needleAxis = _needle.InverseTransformDirection(transform.forward);   // clockwise as seen from the front
            }
            for (var i = 1; i <= 3; i++)
            {
                var spot = PartTools.Find(model, $"{ShelfPrefix}{i}");
                if (spot != null)
                    _shelfSpots.Add(spot);
            }
            if (model != null)
                _glow = new GlowControl(model.gameObject);
        }

        private bool Built => _constructable == null || _constructable.constructed;

        private PowerRelay Relay
        {
            get
            {
                if (_relay == null)
                    _relay = PowerSource.FindRelay(transform);
                return _relay;
            }
        }

        // why the tap gives nothing now, or null when it can
        private string Refusal()
        {
            if (!PartTools.NeedsPower())
                return null;
            var relay = Relay;
            if (relay == null || !relay.IsPowered())
                return "no power";
            if (relay.GetPower() < PowerReserve + SipEnergy)
                return $"base power is too low ({relay.GetPower():0}/{relay.GetMaxPower():0})";
            return null;
        }

        public void HoverTap()
        {
            var why = Refusal();
            HandReticle.main.SetText(HandReticle.TextType.Hand, why == null ? "Drink Water" : $"Drink Water ({why})", false, GameInput.Button.LeftHand);
            HandReticle.main.SetText(HandReticle.TextType.HandSubscript, why == null ? $"+{SipWater:0} water" : string.Empty, false);
            HandReticle.main.SetIcon(HandReticle.IconType.Hand);
        }

        public void Drink()
        {
            if (!Built)
                return;
            var why = Refusal();
            if (why != null)
            {
                ErrorMessage.AddMessage($"The tap gives no water: {why}");
                return;
            }
            var survival = Player.main != null ? Player.main.GetComponent<Survival>() : null;
            if (survival == null)
                return;
            var thirst = 100f - survival.water;
            if (thirst < 1f)
            {
                ErrorMessage.AddMessage("You are not thirsty");
                return;
            }
            if (PartTools.NeedsPower())
                Relay.ModifyPower(-SipEnergy, out _);
            var amount = Mathf.Min(SipWater, thirst);
            survival.water = Mathf.Clamp(survival.water + amount, 0f, 100f);
            survival.onDrink.Trigger(amount);
            _tapLeft = TapSeconds;
#if SN
            try
            {
                // the desalinator's drinking sound (the Filtered Water's own "use" sound)
                FMODUWE.PlayOneShot(TechData.GetSoundUse(TechType.FilteredWater), Player.main.transform.position);
            }
            catch (System.Exception)
            {
                // no sound is not worth an error
            }
#endif
        }

        private void Update()
        {
            var built = Built;
            if (Cabinet != null)
                Cabinet.enabled = built;

            if (_door != null)
            {
                _door.Open = Cabinet != null && Cabinet.GetOpen();
                _door.Update(DoorSpeed);
            }
            if (_tap != null)
            {
                if (_tapLeft > 0f)
                    _tapLeft -= Time.deltaTime;
                _tap.Open = _tapLeft > 0f;
                _tap.Update(10f);
            }

            var relay = Relay;
            var share = !PartTools.NeedsPower() ? 1f
                : relay != null && relay.GetMaxPower() > 0f ? Mathf.Clamp01(relay.GetPower() / relay.GetMaxPower()) : 0f;
            if (_needle != null)
            {
                _needleNow = Mathf.Lerp(_needleNow, built ? share : 0f, 1f - Mathf.Exp(-3f * Time.deltaTime));
                _needle.localRotation = _needleRest * Quaternion.AngleAxis(NeedleSweep * _needleNow, _needleAxis);
            }
            var powered = !PartTools.NeedsPower() || (relay != null && relay.IsPowered());
            _glow?.Set(powered ? 1f : 0f);

            if (_display == null && _shelfSpots.Count > 0 && Cabinet != null && Cabinet.container != null)
                _display = new StoredItemDisplay(Cabinet.container, _shelfSpots.ToArray(), transform) { MaxSizeOfSpacing = ItemSize };
            _display?.Refresh();
        }

        private void OnDestroy()
        {
            _display?.Release();
        }
    }

    // The tap's own hand target: a click on it drinks, anywhere else on the basin does nothing
    public class WashBasinTap : HandTarget, IHandTarget
    {
        public WashBasinController Owner;

        public void OnHandHover(GUIHand hand)
        {
            if (Owner != null)
                Owner.HoverTap();
        }

        public void OnHandClick(GUIHand hand)
        {
            if (Owner != null)
                Owner.Drink();
        }
    }
}
