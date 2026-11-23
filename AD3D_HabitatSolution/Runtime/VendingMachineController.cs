using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Vending Machine. Each of its three buttons makes one product from the base's power and drops it into the
    // pick-up tray behind the flap. What stands on the shelves behind the glass are the game's own models of what it
    // sells.
    public class VendingMachineController : MonoBehaviour
    {
        public class Product
        {
            public string Label;          // on hover: "Snack", "Water"
            public TechType[] Items;      // what the button gives; more than one: it takes them in turn
            public float Energy;          // what one costs
        }

        // What it sells: one entry per button, in the buttons' order.
        // It lives here, in code, not on the prefab: when the game copies a prefab, Unity carries over a
        // component's numbers, texts and references, but NOT values of a mod's own classes, so a product list set
        // on the prefab arrived empty on every placed machine (2026-11-23: buttons with nothing to sell, bare shelves).
        public static readonly Product[] Menu =
        {
            // the orange button: the three snacks in turn
            new Product { Label = "Snack", Energy = 30f, Items = new[] { TechType.Snack1, TechType.Snack2, TechType.Snack3 } },
            // the teal button
            new Product { Label = "Water", Energy = 35f, Items = new[] { TechType.FilteredWater } },
            // the white button
            new Product { Label = "Nutrient Block", Energy = 90f, Items = new[] { TechType.NutrientBlock } },
        };

        private static Product[] Products => Menu;
        public float PowerReserve = 25f;      // it does not sell when that would leave the base less than this
        public float VendSeconds = 1.6f;      // from the press to the product landing in the tray
        public float TickSeconds = 1f;
        public float FlapAngle = 55f;
        public float FlapSpeed = 6f;
        public float ButtonTravel = 0.012f;   // how far a pressed button goes in, in the piece's own units
        public float NeedleSweep = 240f;
        public float ShelfSize = 0.85f;       // the biggest a product is shown, as a share of the room between two places

        public string ButtonPrefix = "HV_Button";     // HV_Button1 .. HV_Button3
        public string FlapName = "HV_Flap";
        public string ItemPrefix = "HV_Item";         // HV_Item1 .. : where vended things lie in the tray
        public string ProductPrefix = "HV_Product";   // HV_Product1 .. : the places on the shelves, row by row from the top
        public int ShelfRows = 4;
        public string NeedleName = "HV_Needle";
        public Color GlassTint = new Color(0.75f, 0.92f, 1f, 0.10f);

        // set on the prefab in VendingMachine
        public StorageContainer Tray;

        public bool Powered { get; private set; } = true;
        public bool Busy { get; private set; }

        private Constructable _constructable;
        private PowerRelay _relay;
        private GlowControl _glow;
        private HingedDoor _flap;
        private Transform _needle;
        private Quaternion _needleRest;
        private Vector3 _needleAxis;
        private float _needleNow;
        private readonly List<Transform> _buttons = new List<Transform>();
        private readonly List<Vector3> _buttonRest = new List<Vector3>();
        private readonly List<float> _buttonNow = new List<float>();
        private int _pressed = -1;
        private readonly List<Transform> _itemSpots = new List<Transform>();
        private StoredItemDisplay _display;
        private readonly Dictionary<TechType, GameObject> _prefabs = new Dictionary<TechType, GameObject>();
        private int[] _turn = new int[0];
        private float _sinceTick;
        private float _flapHold;

        private IEnumerator Start()
        {
            _constructable = GetComponent<Constructable>();
            _turn = new int[Products.Length];
            for (var i = 1; i <= 8; i++)
            {
                var button = FindPart($"{ButtonPrefix}{i}");
                if (button == null)
                    break;
                _buttons.Add(button);
                _buttonRest.Add(button.localPosition);
                _buttonNow.Add(0f);
            }
            for (var i = 1; i <= 12; i++)
            {
                var spot = FindPart($"{ItemPrefix}{i}");
                if (spot == null)
                    break;
                _itemSpots.Add(spot);
            }
            _needle = FindPart(NeedleName);
            if (_needle != null)
            {
                _needleRest = _needle.localRotation;
                _needleAxis = _needle.InverseTransformDirection(transform.forward);   // clockwise as seen from the front
            }
            _flap = HingedDoor.Find(transform, FlapName, transform.right, FlapAngle);
            if (transform.childCount > 0)
            {
                var model = transform.GetChild(0).gameObject;
                _glow = new GlowControl(model);
                foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (var material in renderer.materials)
                    {
                        if (material == null || !material.name.ToLowerInvariant().Contains("transparent"))
                            continue;
                        if (material.HasProperty("_Color"))
                            material.color = GlassTint;
                        material.renderQueue = 3102;
                    }
                }
            }

            // the game's own models of everything it sells
            foreach (var product in Products)
            {
                if (product == null || product.Items == null)
                    continue;
                foreach (var techType in product.Items)
                {
                    if (techType == TechType.None || _prefabs.ContainsKey(techType))
                        continue;
                    var task = CraftData.GetPrefabForTechTypeAsync(techType, false);
                    yield return task;
                    var prefab = task.GetResult();
                    if (prefab != null)
                        _prefabs[techType] = prefab;
                    else
                        Plugin.Logger.LogWarning($"Vending Machine: {techType} has no prefab: it is not sold");
                }
            }
            FillShelves();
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

        // One kind of product per shelf row, top to bottom, in the order the buttons sell them.
        private void FillShelves()
        {
            var places = new List<Transform>();
            for (var i = 1; i <= 60; i++)
            {
                var place = FindPart($"{ProductPrefix}{i}");
                if (place == null)
                    break;
                places.Add(place);
            }
            var kinds = new List<TechType>();
            foreach (var product in Products)
                if (product != null && product.Items != null)
                    foreach (var techType in product.Items)
                        if (_prefabs.ContainsKey(techType) && !kinds.Contains(techType))
                            kinds.Add(techType);
            if (places.Count == 0 || kinds.Count == 0)
                return;

            var nearest = float.MaxValue;
            for (var a = 0; a < places.Count; a++)
                for (var b = a + 1; b < places.Count; b++)
                    nearest = Mathf.Min(nearest, Vector3.Distance(places[a].position, places[b].position));
            var maxSize = nearest < float.MaxValue ? nearest * ShelfSize : 0f;

            var perRow = Mathf.Max(1, places.Count / Mathf.Max(1, ShelfRows));
            for (var i = 0; i < places.Count; i++)
            {
                foreach (var renderer in places[i].GetComponents<Renderer>())
                    renderer.enabled = false;
                var kind = kinds[(i / perRow) % kinds.Count];
                StoredItemDisplay.LookOnlyCopy(_prefabs[kind], places[i], transform, maxSize);
            }
        }

        private void Update()
        {
            var built = _constructable == null || _constructable.constructed;
            if (Tray != null)
                Tray.enabled = built;
            if (built)
            {
                _sinceTick += Time.deltaTime;
                if (_sinceTick >= TickSeconds)
                {
                    _sinceTick = 0f;
                    Tick();
                }
            }
            Show();
        }

        private static bool NeedsPower()
        {
#if SN
            return GameModeUtils.RequiresPower();
#else
            return GameModeManager.GetOption<bool>(GameOption.TechnologyRequiresPower);
#endif
        }

        private void Tick()
        {
            if (_relay == null)
                _relay = PowerSource.FindRelay(transform);
            Powered = !NeedsPower() || (_relay != null && _relay.IsPowered());
        }

        private Product At(int index) => index >= 0 && index < Products.Length ? Products[index] : null;

        private TechType Next(int index)
        {
            var product = At(index);
            if (product == null || product.Items == null || product.Items.Length == 0)
                return TechType.None;
            for (var tries = 0; tries < product.Items.Length; tries++)
            {
                var techType = product.Items[(_turn[index] + tries) % product.Items.Length];
                if (_prefabs.ContainsKey(techType))
                    return techType;
            }
            return TechType.None;
        }

        public void HoverButton(int index)
        {
            var product = At(index);
            if (product == null)
                return;
            var next = Next(index);
            var name = next != TechType.None ? Language.main.Get(next.AsString()) : product.Label;
            var text = !Powered ? $"{name} (no power)" : Busy ? "Vending..." : $"Vend {name}";
            HandReticle.main.SetText(HandReticle.TextType.Hand, text, false, GameInput.Button.LeftHand);
            HandReticle.main.SetText(HandReticle.TextType.HandSubscript, $"{product.Energy:0} energy", false);
            HandReticle.main.SetIcon(HandReticle.IconType.Hand);
        }

        public void PressButton(int index)
        {
            var product = At(index);
            if (product == null || Busy)
                return;
            var techType = Next(index);
            if (techType == TechType.None)
                return;
            if (Tray == null || Tray.container == null)
                return;
            var size = TechData.GetItemSize(techType);
            if (!Tray.container.HasRoomFor(size.x, size.y))
            {
                ErrorMessage.AddMessage("The pick-up tray is full");
                return;
            }
            if (NeedsPower())
            {
                if (!Powered || _relay == null)
                {
                    ErrorMessage.AddMessage("The Vending Machine has no power");
                    return;
                }
                // it never takes a base's last energy
                if (_relay.GetPower() < product.Energy + PowerReserve)
                {
                    ErrorMessage.AddMessage("Base power is too low for that");
                    return;
                }
                _relay.ModifyPower(-product.Energy, out _);
            }
            _turn[index] = (_turn[index] + 1) % Mathf.Max(1, product.Items.Length);
            StartCoroutine(Vend(index, techType));
        }

        private IEnumerator Vend(int index, TechType techType)
        {
            Busy = true;
            _pressed = index;
            yield return new WaitForSeconds(0.25f);
            _pressed = -1;
            yield return new WaitForSeconds(Mathf.Max(0f, VendSeconds - 0.25f));

            if (_prefabs.TryGetValue(techType, out var prefab) && Tray != null && Tray.container != null)
            {
                var pickupable = Instantiate(prefab).GetComponent<Pickupable>();
                if (pickupable != null)
                {
                    pickupable.Pickup(false);
                    Tray.container.UnsafeAdd(new InventoryItem(pickupable));
                }
            }
            _flapHold = 0.6f;   // the flap swings as the product lands
            Busy = false;
        }

        private void Show()
        {
            // the screen and the sign go dark without power; they flicker while it vends
            var pulse = Busy ? 0.7f + 0.3f * Mathf.Sin(Time.time * 14f) : 1f;
            _glow?.Set(Powered ? 1f : 0f, Powered ? pulse : 0f);

            for (var i = 0; i < _buttons.Count; i++)
            {
                _buttonNow[i] = Mathf.Lerp(_buttonNow[i], i == _pressed ? 1f : 0f, 1f - Mathf.Exp(-18f * Time.deltaTime));
                // in, toward the back of the machine
                var travel = transform.TransformVector(Vector3.back * ButtonTravel * _buttonNow[i]);
                var parent = _buttons[i].parent;
                _buttons[i].localPosition = _buttonRest[i] + (parent != null ? parent.InverseTransformVector(travel) : travel);
            }

            if (_flap != null)
            {
                _flapHold = Mathf.Max(0f, _flapHold - Time.deltaTime);
                _flap.Open = _flapHold > 0f || (Tray != null && Tray.GetOpen());
                _flap.Update(FlapSpeed);
            }

            if (_needle != null)
            {
                // how full the base's power is
                var max = _relay != null ? _relay.GetMaxPower() : 0f;
                var target = Powered && max > 0f ? Mathf.Clamp01(_relay.GetPower() / max) : 0f;
                _needleNow = Mathf.Lerp(_needleNow, target, 1f - Mathf.Exp(-3f * Time.deltaTime));
                _needle.localRotation = _needleRest * Quaternion.AngleAxis(NeedleSweep * _needleNow, _needleAxis);
            }

            if (_display == null && _itemSpots.Count > 0 && Tray != null && Tray.container != null)
                _display = new StoredItemDisplay(Tray.container, _itemSpots.ToArray(), transform) { MaxSizeOfSpacing = 0.9f };
            _display?.Refresh();
        }

        private void OnDestroy()
        {
            _display?.Release();
        }
    }

    // One button's own hand target
    public class VendingButton : HandTarget, IHandTarget
    {
        public VendingMachineController Owner;
        public int Index;

        public void OnHandHover(GUIHand hand)
        {
            if (Owner != null)
                Owner.HoverButton(Index);
        }

        public void OnHandClick(GUIHand hand)
        {
            if (Owner != null)
                Owner.PressButton(Index);
        }
    }
}
