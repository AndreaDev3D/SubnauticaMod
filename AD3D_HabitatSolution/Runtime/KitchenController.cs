using FMODUnity;
using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Kitchen's moving and glowing parts. The cooking itself is the game's GhostCrafter (see KitchenStation).
    //  - oven door: open while the station is in use and nothing is cooking, shut while it cooks
    //  - cupboard doors: open while their storage is open
    //  - glow: off without power; the hob rings, oven and screens pulse while it cooks
    //  - sounds: the Fabricator's open, close and working sounds
    public class KitchenController : MonoBehaviour, ICraftPantry
    {
        // set on the prefab in KitchenStation
        public StorageContainer CupboardLeft;
        public StorageContainer CupboardRight;
        public FMODAsset OpenSound;
        public FMODAsset CloseSound;
        public StudioEventEmitter CookLoop;

        public string OvenDoorName = "HK_OvenDoor";
        public string LeftDoorName = "HK_DoorL";
        public string RightDoorName = "HK_DoorR";
        public float OvenDoorAngle = 80f;
        public float CupboardDoorAngle = 100f;
        public float DoorSpeed = 6f;

        private static readonly AccessTools.FieldRef<GhostCrafter, bool> Opened =
            AccessTools.FieldRefAccess<GhostCrafter, bool>("_opened");

        private GhostCrafter _crafter;
        private CrafterLogic _logic;
        private Constructable _constructable;
        private PowerRelay _relay;
        private HingedDoor _oven, _left, _right;
        private GlowControl _glow;
        private bool _wasOpened;
        private readonly List<ItemsContainer> _pantry = new List<ItemsContainer>();
        private float _pantryTime = -10f;

        // Where the Kitchen may take ingredients from besides the player's inventory: its two cupboards and every
        // Habitat fridge, water desalinator, breeder tank (its catch drawer), laboratory cupboard and plant grower (its
        // harvest drawer) in the same base or sub (see Patches/KitchenPantryPatches.cs). Refreshed twice a second.
        public List<ItemsContainer> Pantry()
        {
            if (Time.unscaledTime - _pantryTime < 0.5f)
                return _pantry;
            _pantryTime = Time.unscaledTime;
            _pantry.Clear();
            if (CupboardLeft != null && CupboardLeft.container != null) _pantry.Add(CupboardLeft.container);
            if (CupboardRight != null && CupboardRight.container != null) _pantry.Add(CupboardRight.container);

            var home = GetComponentInParent<SubRoot>();
            foreach (var fridge in FridgeController.All)
            {
                if (fridge == null || fridge.Container == null)
                    continue;
                var sameHome = home != null
                    ? fridge.GetComponentInParent<SubRoot>() == home
                    : (fridge.transform.position - transform.position).sqrMagnitude < 20f * 20f;
                if (sameHome)
                    _pantry.Add(fridge.Container);
            }
            foreach (var desalinator in DesalinatorController.All)
            {
                if (desalinator == null || desalinator.Store == null || desalinator.Store.container == null)
                    continue;
                var sameHome = home != null
                    ? desalinator.GetComponentInParent<SubRoot>() == home
                    : (desalinator.transform.position - transform.position).sqrMagnitude < 20f * 20f;
                if (sameHome)
                    _pantry.Add(desalinator.Store.container);
            }
            foreach (var breeder in BreederTankController.All)
            {
                if (breeder == null || breeder.Catch == null || breeder.Catch.container == null)
                    continue;
                var sameHome = home != null
                    ? breeder.GetComponentInParent<SubRoot>() == home
                    : (breeder.transform.position - transform.position).sqrMagnitude < 20f * 20f;
                if (sameHome)
                    _pantry.Add(breeder.Catch.container);
            }
            foreach (var lab in LaboratoryController.All)
            {
                if (lab == null || lab.Cupboard == null || lab.Cupboard.container == null)
                    continue;
                var sameHome = home != null
                    ? lab.GetComponentInParent<SubRoot>() == home
                    : (lab.transform.position - transform.position).sqrMagnitude < 20f * 20f;
                if (sameHome)
                    _pantry.Add(lab.Cupboard.container);
            }
#if SN
            foreach (var grower in PlantGrowerController.All)
            {
                if (grower == null || grower.Harvest == null || grower.Harvest.container == null)
                    continue;
                var sameHome = home != null
                    ? grower.GetComponentInParent<SubRoot>() == home
                    : (grower.transform.position - transform.position).sqrMagnitude < 20f * 20f;
                if (sameHome)
                    _pantry.Add(grower.Harvest.container);
            }
#endif
            return _pantry;
        }

        private void Start()
        {
            _crafter = GetComponent<GhostCrafter>();
            _logic = GetComponent<CrafterLogic>();
            _constructable = GetComponent<Constructable>();

            // "outward" is measured against the kitchen itself: the model child is turned by the FBX import, so its
            // own up axis is not the kitchen's
            _oven = HingedDoor.Find(transform, OvenDoorName, transform.right, OvenDoorAngle);
            _left = HingedDoor.Find(transform, LeftDoorName, transform.up, CupboardDoorAngle);
            _right = HingedDoor.Find(transform, RightDoorName, transform.up, CupboardDoorAngle);
            _glow = new GlowControl(transform.GetChild(0).gameObject);
        }

        private void Update()
        {
            var built = _constructable == null || _constructable.constructed;
            if (CupboardLeft != null) CupboardLeft.enabled = built;
            if (CupboardRight != null) CupboardRight.enabled = built;

            var opened = built && _crafter != null && Opened(_crafter);
            var cooking = built && _logic != null && _logic.inProgress;

            if (_oven != null) { _oven.Open = opened && !cooking; _oven.Update(DoorSpeed); }
            if (_left != null) { _left.Open = CupboardLeft != null && CupboardLeft.GetOpen(); _left.Update(DoorSpeed); }
            if (_right != null) { _right.Open = CupboardRight != null && CupboardRight.GetOpen(); _right.Update(DoorSpeed); }

            if (opened != _wasOpened)
            {
                _wasOpened = opened;
                var sound = opened ? OpenSound : CloseSound;
                if (sound != null)
                    FMODUWE.PlayOneShot(sound, transform.position);
            }

            if (CookLoop != null && CookLoop.IsPlaying() != cooking)
            {
                if (cooking) CookLoop.Play();
                else CookLoop.Stop();
            }

            if (_relay == null)
                _relay = GetComponentInParent<PowerRelay>();
#if SN
            var needsPower = GameModeUtils.RequiresPower();
#else
            var needsPower = GameModeManager.GetOption<bool>(GameOption.TechnologyRequiresPower);
#endif
            var powered = !needsPower || (_relay != null && _relay.IsPowered());
            if (!powered)
                _glow.Set(0f);
            else
                _glow.Set(1f, cooking ? 1.5f + 0.5f * Mathf.Sin(Time.time * 5f) : 1f);
        }
    }
}
