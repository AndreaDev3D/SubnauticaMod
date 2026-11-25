#if SN
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // Cyclops mooring, experiment E1 (docs/modular-base.md, "Cyclops mooring"): measure only, no behaviour. When a
    // Cyclops (SubRoot.isCyclops) comes within 60 m of a finished module, its hull comes within 15 m of one, or the player
    // pilots it, one "[ModularBase] CYCLOPS" block is logged, each of the three once per Cyclops and session. It holds
    // what the mooring design needs and the decompiled code does not have (prefab data): the rigidbody, the components
    // that move or freeze it, the hull box and its lowest point, the hatches with their insideSpawn / outsideExit, the
    // power cells, and the keel hatch against the nearest module's roof. Read-only: nothing is added to the Cyclops,
    // no field is written, nothing is parented; it cannot throw into the game (HabitatSystem.Tick, and its own catch).
    public static class CyclopsProbe
    {
        private const float NearModule = 60f, NearHull = 15f, Every = 3f;

        private static float _next;
        private static readonly HashSet<string> _logged = new HashSet<string>();
        private static readonly Dictionary<int, Bounds> _hull = new Dictionary<int, Bounds>();

        public static void Tick()
        {
            if (Time.time < _next)
                return;
            _next = Time.time + Every;
            try
            {
                if (WaitScreen.IsWaiting || Player.main == null)
                    return;
                var modules = ModuleController.All.Where(m => m != null && m.IsFinished).ToList();
                if (modules.Count == 0)
                    return;
                foreach (var sub in UnityEngine.Object.FindObjectsOfType<SubRoot>())
                {
                    if (sub == null || !sub.isCyclops)
                        continue;
                    int id = sub.GetInstanceID();
                    var nearest = Nearest(modules, sub.transform.position, out float rootDistance);
                    var control = sub.GetComponent<SubControl>();
                    bool piloted = Player.main.currentSub == sub && Player.main.GetMode() == Player.Mode.Piloting
                        || control != null && control.controlMode == SubControl.Mode.DirectInput;
                    if (piloted && _logged.Add($"{id}:piloted"))
                        Log(sub, modules, "the player pilots it");
                    if (rootDistance > NearModule)
                        continue;
                    if (_logged.Add($"{id}:near"))
                        Log(sub, modules, $"within {NearModule:0} m of module {nearest.Id}");
                    var hull = _hull.TryGetValue(id, out var known) ? known : Hull(sub);
                    float hullDistance = modules.Min(m => HullDistance(sub, hull, m.transform.position));
                    if (hullDistance <= NearHull && _logged.Add($"{id}:close"))
                        Log(sub, modules, $"its hull within {NearHull:0} m of a module ({hullDistance:0.0} m)");
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("cyclops.probe", $"Cyclops probe failed: {ex}");
            }
        }

        private static ModuleController Nearest(List<ModuleController> modules, Vector3 point, out float distance)
        {
            ModuleController best = null;
            distance = float.PositiveInfinity;
            foreach (var m in modules)
            {
                float d = Vector3.Distance(m.transform.position, point);
                if (d < distance)
                {
                    distance = d;
                    best = m;
                }
            }
            return best;
        }

        // the distance from a point to the hull box (in the Cyclops' frame)
        private static float HullDistance(SubRoot sub, Bounds hull, Vector3 world)
        {
            var local = sub.transform.InverseTransformPoint(world);
            return Vector3.Distance(local, hull.ClosestPoint(local));
        }

        // the colliders of the Cyclops itself (not a docked vehicle, the player, an item or a creature in it): one box in
        // its frame, from each collider's own box (a box, sphere, capsule or mesh bounds) carried into that frame
        private static Bounds Hull(SubRoot sub) => Hull(sub, out _, out _, out _);

        private static Bounds Hull(SubRoot sub, out int used, out int skipped, out Vector3 lowestWorld)
        {
            used = 0;
            skipped = 0;
            lowestWorld = sub.transform.position;
            bool any = false;
            var box = new Bounds(Vector3.zero, Vector3.zero);
            var root = sub.transform;
            float lowest = float.PositiveInfinity;
            foreach (var c in sub.GetComponentsInChildren<Collider>(false))
            {
                if (c == null || !c.enabled || c.isTrigger || c.GetComponentInParent<Vehicle>() != null || c.GetComponentInParent<Player>() != null
                    || c.GetComponentInParent<Pickupable>() != null || c.GetComponentInParent<Creature>() != null)
                {
                    skipped++;
                    continue;
                }
                used++;
                foreach (var corner in Corners(c))
                {
                    if (corner.y < lowest)
                    {
                        lowest = corner.y;
                        lowestWorld = corner;
                    }
                    var local = root.InverseTransformPoint(corner);
                    if (!any)
                    {
                        box = new Bounds(local, Vector3.zero);
                        any = true;
                    }
                    else
                        box.Encapsulate(local);
                }
            }
            _hull[sub.GetInstanceID()] = box;
            return box;
        }

        private static IEnumerable<Vector3> Corners(Collider c)
        {
            Vector3 centre, half;
            switch (c)
            {
                case BoxCollider b:
                    centre = b.center;
                    half = b.size * 0.5f;
                    break;
                case SphereCollider s:
                    centre = s.center;
                    half = Vector3.one * s.radius;
                    break;
                case CapsuleCollider k:
                    centre = k.center;
                    half = Vector3.one * k.radius;
                    half[k.direction] = Mathf.Max(k.radius, k.height * 0.5f);
                    break;
                case MeshCollider mc when mc.sharedMesh != null:
                    centre = mc.sharedMesh.bounds.center;
                    half = mc.sharedMesh.bounds.extents;
                    break;
                default:
                    var wb = c.bounds;
                    for (int i = 0; i < 8; i++)
                        yield return wb.center + Vector3.Scale(wb.extents, Sign(i));
                    yield break;
            }
            for (int i = 0; i < 8; i++)
                yield return c.transform.TransformPoint(centre + Vector3.Scale(half, Sign(i)));
        }

        private static Vector3 Sign(int i) => new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);

        private static string V(Vector3 v) => $"({v.x:0.00}, {v.y:0.00}, {v.z:0.00})";

        private static string Path(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent)
                parts.Add(x.name);
            parts.Reverse();
            return parts.Count == 0 ? "(root)" : string.Join("/", parts);
        }

        private static void Log(SubRoot sub, List<ModuleController> modules, string reason)
        {
            var sb = new StringBuilder();
            var root = sub.transform;
            try
            {
                sb.AppendLine($"CYCLOPS '{sub.name}' ({reason}) at {DateTime.Now:HH:mm:ss}, game time {Time.time:0.0}");
                var rb = sub.GetComponent<Rigidbody>();
                sb.AppendLine($"  pose: position {V(root.position)}, euler {V(root.eulerAngles)}, scale {V(root.lossyScale)}; parent '{(root.parent != null ? root.parent.name : "none")}'");
                if (rb != null)
                    sb.AppendLine($"  rigidbody: mass {rb.mass:0.#}, isKinematic {rb.isKinematic}, useGravity {rb.useGravity}, drag {rb.drag:0.###}, angular drag {rb.angularDrag:0.###}, " +
                        $"interpolation {rb.interpolation}, constraints {rb.constraints}, detect collisions {rb.detectCollisions}, centre of mass (local) {V(rb.centerOfMass)}, " +
                        $"velocity {V(rb.velocity)} ({rb.velocity.magnitude:0.00} m/s), angular velocity {V(rb.angularVelocity)}");
                else
                    sb.AppendLine("  rigidbody: none on the root");

                // what is on the root, and what can move, freeze or hold it
                sb.AppendLine($"  root components: {string.Join(", ", sub.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().Name))}");
                var freeze = sub.GetComponentsInChildren<FreezeRigidbodyWhenFar>(true);
                sb.AppendLine($"  FreezeRigidbodyWhenFar: {(freeze.Length == 0 ? "no" : string.Join("; ", freeze.Select(f => $"yes on '{Path(f.transform, root)}', freezeDist {f.freezeDist:0.#}, enabled {f.enabled}")))}");
                foreach (var wf in sub.GetComponentsInChildren<WorldForces>(true))
                    sb.AppendLine($"  WorldForces on '{Path(wf.transform, root)}': enabled {wf.enabled}, handleGravity {wf.handleGravity}, aboveWaterGravity {wf.aboveWaterGravity:0.##}, underwaterGravity {wf.underwaterGravity:0.##}, " +
                        $"handleDrag {wf.handleDrag}, aboveWaterDrag {wf.aboveWaterDrag:0.##}, underwaterDrag {wf.underwaterDrag:0.##}, waterDepth {wf.waterDepth:0.##}, aboveWaterOverride {wf.aboveWaterOverride}, " +
                        $"lockInterpolation {wf.lockInterpolation}, moveWithPlatform {wf.moveWithPlatform}, body '{(wf.useRigidbody != null ? Path(wf.useRigidbody.transform, root) : "none")}'");
                foreach (var st in sub.GetComponentsInChildren<Stabilizer>(true))
                    sb.AppendLine($"  Stabilizer on '{Path(st.transform, root)}': enabled {st.enabled}, stabilizerEnabled {st.stabilizerEnabled}, uprightAccelerationStiffness {st.uprightAccelerationStiffness:0.##}");
                var lwe = sub.GetComponent<LargeWorldEntity>();
                sb.AppendLine($"  LargeWorldEntity: {(lwe != null ? $"cellLevel {lwe.cellLevel}" : "none on the root")}");
                var live = sub.GetComponent<LiveMixin>();
                if (live != null)
                    sb.AppendLine($"  LiveMixin: health {live.health:0}/{live.maxHealth:0}, invincible {live.invincible}, shielded {live.shielded}");
                var control = sub.GetComponent<SubControl>();
                sb.AppendLine($"  SubControl: {(control != null ? $"mode {control.controlMode}, LOD full {(control.LOD != null ? control.LOD.IsFull().ToString() : "no LOD")}, appliedThrottle {control.appliedThrottle}" : "none")}; " +
                    $"player: currentSub {(Player.main.currentSub == sub ? "this Cyclops" : Player.main.currentSub != null ? "'" + Player.main.currentSub.name + "'" : "null")}, mode {Player.main.GetMode()}");

                // the hull box (the Cyclops' frame: +z forward, +y up) and its lowest point
                var hull = Hull(sub, out int used, out int skipped, out var lowestWorld);
                sb.AppendLine($"  hull box (local, from {used} collider(s), {skipped} skipped: triggers, docked vehicles, player, items, creatures): min {V(hull.min)}, max {V(hull.max)}, size {V(hull.size)}");
                sb.AppendLine($"  lowest hull point (box corners, world): {V(lowestWorld)}; local {V(root.InverseTransformPoint(lowestWorld))}; {root.position.y - lowestWorld.y:0.00} m under the root");

                // the hatches
                var hatches = sub.GetComponentsInChildren<UseableDiveHatch>(true).Where(h => h != null && h.GetComponentInParent<Vehicle>() == null).ToList();
                foreach (var h in hatches)
                {
                    var ht = h.transform;
                    sb.AppendLine($"  UseableDiveHatch '{Path(ht, root)}': enabled {h.enabled}, active {h.gameObject.activeInHierarchy}, enterOnly {h.enterOnly}, exitSearchDistance {h.exitSearchDistance:0.##}, " +
                        $"cinematics enter {(h.enterCinematicController != null ? "yes" : "no")} / exit {(h.exitCinematicController != null ? "yes" : "no")}, secureInventory {h.secureInventory}");
                    sb.AppendLine($"    hatch: local {V(root.InverseTransformPoint(ht.position))}, local euler {V((Quaternion.Inverse(root.rotation) * ht.rotation).eulerAngles)}; world {V(ht.position)}");
                    if (h.insideSpawn != null)
                        sb.AppendLine($"    insideSpawn '{h.insideSpawn.name}': local {V(root.InverseTransformPoint(h.insideSpawn.transform.position))}; world {V(h.insideSpawn.transform.position)}");
                    if (h.outsideExit != null)
                        sb.AppendLine($"    outsideExit '{h.outsideExit.name}': local {V(root.InverseTransformPoint(h.outsideExit.transform.position))}, local forward {V(root.InverseTransformDirection(h.outsideExit.transform.forward))}; world {V(h.outsideExit.transform.position)}");
                }
                if (hatches.Count == 0)
                    sb.AppendLine("  UseableDiveHatch: none");
                if (sub.entranceHatch != null)
                    sb.AppendLine($"  SubRoot.entranceHatch '{Path(sub.entranceHatch.transform, root)}': local {V(root.InverseTransformPoint(sub.entranceHatch.transform.position))}");

                // power: the relay and the cells
                var relay = sub.powerRelay;
                if (relay != null)
                    sb.AppendLine($"  power relay: {relay.GetPower():0.#}/{relay.GetMaxPower():0.#} ({relay.GetPowerStatus()})");
                var cells = sub.GetComponentsInChildren<BatterySource>(true).Where(b => b != null && b.GetComponentInParent<Vehicle>() == null).ToList();
                sb.AppendLine($"  power cells ({cells.Count}): {string.Join("; ", cells.Select(b => $"'{Path(b.transform, root)}' {b.charge:0.#}/{b.capacity:0.#}"))}");

                // the keel hatch (the lowest one) against the nearest module's roof
                var keel = hatches.OrderBy(h => root.InverseTransformPoint(h.transform.position).y).FirstOrDefault();
                var at = keel != null ? keel.transform.position : lowestWorld;
                var nearest = Nearest(modules, at, out _);
                if (nearest != null)
                {
                    var mt = nearest.transform;
                    float roof = mt.position.y + D.RoofTop;
                    var flat = new Vector2(at.x - mt.position.x, at.z - mt.position.z);
                    sb.AppendLine($"  {(keel != null ? "keel hatch" : "lowest hull point (no hatch)")} against module {nearest.Id} (origin {V(mt.position)}, roof top y {roof:0.00}): " +
                        $"{flat.magnitude:0.00} m from its middle in plan, {at.y - roof:0.00} m over its roof top; the lowest hull point {lowestWorld.y - roof:0.00} m over it; " +
                        $"hull box to the module's origin {HullDistance(sub, hull, mt.position):0.00} m");
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  (the block stopped here: {ex.GetType().Name}: {ex.Message})");
            }
            ModularBaseSystem.Log(sb.ToString().TrimEnd());
        }
    }
}
#endif
