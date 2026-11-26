#if SN
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // Stage 7: where the ghost of the Exterior Stairs and of the Roof Hatch goes. Part of the same Builder.UpdateAllowed
    // postfix (BuilderSnap.cs); no patch of its own.
    public static partial class BuilderSnap
    {
        internal const string RoofHatchStackRefusal = "This module has a Roof Hatch: remove it first (a Ladder Hatch joins two stacked rooms)";

        // ---------------------------------------------------------------- the Exterior Stairs

        // Aimed at a finished Base Platform's deck (or a railing or stairs on it, or a deck under the aim): the half of
        // a free outer side nearest the aim that can take a flight. The flight's length is measured where it goes
        // (ExteriorStairsLayout.Find) and the ghost is drawn with it.
        private static bool SnapExteriorStairs(out string reason)
        {
            reason = null;
            PlacementTarget = null;   // it stands on its own (Builder.TryPlace parents nothing)
            var player = Player.main;
            if (player != null && player.currentSub != null)
            {
                LastResult = $"exterior stairs: the player is in '{player.currentSub.name}'";
                return Refuse("Build Exterior Stairs from outside, aiming at the edge of a Base Platform's deck", out reason);
            }
            var ghost = Builder.GetGhostModel() != null ? Builder.GetGhostModel().transform : null;
            if (!Aim(MaxDistance, out var hit))
            {
                ExteriorStairsPrefab.Pose(ghost, 0, PlatformController.LegNone, ExteriorStairsLayout.WingEnd - ExteriorStairsLayout.NewelX, ExteriorStairsLayout.WingEnd - ExteriorStairsLayout.NewelX);
                LastResult = "exterior stairs: aiming at nothing";
                return Refuse("Aim at the free edge of a Base Platform's deck", out reason);
            }
            PlatformController deck = null;
            var piece = hit.collider.GetComponent<PlatformPiece>();
            if (piece != null && piece.Platform != null)
                deck = piece.Platform;
            if (deck == null)
            {
                var fitting = hit.collider.GetComponentInParent<FittingController>();
                if (fitting != null && fitting.Module == null && fitting.Platform != null)
                    deck = fitting.Platform;
            }
            if (deck == null)
            {
                var stairs = hit.collider.GetComponentInParent<ExteriorStairsController>();
                if (stairs != null && stairs.Platform != null)
                    deck = stairs.Platform;
            }
            if (deck == null)
                deck = PlatformSystem.DeckUnder(hit.point);
            if (deck == null || !deck.PoseIsReal)
            {
                ExteriorStairsPrefab.Pose(ghost, 0, PlatformController.LegNone, ExteriorStairsLayout.WingEnd - ExteriorStairsLayout.NewelX, ExteriorStairsLayout.WingEnd - ExteriorStairsLayout.NewelX);
                LastResult = $"exterior stairs: aiming at '{hit.collider.name}', no Base Platform";
                return Refuse("Aim at the free edge of a Base Platform's deck", out reason);
            }
            // the eight halves, nearest the aim first; the deck's own rules first (cheap), then the ground and the room
            // for the two nearest that pass them
            var local = deck.transform.InverseTransformPoint(hit.point);
            var halves = new List<(int side, int half)>();
            for (int s = 0; s < 4; s++)
            {
                halves.Add((s, 1));
                halves.Add((s, -1));
            }
            halves.Sort((a, b) => HalfDistance(local, a.side, a.half).CompareTo(HalfDistance(local, b.side, b.half)));
            string first = null;
            int tried = 0;
            foreach (var (s, h) in halves)
            {
                string why = ExteriorStairsController.HalfProblem(deck, s, h, null);
                ExteriorStairsLayout.Measure m = default;
                if (why == null)
                {
                    if (tried >= 2)
                        continue;
                    tried++;
                    why = StairsHereProblem(deck, s, h, out m);
                }
                if (why == null)
                {
                    PlaceExteriorStairs(deck, s, h, ghost, m);
                    LastResult += $", {m.Risers} riser(s) down to {m.Ground}" + (first != null ? $" (nearer: {first})" : "");
                    return true;
                }
                if (first == null)
                {
                    first = why;
                    PlaceExteriorStairs(deck, s, h, ghost, m);   // the red ghost on the half the aim means
                }
            }
            LastResult += $", refused: {first}";
            return Refuse(first, out reason);
        }

        private static float HalfDistance(Vector3 local, int s, int half)
        {
            var mid = D.SideRotation(s) * new Vector3(half * ExteriorStairsLayout.HalfOffset, 0f, D.Half);
            return new Vector2(local.x - mid.x, local.z - mid.z).sqrMagnitude;
        }

        // Review of 40a95b7: the measure and the room test cost up to about 340 physics queries a half, so a half's answer
        // is kept for StairsCacheTime (the aim moves between the eight halves of a deck every few frames; the player, a
        // vehicle or the ground changing shows a quarter of a second late)
        private const float StairsCacheTime = 0.25f;
        private static readonly Dictionary<(int deck, int side, int half), (float until, Vector3 origin, string why, ExteriorStairsLayout.Measure m)> _stairsCache =
            new Dictionary<(int, int, int), (float, Vector3, string, ExteriorStairsLayout.Measure)>();

        private static string StairsHereProblem(PlatformController deck, int s, int h, out ExteriorStairsLayout.Measure m)
        {
            var key = (deck.GetInstanceID(), s, h);
            var origin = ExteriorStairsController.HalfOrigin(deck, s, h);
            // never on the frame the place button goes down: BuildModeInputHandler runs Builder.Update (this snap) and
            // then Builder.TryPlace in that same frame, on this answer
            bool placing = GameInput.GetButtonDown(GameInput.Button.LeftHand);
            if (!placing && _stairsCache.TryGetValue(key, out var kept) && Time.time < kept.until && (kept.origin - origin).sqrMagnitude < 1e-6f)
            {
                m = kept.m;
                return kept.why;
            }
            if (_stairsCache.Count > 64)
                _stairsCache.Clear();
            string why = MeasureStairsHere(deck, s, h, out m);
            _stairsCache[key] = (Time.time + StairsCacheTime, origin, why, m);
            return why;
        }

        // the ground and the room of a flight on that half: measured, nothing in its way, the player not in it
        private static string MeasureStairsHere(PlatformController deck, int s, int h, out ExteriorStairsLayout.Measure m)
        {
            var origin = ExteriorStairsController.HalfOrigin(deck, s, h);
            var rotation = ExteriorStairsController.HalfRotation(deck, s);
            m = ExteriorStairsLayout.Find(origin, rotation);
            if (m.Problem != null)
                return m.Problem;
            // other flights in any state (an unfinished one has no colliders for InTheWay to meet)
            foreach (var (c, half) in ExteriorStairsLayout.Boxes(m.Risers, true))
                if (ExteriorStairsController.InVolume(origin + rotation * c, half, rotation, null) != null)
                    return "Other Exterior Stairs are in the way";
            string inWay = ExteriorStairsLayout.InTheWay(origin, rotation, m.Risers, deck, null, false);
            if (inWay == "you")
                return "Step out of the stairs' place first: they would be built round you";
            if (inWay != null)
                return $"{char.ToUpper(inWay[0])}{inWay.Substring(1)} is in the way of the flight";
            // the landing's leg: through a vehicle
            if (ExteriorStairsLayout.HasLanding(m.Risers) && m.LegLength > 0.005f)
            {
                var spot = origin + rotation * ExteriorStairsLayout.LegSpot(m.Risers);
                string through = LegThrough(spot, spot.y, m.LegLength, rotation);
                if (through != null)
                    return $"{char.ToUpper(through[0])}{through.Substring(1)} is under the landing: its leg would go through it";
            }
            return null;
        }

        private static void PlaceExteriorStairs(PlatformController deck, int s, int h, Transform ghost, ExteriorStairsLayout.Measure m)
        {
            PlacePosition = ExteriorStairsController.HalfOrigin(deck, s, h);
            PlaceRotation = ExteriorStairsController.HalfRotation(deck, s);
            PlacementTarget = null;
            ExteriorStairsPrefab.Pose(ghost, m.Risers, m.LegLength,
                ExteriorStairsLayout.WingLength(PlacePosition, PlaceRotation, -1, null, out _), ExteriorStairsLayout.WingLength(PlacePosition, PlaceRotation, 1, null, out _));
            LastResult = $"exterior stairs: Base Platform {deck.Id} side {s} half {(h > 0 ? "+" : "-")}";
        }

        // ---------------------------------------------------------------- the Roof Hatch

        // Aimed at a room's roof from outside (the bare roof, or a Base Platform's cap on it) or at its ceiling from
        // inside (else the room the player stands in): the quadrant nearest the aim that can take the opening.
        private static bool SnapRoofHatch(bool aimed, RaycastHit hit, out string reason)
        {
            reason = null;
            PlacementTarget = null;
            ModuleController m = null;
            var point = Vector3.zero;
            if (aimed)
            {
                point = hit.point;
                var shell = hit.collider.GetComponentInParent<ShellPiece>();
                if (shell != null && shell.Module != null && shell.Kind == ShellKind.Roof)
                    m = shell.Module;
                if (m == null)
                {
                    var platform = PlatformSystem.PlatformOf(hit.collider);
                    if (platform == null)
                    {
                        var fitting = hit.collider.GetComponentInParent<FittingController>();
                        if (fitting != null && fitting.Module == null && fitting.Platform != null)
                            platform = fitting.Platform;
                        else if (fitting != null && fitting.Kind == FittingKind.RoofHatch && fitting.Module != null)
                            m = fitting.Module;
                    }
                    if (platform != null && platform.Capped)
                        m = platform.Room;
                }
            }
            var own = HabitatSystem.PlayerModule;
            if (m == null && own != null)
            {
                m = own;
                if (!aimed || !own.Contains(point, 0.5f))
                {
                    var aim = Builder.GetAimTransform();
                    point = aim.position + aim.forward * 2.5f;
                }
            }
            if (m == null || !m.PoseIsReal)
            {
                LastResult = $"roof hatch: aiming at {(aimed ? $"'{hit.collider.name}'" : "nothing")}, no room";
                return Refuse(AimHint(FittingKind.RoofHatch), out reason);
            }
            if (own != null && own != m)
            {
                LastResult = $"roof hatch: in module {own.Id}, aiming at module {m.Id}";
                return Refuse("From inside, build the Roof Hatch in the ceiling of the room you stand in", out reason);
            }
            var local = m.LocalOf(point);
            var quadrants = new List<int> { 0, 1, 2, 3 };
            quadrants.Sort((a, b) => QuadrantDistance(local, a).CompareTo(QuadrantDistance(local, b)));
            PlacePosition = m.transform.position;
            PlaceRotation = m.transform.rotation * D.SideRotation(quadrants[0]);
            PlacementTarget = m.gameObject;   // Builder.TryPlace from outside parents the piece to this module's SubRoot
            var ghost = Builder.GetGhostModel();
            if (ghost != null)
                FittingController.ShowRoofHatch(ghost.transform, quadrants[0], false);
            LastResult = $"roof hatch: module {m.Id} quadrant {quadrants[0]}";
            // the room's rules
            if (!m.IsFinished)
                return Refuse("Finish the module first", out reason);
            if (m.Above != null || ModuleAt(m.transform.TransformPoint(new Vector3(0f, D.Storey, 0f)), false) != null)
                return Refuse("A module stands on this room: a Ladder Hatch joins two stacked rooms", out reason);
            var existing = RoofHatchOf(m);
            if (existing != null)
                return Refuse(existing.IsFinished ? "This room already has a Roof Hatch" : "A Roof Hatch is already being built in this room", out reason);
            if (DockBayController.BayAtPoint(m.transform.TransformPoint(new Vector3(0f, D.RoofTop + 0.5f, 0f))) != null)
                return Refuse("A Dock Bay's volume is over this roof: nothing is built into it", out reason);
            // the quadrant aimed at, or the next nearest that can take the opening
            string first = null;
            int pick = -1;
            foreach (int q in quadrants)
            {
                string why = RoofQuarterProblem(m, q);
                if (why == null)
                {
                    pick = q;
                    break;
                }
                if (first == null)
                    first = why;
            }
            int chosen = pick >= 0 ? pick : quadrants[0];
            PlaceRotation = m.transform.rotation * D.SideRotation(chosen);
            if (ghost != null)
                FittingController.ShowRoofHatch(ghost.transform, chosen, false);
            LastResult = $"roof hatch: module {m.Id} quadrant {chosen}" + (pick >= 0 && pick != quadrants[0] ? $" (aimed at {quadrants[0]}: {first})" : "");
            if (pick < 0)
                return Refuse(first + " (and no other quarter of this roof can take the hatch)", out reason);
            return true;
        }

        // why quadrant q of room m's roof cannot take the Roof Hatch, or null: the ladder's floor quarter open or taken,
        // something in the ladder's column or on the collar's place, a climb's exit blocked, the player on the collar
        private static string RoofQuarterProblem(ModuleController m, int q)
        {
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Module != m || f.Side < 0)
                    continue;
                if (f.Kind == FittingKind.Ladder && f.Side == q)
                    return "The Ladder Hatch from the room below opens in this quarter of the floor: the roof ladder would stand over it";
                if (System.Array.IndexOf(f.OpenQuarters, q) >= 0)
                    return f.Kind == FittingKind.Stairs ? "The Stairs from the room below come up in this quarter" : "This quarter of the floor is open: the roof ladder needs a floor to stand on";
                if (f.Kind == FittingKind.Stairs && System.Array.IndexOf(D.HalfQuadrants((f.Side + 2) % 4), q) >= 0)
                    return "The Stairs' top landing is on this quarter's edge";
            }
            var frame = m.transform.rotation * D.SideRotation(q);
            var origin = m.transform.position;
            var c = D.HatchCentre0;
            // the ladder's column, in the room: the opening and the climbing space beside it
            var columnCentre = origin + frame * new Vector3(c.x + 0.175f, (D.FloorTop + 0.1f + D.Ceiling - 0.05f) / 2f, c.z);
            var columnHalf = new Vector3(D.HatchHalf + 0.175f, (D.Ceiling - 0.05f - D.FloorTop - 0.1f) / 2f, D.HatchHalf);
            string inRoom = InTheWay(Physics.OverlapBox(columnCentre, columnHalf, frame, ~0, QueryTriggerInteraction.Ignore), true);
            if (inRoom != null)
                return $"{inRoom} stands under this quarter of the roof, where the ladder goes: move it first";
            // the collar's place on the roof
            float collar = RoofHatchUse.CollarHalf;
            var collarCentre = origin + frame * new Vector3(c.x, D.RoofTop + 0.30f, c.z);
            var collarHalf = new Vector3(collar + 0.02f, 0.25f, collar + 0.02f);
            // the player standing there (his origin about 1.65 m over his feet)
            var player = Player.main;
            if (player != null)
            {
                var p = Quaternion.Inverse(frame) * (player.transform.position - origin);
                if (Mathf.Abs(p.x - c.x) < collar + 0.35f && Mathf.Abs(p.z - c.z) < collar + 0.35f && p.y > D.RoofTop - 0.1f && p.y < D.RoofTop + 2.3f)
                    return "Step off that part of the roof first: the hatch's collar goes where you stand";
            }
            foreach (var hitCollider in Physics.OverlapBox(collarCentre, collarHalf, frame, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hitCollider == null || hitCollider.GetComponentInParent<Player>() != null || hitCollider.GetComponentInParent<ShellPiece>() != null)
                    continue;
                var piece = hitCollider.GetComponent<PlatformPiece>();
                if (piece != null && piece.Part == PlatformPart.Deck)
                    continue;
                var body = hitCollider.attachedRigidbody;
                if (body != null && !body.isKinematic)
                    continue;
                if (hitCollider.gameObject.layer == LayerID.TerrainCollider)
                    return "The sea floor is over this part of the roof";
                if (piece != null)
                    return "A Base Platform's leg stands on this part of the roof";
                var vehicle = hitCollider.GetComponentInParent<Vehicle>();
                if (vehicle != null)
                    return $"The {vehicle.GetName()} is on this part of the roof";
                var fitting = hitCollider.GetComponentInParent<FittingController>();
                if (fitting != null)
                    return $"A {fitting.Name} stands on this part of the roof: remove it first";
                return $"{ThingName(hitCollider.gameObject)} is on this part of the roof: move it first";
            }
            // a Railing on the cap (any state: an unfinished one has no collider yet) over the collar or the roof exit
            var cap = PlatformSystem.CapOn(m);
            if (cap != null)
                foreach (var f in FittingController.All)
                {
                    if (f == null || f.Kind != FittingKind.Railing || f.Module != null || f.Platform != cap)
                        continue;
                    DeckRailBox(cap, f, out var rc, out var rh, out var rr);
                    int clash = RoofHatchClash(origin, frame, rc, rh, rr);
                    if (clash == 1)
                        return "A Railing stands on this part of the roof: remove it first";
                    if (clash == 2)
                        return "A Railing stands where the hatch would let you off on the roof: remove it first";
                }
            // where the climbs let the player off
            string roofExit = RoofHatchUse.ExitBlocked(null, origin, frame, true);
            if (roofExit != null)
                return $"{char.ToUpper(roofExit[0])}{roofExit.Substring(1)} stands where the hatch lets you off on the roof";
            string roomExit = RoofHatchUse.ExitBlocked(null, origin, frame, false);
            if (roomExit != null)
                return $"{roomExit} stands where the ladder lets you off in the room: move it first";
            return null;
        }

        // Review of 40a95b7: does an upright box (a deck railing's room) meet the collar (1) or the room where the climb
        // up lets the player off on the roof (2) of a Roof Hatch at (origin: the room's, frame: its quadrant frame)? 0: no
        internal static int RoofHatchClash(Vector3 origin, Quaternion frame, Vector3 centre, Vector3 half, Quaternion rotation)
        {
            var c = D.HatchCentre0;
            float collar = RoofHatchUse.CollarHalf, top = FittingPrefab.RoofHatchCollarTop;
            if (UprightBoxesOverlap(centre, half, rotation, origin + frame * new Vector3(c.x, (D.RoofTop + top) / 2f, c.z),
                new Vector3(collar, (top - D.RoofTop) / 2f, collar), frame))
                return 1;
            var e = RoofHatchUse.ExitLocal(true);
            if (UprightBoxesOverlap(centre, half, rotation, origin + frame * new Vector3(e.x, D.RoofTop + 1.0f, e.z), new Vector3(0.4f, 0.95f, 0.4f), frame))
                return 2;
            return 0;
        }

        // a deck railing's room, as PlatformRailingProblem measures it (from its saved segment, not its drawn pose)
        private static void DeckRailBox(PlatformController deck, FittingController f, out Vector3 centre, out Vector3 half, out Quaternion rotation)
        {
            var dir = (f.FarWorld - f.NodeWorld).normalized;
            var node = f.NodeWorld + deck.transform.up * D.FloorTop;
            rotation = Quaternion.LookRotation(dir, Vector3.up);
            centre = node + dir * (D.Half / 2f) + Vector3.up * (D.RailingColliderHeight / 2f + 0.02f);
            half = new Vector3(D.RailingHalfThick + 0.02f, D.RailingColliderHeight / 2f, D.Half / 2f - 0.05f);
        }

        // the Roof Hatch of room m, any state: the one HabitatSystem keeps, else any whose Resolve put it in m, else one
        // placed at m's origin and not resolved yet
        internal static FittingController RoofHatchOf(ModuleController m)
        {
            if (m == null)
                return null;
            if (m.RoofHatch != null)
                return m.RoofHatch;
            foreach (var f in FittingController.All)
                if (f != null && f.Kind == FittingKind.RoofHatch && (f.Module == m || (f.Module == null && (f.transform.position - m.transform.position).sqrMagnitude < 0.01f)))
                    return f;
            return null;
        }
    }
}
#endif
