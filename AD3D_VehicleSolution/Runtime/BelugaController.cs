#if SN
using AD3D_VehicleSolution.Data;
using AD3D_VehicleSolution.Items;
using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Runtime
{
    // Everything the Dugong does on top of the game's Seamoth: the model's moving parts, the pilot's eye at VB_Eye,
    // the exit at VB_Exit, and keeping the Seamoth's own renderers, colliders and moved points the way the conversion
    // left them. The fields are set by BelugaConversion on the prefab (Instantiate copies them to every Dugong).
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
        // Dugong for the rest of the session
        private static bool _learnedSeat;
        private static Vector3 _learnedSeatLocal;

        private static readonly HashSet<string> Said = new HashSet<string>();

        private static void Once(string key, string line, bool warning = false)
        {
            if (!Said.Add(key))
                return;
            if (warning)
                Plugin.Logger.LogWarning("Dugong: " + line);
            else
                Plugin.Logger.LogInfo("Dugong: " + line);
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
                Plugin.Logger.LogWarning($"Dugong: Vehicle.{name} not found ({e.Message}): the sticks follow the mouse instead");
                return null;
            }
        }

        private Hinge _hatch, _lid;
        private ThrusterGlow _glowL, _glowR;
        private Swing _thrusterL, _thrusterR, _stickL, _stickR;
        private Quaternion _propLRest, _propRRest;
        private Vector3 _propLAxis, _propRAxis;
        private float _tilt, _propSpeed, _propAngle, _stickYaw, _stickPitch, _lookYaw, _lookPitch;

        private bool _subscribed, _wasPiloting, _fullyEnteredChecked;
        private int _eyePasses;
        private float _stillSince, _aboardSince;

        // Vehicle.playerFullyEntered has a protected setter; null if a game update changed it
        private static readonly System.Reflection.MethodInfo FullyEnteredSetter = AccessTools.PropertySetter(typeof(Vehicle), "playerFullyEntered");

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
            UiArtReport.Beacon();              // once per session: the Seamoth's beacon sprite, for the Dugong's art
            SetUpParts();
            ShineTick();
            SetUpHands();   // before the sticks first move
            HandsTick();
            try
            {
                BelugaDashboard.Attach(this);   // made on each instance, never on the prefab
            }
            catch (System.Exception e)
            {
                Once("dashattach", $"live dashboard not added ({e.GetType().Name}: {e.Message}); the printed screen stays", true);
            }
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
            var driveGlow = S.DriveThrusterGlow;   // a setting
            if (driveGlow && model != null)
            {
                _glowL = ThrusterGlow.Make(model, S.ThrusterGlowL, out var noteL);
                _glowR = ThrusterGlow.Make(model, S.ThrusterGlowR, out var noteR);
                Once("glowL", "thruster glow: " + noteL);
                Once("glowR", "thruster glow: " + noteR);
            }
            if (eye == null)
                Once("noeye", "no VB_Eye: the pilot's eye is not aligned", true);
            if (exit == null)
                Once("noexit", "no VB_Exit: the player leaves where the game puts him", true);
        }

        // ------------------------------------------------------------------ every frame

        private int _lightmap = -1;          // -1 not set yet, 0 off, 1 on
        private static bool _lightmapBroken;

        // the lightmap pilot follows its option live (BelugaLightmap), and the lightmap probe runs while diagnostics are on
        private void LightmapTick()
        {
            if (_lightmapBroken)
                return;
            try
            {
                LightmapProbe.Tick(this);
                if (BelugaLightmap.Texture == null)
                    return;   // no Lightmap_Dugong.png: said once at load
                var want = BelugaLightmap.Wanted ? 1 : 0;
                if (want == _lightmap)
                    return;
                var first = _lightmap < 0;
                _lightmap = want;
                if (first && want == 0 && !BelugaLightmap.AnyApplied)
                    return;   // off from the start and nothing on any Dugong to undo
                BelugaLightmap.Set(this, want == 1, first ? "spawned" : "option changed");
            }
            catch (System.Exception e)
            {
                _lightmapBroken = true;
                Once("lightmapfail", $"lightmap pilot stopped ({e.GetType().Name}: {e.Message}); the hull stays as it is now", true);
            }
        }

        // A live option's value, logged once it has rested `settle` seconds after a change (one line per settled
        // change for all Dugongs, whichever Dugong's frame sees it first), so dragging a slider does not flood the log
        private class SettleLog
        {
            private Vector2 _seen = new Vector2(float.NaN, float.NaN);
            private float _changedAt;
            private bool _pending;
            private int _frame = -1;

            public bool Tick(Vector2 now, float settle)
            {
                if (_frame == Time.frameCount)
                    return false;
                _frame = Time.frameCount;
                if (now != _seen)
                {
                    _pending = !float.IsNaN(_seen.x);   // not for the first value
                    _seen = now;
                    _changedAt = Time.unscaledTime;     // the options menu pauses the game
                    return false;
                }
                if (!_pending || Time.unscaledTime - _changedAt < settle)
                    return false;
                _pending = false;
                return true;
            }
        }

        private static void Settled(string line)
        {
            line += $", on {FindObjectsOfType<BelugaController>().Length} Dugong(s)";
            Plugin.Logger.LogInfo("Dugong: " + line);
            BelugaDiagnostics.Append(line);
        }

        private Vector2 _shine = new Vector2(float.NaN, float.NaN);   // the _SpecInt / _Shininess this Dugong's hull has
        private static bool _shineBroken;
        private static readonly SettleLog ShineSettle = new SettleLog();

        // The options' "Dugong hull shine" / "Dugong hull gloss" sliders, live: a Dugong whose hull does not have the
        // sliders' values gets them (two float compares a frame otherwise). Logged once the sliders rest HullSliderSettle s.
        private void ShineTick()
        {
            if (_shineBroken)
                return;
            try
            {
                BelugaShine.Sliders(out var shine, out var gloss);
                var now = new Vector2(shine, gloss);
                if (now != _shine)
                {
                    var first = float.IsNaN(_shine.x);
                    _shine = now;
                    var count = BelugaShine.ApplySliders(art != null ? art : model, shine, gloss);
                    if (first)
                        Once("shinestart", $"hull shine {shine:0.00} (_SpecInt), gloss {gloss:0.00} (_Shininess) from the options' sliders, on {count} hull material(s)");
                }
                if (ShineSettle.Tick(now, S.HullSliderSettle))
                    Settled($"hull shine {shine:0.00} (_SpecInt), gloss {gloss:0.00} (_Shininess) from the options' sliders");
            }
            catch (System.Exception e)
            {
                _shineBroken = true;
                Once("shinefail", $"hull shine sliders stopped ({e.GetType().Name}: {e.Message}); the hull keeps what it has now", true);
            }
        }

        // The options' "Dugong hands forward/back" / "Dugong hands up/down" sliders, live, both hands together, on top
        // of HandOffsetL/R (set at conversion). The hand plugs are the arm IK's targets for the hand bones; each is
        // moved by the change since the last frame along the vehicle's forward / up axes as they were at rest in the
        // plug's parent (VB_HandL/R), so the offset tilts with the stick and adds to anything else that moved the plug.
        private Transform _plugL, _plugR;
        private Vector3 _plugLForward, _plugLUp, _plugRForward, _plugRUp;
        private Vector2 _hands;                  // (forward, up) metres applied to this Dugong's plugs
        private bool _handsReady;
        private static bool _handsBroken;
        private static readonly SettleLog HandsSettle = new SettleLog();

        private void SetUpHands()
        {
            _plugL = seamoth.leftHandPlug;
            _plugR = seamoth.rightHandPlug;
            RestAxes(_plugL, out _plugLForward, out _plugLUp);
            RestAxes(_plugR, out _plugRForward, out _plugRUp);
            _handsReady = true;
        }

        // 1 m along the vehicle's forward and up, in the plug's parent space (called at Start, sticks at rest)
        private void RestAxes(Transform plug, out Vector3 forward, out Vector3 up)
        {
            forward = transform.TransformVector(Vector3.forward);
            up = transform.TransformVector(Vector3.up);
            var parent = plug != null ? plug.parent : null;
            if (parent == null)
                return;
            forward = parent.InverseTransformVector(forward);
            up = parent.InverseTransformVector(up);
        }

        private void HandsTick()
        {
            if (_handsBroken || !_handsReady)
                return;
            try
            {
                var config = Plugin.ModConfig;
                var range = S.HandSliderRange;
                var now = new Vector2(Mathf.Clamp(config != null ? config.HandsForward : 0f, -range, range),
                                      Mathf.Clamp(config != null ? config.HandsUp : 0f, -range, range));
                if (now != _hands)
                {
                    var change = now - _hands;
                    _hands = now;
                    if (_plugL != null)
                        _plugL.localPosition += _plugLForward * change.x + _plugLUp * change.y;
                    if (_plugR != null)
                        _plugR.localPosition += _plugRForward * change.x + _plugRUp * change.y;
                }
                if (HandsSettle.Tick(now, S.HandSliderSettle))
                    Settled($"hands forward {now.x:+0.000;-0.000;0} m, up {now.y:+0.000;-0.000;0} m from the options' sliders (on top of HandOffsetL {Geometry.V(S.HandOffsetL)} / HandOffsetR {Geometry.V(S.HandOffsetR)})");
            }
            catch (System.Exception e)
            {
                _handsBroken = true;
                Once("handsfail", $"hand sliders stopped ({e.GetType().Name}: {e.Message}); the hands keep where they are now", true);
            }
        }

        private void Update()
        {
            if (seamoth == null)
                return;
            Subscribe();
            LightmapTick();
            ShineTick();
            HandsTick();
            var player = Player.main;
            var piloting = player != null && seamoth.GetPilotingMode();
            var powered = seamoth.IsPowered();
            var dt = Time.deltaTime;

            var input = Vector3.zero;
            if (piloting && AvatarInputHandler.main != null && AvatarInputHandler.main.IsEnabled() && seamoth.CanPilot())
                input = GameInput.GetMoveDirection();

            // thruster glow: dim at idle, brighter with the commanded thrust, off without power
            if (_glowL != null || _glowR != null)
            {
                try
                {
                    var glow = !powered ? S.ThrusterGlowOff
                        : Mathf.Lerp(S.ThrusterGlowIdle, S.ThrusterGlowFull, piloting ? Mathf.Clamp01(input.magnitude) : 0f);
                    _glowL?.Update(glow, dt);
                    _glowR?.Update(glow, dt);
                }
                catch (System.Exception e)
                {
                    _glowL = _glowR = null;
                    Once("glowfail", $"thruster glow stopped ({e.GetType().Name}: {e.Message}); it stays as it is now", true);
                }
            }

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
                    _aboardSince = Time.time;
                    _fullyEnteredChecked = false;
                }
                AlignEye(player);
                CheckFullyEntered();
            }
            _wasPiloting = piloting;
        }

        // SeaMoth.DeselectSlots (the exit key) does nothing until playerFullyEntered, which the Seamoth's enter
        // animation sets through an animation event. Should that event never come, set it after a few seconds aboard.
        private void CheckFullyEntered()
        {
            if (_fullyEnteredChecked || Time.time - _aboardSince < S.FullyEnteredTimeout)
                return;
            _fullyEnteredChecked = true;
            if (seamoth.playerFullyEntered)
                return;
            seamoth.OnPlayerEntered();   // the animation event's own handler: sets it when a Player is under the vehicle
            var how = "SeaMoth.OnPlayerEntered()";
            if (!seamoth.playerFullyEntered && FullyEnteredSetter != null)
            {
                FullyEnteredSetter.Invoke(seamoth, new object[] { true });
                how = "the Vehicle.playerFullyEntered setter";
            }
            if (seamoth.playerFullyEntered)
                Once("fullyentered", $"playerFullyEntered was still false {S.FullyEnteredTimeout} s after boarding (the enter animation event did not come): set through {how}, so the exit key works", true);
            else
                Once("fullyenteredfail", $"playerFullyEntered is still false {S.FullyEnteredTimeout} s after boarding and could not be set: the exit key may not work", true);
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
                    Once("pin " + t.name, $"'{t.name}' was moved by something in the game (the Seamoth's animator?): held at its Dugong place every frame", true);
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
            var report = $"eye check {_eyePasses}: camera at {Geometry.V(transform.InverseTransformPoint(cam.transform.position))}, VB_Eye at {Geometry.V(transform.InverseTransformPoint(eye.position))}, error {Geometry.V(error)} ({error.magnitude * 100f:0.0} cm), seat at {Geometry.V(seatLocal)}, player at {Geometry.V(transform.InverseTransformPoint(player.transform.position))}, playerFullyEntered {seamoth.playerFullyEntered}";

            if (error.magnitude <= S.EyeTolerance)
            {
                _eyePasses = S.EyeMaxPasses;
                Once("eyeok", "pilot's eye is at VB_Eye. " + report);
                Once("body", BelugaDiagnostics.PilotBody(this, player));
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
            Plugin.Logger.LogInfo($"Dugong: {report} -> seat moved to {Geometry.V(_learnedSeatLocal)}");
            BelugaDiagnostics.OnSeated(this, report + $" -> seat moved to {Geometry.V(_learnedSeatLocal)}");
            // The game's seated camera sits a few cm above Vehicle.playerPosition (measured 2026-11-28: (0, 0.063, 0.030)),
            // the body hanging below it, so the conversion starts the seat at VB_Eye - EyeAboveSeatPoint and this check
            // only trims it. A big correction now means the game's pose is not the measured one.
            var camAboveSeat = transform.InverseTransformPoint(cam.transform.position) - seatLocal;
            if (error.magnitude > 0.25f)
                Once("eyebig", $"the seat had to move {error.magnitude:0.00} m ({Geometry.V(error)}) although it started at VB_Eye - EyeAboveSeatPoint {Geometry.V(S.EyeAboveSeatPoint)}: "
                    + $"here the camera sits {Geometry.V(camAboveSeat)} above the seat point (playerFullyEntered {seamoth.playerFullyEntered}); if that holds on later checks, set EyeAboveSeatPoint to it", true);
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

        // Called by PlayerExitPatch at the start of Player.ExitLockedMode (the exit key), before the game's own search
        // (SpawnNearby: 10 random spots 3 m away, and the player stays seated if none is clear). Puts the player at
        // VB_Exit when that spot is free of the world (the game's own capsule trace from the seat, ignoring the Dugong)
        // and of the Dugong's own colliders (a player-size capsule there). Returns true when he was placed; the game
        // then finishes the exit without searching. False leaves the game's behaviour untouched.
        public bool TryPlaceAtExit(Player player)
        {
            if (player == null || seamoth == null || exit == null)
                return false;
            // docking, death, or inside a sub: the game's way
            if (player.currentSub != null || seamoth.docked || seamoth.liveMixin == null || !seamoth.liveMixin.IsAlive())
                return false;
            var pc = player.playerController;
            if (pc == null)
                return false;

            var from = seat != null ? seat.position : transform.position;
            var to = exit.position;
            var local = Geometry.V(transform.InverseTransformPoint(to));
            if (!pc.WayToPositionClear(to, gameObject, true, from))
            {
                Once("exitblocked", $"the way to VB_Exit {local} is blocked by the world here: the game looks for an exit spot", true);
                BelugaDiagnostics.OnExit(this, $"VB_Exit {local} blocked by the world; the game's search decides");
                return false;
            }
            var own = OwnColliderAt(player, to);
            if (own != null)
            {
                Once("exitinside", $"VB_Exit {local} overlaps the Dugong's own collider {Geometry.Path(own.transform, transform)}: move VB_Exit clear of the hull; the game looks for an exit spot", true);
                BelugaDiagnostics.OnExit(this, $"VB_Exit {local} inside own collider {Geometry.Path(own.transform, transform)}; the game's search decides");
                return false;
            }

            player.transform.parent = null;
            player.SetPosition(to);
            if (MainCameraControl.main != null)
                MainCameraControl.main.LookAt(transform.position + transform.forward * 10f);   // as the game does
            BelugaDiagnostics.OnExit(this, $"player placed at VB_Exit {local} (vehicle space), world {Geometry.V(to)}");
            return true;
        }

        // The first of the Dugong's own enabled, solid colliders a player-size capsule at 'at' would overlap (the
        // game's capsule: controllerRadius + 0.01, the swim height under water, the standing height above it)
        private Collider OwnColliderAt(Player player, Vector3 at)
        {
            var pc = player.playerController;
            var height = Mathf.Max(0f, (at.y < 0f ? pc.swimheight : pc.standheight) - pc.cameraOffset);
            var half = Vector3.up * (0.5f * height);
            foreach (var c in Physics.OverlapCapsule(at - half, at + half, pc.controllerRadius + 0.01f, ~0, QueryTriggerInteraction.Ignore))
                if (c != null && c.transform.IsChildOf(transform) && !c.transform.IsChildOf(player.transform))
                    return c;
            return null;
        }

        // diagnostics only: where the player ended up after leaving (placing is TryPlaceAtExit's job)
        private void OnPlayerModeChanged(Player.Mode mode)
        {
            if (mode != Player.Mode.Normal || !_wasPiloting)
                return;
            _wasPiloting = false;
            var player = Player.main;
            if (player != null)
                BelugaDiagnostics.OnExit(this, $"player now at {Geometry.V(transform.InverseTransformPoint(player.transform.position))} (vehicle space), parent {(player.transform.parent != null ? player.transform.parent.name : "none")}");
        }
    }
}
#endif
