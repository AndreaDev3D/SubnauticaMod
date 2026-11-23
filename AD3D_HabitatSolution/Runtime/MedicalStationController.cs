using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Medical Station. A hand on its scanner pad heals the player on the base's power, while the scan arm swings
    // its ring lamp out over them; and on power it makes First Aid Kits into the four-kit locker behind its glass
    // door, like the game's medical cabinet but faster and with room for four.
    public class MedicalStationController : MonoBehaviour
    {
        // set per prefab in Plugin.cs
        public float KitSeconds = 480f;         // one kit; the game's medical cabinet takes 600 and holds one
        public float KitPowerPerSecond = 0.1f;  // while a kit is being made
        public float HealPerSecond = 20f;       // health points
        public float EnergyPerHealth = 0.25f;   // a full heal from near death costs about 25 energy
        public float PowerReserve = 25f;        // it stops below this much base energy, and restarts above twice it
        public float HealReach = 2.6f;          // healing stops when the player walks further away than this
        public float TickSeconds = 1f;
        public float DoorAngle = 100f;
        public float DoorSpeed = 6f;
        public float ArmSeconds = 1.1f;         // folded to working
        public float NeedleSweep = 240f;
        public float KitSize = 0.9f;            // the biggest a kit is shown, as a share of the room between two cradles

        // The arm's working pose, as degrees turned from the folded pose about the machine's left-to-right axis
        // (the same numbers as the model's Blender X rotations): from the model's report.
        public float ArmUpperAngle = 169.121f;
        public float ArmLowerAngle = -124.008f;
        public float LampAngle = -10.113f;
        // The shoulder's turntable: how far it turns the arm toward the middle of the machine, where the player
        // stands (degrees about the vertical; the side is worked out at start). 0 or no turntable in the model: none.
        public float ArmYawAngle = 44.087f;

        public string DoorName = "HM_Door";
        public string KitPrefix = "HM_Kit";     // HM_Kit1 .. HM_Kit4: where the stored kits stand
        public string PadName = "HM_Pad";
        public string ArmBaseName = "HM_ArmBase";   // optional
        public string ArmUpperName = "HM_ArmUpper";
        public string ArmLowerName = "HM_ArmLower";
        public string LampName = "HM_Lamp";
        public string NeedleName = "HM_Needle";

        // set on the prefab in MedicalStation
        public StorageContainer Store;

        public bool Powered { get; private set; } = true;
        public bool LowPower { get; private set; }   // the base is nearly empty: no healing either
        public bool Resting { get; private set; }    // the base holds less than half: no kits are made
        public bool Healing { get; private set; }
        public float Progress { get; private set; }   // of the kit being made, 0..1

        private PrefabIdentifier _identifier;
        private Constructable _constructable;
        private PowerRelay _relay;
        private GameObject _kitPrefab;
        private HingedDoor _door;
        private GlowControl _glow;
        private Transform _needle, _base, _upper, _lower, _lamp;
        private Quaternion _needleRest, _baseRest, _upperRest, _lowerRest, _lampRest;
        private Vector3 _needleAxis, _baseAxis, _upperAxis, _lowerAxis, _lampAxis;
        private float _yaw;
        private float _needleNow, _armNow;
        private readonly List<Transform> _kitSpots = new List<Transform>();
        private StoredItemDisplay _display;
        private float _sinceTick;
        private bool _hooked;

        private IEnumerator Start()
        {
            _identifier = GetComponent<PrefabIdentifier>();
            _constructable = GetComponent<Constructable>();
            for (var i = 1; i <= 8; i++)
            {
                var spot = FindPart($"{KitPrefix}{i}");
                if (spot == null)
                    break;
                _kitSpots.Add(spot);
            }
            _needle = FindPart(NeedleName);
            if (_needle != null)
            {
                _needleRest = _needle.localRotation;
                _needleAxis = _needle.InverseTransformDirection(transform.forward);   // clockwise as seen from the front
            }
            _upper = FindPart(ArmUpperName);
            _lower = FindPart(ArmLowerName);
            _lamp = FindPart(LampName);
            if (_upper != null && _lower != null && _lamp != null)
            {
                _upperRest = _upper.localRotation;
                _lowerRest = _lower.localRotation;
                _lampRest = _lamp.localRotation;
                // every joint turns about the machine's left-to-right axis: the arm swings out toward the front
                _upperAxis = _upper.InverseTransformDirection(transform.right);
                _lowerAxis = _lower.InverseTransformDirection(transform.right);
                _lampAxis = _lamp.InverseTransformDirection(transform.right);

                _base = FindPart(ArmBaseName);
                if (_base != null && !Mathf.Approximately(ArmYawAngle, 0f))
                {
                    _baseRest = _base.localRotation;
                    _baseAxis = _base.InverseTransformDirection(transform.up);
                    // whichever way brings the lamp nearer the machine's middle
                    var angle = Mathf.Abs(ArmYawAngle);
                    _base.localRotation = _baseRest * Quaternion.AngleAxis(angle, _baseAxis);
                    var one = Mathf.Abs(transform.InverseTransformPoint(_lamp.position).x);
                    _base.localRotation = _baseRest * Quaternion.AngleAxis(-angle, _baseAxis);
                    var other = Mathf.Abs(transform.InverseTransformPoint(_lamp.position).x);
                    _base.localRotation = _baseRest;
                    _yaw = one <= other ? angle : -angle;
                }
                else
                    _base = null;
            }
            else
                _upper = null;
            _door = HingedDoor.Find(transform, DoorName, transform.up, DoorAngle);
            if (transform.childCount > 0)
                _glow = new GlowControl(transform.GetChild(0).gameObject);

            var id = Id();
            if (id != null && Plugin.ModData.MedicalProgress.TryGetValue(id, out var saved))
                Progress = Mathf.Clamp01(saved);

            var task = CraftData.GetPrefabForTechTypeAsync(TechType.FirstAidKit, false);
            yield return task;
            _kitPrefab = task.GetResult();
        }

        // Only in the model itself (the first child): while a piece is being built the game adds a temporary copy of
        // the model under the same root, with parts of the same names.
        private Transform FindPart(string partName)
        {
            if (transform.childCount == 0)
                return null;
            foreach (var part in transform.GetChild(0).GetComponentsInChildren<Transform>(true))
                if (part.name == partName)
                    return part;
            return null;
        }

        private void Update()
        {
            var built = _constructable == null || _constructable.constructed;
            if (Store != null)
            {
                Store.enabled = built;
                if (!_hooked && Store.container != null)
                {
                    _hooked = true;
                    Store.container.isAllowedToAdd += IsKit;
                }
            }
            if (built)
            {
                _sinceTick += Time.deltaTime;
                if (_sinceTick >= TickSeconds)
                {
                    var seconds = _sinceTick;
                    _sinceTick = 0f;
                    Tick(seconds);
                }
                if (Healing)
                    HealStep(Time.deltaTime);
            }
            else
                Healing = false;
            Show();
        }

        // only first aid kits go in the locker
        private static bool IsKit(Pickupable pickupable, bool verbose)
        {
            return pickupable != null && pickupable.GetTechType() == TechType.FirstAidKit;
        }

        private bool StoreHasRoom => Store != null && Store.container != null && Store.container.HasRoomFor(1, 1);

        private static bool NeedsPower()
        {
#if SN
            return GameModeUtils.RequiresPower();
#else
            return GameModeManager.GetOption<bool>(GameOption.TechnologyRequiresPower);
#endif
        }

        private void Tick(float seconds)
        {
            if (_relay == null)
                _relay = PowerSource.FindRelay(transform);
            var needsPower = NeedsPower();
            Powered = !needsPower || (_relay != null && _relay.IsPowered());

            // It never takes a base's last energy (see the water desalinator): below the reserve it rests.
            var available = _relay != null ? _relay.GetPower() : 0f;
            if (!needsPower)
                LowPower = false;
            else if (LowPower)
                LowPower = available < PowerReserve * 2f;
            else
                LowPower = available < PowerReserve;

            // background work only uses the base's surplus (see PowerRule)
            Resting = needsPower && PowerRule.Resting(_relay, Resting, PowerReserve);
            if (Store != null)
                Store.hoverText = !Powered ? "Open Kit Locker (no power: no kits are made)"
                    : Resting ? $"Open Kit Locker ({PowerRule.Why(_relay)}: no kits are made)"
                    : "Open Kit Locker";
            if (Powered && !Resting && StoreHasRoom && _kitPrefab != null)
            {
                if (needsPower && _relay != null)
                    _relay.ModifyPower(-KitPowerPerSecond * seconds, out _);
                Progress += seconds / Mathf.Max(KitSeconds, 1f);
                if (Progress >= 1f && MakeKit())
                    Progress = 0f;
                Progress = Mathf.Min(Progress, 1f);
            }

            var id = Id();
            if (id != null)
                Plugin.ModData.MedicalProgress[id] = Progress;
        }

        // one First Aid Kit into the locker, the way the desalinator bottles water
        private bool MakeKit()
        {
            if (_kitPrefab == null || !StoreHasRoom)
                return false;
            var pickupable = Instantiate(_kitPrefab).GetComponent<Pickupable>();
            if (pickupable == null)
                return false;
            pickupable.Pickup(false);
            Store.container.UnsafeAdd(new InventoryItem(pickupable));
            return true;
        }

        // ---- the scanner pad ----

        public void HoverPad()
        {
            var live = Player.main != null ? Player.main.liveMixin : null;
            var text = !Powered ? "Heal (no power)"
                : LowPower ? "Heal (base power is low)"
                : Healing ? "Healing..."
                : "Heal";
            HandReticle.main.SetText(HandReticle.TextType.Hand, text, false, GameInput.Button.LeftHand);
            if (live != null)
                HandReticle.main.SetText(HandReticle.TextType.HandSubscript, $"Health: {live.health:0}/{live.maxHealth:0}", false);
            HandReticle.main.SetIcon(HandReticle.IconType.Hand);
        }

        public void PressPad()
        {
            var live = Player.main != null ? Player.main.liveMixin : null;
            if (live == null || Healing)
                return;
            if (!Powered)
            {
                ErrorMessage.AddMessage("The Medical Station has no power");
                return;
            }
            if (LowPower)
            {
                ErrorMessage.AddMessage("Base power is too low to heal");
                return;
            }
            if (live.health >= live.maxHealth - 0.5f)
            {
                ErrorMessage.AddMessage("You are in good health");
                return;
            }
            Healing = true;
#if SN
            try
            {
                FMODUWE.PlayOneShot(TechData.GetSoundUse(TechType.FirstAidKit), Player.main.transform.position);
            }
            catch (System.Exception)
            {
                // no sound is not worth an error
            }
#endif
        }

        private void HealStep(float seconds)
        {
            var player = Player.main;
            var live = player != null ? player.liveMixin : null;
            if (live == null || !Powered || LowPower
                || (player.transform.position - transform.position).magnitude > HealReach * Mathf.Max(1f, transform.lossyScale.y))
            {
                Healing = false;
                return;
            }
            if (_armNow < 0.95f)
                return;   // the lamp is still on its way out

            var missing = live.maxHealth - live.health;
            var amount = Mathf.Min(HealPerSecond * seconds, missing);
            if (amount > 0f)
            {
                if (NeedsPower() && _relay != null)
                {
                    _relay.ModifyPower(-amount * EnergyPerHealth, out var taken);
                    if (taken > -0.0001f && amount * EnergyPerHealth > 0.001f)
                    {
                        Healing = false;   // the base had nothing to give
                        return;
                    }
                }
                live.AddHealth(amount);
            }
            if (live.health >= live.maxHealth - 0.01f)
                Healing = false;
        }

        // ---- what is seen ----

        private void Show()
        {
            var lit = Powered && !LowPower;
            // the pad and the lamp breathe while it heals
            var pulse = Healing ? 0.65f + 0.35f * Mathf.Sin(Time.time * 6f) : 1f;
            _glow?.Set(lit ? pulse : 0f, Powered ? 1f : 0f);

            if (_door != null)
            {
                _door.Open = Store != null && Store.GetOpen();
                _door.Update(DoorSpeed);
            }

            if (_upper != null)
            {
                _armNow = Mathf.MoveTowards(_armNow, Healing ? 1f : 0f, Time.deltaTime / Mathf.Max(ArmSeconds, 0.1f));
                var s = Mathf.SmoothStep(0f, 1f, _armNow);
                if (_base != null)
                    _base.localRotation = _baseRest * Quaternion.AngleAxis(_yaw * s, _baseAxis);
                _upper.localRotation = _upperRest * Quaternion.AngleAxis(ArmUpperAngle * s, _upperAxis);
                _lower.localRotation = _lowerRest * Quaternion.AngleAxis(ArmLowerAngle * s, _lowerAxis);
                _lamp.localRotation = _lampRest * Quaternion.AngleAxis(LampAngle * s, _lampAxis);
            }
            else
                _armNow = Healing ? 1f : 0f;   // no arm in the model: heal at once

            if (_needle != null)
            {
                // how far the next kit is; full and still when the locker is full
                var target = !Powered ? 0f : StoreHasRoom ? Progress : 1f;
                _needleNow = Mathf.Lerp(_needleNow, target, 1f - Mathf.Exp(-3f * Time.deltaTime));
                _needle.localRotation = _needleRest * Quaternion.AngleAxis(NeedleSweep * _needleNow, _needleAxis);
            }

            if (_display == null && _kitSpots.Count > 0 && Store != null && Store.container != null)
                _display = new StoredItemDisplay(Store.container, _kitSpots.ToArray(), transform) { MaxSizeOfSpacing = KitSize };
            _display?.Refresh();
        }

        private string Id()
        {
            return _identifier != null && !string.IsNullOrEmpty(_identifier.Id) ? _identifier.Id : null;
        }

        private void OnDestroy()
        {
            if (_hooked && Store != null && Store.container != null)
                Store.container.isAllowedToAdd -= IsKit;
            _display?.Release();
        }
    }

    // The scanner pad's own hand target: a hand on it heals, anywhere else on the machine does nothing
    public class MedicalPad : HandTarget, IHandTarget
    {
        public MedicalStationController Owner;

        public void OnHandHover(GUIHand hand)
        {
            if (Owner != null)
                Owner.HoverPad();
        }

        public void OnHandClick(GUIHand hand)
        {
            if (Owner != null)
                Owner.PressPad();
        }
    }
}
