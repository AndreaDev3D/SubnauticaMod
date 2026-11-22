#if SN
using AD3D_VehicleSolution.Data;
using AD3D_VehicleSolution.Runtime;
using HarmonyLib;
using Nautilus.Utility;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Items
{
    // Turns an inactive clone of the Seamoth prefab into the Beluga, once, before Nautilus caches it:
    //  - the Beluga model from the bundle goes under the root (and is shifted so VB_Dock sits where the Seamoth's top is);
    //  - the Seamoth's hull renderers are switched off (not destroyed: SeaMoth, SubName, SkyApplier, VFXConstructing
    //    and the animator keep references to them);
    //  - the Seamoth's colliders are switched off, except the ones its hand targets use; Vehicle.collisionModel becomes
    //    the model's "Collider" child;
    //  - the points the game uses move to the model's markers: Vehicle.playerPosition (seat), the hand IK plugs,
    //    the lights, the upgrade console, the power cell slot; a cargo bay is added at VB_Storage;
    //  - speed, crush depth and health are set from BelugaSettings.
    // Everything it finds and does goes to Report (the diagnostics file) and a summary to the log.
    public static class BelugaConversion
    {
        public static readonly List<string> Report = new List<string>();

        private static readonly string[] StickNames = { "joystick", "stick", "lever", "handle" };

        private static void Log(string line)
        {
            Report.Add(line);
            Plugin.Logger.LogInfo("Beluga: " + line);
        }

        private static void Warn(string line)
        {
            Report.Add("WARNING " + line);
            Plugin.Logger.LogWarning("Beluga: " + line);
        }

        private static void Detail(string line) => Report.Add("  " + line);

        public static void Convert(GameObject rootGo, GameObject artPrefab)
        {
            Report.Clear();
            var root = rootGo.transform;
            var seamoth = rootGo.GetComponent<SeaMoth>();
            if (seamoth == null)
            {
                Warn("the cloned prefab has no SeaMoth component: nothing converted");
                return;
            }
            Log($"converting the Seamoth clone '{rootGo.name}'");

            // ---------------------------------------------------------- what the Seamoth has, before our model is added
            var seamothRenderers = rootGo.GetComponentsInChildren<Renderer>(true);
            var seamothColliders = rootGo.GetComponentsInChildren<Collider>(true);
            var seamothCanvases = rootGo.GetComponentsInChildren<Canvas>(true);

            var keepVisible = new HashSet<Renderer>();
            foreach (var vl in rootGo.GetComponentsInChildren<VFXVolumetricLight>(true))
            {
                if (vl.volumRenderer != null)
                    keepVisible.Add(vl.volumRenderer);
                if (vl.volumGO != null)
                    foreach (var r in vl.volumGO.GetComponentsInChildren<Renderer>(true))
                        keepVisible.Add(r);
            }
            if (S.KeepScreenEffect && seamoth.screenEffectModel != null)
                foreach (var r in seamoth.screenEffectModel.GetComponentsInChildren<Renderer>(true))
                    keepVisible.Add(r);

            var hull = seamothRenderers.Where(r => (r is MeshRenderer || r is SkinnedMeshRenderer) && !keepVisible.Contains(r)).ToList();
            var seamothHasBounds = Geometry.MeshBounds(hull, root, out var seamothBounds);
            if (seamothHasBounds)
                Log($"Seamoth hull bounds in vehicle space: centre {Geometry.V(seamothBounds.center)} size {Geometry.V(seamothBounds.size)}");

            // ---------------------------------------------------------- the model
            var art = Object.Instantiate(artPrefab, root, false);
            art.name = "BelugaArt";
            Transform model = null, colliders = null;
            foreach (Transform child in art.transform)
            {
                if (child.name == S.ColliderChild && colliders == null)
                    colliders = child;
                else if (model == null)
                    model = child;
            }
            if (model == null)
            {
                Warn("the bundle prefab has no model child: using the prefab root as the model");
                model = art.transform;
            }
            if (colliders == null)
                Warn($"the bundle prefab has no '{S.ColliderChild}' child: the Beluga has NO hull colliders (it will pass through everything)");
            Log($"model '{model.name}', colliders '{(colliders != null ? colliders.name : "(none)")}'");

            foreach (var rb in art.GetComponentsInChildren<Rigidbody>(true))
            {
                Warn($"removed a Rigidbody from the model at {Geometry.Path(rb.transform, root)} (the vehicle has its own)");
                Object.DestroyImmediate(rb);
            }
            foreach (var animator in art.GetComponentsInChildren<Animator>(true))
            {
                animator.enabled = false;   // an FBX import Animator: the parts are moved by BelugaController
                Detail($"disabled the model's Animator at {Geometry.Path(animator.transform, root)}");
            }
            var ownColliders = art.GetComponentsInChildren<Collider>(true);
            foreach (var c in ownColliders)
            {
                if (c is MeshCollider mc && !mc.convex)
                {
                    mc.convex = true;
                    Warn($"MeshCollider at {Geometry.Path(c.transform, root)} was not convex; made convex");
                }
                if (colliders == null || !c.transform.IsChildOf(colliders))
                    Warn($"collider outside '{S.ColliderChild}' at {Geometry.Path(c.transform, root)}: it stays on while docked");
            }
            Log($"model colliders: {ownColliders.Length}");

            MaterialUtils.ApplySNShaders(art, 4f, 1f, 1f, new GlassModifier());

            // ---------------------------------------------------------- the model's parts
            var parts = new Dictionary<string, Transform>();
            var missing = new List<string>();
            foreach (var name in S.AllParts)
            {
                var t = Geometry.FindPart(model, name);
                parts[name] = t;
                if (t == null)
                    missing.Add(name);
            }
            Transform P(string name) => parts.TryGetValue(name, out var t) ? t : null;
            Log($"parts found: {S.AllParts.Length - missing.Count}/{S.AllParts.Length}" + (missing.Count > 0 ? $"; missing: {string.Join(", ", missing)}" : ""));
            foreach (var name in S.AllParts)
                if (P(name) != null)
                    Detail($"{name} -> {Geometry.Path(P(name), root)} at {Geometry.V(root.InverseTransformPoint(P(name).position))}");

            // ---------------------------------------------------------- dock point
            if (S.AlignDockPoint && P(S.Dock) != null && seamothHasBounds)
            {
                var seamothTop = new Vector3(seamothBounds.center.x, seamothBounds.max.y, seamothBounds.center.z);
                var shift = seamothTop - root.InverseTransformPoint(P(S.Dock).position);
                if (shift.magnitude <= S.MaxDockShift)
                {
                    art.transform.localPosition += shift;
                    Log($"model shifted by {Geometry.V(shift)} so VB_Dock sits at the Seamoth's top {Geometry.V(seamothTop)}");
                }
                else
                    Warn($"VB_Dock is {shift.magnitude:0.00} m from the Seamoth's top {Geometry.V(seamothTop)}: more than {S.MaxDockShift} m, model not shifted");
            }

            // ---------------------------------------------------------- the Seamoth's renderers
            var hidden = new List<Renderer>();
            int effects = 0, kept = 0;
            foreach (var r in seamothRenderers)
            {
                if (r == null)
                    continue;
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer))
                {
                    effects++;   // particles, trails, lines: they only show while the game plays them
                    Detail($"renderer kept (effect {r.GetType().Name}): {Geometry.Path(r.transform, root)}");
                    continue;
                }
                if (keepVisible.Contains(r))
                {
                    kept++;
                    Detail($"renderer kept (light cone / screen effect): {Geometry.Path(r.transform, root)}");
                    continue;
                }
                Detail($"renderer off{(r.enabled ? "" : " (was already off)")}: {Geometry.Path(r.transform, root)}");
                r.enabled = false;
                hidden.Add(r);
            }
            Log($"Seamoth renderers switched off: {hidden.Count}; kept: {kept} light cones/screen effect, {effects} effects");

            var hiddenCanvases = new List<Canvas>();
            if (S.HideWorldCanvases)
                foreach (var cv in seamothCanvases)
                    if (cv != null && cv.renderMode == RenderMode.WorldSpace)
                    {
                        cv.enabled = false;
                        hiddenCanvases.Add(cv);
                        Detail($"world canvas off: {Geometry.Path(cv.transform, root)}");
                    }
            if (hiddenCanvases.Count > 0)
                Log($"Seamoth world-space canvases switched off: {hiddenCanvases.Count} (the hull name plate)");

            // ---------------------------------------------------------- the Seamoth's colliders
            // (a model without colliders keeps the Seamoth's: better a wrong shape than falling through the world)
            var replaceColliders = ownColliders.Length > 0;
            if (!replaceColliders)
                Warn("the model has no colliders: the Seamoth's colliders are KEPT, so the Beluga collides with the Seamoth's shape");
            var hiddenColliders = new List<Collider>();
            var functional = new HashSet<Collider>();
            foreach (var c in seamothColliders)
            {
                if (c == null)
                    continue;
                var target = HandTargetOf(c.transform, root);
                if (target != null || !replaceColliders)
                {
                    functional.Add(c);
                    Detail($"collider kept ({(target != null ? "hand target " + target.GetType().Name : "no model colliders")}): {Geometry.Path(c.transform, root)} {c.GetType().Name} trigger={c.isTrigger} layer={LayerMask.LayerToName(c.gameObject.layer)}");
                    continue;
                }
                Detail($"collider off: {Geometry.Path(c.transform, root)} {c.GetType().Name} trigger={c.isTrigger} layer={LayerMask.LayerToName(c.gameObject.layer)}{(c.enabled ? "" : " (was already off)")}");
                c.enabled = false;
                hiddenColliders.Add(c);
            }
            Log($"Seamoth colliders switched off: {hiddenColliders.Count}; kept: {functional.Count}");

            // Vehicle.collisionModel (private): the objects the game deactivates while docked or grabbed
            var collisionField = replaceColliders ? AccessTools.Field(typeof(Vehicle), "collisionModel") : null;
            if (!replaceColliders)
                Log("Vehicle.collisionModel and disableDockedColliders left as the Seamoth has them");
            else if (collisionField != null)
            {
                var old = collisionField.GetValue(seamoth) as GameObject[];
                Detail("Vehicle.collisionModel was: " + (old == null ? "(null)" : string.Join(", ", old.Select(g => g != null ? Geometry.Path(g.transform, root) : "(null)"))));
                collisionField.SetValue(seamoth, colliders != null ? new[] { colliders.gameObject } : new GameObject[0]);
                Log($"Vehicle.collisionModel -> {(colliders != null ? Geometry.Path(colliders, root) : "(empty)")}");
            }
            else
                Warn("Vehicle.collisionModel not found (game update?): the model's colliders stay on while docked");

            // Vehicle.disableDockedColliders: re-enabled on undock, so only the hand-target ones may stay in it
            if (replaceColliders)
            {
                var dockColliders = seamoth.disableDockedColliders ?? new Collider[0];
                Detail("Vehicle.disableDockedColliders was: " + string.Join(", ", dockColliders.Select(c => c != null ? Geometry.Path(c.transform, root) : "(null)")));
                seamoth.disableDockedColliders = dockColliders.Where(c => c != null && functional.Contains(c)).ToArray();
                Log($"Vehicle.disableDockedColliders: {dockColliders.Length} -> {seamoth.disableDockedColliders.Length}");
            }

            // ---------------------------------------------------------- seat and pilot's eye
            var pins = new List<Transform>();
            var followSeat = new List<Transform>();
            Transform seat = seamoth.playerPosition != null ? seamoth.playerPosition.transform : null;
            var seatDelta = Vector3.zero;

            // What moves with the pilot is measured before the seat moves: the hand plugs or the screen effect may be
            // children of Vehicle.playerPosition, and are then set to absolute poses afterwards.
            var handL = new HandSnapshot(seamoth.leftHandPlug, root, art.transform);
            var handR = new HandSnapshot(seamoth.rightHandPlug, root, art.transform);
            var screen = S.KeepScreenEffect && seamoth.screenEffectModel != null ? seamoth.screenEffectModel.transform : null;
            var screenPos = screen != null ? root.InverseTransformPoint(screen.position) : Vector3.zero;
            var screenRot = screen != null ? Quaternion.Inverse(root.rotation) * screen.rotation : Quaternion.identity;
            if (seat == null)
                Warn("Vehicle.playerPosition is not set: the pilot cannot be placed");
            else
            {
                var oldSeat = root.InverseTransformPoint(seat.position);
                Vector3 newSeat;
                if (P(S.Seat) != null)
                    newSeat = root.InverseTransformPoint(P(S.Seat).position);
                else if (P(S.Eye) != null)
                {
                    newSeat = root.InverseTransformPoint(P(S.Eye).position) - Vector3.up * S.DefaultEyeAboveSeat;
                    Warn($"no VB_Seat: the seat starts {S.DefaultEyeAboveSeat} m under VB_Eye and is corrected in game");
                }
                else
                {
                    newSeat = oldSeat;
                    Warn("no VB_Seat and no VB_Eye: the pilot sits where the Seamoth's pilot sits");
                }
                seatDelta = newSeat - oldSeat;
                Detail($"Vehicle.playerPosition {Geometry.Path(seat, root)} was at {Geometry.V(oldSeat)} rot {Geometry.V((Quaternion.Inverse(root.rotation) * seat.rotation).eulerAngles)}");
                seat.position = root.TransformPoint(newSeat);
                seat.rotation = root.rotation;   // the pilot faces the nose (+Z), whatever the marker's axes are
                pins.Add(seat);
                Log($"seat (Vehicle.playerPosition) moved {Geometry.V(oldSeat)} -> {Geometry.V(newSeat)}");
            }

            // ---------------------------------------------------------- hands and sticks
            bool stickLFollows = PlaceHand(handL, P(S.StickL), "left", root, seatDelta, followSeat);
            bool stickRFollows = PlaceHand(handR, P(S.StickR), "right", root, seatDelta, followSeat);

            if (screen != null)
            {
                screen.position = root.TransformPoint(screenPos + seatDelta);
                screen.rotation = root.rotation * screenRot;
                followSeat.Add(screen);
                Detail($"screen effect {Geometry.Path(screen, root)} moved with the seat{(seat != null && screen.IsChildOf(seat) ? " (it is under the seat)" : "")}");
            }

            // ---------------------------------------------------------- lights
            MoveLights(seamoth, root, P(S.LightL), P(S.LightR), pins);

            // ---------------------------------------------------------- hand targets: upgrade console, power cell, the rest
            if (seamoth.upgradesInput != null)
            {
                if (P(S.Upgrades) != null)
                {
                    var console = seamoth.upgradesInput.transform;
                    var centre = seamoth.upgradesInput.collider != null ? Geometry.ColliderCentre(seamoth.upgradesInput.collider) : console.position;
                    console.position += P(S.Upgrades).position - centre;
                    pins.Add(console);
                    Log($"upgrade console {Geometry.Path(console, root)} moved to VB_Upgrades");
                }
                else
                    Warn("no VB_Upgrades: the upgrade console stays where the Seamoth has it");
            }
            else
                Warn("Vehicle.upgradesInput is not set");

            var powerCellTargets = 0;
            foreach (var ght in rootGo.GetComponentsInChildren<GenericHandTarget>(true))
            {
                if (ght.transform.IsChildOf(art.transform))
                    continue;
                var what = Describe(ght);
                Detail($"GenericHandTarget {Geometry.Path(ght.transform, root)}: {what}");
                if (!IsPowerCellTarget(ght))
                    continue;
                powerCellTargets++;
                if (P(S.PowerCell) == null)
                    continue;
                var col = ght.GetComponentInChildren<Collider>(true);
                var centre = col != null ? Geometry.ColliderCentre(col) : ght.transform.position;
                ght.transform.position += P(S.PowerCell).position - centre;
                pins.Add(ght.transform);
                Log($"power cell slot {Geometry.Path(ght.transform, root)} moved to VB_PowerCell");
            }
            if (powerCellTargets == 0)
                Warn("no power cell hand target recognised (a GenericHandTarget calling EnergyMixin): the power cell is reached where the Seamoth has it, if at all");
            else if (P(S.PowerCell) == null)
                Warn("no VB_PowerCell: the power cell slot stays where the Seamoth has it");

            if (seamoth.storageInputs != null)
                foreach (var si in seamoth.storageInputs)
                    if (si != null)
                        Detail($"storage module input slot {si.slotID}: {Geometry.Path(si.transform, root)} (left where the Seamoth has it)");

            // ---------------------------------------------------------- bubbles
            if (S.MoveBubblesToProps && seamoth.bubbles != null && P(S.PropL) != null && P(S.PropR) != null)
            {
                seamoth.bubbles.transform.position = (P(S.PropL).position + P(S.PropR).position) * 0.5f;
                pins.Add(seamoth.bubbles.transform);
                Detail($"bubbles {Geometry.Path(seamoth.bubbles.transform, root)} moved between the propellers");
            }

            // ---------------------------------------------------------- stats
            var f0 = seamoth.forwardForce;
            var s0 = seamoth.sidewardForce;
            var v0 = seamoth.verticalForce;
            var b0 = seamoth.backwardForce;
            seamoth.forwardForce *= S.ForwardForceFactor;
            seamoth.sidewardForce *= S.SidewardForceFactor;
            seamoth.verticalForce *= S.VerticalForceFactor;
            seamoth.backwardForce *= S.BackwardForceFactor;
            Log($"forces: forward {f0} -> {seamoth.forwardForce}, sideward {s0} -> {seamoth.sidewardForce}, vertical {v0} -> {seamoth.verticalForce}, backward {b0} -> {seamoth.backwardForce}");

            var crush = seamoth.crushDamage != null ? seamoth.crushDamage : rootGo.GetComponent<CrushDamage>();
            if (crush != null)
            {
                Log($"crush depth: CrushDamage.kBaseCrushDepth {crush.kBaseCrushDepth} -> {S.BaseCrushDepth}");
                crush.kBaseCrushDepth = S.BaseCrushDepth;
            }
            else
                Warn("no CrushDamage: crush depth unchanged");

            var live = seamoth.liveMixin != null ? seamoth.liveMixin : rootGo.GetComponent<LiveMixin>();
            if (live != null && live.data != null)
            {
                // the data is shared by every Seamoth: copy it, never edit it
                var data = Object.Instantiate(live.data);
                data.name = S.ClassId + "_LiveMixinData";
                data.maxHealth = live.data.maxHealth * S.HealthFactor;
                Log($"health: {live.data.maxHealth} -> {data.maxHealth} (LiveMixin.health on the prefab was {live.health})");
                live.data = data;
                live.health = data.maxHealth;
            }
            else
                Warn("no LiveMixin data: health unchanged");

            // ---------------------------------------------------------- cargo bay
            var cargo = MakeCargoBay(rootGo, root, art.transform, P(S.Storage));

            // ---------------------------------------------------------- sky for the model's renderers
            var source = rootGo.GetComponent<SkyApplier>();
            if (source == null)
                source = rootGo.GetComponentInChildren<SkyApplier>(true);
            var sky = art.AddComponent<SkyApplier>();
            sky.renderers = art.GetComponentsInChildren<Renderer>(true);
            if (source != null)
            {
                sky.anchorSky = source.anchorSky;
                sky.dynamic = source.dynamic;
                sky.emissiveFromPower = source.emissiveFromPower;
                sky.customSkyPrefab = source.customSkyPrefab;
            }
            else
            {
                sky.anchorSky = Skies.Auto;
                sky.dynamic = true;
            }
            Log($"SkyApplier on the model: {sky.renderers.Length} renderers, anchorSky {sky.anchorSky}, dynamic {sky.dynamic} (copied from {(source != null ? Geometry.Path(source.transform, root) : "defaults")})");

            // ---------------------------------------------------------- the controller
            var controller = rootGo.AddComponent<BelugaController>();
            controller.seamoth = seamoth;
            controller.art = art.transform;
            controller.model = model;
            controller.hull = P(S.Hull);
            controller.hatch = P(S.Hatch);
            controller.thrusterL = P(S.ThrusterL);
            controller.thrusterR = P(S.ThrusterR);
            controller.propL = P(S.PropL);
            controller.propR = P(S.PropR);
            controller.stickL = P(S.StickL);
            controller.stickR = P(S.StickR);
            controller.storageLid = P(S.StorageLid);
            controller.eye = P(S.Eye);
            controller.exit = P(S.Exit);
            controller.seat = seat;
            controller.cargo = cargo;
            controller.hiddenRenderers = hidden.ToArray();
            controller.hiddenColliders = hiddenColliders.ToArray();
            controller.hiddenCanvases = hiddenCanvases.ToArray();
            controller.pinned = pins.Where(t => t != null).Distinct().ToArray();
            controller.pinnedLocal = controller.pinned.Select(t => root.InverseTransformPoint(t.position)).ToArray();
            controller.followSeat = followSeat.Where(t => t != null).Distinct().ToArray();
            Log($"done: {controller.pinned.Length} points pinned, {controller.followSeat.Length} follow the seat; sticks follow the seat: L {stickLFollows}, R {stickRFollows}");
        }

        // The hand target a collider belongs to (the first IHandTarget from it up to, not including, the root)
        private static Component HandTargetOf(Transform t, Transform root)
        {
            for (var p = t; p != null && p != root; p = p.parent)
            {
                var target = p.GetComponent(typeof(IHandTarget));
                if (target != null)
                    return target;
            }
            return null;
        }

        private static string Describe(GenericHandTarget ght)
        {
            string Events(UnityEngine.Events.UnityEventBase e)
            {
                if (e == null)
                    return "(null)";
                var list = new List<string>();
                for (var i = 0; i < e.GetPersistentEventCount(); i++)
                {
                    var target = e.GetPersistentTarget(i);
                    list.Add($"{(target != null ? target.GetType().Name : "null")}.{e.GetPersistentMethodName(i)}");
                }
                return list.Count > 0 ? string.Join(", ", list) : "(no persistent calls)";
            }
            return $"hover [{Events(ght.onHandHover)}] click [{Events(ght.onHandClick)}]";
        }

        // A GenericHandTarget wired to an EnergyMixin (the Seamoth's power cell slot)
        private static bool IsPowerCellTarget(GenericHandTarget ght)
        {
            foreach (var e in new UnityEngine.Events.UnityEventBase[] { ght.onHandClick, ght.onHandHover })
            {
                if (e == null)
                    continue;
                for (var i = 0; i < e.GetPersistentEventCount(); i++)
                {
                    if (e.GetPersistentTarget(i) is EnergyMixin)
                        return true;
                    var method = e.GetPersistentMethodName(i) ?? "";
                    if (method.Contains("Reload") || method.Contains("Battery") || method.Contains("PowerCell"))
                        return true;
                }
            }
            return false;
        }

        // The Seamoth's stick a hand plug belongs to: an ancestor named like a stick, or else the nearest object named
        // like a stick on the same side.
        private static Transform SeamothStickOf(Transform plug, Transform root, Transform art)
        {
            bool Stickish(Transform t)
            {
                var n = t.name.ToLowerInvariant();
                return StickNames.Any(n.Contains);
            }
            var depth = 0;
            for (var p = plug.parent; p != null && p != root && depth < 6; p = p.parent, depth++)
                if (Stickish(p))
                    return p;

            var side = Mathf.Sign(root.InverseTransformPoint(plug.position).x);
            Transform best = null;
            var bestDistance = 0.6f;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == plug || t.IsChildOf(art) || !Stickish(t))
                    continue;
                if (Mathf.Sign(root.InverseTransformPoint(t.position).x) != side)
                    continue;
                var d = Vector3.Distance(t.position, plug.position);
                if (d < bestDistance)
                {
                    best = t;
                    bestDistance = d;
                }
            }
            return best;
        }

        // A hand IK plug and the Seamoth stick it belongs to, as they were before the seat moved (vehicle space)
        private class HandSnapshot
        {
            public readonly Transform Plug, SeamothStick;
            public readonly Vector3 PlugPos, StickPos;
            public readonly Quaternion PlugRot;

            public HandSnapshot(Transform plug, Transform root, Transform art)
            {
                Plug = plug;
                if (plug == null)
                    return;
                PlugPos = root.InverseTransformPoint(plug.position);
                PlugRot = Quaternion.Inverse(root.rotation) * plug.rotation;
                SeamothStick = SeamothStickOf(plug, root, art);
                if (SeamothStick != null)
                    StickPos = root.InverseTransformPoint(SeamothStick.position);
            }
        }

        // Places one hand IK plug (Vehicle.leftHandPlug/rightHandPlug, given to ArmsController.SetWorldIKTarget while
        // piloting). Returns true when our stick was moved to the Seamoth's stick place and so follows the seat.
        private static bool PlaceHand(HandSnapshot hand, Transform ourStick, string side, Transform root, Vector3 seatDelta, List<Transform> followSeat)
        {
            var plug = hand.Plug;
            if (plug == null)
            {
                Warn($"the Seamoth has no {side} hand plug: the {side} hand is not placed");
                return false;
            }
            var plugNew = hand.PlugPos + seatDelta;   // the same place relative to the pilot as in the Seamoth
            var seamothStick = hand.SeamothStick;
            Detail($"{side} hand plug {Geometry.Path(plug, root)} was at {Geometry.V(hand.PlugPos)}; Seamoth stick: {(seamothStick != null ? Geometry.Path(seamothStick, root) + " at " + Geometry.V(hand.StickPos) : "(not identified)")}");

            // first the plug's own pose, absolute, whatever its parent did when the seat moved
            plug.position = root.TransformPoint(plugNew);
            plug.rotation = root.rotation * hand.PlugRot;

            if (ourStick == null)
            {
                followSeat.Add(plug);
                Warn($"no VB_Stick for the {side} hand: the hand holds where the Seamoth's stick would be, relative to the pilot");
                return false;
            }

            if (S.MoveSticksToSeamothGrip && seamothStick != null)
            {
                var target = hand.StickPos + seatDelta;
                var move = target - root.InverseTransformPoint(ourStick.position);
                if (move.magnitude <= S.MaxStickMove)
                {
                    ourStick.position = root.TransformPoint(target);
                    plug.SetParent(ourStick, true);
                    followSeat.Add(ourStick);
                    Log($"{side} stick moved by {Geometry.V(move)} to the Seamoth's stick place; the hand holds it there");
                    return true;
                }
                Warn($"{side} stick would move {move.magnitude:0.00} m (more than {S.MaxStickMove} m): left where the artist put it, the hand goes to it");
            }
            else if (S.MoveSticksToSeamothGrip)
                Warn($"the Seamoth's {side} stick was not identified: VB_Stick stays where the artist put it, the hand goes to it");

            // the hand goes to our stick's grip
            var grip = root.InverseTransformPoint(ourStick.position) + Vector3.up * 0.15f;
            if (Geometry.MeshBounds(ourStick, root, out var b))
            {
                var bottom = Mathf.Min(b.min.y, root.InverseTransformPoint(ourStick.position).y);
                grip = new Vector3(b.center.x, Mathf.Lerp(bottom, b.max.y, S.GripHeightFraction), b.center.z);
            }
            plug.position = root.TransformPoint(grip);
            plug.SetParent(ourStick, true);
            Log($"{side} hand goes to VB_Stick's grip at {Geometry.V(grip)} (it was {Geometry.V(plugNew - grip)} from the Seamoth's hold relative to the pilot)");
            return false;
        }

        private static void MoveLights(SeaMoth seamoth, Transform root, Transform left, Transform right, List<Transform> pins)
        {
            var parents = new List<GameObject>();
            if (seamoth.lightsParent != null)
                parents.Add(seamoth.lightsParent);
            if (seamoth.toggleLights != null && seamoth.toggleLights.lightsParent != null && !parents.Contains(seamoth.toggleLights.lightsParent))
                parents.Add(seamoth.toggleLights.lightsParent);
            if (parents.Count == 0)
            {
                Warn("the Seamoth has no lightsParent: no headlights");
                return;
            }

            var moved = new HashSet<Transform>();
            var count = 0;
            foreach (var parent in parents)
            {
                foreach (var light in parent.GetComponentsInChildren<Light>(true))
                {
                    var local = root.InverseTransformPoint(light.transform.position);
                    var marker = local.x < 0f ? left : right;
                    var name = local.x < 0f ? "VB_LightL" : "VB_LightR";
                    if (marker == null)
                    {
                        Warn($"no {name}: the light {Geometry.Path(light.transform, root)} stays where the Seamoth has it");
                        continue;
                    }
                    // move the light's own branch under the lights parent (it carries the light cone), not the parent
                    var unit = light.transform;
                    while (unit.parent != null && unit.parent != parent.transform && unit.parent.GetComponentsInChildren<Light>(true).Length == 1)
                        unit = unit.parent;
                    if (unit == parent.transform || !moved.Add(unit))
                        unit = light.transform;
                    var delta = marker.position - light.transform.position;
                    unit.position += delta;
                    pins.Add(unit);
                    count++;
                    Detail($"light {Geometry.Path(light.transform, root)} ({light.type}, range {light.range}) moved by {Geometry.V(root.InverseTransformVector(delta))} to {name} (moved {Geometry.Path(unit, root)})");
                }
            }
            Log($"headlights moved to the lamp markers: {count} (toggled by the Seamoth's own ToggleLights)");
        }

        private static StorageContainer MakeCargoBay(GameObject rootGo, Transform root, Transform art, Transform marker)
        {
            // the items' root is a direct child of the prefab root, or the saved items lose their parent on load
            var storageRoot = new GameObject("BelugaCargoRoot");
            storageRoot.transform.SetParent(root, false);
            var identifier = storageRoot.AddComponent<ChildObjectIdentifier>();
            identifier.ClassId = S.ClassId + "Cargo";

            Vector3 at;
            if (marker != null)
                at = root.InverseTransformPoint(marker.position);
            else
            {
                at = Vector3.back * 2f;
                if (Geometry.MeshBounds(art, root, out var b))
                    at = new Vector3(b.center.x, b.center.y, b.min.z);
                Warn($"no VB_Storage: the cargo bay opens at the back of the model {Geometry.V(at)}");
            }

            var door = new GameObject("BelugaCargoDoor");
            door.transform.SetParent(root, false);
            door.transform.localPosition = at;
            var box = door.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = Vector3.one * S.StorageClickBoxSize;

            var container = door.AddComponent<StorageContainer>();
            container.prefabRoot = rootGo;
            container.storageRoot = identifier;
            container.width = S.StorageWidth;
            container.height = S.StorageHeight;
            container.hoverText = S.StorageHoverText;
            container.storageLabel = S.StorageLabel;
            container.preventDeconstructionIfNotEmpty = false;
            if (container.onUse == null)
                container.onUse = new StorageContainer.UseEvent();
            Log($"cargo bay {S.StorageWidth}x{S.StorageHeight} at {Geometry.V(at)}, items under {Geometry.Path(storageRoot.transform, root)} (ChildObjectIdentifier '{identifier.ClassId}')");
            return container;
        }
    }
}
#endif
