#if SN
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // A habitat: finished modules that touch, side by side on the grid. Never saved: the members, the joins (which walls
    // are open connections) and the panels' slots are all worked out again from where the modules and panels stand,
    // whenever something changes, as the game loads them, and every 5 s.
    public class Habitat
    {
        public int Id;
        public readonly List<ModuleController> Modules = new List<ModuleController>();
        public readonly List<PanelController> Doors = new List<PanelController>();     // finished
        public readonly List<PanelController> Windows = new List<PanelController>();   // finished
        public int Joins;

        public int FinishedDoors() => Doors.Count(d => d != null && d.IsFinished);

        public string Members => string.Join(", ", Modules.Select(m => m.Id));

        public string Name => $"habitat #{Id}";
    }

    // Architecture (docs/review-images/modular-base/stage2-report.md): every module is a SubRoot of its own with its own
    // PowerRelay, so everything the game does with "the sub the player is in" (air, motor, sky, furniture parenting,
    // the builder's allowedInSub) works per module with the game's own code, and a habitat is only a grouping:
    //   - the player's current sub is the module his position is in; at a seam between two modules it switches with a
    //     margin (no flicker), at a Bubble Door it switches at the membrane plane (in: that module; out: none);
    //   - power: each module's relay has a HabitatPowerPool among its sources, which is the other modules' generators;
    //   - removing a module needs no migration: the rest is grouped again, a split habitat simply becomes two.
    public static class HabitatSystem
    {
        public static readonly List<Habitat> Habitats = new List<Habitat>();
        public static Habitat PlayerHabitat { get; private set; }
        public static ModuleController PlayerModule { get; private set; }

        private static bool _dirty = true;
        private static float _nextRecompute;
        private static int _lastFrame = -1;
        private static int _nextHabitatId = 1;
        private static float _loadGraceUntil;
        private static bool _wasLoading = true;
        private static string _netState;
        private static Vector3 _lastPlayerPosition;
        private static float _lastPlayerTime;
        private static float _nextNetCheck;
        private static float _nextHint;
        private static readonly List<ModuleController> _justFinished = new List<ModuleController>();
        private static readonly Dictionary<ModuleController, string> _lastSides = new Dictionary<ModuleController, string>();
        private static readonly Dictionary<int, string> _lastMembers = new Dictionary<int, string>();
        private static Habitat _lastSkyHabitat;
        private static bool _skyForce = true;

        public static bool Loading => WaitScreen.IsWaiting || Time.time < _loadGraceUntil;

        public static void MarkDirty() => _dirty = true;

        public static void OnModuleFinished(ModuleController module)
        {
            if (!_justFinished.Contains(module))
                _justFinished.Add(module);
            MarkDirty();
        }

        // ---------------------------------------------------------------- once per frame

        public static void Tick()
        {
            if (_lastFrame == Time.frameCount)
                return;
            _lastFrame = Time.frameCount;
            try
            {
                if (WaitScreen.IsWaiting)
                {
                    _loadGraceUntil = Time.time + 3f;
                    _wasLoading = true;
                }
                else if (_wasLoading && Time.time >= _loadGraceUntil)
                {
                    _wasLoading = false;
                    MarkDirty();
                    HabitatDiagnostics.Schedule("10 s after the load", 10f);
                }
                if (_dirty || Time.time >= _nextRecompute)
                    Recompute();
                TrackPlayer();
                UpdateSkies();
                Hints();
                HabitatDiagnostics.Tick();
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("habitat.Tick", $"HabitatSystem.Tick failed: {ex}");
            }
        }

        // ---------------------------------------------------------------- the grid

        // b's position relative to a, if b stands in a's neighbouring cell on side s (turned by whole quarter turns)
        public static int NeighbourSide(ModuleController a, ModuleController b)
        {
            float dy = Mathf.DeltaAngle(a.transform.eulerAngles.y, b.transform.eulerAngles.y);
            if (Mathf.Abs(dy - 90f * Mathf.Round(dy / 90f)) > 2f)
                return -1;
            var local = a.transform.InverseTransformPoint(b.transform.position);
            if (Mathf.Abs(local.y) > 0.1f)
                return -1;   // (stacking: a later side 4/5, up and down)
            for (int s = 0; s < 4; s++)
            {
                var expected = D.SideDir[s] * D.Cell;
                if (new Vector2(local.x - expected.x, local.z - expected.z).sqrMagnitude < 0.01f)
                    return s;
            }
            return -1;
        }

        public static void Recompute()
        {
            _dirty = false;
            _nextRecompute = Time.time + 5f;
            ModuleController.All.RemoveAll(m => m == null);
            PanelController.All.RemoveAll(p => p == null);
            var modules = ModuleController.All;

            foreach (var panel in PanelController.All)
                if (panel.Module == null)
                    panel.Resolve("regroup");

            foreach (var module in modules)
                for (int s = 0; s < 4; s++)
                {
                    module.Neighbour[s] = null;
                    module.Panels[s] = null;
                }

            // joins between finished modules
            var finished = modules.Where(m => m.IsFinished).ToList();
            var parent = new Dictionary<ModuleController, ModuleController>();
            foreach (var m in finished)
                parent[m] = m;
            ModuleController Find(ModuleController m)
            {
                while (parent[m] != m)
                    m = parent[m] = parent[parent[m]];
                return m;
            }
            int joins = 0;
            for (int i = 0; i < finished.Count; i++)
                for (int j = i + 1; j < finished.Count; j++)
                {
                    var a = finished[i];
                    var b = finished[j];
                    int s = NeighbourSide(a, b);
                    if (s < 0)
                        continue;
                    int t = NeighbourSide(b, a);
                    if (t < 0)
                        continue;
                    a.Neighbour[s] = b;
                    b.Neighbour[t] = a;
                    parent[Find(a)] = Find(b);
                    joins++;
                }

            // panels on their slots (a finished one wins over an unfinished one)
            foreach (var panel in PanelController.All)
            {
                if (panel.Module == null || panel.Side < 0 || panel.Side > 3)
                    continue;
                var current = panel.Module.Panels[panel.Side];
                if (current == null || (!current.IsFinished && panel.IsFinished))
                    panel.Module.Panels[panel.Side] = panel;
                if (current != null && current != panel)
                    ModularBaseSystem.Warn($"module {panel.Module.Id} side {panel.Side} holds two panels: {current.Name} {current.Id} and {panel.Name} {panel.Id}");
            }

            // group, keeping each habitat's number where its modules had one
            var groups = new Dictionary<ModuleController, List<ModuleController>>();
            foreach (var m in finished)
            {
                var root = Find(m);
                if (!groups.TryGetValue(root, out var list))
                    groups[root] = list = new List<ModuleController>();
                list.Add(m);
            }
            var old = modules.ToDictionary(m => m, m => m.Habitat);
            var taken = new HashSet<int>();
            Habitats.Clear();
            foreach (var list in groups.Values.OrderByDescending(l => l.Count))
            {
                int id = 0;
                foreach (var m in list)
                {
                    var previous = old[m];
                    if (previous != null && !taken.Contains(previous.Id))
                    {
                        id = previous.Id;
                        break;
                    }
                }
                if (id == 0)
                    id = _nextHabitatId++;
                taken.Add(id);
                var habitat = new Habitat { Id = id };
                habitat.Modules.AddRange(list.OrderBy(m => m.Id, StringComparer.Ordinal));
                Habitats.Add(habitat);
            }
            foreach (var m in modules)
                m.Habitat = null;
            foreach (var habitat in Habitats)
                foreach (var m in habitat.Modules)
                    m.Habitat = habitat;

            // the wall slots
            foreach (var m in modules)
            {
                for (int s = 0; s < 4; s++)
                {
                    var panel = m.Panels[s];
                    SideState state = SideState.Solid;
                    if (m.IsFinished && m.Neighbour[s] != null)
                    {
                        state = SideState.Connection;
                        if (panel != null)
                            ModularBaseSystem.Warn($"module {m.Id} side {s}: a {panel.Name} stands where the wall is a connection to module {m.Neighbour[s].Id}");
                    }
                    else if (panel != null && panel.IsFinished)
                        state = panel.Kind == PanelKind.Door ? SideState.Door : SideState.Window;
                    m.Sides[s] = state;
                    if (m.Habitat != null && state == SideState.Connection)
                        m.Habitat.Joins++;
                    if (m.Habitat != null && panel != null && panel.IsFinished && state != SideState.Connection)
                        (panel.Kind == PanelKind.Door ? m.Habitat.Doors : m.Habitat.Windows).Add(panel);
                }
                m.ApplySides();
                string sides = string.Join(" ", m.Sides.Select((st, s) => $"{s}:{st}"));
                if (!_lastSides.TryGetValue(m, out var before) || before != sides)
                {
                    _lastSides[m] = sides;
                    ModularBaseSystem.Log($"module {m.Id} ({(m.IsFinished ? "finished" : "unfinished")}) sides {sides}" + (before != null ? $" (were {before})" : ""));
                }
            }
            foreach (var habitat in Habitats)
                habitat.Joins /= 2;
            foreach (var gone in _lastSides.Keys.Where(k => k == null).ToList())
                _lastSides.Remove(gone);

            // log membership changes
            bool changed = false;
            var seen = new HashSet<int>();
            foreach (var habitat in Habitats)
            {
                seen.Add(habitat.Id);
                string members = $"{habitat.Members} | {habitat.Joins} join(s), {habitat.FinishedDoors()} door(s), {habitat.Windows.Count} window(s)";
                if (!_lastMembers.TryGetValue(habitat.Id, out var before) || before != members)
                {
                    _lastMembers[habitat.Id] = members;
                    ModularBaseSystem.Log($"{habitat.Name}: {members}" + (before != null ? $" (was {before})" : " (new)"));
                    changed = true;
                }
            }
            foreach (var id in _lastMembers.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                ModularBaseSystem.Log($"habitat #{id}: gone (was {_lastMembers[id]})");
                _lastMembers.Remove(id);
                changed = true;
            }
            if (joins > 0 && changed)
                ModularBaseSystem.Log($"{joins} join(s) between {finished.Count} finished module(s) of {modules.Count}");
            if (changed && !Loading)
                HabitatDiagnostics.Schedule("the habitats changed", 1.5f);
            _skyForce = true;
        }

        // ---------------------------------------------------------------- the player

        private static void TrackPlayer()
        {
            var player = Player.main;
            if (player == null)
                return;
            var position = player.transform.position;
            float dt = Time.time - _lastPlayerTime;
            float speed = dt > 0f && _lastPlayerTime > 0f ? Vector3.Distance(position, _lastPlayerPosition) / dt : 0f;
            _lastPlayerPosition = position;
            _lastPlayerTime = Time.time;

            var current = player.currentSub;
            var currentModule = current != null ? current.GetComponent<ModuleController>() : null;
            PlayerModule = currentModule;
            PlayerHabitat = currentModule != null ? currentModule.Habitat : null;

            string skip = null;
            if (Loading)
                skip = "loading";
            else if (player.currentMountedVehicle != null || player.GetMode() != Player.Mode.Normal)
                skip = "in a vehicle or piloting";
            else if (current != null && currentModule == null)
                skip = $"in another sub ('{current.name}')";
            SafetyNet(player, position, currentModule, skip);
            if (skip != null)
                return;

            ModuleController target = null;
            if (currentModule != null && currentModule.IsFinished && currentModule.Contains(position, D.Hysteresis))
                target = currentModule;
            else
            {
                foreach (var m in ModuleController.All)
                    if (m != null && m.IsFinished && m.Contains(position, 0f))
                    {
                        target = m;
                        if (currentModule == null || m.Habitat == currentModule.Habitat)
                            break;
                    }
            }
            if (target == currentModule)
                return;

            string kind;
            if (currentModule != null && target != null && currentModule.Habitat != null && currentModule.Habitat == target.Habitat)
                kind = "seam";
            else if (target != null)
                kind = "IN";
            else
                kind = "OUT";
            var door = NearestDoor(position, out float doorDistance);
            string at = door != null ? $"nearest door {door.Id} (module {door.Module?.Id}, side {door.Side}) {doorDistance:0.00} m away" : "no Bubble Door anywhere";
            // Player.SetCurrentSub starts another repeating ValidateCurrentSub for every non-null sub it is given;
            // one is enough (the game's own sub changes do the same, this only keeps them from piling up at seams)
            player.CancelInvoke("ValidateCurrentSub");
            player.SetCurrentSub(target != null ? target.Sub : null, true);
            PanelController.RefreshPlayerIgnores();   // the motor has just switched colliders
            PlayerModule = target;
            PlayerHabitat = target != null ? target.Habitat : null;
            string line = $"crossing {kind}: module {(currentModule != null ? currentModule.Id : "none")} -> {(target != null ? target.Id : "none (outside)")} " +
                $"at {position} speed {speed:0.0} m/s; {at}; now currentSub '{(player.currentSub != null ? player.currentSub.name : "null")}', " +
                $"motor {player.motorMode}, underwater {player.IsUnderwater()}, can breathe {player.CanBreathe()}";
            if (kind != "seam" && (door == null || doorDistance > 1.5f))
                ModularBaseSystem.Warn(line + " -- NOT at a door (a teleport, a load, or a gap in the walls?)");
            else
                ModularBaseSystem.Log(line);
            if (kind != "seam")
            {
                HabitatDiagnostics.Schedule(kind == "IN" ? "the player entered" : "the player left", 1.5f);
                if (kind == "IN" && target.Habitat != null && target.Habitat.FinishedDoors() == 0)
                    Hint(NoDoorInside, true);
            }
        }

        // flagged inside without being inside, and the reverse; logged when the state changes
        private static void SafetyNet(Player player, Vector3 position, ModuleController currentModule, string skip)
        {
            if (Time.time < _nextNetCheck)
                return;
            _nextNetCheck = Time.time + 1f;
            string state = null;
            if (currentModule != null && !currentModule.IsFinished)
                state = $"the current sub is module {currentModule.Id}, which is not finished";
            else if (currentModule != null && !ModuleController.All.Any(m => m != null && m.IsFinished && m.Contains(position, 0.5f)))
                state = $"flagged inside module {currentModule.Id} but standing outside every module ({position})";
            else if (player.currentSub == null)
            {
                var inside = ModuleController.All.FirstOrDefault(m => m != null && m.IsFinished && m.Contains(position, -0.2f));
                if (inside != null)
                    state = $"standing inside module {inside.Id} but the current sub is null";
            }
            if (state != null && skip != null)
                state += $" (tracking paused: {skip})";
            if (state != _netState)
            {
                if (state != null)
                    ModularBaseSystem.Warn("safety net: " + state);
                else if (_netState != null)
                    ModularBaseSystem.Log("safety net: resolved (" + _netState + ")");
                _netState = state;
            }
            // a current sub that is an unfinished module has no air and no walls: drop it whatever else is going on
            if (currentModule != null && !currentModule.IsFinished && skip == null)
                player.SetCurrentSub(null, true);
        }

        public static PanelController NearestDoor(Vector3 position, out float distance)
        {
            PanelController best = null;
            distance = float.MaxValue;
            foreach (var panel in PanelController.All)
            {
                if (panel == null || panel.Kind != PanelKind.Door || !panel.IsFinished)
                    continue;
                float d = Vector3.Distance(panel.DoorwayCentre, position);
                if (d < distance)
                {
                    distance = d;
                    best = panel;
                }
            }
            return best;
        }

        // ---------------------------------------------------------------- rules

        // Removing this module: does the player's part of the habitat still have a door? True when the player is not
        // in this habitat, or when the habitat had no door to begin with (removing does not make it worse).
        public static bool PlayerKeepsAWayOut(ModuleController removed)
        {
            var habitat = removed.Habitat;
            if (habitat == null || PlayerHabitat != habitat || PlayerModule == null || PlayerModule == removed)
                return true;
            if (habitat.FinishedDoors() == 0)
                return true;
            var reached = new HashSet<ModuleController> { PlayerModule };
            var queue = new Queue<ModuleController>();
            queue.Enqueue(PlayerModule);
            while (queue.Count > 0)
            {
                var m = queue.Dequeue();
                for (int s = 0; s < 4; s++)
                {
                    if (m.Sides[s] == SideState.Door && m.Panels[s] != null && m.Panels[s].IsFinished)
                        return true;
                    var n = m.Neighbour[s];
                    if (n != null && n != removed && reached.Add(n))
                        queue.Enqueue(n);
                }
            }
            return false;
        }

        // ---------------------------------------------------------------- sky and hints

        private static void UpdateSkies()
        {
            if (!_skyForce && _lastSkyHabitat == PlayerHabitat)
                return;
            _skyForce = false;
            _lastSkyHabitat = PlayerHabitat;
            foreach (var m in ModuleController.All)
                if (m != null && m.IsFinished)
                    m.SetSkyMode(PlayerHabitat != null && m.Habitat == PlayerHabitat);
        }

        private static void Hints()
        {
            if (_justFinished.Count == 0 || _dirty || Loading)
                return;
            foreach (var m in _justFinished)
            {
                if (m == null || m.Habitat == null)
                    continue;
                if (m.Habitat.FinishedDoors() == 0)
                {
                    Hint(m.Habitat.Modules.Count == 1
                        ? "Habitat Module finished. It has no entrance yet: build a Bubble Door on one of its walls (Habitat Builder, Exterior modules)"
                        : "This habitat has no entrance yet: build a Bubble Door on a solid wall (Habitat Builder, Exterior modules)", false);
                    break;
                }
            }
            _justFinished.Clear();
        }

        public const string NoDoorInside = "This habitat has no Bubble Door. Build one from inside: Habitat Builder, Exterior modules, Bubble Door, aimed at a solid wall. " +
            "Or take down the module you are in with the builder at its control plate on the corner post.";

        public static void Hint(string message, bool always)
        {
            if (!always && Time.time < _nextHint)
                return;
            _nextHint = Time.time + 20f;
            ErrorMessage.AddMessage(message);
            ModularBaseSystem.Log("hint shown: " + message);
        }
    }
}
#endif
