using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The water desalinator. On power it fills its glass tank; the player drinks from the tap; once the tank is full
    // it bottles Filtered Water into its six-slot store until that is full, then it rests and draws nothing.
    // The level seen in the glass is the real tank level.
    public class DesalinatorController : MonoBehaviour
    {
        // set per prefab in Plugin.cs
        public float TankCapacity = 100f;       // in points of thirst
        public float BottleWater = 20f;         // what one Filtered Water holds
        public float SecondsPerBottle = 420f;   // the game's Water Filtration Machine takes 840
        public float PowerPerSecond = 0.85f;    // while it is working
        public float PowerReserve = 25f;        // it stops below this much base energy, and restarts above twice it
        public float DrinkAmount = 20f;         // most that one drink gives
        public float TickSeconds = 1f;

        public string WaterName = "HD_Water";
        public string NeedleName = "HD_Needle";
        public string TapHandleName = "HD_TapHandle";
        public string DoorName = "HD_Door";
        public string BottlePrefix = "HD_Bottle";   // HD_Bottle1 .. HD_Bottle6: where the stored bottles stand
        public string ShelfBottleName = "HD_ShelfBottle";   // optional: where the bottle on the shelf stands
        public Vector3 NeedleAxis = Vector3.forward;   // in the needle's own space; worked out at start
        public float NeedleSweep = 240f;               // degrees clockwise from the blue end to the red end
        public string GlassName = "HD_Glass";
        public Color WaterTint = new Color(0.30f, 0.62f, 0.95f, 0.55f);   // see-through blue
        public Color GlassTint = new Color(0.75f, 0.92f, 1f, 0.10f);      // a faint film: the water must show through
        public float BubbleSpeed = 0.22f;   // metres per second, at the machine's size
        public float BubblesPerSecond = 14f;
        public float DoorAngle = 100f;
        public float DoorSpeed = 6f;

        // set on the prefab in DesalinatorStation
        public StorageContainer Store;

        // every desalinator in the loaded world, for the Kitchen's pantry
        public static readonly List<DesalinatorController> All = new List<DesalinatorController>();

        // Up to TankCapacity it is water in the tank; the part above is water on its way into the next bottle.
        public float Water { get; private set; }
        public float Level => Mathf.Clamp01(Water / TankCapacity);
        public bool Powered { get; private set; } = true;
        public bool Working { get; private set; }
        public bool LowPower { get; private set; }   // the base is nearly empty
        public bool Resting { get; private set; }    // the base holds less than half: the tank is not refilled

        private PrefabIdentifier _identifier;
        private Constructable _constructable;
        private PowerRelay _relay;
        private GameObject _bottlePrefab;
        private Transform _water, _needle, _tapHandle;
        private Vector3 _waterScale;
        private int _waterAxis;
        private Quaternion _needleRest;
        private float _needleNow;
        private float _spinLeft;
        private HingedDoor _door;
        private GlowControl _glow;
        private readonly List<Transform> _bottleSpots = new List<Transform>();
        private StoredItemDisplay _display;
        private ParticleSystem _bubbles;
        private float _bubbleRetry;
        private float _waterFullHeight;   // in the water's own units along its vertical
        private float _waterRadius;
        private float _sinceTick;
        private float _sinceStart;
        private int _reports;
        private bool _hooked;

        private void OnEnable() => All.Add(this);

        private void OnDisable() => All.Remove(this);

        private IEnumerator Start()
        {
            _identifier = GetComponent<PrefabIdentifier>();
            _constructable = GetComponent<Constructable>();

            _water = FindPart(WaterName);
            _needle = FindPart(NeedleName);
            _tapHandle = FindPart(TapHandleName);
            for (var i = 1; i <= 12; i++)
            {
                var bottle = FindPart($"{BottlePrefix}{i}");
                if (bottle == null)
                    break;
                // the model's own bottle only marks the place: what is shown is the game's item (see Show)
                foreach (var renderer in bottle.GetComponents<Renderer>())
                    renderer.enabled = false;
                _bottleSpots.Add(bottle);
            }
            if (_water != null)
            {
                // the water grows along whichever of its own axes is the machine's vertical
                _waterScale = _water.localScale;
                var up = _water.InverseTransformDirection(transform.up);
                _waterAxis = Mathf.Abs(up.x) > Mathf.Abs(up.y) && Mathf.Abs(up.x) > Mathf.Abs(up.z) ? 0
                    : Mathf.Abs(up.y) > Mathf.Abs(up.z) ? 1 : 2;
                var mesh = _water.GetComponent<MeshFilter>();
                if (mesh != null && mesh.sharedMesh != null)
                {
                    var size = mesh.sharedMesh.bounds.size;
                    _waterFullHeight = size[_waterAxis];
                    _waterRadius = 0.5f * Mathf.Max(size[(_waterAxis + 1) % 3], size[(_waterAxis + 2) % 3]);
                }

                // Water you can see into: its own material copy becomes see-through and blue, and is drawn before
                // the glass round it (both are transparent, so the order has to be fixed).
                foreach (var renderer in _water.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (var material in renderer.materials)
                    {
                        if (material == null)
                            continue;
                        Nautilus.Utility.MaterialUtils.SetMaterialTransparent(material, true);
                        if (material.HasProperty("_Color"))
                            material.color = WaterTint;
                        material.renderQueue = 3100;
                    }
                }
            }
            var glass = FindPart(GlassName);
            if (glass != null)
            {
                foreach (var renderer in glass.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (var material in renderer.materials)
                    {
                        if (material == null)
                            continue;
                        if (material.HasProperty("_Color"))
                            material.color = GlassTint;
                        material.renderQueue = 3102;
                    }
                }
            }
            if (_needle != null)
            {
                _needleRest = _needle.localRotation;
                // The dial faces the front of the machine: turning about the machine's forward axis is clockwise as
                // seen from the front, whatever axes the model was imported with.
                NeedleAxis = _needle.InverseTransformDirection(transform.forward);
            }
            _door = HingedDoor.Find(transform, DoorName, transform.up, DoorAngle);
            _glow = new GlowControl(transform.GetChild(0).gameObject);

            var id = Id();
            if (id != null && Plugin.ModData.DesalinatorWater.TryGetValue(id, out var saved))
                Water = Mathf.Clamp(saved, 0f, TankCapacity + BottleWater);

            var task = CraftData.GetPrefabForTechTypeAsync(TechType.FilteredWater, false);
            yield return task;
            _bottlePrefab = task.GetResult();

            // the bottle standing on the side shelf is the game's own too
            var shelf = FindPart(ShelfBottleName);
            if (shelf != null && _bottlePrefab != null)
            {
                foreach (var renderer in shelf.GetComponents<Renderer>())
                    renderer.enabled = false;
                StoredItemDisplay.LookOnlyCopy(_bottlePrefab, shelf, transform);
            }
        }

        // Only in the model itself (the first child). While a piece is being built the game adds a temporary copy of the
        // model under the same root, for the build effect, with parts of the same names: taking one of those leaves the
        // real part untouched once the copy is gone a second after building.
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
                    Store.container.isAllowedToAdd += IsWater;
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
            }
            Show();
        }

        // only drinks go in the store: something to drink that is not food
        private static bool IsWater(Pickupable pickupable, bool verbose)
        {
            var eatable = pickupable != null ? pickupable.GetComponent<Eatable>() : null;
            return eatable != null && eatable.waterValue > 0f && eatable.foodValue <= 0f;
        }

        private bool StoreHasRoom => Store != null && Store.container != null && Store.container.HasRoomFor(1, 1);

        private void Tick(float seconds)
        {
            if (_relay == null)
                _relay = PowerSource.FindRelay(transform);
#if SN
            var needsPower = GameModeUtils.RequiresPower();
#else
            var needsPower = GameModeManager.GetOption<bool>(GameOption.TechnologyRequiresPower);
#endif
            Powered = !needsPower || (_relay != null && _relay.IsPowered());

            // It never takes a base's last energy: a machine that drinks every trickle the moment it arrives makes
            // the whole base flicker on and off. Below the reserve it rests, and it starts again only well above it.
            var available = _relay != null ? _relay.GetPower() : 0f;
            var wasResting = LowPower;
            if (!needsPower)
                LowPower = false;
            else if (LowPower)
                LowPower = available < PowerReserve * 2f;
            else
                LowPower = available < PowerReserve;
            // background work only uses the base's surplus (see PowerRule)
            var rested = Resting;
            Resting = needsPower && PowerRule.Resting(_relay, Resting, PowerReserve);
            if (Resting != rested)
            {
                var max = _relay != null ? _relay.GetMaxPower() : 0f;
                Plugin.Logger.LogInfo(Resting
                    ? $"Desalinator: base power is {available:0.#}/{max:0}: resting until it is back above {Mathf.Max(PowerReserve * 2f, max * PowerRule.ResumeAboveShare):0}"
                    : $"Desalinator: base power is {available:0.#}/{max:0}: working again");
#if SN
                PowerReport.Write(_relay, transform.position, Resting ? "a desalinator rests" : "a desalinator works again");
#endif
            }

#if SN
            // temporary: the network once it has settled after loading, and again later
            _sinceStart += seconds;
            if (_reports == 0 && _sinceStart > 45f) { _reports = 1; PowerReport.Write(_relay, transform.position, "45 s after loading"); }
            if (_reports == 1 && _sinceStart > 180f) { _reports = 2; PowerReport.Write(_relay, transform.position, "3 min after loading"); }
#endif

            var room = StoreHasRoom;
            var limit = TankCapacity + (room ? BottleWater : 0f);
            Working = Powered && !Resting && Water < limit - 0.0001f;
            if (Working)
            {
                if (needsPower && _relay != null)
                    _relay.ModifyPower(-PowerPerSecond * seconds, out _);
                Water = Mathf.Min(Water + BottleWater / SecondsPerBottle * seconds, limit);
                if (room && Water >= TankCapacity + BottleWater - 0.0001f && Bottle())
                    Water -= BottleWater;
            }

            var id = Id();
            if (id != null)
                Plugin.ModData.DesalinatorWater[id] = Water;
        }

        // one Filtered Water into the store, the way the game's own filtration machine does it
        private bool Bottle()
        {
            if (_bottlePrefab == null || !StoreHasRoom)
                return false;
            var pickupable = Instantiate(_bottlePrefab).GetComponent<Pickupable>();
            if (pickupable == null)
                return false;
            pickupable.Pickup(false);
            Store.container.UnsafeAdd(new InventoryItem(pickupable));
            return true;
        }

        public void HoverTap()
        {
            var text = !Powered ? "Drink Water (no power: the tank is not refilling)"
                : Resting ? $"Drink Water ({PowerRule.Why(_relay)}: the tank is not refilling)"
                : "Drink Water";
            HandReticle.main.SetText(HandReticle.TextType.Hand, text, false, GameInput.Button.LeftHand);
            HandReticle.main.SetText(HandReticle.TextType.HandSubscript, $"Tank: {Level:P0}", false);
            HandReticle.main.SetIcon(HandReticle.IconType.Hand);
        }

        public void Drink()
        {
            var survival = Player.main != null ? Player.main.GetComponent<Survival>() : null;
            if (survival == null)
                return;
            var inTank = Mathf.Min(Water, TankCapacity);
            if (inTank < 1f)
            {
                ErrorMessage.AddMessage("The tank is empty");
                return;
            }
            var thirst = 100f - survival.water;
            if (thirst < 1f)
            {
                ErrorMessage.AddMessage("You are not thirsty");
                return;
            }
            var amount = Mathf.Min(DrinkAmount, inTank, thirst);
            survival.water = Mathf.Clamp(survival.water + amount, 0f, 100f);
            survival.onDrink.Trigger(amount);
            Water -= amount;
            _spinLeft = 360f;
#if SN
            try
            {
                FMODUWE.PlayOneShot(TechData.GetSoundUse(TechType.FilteredWater), Player.main.transform.position);
            }
            catch (System.Exception)
            {
                // no sound is not worth an error
            }
#endif
        }

        private void Show()
        {
            if (_water != null)
            {
                var level = Level;
                var scale = _waterScale;
                scale[_waterAxis] *= Mathf.Max(level, 0.001f);
                _water.localScale = scale;
                _water.gameObject.SetActive(level > 0.005f);
            }

            if (_needle != null)
            {
                // resting low without power, mid while idle, high and trembling while it works
                var target = !Powered ? 0f : Working ? 0.75f + 0.04f * Mathf.Sin(Time.time * 9f) : 0.35f;
                _needleNow = Mathf.Lerp(_needleNow, target, 1f - Mathf.Exp(-3f * Time.deltaTime));
                _needle.localRotation = _needleRest * Quaternion.AngleAxis(NeedleSweep * _needleNow, NeedleAxis);
            }

            if (_tapHandle != null && _spinLeft > 0f)
            {
                var step = Mathf.Min(_spinLeft, 540f * Time.deltaTime);
                _spinLeft -= step;
                _tapHandle.Rotate(_tapHandle.InverseTransformDirection(transform.up), step, Space.Self);
            }

            if (_door != null)
            {
                _door.Open = Store != null && Store.GetOpen();
                _door.Update(DoorSpeed);
            }

            // what stands in the store is what is stored: one game item per filled slot, nothing for an empty one
            if (_display == null && _bottleSpots.Count > 0 && Store != null && Store.container != null)
                _display = new StoredItemDisplay(Store.container, _bottleSpots.ToArray(), transform);
            _display?.Refresh();

            _glow?.Set(Powered ? 1f : 0f);
            ShowBubbles();
        }

        // Bubbles rise through the water while the machine is working. They use one of the game's own bubble
        // materials, found among what the game has loaded; until one is found there are simply no bubbles.
        private void ShowBubbles()
        {
            if (_water == null || _waterFullHeight <= 0f)
                return;
            if (_bubbles == null)
            {
                _bubbleRetry -= Time.deltaTime;
                if (_bubbleRetry > 0f)
                    return;
                _bubbleRetry = 5f;
                var material = FindBubbleMaterial();
                if (material == null)
                    return;
                _bubbles = MakeBubbles(material);
            }

            // the bubble column is as tall as the water is now
            var scale = _water.parent != null ? _water.parent.lossyScale.x : 1f;
            var height = _waterFullHeight * Level * scale;
            var main = _bubbles.main;
            main.startLifetime = Mathf.Max(0.1f, height / Mathf.Max(BubbleSpeed * scale, 0.01f));
            var on = Working && Level > 0.03f;
            var emission = _bubbles.emission;
            if (emission.enabled != on)
                emission.enabled = on;
        }

        // also used by the Shower Cabin for its spray (who: whose log line it is)
        internal static Material FindBubbleMaterial(string who = "Desalinator", string what = "bubbles")
        {
            Material best = null;
            foreach (var renderer in Resources.FindObjectsOfTypeAll<ParticleSystemRenderer>())
            {
                var material = renderer != null ? renderer.sharedMaterial : null;
                if (material == null)
                    continue;
                var name = material.name.ToLowerInvariant();
                if (!name.Contains("bubble"))
                    continue;
                best = material;
                if (name.Contains("small") || name.Contains("single"))
                    break;
            }
            if (best != null)
                Plugin.Logger.LogInfo($"{who}: {what} use the game's material '{best.name}'");
            return best;
        }

        private ParticleSystem MakeBubbles(Material material)
        {
            var holder = new GameObject("TankBubbles");
            holder.transform.SetParent(_water.parent, false);
            holder.transform.position = _water.position;
            holder.transform.rotation = transform.rotation;   // its own up is the machine's up
            holder.layer = _water.gameObject.layer;

            var bubbles = holder.AddComponent<ParticleSystem>();
            bubbles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = bubbles.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.03f);
            main.startColor = new Color(1f, 1f, 1f, 0.75f);
            main.maxParticles = 200;

            var emission = bubbles.emission;
            emission.rateOverTime = BubblesPerSecond;

            var shape = bubbles.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = _waterRadius * 0.7f;
            shape.rotation = new Vector3(-90f, 0f, 0f);   // the disc lies flat on the tank floor

            var velocity = bubbles.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.Local;
            velocity.x = new ParticleSystem.MinMaxCurve(-0.01f, 0.01f);
            velocity.y = new ParticleSystem.MinMaxCurve(BubbleSpeed * 0.8f, BubbleSpeed * 1.2f);
            velocity.z = new ParticleSystem.MinMaxCurve(-0.01f, 0.01f);

            var renderer = holder.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = material;
            renderer.sortingFudge = -2f;   // in front of the water, behind the glass

            bubbles.Play(true);
            return bubbles;
        }

        private string Id()
        {
            return _identifier != null && !string.IsNullOrEmpty(_identifier.Id) ? _identifier.Id : null;
        }

        private void OnDestroy()
        {
            if (_hooked && Store != null && Store.container != null)
                Store.container.isAllowedToAdd -= IsWater;
            _display?.Release();
        }
    }

    // The tap's own hand target: a click on it drinks, anywhere else on the machine does nothing
    public class DesalinatorTap : HandTarget, IHandTarget
    {
        public DesalinatorController Owner;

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
