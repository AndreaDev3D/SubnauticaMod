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
    // Turns an inactive clone of the Seamoth prefab into the Dugong, once, before Nautilus caches it:
    //  - the Dugong model from the bundle goes under the root (and is shifted so VB_Dock sits where the Seamoth's top is);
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

        internal static void Log(string line)
        {
            Report.Add(line);
            Plugin.Logger.LogInfo("Dugong: " + line);
        }

        internal static void Warn(string line)
        {
            Report.Add("WARNING " + line);
            Plugin.Logger.LogWarning("Dugong: " + line);
        }

        internal static void Detail(string line) => Report.Add("  " + line);

        public static void Convert(GameObject rootGo, GameObject artPrefab)
        {
            Report.Clear();
            BelugaDiagnostics.Reset();   // every load of the prefab writes a fresh file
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

            // The Seamoth's animator raises the "player entered" animation event (ForwardOnPlayerEntered ->
            // SeaMoth.OnPlayerEntered -> playerFullyEntered). With its renderers off, a culling animator would stop and
            // the event would never come, leaving the exit key dead; so it always animates.
            foreach (var animator in rootGo.GetComponentsInChildren<Animator>(true))
            {
                var was = animator.cullingMode;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                Log($"Seamoth Animator at {Geometry.Path(animator.transform, root)}: cullingMode {was} -> {animator.cullingMode}");
            }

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
                Warn($"the bundle prefab has no '{S.ColliderChild}' child: the Dugong has NO hull colliders (it will pass through everything)");
            Log($"model '{model.name}', colliders '{(colliders != null ? colliders.name : "(none)")}'");

            foreach (var rb in art.GetComponentsInChildren<Rigidbody>(true))
            {
                Warn($"removed a Rigidbody from the model at {Geometry.Path(rb.transform, root)} (the vehicle has its own)");
                Object.DestroyImmediate(rb);
            }
            foreach (var animator in art.GetComponentsInChildren<Animator>(true))
            {
                // an FBX import Animator: the parts are moved by BelugaController. Destroyed, not disabled, so nothing
                // that enables animators (or finds one with GetComponentInChildren) can wake it and fight the controller.
                Detail($"destroyed the model's Animator at {Geometry.Path(animator.transform, root)}");
                Object.DestroyImmediate(animator);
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

            // the hull's shine from the Seamoth's own hull material (Nautilus gives every material the same numbers)
            Renderer seamothHullRenderer = null;
            try
            {
                seamothHullRenderer = BelugaShine.Apply(rootGo, hull, art);
            }
            catch (System.Exception e)
            {
                Warn($"shine: matching the Seamoth's hull failed, the Dugong keeps Nautilus' values ({e.GetType().Name}: {e.Message})");
            }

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
            var optionalFound = new List<string>();
            foreach (var name in S.OptionalParts)
            {
                parts[name] = Geometry.FindPart(model, name);
                if (parts[name] != null)
                    optionalFound.Add(name);
            }
            Log($"optional parts found: {(optionalFound.Count > 0 ? string.Join(", ", optionalFound) : "none")} (a missing one keeps the Seamoth's position)");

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

            // the parts where they end up (after the dock shift), in vehicle space
            foreach (var name in S.AllParts.Concat(S.OptionalParts))
                if (P(name) != null)
                    Detail($"{name} -> {Geometry.Path(P(name), root)} at {Geometry.V(root.InverseTransformPoint(P(name).position))}");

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
                Warn("the model has no colliders: the Seamoth's colliders are KEPT, so the Dugong collides with the Seamoth's shape");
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

            // the model's colliders take the layer the Seamoth's solid hull used (the bundle's layers are the Unity
            // project's, which need not match the game's)
            if (replaceColliders)
            {
                var hullLayers = hiddenColliders.Where(c => !c.isTrigger).GroupBy(c => c.gameObject.layer).OrderByDescending(g => g.Count()).ToList();
                if (hullLayers.Count > 0)
                {
                    var layer = hullLayers[0].Key;
                    Detail("Seamoth solid hull collider layers: " + string.Join(", ", hullLayers.Select(g => $"{LayerMask.LayerToName(g.Key)} ({g.Key}) x{g.Count()}")));
                    var objects = new HashSet<GameObject>(ownColliders.Select(c => c.gameObject));
                    if (colliders != null)
                        objects.Add(colliders.gameObject);
                    foreach (var go in objects)
                        go.layer = layer;
                    Log($"model collider objects ({objects.Count}) -> layer '{LayerMask.LayerToName(layer)}' ({layer}), the Seamoth hull's most common");
                }
                else
                    Warn("no solid Seamoth hull collider to take a layer from: the model's colliders keep their own layers");
            }

            // Vehicle.collisionModel (private): the objects the game deactivates while docked or grabbed
            var collisionField = replaceColliders ? AccessTools.Field(typeof(Vehicle), "collisionModel") : null;
            if (!replaceColliders)
                Log("Vehicle.collisionModel and disableDockedColliders left as the Seamoth has them");
            else if (collisionField != null)
            {
                // appended, not replaced: whatever else the game switches with it (its own collision objects, which
                // stay off anyway) keeps being handled the game's way
                var old = collisionField.GetValue(seamoth) as GameObject[];
                Detail("Vehicle.collisionModel was: " + (old == null ? "(null)" : string.Join(", ", old.Select(g => g != null ? Geometry.Path(g.transform, root) : "(null)"))));
                var list = old ?? new GameObject[0];
                if (colliders != null)
                    list = new[] { colliders.gameObject }.Concat(list).ToArray();
                collisionField.SetValue(seamoth, list);
                Log($"Vehicle.collisionModel: {(colliders != null ? Geometry.Path(colliders, root) + " added" : "nothing added (no Collider child)")}; {list.Length} objects");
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
                if (P(S.Eye) != null)
                {
                    // Vehicle.playerPosition is where the game's seated pose hangs from, a few cm under the camera, not the
                    // cushion: start it there, so the in-game eye check only trims it (VB_Seat was 0.7 m off on 2026-11-28)
                    newSeat = root.InverseTransformPoint(P(S.Eye).position) - S.EyeAboveSeatPoint;
                    var cushion = P(S.Seat) != null ? root.InverseTransformPoint(P(S.Seat).position) : (Vector3?)null;
                    Log($"seat starts at VB_Eye - EyeAboveSeatPoint {Geometry.V(S.EyeAboveSeatPoint)} = {Geometry.V(newSeat)}"
                        + (cushion.HasValue ? $" (VB_Seat, the cushion, is at {Geometry.V(cushion.Value)}, {Geometry.V(newSeat - cushion.Value)} below it; the old start)" : " (no VB_Seat)"));
                }
                else if (P(S.Seat) != null)
                {
                    // the eye guessed DefaultEyeAboveSeat over the cushion, the seat point under that as above
                    var eyeGuess = root.InverseTransformPoint(P(S.Seat).position) + Vector3.up * S.DefaultEyeAboveSeat;
                    newSeat = eyeGuess - S.EyeAboveSeatPoint;
                    Warn($"no VB_Eye: the eye is guessed {S.DefaultEyeAboveSeat} m over VB_Seat, the seat starts at {Geometry.V(newSeat)}, and the eye is not aligned in game");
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
            bool stickLFollows = PlaceHand(handL, P(S.StickL), P(S.HandL), S.HandOffsetL, "left", root, seatDelta, followSeat);
            bool stickRFollows = PlaceHand(handR, P(S.StickR), P(S.HandR), S.HandOffsetR, "right", root, seatDelta, followSeat);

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

            // ---------------------------------------------------------- upgrade bay: our lid and module models to the game
            if (seamoth.upgradesInput != null)
            {
                try
                {
                    SetUpUpgradeBay(seamoth.upgradesInput, root, model, P);
                }
                catch (System.Exception e)
                {
                    Warn($"upgrade bay: setting up the lid and module models failed ({e.GetType().Name}: {e.Message}); the Seamoth's (hidden) ones stay in use");
                }
            }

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

            MoveStorageInputs(seamoth, root, P(S.ModuleStorageL), P(S.ModuleStorageR), pins);
            MoveTorpedoTubes(seamoth, root, P(S.Torpedo), pins);

            // every click target the Dugong has: a trigger is only clickable on the Useable layer (Targeting.Filter)
            foreach (var c in functional)
            {
                var target = HandTargetOf(c.transform, root);
                if (target == null)
                    continue;
                var ok = !c.isTrigger || c.gameObject.layer == LayerID.Useable;
                if (ok)
                    Detail($"click target {Geometry.Path(c.transform, root)} ({target.GetType().Name}): trigger={c.isTrigger} layer={LayerMask.LayerToName(c.gameObject.layer)}");
                else
                    Warn($"click target {Geometry.Path(c.transform, root)} ({target.GetType().Name}) is a trigger on layer '{LayerMask.LayerToName(c.gameObject.layer)}', not Useable: the game will not offer it (left as the Seamoth has it)");
            }

            // ---------------------------------------------------------- bubbles
            if (S.MoveBubblesToProps && seamoth.bubbles != null && P(S.PropL) != null && P(S.PropR) != null)
            {
                // One stream behind each thruster. (The middle point between the two propellers, used at first, is
                // inside the cabin: the bubbles came out behind the pilot's seat.) The game plays and stops the one
                // particle system it knows; the second is its child, so it plays and stops with it.
                var astern = root.TransformVector(Vector3.back * S.BubblesBehindProp);
                var bubbles = seamoth.bubbles.transform;
                bubbles.position = P(S.PropL).position + astern;
                var twin = Object.Instantiate(seamoth.bubbles.gameObject, bubbles);
                twin.name = seamoth.bubbles.gameObject.name + "_Right";
                twin.transform.position = P(S.PropR).position + astern;
                twin.transform.rotation = bubbles.rotation;
                twin.transform.localScale = Vector3.one;
                pins.Add(bubbles);
                Detail($"bubbles {Geometry.Path(bubbles, root)} moved behind the left propeller, with a twin behind the right one");
            }

            // ---------------------------------------------------------- beacon
            try
            {
                SetPingType(rootGo, root);
            }
            catch (System.Exception e)
            {
                Warn($"setting the Dugong's beacon type failed, it keeps the Seamoth's ({e.GetType().Name}: {e.Message})");
            }

            // ---------------------------------------------------------- hover text
            // Vehicle.OnHandHover shows handLabel through Language (translate: true); the key is registered in Plugin,
            // and a missing key would show as is
            Log($"Vehicle.handLabel '{seamoth.handLabel}' -> '{S.HandLabel}'");
            seamoth.handLabel = S.HandLabel;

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
            // the one that lights the Seamoth's hull (the shine depends on its sky), else the root's, else any
            SkyApplier source = null;
            try
            {
                source = BelugaShine.HullSkyApplier(rootGo, seamothHullRenderer);
            }
            catch (System.Exception e)
            {
                Warn($"shine: reading the Seamoth's sky appliers failed ({e.GetType().Name}: {e.Message})");
            }
            if (source == null)
                source = rootGo.GetComponent<SkyApplier>();
            if (source == null)
                source = rootGo.GetComponentInChildren<SkyApplier>(true);
            var sky = art.AddComponent<SkyApplier>();
            sky.renderers = art.GetComponentsInChildren<Renderer>(true);
            if (source != null)
            {
                sky.anchorSky = source.anchorSky;
                sky.emissiveFromPower = source.emissiveFromPower;
                sky.customSkyPrefab = source.customSkyPrefab;
            }
            else
                sky.anchorSky = Skies.Auto;
            // always dynamic: a SkyApplier with dynamic off switches itself off after Start (SkyApplier.Start), and
            // the Dugong would keep the sky of the biome it spawned in
            sky.dynamic = true;
            Log($"SkyApplier on the model: {sky.renderers.Length} renderers, anchorSky {sky.anchorSky}, dynamic {sky.dynamic} (forced; the source's is {(source != null ? source.dynamic.ToString() : "-")}) (copied from {(source != null ? Geometry.Path(source.transform, root) : "defaults")})");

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

        // The Seamoth's beacon becomes the Dugong's own PingType (BelugaUiArt; only when Ping_Dugong.png is there).
        // PingInstance.pingType is a prefab value, not saved: Dugongs loaded from a save take it from here as well, and
        // keep their saved colour, visibility and id.
        private static void SetPingType(GameObject rootGo, Transform root)
        {
            var pings = rootGo.GetComponentsInChildren<PingInstance>(true);
            if (pings.Length == 0)
            {
                Warn("no PingInstance on the Seamoth clone: the Dugong has no beacon");
                return;
            }
            foreach (var ping in pings)
            {
                if (!BelugaUiArt.HasPingType)
                    Detail($"beacon {Geometry.Path(ping.transform, root)}: PingType {ping.pingType} kept (no Dugong beacon type)");
                else if (ping.pingType != PingType.Seamoth)
                    Detail($"beacon {Geometry.Path(ping.transform, root)}: PingType {ping.pingType} is not the Seamoth's: left");
                else
                {
                    ping.pingType = BelugaUiArt.PingType;
                    Log($"beacon {Geometry.Path(ping.transform, root)}: PingType Seamoth -> {ping.pingType} (colour and visibility are saved per beacon and stay)");
                }
            }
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
        private static bool PlaceHand(HandSnapshot hand, Transform ourStick, Transform marker, Vector3 nudge, string side, Transform root, Vector3 seatDelta, List<Transform> followSeat)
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
            // how the Seamoth's hand is turned (the arm IK gives the hand bone the plug's rotation): for VB_HandL/R's axes
            var r = hand.PlugRot;
            var stickNote = "";
            if (seamothStick != null)
            {
                var stickRot = Quaternion.Inverse(root.rotation) * seamothStick.rotation;
                var inStick = Quaternion.Inverse(stickRot) * r;
                stickNote = $"; relative to the Seamoth's stick: rotation {Geometry.V(inStick.eulerAngles)}, offset {Geometry.V(Quaternion.Inverse(stickRot) * (hand.PlugPos - hand.StickPos))} (stick axes)";
            }
            Log($"{side} hand plug in the Seamoth (vehicle space x right, y up, z forward): at {Geometry.V(hand.PlugPos)}, rotation {Geometry.V(r.eulerAngles)}: its x axis points {Geometry.V(r * Vector3.right)}, y {Geometry.V(r * Vector3.up)}, z {Geometry.V(r * Vector3.forward)}{stickNote}");

            // first the plug's own pose, absolute, whatever its parent did when the seat moved
            plug.position = root.TransformPoint(plugNew);
            plug.rotation = root.rotation * hand.PlugRot;

            if (ourStick == null)
            {
                plug.position += root.TransformVector(nudge);
                followSeat.Add(plug);
                Warn($"no VB_Stick for the {side} hand: the hand holds where the Seamoth's stick would be, relative to the pilot");
                return false;
            }

            var moved = false;
            if (S.MoveSticksToSeamothGrip && seamothStick != null)
            {
                var target = hand.StickPos + seatDelta;
                var move = target - root.InverseTransformPoint(ourStick.position);
                if (move.magnitude <= S.MaxStickMove)
                {
                    ourStick.position = root.TransformPoint(target);
                    followSeat.Add(ourStick);
                    moved = true;
                    Log($"{side} stick moved by {Geometry.V(move)} to the Seamoth's stick place");
                }
                else
                    Warn($"{side} stick would move {move.magnitude:0.00} m (more than {S.MaxStickMove} m): left where the artist put it, the hand goes to it");
            }
            else if (S.MoveSticksToSeamothGrip)
                // the normal case for this model: its sticks are where the artist put them
                Log($"the Seamoth's {side} stick was not identified by name: VB_Stick stays where the artist put it, the hand goes to it");

            if (marker != null)
            {
                // the hand goes to VB_HandL/R (a child of the stick, so it tilts with it)
                if (!marker.IsChildOf(ourStick))
                    Warn($"{marker.name} is not under {ourStick.name}: the hand goes there but does not tilt with the stick");
                plug.position = marker.position + root.TransformVector(nudge);
                var useMarkerRotation = S.HandUseMarkerRotation;   // a setting
                if (useMarkerRotation)
                    plug.rotation = marker.rotation * Quaternion.Euler(S.HandRotationOffset);
                plug.SetParent(marker, true);
                var markerRot = Quaternion.Inverse(root.rotation) * marker.rotation;
                Log($"{side} hand goes to {marker.name} at {Geometry.V(root.InverseTransformPoint(marker.position))}{(nudge != Vector3.zero ? $" nudged by {Geometry.V(nudge)}" : "")}: plug at {Geometry.V(root.InverseTransformPoint(plug.position))}, "
                    + $"rotation {Geometry.V((Quaternion.Inverse(root.rotation) * plug.rotation).eulerAngles)} ({(useMarkerRotation ? $"the marker's x {Geometry.V(S.HandRotationOffset)}" : "the Seamoth's; the marker's own is " + Geometry.V(markerRot.eulerAngles))}) "
                    + $"(it was {Geometry.V(plugNew - root.InverseTransformPoint(marker.position))} from the Seamoth's hold relative to the pilot)");
                return moved;
            }

            if (moved)
            {
                plug.position += root.TransformVector(nudge);
                plug.SetParent(ourStick, true);
                Log($"{side} hand holds the moved stick at {Geometry.V(root.InverseTransformPoint(plug.position))}");
                return true;
            }

            // the hand goes to our stick's grip
            var grip = root.InverseTransformPoint(ourStick.position) + Vector3.up * 0.15f;
            if (Geometry.MeshBounds(ourStick, root, out var b))
            {
                var bottom = Mathf.Min(b.min.y, root.InverseTransformPoint(ourStick.position).y);
                grip = new Vector3(b.center.x, Mathf.Lerp(bottom, b.max.y, S.GripHeightFraction), b.center.z);
            }
            plug.position = root.TransformPoint(grip + Vector3.back * S.HandBehindGrip + Vector3.up * S.HandAboveGrip + nudge);
            plug.SetParent(ourStick, true);
            Log($"{side} hand goes to VB_Stick's grip at {Geometry.V(grip)}, plug at {Geometry.V(root.InverseTransformPoint(plug.position))}{(nudge != Vector3.zero ? $" (nudged by {Geometry.V(nudge)})" : "")} (no {(side == "left" ? S.HandL : S.HandR)}; it was {Geometry.V(plugNew - grip)} from the Seamoth's hold relative to the pilot)");
            return false;
        }

        // The Seamoth's VehicleUpgradeConsoleInput already swings its flap (Update: flap.localRotation = Lerp(
        // Euler(anglesClosed), Euler(anglesOpened), t) while its sequence runs: open from the console's click and while
        // docked in a moonpool, closed when the PDA closes, undocked or in a Cyclops) and shows slots[i].model while slot
        // slots[i].id holds a module (UpdateVisuals, on Awake, when Vehicle.Awake hands it the Equipment, and on every
        // equip/unequip). So our lid becomes its flap and our module objects its slot models; nothing of ours runs.
        // Other readers: Vehicle.docked -> SetDocked; CyclopsVehicleStorageTerminalManager reads slots.Length and each
        // slots[i].id (both kept). Missing parts keep the Seamoth's (hidden) flap or slot model.
        private static void SetUpUpgradeBay(VehicleUpgradeConsoleInput console, Transform root, Transform model, System.Func<string, Transform> P)
        {
            // ----- the lid
            var lid = P(S.UpgradesLid);
            Vector3 closed = Vector3.zero, opened = Vector3.zero;
            var lidOk = false;
            if (lid == null)
                Log($"upgrade bay: no {S.UpgradesLid}: the Seamoth's (hidden) flap keeps swinging, nothing shows");
            else
            {
                var hullCentre = Geometry.MeshBounds(model, root, out var mb) ? mb.center : Vector3.zero;
                var pivot = root.InverseTransformPoint(lid.position);
                var middle = Geometry.MeshBounds(lid, root, out var lb) ? lb.center : pivot;
                var arm = middle - pivot;
                var axis = S.UpgradesLidAxis.normalized;
                // of the two senses about the set axis, the one that carries the lid's middle up and out
                float Score(float sign)
                {
                    var swung = pivot + Quaternion.AngleAxis(sign * S.UpgradesLidOpenAngle, axis) * arm;
                    return (swung.y - middle.y) + ((swung - hullCentre).magnitude - (middle - hullCentre).magnitude);
                }
                var sign = Score(1f) >= Score(-1f) ? 1f : -1f;
                var angle = sign * S.UpgradesLidOpenAngle;
                var swungMiddle = pivot + Quaternion.AngleAxis(angle, axis) * arm;
                // the game sets the flap's LOCAL rotation: turn the vehicle-space hinge rotation into the lid's parent's space
                var vehicleDelta = Quaternion.AngleAxis(angle, axis);
                var worldDelta = root.rotation * vehicleDelta * Quaternion.Inverse(root.rotation);
                var parentRot = lid.parent != null ? lid.parent.rotation : Quaternion.identity;
                var openLocal = Quaternion.Inverse(parentRot) * worldDelta * parentRot * lid.localRotation;
                closed = lid.localRotation.eulerAngles;
                opened = openLocal.eulerAngles;
                // Quaternion.Lerp between the two Euler rotations: keep them in the same hemisphere so the lid swings the
                // short way (adding 360 to one angle flips the quaternion's sign, not the rotation)
                if (Quaternion.Dot(Quaternion.Euler(closed), Quaternion.Euler(opened)) < 0f)
                    opened.x += 360f;
                var free = Hinge.Make(root, lid, S.UpgradesLidOpenAngle, 1f, 1f, hullCentre).Choice;   // reads only
                Log($"upgrade bay: {S.UpgradesLid} at {Geometry.V(pivot)} (its middle {Geometry.V(middle)}) opens {angle:+0;-0} deg about the vehicle's {Geometry.V(axis)} axis: middle goes to {Geometry.V(swungMiddle)} "
                    + $"(rises {swungMiddle.y - middle.y:0.00} m, moves out {(swungMiddle - hullCentre).magnitude - (middle - hullCentre).magnitude:0.00} m); local angles closed {Geometry.V(closed)} -> opened {Geometry.V(opened)}; "
                    + $"a free search over all axes would pick: {free}; the Seamoth's flap {(console.flap != null ? Geometry.Path(console.flap, root) : "(none)")} used {Geometry.V(console.anglesClosed)} -> {Geometry.V(console.anglesOpened)}, open {console.timeOpen} s, close {console.timeClose} s");
                if (lid.GetComponentInChildren<Collider>(true) != null)
                    Detail($"upgrade bay: {S.UpgradesLid} has a collider; it swings with the lid");
                lidOk = true;
            }

            // ----- the module models, by slot id (not by array index)
            var slots = console.slots ?? new VehicleUpgradeConsoleInput.Slot[0];
            var newModels = new GameObject[slots.Length];
            var lines = new List<string>();
            var ours = 0;
            for (var i = 0; i < slots.Length; i++)
            {
                var id = slots[i].id ?? "";
                var old = slots[i].model;
                var oldNote = old != null ? $"{Geometry.Path(old.transform, root)} at {Geometry.V(root.InverseTransformPoint(old.transform.position))}" : "(none)";
                newModels[i] = old;
                Transform mine = null;
                if (id.StartsWith(S.UpgradeSlotIdPrefix, System.StringComparison.Ordinal))
                    mine = P(S.UpgradeModulePrefix + id.Substring(S.UpgradeSlotIdPrefix.Length));
                if (mine != null)
                {
                    newModels[i] = mine.gameObject;
                    ours++;
                    lines.Add($"[{i}] {id}: {mine.name} at {Geometry.V(root.InverseTransformPoint(mine.position))} (was {oldNote})");
                }
                else
                    lines.Add($"[{i}] {id}: kept {oldNote} (no {S.UpgradeModulePrefix}{(id.StartsWith(S.UpgradeSlotIdPrefix, System.StringComparison.Ordinal) ? id.Substring(S.UpgradeSlotIdPrefix.Length) : "?")})");
            }

            // ----- hand over (all at once, after everything above worked)
            if (lidOk)
            {
                console.flap = lid;
                console.anglesClosed = closed;
                console.anglesOpened = opened;
            }
            for (var i = 0; i < slots.Length; i++)
            {
                var old = slots[i].model;
                if (newModels[i] == old)
                    continue;
                // the Seamoth's own model is no longer the game's to switch: off for good (its renderers are hidden anyway)
                if (old != null)
                    old.SetActive(false);
                slots[i].model = newModels[i];
                newModels[i].SetActive(false);   // the console's UpdateVisuals switches it on while the slot holds a module
            }
            console.slots = slots;
            Log($"upgrade bay: {ours} of {slots.Length} slot models are ours: {string.Join("; ", lines)}");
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

        // SeaMoth.storageInputs: the storage module flaps and their click boxes, two a side. Each side moves as a group
        // (keeping the spacing of its slots) so its centre lands on VB_ModuleStorageL/R.
        private static void MoveStorageInputs(SeaMoth seamoth, Transform root, Transform left, Transform right, List<Transform> pins)
        {
            var inputs = (seamoth.storageInputs ?? new SeamothStorageInput[0]).Where(si => si != null).ToList();
            if (inputs.Count == 0)
            {
                Warn("SeaMoth.storageInputs is empty: no storage module flaps to place");
                return;
            }
            Vector3 Centre(SeamothStorageInput si) => si.collider != null ? Geometry.ColliderCentre(si.collider) : si.transform.position;

            foreach (var isLeft in new[] { true, false })
            {
                var name = isLeft ? S.ModuleStorageL : S.ModuleStorageR;
                var marker = isLeft ? left : right;
                var group = inputs.Where(si => root.InverseTransformPoint(Centre(si)).x < 0f == isLeft).ToList();
                if (group.Count == 0)
                    continue;
                var slots = string.Join(", ", group.Select(si => si.slotID));
                if (marker == null)
                {
                    Log($"no {name}: storage module slots {slots} stay where the Seamoth has them");
                    foreach (var si in group)
                        Detail($"storage module input slot {si.slotID}: {Geometry.Path(si.transform, root)} at {Geometry.V(root.InverseTransformPoint(Centre(si)))}");
                    continue;
                }
                var centre = Vector3.zero;
                foreach (var si in group)
                    centre += Centre(si);
                centre /= group.Count;
                var delta = marker.position - centre;
                foreach (var si in group)
                {
                    si.transform.position += delta;
                    pins.Add(si.transform);
                    if (si.collider != null && !si.collider.transform.IsChildOf(si.transform))
                    {
                        si.collider.transform.position += delta;
                        pins.Add(si.collider.transform);
                    }
                    Detail($"storage module input slot {si.slotID}: {Geometry.Path(si.transform, root)} now at {Geometry.V(root.InverseTransformPoint(Centre(si)))}");
                }
                Log($"storage module slots {slots} moved by {Geometry.V(root.InverseTransformVector(delta))} to {name}");
            }
        }

        // SeaMoth.torpedoTubeLeft/Right: only their positions are used (Vehicle.TorpedoShot aims along the camera).
        // Both move together so their midpoint lands on VB_Torpedo.
        private static void MoveTorpedoTubes(SeaMoth seamoth, Transform root, Transform marker, List<Transform> pins)
        {
            var tubes = new[] { seamoth.torpedoTubeLeft, seamoth.torpedoTubeRight }.Where(t => t != null).Distinct().ToList();
            if (tubes.Count == 0)
            {
                Warn("the Seamoth has no torpedo tubes set");
                return;
            }
            if (marker == null)
            {
                Log($"no {S.Torpedo}: torpedoes leave from the Seamoth's tubes " + string.Join(", ", tubes.Select(t => Geometry.V(root.InverseTransformPoint(t.position)))));
                return;
            }
            var mid = Vector3.zero;
            foreach (var t in tubes)
                mid += t.position;
            mid /= tubes.Count;
            var delta = marker.position - mid;
            foreach (var t in tubes)
            {
                // a tube under another one moves with it
                if (!tubes.Any(o => o != t && t.IsChildOf(o)))
                    t.position += delta;
                pins.Add(t);
            }
            Log($"torpedo tubes moved by {Geometry.V(root.InverseTransformVector(delta))} to {S.Torpedo}: " + string.Join(", ", tubes.Select(t => $"{Geometry.Path(t, root)} {Geometry.V(root.InverseTransformPoint(t.position))}")));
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
            // a trigger is only a click target on the Useable layer (Targeting.Filter); a solid box would block the player
            door.layer = LayerID.Useable;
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
            Log($"cargo bay {S.StorageWidth}x{S.StorageHeight} at {Geometry.V(at)}, click box trigger on layer '{LayerMask.LayerToName(door.layer)}' ({door.layer}), items under {Geometry.Path(storageRoot.transform, root)} (ChildObjectIdentifier '{identifier.ClassId}')");
            return container;
        }
    }
}
#endif
