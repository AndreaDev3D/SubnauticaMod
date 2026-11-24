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
    //   flight A on the inner lane (x 0.04 .. 1.02) from the lower floor (y -3.20) at z -2.2, climbing +Z to the half
    //   landing (z 1.2 .. 2.2, y -1.18); flight B on the outer lane (x -1.10 .. -0.04) climbing -Z back to the top landing
    //   (z -2.2 .. -1.3, level with the upper floor, y 0.30), which the player leaves sideways (+X) onto the upper floor.
    //   Both flights 30.7 degrees (3.5 m over 5.9 m of run); under the top landing 2.37 m of headroom over flight A's
    //   foot, where the player steps on from the side (the first metre is open on the +X side).
    //   A wall between the lanes, a closed side on flight A's inner edge (it also closes the space under the flight),
    //   and the upstairs guard: along the half line on the upper floor and across lane A at the top landing's edge.
    // Exterior (later, not built yet): Straight(rise, width) is one flight from y 0 to "rise", for steps from the sea
    // floor up to a Bubble Door; the same box list, so the same collider and plain-model code serves it.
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
        public float SlopeDegrees { get; private set; }
        public float Rise { get; private set; }
        public float Run { get; private set; }
        public int Risers { get; private set; }        // the steps the art should draw (rise / risers <= 0.25 m)

        // the inner layout's numbers (stairs frame)
        public const float LaneWidth = D.HalfCentre;   // half the half's width: x -1.10 .. 1.10
        public const float HalfLength = D.WallInner;   // z -2.20 .. 2.20
        public const float TopLanding = 0.9f, HalfLanding = 1.0f, Divider = 0.04f, Side = 0.08f;
        public const float GuardHeight = D.RailingHeight;
        public const float EntryOpen = 1.0f;           // flight A's first metre: open on the +X side, the way on

        private static Color Walkway => D.Walkway;
        private static Color White => D.OffWhite;
        private static Color Navy => D.Navy;

        public static StairsLayout Interior()
        {
            var l = new StairsLayout();
            float w = LaneWidth, len = HalfLength;
            float low = D.FloorTop - D.Storey, top = D.FloorTop;
            float runA = 2f * len - HalfLanding, runB = 2f * len - HalfLanding - TopLanding;
            float t = (top - low) / (runA + runB);
            float mid = low + runA * t;
            l.Rise = top - low;
            l.Run = runA + runB;
            l.SlopeDegrees = Mathf.Atan(t) * Mathf.Rad2Deg;
            l.Risers = Mathf.CeilToInt(l.Rise / 0.25f);
            float zMid = len - HalfLanding, zTop = -len + TopLanding;
            float aIn = Divider, aOut = w - Side;      // lane A, x
            float bIn = -w, bOut = -Divider;           // lane B, x

            l.Ramp("FlightA", aIn, aOut, -len, low, zMid, mid);
            l.Ramp("FlightB", bIn, bOut, zMid, mid, zTop, top);
            l.Slab("HalfLanding", PartStairs, -w, aOut, zMid, len, mid - 0.25f, mid, Walkway, true);
            l.Slab("TopLanding", PartStairs, -w, w, -len, zTop, top - 2f * D.FloorTop, top, Walkway, true);

            // the wall between the lanes: under the top landing, then in three steps about 1 m over flight B
            l.Slab("Middle", PartStairs, -Divider, Divider, -len, zTop, low, top - 2f * D.FloorTop, White, false);
            l.Stepped("Middle", -Divider, Divider, zTop, zMid, low, z => top - (z - zTop) * t, 1.0f);
            // flight A's inner side, from the end of the way on to the wall at the far end, about 1 m over the flight
            // and the half landing
            float zEntry = -len + EntryOpen;
            l.Stepped("InnerSide", aOut, w, zEntry, zMid, low, z => low + (z + len) * t, 1.0f);
            l.Slab("InnerSide", PartStairs, aOut, w, zMid, len, low, mid + 1.0f, White, false);

            // upstairs: along the half line (on the upper floor, just outside the opening) from the top landing's
            // edge to the far wall, and across lane A at the top landing's edge
            l.Slab("GuardLong", PartGuard, w, w + 2f * D.RailingHalfThick, zTop, len, top, top + GuardHeight, Navy, false);
            l.Slab("GuardAcross", PartGuard, aIn, w, zTop - D.RailingHalfThick, zTop + D.RailingHalfThick, top, top + GuardHeight, Navy, false);
            return l;
        }

        // A straight flight from y 0 at z 0 up to "rise", climbing +Z, "width" wide (x -width/2 .. width/2), at
        // "slope" degrees (30 by default), with a landing of "landing" metres at the top. For the exterior steps up to
        // a Bubble Door (not placed by anything yet).
        public static StairsLayout Straight(float rise, float width, float slope = 30f, float landing = 0.6f)
        {
            var l = new StairsLayout();
            float t = Mathf.Tan(slope * Mathf.Deg2Rad), run = rise / t;
            l.Rise = rise;
            l.Run = run;
            l.SlopeDegrees = slope;
            l.Risers = Mathf.CeilToInt(rise / 0.25f);
            l.Ramp("Flight", -width / 2f, width / 2f, 0f, 0f, run, rise);
            l.Slab("Landing", PartStairs, -width / 2f, width / 2f, run, run + landing, rise - 0.25f, rise, Walkway, true);
            return l;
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
        private void Stepped(string name, float x0, float x1, float z0, float z1, float bottom, System.Func<float, float> surface, float over)
        {
            const int steps = 3;
            for (int i = 0; i < steps; i++)
            {
                float a = Mathf.Lerp(z0, z1, i / (float)steps), b = Mathf.Lerp(z0, z1, (i + 1) / (float)steps);
                float high = Mathf.Max(surface(a), surface(b)) + over;
                Slab(name, PartStairs, x0, x1, a, b, bottom, high, White, false);
            }
        }
    }
}
#endif
