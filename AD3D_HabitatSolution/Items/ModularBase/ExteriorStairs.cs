#if SN
using Nautilus.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // Stage 7 (stage7-report.md): the Exterior Stairs, a straight flight from the free edge of a Base Platform's deck down
    // to what is below it. Saved as its own global object with nothing but its pose (the platform's rule): which deck,
    // side and half it comes down from, how many risers it has, the half-way landing and its leg are all read back from
    // where it stands and measured again, as the platform's legs are.
    //
    // The STAIRS FRAME (the piece's own): origin on the side's cell line at the middle of the half (the deck railings'
    // halves: 1.25 m either way of the side's middle), at the deck top; +Z outward and down the flight, +X across it.
    // The pitch is the interior stairs' (riser 0.25, going 0.3429: 36.1 degrees). The first riser drops at Nosing (0.15
    // past the cell line: the rim and its band reach 0.068, a corner drum at a lone outer corner 0.13, both inside the
    // top unit's bracket). Riser i (1 .. N) has its top at y -0.25 (i - 1), z PivotZ(i); the tread after it is a step
    // (Going), the half-way landing (after riser 14 on a flight of more than 14) or, after the last, the foot plate.
    public static class ExteriorStairsLayout
    {
        public const float Riser = 0.25f, Going = 0.3429f;
        public const float Nosing = 0.15f;
        public const float HalfWidth = D.StepsWidth / 2f, RailThick = D.StepsRailThick, Outer = HalfWidth + RailThick;
        // the handrail (the kit's fix pass, 1cafb9ed): a 75 mm tube, its axis at x +-RailX and RailHeight over the
        // nosing line, its top RailTop over it; the stringers x StringerIn .. Outer
        public const float RailX = 0.67f, RailHeight = 0.88f, RailTube = 0.075f, RailTop = 0.927f, StringerIn = 0.585f;
        // the landing's slab: the kit's first model has its plate 0.24 deep (y -0.49 .. -0.25 about the pivot); the leg
        // starts under it
        public const float LandingLength = 0.90f, LandingThick = 0.24f, PlateThick = 0.105f;
        // the landing's side beams reach this far under its top at its far end (the kit: y -0.60 about its pivot)
        public const float LandingBeams = 0.35f;
        // the foot plate (the art review's fix pass): wider than the flight, x +-PlateHalf, PlateLength out from its
        // riser (its slab from 0.02, PlateThick deep); its handrails run FootRailLength from its riser down to its
        // newels (at x +-RailX, radius FootNewelRadius, FootNewelTop over the plate); four feet (radius FootRadius) at
        // x +-FootX, z FootZ0 and FootZ1, FootDrop under the plate's top
        public const float PlateLength = 1.40f, PlateHalf = 1.10f, FootRailLength = 0.40f;
        public const float FootNewelRadius = 0.12f, FootNewelTop = 1.05f;
        public const float FootRadius = 0.168f, FootX = 0.81f, FootZ0 = 0.34f, FootZ1 = 1.09f;
        // the top unit's slim newels on the deck railing's line, on the handrail's axis (x +-NewelX; kit fix pass 2,
        // 56913994: shaft r 0.089, the domed cap r NewelRadius from 1.16, their top NewelTop), the wing rail one tube
        // (WingTube) at WingRailY from the newel's axis out (WingLength), and the bracket over the rim's face, x
        // +-BracketHalf (clear of the drums at an edge joint), down to BracketBottom: it is cut out of a lone corner's leg
        // drum, which is left out beside a flight (CutsDrum)
        public const float NewelX = RailX, NewelZ = -D.DeckRailInset, NewelRadius = 0.093f, NewelTop = 1.19f;
        public const float WingRailY = 1.075f, WingTube = 0.0724f;
        public const float BracketHalf = 0.98f, BracketBottom = -0.55f;
        // EX_StairsWing (kit only): the +X wing rail, a round tube exactly 1 m along +X from its pivot (the kit has it
        // about its own origin; placed at (NewelX, WingRailY, WingZ)), scaled in x to its derived length (WingLength)
        // and turned half round for -X. Its tip goes WingIntoPost short of the axis of a deck railing's post standing
        // at that end of the half (into the post, as the railing's own top rail); there is none (length 0, the frame
        // hidden, no collider) at a corner whose next side carries a flight too; else it goes to WingEnd
        public const float WingIntoPost = 0.02f;
        // EX_StairsPost (kit only): the handrail's posts, both sides in one part about a step's pivot, PostZ past it; on
        // the steps nearest even divisions of each run between its real supports, about every PostGap: the top newels
        // (NewelZ), the landing's posts (LandingPostZ0 and 1 past its riser), the foot's newels (FootRailLength past its)
        public const int MaxPosts = 8;
        public const float PostZ = 0.17f, PostGap = 1.25f, LandingPostZ0 = 0.12f, LandingPostZ1 = 0.78f;
        // PF_LegDrum's radius (the kit: 0.538): a drum this close to the top unit's bracket is left out
        public const float DrumRadius = 0.54f;
        // the foot plate's feet reach this far under its top: the flight ends at the first riser whose plate meets the
        // ground there (the feet may sink into it by up to a riser more)
        public const float FootDrop = 0.25f;
        public const int MaxRisers = 28, LandingAfter = 14;
        public const int MaxSteps = MaxRisers - 2;                 // step units: every riser but the last and the landing's
        public const float HalfOffset = D.Half / 2f;               // the half's middle from the side's middle
        // the wing rails from the newels along the deck's railing line (2.38) towards the half's ends: clear of the
        // node post (1.25) and of the corner post of the next side's railing (1.13 at a corner)
        public const float WingEnd = 1.02f, WingZ = -D.DeckRailInset;
        public const float Headroom = 2.0f;                        // what the flight keeps clear over its treads
        public const float ThresholdBack = -D.RimWidth;            // the top unit from the rim's inner edge

        public static bool HasLanding(int n) => n > LandingAfter;

        public static float TreadLength(int i, int n) => i >= n ? PlateLength : i == LandingAfter && HasLanding(n) ? LandingLength : Going;

        public static float PivotZ(int i, int n)
        {
            float z = Nosing;
            for (int j = 1; j < i; j++)
                z += TreadLength(j, n);
            return z;
        }

        // The risers whose step carries a post (EX_StairsPost) on a flight of n, by distance (the art re-check): each run
        // of steps (risers a .. b, from the top unit to the landing, from the landing to the foot) between its real
        // supports z0 .. z1 is cut into round(L / PostGap) even gaps, a post on the step nearest each division. The
        // widest gap on 2 .. 28 risers is 1.60 (1.70 on 4 risers, which has none); at most 6 posts (28 risers)
        public static List<int> PostRisers(int n)
        {
            var list = new List<int>();
            if (n <= 1)
                return list;
            bool landing = HasLanding(n);
            void Run(int a, int b, float z0, float z1)
            {
                float length = z1 - z0;
                int gaps = Mathf.Max(1, Mathf.RoundToInt(length / PostGap));
                for (int k = 1; k < gaps && list.Count < MaxPosts; k++)
                {
                    float at = z0 + k * length / gaps;
                    int best = -1;
                    float bestDistance = float.MaxValue;
                    for (int i = a; i <= b; i++)
                    {
                        float d = Mathf.Abs(PivotZ(i, n) + PostZ - at);
                        if (d < bestDistance && !list.Contains(i))
                        {
                            best = i;
                            bestDistance = d;
                        }
                    }
                    if (best > 0)
                        list.Add(best);
                }
            }
            float foot = PivotZ(n, n) + FootRailLength;
            if (landing)
            {
                float at = PivotZ(LandingAfter, n);
                Run(1, LandingAfter - 1, NewelZ, at + LandingPostZ0);
                Run(LandingAfter + 1, n - 1, at + LandingPostZ1, foot);
            }
            else
                Run(1, n - 1, NewelZ, foot);
            return list;
        }

        // The wing rail's length on the end sx (+1 or -1) of a flight at (origin, rotation) (see WingIntoPost): from where
        // the railings' posts and the other flights really are; derived again in every Apply, which a railing or a flight
        // built or taken down brings (PlatformSystem.Recompute: DeriveRailings, then MarkAllDirty)
        public static float WingLength(Vector3 origin, Quaternion rotation, int sx, ExteriorStairsController self, out string why)
        {
            var inverse = Quaternion.Inverse(rotation);
            float tip = float.MaxValue;
            // a deck railing's post on the wing's line past the newel, within the half's end (the node post at the
            // side's middle 1.25, a corner post at 1.13 .. 1.37): the tip sinks into it, WingIntoPost short of its axis.
            // A deck railing's origin (so its drawn ends) is FloorTop under its deck's top (BuilderSnapPlatform.RailOrigin,
            // on every deck), the flight's origin at the deck's top
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Kind != FittingKind.Railing || f.Module != null || f.Platform == null || !f.IsFinished)
                    continue;
                for (int end = 0; end < 2; end++)
                {
                    if (!(end == 0 ? f.ShowNearPost : f.ShowFarPost))
                        continue;
                    var l = inverse * ((end == 0 ? f.DrawnNodeWorld : f.DrawnFarWorld) - origin);
                    if (Mathf.Abs(l.y + D.FloorTop) < 0.1f && Mathf.Abs(l.z - WingZ) < 0.05f && l.x * sx > NewelX + 0.1f && l.x * sx < HalfOffset + 0.2f)
                        tip = Mathf.Min(tip, l.x * sx - WingIntoPost);
                }
            }
            if (tip < float.MaxValue)
            {
                why = "into a railing's post";
                return tip - NewelX;
            }
            // a flight on the next side at the same outer corner (its wing line, z WingZ in its frame, meets this one at
            // the corner): no wing on this end, the newel's cap ends the handrail (the art re-check: two short stubs
            // read as cut-off rail ends). The two newels close the corner by themselves (their colliders 0.39 apart,
            // the player's capsule 0.6 across)
            var corner = origin + rotation * new Vector3(sx * (HalfOffset - D.DeckRailInset), 0f, WingZ);
            foreach (var e in ExteriorStairsController.All)
            {
                if (e == null || e == self || !e.PoseIsReal || Mathf.Abs(e.transform.position.y - origin.y) > 0.05f)
                    continue;
                if (Mathf.Abs(Vector3.Dot(e.transform.rotation * Vector3.forward, rotation * Vector3.forward)) > 0.1f)
                    continue;
                var c = Quaternion.Inverse(e.transform.rotation) * (corner - e.transform.position);
                if (Mathf.Abs(c.z - WingZ) < 0.05f && Mathf.Abs(Mathf.Abs(c.x) - (HalfOffset - D.DeckRailInset)) < 0.05f)
                {
                    why = "a flight on the next side at this corner";
                    return 0f;
                }
            }
            why = "alone";
            return WingEnd - NewelX;
        }

        public static float PivotY(int i) => -Riser * (i - 1);
        public static float TreadTop(int i) => -Riser * i;

        // the landing's leg: its pivot at the landing's underside, at the landing's middle
        public static Vector3 LegSpot(int n) => new Vector3(0f, TreadTop(LandingAfter) - LandingThick, PivotZ(LandingAfter, n) + LandingLength / 2f);

        // ---------------------------------------------------------------- measuring

        public struct Measure
        {
            public int Risers;          // 0: none (Problem says why, or Waiting)
            public string Ground;       // what the foot plate stands on
            public float LegLength;     // under the half-way landing (PlatformController.LegNone: no landing)
            public string LegGround;
            public bool Waiting;        // the world under it is not loaded yet
            public string Problem;
            // with "the ground rises" (Problem; Risers 0): the riser where ground was first found, Ground and the leg
            // measured for it; what a built flight that has no length yet draws (ExteriorStairsController.Remeasure)
            public int Fallback;
        }

        private static readonly float[] FootXs = { -(PlateHalf - 0.1f), 0f, PlateHalf - 0.1f };
        private static readonly float[] FootZs = { 0.1f, PlateLength / 2f, PlateLength - 0.1f };
        // the casts' shared buffers (main thread only; the builder snap and the controllers' Update)
        private static readonly RaycastHit[] RayBuffer = new RaycastHit[64];
        private static readonly Collider[] OverlapBuffer = new Collider[256];

        // Walks the foot outward riser by riser: the flight ends at the first riser whose foot plate meets what counts as
        // ground (the legs' rule, PlatformSystem.CountsAsGround: terrain, a vanilla piece, another deck; and a room's
        // roof) at its feet; within MaxRisers, else none. Waits while the world there is not loaded (TerrainBuilt).
        public static Measure Find(Vector3 origin, Quaternion rotation)
        {
            var m = new Measure { LegLength = PlatformController.LegNone, Ground = "nothing", LegGround = "" };
            float deck = origin.y;
            for (int k = 1; k <= MaxRisers; k++)
            {
                float z0 = PivotZ(k, k), top = deck + TreadTop(k);
                float best = float.NegativeInfinity;
                string what = null;
                foreach (float x in FootXs)
                    foreach (float dz in FootZs)
                    {
                        var p = origin + rotation * new Vector3(x, 0f, z0 + dz);
                        if (!PlatformSystem.TerrainBuilt(new Vector3(p.x, deck, p.z), 0.5f, Riser * k + FootDrop + 0.5f))
                        {
                            m.Waiting = true;
                            m.Problem = "The sea floor under the stairs has not loaded yet: wait a moment, or come closer";
                            return m;
                        }
                        if (GroundTop(p, deck + 0.3f, top - FootDrop - 0.05f, out float y, out string w) && y > best)
                        {
                            best = y;
                            what = w;
                        }
                    }
                if (best >= top - FootDrop)
                {
                    if (best > top + Riser)
                    {
                        m.Problem = "The ground rises in front of the stairs: there is no level place for their foot";
                        m.Fallback = k;
                    }
                    else
                        m.Risers = k;
                    m.Ground = what;
                    break;
                }
            }
            int length = m.Risers > 0 ? m.Risers : m.Fallback;
            if (length == 0)
            {
                m.Problem = $"Nothing to come down onto within {MaxRisers} steps ({MaxRisers * Riser:0} m) under this edge";
                return m;
            }
            if (HasLanding(length))
            {
                // the landing's leg, measured as a platform's: from its underside down (PlatformSystem.GroundUnder takes
                // a deck top DeckThick over the underside)
                var spot = origin + rotation * (LegSpot(length) + new Vector3(0f, D.DeckThick, 0f));
                if (!PlatformSystem.ColumnBuilt(spot))
                {
                    m.Waiting = true;
                    m.Problem = "The sea floor under the stairs' landing has not loaded yet: wait a moment, or come closer";
                    return m;
                }
                m.LegLength = PlatformSystem.GroundUnder(null, spot, out m.LegGround);
            }
            return m;
        }

        // the highest point that counts as ground on a vertical line from "from" down to "to", and what it is; a terrain
        // surface over "from" (a slope rising across the flight, the ray starting inside it) is found from 4.5 m over the
        // deck as PlatformSystem's TerrainInDeck does, and with its overhang test: not when a ray up from "from" meets
        // the terrain first (the underside of a rock overhang over open water; from inside the terrain, a buried
        // spot, it meets nothing: mesh colliders are hit from their front only)
        private static bool GroundTop(Vector3 p, float from, float to, out float y, out string what)
        {
            y = float.NegativeInfinity;
            what = null;
            var start = new Vector3(p.x, from, p.z);
            int mask = ~((1 << LayerID.Player) | (1 << LayerID.Trigger));
            var hits = RayBuffer;
            int count = Physics.RaycastNonAlloc(start, Vector3.down, hits, from - to, mask, QueryTriggerInteraction.Ignore);
            if (count >= hits.Length)
            {
                // a full buffer is an arbitrary subset: this call asks again, allocating
                hits = Physics.RaycastAll(start, Vector3.down, from - to, mask, QueryTriggerInteraction.Ignore);
                count = hits.Length;
            }
            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                var c = hit.collider;
                if (c == null || c.isTrigger || hit.point.y <= y)
                    continue;
                var shell = c.GetComponentInParent<ShellPiece>();
                if (shell != null && shell.Module != null)
                {
                    y = hit.point.y;
                    what = PlatformSystem.RoofName(shell.Module);
                    continue;
                }
                if (c.gameObject.layer != LayerID.TerrainCollider && !PlatformSystem.CountsAsGround(c))
                    continue;
                y = hit.point.y;
                what = GroundName(c);
            }
            int terrain = 1 << LayerID.TerrainCollider;
            if (Physics.Raycast(new Vector3(p.x, from + 4.2f, p.z), Vector3.down, out var high, 4.2f, terrain, QueryTriggerInteraction.Ignore)
                && high.point.y > y)
            {
                float up = high.point.y - from - 0.02f;
                bool overhang = up > 0f && Physics.Raycast(new Vector3(p.x, from, p.z), Vector3.up, up, terrain, QueryTriggerInteraction.Ignore);
                if (!overhang)
                {
                    y = high.point.y;
                    what = "the sea floor";
                }
            }
            return what != null;
        }

        private static string GroundName(Collider c)
        {
            if (c.gameObject.layer == LayerID.TerrainCollider)
                return "the sea floor";
            var piece = c.GetComponent<PlatformPiece>();
            if (piece != null && piece.Platform != null)
                return $"the deck of Base Platform {piece.Platform.Id}";
            if (c.GetComponentInParent<global::Base>() != null)
                return "a seabase";
            var identifier = c.GetComponentInParent<PrefabIdentifier>();
            return $"'{(identifier != null ? identifier.name : c.name).Replace("(Clone)", "")}'";
        }

        // ---------------------------------------------------------------- the room it takes

        // The flight's boxes in the stairs frame (centre, half extents), each upright: over every tread the room the
        // player walks in (from a little under it, clear of the ground the flight stops over, up to Headroom), over the
        // landing and the plate from just over their tops; with "whole" the top unit and the structure under the treads
        // too (what another piece must keep clear of)
        public static List<(Vector3 centre, Vector3 half)> Boxes(int n, bool whole)
        {
            var list = new List<(Vector3, Vector3)>();
            // the top unit from its wing rails' line out (the threshold plate behind it lies flat on the rim): flights on
            // the two sides of a corner keep clear of each other
            if (whole)
            {
                list.Add(Box(-WingEnd, WingEnd, WingZ - 0.04f, Nosing, BracketBottom - 0.01f, D.RailingColliderHeight));
                // the newels behind that line (over the rim), within the flight's width
                list.Add(Box(-NewelX - NewelRadius, NewelX + NewelRadius, NewelZ - NewelRadius, WingZ - 0.04f, 0f, NewelTop));
            }
            for (int i = 1; i <= n; i++)
            {
                float z0 = PivotZ(i, n), z1 = z0 + TreadLength(i, n), t = TreadTop(i);
                bool flat = i == n || (i == LandingAfter && HasLanding(n));
                // the walk room over the foot plate starts a riser over it: the ground may come up round the plate by
                // that much (Find), the feet sunk in it. The landing's beams reach LandingBeams under its top.
                float bottom = whole ? t - (i == n ? FootDrop : flat ? LandingBeams : 0.60f) : i == n ? t + Riser + 0.02f : flat ? t + 0.05f : t - 0.20f;
                float x = i == n ? PlateHalf : Outer;
                // whole: up to the handrail's top at the tread's riser (RailTop over its nosing line, a riser over t)
                list.Add(Box(-x, x, z0, z1, bottom, t + (whole ? Riser + RailTop : Headroom)));
            }
            return list;
        }

        private static (Vector3, Vector3) Box(float x0, float x1, float z0, float z1, float y0, float y1) =>
            (new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, (z0 + z1) / 2f), new Vector3((x1 - x0) / 2f, (y1 - y0) / 2f, (z1 - z0) / 2f));

        // What a flight of n risers at (origin, rotation) would run into, in the player's terms, or null: a room, a
        // deck, a Dock Bay's volume, a vehicle, a vanilla piece, the sea floor rising into it, anything built. Not the
        // deck it comes down from, not these stairs themselves, not fish or loose items.
        public static string InTheWay(Vector3 origin, Quaternion rotation, int n, PlatformController own, ExteriorStairsController self, bool ignorePlayer)
        {
            var top = Box(-WingEnd - 0.05f, WingEnd + 0.05f, ThresholdBack, Nosing, 0.03f, Headroom);
            foreach (var (c, h) in new[] { top }.Concat(Boxes(n, false)))
            {
                var centre = origin + rotation * c;
                var bay = DockBayController.BayOverlapping(centre, h, rotation);
                if (bay != null)
                    return $"Dock Bay {bay.Id} (its berths and the room over them stay clear)";
                var found = OverlapBuffer;
                int count = Physics.OverlapBoxNonAlloc(centre, h, found, rotation, ~(1 << LayerID.Trigger), QueryTriggerInteraction.Ignore);
                if (count >= found.Length)
                {
                    // a full buffer is an arbitrary subset: this box asks again, allocating
                    found = Physics.OverlapBox(centre, h, rotation, ~(1 << LayerID.Trigger), QueryTriggerInteraction.Ignore);
                    count = found.Length;
                }
                for (int i = 0; i < count; i++)
                {
                    var col = found[i];
                    if (col == null || col.isTrigger)
                        continue;
                    if (col.GetComponentInParent<Player>() != null)
                    {
                        if (!ignorePlayer)
                            return "you";
                        continue;
                    }
                    var stairs = col.GetComponentInParent<ExteriorStairsController>();
                    if (stairs != null)
                    {
                        if (stairs == self)
                            continue;
                        return "other Exterior Stairs";
                    }
                    var piece = col.GetComponent<PlatformPiece>();
                    if (piece != null)
                    {
                        if (piece.Platform == own)
                            continue;
                        return "a Base Platform";
                    }
                    if (col.GetComponentInParent<ShellPiece>() != null || col.GetComponent<MembraneBlockerTag>() != null)
                        return "a Habitat Module";
                    if (col.gameObject.layer == LayerID.TerrainCollider)
                        return "the sea floor (it rises into the flight)";
                    var vehicle = col.GetComponentInParent<Vehicle>();
                    if (vehicle != null)
                        return $"the {vehicle.GetName()}";
                    var sub = col.GetComponentInParent<SubRoot>();
                    if (sub != null && sub.isCyclops)
                        return "the Cyclops";
                    if (col.GetComponentInParent<global::Base>() != null)
                        return "a seabase";
                    if (col.GetComponentInParent<DoorStepsTag>() != null)
                        return "the steps of a Bubble Door";
                    var fitting = col.GetComponentInParent<FittingController>();
                    if (fitting != null)
                        return fitting.Platform == own && own != null ? "a Railing on this platform" : $"a {fitting.Name}";
                    if (col.GetComponentInParent<Creature>() != null || col.GetComponentInParent<Pickupable>() != null)
                        continue;
                    var body = col.attachedRigidbody;
                    if (body != null && !body.isKinematic)
                        continue;
                    var tag = col.GetComponentInParent<TechTag>();
                    if (tag != null && tag.type != TechType.None && Language.main != null)
                        return $"'{Language.main.Get(tag.type)}'";
                    var identifier = col.GetComponentInParent<PrefabIdentifier>();
                    return $"'{(identifier != null ? identifier.name : col.name).Replace("(Clone)", "")}'";
                }
            }
            return null;
        }
    }

    // The prefab, made in code in the stairs frame:
    //
    //   Habitat_ExteriorStairs   PrefabIdentifier, TechTag, LargeWorldEntity(Global), Constructable, SkyApplier,
    //                            ExteriorStairsController. No SubRoot: outdoors.
    //     Model                  EX_StairsTop at the origin; MaxSteps EX_StairsStep units (Step_0 ..), one
    //                            EX_StairsLanding and one EX_StairsFoot, hidden until placed by the controller (Pose)
    //                            at their risers; the landing's leg (the platform's PF_LegTop / PF_LegShaft / PF_LegFoot
    //                            under LegFrame, posed as a platform leg); the builder's aim target over the threshold
    //     BuildGuard             holds the build short of the end while the player stands in the flight
    // All the units are in the prefab (never made later), so the SkyApplier has every renderer. No static collider in
    // the model: the ramps, landings and handrails are made by the controller once it is finished (StairsColliders).
    public static class ExteriorStairsPrefab
    {
        public const string LandingName = "Landing", FootName = "Foot", LegFrameName = "LegFrame";
        public static string StepName(int u) => "Step_" + u;
        public static string PostName(int u) => "Post_" + u;
        public static string WingName(int sx) => sx > 0 ? "WingPlus" : "WingMinus";

        public static GameObject Build(string classId, TechType techType)
        {
            var root = ModularBaseSystem.NewPrefabRoot(classId);   // inactive; destroyed if the build throws
            PrefabUtils.AddBasicComponents(root, classId, techType, LargeWorldEntity.CellLevel.Global);
            var model = PlatformPrefab.Child(root.transform, "Model");
            var controller = root.AddComponent<ExteriorStairsController>();
            controller.Model = model;

            ModuleParts.Create(ModuleParts.StairsTop, model, -1, out _);
            for (int u = 0; u < ExteriorStairsLayout.MaxSteps; u++)
            {
                var step = ModuleParts.Create(ModuleParts.StairsStep, model, -1, out _);
                step.name = StepName(u);
                step.SetActive(false);
            }
            var landing = ModuleParts.Create(ModuleParts.StairsLanding, model, -1, out _);
            landing.name = LandingName;
            landing.SetActive(false);
            var foot = ModuleParts.Create(ModuleParts.StairsFoot, model, -1, out _);
            foot.name = FootName;
            foot.SetActive(false);
            // the handrail's posts (EX_StairsPost, both sides in one part, about a step's pivot): kit only, no plain-box
            // stand-in; placed by Pose on the risers PostRisers gives
            if (ModuleParts.HasArt(ModuleParts.StairsPost))
                for (int u = 0; u < ExteriorStairsLayout.MaxPosts; u++)
                {
                    var post = ModuleParts.Create(ModuleParts.StairsPost, model, -1, out _);
                    post.name = PostName(u);
                    post.SetActive(false);
                }
            // the wing rails (EX_StairsWing, the +X one in the kit): kit only (the plain top has its own bar); each in a
            // frame with its origin on the newel's axis at the rail's height, turned half round for -X, scaled in x by
            // Pose
            if (ModuleParts.HasArt(ModuleParts.StairsWing))
                foreach (int sx in new[] { -1, 1 })
                {
                    var wing = PlatformPrefab.Child(model, WingName(sx));
                    wing.localPosition = new Vector3(sx * ExteriorStairsLayout.NewelX, ExteriorStairsLayout.WingRailY, ExteriorStairsLayout.WingZ);
                    wing.localRotation = sx > 0 ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
                    var part = ModuleParts.Create(ModuleParts.StairsWing, wing, -1, out _).transform;
                    // the kit has the tube about its own origin (56913994); were it modelled in place, Create's copy
                    // would carry that offset: taken back, so the frame's origin is the tube's start either way
                    if (part.childCount > 0)
                        part.localPosition = -part.GetChild(0).localPosition;
                }
            // the landing's leg: LegFrame at the landing's underside plus DeckThick (PlatformController.PoseLeg puts the
            // leg's pivot DeckThick under its parent's origin)
            var legFrame = PlatformPrefab.Child(model, LegFrameName);
            var leg = PlatformPrefab.Child(legFrame, PlatformPrefab.LegName);
            leg.localPosition = new Vector3(0f, -D.DeckThick, 0f);
            PlatformPrefab.Part(ModuleParts.PlatformLegTop, leg, -1, PlatformPrefab.PlainLegTop);
            var shaft = PlatformPrefab.Child(leg, PlatformPrefab.ShaftName);
            shaft.localPosition = new Vector3(0f, -D.LegTopHeight, 0f);
            PlatformPrefab.Part(ModuleParts.PlatformLegShaft, shaft, -1, PlatformPrefab.PlainLegShaft);
            var legFoot = PlatformPrefab.Child(leg, PlatformPrefab.FootName);
            legFoot.localPosition = new Vector3(0f, -1f, 0f);
            PlatformPrefab.Part(ModuleParts.PlatformLegFoot, legFoot, -1, PlatformPrefab.PlainLegFoot);
            legFrame.gameObject.SetActive(false);

            // what the builder aims at before the flight has its colliders (and always): the threshold over the rim, a
            // Useable trigger 3 cm proud of it
            var aim = new GameObject("AimTarget");
            aim.transform.SetParent(model, false);
            aim.layer = LayerID.Useable;
            var box = aim.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, 0.02f, (ExteriorStairsLayout.ThresholdBack + ExteriorStairsLayout.Nosing) / 2f);
            box.size = new Vector3(2f * ExteriorStairsLayout.Outer, 0.08f, ExteriorStairsLayout.Nosing - ExteriorStairsLayout.ThresholdBack);

            var constructable = PrefabUtils.AddConstructable(root, techType, ConstructableFlags.Ground | ConstructableFlags.Outside, model.gameObject);
            constructable.forceUpright = true;
            constructable.allowedUnderwater = true;
            constructable.placeMinDistance = 1f;
            constructable.placeMaxDistance = 15f;
            constructable.placeDefaultDistance = 5f;
            controller.Constructable = constructable;

            var sky = root.AddComponent<SkyApplier>();
            sky.renderers = model.GetComponentsInChildren<Renderer>(true);
            sky.anchorSky = Skies.Auto;
            controller.Sky = sky;

            // a child, so Constructable.SetState (it disables the root's behaviours) leaves it running
            var guard = new GameObject("BuildGuard");
            guard.transform.SetParent(root.transform, false);
            guard.AddComponent<ExteriorStairsGuard>().Stairs = controller;

            ModularBaseSystem.Log($"{classId} prefab built ({(ModuleParts.HasArt(ModuleParts.StairsStep) ? "kit parts where the kit has them, the rest plain boxes" : "plain boxes")}; {ModuleParts.KitState})");
            return root;
        }

        // The units at their risers for a flight of n (0: the top unit alone), the landing's leg "legLength" under it
        // (PlatformController.LegNone: none) and the wing rails wingMinus and wingPlus long (ExteriorStairsLayout
        // .WingLength). The model, its build copy or the builder's ghost.
        public static void Pose(Transform model, int n, float legLength, float wingMinus, float wingPlus)
        {
            if (model == null)
                return;
            foreach (int sx in new[] { -1, 1 })
            {
                var wing = model.Find(WingName(sx));
                float length = sx > 0 ? wingPlus : wingMinus;
                if (wing == null)
                    continue;
                // none (0): hidden, as at a corner whose next side carries a flight too
                if (length > 0.005f)
                    wing.localScale = new Vector3(length, 1f, 1f);
                Show(wing, length > 0.005f);
            }
            int u = 0;
            for (int i = 1; i < n; i++)
            {
                if (i == ExteriorStairsLayout.LandingAfter && ExteriorStairsLayout.HasLanding(n))
                    continue;
                var step = model.Find(StepName(u++));
                if (step == null)
                    continue;
                step.localPosition = new Vector3(0f, ExteriorStairsLayout.PivotY(i), ExteriorStairsLayout.PivotZ(i, n));
                Show(step, true);
            }
            for (; u < ExteriorStairsLayout.MaxSteps; u++)
                Show(model.Find(StepName(u)), false);
            bool landing = ExteriorStairsLayout.HasLanding(n);
            var landingUnit = model.Find(LandingName);
            if (landingUnit != null)
            {
                if (landing)
                    landingUnit.localPosition = new Vector3(0f, ExteriorStairsLayout.PivotY(ExteriorStairsLayout.LandingAfter), ExteriorStairsLayout.PivotZ(ExteriorStairsLayout.LandingAfter, n));
                Show(landingUnit, landing);
            }
            var posts = ExteriorStairsLayout.PostRisers(n);
            for (int p = 0; p < ExteriorStairsLayout.MaxPosts; p++)
            {
                var post = model.Find(PostName(p));
                if (post == null)
                    break;
                if (p < posts.Count)
                    post.localPosition = new Vector3(0f, ExteriorStairsLayout.PivotY(posts[p]), ExteriorStairsLayout.PivotZ(posts[p], n));
                Show(post, p < posts.Count);
            }
            var foot = model.Find(FootName);
            if (foot != null)
            {
                if (n > 0)
                    foot.localPosition = new Vector3(0f, ExteriorStairsLayout.PivotY(n), ExteriorStairsLayout.PivotZ(n, n));
                Show(foot, n > 0);
            }
            var frame = model.Find(LegFrameName);
            if (frame != null)
            {
                bool leg = landing && legLength > 0.005f;
                if (leg)
                {
                    frame.localPosition = ExteriorStairsLayout.LegSpot(n) + new Vector3(0f, D.DeckThick, 0f);
                    var pivot = frame.Find(PlatformPrefab.LegName);
                    PlatformController.PoseLeg(pivot, pivot != null ? pivot.Find(PlatformPrefab.ShaftName) : null, pivot != null ? pivot.Find(PlatformPrefab.FootName) : null,
                        Vector3.zero, legLength);
                }
                Show(frame, leg);
            }
        }

        private static void Show(Transform t, bool on)
        {
            if (t != null && t.gameObject.activeSelf != on)
                t.gameObject.SetActive(on);
        }

        // ---------------------------------------------------------------- the plain boxes (the parts table's sizes)

        // EX_StairsTop, EX_StairsStep, EX_StairsLanding, EX_StairsFoot (ModuleParts.Placeholder), each in its own frame
        public static void Plain(string part, KitMesh m)
        {
            const float w = ExteriorStairsLayout.HalfWidth, rx = ExteriorStairsLayout.RailX;
            const float riser = ExteriorStairsLayout.Riser, going = ExteriorStairsLayout.Going, rail = ExteriorStairsLayout.RailHeight;
            const float tube = ExteriorStairsLayout.RailTube;
            // the stringers' middle and width (StringerIn .. Outer)
            const float sx0 = (ExteriorStairsLayout.StringerIn + ExteriorStairsLayout.Outer) / 2f, st = ExteriorStairsLayout.Outer - ExteriorStairsLayout.StringerIn;
            switch (part)
            {
                case ModuleParts.StairsTop:
                {
                    float z0 = ExteriorStairsLayout.ThresholdBack, z1 = ExteriorStairsLayout.Nosing;
                    // the threshold over the rim (5 mm over the rim's top), the bracket over the rim's face, two newels
                    m.Box(ModuleParts.Walkway(), new Vector3(0f, -0.015f, (z0 + z1) / 2f), new Vector3(2f * w, 0.05f, z1 - z0));
                    float bottom = ExteriorStairsLayout.BracketBottom;
                    m.Box(ModuleParts.Navy(), new Vector3(0f, bottom / 2f, (0.070f + z1) / 2f), new Vector3(2f * ExteriorStairsLayout.BracketHalf, -bottom, z1 - 0.070f));
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        float nx = sx * ExteriorStairsLayout.NewelX, nz = ExteriorStairsLayout.NewelZ, d = 2f * ExteriorStairsLayout.NewelRadius;
                        m.Box(ModuleParts.Navy(), new Vector3(nx, (0.01f + ExteriorStairsLayout.NewelTop) / 2f, nz), new Vector3(d, ExteriorStairsLayout.NewelTop - 0.01f, d));
                        // the wing rail along the deck's railing line: one tube from the newel to WingEnd, no post
                        float a = ExteriorStairsLayout.NewelX, b = ExteriorStairsLayout.WingEnd, wt = ExteriorStairsLayout.WingTube;
                        m.Box(ModuleParts.Orange(), new Vector3(sx * (a + b) / 2f, ExteriorStairsLayout.WingRailY, ExteriorStairsLayout.WingZ), new Vector3(b - a, wt, wt));
                    }
                    break;
                }
                case ModuleParts.StairsStep:
                {
                    // the riser and the tread, both stringers and the handrail as segments of the slope (they meet the
                    // next unit's end to end: the units are one going and one riser apart, along the slope); the posts are
                    // EX_StairsPost's (kit only)
                    m.Box(ModuleParts.Orange(), new Vector3(0f, -riser / 2f, 0.01f), new Vector3(2f * w, riser, 0.02f));
                    m.Box(ModuleParts.Walkway(), new Vector3(0f, -riser - 0.02f, going / 2f), new Vector3(2f * w, 0.04f, going));
                    var slope = Quaternion.LookRotation(new Vector3(0f, -riser, going).normalized, Vector3.up);
                    float length = new Vector2(going, riser).magnitude;
                    var mid = new Vector3(0f, -riser / 2f, going / 2f);   // the middle of the nosing line's segment
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        var stringer = mid + new Vector3(sx * sx0, 0f, 0f) - slope * Vector3.up * 0.20f;
                        m.Box(ModuleParts.Navy(), Quaternion.Inverse(slope) * stringer, new Vector3(st, 0.30f, length), slope);
                        var handrail = mid + new Vector3(sx * rx, rail, 0f);
                        m.Box(ModuleParts.Orange(), Quaternion.Inverse(slope) * handrail, new Vector3(tube, tube, length), slope);
                    }
                    break;
                }
                case ModuleParts.StairsLanding:
                case ModuleParts.StairsFoot:
                {
                    bool landing = part == ModuleParts.StairsLanding;
                    float len = landing ? ExteriorStairsLayout.LandingLength : ExteriorStairsLayout.PlateLength;
                    float thick = landing ? ExteriorStairsLayout.LandingThick : ExteriorStairsLayout.PlateThick;
                    float top = -riser;
                    // the foot plate is wider than the flight (PlateHalf) and its rails run only FootRailLength
                    float pw = landing ? w : ExteriorStairsLayout.PlateHalf, railLen = landing ? len : ExteriorStairsLayout.FootRailLength;
                    m.Box(ModuleParts.Orange(), new Vector3(0f, -riser / 2f, 0.01f), new Vector3(2f * w, riser, 0.02f));
                    m.Box(ModuleParts.Walkway(), new Vector3(0f, top - 0.02f, len / 2f), new Vector3(2f * pw, 0.04f, len));
                    m.Box(ModuleParts.Navy(), new Vector3(0f, top - (0.04f + thick) / 2f, len / 2f), new Vector3(2f * pw, thick - 0.04f, len - 0.02f));
                    // the handrail drops one riser along its run (to the next flight's, or to the foot's newels)
                    var railSlope = Quaternion.LookRotation(new Vector3(0f, -riser, railLen).normalized, Vector3.up);
                    float railRun = new Vector2(railLen, riser).magnitude;
                    foreach (float sx in new[] { -1f, 1f })
                    {
                        // the side beam, the handrail, its posts (the landing's) or the foot's newel
                        m.Box(ModuleParts.Navy(), new Vector3(sx * sx0, top - thick / 2f, railLen / 2f), new Vector3(st, thick, railLen));
                        var handrail = new Vector3(sx * rx, rail - riser / 2f, railLen / 2f);
                        m.Box(ModuleParts.Orange(), Quaternion.Inverse(railSlope) * handrail, new Vector3(tube, tube, railRun), railSlope);
                        if (landing)
                            foreach (float pz in new[] { 0.12f, len - 0.12f })
                            {
                                float py = rail - riser * pz / len;
                                m.Box(ModuleParts.Navy(), new Vector3(sx * rx, (top + py) / 2f, pz), new Vector3(0.05f, py - top, 0.05f));
                            }
                        else
                        {
                            float d = 2f * ExteriorStairsLayout.FootNewelRadius, h = ExteriorStairsLayout.FootNewelTop;
                            m.Box(ModuleParts.Navy(), new Vector3(sx * rx, top + h / 2f, railLen), new Vector3(d, h, d));
                        }
                    }
                    if (!landing)
                    {
                        float fd = 2f * ExteriorStairsLayout.FootRadius, fh = ExteriorStairsLayout.FootDrop - thick;
                        foreach (float fx in new[] { -ExteriorStairsLayout.FootX, ExteriorStairsLayout.FootX })
                            foreach (float fz in new[] { ExteriorStairsLayout.FootZ0, ExteriorStairsLayout.FootZ1 })
                                m.Box(ModuleParts.Navy(), new Vector3(fx, top - thick - fh / 2f, fz), new Vector3(fd, fh, fd));
                    }
                    break;
                }
            }
        }
    }

    // One flight (see ExteriorStairsLayout). Unity note, as the platform's: Constructable.SetState disables every
    // MonoBehaviour on the root while the piece is not finished, so Update runs only on a finished flight;
    // OnConstructedChanged and CanDeconstruct are called either way.
    public class ExteriorStairsController : MonoBehaviour, IConstructable
    {
        public static readonly List<ExteriorStairsController> All = new List<ExteriorStairsController>();
        public const string CollidersName = "StairsColliders";

        // set by ExteriorStairsPrefab
        public Constructable Constructable;
        public Transform Model;
        public SkyApplier Sky;

        // read back from where it stands
        [NonSerialized] public PlatformController Platform;
        [NonSerialized] public int Side = -1, Half;
        // measured (ExteriorStairsLayout.Find), never saved
        [NonSerialized] public int Risers;
        [NonSerialized] public float LegLength = PlatformController.LegNone;
        [NonSerialized] public string Ground = "not measured", LegGround = "";
        [NonSerialized] public string Problem;     // why the flight was not measured again (it keeps its last), or null
        [NonSerialized] public bool Waiting;

        private bool _destroyed, _stateSeen, _measuredOnce, _problemWarned;
        private float _problemSince;
        private const float ProblemWarnAfter = 15f;
        private float _nextSecond, _nextMeasure, _waitingSince, _nextRefusalLog;
        // the wing rails' lengths (ExteriorStairsLayout.WingLength), derived in Apply
        private float _wingMinus = ExteriorStairsLayout.WingEnd - ExteriorStairsLayout.NewelX, _wingPlus = ExteriorStairsLayout.WingEnd - ExteriorStairsLayout.NewelX;
        private string _wingMinusWhy = "alone", _wingPlusWhy = "alone";
        private string _lastLine, _lastProblem, _lastRefusal, _colliderKey;

        public bool IsFinished => !_destroyed && Constructable != null && Constructable.constructed;
        public bool PoseIsReal => ModularBaseSystem.PoseIsReal(this, _stateSeen, false);
        public Transform BuildCopy => Model != null ? transform.Find(Model.name + "(Clone)") : null;

        public string FullId
        {
            get
            {
                var identifier = GetComponent<PrefabIdentifier>();
                return identifier != null && !string.IsNullOrEmpty(identifier.Id) ? identifier.Id : "";
            }
        }

        public string Id
        {
            get
            {
                var id = FullId;
                return id.Length > 0 ? id.Substring(0, Math.Min(8, id.Length)) : "(no id)";
            }
        }

        // ---------------------------------------------------------------- where a flight stands

        public static Vector3 HalfOrigin(PlatformController p, int s, int half) =>
            p.transform.position + p.transform.rotation * (D.SideRotation(s) * new Vector3(half * ExteriorStairsLayout.HalfOffset, 0f, D.Half));

        public static Quaternion HalfRotation(PlatformController p, int s) => p.transform.rotation * D.SideRotation(s);

        // which side and half of piece p a flight at this pose comes down from
        public static bool HalfOf(PlatformController p, Vector3 position, Quaternion rotation, out int side, out int half)
        {
            side = -1;
            half = 0;
            if (p == null)
                return false;
            for (int s = 0; s < 4; s++)
            {
                var r = HalfRotation(p, s);
                if (Quaternion.Angle(r, rotation) > 2f)
                    continue;
                var l = Quaternion.Inverse(r) * (position - p.transform.position);
                if (Mathf.Abs(l.y) < 0.05f && Mathf.Abs(l.z - D.Half) < 0.05f && Mathf.Abs(Mathf.Abs(l.x) - ExteriorStairsLayout.HalfOffset) < 0.05f)
                {
                    side = s;
                    half = l.x > 0f ? 1 : -1;
                    return true;
                }
            }
            return false;
        }

        public bool StandsOn(PlatformController p) => HalfOf(p, transform.position, transform.rotation, out _, out _);

        // the flight (any state, in place) on that half of piece p
        public static ExteriorStairsController OnHalf(PlatformController p, int s, int half, ExteriorStairsController except)
        {
            foreach (var e in All)
                if (e != null && e != except && e.PoseIsReal && HalfOf(p, e.transform.position, e.transform.rotation, out int es, out int eh) && es == s && eh == half)
                    return e;
            return null;
        }

        // the flight on the half a deck railing's segment (node in p's space, direction SideDir[dir]) would take, or null
        // (a half line from the centre takes none)
        public static ExteriorStairsController OnSegment(PlatformController p, Vector3 node, int dir)
        {
            if (p == null || new Vector2(node.x, node.z).sqrMagnitude < 0.01f)
                return null;
            int s = D.SideOf(node);
            float along = Vector3.Dot(D.SideDir[dir], D.SideRotation(s) * Vector3.right);
            if (Mathf.Abs(along) < 0.9f)
                return null;
            return OnHalf(p, s, along > 0f ? 1 : -1, null);
        }

        // The art review's fix pass: the top unit's bracket is cut into the leg drum (PF_LegDrum) of a lone corner at the
        // end of its half, so a drum whose axis is that close to a flight (any state, in place) at the same deck top is
        // left out (PlatformSystem.Recompute's DrumAt, at lone corners only: at an edge joint the bracket, x
        // +-BracketHalf, stays 7 mm clear of the drum, kit 1cafb9ed). Derived: the drum comes back when the stairs go
        // (their OnConstructedChanged and OnDestroy mark the platforms dirty).
        public static bool CutsDrum(Vector3 legAxisWorld, float deckTop)
        {
            const float reach = ExteriorStairsLayout.BracketHalf + ExteriorStairsLayout.DrumRadius;
            foreach (var e in All)
            {
                if (e == null || !e.PoseIsReal || Mathf.Abs(e.transform.position.y - deckTop) > 0.05f)
                    continue;
                var l = Quaternion.Inverse(e.transform.rotation) * (legAxisWorld - e.transform.position);
                if (Mathf.Abs(l.x) < reach && l.z > -1.0f && l.z < ExteriorStairsLayout.Nosing + ExteriorStairsLayout.DrumRadius)
                    return true;
            }
            return false;
        }

        // a flight (any state, in place) whose room (ExteriorStairsLayout.Boxes, whole) meets this upright box; one not
        // measured yet counts with its top unit and one riser
        public static ExteriorStairsController InVolume(Vector3 centre, Vector3 half, Quaternion rotation, ExteriorStairsController except)
        {
            foreach (var e in All)
            {
                if (e == null || e == except || !e.PoseIsReal)
                    continue;
                foreach (var (c, h) in ExteriorStairsLayout.Boxes(Mathf.Max(e.Risers, 1), true))
                    if (BuilderSnap.UprightBoxesOverlap(centre, half, rotation, e.transform.position + e.transform.rotation * c, h, e.transform.rotation))
                        return e;
                if (ExteriorStairsLayout.HasLanding(e.Risers) && e.LegLength > 0.005f)
                {
                    var spot = ExteriorStairsLayout.LegSpot(e.Risers);
                    var lc = spot - new Vector3(0f, e.LegLength / 2f, 0f);
                    var lh = new Vector3(D.LegFootHalf, e.LegLength / 2f, D.LegFootHalf);
                    if (BuilderSnap.UprightBoxesOverlap(centre, half, rotation, e.transform.position + e.transform.rotation * lc, lh, e.transform.rotation))
                        return e;
                }
            }
            return null;
        }

        // Why no flight can come down from half "half" of side s of piece p (the deck's own rules; the flight's ground
        // and room are ExteriorStairsLayout.Find and InTheWay), or null
        public static string HalfProblem(PlatformController p, int s, int half, ExteriorStairsController self)
        {
            if (p == null || !p.IsFinished)
                return "Finish the Base Platform first";
            if (p.Capped)
                return "This piece lies on a room's roof: Exterior Stairs come down from a deck's free edge";
            if (p.Neighbour[s] != null)
                return "This side is joined to the next piece: Exterior Stairs go on a free edge of the deck";
            if (p.AgainstRoom[s])
                return "A room stands against this side: Exterior Stairs go on a free edge of the deck";
            if (PlatformSystem.ModuleOnDeck(p))
                return "A Habitat Module stands on this piece: its walls stand over the edge";
            if (OnHalf(p, s, half, self) != null)
                return "Exterior Stairs already come down from this half of the side";
            var halfDir = p.transform.rotation * (D.SideRotation(s) * Vector3.right * half);
            var middle = p.transform.TransformPoint(D.SideDir[s] * D.Half);
            foreach (var f in FittingController.All)
            {
                if (f == null || f.Kind != FittingKind.Railing || f.Module != null)
                    continue;
                var node = f.NodeWorld + p.transform.up * D.FloorTop;
                var run = f.FarWorld - f.NodeWorld;
                if ((node - middle).sqrMagnitude < 0.01f && Vector3.Dot(run.normalized, halfDir) > 0.9f)
                    return "A Railing stands on this half of the side: a half holds either a railing or stairs (remove the railing first)";
            }
            return null;
        }

        // ---------------------------------------------------------------- life cycle

        public static void MarkAllDirty()
        {
            foreach (var e in All)
                if (e != null)
                    e._nextMeasure = 0f;
        }

        private void Awake()
        {
            All.Add(this);
        }

        // Start and OnConstructedChanged run the whole measure (FixParent, Resolve, Remeasure: tens to hundreds of physics
        // queries, Apply). Never let a throw out of them: Constructable.NotifyConstructedChanged has no catch, so it would
        // travel up through SetState and OnProtoDeserialize into the save loader. The next Update measures again.
        private void Start()
        {
            try
            {
                if (!PoseIsReal)
                {
                    ModularBaseSystem.Log($"Exterior Stairs {Id} started before its saved pose arrived (at {transform.position}): resolved when it is in place");
                    return;
                }
                FixParent("start");
                Resolve("start");
                Remeasure("start");
                ModularBaseSystem.Log($"Exterior Stairs {Id} started at {transform.position}: {Slot}, finished {IsFinished}");
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"stairs.Start.{GetInstanceID()}", $"Exterior Stairs {Id} Start failed: {ex}");
                _nextMeasure = Time.time + 1f;
            }
        }

        private void OnDestroy()
        {
            _destroyed = true;
            All.Remove(this);
            if (ModularBaseSystem.TearingDown)
                return;
            try
            {
                PlatformSystem.MarkDirty();
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"Exterior Stairs {Id} OnDestroy: {ex}");
            }
        }

        // Builder.TryPlace from inside a sub parents a piece to it (the snap refuses that): it must stand on its own
        private void FixParent(string when)
        {
            var parent = transform.parent;
            if (parent == null || parent.GetComponentInParent<SubRoot>() == null)
                return;
            transform.SetParent(null, true);
            LargeWorldEntity.Register(gameObject);
            ModularBaseSystem.Log($"Exterior Stairs {Id} ({when}) was placed under '{parent.name}' (a sub): moved to the global root");
        }

        public string Slot => Platform != null ? $"Base Platform {Platform.Id} side {Side} half {(Half > 0 ? "+" : "-")}" : "on no Base Platform";

        // the piece it comes down from: a finished one before an unfinished one, then the smaller identifier
        public void Resolve(string when)
        {
            if (!PoseIsReal)
                return;
            PlatformController best = null;
            int side = -1, half = 0;
            foreach (var p in PlatformController.All)
            {
                if (p == null || !p.PoseIsReal || !HalfOf(p, transform.position, transform.rotation, out int s, out int h))
                    continue;
                if (best == null || (p.IsFinished && !best.IsFinished) || (p.IsFinished == best.IsFinished && string.CompareOrdinal(p.FullId, best.FullId) < 0))
                {
                    best = p;
                    side = s;
                    half = h;
                }
            }
            if (best != Platform || side != Side || half != Half)
            {
                if (best == null && Platform != null)
                    ModularBaseSystem.Warn($"Exterior Stairs {Id} ({when}): its Base Platform is gone");
                else if (best != null)
                    ModularBaseSystem.Log($"Exterior Stairs {Id} ({when}): on Base Platform {best.Id} side {side} half {(half > 0 ? "+" : "-")}");
                Platform = best;
                Side = side;
                Half = half;
                _nextMeasure = 0f;   // measured again at once on its new deck
            }
        }

        public void OnConstructedChanged(bool constructed)
        {
            _stateSeen = true;   // the pose is set before SetState (Builder.TryPlace, Constructable.OnProtoDeserialize)
            try
            {
                ModularBaseSystem.Log($"Exterior Stairs {Id}: {(constructed ? "FINISHED" : "unfinished (being built or taken down)")} at {transform.position}");
                FixParent(constructed ? "finished" : "placed");
                Resolve(constructed ? "finished" : "placed");
                _colliderKey = null;
                Remeasure(constructed ? "finished" : "placed");
                Apply();
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited($"stairs.OnConstructedChanged.{GetInstanceID()}", $"Exterior Stairs {Id} OnConstructedChanged({constructed}) failed: {ex}");
                _nextMeasure = Time.time + 1f;
            }
            PlatformSystem.MarkDirty();
        }

        public bool IsDeconstructionObstacle() => true;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            try
            {
                if (IsFinished && PlayerOn(0.3f))
                    reason = "Step off the stairs first";
            }
            catch (Exception ex)
            {
                reason = "Exterior Stairs: the removal check failed (see the log)";
                ModularBaseSystem.WarnLimited("stairs.CanDeconstruct", $"Exterior Stairs {Id} CanDeconstruct: {ex}");
            }
            if (reason != _lastRefusal || (reason != null && Time.time >= _nextRefusalLog))
            {
                if (reason != null)
                    ModularBaseSystem.Log($"Exterior Stairs {Id}: removal refused: {reason}");
                _lastRefusal = reason;
                _nextRefusalLog = Time.time + 10f;
            }
            return reason == null;
        }

        // the player in the flight's room (its boxes, with a margin)
        public bool PlayerOn(float margin)
        {
            var player = Player.main;
            if (player == null)
                return false;
            var p = Quaternion.Inverse(transform.rotation) * (player.transform.position - transform.position);
            foreach (var (c, h) in ExteriorStairsLayout.Boxes(Mathf.Max(Risers, 1), true))
            {
                var d = p - c;
                // his origin is at eye level, about 1.65 m over his feet
                if (Mathf.Abs(d.x) < h.x + margin && Mathf.Abs(d.z) < h.z + margin && d.y > -h.y - margin && d.y < h.y + 1.7f + margin)
                    return true;
            }
            return false;
        }

        private void Update()
        {
            try
            {
                if (!IsFinished || !PoseIsReal)
                    return;
                if (Time.time >= _nextSecond)
                {
                    _nextSecond = Time.time + 1f;
                    FixParent("check");
                    Resolve("check");
                }
                if (Time.time >= _nextMeasure)
                    Remeasure("check");
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("stairs.Update", $"Exterior Stairs {Id} Update failed: {ex}");
                _nextSecond = Time.time + 1f;
                _nextMeasure = Time.time + 5f;
            }
        }

        // ---------------------------------------------------------------- measured again, as the legs are

        // Every 5 s (and when the platforms change): the deck's rules and the ground. While the world under it is not
        // loaded, or the measure fails (the ground gone, a deck's rule broken by a later change), the flight keeps what
        // it had and says why once; it can always be taken down.
        private void Remeasure(string when)
        {
            _nextMeasure = Time.time + 5f + (Mathf.Abs(GetInstanceID()) % 10) * 0.1f;
            if (!PoseIsReal)
                return;
            string problem = Platform == null ? "it stands on no Base Platform" : HalfProblem(Platform, Side, Half, this);
            ExteriorStairsLayout.Measure m = default;
            if (problem == null)
            {
                m = ExteriorStairsLayout.Find(transform.position, transform.rotation);
                if (m.Waiting)
                {
                    if (!Waiting)
                        _waitingSince = Time.time;
                    Waiting = true;
                    _nextMeasure = Mathf.Min(_nextMeasure, Time.time + 1f);
                    PlatformSystem.WarnIfStillWaiting(transform.position, Time.time - _waitingSince, $"Exterior Stairs {Id}: the world under them");
                    Apply();
                    return;
                }
                problem = m.Problem;
            }
            Waiting = false;
            if (problem != null)
            {
                // review of 06aba7d: a flight with no length yet (Risers starts at 0 after a load) that measures a
                // problem is drawn and walkable to the best length there is (a finished flight is never taken away by
                // a measure): the measure's own (the deck's rules broken; Find is run for it) or the riser where ground
                // was first found (the ground rises). With nothing within MaxRisers, or no deck, only its top
                bool fallback = false;
                if (Risers == 0 && Platform != null)
                {
                    var best = m.Problem == null && m.Risers == 0 && m.Fallback == 0 ? ExteriorStairsLayout.Find(transform.position, transform.rotation) : m;
                    int length = best.Waiting ? 0 : best.Risers > 0 ? best.Risers : best.Fallback;
                    if (length > 0)
                    {
                        fallback = true;
                        Risers = length;
                        Ground = best.Ground;
                        LegLength = best.LegLength;
                        LegGround = best.LegGround;
                    }
                }
                // review of 40a95b7: a flight read back before its deck has no deck for a second; while loading, or
                // until it has once been measured, that is said as info and becomes a WARNING only if it lasts
                bool early = !_measuredOnce || WaitScreen.IsWaiting;
                string text = $"Exterior Stairs {Id} ({when}): {problem}; " +
                    (fallback ? $"drawn with {Risers} riser(s), to where ground was found ({Ground})" : Risers > 0 ? $"the flight keeps its {Risers} riser(s)" : "only its top is drawn");
                if (problem != _lastProblem)
                {
                    _problemSince = Time.time;
                    _problemWarned = !early;
                    if (early)
                        ModularBaseSystem.Log(text + " (checked again: a WARNING if it lasts)");
                    else
                        ModularBaseSystem.Warn(text);
                }
                else if (!_problemWarned && !WaitScreen.IsWaiting && Time.time - _problemSince >= ProblemWarnAfter)
                {
                    _problemWarned = true;
                    ModularBaseSystem.Warn(text + $" (for {Time.time - _problemSince:0} s)");
                }
                if (Platform == null)
                    _nextMeasure = Mathf.Min(_nextMeasure, Time.time + 1f);
                _lastProblem = problem;
                Problem = problem;
                Apply();
                return;
            }
            if (_lastProblem != null)
                ModularBaseSystem.Log($"Exterior Stairs {Id} ({when}): measured again ({_lastProblem} no longer)");
            _lastProblem = Problem = null;
            _measuredOnce = true;
            Risers = m.Risers;
            Ground = m.Ground;
            LegLength = m.LegLength;
            LegGround = m.LegGround;
            // something built into the flight since (the builder refuses our pieces there; a vehicle, a vanilla piece):
            // said, the flight stays
            string blocked = IsFinished ? ExteriorStairsLayout.InTheWay(transform.position, transform.rotation, Risers, Platform, this, true) : null;
            DeriveWings();
            string line = $"{Risers} riser(s), {Risers * ExteriorStairsLayout.Riser:0.00} m down to {Ground}" +
                (ExteriorStairsLayout.HasLanding(Risers) ? $", a landing after {ExteriorStairsLayout.LandingAfter} on a leg of {(LegLength >= 0f ? $"{LegLength:0.00} m ({LegGround})" : "no length: nothing under it")}" : "") +
                $"; {Slot}; wing rails - {WingText(-1)}, + {WingText(1)}" + (blocked != null ? $"; {blocked} stands in the flight" : "");
            if (line != _lastLine)
            {
                if (blocked != null)
                    ModularBaseSystem.Warn($"Exterior Stairs {Id} ({when}): {line}");
                else
                    ModularBaseSystem.Log($"Exterior Stairs {Id} ({when}): {line}");
                _lastLine = line;
            }
            Apply();
        }

        private void Apply()
        {
            DeriveWings();
            ExteriorStairsPrefab.Pose(Model, Risers, LegLength, _wingMinus, _wingPlus);
            ExteriorStairsPrefab.Pose(BuildCopy, Risers, LegLength, _wingMinus, _wingPlus);
            KeepColliders();
        }

        private void DeriveWings()
        {
            if (!PoseIsReal)
                return;
            _wingMinus = ExteriorStairsLayout.WingLength(transform.position, transform.rotation, -1, this, out _wingMinusWhy);
            _wingPlus = ExteriorStairsLayout.WingLength(transform.position, transform.rotation, 1, this, out _wingPlusWhy);
        }

        // the wing rail as drawn on the end sx: the kit's part as derived where the model has its frame (the prefab
        // makes it only with the kit's part, not in the safety net's plain build), else the plain top's bar to WingEnd
        private bool KitWing(int sx) => Model != null && Model.Find(ExteriorStairsPrefab.WingName(sx)) != null;

        private float WingDrawn(int sx) =>
            KitWing(sx) ? (sx > 0 ? _wingPlus : _wingMinus) : ExteriorStairsLayout.WingEnd - ExteriorStairsLayout.NewelX;

        // for the report line: what each wing is and why
        private string WingText(int sx)
        {
            if (!KitWing(sx))
                return "the plain top's bar";
            float length = sx > 0 ? _wingPlus : _wingMinus;
            string why = sx > 0 ? _wingPlusWhy : _wingMinusWhy;
            return length > 0.005f ? $"{length:0.00} m ({why})" : $"none ({why})";
        }

        // ---------------------------------------------------------------- the colliders

        // A finished flight's ramps (the interior stairs' rule: ramps, not steps, under the 45 degree slope limit and
        // through the middle of every riser), the landing and the foot plate, the handrails at both sides, the wing
        // rails at the top, the landing's leg and its foot; each walk surface also as the builder's aim target. Made
        // again when the flight changes; none while it is not finished.
        private void KeepColliders()
        {
            var holder = transform.Find(CollidersName);
            if (!IsFinished || Risers <= 0)
            {
                if (holder != null)
                    Destroy(holder.gameObject);
                _colliderKey = null;
                return;
            }
            string key = $"{Risers}/{(ExteriorStairsLayout.HasLanding(Risers) ? LegLength : 0f):0.00}/{WingDrawn(-1):0.000}/{WingDrawn(1):0.000}";
            if (holder != null && key == _colliderKey)
                return;
            if (holder != null)
            {
                holder.name = CollidersName + " (old)";
                Destroy(holder.gameObject);
            }
            _colliderKey = key;
            holder = new GameObject(CollidersName).transform;
            holder.SetParent(transform, false);
            int n = Risers;
            bool landing = ExteriorStairsLayout.HasLanding(n);
            const float half = ExteriorStairsLayout.Going / 2f;
            // flight A from the top to the landing (or the foot), flight B from the landing to the foot
            int aEnd = landing ? ExteriorStairsLayout.LandingAfter : n;
            Flight(holder, "FlightA", ExteriorStairsLayout.PivotZ(1, n) - half, ExteriorStairsLayout.PivotY(1), ExteriorStairsLayout.PivotZ(aEnd, n) + half, ExteriorStairsLayout.TreadTop(aEnd));
            if (landing)
            {
                int b0 = ExteriorStairsLayout.LandingAfter + 1;
                Flight(holder, "FlightB", ExteriorStairsLayout.PivotZ(b0, n) - half, ExteriorStairsLayout.PivotY(b0), ExteriorStairsLayout.PivotZ(n, n) + half, ExteriorStairsLayout.TreadTop(n));
                Level(holder, "Landing", ExteriorStairsLayout.PivotZ(ExteriorStairsLayout.LandingAfter, n), ExteriorStairsLayout.LandingLength,
                    ExteriorStairsLayout.TreadTop(ExteriorStairsLayout.LandingAfter), ExteriorStairsLayout.LandingThick, ExteriorStairsLayout.HalfWidth, ExteriorStairsLayout.LandingLength);
                if (LegLength > 0.005f)
                {
                    var spot = ExteriorStairsLayout.LegSpot(n);
                    Box(holder, "Leg", new Vector3(spot.x, spot.y - LegLength / 2f, spot.z), new Vector3(D.LegColliderWidth, LegLength, D.LegColliderWidth), Quaternion.identity, false);
                    Box(holder, "LegFoot", new Vector3(spot.x, spot.y - LegLength - D.LegSink + D.LegFootHeight / 2f, spot.z),
                        new Vector3(2f * D.LegFootHalf, D.LegFootHeight, 2f * D.LegFootHalf), Quaternion.identity, false);
                }
            }
            // the foot plate: wider than the flight, its handrails only along its first FootRailLength, to its newels
            float footZ = ExteriorStairsLayout.PivotZ(n, n), footTop = ExteriorStairsLayout.TreadTop(n);
            Level(holder, "Foot", footZ, ExteriorStairsLayout.PlateLength, footTop, ExteriorStairsLayout.PlateThick,
                ExteriorStairsLayout.PlateHalf, ExteriorStairsLayout.FootRailLength);
            // the wing rails along the deck's railing line, from the newels as drawn, railing high (none where none is
            // drawn); the newels
            foreach (float sx in new[] { -1f, 1f })
            {
                float a = ExteriorStairsLayout.NewelX, b = a + WingDrawn((int)sx);
                if (b - a > 0.005f)
                    Box(holder, "Wing", new Vector3(sx * (a + b) / 2f, D.RailingColliderHeight / 2f, ExteriorStairsLayout.WingZ),
                        new Vector3(b - a, D.RailingColliderHeight, 2f * D.RailingHalfThick), Quaternion.identity, false);
                float nd = 2f * ExteriorStairsLayout.NewelRadius, nh = ExteriorStairsLayout.NewelTop;
                Box(holder, "Newel", new Vector3(sx * a, nh / 2f, ExteriorStairsLayout.NewelZ), new Vector3(nd, nh, nd), Quaternion.identity, false);
                float fd = 2f * ExteriorStairsLayout.FootNewelRadius, fh = ExteriorStairsLayout.FootNewelTop;
                Box(holder, "FootNewel", new Vector3(sx * ExteriorStairsLayout.RailX, footTop + fh / 2f, footZ + ExteriorStairsLayout.FootRailLength),
                    new Vector3(fd, fh, fd), Quaternion.identity, false);
            }
            // the threshold's aim target is the prefab's; nothing else to aim at on the deck
        }

        private void Flight(Transform holder, string name, float z0, float y0, float z1, float y1)
        {
            var dir = new Vector3(0f, y1 - y0, z1 - z0);
            var rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            const float thick = 0.2f;
            var mid = new Vector3(0f, (y0 + y1) / 2f, (z0 + z1) / 2f);
            float length = dir.magnitude;
            Box(holder, name, mid - rotation * Vector3.up * (thick / 2f), new Vector3(2f * ExteriorStairsLayout.HalfWidth, thick, length), rotation, true);
            // the handrails: 1 m over the slope, at both sides
            foreach (float sx in new[] { -1f, 1f })
                Box(holder, name + "Rail", mid + new Vector3(sx * ExteriorStairsLayout.RailX, 0f, 0f) + rotation * Vector3.up * 0.5f,
                    new Vector3(ExteriorStairsLayout.RailTube, 1.0f, length), rotation, false);
        }

        private void Level(Transform holder, string name, float z0, float length, float top, float thick, float halfWidth, float railLength)
        {
            Box(holder, name, new Vector3(0f, top - thick / 2f, z0 + length / 2f), new Vector3(2f * halfWidth, thick, length), Quaternion.identity, true);
            // the handrails from the plate up to theirs at the riser (RailTop over the riser's nosing line, a riser over
            // the plate)
            float h = ExteriorStairsLayout.Riser + ExteriorStairsLayout.RailTop;
            foreach (float sx in new[] { -1f, 1f })
                Box(holder, name + "Rail", new Vector3(sx * ExteriorStairsLayout.RailX, top + h / 2f, z0 + railLength / 2f), new Vector3(ExteriorStairsLayout.RailTube, h, railLength), Quaternion.identity, false);
        }

        private static void Box(Transform holder, string name, Vector3 centre, Vector3 size, Quaternion rotation, bool walk)
        {
            var go = new GameObject(name);
            go.transform.SetParent(holder, false);
            go.transform.localPosition = centre;
            go.transform.localRotation = rotation;
            go.layer = LayerID.Default;
            go.AddComponent<BoxCollider>().size = size;
            if (!walk)
                return;
            // the builder's aim at a walk surface: a Useable trigger 5 cm proud of it
            var aim = new GameObject(name + "Aim");
            aim.transform.SetParent(go.transform, false);
            aim.layer = LayerID.Useable;
            var trigger = aim.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = size + new Vector3(0f, 0.10f, 0f);
        }
    }

    // On a flight's child (live while it is unfinished: Constructable.SetState(false) disables only the root's
    // behaviours). As the interior Stairs' StairsBuildGuard: the ramps must not appear round the player, so the build is
    // held just past the last resource boundary while he stands in the flight's room.
    public class ExteriorStairsGuard : MonoBehaviour
    {
        public ExteriorStairsController Stairs;
        private static readonly HarmonyLib.AccessTools.FieldRef<Constructable, List<TechType>> ResourceMap =
            HarmonyLib.AccessTools.FieldRefAccess<Constructable, List<TechType>>("resourceMap");
        private float _nextMessage, _lastAmount;
        private bool _holding;

        private static float Hold(Constructable c)
        {
            int count = 2;
            try
            {
                var map = ResourceMap(c);
                if (map != null && map.Count > 0)
                    count = map.Count;
            }
            catch (Exception)
            {
            }
            return (count - 1) / (float)count + 0.02f;
        }

        private void LateUpdate()
        {
            try
            {
                var c = Stairs != null ? Stairs.Constructable : null;
                float last = _lastAmount;
                _lastAmount = c != null ? c.constructedAmount : 0f;
                float hold = c != null ? Hold(c) : 1f;
                if (c == null || c.constructed || c.constructedAmount <= hold || (c.constructedAmount <= last && !_holding))
                {
                    _holding = false;
                    return;
                }
                if (!Stairs.PlayerOn(0.3f))
                {
                    if (_holding)
                        ModularBaseSystem.Log($"Exterior Stairs {Stairs.Id}: no longer held unfinished");
                    _holding = false;
                    return;
                }
                c.constructedAmount = hold;
                _lastAmount = c.constructedAmount;
                if (!_holding)
                    ModularBaseSystem.Log($"Exterior Stairs {Stairs.Id}: held at {hold:0.00} of the build: the player stands in the flight");
                _holding = true;
                if (Time.time >= _nextMessage)
                {
                    _nextMessage = Time.time + 4f;
                    ErrorMessage.AddMessage("Step off the stairs' place to finish them");
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.WarnLimited("exteriorstairs.guard", $"Exterior Stairs build guard failed: {ex}");
            }
        }
    }
}
#endif
