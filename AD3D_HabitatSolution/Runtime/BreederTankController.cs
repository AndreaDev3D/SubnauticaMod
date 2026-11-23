using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Breeder Tank. Fish put into its tank swim there (the game's own aquarium component shows them); on power,
    // every kind that has at least two in the tank breeds, and the young go straight into the catch drawer.
    public class BreederTankController : MonoBehaviour
    {
        // set per prefab in Plugin.cs
        public float BreedSeconds = 300f;      // one young fish
        public float PowerPerSecond = 0.2f;    // while a pair is breeding
        public float PowerReserve = 25f;       // it stops below this much base energy, and restarts above twice it
        public float TickSeconds = 1f;
        public float SwimSpeed = 0.35f;        // how fast the fish go round, in laps of their own loop per ten seconds
        public float SwimMargin = 0.14f;       // kept free between a fish's path and the glass, in the piece's own units
        public float DoorSpeed = 6f;
        public float HatchAngle = 70f;
        public float DrawerOut = 0.655f;       // how far the drawer comes out, as a share of its own depth
        public float NeedleSweep = 240f;
        public float CatchSize = 0.85f;        // the biggest a fish is shown in the drawer, as a share of the room between two
        public Color WaterTint = new Color(0.30f, 0.62f, 0.95f, 0.45f);
        public Color GlassTint = new Color(0.75f, 0.92f, 1f, 0.10f);

        public string WaterName = "HB_Water";
        public string GlassName = "HB_Glass";
        public string HatchName = "HB_Hatch";
        public string DrawerName = "HB_Drawer";
        public string CatchPrefix = "HB_Catch";   // HB_Catch1 .. : where caught fish lie in the drawer
        public string NeedleName = "HB_Needle";

        // set on the prefab in BreederTank
        public StorageContainer Tank;
        public StorageContainer Catch;
        public Transform[] Tracks;   // what the aquarium hangs its fish on; this moves them

        // every breeder in the loaded world, for the Kitchen's pantry
        public static readonly List<BreederTankController> All = new List<BreederTankController>();

        public bool Powered { get; private set; } = true;
        public bool LowPower { get; private set; }
        public bool Resting { get; private set; }   // the base holds less than half: no breeding
        public bool Breeding { get; private set; }
        public float Progress { get; private set; }

        private PrefabIdentifier _identifier;
        private Constructable _constructable;
        private PowerRelay _relay;
        private GlowControl _glow;
        private Transform _hatch;
        private Quaternion _hatchShut, _hatchOpen;
        private Transform _drawer, _needle;
        private Vector3 _drawerClosed;
        private float _drawerNow, _needleNow;
        private Quaternion _needleRest;
        private Vector3 _needleAxis;
        private readonly List<Transform> _catchSpots = new List<Transform>();
        private StoredItemDisplay _display;
        private Transform _waterPart;
        private Bounds _water;
        private bool _hasWater;
        private float _sinceTick;
        private int _turn;
        private bool _spawning;

        private void OnEnable() => All.Add(this);

        private void OnDisable() => All.Remove(this);

        private void Start()
        {
            _identifier = GetComponent<PrefabIdentifier>();
            _constructable = GetComponent<Constructable>();
            _drawer = FindPart(DrawerName);
            if (_drawer != null)
                _drawerClosed = _drawer.localPosition;
            _needle = FindPart(NeedleName);
            if (_needle != null)
            {
                _needleRest = _needle.localRotation;
                _needleAxis = _needle.InverseTransformDirection(transform.forward);   // clockwise as seen from the front
            }
            for (var i = 1; i <= 12; i++)
            {
                var spot = FindPart($"{CatchPrefix}{i}");
                if (spot == null)
                    break;
                _catchSpots.Add(spot);
            }
            // The feeding hatch lies on top of the hood, hinged along its back edge: it opens whichever way lifts
            // its middle (the usual "away from the unit" test of a door cannot tell the two ways apart on a lid).
            _hatch = FindPart(HatchName);
            if (_hatch != null)
            {
                _hatchShut = _hatch.localRotation;
                var sign = 1f;
                if (PartBox(_hatch, out var lid))
                {
                    var arm = transform.TransformPoint(lid.center) - _hatch.position;
                    var one = Vector3.Dot(Quaternion.AngleAxis(HatchAngle, transform.right) * arm, transform.up);
                    var other = Vector3.Dot(Quaternion.AngleAxis(-HatchAngle, transform.right) * arm, transform.up);
                    sign = one >= other ? 1f : -1f;
                }
                _hatchOpen = _hatchShut * Quaternion.AngleAxis(HatchAngle * sign, _hatch.InverseTransformDirection(transform.right));
            }

            if (transform.childCount > 0)
                _glow = new GlowControl(transform.GetChild(0).gameObject);
            var water = FindPart(WaterName);
            _waterPart = water;
            if (water != null)
            {
                _hasWater = PartBox(water, out _water);
                foreach (var renderer in water.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (var material in renderer.materials)
                    {
                        if (material == null)
                            continue;
                        Nautilus.Utility.MaterialUtils.SetMaterialTransparent(material, true);
                        if (material.HasProperty("_Color"))
                            material.color = WaterTint;
                        material.renderQueue = 3100;   // behind the glass, as in the water desalinator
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

            var id = Id();
            if (id != null && Plugin.ModData.BreederProgress.TryGetValue(id, out var saved))
                Progress = Mathf.Clamp01(saved);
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

        // a part's mesh box in the piece's own space
        private bool PartBox(Transform part, out Bounds box)
        {
            box = new Bounds();
            var found = false;
            foreach (var filter in part.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                    continue;
                var local = filter.sharedMesh.bounds;
                for (var i = 0; i < 8; i++)
                {
                    var corner = local.center + Vector3.Scale(local.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var point = transform.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    if (found)
                        box.Encapsulate(point);
                    else
                        box = new Bounds(point, Vector3.zero);
                    found = true;
                }
            }
            return found;
        }

        private void Update()
        {
            var built = _constructable == null || _constructable.constructed;
            if (Catch != null)
                Catch.enabled = built;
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
            Swim();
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

        private bool CatchHasRoom => Catch != null && Catch.container != null && Catch.container.HasRoomFor(1, 1);

        // the kinds that have at least two in the tank, in a steady order
        private List<TechType> Pairs()
        {
            var counts = new Dictionary<TechType, int>();
            var order = new List<TechType>();
            var container = Tank != null ? Tank.container : null;
            if (container != null)
            {
                foreach (InventoryItem item in container)
                {
                    if (item == null || item.item == null)
                        continue;
                    var techType = item.item.GetTechType();
                    counts.TryGetValue(techType, out var count);
                    counts[techType] = count + 1;
                    if (count == 1)
                        order.Add(techType);
                }
            }
            order.Sort((a, b) => ((int)a).CompareTo((int)b));
            return order;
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

            if (_waterPart != null)
                _hasWater = PartBox(_waterPart, out _water);   // follows the size while it is being chosen

            var pairs = Pairs();
            Breeding = Powered && !Resting && pairs.Count > 0 && CatchHasRoom;
            if (Tank != null)
                Tank.hoverText = !Powered ? "Open Breeder Tank (no power: not breeding)"
                    : Resting ? $"Open Breeder Tank ({PowerRule.Why(_relay)}: not breeding)"
                    : "Open Breeder Tank";
            if (pairs.Count == 0)
                Progress = 0f;
            if (Breeding && !_spawning)
            {
                if (needsPower && _relay != null)
                    _relay.ModifyPower(-PowerPerSecond * seconds, out _);
                Progress += seconds / Mathf.Max(BreedSeconds, 1f);
                if (Progress >= 1f)
                {
                    Progress = 0f;
                    _turn = (_turn + 1) % pairs.Count;
                    StartCoroutine(Born(pairs[_turn]));
                }
            }

            var id = Id();
            if (id != null)
                Plugin.ModData.BreederProgress[id] = Progress;
        }

        // one young fish of that kind, straight into the catch drawer
        private IEnumerator Born(TechType techType)
        {
            _spawning = true;
            var task = CraftData.GetPrefabForTechTypeAsync(techType, false);
            yield return task;
            var prefab = task.GetResult();
            if (prefab != null && CatchHasRoom)
            {
                var pickupable = Instantiate(prefab).GetComponent<Pickupable>();
                if (pickupable != null)
                {
                    pickupable.Pickup(false);
                    Catch.container.UnsafeAdd(new InventoryItem(pickupable));
                }
            }
            _spawning = false;
        }

        // The aquarium component hangs each fish on one of the tracks; here the tracks go round inside the water,
        // each on its own loop, nose first.
        private void Swim()
        {
            if (Tracks == null || !_hasWater)
                return;
            var half = _water.extents - Vector3.one * SwimMargin;
            half = new Vector3(Mathf.Max(half.x, 0.02f), Mathf.Max(half.y, 0.02f), Mathf.Max(half.z, 0.02f));
            var time = Time.time * SwimSpeed * 0.628f;
            for (var i = 0; i < Tracks.Length; i++)
            {
                var track = Tracks[i];
                if (track == null || track.childCount == 0)
                    continue;
                // different loops: phase, direction, size and height all depend on the track's number
                var phase = i * 2.399f;
                var turn = (i % 2 == 0 ? 1f : -1f) * (0.8f + 0.11f * (i % 4));
                var a = time * turn + phase;
                var wide = half.x * (0.55f + 0.45f * Mathf.Sin(phase * 1.7f) * Mathf.Sin(phase * 1.7f));
                var deep = half.z * (0.5f + 0.5f * Mathf.Cos(phase * 0.9f) * Mathf.Cos(phase * 0.9f));
                var height = half.y * 0.8f * Mathf.Sin(phase * 3.1f) + half.y * 0.15f * Mathf.Sin(a * 0.7f + phase);
                var position = _water.center + new Vector3(wide * Mathf.Cos(a), height, deep * Mathf.Sin(a));
                var heading = new Vector3(-wide * Mathf.Sin(a) * turn, 0f, deep * Mathf.Cos(a) * turn);
                // in the world: the tracks' own parent may be scaled while the size is being chosen
                track.position = transform.TransformPoint(position);
                if (heading.sqrMagnitude > 0.00001f)
                    track.rotation = transform.rotation * Quaternion.LookRotation(heading.normalized, Vector3.up);
            }
        }

        private void Show()
        {
            _glow?.Set(Powered && !LowPower ? 1f : 0f);

            if (_hatch != null)
            {
                var open = Tank != null && Tank.GetOpen();
                _hatch.localRotation = Quaternion.Slerp(_hatch.localRotation, open ? _hatchOpen : _hatchShut,
                    1f - Mathf.Exp(-DoorSpeed * Time.deltaTime));
            }

            if (_drawer != null)
            {
                var open = Catch != null && Catch.GetOpen();
                _drawerNow = Mathf.Lerp(_drawerNow, open ? 1f : 0f, 1f - Mathf.Exp(-DoorSpeed * Time.deltaTime));
                if ((open || _drawerNow > 0.001f) && PartBox(_drawer, out var box))
                {
                    var travel = transform.TransformVector(Vector3.forward * box.size.z * DrawerOut * _drawerNow);
                    _drawer.localPosition = _drawerClosed
                        + (_drawer.parent != null ? _drawer.parent.InverseTransformVector(travel) : travel);
                }
            }

            if (_needle != null)
            {
                // how far the next young fish is
                var target = Powered && Breeding ? Progress : 0f;
                _needleNow = Mathf.Lerp(_needleNow, target, 1f - Mathf.Exp(-3f * Time.deltaTime));
                _needle.localRotation = _needleRest * Quaternion.AngleAxis(NeedleSweep * _needleNow, _needleAxis);
            }

            if (_display == null && _catchSpots.Count > 0 && Catch != null && Catch.container != null)
                _display = new StoredItemDisplay(Catch.container, _catchSpots.ToArray(), transform) { MaxSizeOfSpacing = CatchSize };
            _display?.Refresh();
        }

        private string Id()
        {
            return _identifier != null && !string.IsNullOrEmpty(_identifier.Id) ? _identifier.Id : null;
        }

        private void OnDestroy()
        {
            _display?.Release();
        }
    }
}
