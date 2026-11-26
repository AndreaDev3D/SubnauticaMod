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
    // Where the ghost of a Habitat Module, Module Window, Bubble Door, Dock Membrane, Dock Bay or fitting (Module Arch,
    // Inner Wall, Inner Door, Ladder Hatch, Open Floor, Railing, Stairs) goes. The only Harmony patch of the modular base
    // (stages 3 to 5 added none).
    //
    // Why a patch: for a plain Constructable (not a ConstructableBase), Builder.Update takes the place from the private
    // static Builder.UpdateAllowed (SetDefaultPlaceTransform, CheckAsSubModule, CheckSpace) and never asks the piece;
    // there is no hook to snap a ghost to a grid. The postfix acts only while Builder.prefab is one of our TechTypes and
    // then rewrites placePosition / placeRotation / placementTarget and the result. For anything else it reads
    // Builder.placementTarget (the collider the game's own aim hit) and, only when that object carries a DoorLeaf (an
    // inner door's sliding leaf), sets the result to false with a message; and (stage 5), only while a Dock Bay exists,
    // reads Builder.placePosition and sets the result to false when it lies in a bay's volume; otherwise it returns
    // with nothing changed. It is applied by hand (not by Plugin's CreateAndPatchAll) so the modular base switch removes it.
    public static partial class BuilderSnap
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
            {
                // stage 5: nothing of anyone else's in or on a Dock Bay (its slots, its roof, the storey over it). Only
                // when a bay exists: one field read and a box test per bay.
                if (__result && DockBayController.All.Count > 0)
                {
                    try
                    {
                        var bay = DockBayController.BayAtPoint(PlacePosition);
                        if (bay != null)
                        {
                            __result = false;
                            Report($"Nothing can be built in or on Dock Bay {bay.Id}: its slots are for vehicles");
                        }
                    }
                    catch
                    {
                    }
                }
                return;
            }
            try
            {
                string reason;
                if (tag.type == ModularBaseSystem.ModuleType)
                    __result = SnapModule(__result, out reason);
                else if (tag.type == ModularBaseSystem.DockBayType)
                    __result = SnapDockBay(out reason);
                else if (tag.type == ModularBaseSystem.PlatformType)
                    __result = SnapPlatform(out reason);   // stage 6 (BuilderSnapPlatform.cs)
                else if (tag.type == ModularBaseSystem.ExteriorStairsType)
                    __result = SnapExteriorStairs(out reason);   // stage 7 (BuilderSnapStage7.cs)
                else if (ModularBaseSystem.IsFitting(tag.type, out var kind))
                    __result = SnapFitting(kind, out reason);
                else
                    __result = SnapPanel(tag.type == ModularBaseSystem.DoorType ? PanelKind.Door : tag.type == ModularBaseSystem.DockMembraneType ? PanelKind.DockMembrane : PanelKind.Window, out reason);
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
            PlatformController deck = null;   // stage 6: aimed at a Base Platform's deck (or a railing on one)
            Vector3 deckPoint = Vector3.zero;
            if (Aim(MaxDistance, out var hit))
            {
                var platformPiece = hit.collider.GetComponent<PlatformPiece>();
                if (platformPiece != null && platformPiece.Part == PlatformPart.Deck && platformPiece.Platform != null)
                {
                    deck = platformPiece.Platform;
                    deckPoint = hit.point;
                }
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
                else if (fitting != null && fitting.Module == null && fitting.Platform != null)
                {
                    deck = fitting.Platform;
                    deckPoint = hit.point;
                }
            }
            // stage 6: on a Base Platform's deck, in the aimed cell
            if (anchor == null && deck != null)
                return SnapModuleOnDeck(deck, deckPoint, out reason);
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
                var freeBay = vanilla ? BayInCell(PlacePosition, PlaceRotation) : null;
                if (freeBay != null)
                    return Refuse($"Dock Bay {freeBay.Id} stands there: nothing is built in or over it", out reason);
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
            // stage 7: never on a room with a Roof Hatch (any state); nor where Exterior Stairs come down
            if (up && RoofHatchOf(anchor) != null)
                return Refuse(RoofHatchStackRefusal, out reason);
            if (ExteriorStairsController.InVolume(position + rotation * new Vector3(0f, D.Storey / 2f, 0f), new Vector3(D.Half - 0.01f, D.Storey / 2f + D.GroundLift, D.Half - 0.01f), rotation, null) != null)
                return Refuse("Exterior Stairs come down there: remove them first to build a module in that cell", out reason);
            // stage 5: not in a Dock Bay's volume (its cells, its roof, the storey over it)
            var bay = BayInCell(position, rotation);
            if (bay != null)
                return Refuse($"Dock Bay {bay.Id} stands there: nothing is built in or over it", out reason);
            // no overhangs: beside a module that stands on another, the new one needs a finished module under it too, or
            // (upper-storey decks) a finished Base Platform at that storey to stand on
            if (!up && Upstairs(anchor) && ModuleAt(position - rotation * Vector3.up * D.Storey, true) == null && PlatformSystem.DeckForModuleAt(position) == null)
                return Refuse("Nothing to stand on: build the module under that spot first, or a Base Platform at this storey (no overhangs)", out reason);
            // a module finished around the player must give him a way out
            if (PlayerInCell(position, rotation) && !CellReachesDoor(position, rotation))
                return Refuse(up ? "Move out of the spot first: the module on top would close you in (its floor is solid until a Ladder Hatch is built)"
                    : "Move out of the spot first: the module would close you in with no way to a Bubble Door", out reason);
            if (!up)
            {
                var facing = anchor.Panels[side];
                if (facing != null)
                    return Refuse($"This wall holds a {facing.Name}: remove it first to build a module behind it", out reason);
                if (StairsNeedWall(anchor, side))
                    return Refuse("Stairs stand against this wall: remove them first to build a module behind it", out reason);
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
                if (StairsNeedWall(n, n.SideToward(position)))
                    return Refuse("The module beside that spot has Stairs against the wall facing it", out reason);
            }
            // kit fix pass 3: nor on the steps of a Bubble Door (a module on the ground, the door in any state)
            var stepsOf = DoorWithStepsIn(position, rotation);
            if (stepsOf != null)
                return Refuse($"The steps of Bubble Door {stepsOf.Id} come down there: remove that door first", out reason);
            var obstacles = Obstacles(position, rotation, anchor);
            if (obstacles.Count > 0)
                return Refuse("Something is in the way: " + string.Join(", ", obstacles.Take(3).Select(o => o.name.Replace("(Clone)", ""))), out reason);
            return true;
        }

        // a module above the ground: on another, or flat on an upper-storey deck (what is beside it needs something under it)
        private static bool Upstairs(ModuleController m) => m.Below != null || m.FlatOnDeck;

        // a Dock Bay whose volume a module cell at (position, rotation) would meet
        private static DockBayController BayInCell(Vector3 position, Quaternion rotation) =>
            DockBayController.BayOverlapping(position + rotation * new Vector3(0f, D.Storey / 2f, 0f), new Vector3(D.Half - 0.01f, D.Storey / 2f - 0.01f, D.Half - 0.01f), rotation);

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
                    if (Upstairs(m) && ModuleAt(cell - m.transform.up * D.Storey, true) == null && PlatformSystem.DeckForModuleAt(cell) == null)
                        continue;   // no overhangs (an upper deck there is something to stand on)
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
            var joined = new HashSet<ModuleController>();
            if (anchor != null)
                joined.Add(anchor);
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

        // ---------------------------------------------------------------- dock bay (stage 5)

        // Against the free outer side of a ground-floor module (the aimed one, else the nearest within 8 m of the aim),
        // its back to the wall, with that module behind either of its two cells: the rotate keys pick. Built from
        // outside only (from inside, Builder.TryPlace would parent it to the module).
        private static bool SnapDockBay(out string reason)
        {
            reason = null;
            PlacementTarget = null;
            var player = Player.main;
            if (player != null && player.currentSub != null)
            {
                LastResult = $"dock bay: the player is in '{player.currentSub.name}'";
                return Refuse("Build the Dock Bay from outside, in the water by the habitat's ground-floor wall", out reason);
            }
            ModuleController m = null;
            var point = PlacePosition;
            if (Aim(MaxDistance, out var hit))
            {
                point = hit.point;
                var piece = hit.collider.GetComponentInParent<ShellPiece>();
                var blocker = hit.collider.GetComponent<MembraneBlockerTag>();
                var panel = blocker != null ? blocker.Panel : hit.collider.GetComponentInParent<PanelController>();
                m = piece != null ? piece.Module : panel != null ? panel.Module : hit.collider.GetComponentInParent<ModuleController>();
            }
            if (m == null)
            {
                float best = 8f;
                foreach (var o in ModuleController.All)
                {
                    if (o == null || Upstairs(o))
                        continue;
                    float d = new Vector2(o.transform.position.x - point.x, o.transform.position.z - point.z).magnitude;
                    if (d < best && Mathf.Abs(o.transform.position.y - point.y) < D.Storey)
                    {
                        best = d;
                        m = o;
                    }
                }
            }
            if (m == null)
            {
                LastResult = "dock bay: no module near the aim";
                return Refuse("Aim at the ground-floor outer wall of a Habitat Module: the Dock Bay stands against it", out reason);
            }
            if (Upstairs(m))
            {
                LastResult = $"dock bay: module {m.Id} stands on another or on an upper-storey deck";
                return Refuse("The Dock Bay goes against the ground floor: aim at a module standing on the sea floor", out reason);
            }
            var places = DockBayController.Candidates(m, point);
            if (places.Count == 0)
            {
                LastResult = $"dock bay: module {m.Id} has no free outer side";
                return Refuse($"Module {m.Id} has no free outer wall for a Dock Bay", out reason);
            }
            int pick = RotateInput() % places.Count;
            var place = places[pick];
            PlacePosition = place.Position;
            PlaceRotation = place.Rotation;
            LastResult = $"dock bay: against module {m.Id} side {place.Side}, the module behind its cell {place.Cell} (place {pick + 1} of {places.Count})";
            string why = DockBayController.WhyNotHere(place.Position, place.Rotation, null, out var backs);
            if (why != null)
                return Refuse(why, out reason);
            // stage 7: Exterior Stairs in the bay's volume
            DockBayController.Volume(place.Position, place.Rotation, out var bayCentre, out var bayHalf);
            if (ExteriorStairsController.InVolume(bayCentre, bayHalf, place.Rotation, null) != null)
                return Refuse("Exterior Stairs come down where the bay would stand: remove them first", out reason);
            // the game's space check at the snapped place, less the player, the back modules (and their panels) and
            // a vehicle's player
            var found = new List<GameObject>();
            var bounds = _bounds.GetValue(null) as List<OrientedBounds>;
            if (bounds != null && bounds.Count > 0)
                Builder.CheckSpace(place.Position, place.Rotation, bounds, LayerMaskValue, null, found);
            found.RemoveAll(go => go == null || go.GetComponentInParent<Player>() != null || backs.Contains(ModuleOf(go)));
            if (found.Count > 0)
                return Refuse("Something is in the way: " + string.Join(", ", found.Take(3).Select(o =>
                {
                    var v = o.GetComponentInParent<Vehicle>();
                    return v != null ? $"the {v.GetName()}" : o.name.Replace("(Clone)", "");
                })), out reason);
            return true;
        }

        // ---------------------------------------------------------------- window and door

        private static bool SnapPanel(PanelKind kind, out string reason)
        {
            reason = null;
            PlacementTarget = null;
            string what = kind == PanelKind.Door ? "Bubble Door" : kind == PanelKind.DockMembrane ? "Dock Membrane" : "Module Window";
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
            // Stairs stand against this wall (either storey): a door would open onto the flights or the well
            if ((kind == PanelKind.Door || kind == PanelKind.DockMembrane) && StairsAgainst(m, s))
                return Refuse($"Stairs stand against this wall: a {what} cannot go there", out reason);
            // kit fix pass after delivery 2: the stairs' outer lining covers the lower storey's wall they stand against
            // (to the upper floor's level); the upper storey's wall stays free for a window
            if (kind == PanelKind.Window && StairsLayout.Lined && StairsAgainst(m, s, true, false))
                return Refuse("The Stairs' lining covers this wall: a Module Window here would look onto it. Put it on another wall or upstairs", out reason);
            // stage 5: the Dock Membrane is the way between a ground-floor room and a Dock Bay; the bay's wall takes no
            // Bubble Door (its steps would come down in the slot)
            bool facesBay = DockBayController.FacingBay(m, s, out var bay, out int bayCell);
            if (kind == PanelKind.DockMembrane)
            {
                if (Upstairs(m))
                    return Refuse("The Dock Membrane goes on a ground-floor wall, into a Dock Bay", out reason);
                if (!facesBay)
                    return Refuse("Build a Dock Bay against this wall first: the Dock Membrane opens into it", out reason);
                LastResult += $"; into Dock Bay {bay.Id} cell {bayCell}";
            }
            else if (kind == PanelKind.Door && facesBay)
                return Refuse($"This wall faces Dock Bay {bay.Id}: build a Dock Membrane here instead", out reason);
            // kit fix pass 3: a door of a module on the ground gets steps down to the sea floor, 1.7 m out of the cell
            // (stage 6: on a Base Platform, only where the cell in front is a deck at that height or ground within reach)
            if (kind == PanelKind.Door && m.StepsDownOn(s))
            {
                string blocked = StepsBlocked(m, s, true);
                if (blocked != null)
                {
                    LastResult += $"; the steps would meet {blocked}";
                    return Refuse($"In the way of this door's steps down to the ground: {blocked}. Move it, or put the door on another wall", out reason);
                }
            }
            return true;
        }

        // What stands where the steps of a Bubble Door on side s of m would go (PanelPrefab.StepsVolume), or null: a
        // module in any state (one being built included), the steps of another door (of a module on the ground, any
        // state: an unfinished one gets its steps when finished), or anything else built there (a vanilla base piece,
        // a piece built outside), or a vehicle. Never the terrain (the steps end on it), the player, creatures or m's own
        // parts. Also run by PanelController.KeepSteps before it makes the steps (review fix F4). placing: the builder's
        // check of a new door, which also refuses a Base Platform's deck at another height than the module's floor (a
        // door built before that rule keeps its steps: KeepSteps does not look at decks)
        internal static string StepsBlocked(ModuleController m, int s, bool placing = false)
        {
            PanelPrefab.StepsVolume(out var c, out var h);
            var rotation = m.transform.rotation * D.SideRotation(s);
            var centre = m.transform.position + rotation * c;
            var half = h - new Vector3(0.01f, 0.01f, 0.01f);
            var cellHalf = new Vector3(D.Half, D.Storey / 2f, D.Half);
            // F3: against module cells, the room from the module origin up (the foot's 0.15 m into the ground is not
            // a module's business)
            PanelPrefab.StepsVolumeOverOrigin(out var cm, out var hm);
            var centreM = m.transform.position + rotation * cm;
            var halfM = hm - new Vector3(0.01f, 0.01f, 0.01f);
            foreach (var o in ModuleController.All)
            {
                if (o == null || o == m)
                    continue;
                if (UprightBoxesOverlap(centreM, halfM, rotation, o.transform.TransformPoint(new Vector3(0f, D.Storey / 2f, 0f)), cellHalf, o.transform.rotation))
                    return o.IsFinished ? $"module {o.Id}" : $"module {o.Id} (being built)";
            }
            foreach (var p in PanelController.All)
            {
                if (p == null || p.Kind != PanelKind.Door || p.Module == null || (p.Module == m && p.Side == s) || !p.Module.StepsDownOn(p.Side))
                    continue;
                var pr = p.Module.transform.rotation * D.SideRotation(p.Side);
                if (UprightBoxesOverlap(centre, half, rotation, p.Module.transform.position + pr * c, h, pr))
                    return $"the steps of Bubble Door {p.Id}";
            }
            // the physics check starts 12 cm over the ground the steps end on (a foundation the module stands on)
            float lift = 0.12f;
            var physCentre = centre + rotation * new Vector3(0f, lift / 2f, 0f);
            var physHalf = new Vector3(half.x, half.y - lift / 2f, half.z);
            foreach (var col in Physics.OverlapBox(physCentre, physHalf, rotation, LayerMaskValue, QueryTriggerInteraction.Ignore))
            {
                if (col == null || col.GetComponentInParent<Player>() != null || col.GetComponentInParent<DoorStepsTag>() != null)
                    continue;
                // upper-storey decks: the deck the steps come down onto lies at the door's module origin, inside this
                // box (their bottom tread under it). Only a deck at the door module's level (its module lift under the
                // origin) is the steps' landing; a deck at any other height is in their way (review of f612295: a
                // ground deck 0.46 m over a room's floor took the steps through its slab)
                // (the shell is not under the Constructable, so it is named here, not below)
                var deckPiece = col.GetComponent<PlatformPiece>();
                if (deckPiece != null && deckPiece.Platform != null)
                {
                    if (!placing || (deckPiece.Part == PlatformPart.Deck && Mathf.Abs(deckPiece.Platform.DeckTop + deckPiece.Platform.ModuleLift - m.transform.position.y) < 0.05f))
                        continue;
                    return $"Base Platform {deckPiece.Platform.Id} (its deck is not at this module's floor)";
                }
                if (ModuleOf(col.gameObject) == m)
                    continue;
                // F4: a vehicle parked there (the steps would be made into it)
                var vehicle = col.GetComponentInParent<Vehicle>();
                if (vehicle != null)
                    return $"the {vehicle.GetName()}";
                var built = col.GetComponentInParent<Constructable>();
                var vanilla = built == null ? col.GetComponentInParent<Base>() : null;
                if (built == null && vanilla == null)
                    continue;
                return $"'{(built != null ? built.name : vanilla.name).Replace("(Clone)", "")}'";
            }
            return null;
        }

        // a Bubble Door (of a module on the ground, any state) whose steps reach into a module cell at (position, rotation)
        private static PanelController DoorWithStepsIn(Vector3 position, Quaternion rotation)
        {
            PanelPrefab.StepsVolumeOverOrigin(out var c, out var h);   // F3: a module cell meets the steps from the door's module origin up
            var cellCentre = position + rotation * new Vector3(0f, D.Storey / 2f, 0f);
            var cellHalf = new Vector3(D.Half, D.Storey / 2f, D.Half);
            foreach (var p in PanelController.All)
            {
                if (p == null || p.Kind != PanelKind.Door || p.Module == null || !p.Module.StepsDownOn(p.Side))
                    continue;
                var pr = p.Module.transform.rotation * D.SideRotation(p.Side);
                if (UprightBoxesOverlap(cellCentre, cellHalf - new Vector3(0.01f, 0.01f, 0.01f), rotation, p.Module.transform.position + pr * c, h, pr))
                    return p;
            }
            return null;
        }

        // two boxes standing upright (turned about the vertical only: modules and panels are forceUpright), centre
        // and half extents each: separating axes on the ground plane, then the heights
        internal static bool UprightBoxesOverlap(Vector3 ca, Vector3 ha, Quaternion ra, Vector3 cb, Vector3 hb, Quaternion rb)
        {
            if (Mathf.Abs(ca.y - cb.y) >= ha.y + hb.y)
                return false;
            Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z).normalized;
            Vector3 ax = Flat(ra * Vector3.right), az = Flat(ra * Vector3.forward), bx = Flat(rb * Vector3.right), bz = Flat(rb * Vector3.forward);
            var d = cb - ca;
            d.y = 0f;
            foreach (var axis in new[] { ax, az, bx, bz })
            {
                float pa = ha.x * Mathf.Abs(Vector3.Dot(ax, axis)) + ha.z * Mathf.Abs(Vector3.Dot(az, axis));
                float pb = hb.x * Mathf.Abs(Vector3.Dot(bx, axis)) + hb.z * Mathf.Abs(Vector3.Dot(bz, axis));
                if (Mathf.Abs(Vector3.Dot(d, axis)) >= pa + pb)
                    return false;
            }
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
            // stage 6: a Railing aimed at a Base Platform's deck from outside stands on the deck (BuilderSnapPlatform.cs)
            if (kind == FittingKind.Railing && aimed && (m == null || !m.IsFinished) && HabitatSystem.PlayerModule == null)
            {
                var deck = DeckForRailing(hit);
                if (deck != null)
                    return SnapPlatformRailing(deck, point, out reason);
            }
            // stage 7: the Roof Hatch, aimed at a roof or a ceiling (BuilderSnapStage7.cs)
            if (kind == FittingKind.RoofHatch)
                return SnapRoofHatch(aimed, hit, out reason);
            // a railing anywhere else: its ghost as the prefab draws it (a deck's snap moves and stretches it)
            if (kind == FittingKind.Railing && Builder.GetGhostModel() != null)
                FittingController.PoseRailing(Builder.GetGhostModel().transform, Vector3.zero, D.Half);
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
                case FittingKind.Stairs:
                    return SnapStairs(m, piece, point, out reason);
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
                case FittingKind.Railing: return "Railing";
                case FittingKind.Stairs: return "Stairs";
                case FittingKind.RoofHatch: return "Roof Hatch";
                default: return "Open Floor";
            }
        }

        private static string AimHint(FittingKind kind)
        {
            switch (kind)
            {
                case FittingKind.Arch: return "Aim at the floor or the ceiling where two joined modules meet";
                case FittingKind.Ladder: return "Aim at the floor of a module stacked on another, or at the ceiling of the one below";
                case FittingKind.OpenFloor: return "Aim at the quarter of the floor of a module stacked on another, or at the ceiling of the one below";
                case FittingKind.Stairs: return "Aim at the half of the floor where the stairs go, in a module with another stacked on it";
                case FittingKind.Railing: return "Aim at the floor of a habitat module where the railing goes";
                case FittingKind.RoofHatch: return "Aim at the roof of a Habitat Module from outside, or at its ceiling from inside";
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
            // a lower storey's side Stairs stand against may be open to the next module now (their lining closes it):
            // an arch there would end at the lining
            if (StairsAgainst(m, s) || StairsAgainst(n, t))
                return "Stairs stand against this side: their lining closes it, so an arch here would lead nowhere";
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
            // stage 4: a Ladder Hatch has the floor to itself; Open Floors and Stairs share it quarter by quarter
            var hatch = LadderIn(upper);
            if (hatch != null)
            {
                LastResult = $"{what}: upper module {upper.Id} already has a Ladder Hatch ({hatch.Id}, {(hatch.IsFinished ? "finished" : "unfinished")})";
                return Refuse(kind == FittingKind.Ladder ? "This floor already has a Ladder Hatch" : $"This floor has a Ladder Hatch: an {what} cannot share it (remove the hatch first)", out reason);
            }
            var opening = kind == FittingKind.Ladder ? OpeningIn(upper) : null;
            if (opening != null)
            {
                LastResult = $"{what}: upper module {upper.Id} has {opening.Name} {opening.Id} ({(opening.IsFinished ? "finished" : "unfinished")})";
                return Refuse($"This floor has {(opening.Kind == FittingKind.Stairs ? "Stairs" : "an Open Floor")}: a Ladder Hatch cannot share it (remove {(opening.Kind == FittingKind.Stairs ? "them" : "it")} first)", out reason);
            }
            if (kind == FittingKind.Ladder)
            {
                // the ladder's edge: the builder's rotate keys (the game's own quarter-turn count for rotatable base
                // pieces, Builder.UpdateRotation, read once a frame), kept by the game while the same piece is built again
                int edge = RotateInput();
                // the quadrant aimed at, or, when it cannot take the opening, the next nearest one that can
                var quadrants = new List<int> { 0, 1, 2, 3 };
                quadrants.Sort((a, b) => QuadrantDistance(local, a).CompareTo(QuadrantDistance(local, b)));
                string first = null;
                int pick = -1;
                foreach (int qi in quadrants)
                {
                    string why = LadderProblem(upper, lower, qi, edge) ?? StairsStandOn(upper, qi);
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
                    FittingController.ShowEdge(ghost.transform, edge, q);
                LastResult = $"ladder: upper module {upper.Id} quadrant {q} edge {edge}" + (pick >= 0 && pick != quadrants[0] ? $" (aimed at {quadrants[0]}: {first})" : "");
                if (pick < 0)
                    return Refuse(first + " (no other quarter of this floor can take the opening either)", out reason);
            }
            else
            {
                // stage 4: the quarter aimed at, or, when it cannot be opened, the next nearest one that can
                if (upper.FloorFittings.Any(f => f != null && f.Kind == FittingKind.OpenFloor && f.Side < 0))
                {
                    LastResult = $"open floor: upper module {upper.Id} has a whole Open Floor (saved before stage 4)";
                    return Refuse("This floor is open already", out reason);
                }
                var quadrants = new List<int> { 0, 1, 2, 3 };
                quadrants.Sort((a, b) => QuadrantDistance(local, a).CompareTo(QuadrantDistance(local, b)));
                string first = null;
                int pick = -1;
                foreach (int qi in quadrants)
                {
                    string why = QuarterProblem(upper, qi);
                    if (why == null)
                    {
                        pick = qi;
                        break;
                    }
                    if (first == null)
                        first = why;
                }
                int q = pick >= 0 ? pick : quadrants[0];
                PlacePosition = upper.transform.TransformPoint(D.HatchCentre(q));
                PlaceRotation = upper.transform.rotation * D.SideRotation(q);
                LastResult = $"open floor: upper module {upper.Id} quarter {q}" + (pick >= 0 && pick != quadrants[0] ? $" (aimed at {quadrants[0]}: {first})" : "");
                if (pick < 0)
                    return Refuse(first + " (and no other quarter of this floor can be opened)", out reason);
            }
            if (lower == null || !lower.IsFinished)
                return Refuse("Finish the module below first", out reason);
            reason = null;
            return true;
        }

        // L1: the Ladder Hatch of upper's floor, any state. HabitatSystem fills FloorFitting and FloorFittings on its
        // next Recompute only, so the fittings themselves are asked too (Resolve sets Module when a piece is placed).
        private static FittingController LadderIn(ModuleController upper)
        {
            if (upper.FloorFitting != null)
                return upper.FloorFitting;
            foreach (var f in FittingController.All)
                if (f != null && f.Kind == FittingKind.Ladder && f.Module == upper)
                    return f;
            return null;
        }

        // L1: an Open Floor or Stairs in upper's floor, any state
        private static FittingController OpeningIn(ModuleController upper)
        {
            foreach (var f in upper.FloorFittings)
                if (f != null && f.Kind != FittingKind.Ladder)
                    return f;
            foreach (var f in FittingController.All)
                if (f != null && (f.Kind == FittingKind.OpenFloor || f.Kind == FittingKind.Stairs) && f.Module == upper)
                    return f;
            return null;
        }

        private static float QuadrantDistance(Vector3 local, int q)
        {
            var c = D.HatchCentre(q);
            return new Vector2(local.x - c.x, local.z - c.z).sqrMagnitude;
        }

        // ---------------------------------------------------------------- stage 4: quarters, stairs, railings

        // the quarter q of "upper" (module space) holds this module-space point (with a margin round it)
        private static bool InQuarter(Vector3 local, int q, float margin)
        {
            var c = D.HatchCentre(q);
            return Mathf.Abs(local.x - c.x) < D.HatchOffset + margin && Mathf.Abs(local.z - c.z) < D.HatchOffset + margin;
        }

        // the floor on the two sides of a segment piece (or of a segment of module m), as two world points 0.6 m off
        // the segment's middle, just over the floor
        private static void SegmentSides(Vector3 nodeWorld, Vector3 farWorld, Vector3 up, out Vector3 a, out Vector3 b)
        {
            var mid = (nodeWorld + farWorld) / 2f + up * (D.FloorTop + 0.05f);
            var across = Vector3.Cross(up, (farWorld - nodeWorld).normalized) * 0.6f;
            a = mid + across;
            b = mid - across;
        }

        // why quarter q of upper cannot be opened by an Open Floor, or null
        private static string QuarterProblem(ModuleController upper, int q)
        {
            if (upper.FloorFittings.Any(f => f != null && System.Array.IndexOf(f.OpenQuarters, q) >= 0))
                return "This quarter is open already";
            string stairs = StairsStandOn(upper, q);
            if (stairs != null)
                return stairs;
            // fix pass B4: Stairs in this floor: the other half's two quarters border their half line, where the top
            // landing is left sideways and the upstairs guard stands: both stay closed
            foreach (var f in FittingController.All)
                if (f != null && f.Kind == FittingKind.Stairs && f.Module == upper && f.Side >= 0 && System.Array.IndexOf(D.HalfQuadrants((f.Side + 2) % 4), q) >= 0)
                    return "The Stairs' top landing and upstairs guard stand on this quarter's edge: it stays closed";
            // fix pass B12: the room below must not become a room the player can only drop into
            var below = upper.Below;
            bool downstairs = below != null && HabitatSystem.PlayerModule == below;   // fix pass 2: the module directly below
            if (below != null && below.IsFinished && !downstairs && !HabitatSystem.ReachesDoor(below))
                return "The room below has no way out but this opening: build a Ladder Hatch or Stairs down to it first (or open it from below)";
            foreach (var f in upper.Dividers)
            {
                if (f == null)
                    continue;
                SegmentSides(f.NodeWorld, f.FarWorld, upper.transform.up, out var a, out var b);
                bool onA = upper.Contains(a, 0f) && InQuarter(upper.LocalOf(a), q, -0.1f);
                bool onB = upper.Contains(b, 0f) && InQuarter(upper.LocalOf(b), q, -0.1f);
                if (!onA && !onB)
                    continue;
                if (f.Kind != FittingKind.Railing)
                    return $"An {f.Name} stands on this quarter's edge: remove it first";
                if (FloorOpenOrClaimed(onA ? b : a))
                    return "A railing stands on this quarter's edge with no floor on its other side: remove it first";
            }
            foreach (var p in upper.Pieces())
            {
                if (p.GetComponent<FittingController>() != null || p.GetComponent<PanelController>() != null)
                    continue;
                var pl = upper.LocalOf(p.position);
                if (pl.y < 0.8f && InQuarter(pl, q, 0.1f))
                    return $"'{p.name.Replace("(Clone)", "")}' stands on this quarter: move it first";
            }
            var player = Player.main;
            if (player != null)
            {
                var pl = upper.LocalOf(player.transform.position);
                if (InQuarter(pl, q, 0.3f) && pl.y > -0.6f && pl.y < 2.0f)
                    return "Step off this quarter first (build it from the storey below)";
            }
            return null;
        }

        // Stairs (stage 4): from the module aimed into (its floor, ceiling or anything in it) up to the one stacked on
        // it, or from the upper module's floor aimed at from above. Half h from the aim (the half nearest the aim point,
        // or the next nearest that can take them), the direction from the rotate keys: 4 x 2 = 8 placements.
        private static bool SnapStairs(ModuleController m, ShellPiece piece, Vector3 point, out string reason)
        {
            ModuleController upper;
            if (piece != null && piece.Kind == ShellKind.Floor && m.Below != null)
                upper = m;   // the floor, aimed at from above: the stairs come up through it
            else
                upper = m.Above != null ? m.Above : m.Below != null ? m : null;
            if (upper == null || upper.Below == null)
            {
                LastResult = $"stairs: module {m.Id}, no stacked pair";
                return Refuse("Stairs go from a module up to the one stacked on it: this module has none above or below", out reason);
            }
            var lower = upper.Below;
            int turn = RotateInput();
            var local = upper.LocalOf(point);
            var halves = new List<int> { 0, 1, 2, 3 };
            halves.Sort((a, b) => -Vector3.Dot(local, D.SideDir[a]).CompareTo(Vector3.Dot(local, D.SideDir[b])));
            PlacementTarget = upper.gameObject;
            string first = null;
            int pick = -1, pickDir = -1;
            foreach (int h in halves)
            {
                int dir = turn % 2 == 0 ? (h + 1) % 4 : (h + 3) % 4;
                string why = StairsProblem(upper, lower, h, dir);
                if (why == null)
                {
                    pick = h;
                    pickDir = dir;
                    break;
                }
                if (first == null)
                    first = why;
            }
            int half = pick >= 0 ? pick : halves[0];
            int climb = pick >= 0 ? pickDir : (turn % 2 == 0 ? (half + 1) % 4 : (half + 3) % 4);
            var relative = Quaternion.LookRotation(D.SideDir[climb]);
            PlacePosition = upper.transform.TransformPoint(D.SideDir[half] * D.HalfCentre);
            PlaceRotation = upper.transform.rotation * relative;
            var ghost = Builder.GetGhostModel();
            if (ghost != null)
                FittingController.ShowStairs(ghost.transform, FittingController.StairsMirror(relative, half));
            LastResult = $"stairs: upper module {upper.Id} half {half} climbing towards side {climb}" + (pick >= 0 && pick != halves[0] ? $" (aimed at {halves[0]}: {first})" : "");
            // L1 (stage 4c log): a Ladder Hatch has the floor to itself, in any state; this check was missing here, so
            // Stairs could be built into a floor with a finished hatch
            var hatch = LadderIn(upper);
            if (hatch != null)
            {
                LastResult += $"; the floor has Ladder Hatch {hatch.Id} ({(hatch.IsFinished ? "finished" : "unfinished")})";
                return Refuse("This floor has a Ladder Hatch: Stairs cannot share it (remove the hatch first)", out reason);
            }
            if (pick < 0)
                return Refuse(first + " (and no other half of this floor can take them)", out reason);
            if (!lower.IsFinished)
                return Refuse("Finish the module below first", out reason);
            if (!upper.IsFinished)
                return Refuse("Finish the module above first", out reason);
            reason = null;
            return true;
        }

        // Stage 4 fix pass B5: a module (any state) at this cell would open a wall of a neighbour that Stairs stand
        // against (the neighbour beside it on the same storey; Neighbour[] links finished modules only)
        internal static bool StairsBehindWalls(ModuleController m)
        {
            foreach (var n in ModuleController.All)
            {
                if (n == null || n == m)
                    continue;
                var local = n.LocalOf(m.transform.position);
                if (Mathf.Abs(local.y) > 0.5f || Mathf.Abs(new Vector2(local.x, local.z).magnitude - D.Cell) > 0.5f)
                    continue;
                if (Mathf.Abs(local.x) > 0.5f && Mathf.Abs(local.z) > 0.5f)
                    continue;   // diagonal
                if (StairsNeedWall(n, n.SideToward(m.transform.position)))
                    return true;
            }
            return false;
        }

        // why half h of upper cannot take Stairs climbing towards side "climb" (upper's frame), or null
        private static string StairsProblem(ModuleController upper, ModuleController lower, int h, int climb)
        {
            foreach (int q in D.HalfQuadrants(h))
                if (upper.FloorFittings.Any(f => f != null && System.Array.IndexOf(f.OpenQuarters, q) >= 0))
                    return "Part of this half of the floor is open already: remove that Open Floor or Stairs first";
            // fix pass B4: the other half's quarters border the half line (the top landing's way off, the guard)
            foreach (int q in D.HalfQuadrants((h + 2) % 4))
                if (upper.FloorFittings.Any(f => f != null && System.Array.IndexOf(f.OpenQuarters, q) >= 0))
                    return "The floor beside this half is open: the stairs' top landing would lead into it. Close that Open Floor first";
            string hole = HoleUnder(upper, lower, h);
            if (hole != null)
                return hole;
            // the walls the stairs stand against, in both storeys: the outer side (flight B runs along it) and the far
            // end (the half landing): walled, no Bubble Door (the flights would block it, upstairs it would open onto
            // the well). Kit fix pass after delivery 2: with the stairs' own lining (StairsLayout.Lined) the lower
            // storey's FAR END may be open to the next module, or have one being built behind it: the end lining closes
            // the spaces under the flights from the lower floor to the upper floor's level, and covers only the stairs'
            // half of that side (the other half stays a way through). Still no Arch there (it would end at the lining),
            // no doorway, and no window (the lining covers it). Review fix R2: the OUTER side stays a wall in both
            // storeys (the lining runs it post to post: an open side there could be passed by no one), and the upper
            // storey keeps both walls (the well has no guard along them). A window on the lower outer wall is refused
            // too (the lining covers it).
            bool lined = StairsLayout.Lined;
            foreach (var x in new[] { upper, lower })
                foreach (int s in new[] { h, climb })
                {
                    int side = x.SideToward(upper.transform.TransformPoint(D.SideDir[s] * D.Half));
                    if (lined && x == lower && s == h && x.Panels[side] != null && !x.Panels[side].IsDoorway)
                        return $"A {x.Panels[side].Name} is on the wall the stairs would stand against: their lining would cover it";
                    if (lined && x == lower && s == climb)
                    {
                        if (x.Sides[side] == SideState.Arch || x.ArchOn[side] != null)
                            return "A Module Arch is on a side the stairs would stand against: their lining would close it";
                        if (x.Panels[side] != null)
                            return $"A {x.Panels[side].Name} is on the wall the stairs would stand against" +
                                (x.Panels[side].IsDoorway ? "" : ": their lining would cover it");
                        continue;
                    }
                    if (x.Sides[side] == SideState.Open || x.Sides[side] == SideState.Arch || x.Neighbour[side] != null)
                        return "Stairs stand against walls: the wall behind them is open to the next module here";
                    if (x.Panels[side] != null && x.Panels[side].IsDoorway)
                        return $"A {x.Panels[side].Name} is on the wall the stairs would stand against";
                    // fix pass B5: Neighbour[] links finished modules only; a module being built there opens the wall
                    // when it is finished
                    var behind = x.CellOrigin(side);
                    if (ModuleController.All.Any(o => o != null && o != x && (o.transform.position - behind).sqrMagnitude < 1f))
                        return "A module stands (or is being built) behind the wall the stairs would stand against";
                }
            // inner walls and railings in the half or on its inner edge, either storey
            foreach (var x in new[] { upper, lower })
                foreach (var f in x.Dividers)
                {
                    if (f == null)
                        continue;
                    var mid = upper.LocalOf((f.NodeWorld + f.FarWorld) / 2f);
                    float across = Vector3.Dot(mid, D.SideDir[h]), along = Vector3.Dot(mid, D.SideDir[(h + 1) % 4]);
                    if (across > -0.05f && across < D.Half - 0.05f && Mathf.Abs(along) < D.Half - 0.05f)
                        return $"{(f.Kind == FittingKind.Railing ? "A" : "An")} {f.Name} stands where the stairs go: remove it first";
                }
            // the room below: nothing built in the half, and not the player
            var frame = upper.transform.rotation * Quaternion.LookRotation(D.SideDir[(h + 1) % 4]);
            float low = D.FloorTop - D.Storey + 0.05f, high = -0.35f;
            var centre = upper.transform.TransformPoint(D.SideDir[h] * D.HalfCentre + Vector3.up * ((low + high) / 2f));
            var extent = new Vector3(D.HalfCentre - 0.02f, (high - low) / 2f, D.WallInner - 0.02f);
            string under = InTheWay(Physics.OverlapBox(centre, extent, frame, ~0, QueryTriggerInteraction.Ignore), false);
            if (under == null && PlayerInBox(centre, extent, frame))
                under = "you";
            if (under != null)
                return under == "you" ? "Step out of this half of the room: the stairs go where you stand" : $"{under} stands where the stairs go: move it first";
            // the floor above: nothing standing on the half, and not the player
            foreach (int q in D.HalfQuadrants(h))
            {
                foreach (var p in upper.Pieces())
                {
                    if (p.GetComponent<FittingController>() != null || p.GetComponent<PanelController>() != null)
                        continue;
                    var pl = upper.LocalOf(p.position);
                    if (pl.y < 0.8f && pl.y > -0.5f && InQuarter(pl, q, 0.1f))
                        return $"'{p.name.Replace("(Clone)", "")}' stands on the floor where the stairs come up: move it first";
                }
                var player = Player.main;
                if (player != null)
                {
                    var pl = upper.LocalOf(player.transform.position);
                    if (InQuarter(pl, q, 0.3f) && pl.y > -0.6f && pl.y < 2.0f)
                        return "Step off this half of the floor first (build the stairs from the storey below)";
                }
            }
            return null;
        }

        // Stairs of the storey above stand on quarter q of module m's floor (their foot and their flights): why it cannot
        // be opened, or null
        private static string StairsStandOn(ModuleController m, int q)
        {
            var centre = m.transform.TransformPoint(D.HatchCentre(q));
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Kind != FittingKind.Stairs || f.Module == null || f.Side < 0 || f.Module.Below != m)
                    continue;
                int above = D.QuadrantOf(f.Module.LocalOf(centre));
                if (System.Array.IndexOf(f.OpenQuarters, above) >= 0)
                    return "Stairs stand on this part of the floor: remove them first";
            }
            return null;
        }

        // the lower floor under half h of upper has an opening (a Ladder Hatch or an Open Floor quarter of its own)
        private static string HoleUnder(ModuleController upper, ModuleController lower, int h)
        {
            foreach (int q in D.HalfQuadrants(h))
            {
                int lq = D.QuadrantOf(lower.LocalOf(upper.transform.TransformPoint(D.HatchCentre(q))));
                foreach (var f in lower.FloorFittings)
                    if (f != null && (System.Array.IndexOf(f.OpenQuarters, lq) >= 0 || (f.Kind == FittingKind.Ladder && f.Side == lq)))
                        return $"The floor under this half has a {f.Name} opening: the stairs need a solid floor to stand on";
                if (lower.FloorFitting != null && lower.FloorFitting.Side == lq)
                    return "The floor under this half has a Ladder Hatch opening: the stairs need a solid floor to stand on";
            }
            return null;
        }

        // Fix pass B7: the floor at this world point (just over a floor) is open, or will be: every quarter claimed by an
        // Open Floor or Stairs in any state (a ghost being built, a finished one, one on a module left floating) counts,
        // besides the finished slab state HabitatSystem keeps
        private static bool FloorOpenOrClaimed(Vector3 world)
        {
            if (HabitatSystem.FloorOpenAt(world))
                return true;
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Module == null || (f.Kind != FittingKind.OpenFloor && f.Kind != FittingKind.Stairs))
                    continue;
                var local = f.Module.LocalOf(world);
                if (Mathf.Abs(local.x) >= D.Half || Mathf.Abs(local.z) >= D.Half || local.y < -0.5f || local.y > 1.5f)
                    continue;
                if (System.Array.IndexOf(f.OpenQuarters, D.QuadrantOf(local)) >= 0)
                    return true;
            }
            return false;
        }

        // a segment whose middle is this world point lies in a Stairs' half or on its inner edge (either storey)
        private static bool StairsOnSegment(Vector3 midWorld) => HabitatSystem.StairsAt(midWorld, 0.05f) != null;

        // Stairs stand against side s of module m (their outer wall or far end, in either storey): that wall must stay
        // a wall, without a Bubble Door. "lower" / "upper": count m as the stairs' lower / upper module.
        // "outer" / "far": count the stairs' outer side (their half's side) / their far end (the climbing side).
        internal static bool StairsAgainst(ModuleController m, int s, bool lower = true, bool upper = true, bool outer = true, bool far = true)
        {
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Kind != FittingKind.Stairs || f.Module == null || f.Side < 0 || f.StairsDir < 0)
                    continue;
                if (!(upper && f.Module == m) && !(lower && f.Module.Below == m))
                    continue;
                if (outer && m.SideToward(f.Module.transform.TransformPoint(D.SideDir[f.Side] * D.Half)) == s)
                    return true;
                if (far && m.SideToward(f.Module.transform.TransformPoint(D.SideDir[f.StairsDir] * D.Half)) == s)
                    return true;
            }
            return false;
        }

        // Stairs need side s of module m to stay a closed wall (no module may be built behind it, which would open it):
        // the outer side in both storeys (review fix R2: the lining runs its whole length, post to post, so an open
        // outer side would be a shared side nobody can pass), and the far end in the upper storey (the well has no
        // guard there); the lower storey's far end only while the stairs have no lining (StairsLayout.Lined: with it,
        // the end lining closes the spaces under the flights, and the other half of that side stays open)
        internal static bool StairsNeedWall(ModuleController m, int s) =>
            StairsAgainst(m, s, true, true, true, false) || StairsAgainst(m, s, !StairsLayout.Lined, true, false, true);

        // Review fix R2: the stairs close shared side s of module m for walking: the lower storey's outer side, when it
        // is open (the lining or the closure colliders run its whole length); HabitatSystem.ReachesDoor never passes it
        internal static bool StairsCloseSide(ModuleController m, int s) => StairsAgainst(m, s, true, false, true, false);

        // the stairs' lower-storey outer side and far end: open to the next module (open, an Arch, or a neighbour)?
        internal static void StairsLowerSidesOpen(FittingController f, out bool outer, out bool far)
        {
            outer = far = false;
            var lower = f != null && f.Module != null ? f.Module.Below : null;
            if (lower == null || f.Side < 0 || f.StairsDir < 0)
                return;
            bool Open(int t)
            {
                int side = lower.SideToward(f.Module.transform.TransformPoint(D.SideDir[t] * D.Half));
                return lower.Sides[side] == SideState.Open || lower.Sides[side] == SideState.Arch || lower.Neighbour[side] != null;
            }
            outer = Open(f.Side);
            far = Open(f.StairsDir);
        }

        private static int _edgeFrame = -1;
        private static GameObject _edgeHintGhost;

        // the rotate keys' quarter-turn count (CycleNext / CyclePrev: the mouse wheel by default), once a frame; the
        // game's rotate hint shown once per ghost (the Ladder Hatch's edge, the Stairs' direction)
        private static int RotateInput()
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
                if (f == null || !f.IsSegment)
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
            if (kind != FittingKind.Railing && m.FloorState == SlabState.Open)
                return Refuse($"This module's floor is open: there is nothing for an {what} to stand on", out reason);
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
                    return $"This side holds a Module Arch: no {what} on it";
                if (n == null)
                    return $"There is no module beside: no {what} on this side";
            }
            else
            {
                int s = sg0.Far;
                if (m.Sides[s] == SideState.Window || m.Sides[s] == SideState.Door || m.Panels[s] != null)
                    return $"An inner wall cannot end in the middle of a {(m.Panels[s] != null ? m.Panels[s].Name : "window or door")}";
                if (m.Sides[s] == SideState.Arch || m.ArchOn[s] != null)
                    return $"An {what} cannot end in the middle of a Module Arch";
            }
            // the floor on its two sides (stage 4: quarter Open Floors, the stairs' well): a wall needs floor on both,
            // a railing on at least one; and nothing where Stairs stand (their own guard is on their inner edge)
            var nodeWorld = m.transform.TransformPoint(sg0.Node);
            var dirWorld = m.transform.TransformDirection(D.SideDir[sg0.Dir]);
            var farWorld = nodeWorld + dirWorld * D.Half;
            if (StairsOnSegment((nodeWorld + farWorld) / 2f))
                return kind == FittingKind.Railing ? "The Stairs have their own guard here" : $"Stairs stand here: no {what} on this line";
            SegmentSides(nodeWorld, farWorld, m.transform.up, out var sideA, out var sideB);
            bool openA = FloorOpenOrClaimed(sideA), openB = FloorOpenOrClaimed(sideB);
            if (kind == FittingKind.Railing)
            {
                if (openA && openB)
                    return "The floor is open on both sides here: there is nothing for the Railing to stand on";
            }
            else if (openA || openB)
                return $"The floor is open beside this line: there is nothing for the {what} to stand on";
            // room for the wall: nothing built in the modules (furniture, lockers, items standing there) and not the
            // player in its slice, InnerStart .. InnerEnd, 0.16 thick, floor to ceiling (fix pass, minor 3); a railing
            // only to its height
            float top = kind == FittingKind.Railing ? D.FloorTop + D.RailingColliderHeight : D.Ceiling;
            var turn = Quaternion.LookRotation(dirWorld, m.transform.up);
            var centre = nodeWorld + dirWorld * ((D.InnerStart + D.InnerEnd) / 2f) + m.transform.up * ((D.FloorTop + top) / 2f);
            var half = new Vector3(D.InnerHalfThick, (top - D.FloorTop) / 2f - 0.02f, (D.InnerEnd - D.InnerStart) / 2f);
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
