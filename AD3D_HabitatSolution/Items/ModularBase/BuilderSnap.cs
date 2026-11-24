#if SN
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // Where the ghost of a Habitat Module, Module Window, Bubble Door or fitting (Module Arch, Inner Wall, Inner Door,
    // Ladder Hatch, Open Floor) goes. The only Harmony patch of the modular base (stage 3 added none).
    //
    // Why a patch: for a plain Constructable (not a ConstructableBase), Builder.Update takes the place from the private
    // static Builder.UpdateAllowed (SetDefaultPlaceTransform, CheckAsSubModule, CheckSpace) and never asks the piece;
    // there is no hook to snap a ghost to a grid. The postfix acts only while Builder.prefab is one of our TechTypes and
    // then rewrites placePosition / placeRotation / placementTarget and the result. For anything else it reads
    // Builder.placementTarget (the collider the game's own aim hit) and, only when that object carries a DoorLeaf (an
    // inner door's sliding leaf), sets the result to false with a message; otherwise it returns with nothing changed. It is applied by hand (not by Plugin's CreateAndPatchAll) so the modular base switch removes it.
    public static class BuilderSnap
    {
        private static FieldInfo _prefab, _placePosition, _placeRotation, _placementTarget, _placeLayerMask, _bounds, _placeMaxDistance;
        private static string _reason;
        private static float _nextMessage;
        private static float _nextErrorLog;
        public static string LastResult { get; private set; } = "not used yet";

        public static void Apply()
        {
            try
            {
                var t = typeof(Builder);
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
                _prefab = t.GetField("prefab", flags);
                _placePosition = t.GetField("placePosition", flags);
                _placeRotation = t.GetField("placeRotation", flags);
                _placementTarget = t.GetField("placementTarget", flags);
                _placeLayerMask = t.GetField("placeLayerMask", flags);
                _bounds = t.GetField("bounds", flags);
                _placeMaxDistance = t.GetField("placeMaxDistance", flags);
                var missing = new[] { ("prefab", _prefab), ("placePosition", _placePosition), ("placeRotation", _placeRotation), ("placementTarget", _placementTarget),
                    ("placeLayerMask", _placeLayerMask), ("bounds", _bounds), ("placeMaxDistance", _placeMaxDistance) }.Where(f => f.Item2 == null).Select(f => f.Item1).ToList();
                var target = AccessTools.Method(t, "UpdateAllowed");
                if (target == null || missing.Count > 0)
                {
                    ModularBaseSystem.Warn($"Builder members missing ({(target == null ? "UpdateAllowed " : "")}{string.Join(" ", missing)}): modules and panels will not snap");
                    return;
                }
                new Harmony(PluginInfo.PLUGIN_GUID + ".modularbase").Patch(target, postfix: new HarmonyMethod(typeof(BuilderSnap), nameof(Postfix)));
                ModularBaseSystem.Log("Builder.UpdateAllowed postfix applied (module and panel snapping)");
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"the Builder snap patch failed: {ex}");
            }
        }

        private static void Postfix(ref bool __result)
        {
            GameObject prefab;
            try
            {
                prefab = _prefab.GetValue(null) as GameObject;
            }
            catch
            {
                return;
            }
            if (prefab == null)
                return;
            // Any piece, vanilla ones included: never on an inner door's leaf (it slides away from under what hangs on
            // it). One field read and one GetComponent on the object the game's own aim hit; nothing else for vanilla.
            try
            {
                var target = _placementTarget.GetValue(null) as GameObject;
                if (target != null && target.GetComponent<DoorLeaf>() != null)
                {
                    __result = false;
                    Report("Not on a door leaf: it slides open");
                    return;
                }
            }
            catch
            {
            }
            var tag = prefab.GetComponent<TechTag>();
            if (tag == null || !ModularBaseSystem.IsOurs(tag.type))
                return;
            try
            {
                string reason;
                if (tag.type == ModularBaseSystem.ModuleType)
                    __result = SnapModule(__result, out reason);
                else if (ModularBaseSystem.IsFitting(tag.type, out var kind))
                    __result = SnapFitting(kind, out reason);
                else
                    __result = SnapPanel(tag.type == ModularBaseSystem.DoorType ? PanelKind.Door : PanelKind.Window, out reason);
                Report(reason);
            }
            catch (Exception ex)
            {
                __result = false;
                if (Time.time >= _nextErrorLog)
                {
                    _nextErrorLog = Time.time + 5f;
                    ModularBaseSystem.Warn($"snapping failed: {ex}");
                }
            }
        }

        // a refusal is logged and shown once when it changes, and again at most every 4 s while it stays
        private static void Report(string reason)
        {
            if (reason == _reason && (reason == null || Time.time < _nextMessage))
                return;
            if (reason != null)
            {
                ErrorMessage.AddMessage(reason);
                ModularBaseSystem.Log("placement refused: " + reason);
                _nextMessage = Time.time + 4f;
            }
            _reason = reason;
        }

        private static Vector3 PlacePosition { get => (Vector3)_placePosition.GetValue(null); set => _placePosition.SetValue(null, value); }
        private static Quaternion PlaceRotation { get => (Quaternion)_placeRotation.GetValue(null); set => _placeRotation.SetValue(null, value); }
        private static GameObject PlacementTarget { set => _placementTarget.SetValue(null, value); }
        private static int LayerMaskValue => ((LayerMask)_placeLayerMask.GetValue(null)).value;
        private static float MaxDistance => (float)_placeMaxDistance.GetValue(null);

        private static bool Aim(float distance, out RaycastHit hit)
        {
            var aim = Builder.GetAimTransform();
            return Physics.Raycast(aim.position, aim.forward, out hit, distance, LayerMaskValue, QueryTriggerInteraction.Ignore);
        }

        // ---------------------------------------------------------------- module

        private static bool SnapModule(bool vanilla, out string reason)
        {
            reason = null;
            // never parent a module to what it is aimed at (Builder.TryPlace from outside: placementTarget's SubRoot,
            // which could be a vanilla Base or the Cyclops, or the module it is built against)
            PlacementTarget = null;
            // in a vanilla Base or the Cyclops: the game's own answer (it refuses: CheckFlags, no allowedInBase/InSub)
            var current = Player.main != null ? Player.main.currentSub : null;
            if (current != null && current.GetComponent<ModuleController>() == null)
            {
                LastResult = $"in another sub ('{current.name}'): the game decides ({vanilla})";
                return vanilla;
            }
            ModuleController anchor = null;
            int side = -1;
            bool up = false;
            if (Aim(MaxDistance, out var hit))
            {
                var piece = hit.collider.GetComponentInParent<ShellPiece>();
                var blocker = hit.collider.GetComponent<MembraneBlockerTag>();
                var panel = blocker != null ? blocker.Panel : hit.collider.GetComponentInParent<PanelController>();
                var fitting = hit.collider.GetComponentInParent<FittingController>();
                var owner = hit.collider.GetComponentInParent<ModuleController>();
                bool inside = HabitatSystem.PlayerModule != null;
                if (piece != null && piece.Module != null)
                {
                    // a roof (from outside) or a ceiling (from inside): on top; from inside, a wall means "behind it" and
                    // the floor, a post or an inner wall means nothing; from outside a post or the floor means the nearest side
                    if (piece.Kind == ShellKind.Roof)
                        up = true;
                    else if (piece.Side < 0 && inside)
                    {
                        LastResult = $"inside, aiming at the {piece.Kind} of module {piece.Module.Id}";
                        return Refuse("Aim at a solid wall of this habitat (the new module goes behind it) or at the ceiling (it goes on top)", out reason);
                    }
                    anchor = piece.Module;
                    side = up ? -1 : piece.Side >= 0 ? piece.Side : anchor.SideToward(hit.point);
                }
                else if (panel != null && panel.Module != null)
                {
                    anchor = panel.Module;
                    side = panel.Side;
                }
                else if (fitting != null && inside)
                {
                    LastResult = $"inside, aiming at {fitting.Name} {fitting.Id}";
                    return Refuse("Aim at a solid wall of this habitat (the new module goes behind it) or at the ceiling (it goes on top)", out reason);
                }
                else if (owner != null)
                {
                    anchor = owner;
                    side = owner.SideToward(hit.point);
                }
            }
            if (anchor == null)
                anchor = NearestFreeCell(PlacePosition, out side);

            if (anchor == null)
            {
                if (HabitatSystem.PlayerModule != null)
                {
                    LastResult = "inside, not aiming at a wall";
                    return Refuse("Aim at a solid wall of this habitat (the new module goes behind it) or at the ceiling (it goes on top)", out reason);
                }
                // free placement on the ground, as the game decided, standing on its feet
                if (vanilla)
                    PlacePosition += Vector3.up * D.GroundLift;
                LastResult = vanilla ? "free placement" : "free placement refused by the game";
                if (vanilla && PlayerInCell(PlacePosition, PlaceRotation))
                    return Refuse("Move out of the spot first: a module finished around you would have no way out", out reason);
                return vanilla;
            }

            var position = up ? anchor.transform.TransformPoint(new Vector3(0f, D.Storey, 0f)) : anchor.CellOrigin(side);
            var rotation = anchor.transform.rotation;
            PlacePosition = position;
            PlaceRotation = rotation;
            LastResult = up ? $"snapped on top of module {anchor.Id}" : $"snapped to module {anchor.Id} side {side}";

            var occupant = ModuleController.All.FirstOrDefault(m => m != null && Vector3.Distance(m.transform.position, position) < 1f);
            if (occupant != null)
                return Refuse(occupant.IsFinished ? "There is already a module there" : "A module is already being built there", out reason);
            if (up && !anchor.IsFinished)
                return Refuse("Finish the module below first", out reason);
            // no overhangs: beside a module that stands on another, the new one needs a finished module under it too
            if (!up && anchor.Below != null && ModuleAt(position - rotation * Vector3.up * D.Storey, true) == null)
                return Refuse("Nothing to stand on: build the module under that spot first (no overhangs)", out reason);
            // a module finished around the player must give him a way out
            if (PlayerInCell(position, rotation) && !CellReachesDoor(position, rotation))
                return Refuse(up ? "Move out of the spot first: the module on top would close you in (its floor is solid until a Ladder Hatch is built)"
                    : "Move out of the spot first: the module would close you in with no way to a Bubble Door", out reason);
            if (!up)
            {
                var facing = anchor.Panels[side];
                if (facing != null)
                    return Refuse($"This wall holds a {facing.Name}: remove it first to build a module behind it", out reason);
            }
            foreach (var n in ModuleController.All)
            {
                if (n == null || n == anchor)
                    continue;
                if (CellNeighbourSide(position, rotation, n) < 0)
                    continue;
                var p = n.Panels[n.SideToward(position)];
                if (p != null)
                    return Refuse($"The module beside that spot has a {p.Name} on the wall facing it", out reason);
            }
            var obstacles = Obstacles(position, rotation, anchor);
            if (obstacles.Count > 0)
                return Refuse("Something is in the way: " + string.Join(", ", obstacles.Take(3).Select(o => o.name.Replace("(Clone)", ""))), out reason);
            return true;
        }

        private static ModuleController ModuleAt(Vector3 world, bool finishedOnly) =>
            ModuleController.All.FirstOrDefault(m => m != null && (!finishedOnly || m.IsFinished) && (m.transform.position - world).sqrMagnitude < 0.25f);

        // would a module at (position, rotation) reach a Bubble Door through its finished neighbours on the same storey?
        private static bool CellReachesDoor(Vector3 position, Quaternion rotation)
        {
            foreach (var n in ModuleController.All)
                if (n != null && n.IsFinished && CellNeighbourSide(position, rotation, n) >= 0 && HabitatSystem.ReachesDoor(n))
                    return true;
            return false;
        }

        private static bool Refuse(string text, out string reason)
        {
            reason = text;
            return false;
        }

        // the player stands in the 5 x 5 x 3.5 cell at (position, rotation), with a margin
        private static bool PlayerInCell(Vector3 position, Quaternion rotation)
        {
            var player = Player.main;
            if (player == null)
                return false;
            var local = Quaternion.Inverse(rotation) * (player.transform.position - position);
            return Mathf.Abs(local.x) < D.Half + 0.3f && Mathf.Abs(local.z) < D.Half + 0.3f && local.y > -0.3f && local.y < D.Storey + 0.3f;
        }

        // the player's position in the box (centre, half extents, rotation), 0.3 m wider round and 0.5 m higher and
        // lower (his origin is about 1.65 m over his feet: inside a storey-high box, never in the storey above or below)
        internal static bool PlayerInBox(Vector3 centre, Vector3 half, Quaternion rotation)
        {
            var player = Player.main;
            if (player == null)
                return false;
            var local = Quaternion.Inverse(rotation) * (player.transform.position - centre);
            return Mathf.Abs(local.x) < half.x + 0.3f && Mathf.Abs(local.z) < half.z + 0.3f && Mathf.Abs(local.y) < half.y + 0.5f;
        }

        // What stands in these colliders: "you" (the player), or a piece built in a module ('its name'). Never the
        // shell (walls, floors, posts, the dividers' walls and node posts), a module's own parts, a panel or a fitting.
        internal static string InTheWay(Collider[] hits, bool ignorePlayer)
        {
            foreach (var c in hits)
            {
                if (c == null)
                    continue;
                if (c.GetComponentInParent<Player>() != null)
                {
                    if (!ignorePlayer)
                        return "you";
                    continue;
                }
                if (c.GetComponentInParent<ShellPiece>() != null)
                    continue;
                Transform piece = null;
                for (var t = c.transform; t != null; t = t.parent)
                    if (t.parent != null && t.parent.GetComponent<ModuleController>() != null)
                    {
                        piece = t;
                        break;
                    }
                if (piece == null || piece.GetComponent<PrefabIdentifier>() == null)
                    continue;
                if (piece.GetComponent<FittingController>() != null || piece.GetComponent<PanelController>() != null)
                    continue;
                return $"'{piece.name.Replace("(Clone)", "")}'";
            }
            return null;
        }

        // the free neighbouring cell nearest the aim point, if it is close enough to mean it
        private static ModuleController NearestFreeCell(Vector3 aim, out int side)
        {
            side = -1;
            ModuleController best = null;
            float bestDistance = 3.5f;
            foreach (var m in ModuleController.All)
            {
                if (m == null || Vector3.Distance(m.transform.position, aim) > 12f)
                    continue;
                for (int s = 0; s < 4; s++)
                {
                    if (m.IsFinished && m.Neighbour[s] != null)
                        continue;
                    var cell = m.CellOrigin(s);
                    if (m.Below != null && ModuleAt(cell - m.transform.up * D.Storey, true) == null)
                        continue;   // no overhangs
                    var flat = new Vector2(cell.x - aim.x, cell.z - aim.z).magnitude;
                    if (flat < bestDistance && Mathf.Abs(aim.y - cell.y) < D.Storey)
                    {
                        bestDistance = flat;
                        best = m;
                        side = s;
                    }
                }
            }
            return best;
        }

        // n stands in the cell next to a cell at (position, rotation) on side s of that cell, turned by whole quarter turns
        private static int CellNeighbourSide(Vector3 position, Quaternion rotation, ModuleController n)
        {
            float dy = Mathf.DeltaAngle(rotation.eulerAngles.y, n.transform.eulerAngles.y);
            if (Mathf.Abs(dy - 90f * Mathf.Round(dy / 90f)) > 2f)
                return -1;
            var local = Quaternion.Inverse(rotation) * (n.transform.position - position);
            if (Mathf.Abs(local.y) > 0.1f)
                return -1;
            for (int s = 0; s < 4; s++)
            {
                var e = D.SideDir[s] * D.Cell;
                if (new Vector2(local.x - e.x, local.z - e.z).sqrMagnitude < 0.01f)
                    return s;
            }
            return -1;
        }

        // What the game's own space check finds in the cell, less the player and the parts of the modules the new one
        // joins on the grid (the anchor and its other grid neighbours: their shells end 4 cm inside the shared faces, so
        // this is only a margin). Any other module, e.g. one placed freely at another angle, is in the way.
        private static List<GameObject> Obstacles(Vector3 position, Quaternion rotation, ModuleController anchor)
        {
            var found = new List<GameObject>();
            var bounds = _bounds.GetValue(null) as List<OrientedBounds>;
            if (bounds == null || bounds.Count == 0)
                return found;
            var joined = new HashSet<ModuleController> { anchor };
            var upDir = rotation * Vector3.up;
            foreach (var n in ModuleController.All)
                if (n != null && (CellNeighbourSide(position, rotation, n) >= 0 || (n.transform.position - (position + upDir * D.Storey)).sqrMagnitude < 0.25f
                    || (n.transform.position - (position - upDir * D.Storey)).sqrMagnitude < 0.25f))
                    joined.Add(n);
            Builder.CheckSpace(position, rotation, bounds, LayerMaskValue, null, found);
            found.RemoveAll(go => go == null || go.GetComponentInParent<Player>() != null || joined.Contains(ModuleOf(go)));
            return found;
        }

        private static ModuleController ModuleOf(GameObject go)
        {
            var piece = go.GetComponentInParent<ShellPiece>();
            if (piece != null)
                return piece.Module;
            var blocker = go.GetComponent<MembraneBlockerTag>();
            if (blocker != null && blocker.Panel != null)
                return blocker.Panel.Module;
            var panel = go.GetComponentInParent<PanelController>();
            if (panel != null)
                return panel.Module;
            return go.GetComponentInParent<ModuleController>();
        }

        // ---------------------------------------------------------------- window and door

        private static bool SnapPanel(PanelKind kind, out string reason)
        {
            reason = null;
            PlacementTarget = null;
            string what = kind == PanelKind.Door ? "Bubble Door" : "Module Window";
            var current = Player.main != null ? Player.main.currentSub : null;
            if (current != null && current.GetComponent<ModuleController>() == null)
            {
                LastResult = $"panel: in another sub ('{current.name}')";
                return Refuse($"The {what} goes on the wall of a Habitat Module", out reason);
            }
            if (!Aim(MaxDistance, out var hit))
            {
                LastResult = "panel: aiming at nothing";
                return Refuse($"Aim at a solid wall of a Habitat Module to place the {what}", out reason);
            }
            var blocker = hit.collider.GetComponent<MembraneBlockerTag>();
            var panel = blocker != null ? blocker.Panel : hit.collider.GetComponentInParent<PanelController>();
            if (panel != null)
            {
                LastResult = $"panel: aiming at {panel.Name} {panel.Id}";
                return Refuse($"This wall already holds a {panel.Name}", out reason);
            }
            var piece = hit.collider.GetComponentInParent<ShellPiece>();
            if (piece == null || piece.Module == null)
            {
                LastResult = $"panel: aiming at '{hit.collider.name}'";
                return Refuse($"Aim at a solid wall of a Habitat Module to place the {what}", out reason);
            }
            var m = piece.Module;
            if (piece.Side < 0)
            {
                LastResult = $"panel: aiming at the floor, roof or a post of module {m.Id}";
                return Refuse("Aim at the middle of a wall, not at a post, the floor or the roof", out reason);
            }
            int s = piece.Side;
            PlacePosition = m.transform.position;
            PlaceRotation = m.transform.rotation * D.SideRotation(s);
            PlacementTarget = m.gameObject;   // Builder.TryPlace from outside parents the panel to this module's SubRoot
            LastResult = $"panel: snapped to module {m.Id} side {s} ({m.Sides[s]})";
            if (!m.IsFinished)
                return Refuse("Finish the module first", out reason);
            if (m.Neighbour[s] != null)
                return Refuse("This side is shared with the next module, not an outer wall", out reason);
            if (m.Panels[s] != null)
                return Refuse($"This wall already holds a {m.Panels[s].Name}", out reason);
            var behind = m.CellOrigin(s);
            if (ModuleController.All.Any(o => o != null && o != m && Vector3.Distance(o.transform.position, behind) < 1f))
                return Refuse("A module is being built behind this wall", out reason);
            // an inner wall from the middle of the module ends at this wall's middle: the opening would cut it
            if (m.Dividers.Any(f => f != null && f.Module == m && !f.OnModuleLine && f.FarSide == s))
                return Refuse($"An inner wall ends at the middle of this wall: a {what} cannot go there", out reason);
            return true;
        }

        // ---------------------------------------------------------------- fittings

        private static bool SnapFitting(FittingKind kind, out string reason)
        {
            reason = null;
            PlacementTarget = null;
            string what = FittingName(kind);
            var current = Player.main != null ? Player.main.currentSub : null;
            if (current != null && current.GetComponent<ModuleController>() == null)
            {
                LastResult = $"{what}: in another sub ('{current.name}')";
                return Refuse($"The {what} goes inside a habitat of Habitat Modules", out reason);
            }
            // Which module and where in it: what the aim hits (the shell, a fitting, or anything built in a module:
            // furniture, a plate), else the module the player stands in, at the aim point 2.5 m ahead (kit 3.1 pass:
            // the author's log had 16 "aim at the floor ..." refusals for aims at furniture, plates or open space).
            bool aimed = Aim(MaxDistance, out var hit);
            ShellPiece piece = null;
            ModuleController m = null;
            var point = Vector3.zero;
            if (aimed)
            {
                piece = hit.collider.GetComponentInParent<ShellPiece>();
                var fitting = hit.collider.GetComponentInParent<FittingController>();
                m = piece != null ? piece.Module : fitting != null ? fitting.Module : hit.collider.GetComponentInParent<ModuleController>();
                point = hit.point;
            }
            if (m == null || !m.IsFinished)
            {
                var own = HabitatSystem.PlayerModule;
                if (own == null || !own.IsFinished)
                {
                    LastResult = $"{what}: aiming at {(aimed ? $"'{hit.collider.name}'" : "nothing")}, not in a module";
                    return Refuse(AimHint(kind), out reason);
                }
                m = own;
                piece = null;
                if (!aimed || !own.Contains(point, 0.5f))
                {
                    var aim = Builder.GetAimTransform();
                    point = aim.position + aim.forward * 2.5f;
                }
            }
            var local = m.LocalOf(point);
            switch (kind)
            {
                case FittingKind.Arch:
                    return SnapArch(m, local, out reason);
                case FittingKind.Ladder:
                case FittingKind.OpenFloor:
                    return SnapSlab(kind, m, piece, point, out reason);
                default:
                    return SnapDivider(kind, m, local, out reason);
            }
        }

        private static string FittingName(FittingKind kind)
        {
            switch (kind)
            {
                case FittingKind.Arch: return "Module Arch";
                case FittingKind.InnerWall: return "Inner Wall";
                case FittingKind.InnerDoor: return "Inner Door";
                case FittingKind.Ladder: return "Ladder Hatch";
                default: return "Open Floor";
            }
        }

        private static string AimHint(FittingKind kind)
        {
            switch (kind)
            {
                case FittingKind.Arch: return "Aim at the floor or the ceiling where two joined modules meet";
                case FittingKind.Ladder: return "Aim at the floor of a module stacked on another, or at the ceiling of the one below";
                case FittingKind.OpenFloor: return "Aim at the floor of a module stacked on another, or at the ceiling of the one below";
                default: return "Aim at the floor of a habitat module where the wall goes";
            }
        }

        // the dividers already on a module line (side s of m)
        private static bool DividerOnFace(ModuleController m, int s) =>
            m.Dividers.Any(f => f != null && f.OnModuleLine && f.SegmentIn(m, out var node, out _, out int line, out _) && line == s);

        // a half-line divider of m ending at the middle of side s
        private static bool DividerEndsAt(ModuleController m, int s) =>
            m.Dividers.Any(f => f != null && f.Module == m && !f.OnModuleLine && f.FarSide == s);

        // Forgiving (kit 3.1 pass: 60 arch refusals in the author's log): wherever the player aims in a module, the arch
        // goes on that module's NEAREST shared side that can take one (sides by distance from the aim point); the
        // ghost always stands on the side it means, red when refused. It is refused only when no shared side can take
        // one, with the reason of the nearest.
        private static bool SnapArch(ModuleController m, Vector3 local, out string reason)
        {
            var sides = new List<int>();
            for (int s = 0; s < 4; s++)
                if (m.Neighbour[s] != null && HabitatSystem.NeighbourSide(m.Neighbour[s], m) >= 0)
                    sides.Add(s);
            if (sides.Count == 0)
            {
                LastResult = $"arch: module {m.Id} has no shared side";
                return Refuse("An arch goes between two joined modules: this module is joined to none", out reason);
            }
            sides.Sort((a, b) => SideDistance(local, a).CompareTo(SideDistance(local, b)));
            string first = null;
            int firstSide = -1;
            foreach (int s in sides)
            {
                string why = ArchProblem(m, s);
                if (why == null)
                {
                    PlaceArch(m, s);
                    reason = null;
                    return true;
                }
                if (first == null)
                {
                    first = why;
                    firstSide = s;
                }
            }
            PlaceArch(m, firstSide);   // the red ghost on the side it would take
            LastResult += $", refused: {first}";
            return Refuse(sides.Count > 1 ? $"{first} (and no other shared side of this module can take an arch)" : first, out reason);
        }

        // distance (across the floor) from a module-space point to side s's line
        private static float SideDistance(Vector3 local, int s) =>
            DistanceToSegment(local, D.SideRotation(s) * new Vector3(-D.Half, 0f, D.Half), D.SideRotation(s) * new Vector3(D.Half, 0f, D.Half));

        private static string ArchProblem(ModuleController m, int s)
        {
            var n = m.Neighbour[s];
            int t = n != null ? HabitatSystem.NeighbourSide(n, m) : -1;
            if (t < 0)
                return "An arch goes between two joined modules: this side is not shared";
            if (m.ArchOn[s] != null)
                return "This side already holds a Module Arch";
            if (DividerOnFace(m, s))
                return "Inner walls stand on this side: remove them first";
            if (DividerEndsAt(m, s) || DividerEndsAt(n, t))
                return "An inner wall ends at the middle of this side: remove it first";
            var player = Player.main;
            if (player != null)
            {
                var p = Quaternion.Inverse(D.SideRotation(s)) * m.LocalOf(player.transform.position);
                if (Mathf.Abs(p.x) < D.Half && p.z > D.WallInner - 0.4f && p.z < D.Cell - D.WallInner + 0.4f && p.y > -0.5f && p.y < D.Storey
                    && (Mathf.Abs(p.x) > D.ConnectionHalfWidth - 0.35f || p.y > D.ConnectionTop - 0.4f))
                    return "Step into the middle of the side first: the arch's walls go where you stand";
            }
            return null;
        }

        private static void PlaceArch(ModuleController m, int s)
        {
            var n = m.Neighbour[s];
            int t = n != null ? HabitatSystem.NeighbourSide(n, m) : -1;
            var owner = n != null && t >= 0 ? HabitatSystem.Owner(m, n) : m;
            int side = owner == m ? s : t;
            PlacePosition = owner.transform.position;
            PlaceRotation = owner.transform.rotation * D.SideRotation(side);
            PlacementTarget = owner.gameObject;
            LastResult = $"arch: owner module {owner.Id} side {side} (joint {m.Id}:{s}" + (n != null ? $" / {n.Id}:{t})" : ")");
        }

        private static bool SnapSlab(FittingKind kind, ModuleController m, ShellPiece piece, Vector3 point, out string reason)
        {
            string what = FittingName(kind);
            // the slab meant: the floor or ceiling aimed at; anything else (a wall, a post, furniture, open space) means
            // the nearer of the two by the aim point's height, falling back to whichever slab the module has
            ModuleController upper = null;
            if (piece != null && piece.Kind == ShellKind.Floor)
                upper = m.Below != null ? m : null;
            else if (piece != null && piece.Kind == ShellKind.Roof)
                upper = m.Above;
            else
            {
                bool low = m.LocalOf(point).y < D.Storey / 2f;
                upper = low && m.Below != null ? m : m.Above != null ? m.Above : m.Below != null ? m : null;
            }
            if (upper == null)
            {
                LastResult = $"{what}: module {m.Id}, no stacked pair ({(piece != null ? piece.Kind.ToString() : "not the shell")})";
                return Refuse(m.Above == null && m.Below == null
                    ? $"The {what} goes in the slab between two stacked modules: this module has none above or below"
                    : AimHint(kind), out reason);
            }
            var lower = upper.Below;
            var local = upper.LocalOf(point);
            // the ghost stands where it means from here on (red while refused)
            PlacePosition = upper.transform.position;
            PlacementTarget = upper.gameObject;
            PlaceRotation = upper.transform.rotation;
            if (upper.FloorFitting != null)
            {
                LastResult = $"{what}: upper module {upper.Id} already has a {upper.FloorFitting.Name}";
                return Refuse($"This floor already has a {upper.FloorFitting.Name}", out reason);
            }
            if (kind == FittingKind.Ladder)
            {
                // the ladder's edge: the builder's rotate keys (the game's own quarter-turn count for rotatable base
                // pieces, Builder.UpdateRotation, read once a frame), kept by the game while the same piece is built again
                int edge = LadderEdgeInput();
                // the quadrant aimed at, or, when it cannot take the opening, the next nearest one that can
                var quadrants = new List<int> { 0, 1, 2, 3 };
                quadrants.Sort((a, b) => QuadrantDistance(local, a).CompareTo(QuadrantDistance(local, b)));
                string first = null;
                int pick = -1;
                foreach (int qi in quadrants)
                {
                    string why = LadderProblem(upper, lower, qi, edge);
                    if (why == null)
                    {
                        pick = qi;
                        break;
                    }
                    if (first == null)
                        first = why;
                }
                int q = pick >= 0 ? pick : quadrants[0];
                PlaceRotation = FittingController.LadderRotation(upper.transform.rotation, q, edge);
                var ghost = Builder.GetGhostModel();
                if (ghost != null)
                    FittingController.ShowEdge(ghost.transform, edge);
                LastResult = $"ladder: upper module {upper.Id} quadrant {q} edge {edge}" + (pick >= 0 && pick != quadrants[0] ? $" (aimed at {quadrants[0]}: {first})" : "");
                if (pick < 0)
                    return Refuse(first + " (no other quarter of this floor can take the opening either)", out reason);
            }
            else
            {
                LastResult = $"open floor: upper module {upper.Id}";
                if (upper.Dividers.Count > 0)
                    return Refuse("Inner walls stand on this floor: remove them first", out reason);
                foreach (var p in upper.Pieces())
                {
                    if (p.GetComponent<FittingController>() != null || p.GetComponent<PanelController>() != null)
                        continue;
                    if (upper.LocalOf(p.position).y < 0.8f)
                        return Refuse($"'{p.name.Replace("(Clone)", "")}' stands on this floor: move it first", out reason);
                }
                if (upper.PlayerInCell(0.1f))
                    return Refuse("Step off this floor first (build it from the storey below)", out reason);
            }
            if (lower == null || !lower.IsFinished)
                return Refuse("Finish the module below first", out reason);
            reason = null;
            return true;
        }

        private static float QuadrantDistance(Vector3 local, int q)
        {
            var c = D.HatchCentre(q);
            return new Vector2(local.x - c.x, local.z - c.z).sqrMagnitude;
        }

        private static int _edgeFrame = -1;
        private static GameObject _edgeHintGhost;

        // the rotate keys' quarter-turn count (CycleNext / CyclePrev: the mouse wheel by default), once a frame; the
        // game's rotate hint shown once per ghost
        private static int LadderEdgeInput()
        {
            if (Time.frameCount != _edgeFrame)
            {
                _edgeFrame = Time.frameCount;
                Builder.ClampRotation(4);
                Builder.UpdateRotation(4);
                var ghost = Builder.GetGhostModel();
                if (ghost != null && ghost != _edgeHintGhost)
                {
                    _edgeHintGhost = ghost;
                    Builder.ShowRotationControlsHint();
                }
            }
            return ((Builder.lastRotation % 4) + 4) % 4;
        }

        // why quadrant q of upper cannot take a Ladder Hatch's opening with its ladder on that edge, or null
        private static string LadderProblem(ModuleController upper, ModuleController lower, int q, int edge)
        {
            var c = D.HatchCentre(q);
            foreach (var p in upper.Pieces())
            {
                if (p.GetComponent<FittingController>() != null || p.GetComponent<PanelController>() != null)
                    continue;
                var pl = upper.LocalOf(p.position);
                if (Mathf.Abs(pl.x - c.x) < D.HatchHalf + 0.3f && Mathf.Abs(pl.z - c.z) < D.HatchHalf + 0.3f && pl.y < 1.0f)
                    return $"'{p.name.Replace("(Clone)", "")}' stands where the opening goes: move it first";
            }
            // the storey below: nothing (and not the player) under the opening, where the ladder stands down to its
            // foot; on both storeys, room (0.4 m round) where a climb lets the player off (fix pass, minor 6)
            var turn = upper.transform.rotation * D.SideRotation(q);
            if (lower != null)
            {
                var centre = upper.transform.TransformPoint(new Vector3(c.x, (D.FloorTop + D.Ceiling) / 2f - D.Storey, c.z));
                var half = new Vector3(D.HatchHalf + 0.1f, (D.Ceiling - D.FloorTop) / 2f - 0.02f, D.HatchHalf + 0.1f);
                string under = InTheWay(Physics.OverlapBox(centre, half, turn, ~0, QueryTriggerInteraction.Ignore), false);
                if (under == null && PlayerInBox(centre, half, turn))
                    under = "you";
                if (under != null)
                    return under == "you" ? "Step out from under the opening first: the ladder comes down where you stand"
                        : $"{under} stands under the opening, where the ladder comes down: move it first";
            }
            foreach (bool up in new[] { true, false })
            {
                string blocked = LadderUse.ExitBlocked(upper.transform.position, turn, up, edge, true);
                if (blocked != null)
                    return $"{blocked} stands where the ladder lets you off {(up ? "upstairs" : "downstairs")}, beside the opening: move it first";
            }
            return null;
        }

        // the 2.5 m segments of module m in its own space: from the centre to each side's middle (half lines), and along
        // each shared side from its middle to its corners (module lines)
        private struct Segment
        {
            public Vector3 Node;
            public int Dir, Line, Far;
        }

        private static List<Segment> SegmentsOf(ModuleController m)
        {
            var list = new List<Segment>();
            for (int d = 0; d < 4; d++)
                list.Add(new Segment { Node = Vector3.zero, Dir = d, Line = -1, Far = d });
            for (int s = 0; s < 4; s++)
            {
                if (m.Neighbour[s] == null)
                    continue;
                list.Add(new Segment { Node = D.SideDir[s] * D.Half, Dir = (s + 1) % 4, Line = s, Far = -1 });
                list.Add(new Segment { Node = D.SideDir[s] * D.Half, Dir = (s + 3) % 4, Line = s, Far = -1 });
            }
            return list;
        }

        private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var p2 = new Vector2(p.x, p.z);
            var a2 = new Vector2(a.x, a.z);
            var b2 = new Vector2(b.x, b.z);
            var ab = b2 - a2;
            float t = Mathf.Clamp01(Vector2.Dot(p2 - a2, ab) / ab.sqrMagnitude);
            return (p2 - (a2 + ab * t)).magnitude;
        }

        private static bool SegmentTaken(Vector3 node, Vector3 far)
        {
            foreach (var f in FittingController.All)
            {
                if (f == null || !f.IsDivider)
                    continue;
                var a = f.NodeWorld;
                var b = f.FarWorld;
                if (((a - node).sqrMagnitude < 0.04f && (b - far).sqrMagnitude < 0.04f) || ((a - far).sqrMagnitude < 0.04f && (b - node).sqrMagnitude < 0.04f))
                    return true;
            }
            return false;
        }

        private static bool SnapDivider(FittingKind kind, ModuleController m, Vector3 local, out string reason)
        {
            string what = FittingName(kind);
            if (m.FloorState == SlabState.Open || (m.FloorFitting != null && m.FloorFitting.Kind == FittingKind.OpenFloor))
                return Refuse("This module's floor is open: there is nothing for an inner wall to stand on", out reason);
            // the free segments within 3 m of the aim point, nearest first; the first one the rules allow is taken, so a
            // segment blocked by an arch, a window, furniture or the player hands the ghost to the next one (kit 3.1
            // pass). Refused only when none can, with the nearest one's reason and its red ghost.
            var free = new List<Segment>();
            bool anyFree = false;
            foreach (var seg in SegmentsOf(m).OrderBy(sg => DistanceToSegment(local, sg.Node, sg.Node + D.SideDir[sg.Dir] * D.Half)))
            {
                var far = seg.Node + D.SideDir[seg.Dir] * D.Half;
                if (SegmentTaken(m.transform.TransformPoint(seg.Node), m.transform.TransformPoint(far)))
                    continue;
                anyFree = true;
                if (DistanceToSegment(local, seg.Node, far) <= 3.0f)
                    free.Add(seg);
            }
            if (free.Count == 0)
            {
                LastResult = $"{what}: module {m.Id}, no free segment within 3 m of ({local.x:0.0}, {local.z:0.0})";
                return Refuse(anyFree ? "No free place for an inner wall near where you aim: aim nearer the line where it goes"
                    : "Every place for an inner wall in this module is taken", out reason);
            }
            string first = null;
            foreach (var seg in free)
            {
                string why = DividerProblem(kind, m, seg, out var owner);
                if (why == null)
                {
                    PlaceDivider(kind, m, seg, owner);
                    reason = null;
                    return true;
                }
                if (first == null)
                {
                    first = why;
                    PlaceDivider(kind, m, seg, owner);   // the red ghost where the nearest one would go
                }
            }
            LastResult += $", refused: {first}";
            return Refuse(free.Count > 1 ? $"{first} (and no other free place near where you aim can take it)" : first, out reason);
        }

        private static string DividerProblem(FittingKind kind, ModuleController m, Segment sg0, out ModuleController owner)
        {
            string what = FittingName(kind);
            owner = m;
            if (sg0.Line >= 0)
            {
                int s = sg0.Line;
                var n = m.Neighbour[s];
                if (n != null)
                    owner = HabitatSystem.Owner(m, n);
                if (m.Sides[s] == SideState.Arch || m.ArchOn[s] != null)
                    return "This side holds a Module Arch: no inner wall on it";
                if (n == null || n.FloorState == SlabState.Open)
                    return "The module beside has an open floor: there is nothing for the wall to stand on";
            }
            else
            {
                int s = sg0.Far;
                if (m.Sides[s] == SideState.Window || m.Sides[s] == SideState.Door || m.Panels[s] != null)
                    return $"An inner wall cannot end in the middle of a {(m.Panels[s] != null ? m.Panels[s].Name : "window or door")}";
                if (m.Sides[s] == SideState.Arch || m.ArchOn[s] != null)
                    return "An inner wall cannot end in the middle of a Module Arch";
            }
            // room for the wall: nothing built in the modules (furniture, lockers, items standing there) and not the
            // player in its slice, InnerStart .. InnerEnd, 0.16 thick, floor to ceiling (fix pass, minor 3)
            var nodeWorld = m.transform.TransformPoint(sg0.Node);
            var dirWorld = m.transform.TransformDirection(D.SideDir[sg0.Dir]);
            var turn = Quaternion.LookRotation(dirWorld, m.transform.up);
            var centre = nodeWorld + dirWorld * ((D.InnerStart + D.InnerEnd) / 2f) + m.transform.up * ((D.FloorTop + D.Ceiling) / 2f);
            var half = new Vector3(D.InnerHalfThick, (D.Ceiling - D.FloorTop) / 2f - 0.02f, (D.InnerEnd - D.InnerStart) / 2f);
            string inTheWay = InTheWay(Physics.OverlapBox(centre, half, turn, ~0, QueryTriggerInteraction.Ignore), false);
            if (inTheWay == null && PlayerInBox(centre, half, turn))
                inTheWay = "you";
            if (inTheWay != null)
                return inTheWay == "you" ? $"Step out of the way: the {what} would go where you stand"
                    : $"{inTheWay} stands where the {what} goes: move it first";
            return null;
        }

        private static void PlaceDivider(FittingKind kind, ModuleController m, Segment sg0, ModuleController owner)
        {
            var nodeWorld = m.transform.TransformPoint(sg0.Node);
            var dirWorld = m.transform.TransformDirection(D.SideDir[sg0.Dir]);
            var dirOwner = owner.transform.InverseTransformDirection(dirWorld);
            float yaw = Vector3.SignedAngle(D.SegmentDir, new Vector3(dirOwner.x, 0f, dirOwner.z), Vector3.up);
            PlacePosition = nodeWorld;
            PlaceRotation = owner.transform.rotation * Quaternion.Euler(0f, Mathf.Round(yaw / 90f) * 90f, 0f);
            PlacementTarget = owner.gameObject;
            LastResult = $"{FittingName(kind)}: module {m.Id} " + (sg0.Line >= 0 ? $"module line on side {sg0.Line}" : $"half line to side {sg0.Far}") +
                $" dir {sg0.Dir}, owner {owner.Id}";
        }
    }
}
#endif
