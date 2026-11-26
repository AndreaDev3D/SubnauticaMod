#if SN
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // A habitat: finished modules that touch, side by side on the grid or stacked. Never saved: the members, the sides
    // (open, arch, wall, window, door), the corners (post or stub), the slabs, the dividers' posts and the panels' and
    // fittings' slots are all worked out again from where the modules and pieces stand, whenever something changes, as
    // the game loads them, and every 5 s.
    public class Habitat
    {
        public int Id;
        public readonly List<ModuleController> Modules = new List<ModuleController>();
        public readonly List<PanelController> Doors = new List<PanelController>();     // finished
        public readonly List<PanelController> Windows = new List<PanelController>();   // finished
        public readonly List<FittingController> Fittings = new List<FittingController>();
        public int Joins, Stacks;

        public int FinishedDoors() => Doors.Count(d => d != null && d.IsFinished);

        public string Members => string.Join(", ", Modules.Select(m => m.Id));

        public string Name => $"habitat #{Id}";
    }

    // Architecture (docs/review-images/modular-base/stage2-report.md, stage3-report.md): every module is a SubRoot of
    // its own with its own PowerRelay, so everything the game does with "the sub the player is in" (air, motor, sky,
    // furniture parenting, the builder's allowedInSub) works per module with the game's own code, and a habitat is only
    // a grouping:
    //   - the player's current sub is the module his position is in; between two modules (side by side or one above
    //     the other) it switches with a margin (no flicker), at a Bubble Door at the membrane plane (in: that module;
    //     out: none);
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
        private static readonly Dictionary<FittingController, string> _lastFittings = new Dictionary<FittingController, string>();
        private static readonly Dictionary<ModuleController, ModuleController> _lastBelow = new Dictionary<ModuleController, ModuleController>();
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
                CyclopsProbe.Tick();
                BuilderTab.CheckMenu();   // a second moment besides IconWaiter; returns at once once checked
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("habitat.Tick", $"HabitatSystem.Tick failed: {ex}");
            }
        }

        // stage 7: the player has just been moved through a Roof Hatch, a way in and out that is not a Bubble Door: the
        // crossing it makes is not "NOT at a door"
        private static float _hatchCrossingUntil = -1f;

        public static void HatchCrossing() => _hatchCrossingUntil = Time.time + 1f;

        // the player has just been moved (a ladder): switch his sub now, not next frame
        public static void TrackNow()
        {
            try
            {
                TrackPlayer();
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("habitat.TrackNow", $"HabitatSystem.TrackNow failed: {ex}");
            }
        }

        // ---------------------------------------------------------------- the grid

        private static bool QuarterTurns(ModuleController a, ModuleController b)
        {
            float dy = Mathf.DeltaAngle(a.transform.eulerAngles.y, b.transform.eulerAngles.y);
            return Mathf.Abs(dy - 90f * Mathf.Round(dy / 90f)) <= 2f;
        }

        // b's position relative to a, if b stands in a's neighbouring cell on side s (turned by whole quarter turns)
        public static int NeighbourSide(ModuleController a, ModuleController b)
        {
            if (!QuarterTurns(a, b))
                return -1;
            var local = a.transform.InverseTransformPoint(b.transform.position);
            if (Mathf.Abs(local.y) > 0.1f)
                return -1;
            for (int s = 0; s < 4; s++)
            {
                var expected = D.SideDir[s] * D.Cell;
                if (new Vector2(local.x - expected.x, local.z - expected.z).sqrMagnitude < 0.01f)
                    return s;
            }
            return -1;
        }

        // b stands exactly one storey on top of a (same footprint, turned by whole quarter turns)
        public static bool StandsOn(ModuleController b, ModuleController a)
        {
            if (!QuarterTurns(a, b))
                return false;
            var local = a.transform.InverseTransformPoint(b.transform.position);
            return Mathf.Abs(local.y - D.Storey) < 0.1f && new Vector2(local.x, local.z).sqrMagnitude < 0.01f;
        }

        // the stable owner of a piece shared by two modules (an arch, an inner wall on a module line): the smaller
        // identifier (ordinal), which neither a save nor a load changes
        public static ModuleController Owner(ModuleController a, ModuleController b)
        {
            if (a == null)
                return b;
            if (b == null)
                return a;
            return string.CompareOrdinal(a.FullId, b.FullId) <= 0 ? a : b;
        }

        // a finished neighbour of "from" (same storey) standing at a world point
        private static ModuleController NeighbourAt(ModuleController from, Vector3 world)
        {
            if (from == null)
                return null;
            foreach (var n in from.Neighbour)
                if (n != null && (n.transform.position - world).sqrMagnitude < 0.25f)
                    return n;
            return null;
        }

        public static void Recompute()
        {
            _dirty = false;
            _nextRecompute = Time.time + 5f;
            ModuleController.All.RemoveAll(m => m == null);
            PanelController.All.RemoveAll(p => p == null);
            FittingController.All.RemoveAll(f => f == null);
            var modules = ModuleController.All;

            foreach (var panel in PanelController.All)
                if (panel.Module == null)
                    panel.Resolve("regroup");
            foreach (var fitting in FittingController.All)
                if (fitting.Module == null)
                    fitting.Resolve("regroup");

            foreach (var module in modules)
            {
                for (int s = 0; s < 4; s++)
                {
                    module.Neighbour[s] = null;
                    module.Panels[s] = null;
                    module.ArchOn[s] = null;
                }
                module.Above = module.Below = null;
                module.FloorFitting = module.RoofFitting = null;
                module.RoofHatch = null;
                module.FloorFittings.Clear();
                module.Dividers.Clear();
                module.ShellDividers.Clear();
                module.SharedFittings.Clear();
            }

            // joins between finished modules, side by side and stacked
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
            int joins = 0, stacks = 0;
            for (int i = 0; i < finished.Count; i++)
                for (int j = i + 1; j < finished.Count; j++)
                {
                    var a = finished[i];
                    var b = finished[j];
                    int s = NeighbourSide(a, b);
                    int t = s >= 0 ? NeighbourSide(b, a) : -1;
                    if (s >= 0 && t >= 0)
                    {
                        a.Neighbour[s] = b;
                        b.Neighbour[t] = a;
                        parent[Find(a)] = Find(b);
                        joins++;
                        continue;
                    }
                    var lower = StandsOn(b, a) ? a : StandsOn(a, b) ? b : null;
                    if (lower != null)
                    {
                        var upper = lower == a ? b : a;
                        lower.Above = upper;
                        upper.Below = lower;
                        parent[Find(a)] = Find(b);
                        stacks++;
                    }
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

            // fittings on their modules
            foreach (var f in FittingController.All)
            {
                var m = f.Module;
                if (m == null)
                    continue;
                switch (f.Kind)
                {
                    case FittingKind.Arch:
                    {
                        if (f.Side < 0)
                            break;
                        if (m.ArchOn[f.Side] != null && m.ArchOn[f.Side] != f)
                            ModularBaseSystem.Warn($"module {m.Id} side {f.Side} holds two arches: {m.ArchOn[f.Side].Id} and {f.Id}");
                        if (m.ArchOn[f.Side] == null || f.IsFinished)
                            m.ArchOn[f.Side] = f;
                        var n = m.Neighbour[f.Side];
                        int t = n != null ? NeighbourSide(n, m) : -1;
                        if (t >= 0)
                        {
                            if (n.ArchOn[t] == null || f.IsFinished)
                                n.ArchOn[t] = f;
                            n.SharedFittings.Add(f);
                        }
                        break;
                    }
                    case FittingKind.Ladder:
                        if (m.FloorFitting != null && m.FloorFitting != f)
                            ModularBaseSystem.Warn($"module {m.Id} has two Ladder Hatches: {m.FloorFitting.Id} and {f.Id}");
                        if (m.FloorFitting == null || f.IsFinished)
                            m.FloorFitting = f;
                        m.FloorFittings.Add(f);
                        break;
                    case FittingKind.OpenFloor:
                    case FittingKind.Stairs:
                        m.FloorFittings.Add(f);
                        break;
                    case FittingKind.RoofHatch:
                        // stage 7: one per room (the builder refuses a second); a finished one wins
                        if (m.RoofHatch != null && m.RoofHatch != f)
                            ModularBaseSystem.Warn($"module {m.Id} has two Roof Hatches: {m.RoofHatch.Id} and {f.Id}");
                        if (m.RoofHatch == null || f.IsFinished)
                            m.RoofHatch = f;
                        break;
                    default:
                    {
                        m.Dividers.Add(f);
                        var n = f.LineSide >= 0 ? m.Neighbour[f.LineSide] : null;
                        if (n != null)
                        {
                            n.Dividers.Add(f);
                            n.SharedFittings.Add(f);
                        }
                        break;
                    }
                }
            }
            foreach (var m in modules)
                if (m.Below != null)
                    m.Below.RoofFitting = m.FloorFitting;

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
            foreach (var f in FittingController.All)
                if (f.Module != null && f.Module.Habitat != null)
                    f.Module.Habitat.Fittings.Add(f);

            // the sides
            foreach (var m in modules)
            {
                for (int s = 0; s < 4; s++)
                {
                    var panel = m.Panels[s];
                    SideState state = SideState.Solid;
                    if (m.IsFinished && m.Neighbour[s] != null)
                    {
                        state = m.ArchOn[s] != null && m.ArchOn[s].IsFinished ? SideState.Arch : SideState.Open;
                        if (panel != null)
                            ModularBaseSystem.Warn($"module {m.Id} side {s}: a {panel.Name} stands where the side is shared with module {m.Neighbour[s].Id}");
                    }
                    else if (panel != null && panel.IsFinished)
                        state = panel.IsDoorway ? SideState.Door : SideState.Window;   // a Dock Membrane is a door (stage 5)
                    m.Sides[s] = state;
                    if (m.Habitat != null && (state == SideState.Open || state == SideState.Arch))
                        m.Habitat.Joins++;
                    if (m.Habitat != null && panel != null && panel.IsFinished && state != SideState.Open && state != SideState.Arch)
                        (panel.IsDoorway ? m.Habitat.Doors : m.Habitat.Windows).Add(panel);
                }
                if (m.Habitat != null && m.Below != null)
                    m.Habitat.Stacks++;
            }
            foreach (var habitat in Habitats)
                habitat.Joins /= 2;

            // the corners (per storey: the four cells round a grid point) and the slabs
            foreach (var m in modules)
            {
                for (int k = 0; k < 4; k++)
                    m.CornerPost[k] = !m.IsFinished || KeepsPost(m, k);
                m.FloorState = SlabState.Solid;
                m.FloorQuadrant = -1;
                for (int q = 0; q < 4; q++)
                    m.FloorOpenQ[q] = false;
                // a floor fitting opens the slab only while a module stands below: an upper module left floating (the
                // module under it taken down) keeps its fitting, drawn and collided as a closed floor (fix pass, minor 4).
                // Stage 4: a Ladder Hatch has the floor to itself; else every finished Open Floor and Stairs opens its
                // quarters, and all four open is the whole floor gone, as before.
                if (!m.IsFinished || m.Below == null)
                    continue;
                var ladder = m.FloorFitting;
                if (ladder != null && ladder.IsFinished)
                {
                    m.FloorState = SlabState.Hatch;
                    m.FloorQuadrant = ladder.Side;
                    // L1: only a save from before the builder refused this in every path (Stairs were not checked)
                    var idle = m.FloorFittings.Where(o => o != null && o != ladder && o.Kind != FittingKind.Ladder).ToList();
                    if (idle.Count > 0)
                        ModularBaseSystem.WarnLimited("slab.mixed." + m.Id, $"module {m.Id}: Ladder Hatch {ladder.Id} and " +
                            string.Join(", ", idle.Select(o => $"{o.Name} {o.Id} ({(o.IsFinished ? "finished" : "unfinished")})").ToArray()) +
                            " in one floor: the hatch is kept and they open nothing (they are still drawn). To fix it: deconstruct " +
                            (idle.Count == 1 ? "that piece" : "those pieces") + " (refunded as usual); the hatch cannot be removed while they are there");
                    continue;
                }
                int open = 0;
                foreach (var o in m.FloorFittings)
                    if (o != null && o.IsFinished && o.Kind != FittingKind.Ladder)
                        foreach (int q in o.OpenQuarters)
                            if (q >= 0 && q < 4 && !m.FloorOpenQ[q])
                            {
                                m.FloorOpenQ[q] = true;
                                open++;
                            }
                m.FloorState = open == 4 ? SlabState.Open : open > 0 ? SlabState.Partial : SlabState.Solid;
            }
            foreach (var m in modules)
            {
                m.RoofState = SlabState.Solid;
                m.RoofQuadrant = -1;
                for (int q = 0; q < 4; q++)
                    m.RoofOpenQ[q] = false;
                if (m.IsFinished && m.Above != null && m.Above.FloorState != SlabState.Solid)
                {
                    m.RoofState = m.Above.FloorState;
                    // the open quarters in this module's own frame (the two may differ by quarter turns)
                    for (int q = 0; q < 4; q++)
                        if (m.Above.FloorOpenQ[q])
                            m.RoofOpenQ[D.QuadrantOf(m.LocalOf(m.Above.transform.TransformPoint(D.HatchCentre(q))))] = true;
                    // the opening in this module's own frame (the two may differ by quarter turns)
                    if (m.Above.FloorQuadrant >= 0)
                    {
                        var hole = m.LocalOf(m.Above.transform.TransformPoint(D.HatchCentre(m.Above.FloorQuadrant)));
                        float best = float.MaxValue;
                        for (int q = 0; q < 4; q++)
                        {
                            var c = D.HatchCentre(q);
                            float d = new Vector2(hole.x - c.x, hole.z - c.z).sqrMagnitude;
                            if (d < best)
                            {
                                best = d;
                                m.RoofQuadrant = q;
                            }
                        }
                    }
                }
            }

            DeriveDividers();
            PlatformSystem.DeriveRailings();   // stage 6: the railings on Base Platform decks (no module)
            PlatformSystem.MarkDirty();        // upper-storey decks: rooms under and beside the pieces, modules on their caps

            foreach (var m in modules)
                m.ApplyLayout();
            foreach (var f in FittingController.All)
                f.ApplyDerived();

            // log what changed
            foreach (var m in modules)
            {
                string sides = string.Join(" ", m.Sides.Select((st, s) => $"{s}:{st}")) + "; " + m.LayoutLine();
                if (!_lastSides.TryGetValue(m, out var before) || before != sides)
                {
                    _lastSides[m] = sides;
                    ModularBaseSystem.Log($"module {m.Id} ({(m.IsFinished ? "finished" : "unfinished")}) sides {sides}" + (before != null ? $" (were {before})" : ""));
                }
            }
            foreach (var gone in _lastSides.Keys.Where(k => k == null).ToList())
                _lastSides.Remove(gone);

            // a module that stood on another and no longer does floats (the valve lets the lower one go while the
            // player is sealed in it): said once, with what its floor fitting does meanwhile
            foreach (var m in modules)
            {
                bool had = _lastBelow.TryGetValue(m, out var before) && before != null;
                string pieces = string.Join(", ", m.FloorFittings.Where(f => f != null).Select(f => $"{f.Name} {f.Id}").ToArray());
                if (had && m.Below == null && m.IsFinished)
                {
                    string fitting = pieces.Length > 0
                        ? $"; its {pieces} kept and drawn and collided as a closed floor until a module stands below again"
                        : "";
                    ModularBaseSystem.Warn($"module {m.Id}: the module under it is gone, the stack is floating{fitting}");
                }
                else if (!had && m.Below != null && _lastBelow.ContainsKey(m) && pieces.Length > 0 && !Loading)
                    ModularBaseSystem.Log($"module {m.Id}: module {m.Below.Id} stands below again; its {pieces} open the floor again");
                _lastBelow[m] = m.Below;
            }
            foreach (var gone in _lastBelow.Keys.Where(k => k == null).ToList())
                _lastBelow.Remove(gone);
            foreach (var f in FittingController.All)
            {
                string line = $"{f.Slot}, {(f.IsFinished ? "finished" : "unfinished")}" +
                    (f.IsDivider ? $", tail {(f.ShowTail ? "yes" : "no")}, node posts near {(f.ShowNearPost ? "yes" : "no")} far {(f.ShowFarPost ? "yes" : "no")}" : "");
                if (!_lastFittings.TryGetValue(f, out var before) || before != line)
                {
                    _lastFittings[f] = line;
                    ModularBaseSystem.Log($"{f.Name} {f.Id}: {line}");
                }
            }
            foreach (var gone in _lastFittings.Keys.Where(k => k == null).ToList())
                _lastFittings.Remove(gone);

            bool changed = false;
            var seen = new HashSet<int>();
            foreach (var habitat in Habitats)
            {
                seen.Add(habitat.Id);
                string members = $"{habitat.Members} | {habitat.Joins} join(s), {habitat.Stacks} stacked, {habitat.FinishedDoors()} door(s), {habitat.Windows.Count} window(s), {habitat.Fittings.Count} fitting(s)";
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
            if ((joins > 0 || stacks > 0) && changed)
                ModularBaseSystem.Log($"{joins} join(s) and {stacks} stacking(s) between {finished.Count} finished module(s) of {modules.Count}");
            if (changed && !Loading)
                HabitatDiagnostics.Schedule("the habitats changed", 1.5f);
            _skyForce = true;
        }

        // Corner k of m (between its sides k and k + 1) keeps its full post unless all four cells round that grid point
        // (same storey) are finished modules of the habitat. It also keeps it when an Arch stands on any of the four
        // module lines that meet there: an arch's wall ends at x 1.8 and needs the post beside it (stage 3 report).
        private static bool KeepsPost(ModuleController m, int k)
        {
            var a = m.Neighbour[k];
            var b = m.Neighbour[(k + 1) % 4];
            if (a == null || b == null)
                return true;
            var diagonal = m.transform.TransformPoint((D.SideDir[k] + D.SideDir[(k + 1) % 4]) * D.Cell);
            var d = NeighbourAt(a, diagonal) ?? NeighbourAt(b, diagonal);
            if (d == null)
                return true;
            if (m.Sides[k] == SideState.Arch || m.Sides[(k + 1) % 4] == SideState.Arch)
                return true;
            int sa = a.SideToward(diagonal), sb = b.SideToward(diagonal);
            return a.Sides[sa] == SideState.Arch || b.Sides[sb] == SideState.Arch;
        }

        // Each finished divider: an inner post at a node where its segment ends, unless a corner post stands there or the
        // end butts an outer wall (the middle of a side that is not Open); one post per node (the divider with the
        // smallest identifier shows it); a tail where its far end gets a post. Its colliders go in its owner's shell.
        private static void DeriveDividers()
        {
            var claimed = new Dictionary<Vector3Int, FittingController>();
            Vector3Int Key(Vector3 w) => new Vector3Int(Mathf.RoundToInt(w.x * 10f), Mathf.RoundToInt(w.y * 10f), Mathf.RoundToInt(w.z * 10f));
            // the walls first (their full-height node posts win a node), then the railings (stage 4: a short railing
            // post at each end that is not a corner post or a wall, one per node)
            var dividers = FittingController.All.Where(f => f.IsSegment).OrderBy(f => f.IsDivider ? 0 : 1).ThenBy(f => f.FullId, StringComparer.Ordinal).ToList();
            foreach (var f in dividers)
            {
                f.ShowTail = f.ShowNearPost = f.ShowFarPost = false;
                var m = f.Module;
                if (m == null || !f.IsFinished || f.Dir < 0)
                    continue;
                m.ShellDividers.Add(f);
                bool nearPost = NeedsPost(m, f.NodeLocal);
                var farLocal = f.NodeLocal + D.SideDir[f.Dir] * D.Half;
                bool farPost = NeedsPost(m, farLocal);
                f.ShowTail = farPost && f.IsDivider;
                if (nearPost)
                {
                    var key = Key(f.NodeWorld);
                    if (!claimed.ContainsKey(key))
                    {
                        claimed[key] = f;
                        f.ShowNearPost = true;
                    }
                }
                if (farPost)
                {
                    var key = Key(f.FarWorld);
                    if (!claimed.ContainsKey(key))
                    {
                        claimed[key] = f;
                        f.ShowFarPost = true;
                    }
                }
            }
        }

        // Stage 4: is there no floor at this world point, in the finished module whose cell holds it at floor level (an
        // open quarter, or the whole floor open)? Nothing there at all is not "open" (no module: no question).
        public static bool FloorOpenAt(Vector3 world)
        {
            foreach (var m in ModuleController.All)
            {
                if (m == null || !m.IsFinished)
                    continue;
                var local = m.LocalOf(world);
                if (Mathf.Abs(local.x) >= D.Half || Mathf.Abs(local.z) >= D.Half || local.y < -0.5f || local.y > 1.5f)
                    continue;
                if (m.FloorState == SlabState.Open)
                    return true;
                return m.FloorState == SlabState.Partial && m.FloorOpenQ[D.QuadrantOf(local)];
            }
            return false;
        }

        // The Stairs that stand at this world point, in either storey: inside their half, or on its inner edge (the half
        // line, where the upstairs guard stands), within "margin" across it; the module lines round the half (the cell
        // face, "margin" inside it) are not part of it.
        public static FittingController StairsAt(Vector3 world, float margin)
        {
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Kind != FittingKind.Stairs || f.Module == null || f.Side < 0)
                    continue;
                var local = f.Module.LocalOf(world);
                float across = Vector3.Dot(local, D.SideDir[f.Side]);
                float along = Vector3.Dot(local, D.SideDir[(f.Side + 1) % 4]);
                if (across > -margin && across < D.Half - margin && Mathf.Abs(along) < D.Half - margin && local.y > -D.Storey - 0.5f && local.y < 1.5f)
                    return f;
            }
            return null;
        }

        private static bool NeedsPost(ModuleController m, Vector3 local)
        {
            switch (FittingController.Classify(local, out int index))
            {
                case 0: return true;
                case 1: return index >= 0 && m.Sides[index] == SideState.Open;
                default: return index >= 0 && !m.CornerPost[index];
            }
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
                kind = Mathf.Abs(currentModule.transform.InverseTransformPoint(target.transform.position).y) > 1f ? "storey" : "seam";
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
            if ((kind == "IN" || kind == "OUT") && Time.time < _hatchCrossingUntil)
                ModularBaseSystem.Log(line + " (through a Roof Hatch)");
            else if ((kind == "IN" || kind == "OUT") && (door == null || doorDistance > 1.5f))
                ModularBaseSystem.Warn(line + " -- NOT at a door (a teleport, a load, or a gap in the walls?)");
            else
                ModularBaseSystem.Log(line);
            if (kind == "IN" || kind == "OUT")
            {
                HabitatDiagnostics.Schedule(kind == "IN" ? "the player entered" : "the player left", 1.5f);
                if (kind == "IN" && !ReachesDoor(target))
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
                if (panel == null || !panel.IsDoorway || !panel.IsFinished)
                    continue;
                float d = Vector3.Distance(panel.DoorwayCentre, position);
                // a Dock Membrane's opening is 3 m wide: the distance from the nearest point of its middle line
                if (panel.Kind == PanelKind.DockMembrane)
                {
                    var local = panel.transform.InverseTransformPoint(position) - PanelController.MembranePivot(panel.Kind);
                    local.x = Mathf.Sign(local.x) * Mathf.Max(0f, Mathf.Abs(local.x) - D.DockHalfWidth + 0.3f);
                    d = local.magnitude;
                }
                if (d < distance)
                {
                    distance = d;
                    best = panel;
                }
            }
            return best;
        }

        // ---------------------------------------------------------------- a way out

        // Can a player in "start" walk to a finished Bubble Door? Every shared side is open (an arch too; inner walls
        // are ignored: they can always be taken down, so they never trap); up only by a finished Ladder Hatch, down by a
        // Ladder Hatch or by dropping through an Open Floor. "removed" and "closed" are taken as gone (the removal
        // being checked).
        public static bool ReachesDoor(ModuleController start, ModuleController removed = null, FittingController closed = null, PanelController closedDoor = null)
        {
            if (start == null || !start.IsFinished || start == removed)
                return false;
            // up by a Ladder Hatch or Stairs; down by those or by dropping through an Open Floor
            bool Passable(ModuleController upper, bool up) =>
                upper.FloorFittings.Any(f => f != null && f != closed && f.IsFinished &&
                    (f.Kind == FittingKind.Ladder || f.Kind == FittingKind.Stairs || (!up && f.Kind == FittingKind.OpenFloor)));
            var reached = new HashSet<ModuleController> { start };
            var queue = new Queue<ModuleController>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var m = queue.Dequeue();
                // stage 7: a finished Roof Hatch on a room with nothing on it is a way out (onto its roof), while nothing
                // stands where it lets him off there (review of 40a95b7: a vehicle parked on the roof)
                if (m.RoofHatchOpen && m.RoofHatch != closed
                    && RoofHatchUse.ExitBlocked(m.RoofHatch.transform, m.RoofHatch.transform.position, m.RoofHatch.Frame, true) == null)
                    return true;
                for (int s = 0; s < 4; s++)
                {
                    if (m.Sides[s] == SideState.Door && m.Panels[s] != null && m.Panels[s].IsFinished && m.Panels[s] != closedDoor)
                        return true;
                    var n = m.Neighbour[s];
                    // review fix R2: never through a side the stairs close (their lower storey's outer side)
                    if (n != null && n != removed && !BuilderSnap.StairsCloseSide(m, s) && !StairsCloseFrom(n, m) && reached.Add(n))
                        queue.Enqueue(n);
                }
                if (m.Above != null && m.Above != removed && Passable(m.Above, true) && reached.Add(m.Above))
                    queue.Enqueue(m.Above);
                if (m.Below != null && m.Below != removed && Passable(m, false) && reached.Add(m.Below))
                    queue.Enqueue(m.Below);
            }
            return false;
        }

        // the stairs of module n close its side toward m
        private static bool StairsCloseFrom(ModuleController n, ModuleController m)
        {
            int t = NeighbourSide(n, m);
            return t >= 0 && BuilderSnap.StairsCloseSide(n, t);
        }

        // Removing this module: does the player's part of the habitat still reach a door? True when the player is not
        // in this habitat, or when his part reached none to begin with (removing does not make it worse).
        public static bool PlayerKeepsAWayOut(ModuleController removed)
        {
            var habitat = removed.Habitat;
            if (habitat == null || PlayerHabitat != habitat || PlayerModule == null || PlayerModule == removed)
                return true;
            if (!ReachesDoor(PlayerModule))
                return true;
            return ReachesDoor(PlayerModule, removed);
        }

        // Removing this Ladder Hatch, Open Floor, Stairs or Roof Hatch (the slab closes): the same question.
        public static bool PlayerKeepsAWayOut(FittingController closed)
        {
            var habitat = closed.Module != null ? closed.Module.Habitat : null;
            if (habitat == null || PlayerHabitat != habitat || PlayerModule == null)
                return true;
            if (!ReachesDoor(PlayerModule))
                return true;
            return ReachesDoor(PlayerModule, null, closed);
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
                    m.SetSkyMode(PlayerHabitat != null && m.Habitat == PlayerHabitat, true);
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
                        ? $"Habitat Module finished. It has no entrance yet: build a Bubble Door on one of its walls (Habitat Builder, {BuilderTab.Label})"
                        : $"This habitat has no entrance yet: build a Bubble Door on a solid wall (Habitat Builder, {BuilderTab.Label})", false);
                    break;
                }
                if (m.Below != null && !ReachesDoor(m))
                {
                    Hint($"Module stacked. Build a Ladder Hatch in its floor to get up there (Habitat Builder, {BuilderTab.Label})", false);
                    break;
                }
            }
            _justFinished.Clear();
        }

        public static string NoDoorInside => $"This part of the habitat has no way to a Bubble Door. Build one from inside: Habitat Builder, {BuilderTab.Label}, Bubble Door, aimed at a solid wall. " +
            "Or take down the module you are in with the builder at its control plate on the ceiling.";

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
