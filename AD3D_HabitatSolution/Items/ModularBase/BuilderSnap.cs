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
    // Where the ghost of a Habitat Module, Module Window or Bubble Door goes. The only Harmony patch of the modular base.
    //
    // Why a patch: for a plain Constructable (not a ConstructableBase), Builder.Update takes the place from the private
    // static Builder.UpdateAllowed (SetDefaultPlaceTransform, CheckAsSubModule, CheckSpace) and never asks the piece;
    // there is no hook to snap a ghost to a grid. The postfix acts only while Builder.prefab is one of our three
    // TechTypes and then rewrites placePosition / placeRotation / placementTarget and the result; for anything else it
    // returns at once. It is applied by hand (not by Plugin's CreateAndPatchAll) so the modular base switch removes it.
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
            var tag = prefab.GetComponent<TechTag>();
            if (tag == null || !ModularBaseSystem.IsOurs(tag.type))
                return;
            try
            {
                string reason;
                if (tag.type == ModularBaseSystem.ModuleType)
                    __result = SnapModule(__result, out reason);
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
            ModuleController anchor = null;
            int side = -1;
            if (Aim(MaxDistance, out var hit))
            {
                var piece = hit.collider.GetComponentInParent<ShellPiece>();
                var panel = hit.collider.GetComponentInParent<PanelController>();
                var owner = hit.collider.GetComponentInParent<ModuleController>();
                if (piece != null && piece.Module != null)
                {
                    // from inside, only a wall means "behind it"; from outside a roof or post hit means the nearest side
                    if (piece.Side < 0 && HabitatSystem.PlayerModule != null)
                    {
                        LastResult = $"inside, aiming at the floor, roof or a post of module {piece.Module.Id}";
                        return Refuse("Aim at a solid wall of this habitat: the new module goes behind it", out reason);
                    }
                    anchor = piece.Module;
                    side = piece.Side >= 0 ? piece.Side : anchor.SideToward(hit.point);
                }
                else if (panel != null && panel.Module != null)
                {
                    anchor = panel.Module;
                    side = panel.Side;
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
                    return Refuse("Aim at a solid wall of this habitat: the new module goes behind it", out reason);
                }
                // free placement on the ground, as the game decided, standing on its feet
                if (vanilla)
                    PlacePosition += Vector3.up * D.GroundLift;
                LastResult = vanilla ? "free placement" : "free placement refused by the game";
                return vanilla;
            }

            var position = anchor.CellOrigin(side);
            var rotation = anchor.transform.rotation;
            PlacePosition = position;
            PlaceRotation = rotation;
            PlacementTarget = null;   // never parent the new module to the one it is built against (Builder.TryPlace)
            LastResult = $"snapped to module {anchor.Id} side {side}";

            var occupant = ModuleController.All.FirstOrDefault(m => m != null && Vector3.Distance(m.transform.position, position) < 1f);
            if (occupant != null)
                return Refuse(occupant.IsFinished ? "There is already a module there" : "A module is already being built there", out reason);
            var facing = anchor.Panels[side];
            if (facing != null)
                return Refuse($"This wall holds a {facing.Name}: remove it first to build a module behind it", out reason);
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
            var obstacles = Obstacles(position, rotation);
            if (obstacles.Count > 0)
                return Refuse("Something is in the way: " + string.Join(", ", obstacles.Take(3).Select(o => o.name.Replace("(Clone)", ""))), out reason);
            return true;
        }

        private static bool Refuse(string text, out string reason)
        {
            reason = text;
            return false;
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

        // what the game's own space check finds in the cell, without our shells, modules and panels and the player
        private static List<GameObject> Obstacles(Vector3 position, Quaternion rotation)
        {
            var found = new List<GameObject>();
            var bounds = _bounds.GetValue(null) as List<OrientedBounds>;
            if (bounds == null || bounds.Count == 0)
                return found;
            Builder.CheckSpace(position, rotation, bounds, LayerMaskValue, null, found);
            found.RemoveAll(go => go == null || go.GetComponentInParent<ShellPiece>() != null || go.GetComponentInParent<HabitatShell>() != null
                || go.GetComponentInParent<ModuleController>() != null || go.GetComponentInParent<PanelController>() != null || go.GetComponentInParent<Player>() != null);
            return found;
        }

        // ---------------------------------------------------------------- window and door

        private static bool SnapPanel(PanelKind kind, out string reason)
        {
            reason = null;
            string what = kind == PanelKind.Door ? "Bubble Door" : "Module Window";
            if (!Aim(MaxDistance, out var hit))
            {
                LastResult = "panel: aiming at nothing";
                return Refuse($"Aim at a solid wall of a Habitat Module to place the {what}", out reason);
            }
            var panel = hit.collider.GetComponentInParent<PanelController>();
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
            if (m.Sides[s] == SideState.Connection || m.Neighbour[s] != null)
                return Refuse("This is an open connection to the next module, not a wall", out reason);
            if (m.Panels[s] != null)
                return Refuse($"This wall already holds a {m.Panels[s].Name}", out reason);
            var behind = m.CellOrigin(s);
            if (ModuleController.All.Any(o => o != null && o != m && Vector3.Distance(o.transform.position, behind) < 1f))
                return Refuse("A module is being built behind this wall", out reason);
            return true;
        }
    }
}
#endif
