#if SN
using System.Collections.Generic;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // The shape of a flight of stairs as a list of boxes: the colliders the player walks on and bumps into (ramps, not
    // steps: the player's CharacterController climbs a smooth slope up to its slopeLimit, 45 degrees in GroundMotor's
    // defaults, and steps only up to stepOffset, 0.3 m, so a ramp is what is safe) and the plain models drawn while the
    // kit has no art for them. Everything is in the STAIRS FRAME: origin and axes chosen by the user of the layout,
    // +Y up, +Z the way the first flight climbs, +X the side the player gets on and off.
    //
    // Interior (the Stairs piece): a U-shaped stair in half a module's field (2.2 x 4.4 m), origin at the half's
    // middle at the upper module's slab bottom (upper module y = 0), +X towards the module's middle:
    //   a level approach on the lower floor (y -3.20) on the inner lane (x 0.04 .. 1.02), z -2.2 .. -1.3, under the top
    //   landing (2.9 m of headroom), open on the +X side and at the -Z end; flight A from its end (z -1.3) climbing +Z
    //   to the half landing (z 1.3 .. 2.2, y -1.45); flight B on the outer lane (x -1.10 .. -0.04) climbing -Z back to
    //   the top landing (z -2.2 .. -1.3, level with the upper floor, y 0.30), which the player leaves sideways (+X) onto
    //   the upper floor. Both flights 33.9 degrees (3.5 m over 5.2 m of run; fix pass B8, was 30.7 over 5.9 with the
    //   ramp's foot at the wall).
    //   A wall between the lanes, a closed side on flight A's inner edge and an end panel under the top landing in
    //   lane B (they close the spaces under the flights), and the upstairs guard: along the half line on the upper floor
    //   and across lane A at the top landing's edge. With the outer lining (Lining, below) lane B is x -0.90 .. -0.04,
    //   the half landing z 1.10 .. 2.00 and both flights 36.1 degrees (2.40 m of run each), and the lining closes the
    //   outer side and the far end itself.
    // Exterior: Straight(rise, width) is one flight from y 0 to "rise", for the steps from the sea floor up to a Bubble
    // Door (PanelPrefab.BuildSteps); the same box list, so the same collider and plain-model code serves it.
    public class StairsLayout
    {
        public struct Box
        {
            public string Part;        // which kit part draws it: Stairs, or Guard (the upstairs guard)
            public string Name;
            public Vector3 Centre, Size;
            public Quaternion Rotation;
            public Color Colour;
            public bool Walk;          // a surface to walk on (ramps, landings): also the builder's aim target
        }

        public const string PartStairs = "Stairs", PartGuard = "Guard";

        public readonly List<Box> Boxes = new List<Box>();
        // the closed spaces under the flights and landings (x0, z0, x1, z1 in the stairs frame), where nobody can get in
        // on foot: a player found there anyway (a glitch, a teleport) may take the stairs down (fix pass B1)
        public readonly List<Rect> Pockets = new List<Rect>();
        public float SlopeDegrees { get; private set; }
        public float Rise { get; private set; }
        public float Run { get; private set; }
        public int Risers { get; private set; }        // the steps the art should draw (rise / risers <= 0.25 m)

        // the inner layout's numbers (stairs frame)
        public const float LaneWidth = D.HalfCentre;   // half the half's width: x -1.10 .. 1.10
        public const float HalfLength = D.WallInner;   // z -2.20 .. 2.20
        public const float TopLanding = 0.9f, HalfLanding = 0.9f, Divider = 0.04f, Side = 0.08f;
        public const float GuardHeight = D.RailingHeight;
        // Fix pass B8: flight A starts after a level approach on the lower floor under the top landing (as long as the
        // top landing, 2.9 m of headroom), open on the +X side and at the -Z end: the player steps in from the side or
        // the end and walks onto the foot of the ramp from the front (a ramp's side passes the 0.3 m step offset after
        // about half a metre, so a side entry onto the ramp itself hardly works)
        public const float Approach = TopLanding;
        public const float EntryOpen = Approach;       // the +X side open over the approach: the way on

        private static Color Walkway => D.Walkway;
        private static Color White => D.OffWhite;
        private static Color Navy => D.Navy;

        private static StairsLayout _shared;
        // one interior layout for everyone who only reads it
        public static StairsLayout Shared => _shared ?? (_shared = Interior());

        // The stairs' own outer lining (kit fix pass after delivery 2): a closed wall Lining thick along the outer side
        // (x -1.10 .. -0.90, the whole length) and on the far end behind the half landing (z 2.00 .. 2.20, the whole
        // width), from the lower floor up to the upper floor's level. It closes the spaces under the flights on its own,
        // whatever the module's far-end wall is (BuilderSnap.StairsProblem relaxes the lower storey's far end on that)
        // and narrows lane B to 0.86 m (x -0.90 .. -0.04). Review fix R1: the half landing keeps its 0.90 m in front
        // of the end lining (z 1.10 .. 2.00; at 0.70 the capsule, 0.6 across plus the 0.08 skin each side, could not
        // pass the divider's end), so the flights run 2.40 m each, 36.1 degrees (was 2.60, 33.9). Lined only when the
        // kit's stairs are (ModuleParts.StairsLined); the plain boxes are the unlined stairs.
        public const float Lining = 0.20f;
        public static bool Lined => ModuleParts.StairsLined;

        public static StairsLayout Interior() => Interior(Lined);

        public static StairsLayout Interior(bool lined)
        {
            var l = new StairsLayout();
            float w = LaneWidth, len = HalfLength;
            float lining = lined ? Lining : 0f;
            float far = len - lining;                  // the half landing's far edge (the end lining's face)
            float low = D.FloorTop - D.Storey, top = D.FloorTop;
            float zMid = far - HalfLanding, zTop = -len + TopLanding, zStart = -len + Approach;
            float runA = zMid - zStart, runB = zMid - zTop;
            float t = (top - low) / (runA + runB);
            float mid = low + runA * t;
            l.Rise = top - low;
            l.Run = runA + runB;
            l.SlopeDegrees = Mathf.Atan(t) * Mathf.Rad2Deg;
            l.Risers = Mathf.CeilToInt(l.Rise / 0.25f);
            float aIn = Divider, aOut = w - Side;      // lane A, x
            float bIn = -w + lining, bOut = -Divider;  // lane B, x (narrowed by the lining)
            float landingBottom = top - 2f * D.FloorTop;

            l.Ramp("FlightA", aIn, aOut, zStart, low, zMid, mid);
            l.Ramp("FlightB", bIn, bOut, zMid, mid, zTop, top);
            l.Slab("HalfLanding", PartStairs, bIn, aOut, zMid, far, mid - 0.25f, mid, Walkway, true);
            l.Slab("TopLanding", PartStairs, -w, w, -len, zTop, landingBottom, top, Walkway, true);
            if (lined)
            {
                // the outer side under the top landing's level (beside the top landing its top is the landing's: one
                // level floor), and the far end across both lanes, its top at the upper floor's level
                l.Slab("LiningOuter", PartStairs, -w, -w + lining, -len, len, low, top, White, false);
                l.Slab("LiningEnd", PartStairs, -w + lining, w, far, len, low, top, White, false);
            }

            // the wall between the lanes: under the top landing (beside the approach), then in three steps about 1 m
            // over flight B; lane B closed at the -Z end under the top landing (the space under flight B is shut even
            // where that end of the module is open to the next one)
            l.Slab("Middle", PartStairs, -Divider, Divider, -len, zTop, low, landingBottom, White, false);
            l.Stepped("Middle", -Divider, Divider, zTop, zMid, low, z => top - (z - zTop) * t, 1.0f);
            l.Slab("EndB", PartStairs, bIn, bOut, -len, -len + Side, low, landingBottom, White, false);
            // flight A's inner side, from the end of the approach to the wall at the far end, about 1 m over the flight
            // and the half landing
            l.Stepped("InnerSide", aOut, w, zStart, zMid, low, z => low + (z - zStart) * t, 1.0f);
            l.Slab("InnerSide", PartStairs, aOut, w, zMid, len, low, mid + 1.0f, White, false);
            l.Pockets.Add(Rect.MinMaxRect(aIn, zStart, aOut, far));
            l.Pockets.Add(Rect.MinMaxRect(bIn, -len, bOut, far));

            // upstairs: along the half line (on the upper floor, just outside the opening) from the top landing's
            // edge to the far wall, and across lane A at the top landing's edge
            l.Slab("GuardLong", PartGuard, w, w + 2f * D.RailingHalfThick, zTop, len, top, top + GuardHeight, Navy, false);
            l.Slab("GuardAcross", PartGuard, aIn, w, zTop - D.RailingHalfThick, zTop + D.RailingHalfThick, top, top + GuardHeight, Navy, false);
            return l;
        }

        // Review fix R4: colliders that close a lower-storey side the stairs stand against when that side is open to the
        // next module but the stairs in use have no lining there (a far end opened under a lined kit, then a bundle with
        // unlined stairs; or any open outer side). Just outside the room face (0.10 m into the cell, in the joint), from
        // the lower floor to the upper floor's level, so the unlined half landing keeps its depth; nothing for the
        // sides a lined layout closes itself.
        public static List<Box> OpenSideClosures(bool lined, bool outerOpen, bool farOpen)
        {
            var l = new StairsLayout();
            float w = LaneWidth, len = HalfLength, low = D.FloorTop - D.Storey, top = D.FloorTop;
            const float t = 0.10f;
            if (outerOpen && !lined)
                l.Slab("ClosureOuter", PartStairs, -w - t, -w, -len, len, low, top, White, false);
            if (farOpen && !lined)
                l.Slab("ClosureEnd", PartStairs, -w - t, w, len, len + t, low, top, White, false);
            return l.Boxes;
        }

        // A straight flight from y 0 at z 0 up to "rise", climbing +Z, "width" wide (x -width/2 .. width/2), at
        // "slope" degrees (30 by default), with a landing of "landing" metres at the top (none at 0). With "rails" > 0
        // a thin rail each side (railThick wide, just outside the width), from y 0 up to "rails" over the walk
        // surface, in three level steps (vertical boxes, as the interior's side panels). The Bubble Door's steps
        // (PanelPrefab.BuildSteps) are the first user: 0.45 m over 1.25 m, no landing (the threshold is one).
        public static StairsLayout Straight(float rise, float width, float slope = 30f, float landing = 0.6f, float rails = 0f, float railThick = 0.06f)
        {
            var l = new StairsLayout();
            float t = Mathf.Tan(slope * Mathf.Deg2Rad), run = rise / t;
            l.Rise = rise;
            l.Run = run;
            l.SlopeDegrees = slope;
            l.Risers = Mathf.CeilToInt(rise / 0.25f);
            l.Ramp("Flight", -width / 2f, width / 2f, 0f, 0f, run, rise);
            l.Slab("Landing", PartStairs, -width / 2f, width / 2f, run, run + landing, rise - 0.25f, rise, Walkway, true);
            if (rails > 0f)
            {
                float w = width / 2f;
                System.Func<float, float> surface = z => Mathf.Clamp(z, 0f, run) * t;
                l.Stepped("RailLeft", -w - railThick, -w, 0f, run + landing, 0f, surface, rails, Navy);
                l.Stepped("RailRight", w, w + railThick, 0f, run + landing, 0f, surface, rails, Navy);
            }
            return l;
        }

        // the height of the walk surface (a ramp's or a landing's top) over this stairs-frame point, or NaN
        public float SurfaceAt(float x, float z)
        {
            float best = float.NaN;
            foreach (var b in Boxes)
            {
                if (!b.Walk)
                    continue;
                var n = b.Rotation * Vector3.up;
                if (n.y < 0.1f)
                    continue;
                var s0 = b.Centre + n * (b.Size.y / 2f);
                float y = s0.y - (n.x * (x - s0.x) + n.z * (z - s0.z)) / n.y;
                var q = Quaternion.Inverse(b.Rotation) * (new Vector3(x, y, z) - b.Centre);
                if (Mathf.Abs(q.x) > b.Size.x / 2f + 0.001f || Mathf.Abs(q.z) > b.Size.z / 2f + 0.001f)
                    continue;
                if (float.IsNaN(best) || y > best)
                    best = y;
            }
            return best;
        }

        // the player is in one of the closed spaces under the flights and landings: p is his transform, which is at EYE
        // level (the capsule hangs below it); he is shut in when his eye is below the walk surface over him (fix pass 2
        // N3: this took the transform for the feet)
        public bool InPocket(Vector3 p)
        {
            foreach (var r in Pockets)
            {
                if (p.x < r.xMin || p.x > r.xMax || p.z < r.yMin || p.z > r.yMax)
                    continue;
                float surface = SurfaceAt(p.x, p.z);
                if (!float.IsNaN(surface) && p.y < surface)
                    return true;
            }
            return false;
        }

        // a ramp whose top surface runs from (z0, y0) to (z1, y1), 0.2 m thick, x0 .. x1
        private void Ramp(string name, float x0, float x1, float z0, float y0, float z1, float y1)
        {
            var dir = new Vector3(0f, y1 - y0, z1 - z0);
            var rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            const float thick = 0.2f;
            var surfaceMid = new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, (z0 + z1) / 2f);
            var centre = surfaceMid - rotation * Vector3.up * (thick / 2f);
            Boxes.Add(new Box { Part = PartStairs, Name = name, Centre = centre, Size = new Vector3(x1 - x0, thick, dir.magnitude), Rotation = rotation, Colour = Walkway, Walk = true });
        }

        private void Slab(string name, string part, float x0, float x1, float z0, float z1, float y0, float y1, Color colour, bool walk)
        {
            if (x1 - x0 < 0.001f || z1 - z0 < 0.001f || y1 - y0 < 0.001f)
                return;
            Boxes.Add(new Box
            {
                Part = part, Name = name, Centre = new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, (z0 + z1) / 2f),
                Size = new Vector3(x1 - x0, y1 - y0, z1 - z0), Rotation = Quaternion.identity, Colour = colour, Walk = walk,
            });
        }

        // a side panel from "bottom" up to "over" above a sloped surface, in three level steps (each as high as the
        // surface's highest point over it plus "over")
        private void Stepped(string name, float x0, float x1, float z0, float z1, float bottom, System.Func<float, float> surface, float over) =>
            Stepped(name, x0, x1, z0, z1, bottom, surface, over, White);

        private void Stepped(string name, float x0, float x1, float z0, float z1, float bottom, System.Func<float, float> surface, float over, Color colour)
        {
            const int steps = 3;
            for (int i = 0; i < steps; i++)
            {
                float a = Mathf.Lerp(z0, z1, i / (float)steps), b = Mathf.Lerp(z0, z1, (i + 1) / (float)steps);
                float high = Mathf.Max(surface(a), surface(b)) + over;
                Slab(name, PartStairs, x0, x1, a, b, bottom, high, colour, false);
            }
        }
    }
}
#endif
