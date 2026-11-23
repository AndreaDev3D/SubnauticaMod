#if SN
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Plant Grower. Planting and growing are the game's own (a Planter on the four pockets); this adds what the
    // game's planters do not do:
    //  - every plant is kept small enough for its pocket and for the room under the harvest arm;
    //  - on power, the arm picks what is ripe into the harvest drawer: fruit from a plant that keeps fruiting, or
    //    the whole crop of a plant that is harvested once, which is then planted again from the same seed;
    //  - a plant can be taken out again through the planter's own storage.
    public class PlantGrowerController : MonoBehaviour, IProtoTreeEventListener
    {
        // set per prefab in Plugin.cs
        public float HarvestSeconds = 8f;      // rest between two picks
        public float PowerPerSecond = 0.15f;   // while anything is planted (the grow lights)
        public float PowerReserve = 25f;       // it stops below this much base energy, and restarts above twice it
        public float TickSeconds = 1f;
        public float FitSeconds = 0.2f;
        public float MoveSeconds = 1.3f;       // one arm move
        public float ReachDown = 0.85f;        // how far below its shoulder the arm's wrist goes to pick, as a share of the arm's length
        public float CropSize = 0.85f;         // the biggest a crop is shown in the drawer, as a share of the room between two crops
        public float NeedleSweep = 240f;       // degrees from the dial's low end to its high end
        public float DoorAngle = 100f;
        public float DoorSpeed = 6f;
        public float DrawerOut = 0.655f;       // how far the drawer comes out, as a share of its own depth (0.50 m of 0.76 m)
        public Color GlassTint = new Color(0.75f, 0.92f, 1f, 0.10f);
        // the grow light: a soft violet wash over the plants (the colour of horticultural UV lamps), on with the power
        public Color GrowLightColor = new Color(0.62f, 0.34f, 1f);
        public float GrowLightIntensity = 0.9f;

        public string DoorLeftName = "HG_DoorL";
        public string DoorRightName = "HG_DoorR";
        public string DrawerName = "HG_Drawer";
        public string CropPrefix = "HG_Crop";   // HG_Crop1 .. : where harvested crops stand in the drawer
        public string FunnelName = "HG_Funnel";
        public string RailName = "HG_Rail";           // optional: the rail itself slides front to back
        public string CarriageName = "HG_Carriage";
        public string ArmUpperName = "HG_ArmUpper";
        public string ArmLowerName = "HG_ArmLower";
        public string GripperName = "HG_Gripper";
        public string NeedleName = "HG_Needle";

        // set on the prefab in PlantGrowerStation
        public Planter Planter;
        public StorageContainer Harvest;
        public Transform[] Slots;

        // every grower in the loaded world, for the Kitchen's pantry
        public static readonly List<PlantGrowerController> All = new List<PlantGrowerController>();

        public bool Powered { get; private set; } = true;
        public bool LowPower { get; private set; }
        public bool Resting { get; private set; }   // the base holds less than half: no harvesting

        private PrefabIdentifier _identifier;
        private Constructable _constructable;
        private PowerRelay _relay;
        private GlowControl _glow;
        private HingedDoor _doorLeft, _doorRight;
        private Transform _drawer, _needle, _funnel;
        private Vector3 _drawerClosed;
        private float _drawerNow;
        private Quaternion _needleRest;
        private Vector3 _needleAxis;
        private float _needleNow;
        private StoredItemDisplay _display;
        private readonly List<Transform> _cropSpots = new List<Transform>();

        // what was planted in each pocket (the seed's own type), and whether it has been seen growing here
        private TechType[] _seed = new TechType[0];
        private bool[] _grew = new bool[0];
        private readonly Dictionary<Plantable, Plantable.PlantSize> _realSize = new Dictionary<Plantable, Plantable.PlantSize>();
        private bool _hooked;
        private IsAllowedToRemove _takeAllowed;
        private bool _harvesting;
        private float _sinceTick, _sinceFit, _sinceHarvest;
        private float _freeHeight = 1.1f, _pocketWide = 0.5f, _pocketDeep = 0.3f;   // in the piece's own units; measured at start

        // the arm
        private Transform _rail, _carriage, _upper, _lower, _gripper;
        private Vector3 _railRest, _carriageRest;
        private Quaternion _upperRest, _lowerRest, _gripperRest;
        private Vector3 _upperAxis, _lowerAxis, _gripperAxis;
        private Pose _pose;
        private Light _growLight;

        private struct Pose
        {
            public float Depth;        // the rail toward the front, in the piece's own units, from where it is parked
            public float Slide;        // the carriage along the rail, likewise
            public float A1, A2, A3;   // degrees at the shoulder, the elbow and the wrist, from the parked pose
        }

        private void OnEnable() => All.Add(this);

        private void OnDisable() => All.Remove(this);

        private void Start()
        {
            _identifier = GetComponent<PrefabIdentifier>();
            _constructable = GetComponent<Constructable>();
            var count = Slots != null ? Slots.Length : 0;
            _seed = new TechType[count];
            _grew = new bool[count];

            _doorLeft = HingedDoor.Find(transform, DoorLeftName, transform.up, DoorAngle);
            _doorRight = HingedDoor.Find(transform, DoorRightName, transform.up, DoorAngle);
            _drawer = FindPart(DrawerName);
            if (_drawer != null)
                _drawerClosed = _drawer.localPosition;
            _funnel = FindPart(FunnelName);
            _needle = FindPart(NeedleName);
            if (_needle != null)
            {
                _needleRest = _needle.localRotation;
                _needleAxis = _needle.InverseTransformDirection(transform.forward);   // clockwise as seen from the front
            }
            for (var i = 1; i <= 12; i++)
            {
                var spot = FindPart($"{CropPrefix}{i}");
                if (spot == null)
                    break;
                _cropSpots.Add(spot);
            }

            _rail = FindPart(RailName);
            if (_rail != null)
                _railRest = _rail.localPosition;
            _carriage = FindPart(CarriageName);
            _upper = FindPart(ArmUpperName);
            _lower = FindPart(ArmLowerName);
            _gripper = FindPart(GripperName);
            if (_carriage != null && _upper != null && _lower != null && _gripper != null)
            {
                _carriageRest = _carriage.localPosition;
                _upperRest = _upper.localRotation;
                _lowerRest = _lower.localRotation;
                _gripperRest = _gripper.localRotation;
                // every joint turns about the piece's front-to-back axis, so the arm works in the plane of the rail
                _upperAxis = _upper.InverseTransformDirection(transform.forward);
                _lowerAxis = _lower.InverseTransformDirection(transform.forward);
                _gripperAxis = _gripper.InverseTransformDirection(transform.forward);
            }
            else
            {
                _carriage = null;
                Plugin.Logger.LogInfo("Plant Grower: the model has no harvest arm parts: harvesting without the arm moving");
            }

            if (transform.childCount > 0)
            {
                var model = transform.GetChild(0).gameObject;
                _glow = new GlowControl(model);
                // a faint film, so the plants show through (as on the water desalinator)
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

            Measure();
            Load();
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

        // How much room a plant has: up to the parked arm, and half way to the next pocket.
        private void Measure()
        {
            if (Slots == null || Slots.Length == 0)
                return;
            var soil = Slots[0].localPosition.y;
            PlaceGrowLight(soil);
            if (_carriage != null)
            {
                var lowest = float.MaxValue;
                foreach (var part in new[] { _carriage, _upper, _lower, _gripper })
                    if (PartBox(part, out var box))
                        lowest = Mathf.Min(lowest, box.min.y);
                if (lowest < float.MaxValue && lowest - soil > 0.3f)
                    _freeHeight = lowest - soil - 0.05f;
            }
            float wide = float.MaxValue, deep = float.MaxValue;
            for (var i = 0; i < Slots.Length; i++)
            {
                for (var j = i + 1; j < Slots.Length; j++)
                {
                    var gap = Slots[j].localPosition - Slots[i].localPosition;
                    if (Mathf.Abs(gap.x) > 0.05f) wide = Mathf.Min(wide, Mathf.Abs(gap.x));
                    if (Mathf.Abs(gap.z) > 0.05f) deep = Mathf.Min(deep, Mathf.Abs(gap.z));
                }
            }
            if (wide < float.MaxValue) _pocketWide = wide * 0.95f;
            if (deep < float.MaxValue) _pocketDeep = deep * 0.95f;
        }

        // The grow light hangs under the hood, over the middle of the tray, and shines straight down. It is the
        // piece's own object (not part of the model), placed from the pockets and the arm's carriage, so it follows
        // the model's size.
        private void PlaceGrowLight(float soil)
        {
            if (_growLight == null)
            {
                var holder = new GameObject("GrowLight");
                holder.transform.SetParent(transform, false);
                _growLight = holder.AddComponent<Light>();
                _growLight.type = LightType.Spot;
                _growLight.spotAngle = 125f;
                _growLight.shadows = LightShadows.None;
                _growLight.color = GrowLightColor;
                _growLight.intensity = GrowLightIntensity;
                _growLight.enabled = false;
            }
            var middle = Vector3.zero;
            foreach (var slot in Slots)
                middle += slot.localPosition;
            middle /= Slots.Length;
            var top = soil + 1.0f;
            if (_carriage != null && PartBox(_carriage, out var box) && box.max.y > soil + 0.4f)
                top = box.max.y + 0.03f;
            var holderTransform = _growLight.transform;
            holderTransform.localPosition = new Vector3(middle.x, top, middle.z);
            holderTransform.localRotation = Quaternion.Euler(90f, 0f, 0f);   // straight down
            _growLight.range = (top - soil) * 1.6f * Mathf.Max(0.01f, transform.lossyScale.y);
        }

        // a part's mesh box in the piece's own space
        private bool PartBox(Transform part, out Bounds box)
        {
            box = new Bounds();
            var found = false;
            if (part == null)
                return false;
            foreach (var filter in part.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                    continue;
                Grow(ref box, ref found, filter.transform, filter.sharedMesh.bounds);
            }
            return found;
        }

        private void Grow(ref Bounds box, ref bool found, Transform from, Bounds local)
        {
            for (var i = 0; i < 8; i++)
            {
                var corner = local.center + Vector3.Scale(local.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var point = transform.InverseTransformPoint(from.TransformPoint(corner));
                if (found)
                    box.Encapsulate(point);
                else
                    box = new Bounds(point, Vector3.zero);
                found = true;
            }
        }

        private ItemsContainer Plants => Planter != null && Planter.storageContainer != null ? Planter.storageContainer.container : null;

        private void Update()
        {
            var built = _constructable == null || _constructable.constructed;
            if (Harvest != null)
                Harvest.enabled = built;
            if (!built)
                return;

            var plants = Plants;
            if (!_hooked && plants != null)
            {
                _hooked = true;
                plants.onRemoveItem += PlantLeft;
            }

            _sinceTick += Time.deltaTime;
            if (_sinceTick >= TickSeconds)
            {
                var seconds = _sinceTick;
                _sinceTick = 0f;
                Tick(seconds);
            }
            _sinceFit += Time.deltaTime;
            if (_sinceFit >= FitSeconds)
            {
                _sinceFit = 0f;
                FitPlants();
            }
            Show();
        }

        private void Tick(float seconds)
        {
            if (_relay == null)
                _relay = PowerSource.FindRelay(transform);
            var needsPower = GameModeUtils.RequiresPower();
            Powered = !needsPower || (_relay != null && _relay.IsPowered());

            // It never takes a base's last energy (see the water desalinator): below the reserve it rests.
            var available = _relay != null ? _relay.GetPower() : 0f;
            if (!needsPower)
                LowPower = false;
            else if (LowPower)
                LowPower = available < PowerReserve * 2f;
            else
                LowPower = available < PowerReserve;

            var plants = Plants;
            var planted = plants != null ? plants.count : 0;
            // background work only uses the base's surplus (see PowerRule)
            Resting = needsPower && PowerRule.Resting(_relay, Resting, PowerReserve);
            var working = Powered && !Resting && planted > 0;
            if (working && needsPower && _relay != null)
                _relay.ModifyPower(-PowerPerSecond * seconds, out _);

            if (Planter != null && Planter.storageContainer != null)
                Planter.storageContainer.hoverText = !Powered ? "Open Plant Grower (no power: not harvesting)"
                    : Resting ? $"Open Plant Grower ({PowerRule.Why(_relay)}: not harvesting)"
                    : "Open Plant Grower";

            if (plants != null)
            {
                // A plant can be taken out again through the planter's storage: the game's planter locks its items
                // (they are only removed by picking the plant by hand, which the glass doors are in the way of).
                if (_takeAllowed == null)
                    _takeAllowed = TakeAllowed;
                plants.isAllowedToRemove = _takeAllowed;
                foreach (InventoryItem item in plants)
                {
                    if (item == null || item.item == null)
                        continue;
                    item.isEnabled = true;
                    var plantable = item.item.GetComponent<Plantable>();
                    if (plantable != null)
                        MarkSmall(plantable);
                }
            }
            Remember();
            if (!_harvesting)
                Measure();   // the arm is parked: the room under it (and the size, while the size is being chosen)

            _sinceHarvest += seconds;
            if (working && !_harvesting && _sinceHarvest >= HarvestSeconds && HarvestHasRoom && FindRipe(out var job))
                StartCoroutine(HarvestRoutine(job));

            Save();
        }

        private bool TakeAllowed(Pickupable pickupable, bool verbose) => !_harvesting;

        private bool HarvestHasRoom => Harvest != null && Harvest.container != null && Harvest.container.HasRoomFor(2, 2);

        // ---- sizes: every plant in a grower counts as small (see Patches/PlantGrowerPatches.cs) ----

        public void MarkSmall(Plantable plantable)
        {
            if (plantable == null || plantable.size == Plantable.PlantSize.Small)
                return;
            _realSize[plantable] = plantable.size;
            plantable.size = Plantable.PlantSize.Small;
        }

        private void PlantLeft(InventoryItem item)
        {
            var plantable = item != null && item.item != null ? item.item.GetComponent<Plantable>() : null;
            if (plantable == null)
                return;
            if (_realSize.TryGetValue(plantable, out var size))
            {
                plantable.size = size;
                _realSize.Remove(plantable);
            }
            // in the planter an item goes by the name of its plant; outside it is itself again
            item.item.ResetTechTypeOverride();
        }

        public void OnProtoSerializeObjectTree(ProtobufSerializer serializer)
        {
        }

        // The game's planter sorts its plants one frame after a save has loaded, and drops any whose size does not
        // match its slot: they are marked small before that.
        public void OnProtoDeserializeObjectTree(ProtobufSerializer serializer)
        {
            var root = Planter != null && Planter.storageContainer != null && Planter.storageContainer.storageRoot != null
                ? Planter.storageContainer.storageRoot.transform : null;
            if (root == null)
                return;
            foreach (var plantable in root.GetComponentsInChildren<Plantable>(true))
                MarkSmall(plantable);
        }

        // ---- what was planted where ----

        // A pocket remembers the seed it was planted with for as long as something stands in it, so a crop that is
        // harvested whole can be planted again; and whether its plant has been seen growing here, so something that
        // was put in already grown is never taken for a crop.
        private void Remember()
        {
            var plants = Plants;
            if (plants == null || _harvesting)
                return;
            var filled = new bool[_seed.Length];
            foreach (InventoryItem item in plants)
            {
                var plantable = item != null && item.item != null ? item.item.GetComponent<Plantable>() : null;
                var slot = plantable != null ? plantable.GetSlotID() : -1;
                if (slot < 0 || slot >= _seed.Length)
                    continue;
                filled[slot] = true;
                if (_seed[slot] == TechType.None)
                    _seed[slot] = CraftData.GetTechType(item.item.gameObject);
                if (!_grew[slot])
                {
                    var growing = Slots[slot].GetComponentInChildren<GrowingPlant>();
                    if (growing != null && growing.enabled && growing.GetProgress() < 1f)
                        _grew[slot] = true;
                }
            }
            for (var slot = 0; slot < _seed.Length; slot++)
            {
                if (filled[slot])
                    continue;
                _seed[slot] = TechType.None;
                _grew[slot] = false;
            }
        }

        private void Load()
        {
            var id = Id();
            if (id == null || !Plugin.ModData.GrowerSeeds.TryGetValue(id, out var saved) || saved == null)
                return;
            for (var slot = 0; slot < _seed.Length && slot < saved.Count; slot++)
            {
                var text = saved[slot] ?? "";
                _grew[slot] = text.EndsWith("*");
                if (!TechTypeExtensions.FromString(text.TrimEnd('*'), out _seed[slot], true))
                    _seed[slot] = TechType.None;
            }
        }

        private void Save()
        {
            var id = Id();
            if (id == null)
                return;
            var list = new List<string>();
            for (var slot = 0; slot < _seed.Length; slot++)
                list.Add(_seed[slot] == TechType.None ? "" : _seed[slot].AsString() + (_grew[slot] ? "*" : ""));
            Plugin.ModData.GrowerSeeds[id] = list;
        }

        private string Id()
        {
            return _identifier != null && !string.IsNullOrEmpty(_identifier.Id) ? _identifier.Id : null;
        }

        // ---- harvesting ----

        private struct Job
        {
            public int Slot;
            public Plantable Plant;
            public PickPrefab Fruit;   // a fruit on a plant that keeps fruiting, or a plant that is picked whole
            public bool Whole;         // the plant goes with the harvest: plant the pocket again
        }

        private bool FindRipe(out Job job)
        {
            job = new Job();
            var plants = Plants;
            if (plants == null)
                return false;
            foreach (InventoryItem item in plants)
            {
                var plantable = item != null && item.item != null ? item.item.GetComponent<Plantable>() : null;
                var slot = plantable != null ? plantable.GetSlotID() : -1;
                if (slot < 0 || slot >= _seed.Length)
                    continue;
                var grown = plantable.linkedGrownPlant;
                if (grown == null)
                    continue;   // still growing

                var fruiting = grown.GetComponentInChildren<FruitPlant>();
                if (fruiting != null && fruiting.fruits != null)
                {
                    foreach (var fruit in fruiting.fruits)
                    {
                        if (fruit == null || fruit.GetPickedState() || !fruit.gameObject.activeInHierarchy)
                            continue;
                        job = new Job { Slot = slot, Plant = plantable, Fruit = fruit };
                        return true;
                    }
                    continue;   // nothing ripe on it yet
                }

                if (!_grew[slot])
                    continue;   // put in as it is, not grown here
                var pick = grown.GetComponent<PickPrefab>();
                if (pick != null && !pick.GetPickedState())
                {
                    job = new Job { Slot = slot, Plant = plantable, Fruit = pick, Whole = true };
                    return true;
                }
                if (pick == null && !plantable.isSeedling && plantable.pickupable != null)
                {
                    job = new Job { Slot = slot, Plant = plantable, Whole = true };
                    return true;
                }
            }
            return false;
        }

        private IEnumerator HarvestRoutine(Job job)
        {
            _harvesting = true;
            var seed = _seed[job.Slot];
            var from = Slots[job.Slot].localPosition;

            yield return MoveArm(Reach(from));

            var taken = false;
            if (job.Plant != null && Harvest != null && Harvest.container != null)
            {
                if (job.Fruit != null)
                {
                    // the way the game hands a picked fruit to a container
                    var result = new TaskResult<bool>();
                    yield return job.Fruit.AddToContainerAsync(Harvest.container, result);
                    if (result.Get() && job.Fruit != null)
                    {
                        job.Fruit.SetPickedUp();   // a plant picked whole frees its pocket here
                        taken = true;
                    }
                }
                else if (job.Plant.pickupable != null && Harvest.container.HasRoomFor(job.Plant.pickupable))
                {
                    // the crop is the planted item itself: it moves to the drawer, it is not made again
                    var crop = job.Plant.pickupable;
                    Planter.RemoveItem(job.Plant);
                    Harvest.container.AddItem(crop);
                    taken = true;
                }
            }

            if (taken && job.Whole && seed != TechType.None)
                yield return Replant(seed);

            if (taken && _funnel != null)
                yield return MoveArm(Reach(transform.InverseTransformPoint(_funnel.position)));
            yield return MoveArm(new Pose());

            _sinceHarvest = 0f;
            _harvesting = false;
        }

        // the same seed again, in the first free pocket (the one just emptied)
        private IEnumerator Replant(TechType seed)
        {
            var task = CraftData.GetPrefabForTechTypeAsync(seed, false);
            yield return task;
            var prefab = task.GetResult();
            var plants = Plants;
            if (prefab == null || plants == null)
                yield break;
            var pickupable = Instantiate(prefab).GetComponent<Pickupable>();
            if (pickupable == null || pickupable.GetComponent<Plantable>() == null)
            {
                if (pickupable != null)
                    Destroy(pickupable.gameObject);
                Plugin.Logger.LogWarning($"Plant Grower: {seed} cannot be planted again");
                yield break;
            }
            pickupable.Pickup(false);
            var before = FreePocket();
            plants.AddItem(pickupable);   // the planter plants whatever enters its storage
            if (before >= 0 && before < _seed.Length)
            {
                _seed[before] = seed;
                _grew[before] = false;
            }
        }

        private int FreePocket()
        {
            var plants = Plants;
            var used = new bool[_seed.Length];
            if (plants != null)
            {
                foreach (InventoryItem item in plants)
                {
                    var plantable = item != null && item.item != null ? item.item.GetComponent<Plantable>() : null;
                    var slot = plantable != null ? plantable.GetSlotID() : -1;
                    if (slot >= 0 && slot < used.Length)
                        used[slot] = true;
                }
            }
            for (var slot = 0; slot < used.Length; slot++)
                if (!used[slot])
                    return slot;
            return -1;
        }

        // ---- the arm: a rail that slides front to back, a carriage that slides along it, and three joints that all
        // turn about the piece's front-to-back axis ----

        // the pose that brings the wrist above a point given in the piece's own space
        private Pose Reach(Vector3 point)
        {
            var pose = new Pose();
            if (_carriage == null)
                return pose;
            var current = _pose;
            Apply(new Pose());   // measure from the parked pose
            var carriage = Flat(_carriage.position);
            var shoulder = Flat(_upper.position);
            var elbow = Flat(_lower.position);
            var wrist = Flat(_gripper.position);
            float upper = (elbow - shoulder).magnitude, lower = (wrist - elbow).magnitude;
            // The arm picks from above: its wrist stops over the point, most of the arm's length below the shoulder
            // (the arm is shorter than the chamber is tall, so it never reaches the soil).
            var target = new Vector2(point.x, Mathf.Max(point.y, shoulder.y - (upper + lower) * ReachDown));

            // the rail brings the arm's plane over the point
            if (_rail != null)
                pose.Depth = point.z - transform.InverseTransformPoint(_gripper.position).z;

            // the carriage goes above the point, as far as the rail lets it (it is parked at one end of its travel)
            var limit = Mathf.Abs(carriage.x);
            var slideTo = Mathf.Clamp(target.x - (shoulder.x - carriage.x), -limit, limit);
            pose.Slide = slideTo - carriage.x;
            var from = shoulder + new Vector2(pose.Slide, 0f);

            var reach = target - from;
            var distance = Mathf.Clamp(reach.magnitude, Mathf.Abs(upper - lower) + 0.01f, upper + lower - 0.01f);
            var toTarget = Mathf.Atan2(reach.y, reach.x);
            var bend = Mathf.Acos(Mathf.Clamp((upper * upper + distance * distance - lower * lower) / (2f * upper * distance), -1f, 1f));
            // of the two ways to bend, the one whose elbow points at the middle of the chamber: at either end of the
            // rail the other one would put the elbow through the side glass
            var first = toTarget + bend;
            if (Mathf.Abs(from.x + upper * Mathf.Cos(toTarget - bend)) < Mathf.Abs(from.x + upper * Mathf.Cos(first)))
                first = toTarget - bend;
            var bentElbow = from + upper * new Vector2(Mathf.Cos(first), Mathf.Sin(first));
            var aim = from + distance * new Vector2(Mathf.Cos(toTarget), Mathf.Sin(toTarget));
            var second = Mathf.Atan2(aim.y - bentElbow.y, aim.x - bentElbow.x);

            var restFirst = Mathf.Atan2(elbow.y - shoulder.y, elbow.x - shoulder.x);
            var restSecond = Mathf.Atan2(wrist.y - elbow.y, wrist.x - elbow.x);
            pose.A1 = Mathf.DeltaAngle(restFirst * Mathf.Rad2Deg, first * Mathf.Rad2Deg);
            pose.A2 = Mathf.DeltaAngle(restSecond * Mathf.Rad2Deg, second * Mathf.Rad2Deg) - pose.A1;

            // the gripper hangs straight down
            if (PartBox(_gripper, out var box))
            {
                var hang = new Vector2(box.center.x, box.center.y) - wrist;
                if (hang.sqrMagnitude > 0.0001f)
                    pose.A3 = Mathf.DeltaAngle(Mathf.Atan2(hang.y, hang.x) * Mathf.Rad2Deg, -90f) - pose.A1 - pose.A2;
            }
            Apply(current);
            return pose;
        }

        private Vector2 Flat(Vector3 world)
        {
            var local = transform.InverseTransformPoint(world);
            return new Vector2(local.x, local.y);
        }

        private IEnumerator MoveArm(Pose to)
        {
            if (_carriage == null)
            {
                yield return new WaitForSeconds(MoveSeconds * 0.5f);
                yield break;
            }
            var from = _pose;
            for (var t = 0f; t < 1f; t += Time.deltaTime / Mathf.Max(MoveSeconds, 0.1f))
            {
                var s = Mathf.SmoothStep(0f, 1f, t);
                Apply(new Pose
                {
                    Depth = Mathf.Lerp(from.Depth, to.Depth, s),
                    Slide = Mathf.Lerp(from.Slide, to.Slide, s),
                    A1 = Mathf.Lerp(from.A1, to.A1, s),
                    A2 = Mathf.Lerp(from.A2, to.A2, s),
                    A3 = Mathf.Lerp(from.A3, to.A3, s),
                });
                yield return null;
            }
            Apply(to);
            yield return new WaitForSeconds(0.25f);
        }

        private void Apply(Pose pose)
        {
            _pose = pose;
            if (_carriage == null)
                return;
            if (_rail != null)
            {
                var depth = transform.TransformVector(Vector3.forward * pose.Depth);
                _rail.localPosition = _railRest + (_rail.parent != null ? _rail.parent.InverseTransformVector(depth) : depth);
            }
            var slide = transform.TransformVector(Vector3.right * pose.Slide);
            _carriage.localPosition = _carriageRest
                + (_carriage.parent != null ? _carriage.parent.InverseTransformVector(slide) : slide);
            _upper.localRotation = _upperRest * Quaternion.AngleAxis(pose.A1, _upperAxis);
            _lower.localRotation = _lowerRest * Quaternion.AngleAxis(pose.A2, _lowerAxis);
            _gripper.localRotation = _gripperRest * Quaternion.AngleAxis(pose.A3, _gripperAxis);
        }

        // ---- keeping plants inside their pocket ----

        // The game's plants come at their own sizes, some taller than the chamber. Whatever outgrows its pocket or
        // the room under the arm is scaled down about the middle of its pocket; nothing is ever scaled up.
        private void FitPlants()
        {
            if (Slots == null)
                return;
            var plants = Plants;
            for (var i = 0; i < Slots.Length; i++)
            {
                var slot = Slots[i];
                if (slot.childCount == 0)
                    slot.localScale = Vector3.one;
                else
                    Shrink(slot, slot, slot.localPosition);
            }
            if (plants == null)
                return;
            foreach (InventoryItem item in plants)
            {
                var plantable = item != null && item.item != null ? item.item.GetComponent<Plantable>() : null;
                var index = plantable != null ? plantable.GetSlotID() : -1;
                var grown = plantable != null ? plantable.linkedGrownPlant : null;
                if (grown == null || index < 0 || index >= Slots.Length || grown.transform.IsChildOf(Slots[index]))
                    continue;
                Shrink(grown.transform, grown.transform, Slots[index].localPosition);   // a grown plant stands beside its slot, not under it
            }
        }

        // plant: what is measured; scaled: what is scaled (a slot of ours, or a grown plant standing on its own)
        private void Shrink(Transform plant, Transform scaled, Vector3 pocket)
        {
            var box = new Bounds();
            var found = false;
            foreach (var renderer in plant.GetComponentsInChildren<Renderer>())
            {
                if (!renderer.enabled || renderer is ParticleSystemRenderer)
                    continue;
                if (renderer is SkinnedMeshRenderer skinned)
                    Grow(ref box, ref found, skinned.rootBone != null ? skinned.rootBone : skinned.transform, skinned.localBounds);
                else
                {
                    var filter = renderer.GetComponent<MeshFilter>();
                    if (filter != null && filter.sharedMesh != null)
                        Grow(ref box, ref found, filter.transform, filter.sharedMesh.bounds);
                }
            }
            if (!found)
                return;
            var tall = box.max.y - pocket.y;
            var wide = 2f * Mathf.Max(box.max.x - pocket.x, pocket.x - box.min.x);
            var deep = 2f * Mathf.Max(box.max.z - pocket.z, pocket.z - box.min.z);
            var factor = 1f;
            if (tall > _freeHeight) factor = Mathf.Min(factor, _freeHeight / tall);
            if (wide > _pocketWide) factor = Mathf.Min(factor, _pocketWide / wide);
            if (deep > _pocketDeep) factor = Mathf.Min(factor, _pocketDeep / deep);
            if (factor > 0.98f)
                return;
            factor = Mathf.Max(factor, 0.05f);
            scaled.localScale *= factor;
            if (!IsSlot(scaled))
            {
                // not a slot of ours: keep its foot on the pocket while it shrinks
                var at = transform.TransformPoint(pocket);
                scaled.position = at + (scaled.position - at) * factor;
            }
        }

        private bool IsSlot(Transform candidate)
        {
            foreach (var slot in Slots)
                if (slot == candidate)
                    return true;
            return false;
        }

        // ---- what is seen ----

        private void Show()
        {
            var lit = Powered && !LowPower;
            _glow?.Set(lit ? 1f : 0f);
            if (_growLight != null)
            {
                _growLight.color = GrowLightColor;
                _growLight.intensity = GrowLightIntensity;
                _growLight.enabled = lit;
            }

            var planterOpen = Planter != null && Planter.storageContainer != null && Planter.storageContainer.GetOpen();
            if (_doorLeft != null)
            {
                _doorLeft.Open = planterOpen;
                _doorLeft.Update(DoorSpeed);
            }
            if (_doorRight != null)
            {
                _doorRight.Open = planterOpen;
                _doorRight.Update(DoorSpeed);
            }

            if (_drawer != null)
            {
                var open = Harvest != null && Harvest.GetOpen();
                _drawerNow = Mathf.Lerp(_drawerNow, open ? 1f : 0f, 1f - Mathf.Exp(-DoorSpeed * Time.deltaTime));
                if ((open || _drawerNow > 0.001f) && PartBox(_drawer, out var box))
                {
                    // out along the piece's front; measured without the drawer's own travel, which runs along it
                    var travel = transform.TransformVector(Vector3.forward * box.size.z * DrawerOut * _drawerNow);
                    _drawer.localPosition = _drawerClosed
                        + (_drawer.parent != null ? _drawer.parent.InverseTransformVector(travel) : travel);
                }
            }

            if (_needle != null)
            {
                // how full the harvest drawer is
                var container = Harvest != null ? Harvest.container : null;
                var cells = PlantGrowerCells(container);
                _needleNow = Mathf.Lerp(_needleNow, lit ? cells : 0f, 1f - Mathf.Exp(-3f * Time.deltaTime));
                _needle.localRotation = _needleRest * Quaternion.AngleAxis(NeedleSweep * _needleNow, _needleAxis);
            }

            if (_display == null && _cropSpots.Count > 0 && Harvest != null && Harvest.container != null)
                _display = new StoredItemDisplay(Harvest.container, _cropSpots.ToArray(), transform) { MaxSizeOfSpacing = CropSize };
            _display?.Refresh();
        }

        // the share of the drawer's cells that are taken
        private static float PlantGrowerCells(ItemsContainer container)
        {
            if (container == null)
                return 0f;
            var taken = 0;
            foreach (InventoryItem item in container)
                if (item != null)
                    taken += item.width * item.height;
            var all = Mathf.Max(1, container.sizeX * container.sizeY);
            return Mathf.Clamp01(taken / (float)all);
        }

        private void OnDestroy()
        {
            var plants = Plants;
            if (_hooked && plants != null)
                plants.onRemoveItem -= PlantLeft;
            _display?.Release();
        }
    }
}
#endif
