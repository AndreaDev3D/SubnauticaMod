#if SN
using AD3D_VehicleSolution.Data;
using AD3D_VehicleSolution.Items;
using HarmonyLib;
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Runtime
{
    // "Write Dugong diagnostics" (mod options): on the first Dugong spawned in a session, writes what the conversion
    // found and did, the whole hierarchy of the cloned Seamoth with its components, and the game's vehicle fields to
    // Dugong_diagnostics.txt next to the plugin DLL; then appends where the pilot and the camera ended up and where
    // the player was put on leaving.
    public static class BelugaDiagnostics
    {
        private static string _path;   // set once the file has been written for the current prefab

        public static string FilePath => Path.Combine(Plugin.PluginFolder, S.DiagnosticsFile);

        // called by each conversion of the prefab (each load of a save): the next Dugong spawned writes a fresh file
        public static void Reset() => _path = null;

        private static bool Wanted => Plugin.ModConfig != null && Plugin.ModConfig.WriteDiagnostics;

        public static void OnSpawn(BelugaController beluga)
        {
            if (_path != null || !Wanted)
                return;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Dugong diagnostics, {DateTime.Now:yyyy-MM-dd HH:mm:ss}, {PluginInfo.PLUGIN_GUID} {PluginInfo.PLUGIN_VERSION}, game {Application.version}, Unity {Application.unityVersion}");
                sb.AppendLine($"Vehicle '{beluga.name}' at {Geometry.V(beluga.transform.position)} rot {Geometry.V(beluga.transform.eulerAngles)}");
                sb.AppendLine("Positions are local to the parent unless 'vehicle space' is said.");
                sb.AppendLine();
                sb.AppendLine("== What the conversion found and did (prefab time) ==");
                foreach (var line in BelugaConversion.Report)
                    sb.AppendLine(line);
                sb.AppendLine();
                sb.AppendLine("== Vehicle fields ==");
                VehicleFields(sb, beluga);
                sb.AppendLine();
                sb.AppendLine("== Markers (vehicle space) ==");
                foreach (var name in S.AllParts.Concat(S.OptionalParts))
                {
                    var t = beluga.model != null ? Geometry.FindPart(beluga.model, name) : null;
                    sb.AppendLine(t == null ? $"{name}: MISSING" : $"{name}: {Geometry.Path(t, beluga.transform)} at {Geometry.V(beluga.transform.InverseTransformPoint(t.position))}, vehicle-space rotation {Geometry.V((Quaternion.Inverse(beluga.transform.rotation) * t.rotation).eulerAngles)}");
                }
                sb.AppendLine();
                sb.AppendLine("== Hierarchy ==");
                Dump(sb, beluga.transform, beluga.transform, 0, beluga);
                sb.AppendLine();
                sb.AppendLine("== In game ==");
                File.WriteAllText(FilePath, sb.ToString());
                _path = FilePath;
                Plugin.Logger.LogInfo($"Dugong: diagnostics written to {_path}");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Dugong: writing the diagnostics failed: {e}");
            }
        }

        public static void Append(string line)
        {
            if (_path == null)
                return;
            try
            {
                File.AppendAllText(_path, $"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Dugong: appending to the diagnostics failed: {e.Message}");
            }
        }

        public static void OnSeated(BelugaController beluga, string report)
        {
            if (_path == null)
                return;
            var player = Player.main;
            var sb = new StringBuilder(report);
            if (player != null)
            {
                sb.Append($"; player world {Geometry.V(player.transform.position)}, parent {Geometry.Path(player.transform.parent, beluga.transform)}");
                if (beluga.seamoth != null)
                {
                    sb.Append($"; hand plugs: L {PlugInfo(beluga, beluga.seamoth.leftHandPlug)}, R {PlugInfo(beluga, beluga.seamoth.rightHandPlug)}");
                    if (beluga.stickL != null)
                        sb.Append($"; VB_StickL at {Geometry.V(beluga.transform.InverseTransformPoint(beluga.stickL.position))}");
                    if (beluga.stickR != null)
                        sb.Append($"; VB_StickR at {Geometry.V(beluga.transform.InverseTransformPoint(beluga.stickR.position))}");
                }
                if (MainCamera.camera != null)
                    sb.Append($"; camera forward (vehicle space) {Geometry.V(beluga.transform.InverseTransformDirection(MainCamera.camera.transform.forward))}, near clip {MainCamera.camera.nearClipPlane}");
            }
            Append(sb.ToString());
        }

        public static void OnExit(BelugaController beluga, string report) => Append("exit: " + report);

        // Where the seated pilot's body really is, in the vehicle's own space: the player, the camera, the main
        // bones of the body model, every renderer of the player (drawn or not) and the two hand holds. Written to
        // the log once per vehicle, whatever the diagnostics option says: it is what the cockpit has to be fitted to.
        public static string PilotBody(BelugaController beluga, Player player)
        {
            var sb = new StringBuilder("pilot body, vehicle space (x right, y up, z forward):");
            try
            {
                var t = beluga.transform;
                sb.Append($" player root {Geometry.V(t.InverseTransformPoint(player.transform.position))}");
                var cam = MainCamera.camera;
                if (cam != null)
                    sb.Append($", camera {Geometry.V(t.InverseTransformPoint(cam.transform.position))} near clip {cam.nearClipPlane:0.###} fov {cam.fieldOfView:0}");
                if (beluga.seamoth != null)
                    sb.Append($", hand holds L {PlugInfo(beluga, beluga.seamoth.leftHandPlug)} R {PlugInfo(beluga, beluga.seamoth.rightHandPlug)}");
                if (beluga.stickL != null)
                    sb.Append($", VB_StickL {Geometry.V(t.InverseTransformPoint(beluga.stickL.position))}");
                if (beluga.stickR != null)
                    sb.Append($", VB_StickR {Geometry.V(t.InverseTransformPoint(beluga.stickR.position))}");

                sb.AppendLine().Append("  bones:");
                var count = 0;
                string[] want = { "head", "neck", "pelvis", "hips", "spine", "clav", "shoulder", "elbow", "hand", "thigh", "knee", "calf", "shin", "leg", "foot", "ankle", "toe", "heel", "ball" };
                string[] skip = { "finger", "thumb", "index", "mid", "ring", "pinky", "attach", "target", "socket", "twist", "roll", "ik" };
                foreach (var bone in player.GetComponentsInChildren<Transform>(true))
                {
                    var name = bone.name.ToLowerInvariant();
                    var wanted = false;
                    foreach (var w in want) if (name.Contains(w)) wanted = true;
                    foreach (var k in skip) if (name.Contains(k)) wanted = false;
                    if (!wanted || bone.GetComponent<Renderer>() != null)
                        continue;
                    sb.Append($" {bone.name} {Geometry.V(t.InverseTransformPoint(bone.position))};");
                    if (++count >= 60) break;
                }

                sb.AppendLine().Append("  renderers of the player:");
                count = 0;
                foreach (var r in player.GetComponentsInChildren<Renderer>(true))
                {
                    var b = r.bounds;
                    sb.Append($" {r.name} [{r.GetType().Name}] {(r.enabled && r.gameObject.activeInHierarchy ? "DRAWN" : "off")} layer {LayerMask.LayerToName(r.gameObject.layer)} "
                        + $"centre {Geometry.V(t.InverseTransformPoint(b.center))} size {Geometry.V(b.size)};");
                    if (++count >= 30) break;
                }
            }
            catch (Exception e)
            {
                sb.Append($" (failed: {e.Message})");
            }
            return sb.ToString();
        }

        private static string PlugInfo(BelugaController beluga, Transform plug) =>
            plug == null ? "(none)" : $"{Geometry.Path(plug, beluga.transform)} at {Geometry.V(beluga.transform.InverseTransformPoint(plug.position))}";

        private static void VehicleFields(StringBuilder sb, BelugaController beluga)
        {
            var root = beluga.transform;
            var sm = beluga.seamoth;
            if (sm == null)
            {
                sb.AppendLine("(no SeaMoth)");
                return;
            }
            string P(Component c) => c == null ? "(none)" : Geometry.Path(c.transform, root);
            string G(GameObject g) => g == null ? "(none)" : Geometry.Path(g.transform, root);

            sb.AppendLine($"forwardForce {sm.forwardForce}, backwardForce {sm.backwardForce}, sidewardForce {sm.sidewardForce}, verticalForce {sm.verticalForce}, sidewaysTorque {sm.sidewaysTorque}, controlSheme {sm.controlSheme}, stabilizeRoll {sm.stabilizeRoll}, playerSits {sm.playerSits}, enginePowerConsumption {sm.enginePowerConsumption}");
            sb.AppendLine($"playerPosition {G(sm.playerPosition)}; leftHandPlug {P(sm.leftHandPlug)}; rightHandPlug {P(sm.rightHandPlug)}; handLabel '{sm.handLabel}'; playerFullyEntered {sm.playerFullyEntered}");
            var collision = AccessTools.Field(typeof(Vehicle), "collisionModel")?.GetValue(sm) as GameObject[];
            sb.AppendLine("collisionModel " + (collision == null ? "(null)" : string.Join(", ", collision.Select(G))));
            sb.AppendLine("disableDockedColliders " + (sm.disableDockedColliders == null ? "(null)" : string.Join(", ", sm.disableDockedColliders.Select(P))));
            sb.AppendLine("disableOnDock " + (sm.disableOnDock == null ? "(null)" : string.Join(", ", sm.disableOnDock.Select(G))));
            sb.AppendLine($"upgradesInput {P(sm.upgradesInput)} collider {P(sm.upgradesInput != null ? sm.upgradesInput.collider : null)}; modulesRoot {P(sm.modulesRoot)}");
            sb.AppendLine($"mainAnimator {P(sm.mainAnimator)} controller {(sm.mainAnimator != null && sm.mainAnimator.runtimeAnimatorController != null ? sm.mainAnimator.runtimeAnimatorController.name : "(none)")}; SeaMoth.animator {P(sm.animator)}");
            sb.AppendLine($"subName {P(sm.subName)}; hullName {P(sm.subName != null ? sm.subName.hullName : null)}; vehicleName '{sm.vehicleName}'");
            if (sm.crushDamage != null)
                sb.AppendLine($"CrushDamage kBaseCrushDepth {sm.crushDamage.kBaseCrushDepth}, crushDepth {sm.crushDamage.crushDepth}, extra {sm.crushDamage.extraCrushDepth}");
            if (sm.liveMixin != null)
                sb.AppendLine($"LiveMixin maxHealth {sm.liveMixin.maxHealth}, health {sm.liveMixin.health}, data '{(sm.liveMixin.data != null ? sm.liveMixin.data.name : "(none)")}'");
            var rb = sm.useRigidbody;
            if (rb != null)
                sb.AppendLine($"Rigidbody {P(rb)} mass {rb.mass}, drag {rb.drag}, angularDrag {rb.angularDrag}, centerOfMass {Geometry.V(rb.centerOfMass)}, inertiaTensor {Geometry.V(rb.inertiaTensor)}, kinematic {rb.isKinematic}, interpolation {rb.interpolation}");
            sb.AppendLine($"lightsParent {G(sm.lightsParent)}; toggleLights {P(sm.toggleLights)} lightsParent {G(sm.toggleLights != null ? sm.toggleLights.lightsParent : null)}");
            if (sm.volumeticLights != null)
                foreach (var vl in sm.volumeticLights)
                    sb.AppendLine($"  volumetric light {P(vl)} volumGO {G(vl != null ? vl.volumGO : null)} lightSource {P(vl != null ? vl.lightSource : null)}");
            if (sm.storageInputs != null)
                foreach (var si in sm.storageInputs)
                    if (si != null)
                        sb.AppendLine($"  storage input slot {si.slotID} {P(si)} collider {P(si.collider)} model {G(si.model)}");
            if (sm.torpedoSilos != null)
                sb.AppendLine("torpedoSilos " + string.Join(", ", sm.torpedoSilos.Select(G)));
            sb.AppendLine($"torpedoTubeLeft {P(sm.torpedoTubeLeft)}, torpedoTubeRight {P(sm.torpedoTubeRight)}; screenEffectModel {G(sm.screenEffectModel)}; bubbles {P(sm.bubbles)}");
            var energy = root.GetComponent<EnergyMixin>();
            if (energy != null)
                sb.AppendLine($"EnergyMixin storageRoot {P(energy.storageRoot)}, defaultBattery {energy.defaultBattery}");
            foreach (var ght in root.GetComponentsInChildren<GenericHandTarget>(true))
                sb.AppendLine($"GenericHandTarget {P(ght)}: hover [{Events(ght.onHandHover)}] click [{Events(ght.onHandClick)}]");
            foreach (var ping in root.GetComponentsInChildren<PingInstance>(true))
                sb.AppendLine($"PingInstance {P(ping)} type {ping.pingType} origin {P(ping.origin)}");
            foreach (var sky in root.GetComponentsInChildren<SkyApplier>(true))
                sb.AppendLine($"SkyApplier {P(sky)} renderers {(sky.renderers != null ? sky.renderers.Length : 0)} anchorSky {sky.anchorSky} dynamic {sky.dynamic}");
            if (beluga.cargo != null)
                sb.AppendLine($"cargo {P(beluga.cargo)} {beluga.cargo.width}x{beluga.cargo.height}, storageRoot {P(beluga.cargo.storageRoot)}");
            sb.AppendLine($"hidden: {beluga.hiddenRenderers?.Length ?? 0} renderers, {beluga.hiddenColliders?.Length ?? 0} colliders, {beluga.hiddenCanvases?.Length ?? 0} canvases; pinned {beluga.pinned?.Length ?? 0}; follow seat {beluga.followSeat?.Length ?? 0}");
        }

        private static string Events(UnityEngine.Events.UnityEventBase e)
        {
            if (e == null)
                return "(null)";
            var list = Enumerable.Range(0, e.GetPersistentEventCount())
                .Select(i => $"{(e.GetPersistentTarget(i) != null ? e.GetPersistentTarget(i).GetType().Name : "null")}.{e.GetPersistentMethodName(i)}");
            return string.Join(", ", list);
        }

        private static void Dump(StringBuilder sb, Transform t, Transform root, int depth, BelugaController beluga)
        {
            var pad = new string(' ', depth * 2);
            var vehicleSpace = root.InverseTransformPoint(t.position);
            sb.AppendLine($"{pad}{t.name} [{(t.gameObject.activeSelf ? "on" : "OFF")}] layer {LayerMask.LayerToName(t.gameObject.layer)} pos {Geometry.V(t.localPosition)} rot {Geometry.V(t.localEulerAngles)} scale {Geometry.V(t.localScale)} vehicle-space {Geometry.V(vehicleSpace)}");
            foreach (var c in t.GetComponents<Component>())
            {
                if (c == null)
                {
                    sb.AppendLine($"{pad}  - (missing script)");
                    continue;
                }
                if (c is Transform)
                    continue;
                sb.AppendLine($"{pad}  - {ComponentInfo(c, beluga)}");
            }
            foreach (Transform child in t)
                Dump(sb, child, root, depth + 1, beluga);
        }

        private static string ComponentInfo(Component c, BelugaController beluga)
        {
            var name = c.GetType().Name;
            switch (c)
            {
                case Renderer r:
                    var hidden = beluga.hiddenRenderers != null && beluga.hiddenRenderers.Contains(r) ? " SWITCHED-OFF-BY-DUGONG" : "";
                    var mats = r.sharedMaterials != null ? string.Join(", ", r.sharedMaterials.Select(m => m != null ? $"{m.name} ({(m.shader != null ? m.shader.name : "?")})" : "null")) : "";
                    return $"{name} enabled {r.enabled}{hidden} materials [{mats}]";
                case Collider col:
                    var off = beluga.hiddenColliders != null && beluga.hiddenColliders.Contains(col) ? " SWITCHED-OFF-BY-DUGONG" : "";
                    var shape = col switch
                    {
                        BoxCollider b => $"centre {Geometry.V(b.center)} size {Geometry.V(b.size)}",
                        SphereCollider s => $"centre {Geometry.V(s.center)} radius {s.radius}",
                        CapsuleCollider cap => $"centre {Geometry.V(cap.center)} radius {cap.radius} height {cap.height} dir {cap.direction}",
                        MeshCollider m => $"mesh {(m.sharedMesh != null ? m.sharedMesh.name : "null")} convex {m.convex}",
                        _ => "",
                    };
                    return $"{name} enabled {col.enabled}{off} trigger {col.isTrigger} {shape} material {(col.sharedMaterial != null ? col.sharedMaterial.name : "none")}";
                case Light l:
                    return $"{name} enabled {l.enabled} {l.type} range {l.range} angle {l.spotAngle} intensity {l.intensity} color {l.color}";
                case Rigidbody rb:
                    return $"{name} mass {rb.mass} kinematic {rb.isKinematic}";
                case Animator a:
                    return $"{name} enabled {a.enabled} cullingMode {a.cullingMode} controller {(a.runtimeAnimatorController != null ? a.runtimeAnimatorController.name : "none")}";
                case Canvas cv:
                    return $"{name} enabled {cv.enabled} {cv.renderMode}";
                case MeshFilter mf:
                    return $"{name} mesh {(mf.sharedMesh != null ? mf.sharedMesh.name : "null")}";
                case Behaviour b:
                    return $"{name} enabled {b.enabled}";
                default:
                    return name;
            }
        }
    }
}
#endif
