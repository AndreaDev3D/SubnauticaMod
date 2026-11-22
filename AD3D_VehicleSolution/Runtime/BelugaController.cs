#if SN
using AD3D_VehicleSolution.Data;
using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Runtime
{
    // Everything the Beluga does on top of the game's Seamoth: the model's moving parts, the pilot's eye at VB_Eye,
    // the exit at VB_Exit, and keeping the Seamoth's own renderers, colliders and moved points the way the conversion
    // left them. The fields are set by BelugaConversion on the prefab (Instantiate copies them to every Beluga).
    public class BelugaController : MonoBehaviour
    {
        public SeaMoth seamoth;
        public Transform art, model, hull;
        public Transform hatch, thrusterL, thrusterR, propL, propR, stickL, stickR, storageLid;
        public Transform eye, exit, seat;
        public StorageContainer cargo;
        public Renderer[] hiddenRenderers;
        public Collider[] hiddenColliders;
        public Canvas[] hiddenCanvases;
        public Transform[] pinned;          // points the conversion moved, kept at pinnedLocal (vehicle space)
        public Vector3[] pinnedLocal;
        public Transform[] followSeat;      // moved together with the seat when the eye is corrected

        public static bool Is(Component c) => c != null && c.GetComponent<BelugaController>() != null;

        // where the seat must be for the camera to sit at VB_Eye (vehicle space), measured once and used by every
        // Beluga for the rest of the session
        private static bool _learnedSeat;
        private static Vector3 _learnedSeatLocal;

        private static readonly HashSet<string> Said = new HashSet<string>();

        private static void Once(string key, string line, bool warning = false)
        {
            if (!Said.Add(key))
                return;
            if (warning)
                Plugin.Logger.LogWarning("Beluga: " + line);
            else
                Plugin.Logger.LogInfo("Beluga: " + line);
            BelugaDiagnostics.Append(line);
        }

        // Vehicle's private steering state (smoothed look input, -1..1); null if a game update renamed it
        private static readonly AccessTools.FieldRef<Vehicle, float> SteerYaw = FieldRef("steeringWheelYaw");
        private static readonly AccessTools.FieldRef<Vehicle, float> SteerPitch = FieldRef("steeringWheelPitch");

        private static AccessTools.FieldRef<Vehicle, float> FieldRef(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<Vehicle, float>(name);
            }
            catch (System.Exception e)
            {
                Plugin.Logger.LogWarning($"Beluga: Vehicle.{name} not found ({e.Message}): the sticks follow the mouse instead");
                return null;
            }
        }

        private Hinge _hatch, _lid;
        private Swing _thrusterL, _thrusterR, _stickL, _stickR;
        private Quaternion _propLRest, _propRRest;
        private Vector3 _propLAxis, _propRAxis;
        private float _tilt, _propSpeed, _propAngle, _stickYaw, _stickPitch, _lookYaw, _lookPitch;

        private bool _subscribed, _wasPiloting;
        private int _eyePasses;
        private float _stillSince;

        private void Start()
        {
            if (seamoth == null)
                seamoth = GetComponent<SeaMoth>();
            if (seamoth == null)
            {
                Once("noseamoth", "BelugaController without a SeaMoth: disabled", true);
                enabled = false;
                return;
            }

            BelugaDiagnostics.OnSpawn(this);   // first, so the set-up notes below land in the file too
            SetUpParts();
            if (_learnedSeat && seat != null)
                MoveSeat(_learnedSeatLocal);
            EnforceHidden();
            InvokeRepeating(nameof(EnforceHidden), 2f, 2f);
            Subscribe();
        }

        private void OnDestroy()
        {
            if (_subscribed && Player.main != null)
                Player.main.playerModeChanged.RemoveHandler(this, OnPlayerModeChanged);
        }

        private void Subscribe()
        {
            if (_subscribed || Player.main == null)
                return;
            Player.main.playerModeChanged.AddHandler(this, OnPlayerModeChanged);
            _subscribed = true;
        }

        // ------------------------------------------------------------------ set-up

        private void SetUpParts()
        {
            var body = transform;
            var hullCentre = Vector3.zero;
            if (hull != null && Geometry.MeshBounds(hull, body, out var hb))
                hullCentre = hb.center;
            else if (model != null && Geometry.MeshBounds(model, body, out var mb))
                hullCentre = mb.center;

            if (hatch != null)
            {
                _hatch = Hinge.Make(body, hatch, S.HatchOpenAngle, 1f, 0.3f, hullCentre);
                Once("hatch", "VB_Hatch opens " + _hatch.Choice);
            }
            else
                Once("nohatch", "no VB_Hatch: no hatch animation", true);

            if (storageLid != null)
            {
                _lid = Hinge.Make(body, storageLid, S.StorageLidOpenAngle, 0.3f, 1f, hullCentre);
                Once("lid", "VB_StorageLid opens " + _lid.Choice);
            }
            else
                Once("nolid", "no VB_StorageLid: the cargo bay has no moving lid", true);

            _thrusterL = thrusterL != null ? new Swing(body, thrusterL) : null;
            _thrusterR = thrusterR != null ? new Swing(body, thrusterR) : null;
            if (_thrusterL == null || _thrusterR == null)
                Once("nothruster", "VB_ThrusterL/R missing: those nacelles do not tilt", true);

            // the propellers spin about the duct's axis, which is the vehicle's forward axis while the nacelles rest
            if (propL != null)
            {
                _propLRest = propL.localRotation;
                _propLAxis = Quaternion.Inverse(propL.rotation) * body.forward;
            }
            if (propR != null)
            {
                _propRRest = propR.localRotation;
                _propRAxis = Quaternion.Inverse(propR.rotation) * body.forward;
            }
            if (propL == null || propR == null)
                Once("noprop", "VB_PropL/R missing: those propellers do not spin", true);
            if ((propL != null && thrusterL != null && !propL.IsChildOf(thrusterL)) || (propR != null && thrusterR != null && !propR.IsChildOf(thrusterR)))
                Once("propparent", "a VB_Prop is not a child of its VB_Thruster: it spins but does not tilt with the nacelle", true);

            _stickL = stickL != null ? new Swing(body, stickL) : null;
            _stickR = stickR != null ? new Swing(body, stickR) : null;
            if (_stickL == null || _stickR == null)
                Once("nostick", "VB_StickL/R missing: those sticks do not move", true);
            if (eye == null)
                Once("noeye", "no VB_Eye: the pilot's eye is not aligned", true);
            if (exit == null)
                Once("noexit", "no VB_Exit: the player leaves where the game puts him", true);
        }

        // ------------------------------------------------------------------ every frame

        private void Update()
        {
            if (seamoth == null)
                return;
            Subscribe();
            var player = Player.main;
            var piloting = player != null && seamoth.GetPilotingMode();
            var powered = seamoth.IsPowered();
            var dt = Time.deltaTime;

            var input = Vector3.zero;
            if (piloting && AvatarInputHandler.main != null && AvatarInputHandler.main.IsEnabled() && seamoth.CanPilot())
                input = GameInput.GetMoveDirection();

            // nacelles: tilt towards the commanded thrust in the vertical plane
            var tiltTarget = 0f;
            if (piloting && powered)
            {
                var vertical = input.y;
                var forward = Mathf.Abs(input.z);
                var amount = Mathf.Clamp01(new Vector2(vertical, forward).magnitude);
                if (amount > 0.01f)
                    tiltTarget = Mathf.Clamp(Mathf.Atan2(vertical, Mathf.Max(forward, 0.001f)) * Mathf.Rad2Deg, -S.ThrusterMaxTilt, S.ThrusterMaxTilt) * amount;
            }
            _tilt = Mathf.Lerp(_tilt, tiltTarget, 1f - Mathf.Exp(-S.ThrusterTiltRate * dt));
            // a positive turn about the vehicle's right axis dips the front: up thrust needs the opposite
            var tilt = Quaternion.AngleAxis(-_tilt * S.ThrusterTiltSign, Vector3.right);
            _thrusterL?.Set(tilt);
            _thrusterR?.Set(tilt);

            // propellers: idle with a pilot aboard, faster with thrust, stopped when empty or out of power
            var spinTarget = 0f;
            if (piloting && powered)
                spinTarget = Mathf.Lerp(S.PropIdleSpeed, S.PropMaxSpeed, Mathf.Clamp01(input.magnitude)) * (input.z < -0.1f ? -1f : 1f);
            _propSpeed = Mathf.Lerp(_propSpeed, spinTarget, 1f - Mathf.Exp(-S.PropSpinRate * dt));
            if (Mathf.Abs(_propSpeed) > 0.5f)
            {
                _propAngle = Mathf.Repeat(_propAngle + _propSpeed * dt, 360f);
                if (propL != null)
                    propL.localRotation = _propLRest * Quaternion.AngleAxis(_propAngle, _propLAxis);
                if (propR != null)
                    propR.localRotation = _propRRest * Quaternion.AngleAxis(S.PropsCounterRotate ? -_propAngle : _propAngle, _propRAxis);
            }

            // joysticks: lean with the steering (the game's own smoothed steering state when it can be read)
            float yaw = 0f, pitch = 0f;
            if (piloting)
            {
                if (SteerYaw != null && SteerPitch != null)
                {
                    yaw = SteerYaw(seamoth);
                    pitch = SteerPitch(seamoth);
                }
                else
                {
                    var look = GameInput.GetLookDelta();
                    _lookYaw = Mathf.Clamp(Mathf.Lerp(_lookYaw, 0f, dt) + look.x * 0.02f, -1f, 1f);
                    _lookPitch = Mathf.Clamp(Mathf.Lerp(_lookPitch, 0f, dt) + look.y * 0.02f, -1f, 1f);
                    yaw = _lookYaw;
                    pitch = _lookPitch;
                }
            }
            _stickYaw = Mathf.Lerp(_stickYaw, yaw, 1f - Mathf.Exp(-S.StickSpeed * dt));
            _stickPitch = Mathf.Lerp(_stickPitch, pitch, 1f - Mathf.Exp(-S.StickSpeed * dt));
            // turning right leans the top right (a positive turn about forward leans it left); pulling up leans it back
            var lean = Quaternion.AngleAxis(-_stickYaw * S.StickMaxTilt * S.StickTiltSign, Vector3.forward)
                       * Quaternion.AngleAxis(-_stickPitch * S.StickMaxTilt * S.StickTiltSign, Vector3.right);
            _stickL?.Set(lean);
            _stickR?.Set(lean);

            // hatch: open for a player outside and near; lid: open while the cargo bay is open
            var built = seamoth.vfxConstructing == null || seamoth.vfxConstructing.IsConstructed();
            var hatchOpen = false;
            if (built && hatch != null && player != null && !piloting && player.GetMode() == Player.Mode.Normal)
                hatchOpen = (player.transform.position - hatch.position).sqrMagnitude < S.HatchOpenDistance * S.HatchOpenDistance;
            _hatch?.Update(hatchOpen, S.HatchSpeed);
            _lid?.Update(cargo != null && cargo.GetOpen(), S.HatchSpeed);

            // the pilot's eye
            if (piloting)
            {
                if (!_wasPiloting)
                {
                    _eyePasses = 0;
                    _stillSince = Time.time;
                }
                AlignEye(player);
            }
            _wasPiloting = piloting;
        }

        private void LateUpdate()
        {
            if (pinned == null || pinnedLocal == null)
                return;
            for (var i = 0; i < pinned.Length && i < pinnedLocal.Length; i++)
            {
                var t = pinned[i];
                if (t == null)
                    continue;
                if ((transform.InverseTransformPoint(t.position) - pinnedLocal[i]).sqrMagnitude > 1e-6f)
                {
                    Once("pin " + t.name, $"'{t.name}' was moved by something in the game (the Seamoth's animator?): held at its Beluga place every frame", true);
                    t.position = transform.TransformPoint(pinnedLocal[i]);
                }
            }
        }

        // Something in the game may switch a Seamoth renderer or collider back on: switch it off again
        private void EnforceHidden()
        {
            var count = 0;
            if (hiddenRenderers != null)
                foreach (var r in hiddenRenderers)
                    if (r != null && r.enabled)
                    {
                        r.enabled = false;
                        count++;
                    }
            if (hiddenColliders != null)
                foreach (var c in hiddenColliders)
                    if (c != null && c.enabled)
                    {
                        c.enabled = false;
                        count++;
                    }
            if (hiddenCanvases != null)
                foreach (var cv in hiddenCanvases)
                    if (cv != null && cv.enabled)
                    {
                        cv.enabled = false;
                        count++;
                    }
            if (count > 0)
                Once("reenabled", $"something switched {count} of the Seamoth's renderers/colliders back on: switched off again (checked every 2 s)", true);
        }

        // ------------------------------------------------------------------ pilot's eye

        // Once the pilot is seated and still, compare the camera with VB_Eye and move the seat by the difference
        private void AlignEye(Player player)
        {
            if (eye == null || seat == null || _eyePasses >= S.EyeMaxPasses)
                return;
            var cam = MainCamera.camera;
            if (cam == null || player.transform.parent != seat)
                return;
            if (player.transform.localPosition.sqrMagnitude > 0.0001f)
            {
                _stillSince = Time.time;   // still sliding into the seat (Player.UpdatePosition)
                return;
            }
            if (Time.time - _stillSince < S.EyeSettleSeconds)
                return;
            if (Vector3.Angle(cam.transform.forward, transform.forward) > S.EyeMaxLookAngle)
                return;

            _eyePasses++;
            var error = transform.InverseTransformVector(eye.position - cam.transform.position);
            var seatLocal = transform.InverseTransformPoint(seat.position);
            var report = $"eye check {_eyePasses}: camera at {Geometry.V(transform.InverseTransformPoint(cam.transform.position))}, VB_Eye at {Geometry.V(transform.InverseTransformPoint(eye.position))}, error {Geometry.V(error)} ({error.magnitude * 100f:0.0} cm), seat at {Geometry.V(seatLocal)}, player at {Geometry.V(transform.InverseTransformPoint(player.transform.position))}";

            if (error.magnitude <= S.EyeTolerance)
            {
                _eyePasses = S.EyeMaxPasses;
                Once("eyeok", "pilot's eye is at VB_Eye. " + report);
                BelugaDiagnostics.OnSeated(this, report + " -> within tolerance");
                return;
            }
            if (error.magnitude > S.MaxEyeCorrection)
            {
                _eyePasses = S.EyeMaxPasses;
                Once("eyefar", $"the camera is {error.magnitude:0.00} m from VB_Eye, more than {S.MaxEyeCorrection} m: not corrected (third person? VR? wrong marker?). " + report, true);
                BelugaDiagnostics.OnSeated(this, report + " -> too far, not corrected");
                return;
            }

            MoveSeat(seatLocal + error);
            _learnedSeat = true;
            _learnedSeatLocal = seatLocal + error;
            _stillSince = Time.time;
            Plugin.Logger.LogInfo($"Beluga: {report} -> seat moved to {Geometry.V(_learnedSeatLocal)}");
            BelugaDiagnostics.OnSeated(this, report + $" -> seat moved to {Geometry.V(_learnedSeatLocal)}");
            if (error.magnitude > 0.25f)
                Once("eyebig", $"VB_Seat and VB_Eye disagree with the game's seated pose by {error.magnitude:0.00} m: the pilot's body may clip the seat; move VB_Seat by {Geometry.V(error)}", true);
        }

        private void MoveSeat(Vector3 newLocal)
        {
            var delta = newLocal - transform.InverseTransformPoint(seat.position);
            seat.position = transform.TransformPoint(newLocal);
            Repin(seat);
            if (followSeat != null)
                foreach (var t in followSeat)
                    if (t != null)
                    {
                        if (!t.IsChildOf(seat))   // a child of the seat has already moved with it
                            t.position += transform.TransformVector(delta);
                        Repin(t);
                    }
        }

        private void Repin(Transform t)
        {
            if (pinned == null)
                return;
            for (var i = 0; i < pinned.Length && i < pinnedLocal.Length; i++)
                if (pinned[i] == t)
                    pinnedLocal[i] = transform.InverseTransformPoint(t.position);
        }

        // ------------------------------------------------------------------ exit

        // Player.ExitLockedMode (the exit key) puts the player 3 m away at random, then reports the mode change:
        // put him at VB_Exit instead when the way there from the seat is clear.
        private void OnPlayerModeChanged(Player.Mode mode)
        {
            if (mode != Player.Mode.Normal || !_wasPiloting)
                return;
            _wasPiloting = false;
            var player = Player.main;
            if (player == null || seamoth == null)
                return;
            // docking (the bay takes the player), death, or something else that parented him: not ours to move
            if (player.currentSub != null || seamoth.docked || seamoth.liveMixin == null || !seamoth.liveMixin.IsAlive() || player.transform.parent != null)
                return;
            if (exit == null)
                return;

            var from = seat != null ? seat.position : transform.position;
            var to = exit.position;
            if (!player.playerController.WayToPositionClear(to, gameObject, true, from))
            {
                Once("exitblocked", $"the way to VB_Exit {Geometry.V(transform.InverseTransformPoint(to))} is blocked here: the player keeps the game's exit spot", true);
                BelugaDiagnostics.OnExit(this, $"exit blocked at {Geometry.V(to)}; game's spot {Geometry.V(player.transform.position)}");
                return;
            }
            var gameSpot = player.transform.position;
            player.SetPosition(to);
            BelugaDiagnostics.OnExit(this, $"player moved from the game's exit spot {Geometry.V(transform.InverseTransformPoint(gameSpot))} to VB_Exit {Geometry.V(transform.InverseTransformPoint(to))} (vehicle space)");
        }
    }
}
#endif
