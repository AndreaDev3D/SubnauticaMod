using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Shower Cabin. Nothing to click:
    //  - door: swings out when the player is within about 2 m, inside or out, and shuts when they walk away
    //  - water: while the player stands in the tray under the head and the base has more than a small reserve, a cone
    //    of drops falls from HX_Head to the tray with a light haze, the valve is turned and the hood light is on; it
    //    draws 0.2 energy a second and stops when the player steps out or the power fails
    //  - sound: none (no running-water sound could be verified in the game's code, see docs/furniture.md)
    // The spray uses one of the game's own particle materials (DesalinatorController.FindBubbleMaterial). When none
    // is found there is no spray, one log line says so, and everything else works.
    public class ShowerController : MonoBehaviour
    {
        public float PowerPerSecond = 0.2f;
        public float PowerReserve = 25f;     // it stops below this much base energy, and starts again above twice it
        public float DoorReach = 2f;         // metres from the tray centre
        public float StandRadius = 0.45f;    // metres from the tray centre, sideways
        public float DoorAngle = 95f;
        public float DoorSpeed = 5f;
        public float ValveTurn = 90f;
        public float ValveSpeed = 6f;
        public float DropSpeed = 2.2f;       // metres a second, out of the head
        public float DropsPerSecond = 240f;
        public float SprayAngle = 11f;       // degrees, half the cone
        public Color LightColor = new Color(1f, 0.95f, 0.86f);
        public float LightIntensity = 0.9f;
        public float LightRange = 2.6f;
        public Color GlassTint = new Color(0.75f, 0.92f, 1f, 0.10f);

        public string DoorName = "HX_Door";
        public string ValveName = "HX_Valve";
        public string HeadName = "HX_Head";
        public string StandName = "HX_Stand";
        public string TopName = "HX_Top";

        public bool Running { get; private set; }

        private Constructable _constructable;
        private PowerRelay _relay;
        private HingedDoor _door;
        private Transform _valve, _head, _stand, _top;
        private Quaternion _valveShut, _valveOpen;
        private bool _lowPower;
        private float _sinceTick;
        private GlowControl _glow;
        private Light _light;
        private ParticleSystem _spray, _haze;
        private bool _sprayTried;

        private void Start()
        {
            _constructable = GetComponent<Constructable>();
            var model = PartTools.ModelOf(transform);
            _door = HingedDoor.Find(transform, DoorName, transform.up, DoorAngle);   // swings away from the cabin: outward
            _head = PartTools.Find(model, HeadName);
            _stand = PartTools.Find(model, StandName);
            _top = PartTools.Find(model, TopName);
            if (_head == null || _stand == null)
                Plugin.Logger.LogWarning($"Shower Cabin: '{HeadName}' or '{StandName}' is not in the model: no water");
            _valve = PartTools.Find(model, ValveName);
            if (_valve != null)
            {
                // the valve faces into the cabin: it turns about the line from it to the tray centre
                var axis = _stand != null ? Vector3.ProjectOnPlane(_stand.position - _valve.position, transform.up) : Vector3.zero;
                if (axis.sqrMagnitude < 0.0001f)
                    axis = transform.forward;
                _valveShut = _valve.localRotation;
                _valveOpen = _valveShut * Quaternion.AngleAxis(ValveTurn, _valve.InverseTransformDirection(axis.normalized));
            }
            if (model != null)
            {
                _glow = new GlowControl(model.gameObject);
                PartTools.TintGlass(model.gameObject, GlassTint);
            }

            var holder = new GameObject("HoodLight");
            holder.transform.SetParent(transform, false);
            _light = holder.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.shadows = LightShadows.None;
            _light.enabled = false;
        }

        // how much bigger than delivered the cabin is in the world (the size option, and any scale of the piece)
        private float Scale => Mathf.Max(0.01f, transform.lossyScale.y * ModelScale());

        // the model's own size factor (the temporary size option scales the model, not the root)
        private float ModelScale()
        {
            var model = PartTools.ModelOf(transform);
            return model != null ? Mathf.Max(0.01f, model.localScale.y / Mathf.Max(0.0001f, _modelBaseScale)) : 1f;
        }

        private float _modelBaseScale = -1f;

        private void Awake()
        {
            var model = PartTools.ModelOf(transform);
            var size = GetComponent<SizeTest>();
            // the model's scale as delivered: what the size option multiplies
            _modelBaseScale = size != null && size.BaseScales != null && size.BaseScales.Length > 0 ? size.BaseScales[0].y
                : model != null ? model.localScale.y : 1f;
        }

        private bool PlayerInside()
        {
            if (_head == null || _stand == null || Player.main == null)
                return false;
            var player = Player.main.transform.position;
            var away = Vector3.ProjectOnPlane(player - _stand.position, transform.up);
            if (away.magnitude > StandRadius * Scale)
                return false;
            var height = Vector3.Dot(player - _stand.position, transform.up);
            return height > -0.5f && height < Vector3.Dot(_head.position - _stand.position, transform.up) + 0.5f;
        }

        private void Update()
        {
            var built = _constructable == null || _constructable.constructed;
            var needsPower = PartTools.NeedsPower();
            if (_relay == null)
                _relay = PowerSource.FindRelay(transform);
            var power = _relay != null ? _relay.GetPower() : 0f;
            if (!needsPower)
                _lowPower = false;
            else if (_relay == null || !_relay.IsPowered())
                _lowPower = true;
            else
                _lowPower = _lowPower ? power < PowerReserve * 2f : power < PowerReserve;

            var inside = built && PlayerInside();
            Running = inside && !_lowPower;

            if (Running && needsPower)
            {
                _sinceTick += Time.deltaTime;
                if (_sinceTick >= 0.5f)
                {
                    _relay.ModifyPower(-PowerPerSecond * _sinceTick, out _);
                    _sinceTick = 0f;
                }
            }
            else
                _sinceTick = 0f;

            if (_door != null)
            {
                var near = false;
                if (built && Player.main != null)
                {
                    var centre = _stand != null ? _stand.position : transform.position;
                    var away = Player.main.transform.position - centre;
                    near = Vector3.ProjectOnPlane(away, transform.up).magnitude < DoorReach * Scale && Mathf.Abs(Vector3.Dot(away, transform.up)) < 2.5f;
                }
                _door.Open = near;
                _door.Update(DoorSpeed);
            }
            if (_valve != null)
                _valve.localRotation = Quaternion.Slerp(_valve.localRotation, Running ? _valveOpen : _valveShut, 1f - Mathf.Exp(-ValveSpeed * Time.deltaTime));

            if (_light != null)
            {
                var at = _top != null ? _top : _head;
                if (at != null)
                    _light.transform.position = at.position - transform.up * 0.05f;
                _light.color = LightColor;
                _light.intensity = LightIntensity;
                _light.range = LightRange * Scale;
                _light.enabled = Running;
            }
            var powered = !needsPower || (_relay != null && _relay.IsPowered());
            _glow?.Set(powered ? 1f : 0f);

            ShowWater();
        }

        private void ShowWater()
        {
            if (_head == null || _stand == null)
                return;
            if (_spray == null)
            {
                if (!Running || _sprayTried)
                    return;
                _sprayTried = true;   // one look, the first time the water runs
                var material = DesalinatorController.FindBubbleMaterial("Shower Cabin", "the spray and haze");
                if (material == null)
                {
                    Plugin.Logger.LogWarning("Shower Cabin: no particle material of the game was found: the shower runs without a visible spray");
                    return;
                }
                _spray = MakeSpray(material);
                _haze = MakeHaze(material);
            }

            // the drops fall from the head to the tray: they live as long as that fall takes
            var fall = Mathf.Max(0.2f, Vector3.Dot(_head.position - _stand.position, transform.up));
            const float gravity = 9.81f * 0.5f;
            var speed = DropSpeed * Scale;
            var lifetime = (-speed + Mathf.Sqrt(speed * speed + 2f * gravity * fall)) / gravity;
            _spray.transform.position = _head.position;
            _spray.transform.rotation = Quaternion.LookRotation(-transform.up, transform.forward);
            var main = _spray.main;
            main.startLifetime = Mathf.Max(0.1f, lifetime);
            main.startSpeed = speed;
            SetEmitting(_spray, Running);

            _haze.transform.position = Vector3.Lerp(_stand.position, _head.position, 0.55f);
            _haze.transform.rotation = transform.rotation;
            var shape = _haze.shape;
            // in the haze's own space, which is the piece's: world sizes divided by the piece's scale
            var across = StandRadius * 1.6f * Scale;
            shape.scale = new Vector3(across, fall * 0.7f, across) / Mathf.Max(0.01f, transform.lossyScale.y);
            SetEmitting(_haze, Running);
        }

        private static void SetEmitting(ParticleSystem system, bool on)
        {
            var emission = system.emission;
            if (emission.enabled != on)
                emission.enabled = on;
        }

        // set up the way the Water Desalinator's bubbles are (DesalinatorController.MakeBubbles)
        private ParticleSystem MakeSpray(Material material)
        {
            var holder = new GameObject("ShowerSpray");
            holder.transform.SetParent(transform, false);
            holder.layer = gameObject.layer;
            var spray = holder.AddComponent<ParticleSystem>();
            spray.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = spray.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startSize = new ParticleSystem.MinMaxCurve(0.010f, 0.022f);
            main.startColor = new Color(0.85f, 0.93f, 1f, 0.55f);
            main.gravityModifier = 0.5f;
            main.maxParticles = 800;

            var emission = spray.emission;
            emission.rateOverTime = DropsPerSecond;
            emission.enabled = false;

            var shape = spray.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = SprayAngle;
            shape.radius = 0.05f;

            var renderer = holder.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;   // falling drops read as short streaks
            renderer.velocityScale = 0.03f;
            renderer.lengthScale = 1.5f;
            renderer.sharedMaterial = material;
            renderer.sortingFudge = -2f;   // in front of the glass

            spray.Play(true);
            return spray;
        }

        // a few large, faint, slow puffs filling the cabin: a light steam haze
        private ParticleSystem MakeHaze(Material material)
        {
            var holder = new GameObject("ShowerHaze");
            holder.transform.SetParent(transform, false);
            holder.layer = gameObject.layer;
            var haze = holder.AddComponent<ParticleSystem>();
            haze.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = haze.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startSpeed = 0f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
            main.startColor = new Color(1f, 1f, 1f, 0.05f);
            main.maxParticles = 40;

            var emission = haze.emission;
            emission.rateOverTime = 7f;
            emission.enabled = false;

            var shape = haze.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(0.7f, 1f, 0.7f);

            var velocity = haze.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.Local;
            velocity.x = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);
            velocity.y = new ParticleSystem.MinMaxCurve(0.04f, 0.10f);
            velocity.z = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);

            var size = haze.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.4f));

            var renderer = holder.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = material;
            renderer.sortingFudge = -1f;

            haze.Play(true);
            return haze;
        }

        private void OnDisable()
        {
            if (_light != null)
                _light.enabled = false;
        }
    }
}
