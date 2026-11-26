#if SN
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // Stage 6: where the ghost of a Base Platform goes, and a Habitat Module or a Railing on a platform's deck. Part of
    // the same Builder.UpdateAllowed postfix (BuilderSnap.cs); no patch of its own.
    public static partial class BuilderSnap
    {
        private static int _heightFrame = -1;
        private static GameObject _heightHintGhost;

        // The rotate keys raise or lower a first piece's deck: Builder's rotation counter run with 16 places, 0 .. 12
        // steps up and 13 .. 15 for 3 .. 1 steps down (the counter resets to 0, the default height, for a new TechType)
        private static int HeightSteps()
        {
            if (Time.frameCount != _heightFrame)
            {
                _heightFrame = Time.frameCount;
                int places = D.DeckStepsUp + D.DeckStepsDown + 1;
                Builder.ClampRotation(places);
                Builder.UpdateRotation(places);
                var ghost = Builder.GetGhostModel();
                if (ghost != null && ghost != _heightHintGhost)
                {
                    _heightHintGhost = ghost;
                    Builder.ShowRotationControlsHint();
                }
            }
            int total = D.DeckStepsUp + D.DeckStepsDown + 1;
            int r = ((Builder.lastRotation % total) + total) % total;
            return r <= D.DeckStepsUp ? r : r - total;
        }

        private static bool QuarterTurns(Quaternion a, Quaternion b)
        {
            float dy = Mathf.DeltaAngle(a.eulerAngles.y, b.eulerAngles.y);
            return Mathf.Abs(dy - 90f * Mathf.Round(dy / 90f)) <= 1f;
        }

        // ---------------------------------------------------------------- the platform

        private static bool SnapPlatform(out string reason)
        {
            reason = null;
            PlacementTarget = null;   // it stands on its own (Builder.TryPlace parents nothing)
            var player = Player.main;
            if (player != null && player.currentSub != null)
            {
                LastResult = $"platform: the player is in '{player.currentSub.name}'";
                return Refuse("Build the Base Platform from outside, aiming at the sea floor", out reason);
            }
            int steps = HeightSteps();
            bool aimed = Aim(MaxDistance, out var hit);
            var aimPoint = aimed ? hit.point : PlacePosition;

            // (a) aimed at a finished piece (its deck, a leg, a foot pad, a railing on it): the free cell beside it
            // nearest the aim; (b) aimed near a free cell beside a piece: that cell; both at the piece's yaw and height
            PlatformController beside = null;
            int side = -1;
            if (aimed)
            {
                var aimedPiece = PlatformSystem.PlatformOf(hit.collider);
                if (aimedPiece == null)
                {
                    var fitting = hit.collider.GetComponentInParent<FittingController>();
                    if (fitting != null && fitting.Module == null)
                        aimedPiece = fitting.Platform;
                }
                if (aimedPiece != null && aimedPiece.PoseIsReal)
                {
                    float best = float.MaxValue;
                    for (int s = 0; s < 4; s++)
                    {
                        var cell = aimedPiece.CellCentre(s);
                        if (PlatformSystem.PieceAt(cell, null) != null)
                            continue;
                        float d = new Vector2(cell.x - aimPoint.x, cell.z - aimPoint.z).sqrMagnitude;
                        if (d < best)
                        {
                            best = d;
                            beside = aimedPiece;
                            side = s;
                        }
                    }
                    if (beside == null)
                    {
                        PlacePosition = aimedPiece.transform.position;
                        PlaceRotation = aimedPiece.transform.rotation;
                        LastResult = $"platform: aiming at Base Platform {aimedPiece.Id}, every side taken";
                        return Refuse("Every side of this Base Platform is taken: aim at the sea floor beside the platform", out reason);
                    }
                }
            }
            // (c) upper-storey decks: aimed at a Habitat Module from outside (its shell, a panel on it): on its roof, or in
            // the free cell beside it at a storey line (SnapOnModule)
            Vector3 position = Vector3.zero;
            Quaternion rotation = Quaternion.identity;
            bool byModule = false;
            if (aimed && beside == null)
            {
                string refusal = SnapOnModule(hit, steps, out byModule, out position, out rotation);
                if (refusal != null)
                    return Refuse(refusal, out reason);
            }
            if (beside == null && !byModule)
                beside = NearestFreePlatformCell(aimPoint, out side);

            if (byModule)
            {
                // placed by SnapOnModule (LastResult says where)
            }
            else if (beside != null)
            {
                position = beside.CellCentre(side);
                rotation = beside.transform.rotation;
                LastResult = $"platform: beside Base Platform {beside.Id} side {side}, deck top y {position.y:0.00}";
            }
            else
            {
                if (!aimed)
                {
                    LastResult = "platform: aiming at nothing";
                    return Refuse($"Aim at the sea floor, a foundation or a Base Platform, within {MaxDistance:0} m", out reason);
                }
                float lift = D.DeckDefaultLift + steps * D.DeckStep;
                position = new Vector3(aimPoint.x, aimPoint.y + lift, aimPoint.z);
                rotation = Quaternion.Euler(0f, PlaceRotation.eulerAngles.y, 0f);
                bool overSeabase = hit.collider != null && hit.collider.GetComponentInParent<global::Base>() != null;
                string grid = GridSnap(ref position, ref rotation, aimPoint, steps, overSeabase);
                LastResult = $"platform: first piece, deck top {position.y - aimPoint.y:0.00} m over the aimed point ({steps:+0;-0;0} step(s), the rotate keys change it){grid}";
            }
            PlacePosition = position;
            PlaceRotation = rotation;

            // upper-storey decks: on a room's roof the ghost is the cap alone, no legs; an upper deck's legs keep clear of
            // the rooms beside it
            var room = PlatformSystem.RoomUnder(position, rotation);
            bool upper = PlatformSystem.UpperAt(position, rotation);
            if (room != null || upper)
                LastResult += room != null ? $", on the roof of module {room.Id}" : ", an upper-storey deck";
            var ghost = Builder.GetGhostModel() != null ? Builder.GetGhostModel().transform : null;
            PlatformController.ShowGhostCap(ghost, room != null);
            var legs = GhostLegs(position, rotation, room != null, upper, out var lengths, out bool grounded, out string through, out bool groundUnknown);
            PlatformController.ShowGhostLegs(ghost, legs, lengths);
            string why = PlatformProblem(position, rotation, grounded, room, upper, through, groundUnknown);
            if (why != null)
            {
                LastResult += $", refused: {why}";
                return Refuse(why, out reason);
            }
            return true;
        }

        // Upper-storey decks, the aim on a Habitat Module from outside (its shell or a panel on it; the player is outside):
        //   its roof, or its wall from the orange band up (the top beam): on its roof (the deck top is its roof top, a
        //   storey line), when no module stands on it; with one on it, beside it at that line (as the upper one's wall);
        //   its wall under the band (a panel, a post, the floor's edge): in the free cell on that side at its own storey
        //   line (its origin) when it stands upstairs, at its ground level (where its feet stand) on the ground floor.
        // byModule: it decided the place (position, rotation); a refusal is returned as text.
        private static string SnapOnModule(RaycastHit hit, int steps, out bool byModule, out Vector3 position, out Quaternion rotation)
        {
            byModule = false;
            position = Vector3.zero;
            rotation = Quaternion.identity;
            var shell = hit.collider.GetComponentInParent<ShellPiece>();
            var blocker = hit.collider.GetComponent<MembraneBlockerTag>();
            var panel = blocker != null ? blocker.Panel : hit.collider.GetComponentInParent<PanelController>();
            var m = shell != null ? shell.Module : panel != null ? panel.Module : hit.collider.GetComponentInParent<ModuleController>();
            if (m == null || !m.PoseIsReal || hit.collider.GetComponentInParent<DoorStepsTag>() != null)
                return null;
            byModule = true;
            rotation = m.transform.rotation;
            float aimY = m.transform.InverseTransformPoint(hit.point).y;
            bool top = (shell != null && shell.Kind == ShellKind.Roof) || aimY >= D.BandBottom;
            if (top && m.Above == null && ModuleAt(m.transform.TransformPoint(new Vector3(0f, D.Storey, 0f)), false) == null)
            {
                position = m.transform.TransformPoint(new Vector3(0f, D.Storey, 0f));
                LastResult = $"platform: on the roof of module {m.Id} (aimed at its {(shell != null ? shell.Kind.ToString() : "top")}), deck top y {position.y:0.00}";
                return null;
            }
            int s = panel != null && panel.Module == m && panel.Side >= 0 ? panel.Side : shell != null && shell.Side >= 0 ? shell.Side : m.SideToward(hit.point);
            float level = top ? m.transform.position.y + D.Storey : Upstairs(m) ? m.transform.position.y : m.transform.position.y - D.GroundLift;
            var cell = m.CellOrigin(s);
            string at = top || Upstairs(m) ? "a storey line" : "its ground level";
            // a ground-floor module's wall: the rotate keys move the deck from its ground level, DeckStep a step, as a
            // first piece locked to a habitat (GridSnap). Where a vanilla seabase reaches into the cell beside (a
            // foundation two cells wide) the deck starts DeckDefaultLift over its top, as aimed at that foundation
            // (review of f612295: the flush deck was refused there with "raise it with the rotate keys", which did
            // nothing on this path). A storey line is exact: no steps there.
            if (!top && !Upstairs(m))
            {
                float baseTop = SeabaseTopIn(new Vector3(cell.x, level, cell.z), rotation);
                if (!float.IsNaN(baseTop))
                {
                    level = baseTop + D.DeckDefaultLift;
                    at = $"{D.DeckDefaultLift:0.00} m over the seabase there";
                }
                level += steps * D.DeckStep;
                if (steps != 0)
                    at += $", {steps:+0;-0} step(s)";
            }
            position = new Vector3(cell.x, level, cell.z);
            LastResult = $"platform: beside module {m.Id} side {s} at {at}, deck top y {level:0.00}";
            // a module in that cell at this storey: that side is taken
            foreach (var o in ModuleController.All)
            {
                if (o == null || !o.PoseIsReal)
                    continue;
                var d = o.transform.position - position;
                if (new Vector2(d.x, d.z).sqrMagnitude < 0.04f && o.transform.position.y > level - D.Storey + 0.1f && o.transform.position.y < level + D.Storey - 0.1f)
                {
                    PlacePosition = position;
                    PlaceRotation = rotation;
                    LastResult += ", that cell holds a module";
                    return "A Habitat Module stands beside this wall: aim at a free side of the habitat, or at a roof";
                }
            }
            return null;
        }

        // A vanilla seabase (its foundation, a room, a corridor) in the slab of a deck with its top at deckTop (the
        // cell's centre): the top of that seabase under the cell's centre (its highest surface from DeckDefaultLift
        // over the deck top down to the slab's underside), or the deck top when the ray misses it there; NaN for none
        private static float SeabaseTopIn(Vector3 deckTop, Quaternion rotation)
        {
            int mask = ~((1 << LayerID.Player) | (1 << LayerID.Trigger));
            var centre = deckTop + Vector3.up * (D.RimBottom / 2f);
            var half = new Vector3(D.Half - 0.05f, -D.RimBottom / 2f, D.Half - 0.05f);
            bool any = false;
            foreach (var c in Physics.OverlapBox(centre, half, rotation, mask, QueryTriggerInteraction.Ignore))
                if (c != null && c.GetComponentInParent<global::Base>() != null)
                {
                    any = true;
                    break;
                }
            if (!any)
                return float.NaN;
            float top = deckTop.y, from = deckTop.y + D.DeckDefaultLift;
            bool hitBase = false;
            foreach (var hit in Physics.RaycastAll(new Vector3(deckTop.x, from, deckTop.z), Vector3.down, D.DeckDefaultLift - D.RimBottom, mask, QueryTriggerInteraction.Ignore))
                if (hit.collider.GetComponentInParent<global::Base>() != null && (!hitBase || hit.point.y > top))
                {
                    top = hit.point.y;
                    hitBase = true;
                }
            return top;
        }

        // a free cell beside a piece (any state, in place), within 3.5 m of the aim across the floor
        private static PlatformController NearestFreePlatformCell(Vector3 aim, out int side)
        {
            side = -1;
            PlatformController best = null;
            float bestDistance = 3.5f;
            foreach (var p in PlatformController.All)
            {
                if (p == null || !p.PoseIsReal || Vector3.Distance(p.transform.position, aim) > 12f)
                    continue;
                for (int s = 0; s < 4; s++)
                {
                    var cell = p.CellCentre(s);
                    if (PlatformSystem.PieceAt(cell, null) != null)
                        continue;
                    float flat = new Vector2(cell.x - aim.x, cell.z - aim.z).magnitude;
                    if (flat < bestDistance && Mathf.Abs(aim.y - cell.y) < 4.5f)
                    {
                        bestDistance = flat;
                        best = p;
                        side = s;
                    }
                }
            }
            return best;
        }

        // A first piece within 15 m of a module or a platform takes that grid: its yaw and the nearest cell. Its DEFAULT
        // height (DeckDefaultLift over the aimed point) locks to a platform's deck when it is within 0.6 m of it, or to a
        // module's ground level (where the feet of its stack's ground-floor module stand) within DeckDefaultLift +
        // DeckStep, so it comes level with the habitat without the rotate keys; locked, each rotate step moves the deck
        // from that level (review of de41268: the wheel stays live, lower and higher decks can still be had). No module
        // lock over a vanilla seabase (a foundation two cells wide reaches beside a module: the height is free there, as
        // before) nor when the aimed point is above the deck's underside at that level (the deck would be in the ground).
        private static string GridSnap(ref Vector3 position, ref Quaternion rotation, Vector3 aimPoint, int steps, bool overSeabase)
        {
            Transform anchor = null;
            float lockTo = float.NaN, lockWithin = 0.6f, stackBase = float.NaN;
            string what = null;
            float best = 15f;
            foreach (var m in ModuleController.All)
            {
                if (m == null || !m.PoseIsReal)
                    continue;
                var d = m.transform.position - position;
                float flat = new Vector2(d.x, d.z).magnitude;
                if (flat < best && Mathf.Abs(d.y) < 10f)
                {
                    var bottom = m;
                    for (int i = 0; i < 8 && bottom.Below != null; i++)
                        bottom = bottom.Below;
                    best = flat;
                    anchor = m.transform;
                    lockTo = bottom.transform.position.y - D.GroundLift;
                    stackBase = bottom.transform.position.y;
                    lockWithin = D.DeckDefaultLift + D.DeckStep;
                    what = $"module {m.Id}";
                    if (overSeabase || aimPoint.y > lockTo - D.DeckThick)
                        lockTo = float.NaN;
                }
            }
            foreach (var p in PlatformController.All)
            {
                if (p == null || !p.PoseIsReal)
                    continue;
                var d = p.transform.position - position;
                float flat = new Vector2(d.x, d.z).magnitude;
                if (flat < best && Mathf.Abs(d.y) < 10f)
                {
                    best = flat;
                    anchor = p.transform;
                    lockTo = p.DeckTop;
                    lockWithin = 0.6f;
                    stackBase = float.NaN;
                    what = $"Base Platform {p.Id}";
                }
            }
            if (anchor == null)
                return ", free (no habitat grid within 15 m)";
            var local = Quaternion.Inverse(anchor.rotation) * (position - anchor.position);
            local.x = Mathf.Round(local.x / D.Cell) * D.Cell;
            local.z = Mathf.Round(local.z / D.Cell) * D.Cell;
            position = anchor.position + anchor.rotation * local;
            rotation = anchor.rotation;
            string locked = "";
            if (!float.IsNaN(lockTo) && Mathf.Abs(aimPoint.y + D.DeckDefaultLift - lockTo) <= lockWithin)
            {
                position.y = lockTo + steps * D.DeckStep;
                locked = steps == 0 ? ", height locked to its level" : $", {steps:+0;-0} step(s) from its level";
            }
            else if (float.IsNaN(lockTo))
                locked = overSeabase ? ", height free (over a seabase)" : ", height free (the aimed point is above the deck's underside at the habitat's level)";
            // anchored to a module: a height within StoreyLineSnap of one of its stack's storey lines (k >= 1, the
            // roof tops) is that line (the 20:10 log: a deck 4.0 m over a foundation, the rotate keys' end, came 0.35 m
            // over the rooms' roof line and stayed a ground deck)
            if (!float.IsNaN(stackBase))
            {
                int k = Mathf.RoundToInt((position.y - stackBase) / D.Storey);
                float line = stackBase + k * D.Storey;
                if (k >= 1 && Mathf.Abs(position.y - line) <= D.StoreyLineSnap && Mathf.Abs(position.y - line) > 0.001f)
                {
                    locked += $", {position.y - line:+0.00;-0.00} m off storey line {k}: on it";
                    position.y = line;
                }
            }
            return $", on the grid of {what}{locked}";
        }

        // The ghost's legs (its four corners' spots and lengths); grounded: one of them reaches the ground, or a piece
        // beside it (its edge neighbour) has a leg on the ground. A corner another piece already shares has no leg drawn
        // on the ghost (that piece's leg stands there, moved onto the shared point once this one is finished).
        // Upper-storey decks: on a room's roof (capped) no legs, and it stands; on an upper deck the spots keep clear of
        // the rooms beside it (PlatformSystem.ClearOfRooms). through: a vehicle a drawn leg would run through, or null.
        // unknown: not grounded, and a leg's world is not loaded yet (PlatformSystem.ColumnBuilt) or a piece beside it does
        // not know its own ground yet: the support rule is not judged then (PlatformProblem asks to wait)
        private static Vector3[] GhostLegs(Vector3 position, Quaternion rotation, bool capped, bool upper, out float[] lengths, out bool grounded, out string through,
            out bool unknown)
        {
            var spots = new Vector3[4];
            lengths = new float[4];
            grounded = capped;
            through = null;
            unknown = false;
            for (int k = 0; k < 4; k++)
            {
                spots[k] = PlatformController.LoneLegSpot(k);
                if (capped)
                {
                    lengths[k] = PlatformController.LegNone;
                    continue;
                }
                // clear of the rooms beside (any deck, as PlatformSystem.Recompute)
                var clear = PlatformSystem.ClearOfRooms(position + rotation * spots[k], position.y, out _);
                spots[k] = Quaternion.Inverse(rotation) * (clear - position);
                spots[k].y = 0f;
                var corner = position + rotation * (D.SideRotation(k) * new Vector3(D.Half, 0f, D.Half));
                if (CornerShared(corner, position.y, rotation))
                {
                    lengths[k] = PlatformController.LegNone;
                    continue;
                }
                if (!PlatformSystem.ColumnBuilt(position + rotation * spots[k]))
                {
                    lengths[k] = PlatformController.LegNone;
                    unknown = true;
                    continue;
                }
                lengths[k] = PlatformSystem.GroundUnder(null, position + rotation * spots[k], out _);
                if (lengths[k] >= 0f)
                    grounded = true;
                if (lengths[k] > 0.005f && through == null)
                    through = LegThrough(position + rotation * spots[k], position.y - D.DeckThick, lengths[k], rotation);
            }
            if (!grounded)
                foreach (var q in PlatformController.All)
                    if (q != null && q.IsFinished && q.PoseIsReal && PlatformSystem.NeighbourSide(position, rotation, q) >= 0)
                    {
                        if (q.Stands)
                            grounded = true;
                        else if (q.GroundUnknown)
                            unknown = true;
                    }
            if (grounded)
                unknown = false;
            return spots;
        }

        // a vehicle in a leg's room (its collision box from the deck's underside down to the ground): "the Seamoth"
        private static string LegThrough(Vector3 spot, float top, float length, Quaternion rotation)
        {
            var centre = new Vector3(spot.x, top - length / 2f, spot.z);
            var half = new Vector3(D.LegColliderWidth / 2f, length / 2f, D.LegColliderWidth / 2f);
            foreach (var c in Physics.OverlapBox(centre, half, rotation, ~((1 << LayerID.Player) | (1 << LayerID.Trigger)), QueryTriggerInteraction.Ignore))
            {
                var vehicle = c != null ? c.GetComponentInParent<Vehicle>() : null;
                if (vehicle != null)
                    return $"the {vehicle.GetName()}";
                var sub = c != null ? c.GetComponentInParent<SubRoot>() : null;
                if (sub != null && sub.isCyclops)
                    return "the Cyclops";
            }
            return null;
        }

        private static bool CornerShared(Vector3 corner, float deckTop, Quaternion rotation)
        {
            foreach (var q in PlatformController.All)
            {
                if (q == null || !q.PoseIsReal || Mathf.Abs(q.DeckTop - deckTop) > 0.05f || !QuarterTurns(q.transform.rotation, rotation))
                    continue;
                for (int j = 0; j < 4; j++)
                {
                    var c = q.CornerWorld(j);
                    if (new Vector2(c.x - corner.x, c.z - corner.z).sqrMagnitude < 0.01f)
                        return true;
                }
            }
            return false;
        }

        // Why a piece cannot go at (position: its deck top's centre, rotation), or null. room: the module whose roof it
        // would lie on (upper-storey decks: only its cap is drawn there); upper: its deck top is on a storey line;
        // through: a vehicle a leg would run through. One message per cause, checked in this order, in the player's
        // terms (no identifiers: the line stays the same while the aim moves over the same cause).
        private static string PlatformProblem(Vector3 position, Quaternion rotation, bool grounded, ModuleController room, bool upper, string through, bool groundUnknown)
        {
            float deckTop = position.y;
            float lift = upper ? 0f : D.GroundLift;   // a module on this deck: its origin this far over the deck top
            var slabCentre = position + rotation * new Vector3(0f, D.RimBottom / 2f, 0f);
            var slabHalf = new Vector3(D.Half - 0.01f, -D.RimBottom / 2f, D.Half - 0.01f);

            var there = PlatformSystem.PieceAt(position, null);
            if (there != null)
                return there.IsFinished ? "There is already a Base Platform there" : "A Base Platform is already being built there";
            foreach (var q in PlatformController.All)
            {
                if (q == null || !q.PoseIsReal)
                    continue;
                var qCentre = q.transform.position + q.transform.rotation * new Vector3(0f, D.RimBottom / 2f, 0f);
                if (UprightBoxesOverlap(slabCentre, slabHalf, rotation, qCentre, slabHalf, q.transform.rotation))
                    return "Another Base Platform is in the way: build beside it, on its grid";
            }
            if (PlatformSystem.JoinsHeldGroups(position, rotation))
                return "This piece would join a deck whose modules stand on their feet to an upper-storey deck whose modules stand flat on it: leave this cell free between them";
            if (room != null && !room.IsFinished)
                return "Finish the module below first";

            // Modules in the cell's column (30 m under the deck to a storey over it). Allowed: one standing on the deck in
            // this very cell (a ground deck slid under a module at its ground level; on an upper deck, a module at the
            // deck top, or a stack on the room under it); the room under it (its roof top the deck top: the cap lies on
            // it); a finished one wholly under the deck's slab (upper-storey decks: the legs stand on its roof, never
            // through it). Anything else is in the way.
            var columnCentre = position + rotation * new Vector3(0f, (D.Storey - 30f) / 2f, 0f);
            var columnHalf = new Vector3(D.Half - 0.01f, (D.Storey + 30f) / 2f, D.Half - 0.01f);
            var cellHalf = new Vector3(D.Half - 0.01f, D.Storey / 2f, D.Half - 0.01f);
            bool underModule = false;   // slid under a module standing at the deck's level: it is meant to be in the ground
            foreach (var m in ModuleController.All)
            {
                if (m == null || !m.PoseIsReal)
                    continue;
                if (!UprightBoxesOverlap(columnCentre, columnHalf, rotation, m.transform.TransformPoint(new Vector3(0f, D.Storey / 2f, 0f)), cellHalf, m.transform.rotation))
                    continue;
                var d = m.transform.position - position;
                bool inCell = new Vector2(d.x, d.z).sqrMagnitude < 0.01f && QuarterTurns(m.transform.rotation, rotation);
                float my = m.transform.position.y;
                // a stack: judged by its ground-floor module. Only the room under the cap itself is fine: a module
                // already stacked on that room is in the way (review of f612295: a cap built there was carried at
                // once, so invisible, without a collider or an aim target, and it blocked removing the room)
                if (m == room)
                    continue;
                var bottom = m;
                for (int i = 0; i < 8 && bottom.Below != null; i++)
                    bottom = bottom.Below;
                bool atLevel = Mathf.Abs(bottom.transform.position.y - lift - deckTop) <= 0.05f;
                if (inCell && atLevel && bottom.Below == null)
                {
                    underModule = !upper;
                    continue;
                }
                if (my + D.Storey <= deckTop + D.RimBottom + 0.01f)
                {
                    if (!m.IsFinished)
                        return "A Habitat Module is being built under this spot: finish it first (the legs stand on its roof)";
                    continue;   // the legs stand on its roof
                }
                if (inCell && m.Below == null && Mathf.Abs(my - lift - deckTop) <= 1.0f)
                    return "A Habitat Module stands in this cell: aim beside it (a deck goes under a module only at the module's ground level, " +
                        $"{Mathf.Abs(my - lift - deckTop):0.00} m {(my - lift > deckTop ? "higher" : "lower")} than this one), or at its roof";
                return "A Habitat Module is in the way: aim at a module's roof to build on it, or at its wall to build beside it";
            }
            // Dock Bays: nothing on or over one (its volume: the bay, its roof and a storey over it stay clear for the
            // vehicles); only a ground deck under one of its cells, at its ground level
            foreach (var bay in DockBayController.All)
            {
                if (bay == null || !bay.PoseIsReal)
                    continue;
                DockBayController.Volume(bay.transform.position, bay.transform.rotation, out var vc, out var vh);
                if (!UprightBoxesOverlap(columnCentre, columnHalf, rotation, vc, vh, bay.transform.rotation))
                    continue;
                bool under = false;
                for (int j = 0; j < 2; j++)
                {
                    var c = DockBayController.CellCentre(bay.transform.position, bay.transform.rotation, j);
                    var d = c - position;
                    if (new Vector2(d.x, d.z).sqrMagnitude < 0.01f && QuarterTurns(bay.transform.rotation, rotation) && Mathf.Abs(c.y - D.GroundLift - deckTop) <= 0.05f)
                        under = true;
                }
                if (!under)
                    return "Nothing is built on or over a Dock Bay (its roof and the storey over it stay clear for the vehicles): build the Base Platform beside it";
            }
            // the steps of a Bubble Door: they may come down onto the deck when the door's module stands at its level
            // (on the ground, or upstairs over an upper deck at its floor's level)
            PanelPrefab.StepsVolume(out var sc, out var sh);
            foreach (var p in PanelController.All)
            {
                // a module whose feet are pending (the world under it not loaded) may have steps: counted as having them
                if (p == null || p.Kind != PanelKind.Door || p.Module == null || !(p.Module.StandsOnGround || p.Module.FeetPending || (p.Module.IsFinished && p.Module.Below != null)))
                    continue;
                var pr = p.Module.transform.rotation * D.SideRotation(p.Side);
                if (!UprightBoxesOverlap(slabCentre, slabHalf, rotation, p.Module.transform.position + pr * sc, sh, pr))
                    continue;
                float py = p.Module.transform.position.y;
                if (Mathf.Abs(py - D.GroundLift - deckTop) <= 0.05f || (upper && Mathf.Abs(py - deckTop) <= 0.05f))
                    continue;
                return "The steps of a Bubble Door come down there";
            }
            // stage 7: Exterior Stairs coming down through this cell
            var stairs = ExteriorStairsController.InVolume(slabCentre, slabHalf + new Vector3(0f, 0.6f, 0f), rotation, null);
            if (stairs != null)
                return "Exterior Stairs come down there: remove them first, or build the piece elsewhere";
            if (through != null)
                return $"{char.ToUpper(through[0])}{through.Substring(1)} is under the deck: a leg would go through it";
            if (PlayerInBox(slabCentre, slabHalf, rotation))
                return "Step out of the spot first: the deck would be built through you";

            // the game's space check (the prefab's bounds: the deck slab), less the sea floor (its slope may meet the
            // deck's edge: the buried-centre test below decides), the player, the pieces beside it and what may stand on it
            var found = new List<GameObject>();
            var bounds = _bounds.GetValue(null) as List<OrientedBounds>;
            if (bounds != null && bounds.Count > 0)
                Builder.CheckSpace(position, rotation, bounds, LayerMaskValue, null, found);
            found.RemoveAll(go =>
            {
                if (go == null || go.layer == LayerID.TerrainCollider || go.GetComponentInParent<Player>() != null)
                    return true;
                var piece = go.GetComponent<PlatformPiece>();
                if (piece != null && piece.Platform != null && PlatformSystem.NeighbourSide(position, rotation, piece.Platform) >= 0)
                    return true;
                var steps = go.GetComponentInParent<DoorStepsTag>();
                if (steps != null)
                    return true;   // decided above, from the volumes
                var module = ModuleOf(go);
                // a module standing on the deck, or the room under the cap (its roof, its ceiling's parts)
                return module != null && (Mathf.Abs(module.transform.position.y - lift - deckTop) <= 0.05f || module == room);
            });
            // a vanilla seabase (its foundation, a room, a corridor) in the deck: at a habitat's ground level over its
            // foundation the deck's slab would sit inside the foundation, 1 cm under its top
            if (found.Any(o => o.GetComponentInParent<global::Base>() != null))
                return "The deck would cut into the seabase here (its foundation or a room): raise it with the rotate keys, or build it beside the seabase";
            if (found.Count > 0)
                return "Something is in the way: " + string.Join(", ", found.Select(ThingName).Distinct().Take(3));

            // the deck's middle under the sea floor
            if (!underModule && room == null && Physics.Raycast(position + Vector3.up * 3f, Vector3.down, out _, 3f, 1 << LayerID.TerrainCollider, QueryTriggerInteraction.Ignore))
                return "The deck would be under the sea floor here: raise it with the rotate keys";
            if (!grounded && groundUnknown)
                return "The sea floor under it has not loaded yet: wait a moment, or come closer";
            if (!grounded)
                return $"Nothing to stand on: no leg reaches the ground or a module's roof within {D.LegReach:0} m, and no piece beside it stands " +
                    "(one piece may hang over a drop beside one that stands)";
            return null;
        }

        // what a found collider is, in the player's terms: the vehicle's name, the build item's name, else the object's
        private static string ThingName(GameObject o)
        {
            var v = o.GetComponentInParent<Vehicle>();
            if (v != null)
                return $"the {v.GetName()}";
            var piece = o.GetComponent<PlatformPiece>();
            if (piece != null)
                return "another Base Platform";
            if (ModuleOf(o) != null)
                return "a Habitat Module";
            var tag = o.GetComponentInParent<TechTag>();
            if (tag != null && tag.type != TechType.None && Language.main != null)
                return Language.main.Get(tag.type);
            return o.name.Replace("(Clone)", "");
        }

        // ---------------------------------------------------------------- a module on a deck

        // A Habitat Module aimed at a finished platform's deck: in that cell, at the platform's yaw, its origin GroundLift
        // over a ground deck (its feet on it), on an upper deck's top (as a stacked module: on a piece over a room it is
        // stacked on that room). The checks of a module snapped beside another (SnapModule), for this cell.
        private static bool SnapModuleOnDeck(PlatformController deck, Vector3 point, out string reason)
        {
            reason = null;
            // the lift the piece's group was judged to give (Recompute: held by the modules already on it); on a room's
            // roof always 0: the module stacks on that room
            float lift = deck.Capped ? 0f : deck.Group != null ? deck.ModuleLift : PlatformSystem.ModuleLiftAt(deck.transform.position, deck.transform.rotation);
            var position = deck.transform.position + deck.transform.up * lift;
            var rotation = deck.transform.rotation;
            PlacePosition = position;
            PlaceRotation = rotation;
            PlacementTarget = null;
            LastResult = $"module: on Base Platform {deck.Id}";
            if (HabitatSystem.PlayerModule != null)
                return Refuse("Build a module on a Base Platform from outside", out reason);
            if (!deck.IsFinished)
                return Refuse("Finish the Base Platform first", out reason);
            var room = PlatformSystem.RoomUnder(deck.transform.position, deck.transform.rotation);
            if (room != null && !room.IsFinished)
                return Refuse("Finish the module below first", out reason);
            // stage 7: the module would stack on a room with a Roof Hatch, or stand on the top of Exterior Stairs
            if (room != null && RoofHatchOf(room) != null)
                return Refuse(RoofHatchStackRefusal, out reason);
            if (ExteriorStairsController.All.Any(e => e != null && e.PoseIsReal && e.StandsOn(deck)))
                return Refuse("Exterior Stairs come down from this piece's edge: a module on it would stand on their top. Remove the stairs first", out reason);
            if (ExteriorStairsController.InVolume(position + rotation * new Vector3(0f, D.Storey / 2f, 0f), new Vector3(D.Half - 0.01f, D.Storey / 2f, D.Half - 0.01f), rotation, null) != null)
                return Refuse("Exterior Stairs come down there: remove them first to build a module in that cell", out reason);
            var occupant = ModuleController.All.FirstOrDefault(m => m != null && Vector3.Distance(m.transform.position, position) < 1f);
            if (occupant != null)
                return Refuse(occupant.IsFinished ? "There is already a module there" : "A module is already being built there", out reason);
            var bay = BayInCell(position, rotation);
            if (bay != null)
                return Refuse($"Dock Bay {bay.Id} stands there: nothing is built in or over it", out reason);
            if (PlayerInCell(position, rotation) && !CellReachesDoor(position, rotation))
                return Refuse("Move out of the spot first: the module would close you in with no way to a Bubble Door", out reason);
            foreach (var n in ModuleController.All)
            {
                if (n == null || CellNeighbourSide(position, rotation, n) < 0)
                    continue;
                var p = n.Panels[n.SideToward(position)];
                if (p != null)
                    return Refuse($"The module beside that spot has a {p.Name} on the wall facing it", out reason);
                if (StairsNeedWall(n, n.SideToward(position)))
                    return Refuse("The module beside that spot has Stairs against the wall facing it", out reason);
            }
            var stepsOf = DoorWithStepsIn(position, rotation);
            if (stepsOf != null)
                return Refuse($"The steps of Bubble Door {stepsOf.Id} come down there: remove that door first", out reason);
            // a railing on the deck in this cell or on its outline (the module's walls would stand on it)
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Kind != FittingKind.Railing || f.Module != null || f.Platform == null)
                    continue;
                var mid = deck.transform.InverseTransformPoint((f.NodeWorld + f.FarWorld) / 2f);
                if (Mathf.Abs(mid.x) <= D.Half + 0.05f && Mathf.Abs(mid.z) <= D.Half + 0.05f && Mathf.Abs(mid.y + D.FloorTop) < 0.1f)
                    return Refuse($"A Railing stands on this part of the deck: remove it first", out reason);
            }
            var obstacles = Obstacles(position, rotation, null);
            if (obstacles.Count > 0)
                return Refuse("Something is in the way: " + string.Join(", ", obstacles.Take(3).Select(o => o.name.Replace("(Clone)", ""))), out reason);
            return true;
        }

        // ---------------------------------------------------------------- a railing on a deck

        // the platform a railing's aim means: a deck aimed at, a railing on one, or a deck just under the aim point
        private static PlatformController DeckForRailing(RaycastHit hit)
        {
            var piece = hit.collider.GetComponent<PlatformPiece>();
            if (piece != null && piece.Platform != null && piece.Platform.IsFinished)
                return piece.Platform;
            var fitting = hit.collider.GetComponentInParent<FittingController>();
            if (fitting != null && fitting.Module == null && fitting.Platform != null && fitting.Platform.IsFinished)
                return fitting.Platform;
            return PlatformSystem.DeckUnder(hit.point);
        }

        // The 16 segments of a piece (4 half lines from its centre, and each side's two halves): the free ones within
        // 3 m of the aim, nearest first; the first one the rules allow is taken (as SnapDivider)
        private static bool SnapPlatformRailing(PlatformController deck, Vector3 point, out string reason)
        {
            reason = null;
            PlacementTarget = null;
            var local = deck.transform.InverseTransformPoint(point);
            var segments = new List<(Vector3 node, int dir)>();
            for (int d = 0; d < 4; d++)
                segments.Add((Vector3.zero, d));
            for (int s = 0; s < 4; s++)
            {
                segments.Add((D.SideDir[s] * D.Half, (s + 1) % 4));
                segments.Add((D.SideDir[s] * D.Half, (s + 3) % 4));
            }
            var free = new List<(Vector3 node, int dir)>();
            bool anyFree = false;
            foreach (var seg in segments.OrderBy(sg => DistanceToSegment(local, sg.node, sg.node + D.SideDir[sg.dir] * D.Half)))
            {
                var far = seg.node + D.SideDir[seg.dir] * D.Half;
                if (SegmentTaken(RailOrigin(deck, seg.node), RailOrigin(deck, far)))
                    continue;
                anyFree = true;
                if (DistanceToSegment(local, seg.node, far) <= 3.0f)
                    free.Add(seg);
            }
            if (free.Count == 0)
            {
                LastResult = $"Railing: Base Platform {deck.Id}, no free segment within 3 m of ({local.x:0.0}, {local.z:0.0})";
                return Refuse(anyFree ? "No free place for a Railing near where you aim: aim nearer the line where it goes" : "Every place for a Railing on this platform is taken", out reason);
            }
            string first = null;
            foreach (var seg in free)
            {
                string why = PlatformRailingProblem(deck, seg.node, seg.dir);
                if (why == null)
                {
                    PlacePlatformRailing(deck, seg.node, seg.dir);
                    return true;
                }
                if (first == null)
                {
                    first = why;
                    PlacePlatformRailing(deck, seg.node, seg.dir);   // the red ghost where the nearest one would go
                }
            }
            LastResult += $", refused: {first}";
            return Refuse(free.Count > 1 ? $"{first} (and no other free place near where you aim can take it)" : first, out reason);
        }

        // a railing's origin for a deck point: FloorTop under the deck top (its art stands on the deck)
        private static Vector3 RailOrigin(PlatformController deck, Vector3 local) => deck.transform.TransformPoint(local) - deck.transform.up * D.FloorTop;

        private static void PlacePlatformRailing(PlatformController deck, Vector3 node, int dir)
        {
            float yaw = Vector3.SignedAngle(D.SegmentDir, D.SideDir[dir], Vector3.up);
            PlacePosition = RailOrigin(deck, node);
            PlaceRotation = deck.transform.rotation * Quaternion.Euler(0f, Mathf.Round(yaw / 90f) * 90f, 0f);
            PlacementTarget = null;
            // the ghost drawn where the finished railing will be (on the rim's flat top of an outer side)
            var ghost = Builder.GetGhostModel();
            if (ghost != null)
            {
                PlatformSystem.DeckRailPose(deck, PlacePosition, deck.transform.TransformDirection(D.SideDir[dir]), out var shift, out float length);
                FittingController.PoseRailing(ghost.transform, Quaternion.Inverse(PlaceRotation) * shift, length);
            }
            LastResult = $"Railing: on Base Platform {deck.Id}, " + (node.sqrMagnitude < 0.01f ? $"half line to side {dir}" : $"edge of side {D.SideOf(node)} dir {dir}");
        }

        // why a railing cannot go on this segment of the deck, or null
        private static string PlatformRailingProblem(PlatformController deck, Vector3 node, int dir)
        {
            if (HabitatSystem.PlayerModule != null)
                return "Build a Railing on a Base Platform from outside (inside a module, aim at its floor)";
            var nodeWorld = deck.transform.TransformPoint(node);
            var dirWorld = deck.transform.TransformDirection(D.SideDir[dir]);
            var mid = nodeWorld + dirWorld * (D.Half / 2f);
            float deckTop = deck.DeckTop;
            // a module at the deck's level whose cell holds or touches the segment: its walls or floor are there
            foreach (var m in ModuleController.All)
            {
                if (m == null || !m.PoseIsReal || Mathf.Abs(m.transform.position.y - D.GroundLift - deckTop) > 0.6f)
                    continue;
                var l = m.transform.InverseTransformPoint(mid);
                if (Mathf.Abs(l.x) <= D.Half + 0.05f && Mathf.Abs(l.z) <= D.Half + 0.05f)
                    return $"Module {m.Id} stands here: a Railing on the deck goes clear of the modules";
            }
            var bay = DockBayController.BayAtPoint(mid + Vector3.up * 0.5f);
            if (bay != null)
                return $"Dock Bay {bay.Id} stands here: nothing is built in it";
            // stage 7: a half of an outer side holds a railing or Exterior Stairs, not both
            if (ExteriorStairsController.OnSegment(deck, node, dir) != null)
                return "Exterior Stairs come down from this half of the side: a half holds either a railing or stairs";
            // the steps of a Bubble Door
            PanelPrefab.StepsVolume(out var sc, out var sh);
            var turn = Quaternion.LookRotation(dirWorld, Vector3.up);
            var railCentre = mid + Vector3.up * (D.RailingColliderHeight / 2f + 0.02f);
            var railHalf = new Vector3(D.RailingHalfThick + 0.02f, D.RailingColliderHeight / 2f, D.Half / 2f - 0.05f);
            // stage 7 review: on a cap, clear of a Roof Hatch's collar and of where it lets the player off on the roof
            var hatch = deck.Capped ? RoofHatchOf(deck.Room) : null;
            if (hatch != null)
            {
                int clash = RoofHatchClash(hatch.transform.position, hatch.transform.rotation, railCentre, railHalf, turn);
                if (clash == 1)
                    return "The Roof Hatch's collar stands here: a Railing on this roof goes clear of it";
                if (clash == 2)
                    return "The Roof Hatch lets you off on the roof here: a Railing there would bar the way";
            }
            foreach (var p in PanelController.All)
            {
                if (p == null || p.Kind != PanelKind.Door || p.Module == null || !p.Module.StepsDownOn(p.Side))
                    continue;
                var pr = p.Module.transform.rotation * D.SideRotation(p.Side);
                if (UprightBoxesOverlap(railCentre, railHalf, turn, p.Module.transform.position + pr * sc, sh, pr))
                    return $"The steps of Bubble Door {p.Id} come down here";
            }
            // the room it takes: the player, a vehicle, anything built there, the sea floor
            if (PlayerInBox(railCentre, railHalf, turn))
                return "Step out of the way: the Railing would go where you stand";
            foreach (var c in Physics.OverlapBox(railCentre, railHalf, turn, LayerMaskValue, QueryTriggerInteraction.Ignore))
            {
                if (c == null || c.GetComponent<PlatformPiece>() != null || c.GetComponentInParent<Player>() != null)
                    continue;
                if (c.gameObject.layer == LayerID.TerrainCollider)
                    return "The sea floor rises through the deck here: no Railing on this line";
                var vehicle = c.GetComponentInParent<Vehicle>();
                if (vehicle != null)
                    return $"The {vehicle.GetName()} is in the way";
                var built = c.GetComponentInParent<Constructable>();
                if (built != null)
                    return $"'{built.name.Replace("(Clone)", "")}' stands where the Railing goes: move it first";
                if (c.GetComponentInParent<ShellPiece>() != null)
                    return "A module's wall is in the way";
            }
            return null;
        }
    }
}
#endif
