#if SN
using HarmonyLib;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Toilet's moving parts. Sitting is the game's own (the Swivel Chair's Bench, see BathroomSet).
    //  - lid: opens when the player comes near or sits, shuts when they walk away
    //  - flush button: dips and comes back when the player stands up
    public class ToiletController : MonoBehaviour
    {
        // set on the prefab in BathroomSet: the model is not the first child here (the chair's own objects are)
        public Transform Model;

        public string LidName = "HT_Lid";
        public string ButtonName = "HT_Button";
        public string SitName = "HT_Sit";
        public string FrontName = "HT_Front";

        public float LidAngle = 95f;
        public float LidSpeed = 5f;
        public float LidReach = 2.5f;       // metres: the lid opens when the player is nearer than this
        public float ButtonDip = 0.010f;    // metres
        public float ButtonSeconds = 0.6f;  // down and back up

        private static readonly AccessTools.FieldRef<Bench, bool> Sitting =
            AccessTools.FieldRefAccess<Bench, bool>("isSitting");

        private Bench _bench;
        private LiftingPart _lid;
        private Transform _button;
        private Vector3 _buttonRest;
        private float _buttonLeft;
        private bool _wasSitting;

        private void Start()
        {
            _bench = GetComponentInChildren<Bench>(true);
            var lid = PartTools.Find(Model, LidName);
            if (lid != null)
                _lid = new LiftingPart(transform, lid, transform.right, LidAngle);
            _button = PartTools.Find(Model, ButtonName);
            if (_button != null)
                _buttonRest = _button.localPosition;
        }

        private void Update()
        {
            var sitting = false;
            try
            {
                sitting = _bench != null && Sitting(_bench);
            }
            catch (System.Exception)
            {
                _bench = null;   // the game changed: no sitting state, the lid still follows distance
            }

            if (_lid != null)
            {
                var near = false;
                if (Player.main != null)
                {
                    var away = Player.main.transform.position - transform.position;
                    near = Vector3.ProjectOnPlane(away, transform.up).sqrMagnitude < LidReach * LidReach && Mathf.Abs(Vector3.Dot(away, transform.up)) < 2.5f;
                }
                _lid.Open = sitting || near;
                _lid.Update(LidSpeed);
            }

            if (_wasSitting && !sitting)
                _buttonLeft = ButtonSeconds;   // stood up: flush
            _wasSitting = sitting;

            if (_button != null)
            {
                var dip = 0f;
                if (_buttonLeft > 0f)
                {
                    _buttonLeft -= Time.deltaTime;
                    var t = 1f - Mathf.Clamp01(_buttonLeft / ButtonSeconds);   // 0 .. 1 over the press
                    dip = t < 0.3f ? t / 0.3f : t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
                }
                // down along the toilet's own vertical, the same 10 mm whatever the model's import scale
                var down = _button.parent != null ? _button.parent.InverseTransformVector(-transform.up * ButtonDip) : -Vector3.up * ButtonDip;
                _button.localPosition = _buttonRest + down * Mathf.Clamp01(dip);
            }
        }
    }
}
#endif
