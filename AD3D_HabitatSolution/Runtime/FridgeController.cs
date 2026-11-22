using AD3D_Common.Utils;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // Keeps the food in its storage from going off while the base has power.
    // Subnautica's food has no pause: its value is worked out from the time decay started (Eatable.timeDecayStart).
    // So a cold fridge moves that start time forward as game time passes, which freezes the food at the age it has.
    // Nothing else is stored on the food, and it ages normally again the moment it leaves or the power goes.
    public class FridgeController : MonoBehaviour
    {
        // set per prefab in Plugin.cs
        public float PowerPerSecond = 0.01f;   // drawn only while it holds food that can go off
        public float TickSeconds = 1f;
        public string DoorName = "HF_Door";    // its pivot is on the hinge; it swings about the fridge's vertical
        public float DoorOpenAngle = 100f;
        public float DoorSpeed = 6f;
        public string HoverText = "Open fridge";
        public string HoverTextNoPower = "Open fridge (no power: food is not kept cold)";

        private StorageContainer _storage;
        private PowerRelay _relay;
        private PrefabIdentifier _identifier;
        private Transform _door;
        private Quaternion _doorClosed;
        private Quaternion _doorOpen;
        private float _lastGameTime = -1f;   // game time the food was last frozen at; below zero while not cooling
        private float _sinceTick;
        private bool _hooked;
        private GlowControl _glow;

        public bool IsCooling { get; private set; }

        // every fridge in the loaded world, for the Kitchen's pantry
        public static readonly List<FridgeController> All = new List<FridgeController>();

        public ItemsContainer Container => _storage != null ? _storage.container : null;

        private void OnEnable() => All.Add(this);

        private void OnDisable() => All.Remove(this);

        private void Start()
        {
            // a buildable in the Cyclops drifts if a rigidbody comes back on it
            // only the buildable's own: the food stored inside must keep its rigidbody, or it cannot be held or dropped properly
            // once it is taken out
            foreach (var rb in GetComponentsInChildren<Rigidbody>(true))
                if (rb.GetComponentInParent<Pickupable>() == null)
                    Destroy(rb);

            _storage = GetComponent<StorageContainer>();
            _identifier = GetComponent<PrefabIdentifier>();
            _glow = new GlowControl(transform.GetChild(0).gameObject);
            var door = gameObject.FindByName(DoorName);
            if (door != null)
            {
                _door = door.transform;
                _doorClosed = _door.localRotation;
                _doorOpen = _doorClosed * Quaternion.AngleAxis(DoorOpenAngle * OutwardSign(), _door.InverseTransformDirection(transform.up));
            }
        }

        // The model's import axes are not relied on: the door turns about the fridge's own vertical, in whichever
        // sense carries its middle away from the body.
        private float OutwardSign()
        {
            var renderer = _door.GetComponentInChildren<Renderer>();
            if (renderer == null)
                return 1f;
            var up = transform.up;
            var arm = renderer.bounds.center - _door.position;
            float Reach(float angle)
            {
                var swung = _door.position + Quaternion.AngleAxis(angle, up) * arm;
                return Vector3.ProjectOnPlane(swung - transform.position, up).sqrMagnitude;
            }
            return Reach(DoorOpenAngle) >= Reach(-DoorOpenAngle) ? 1f : -1f;
        }

        private void Update()
        {
            if (_storage == null || _storage.container == null || DayNightCycle.main == null)
                return;

            if (!_hooked)
            {
                _hooked = true;
                _storage.container.isAllowedToAdd += IsFood;
                CatchUp();
            }

            if (_door != null)
            {
                var target = _storage.GetOpen() ? _doorOpen : _doorClosed;
                _door.localRotation = Quaternion.Slerp(_door.localRotation, target, 1f - Mathf.Exp(-DoorSpeed * Time.deltaTime));
            }

            _sinceTick += Time.deltaTime;
            if (_sinceTick < TickSeconds)
                return;
            var seconds = _sinceTick;
            _sinceTick = 0f;
            Tick(seconds);
        }

        private static bool IsFood(Pickupable pickupable, bool verbose)
        {
            return pickupable != null && pickupable.GetComponent<Eatable>() != null;
        }

        private void Tick(float seconds)
        {
            var now = DayNightCycle.main.timePassedAsFloat;
            var perishable = Perishable();

            if (_relay == null)
                _relay = PowerSource.FindRelay(transform);

            var powered = _relay != null && _relay.IsPowered();
            // it never takes a base's last energy: a machine that drinks every trickle makes the whole base flicker
            if (powered && perishable.Count > 0 && PowerPerSecond > 0f && _relay.GetPower() > 5f)
                _relay.ModifyPower(-PowerPerSecond * seconds, out _);

            if (powered)
            {
                // game time, not real time: a night slept through in a bed is a night the food stayed cold
                if (_lastGameTime >= 0f)
                    Freeze(perishable, now - _lastGameTime, now);
                _lastGameTime = now;
            }
            else
                _lastGameTime = -1f;

            IsCooling = powered;
            _storage.hoverText = powered ? HoverText : HoverTextNoPower;
            _glow?.Set(powered ? 1f : 0f);   // display, vent lights and interior light go dark without power
            Remember(now);
        }

        private List<Eatable> Perishable()
        {
            var list = new List<Eatable>();
            foreach (InventoryItem item in _storage.container)
            {
                if (item == null || item.item == null)
                    continue;
                var eatable = item.item.GetComponent<Eatable>();
                if (eatable != null && eatable.decomposes)
                    list.Add(eatable);
            }
            return list;
        }

        private static void Freeze(List<Eatable> food, float gameSeconds, float now)
        {
            if (gameSeconds <= 0f)
                return;
            foreach (var eatable in food)
                eatable.timeDecayStart = Mathf.Min(eatable.timeDecayStart + gameSeconds, now);
        }

        // The time this fridge was unloaded while it was cold is given back to the food in one step
        private void CatchUp()
        {
            var id = Id();
            if (id == null || !Plugin.ModData.FridgeCold.TryGetValue(id, out var last))
                return;
            var now = DayNightCycle.main.timePassedAsFloat;
            if (now > last)
                Freeze(Perishable(), now - last, now);
            _lastGameTime = now;
        }

        private void Remember(float now)
        {
            var id = Id();
            if (id == null)
                return;
            if (IsCooling)
                Plugin.ModData.FridgeCold[id] = now;
            else
                Plugin.ModData.FridgeCold.Remove(id);
        }

        private string Id()
        {
            return _identifier != null && !string.IsNullOrEmpty(_identifier.Id) ? _identifier.Id : null;
        }

        private void OnDestroy()
        {
            if (_hooked && _storage != null && _storage.container != null)
                _storage.container.isAllowedToAdd -= IsFood;
        }
    }
}
