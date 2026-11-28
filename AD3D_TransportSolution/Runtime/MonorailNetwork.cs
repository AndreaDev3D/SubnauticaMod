using Nautilus.Utility;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AD3D_TransportSolution.Runtime
{
    // The pylons, the links between them (saved as id pairs) and the rail meshes stretched along each link
    public static class MonorailNetwork
    {
        public const float MaxSpan = 50f;
        public const float MinSpan = 4f;
        public const float MaxTurn = 60f;    // the drum hides mitres up to about 60 degrees
        public const float MaxSlope = 25f;

        // Plan-view clearances past a pylon's column, from DeepEngineMod/Assets/Monorail (build_monorail.py and the
        // prefabs' box colliders). The column is 0.55 m square (its corners 0.39 m off the axis) with the call box and
        // height panel standing out to 0.385 m on one face; the masts above it are narrower. Every vehicle hangs at the
        // column's height whatever the pylon's telescope level, so the test is plan view only. Known gap: the wider
        // foundation (plinth, gussets up to 0.9 m, foot plate) isn't tested, and a cabin leaving a collapsed pylon on a
        // steep downhill rail can come down to its height near the pylon. The arm is not in the
        // way of the vehicles (its underside is 0.39 m or more above the rail line, the cabins 0.85 m or more below
        // it), nor of the beam: a rail that keeps the vehicles clear of the column passes 1.4 m or more off its axis,
        // where the haunch is already above the beam.
        public const float ColumnRadius = 0.42f;
        public const float MinClearance = 0.10f;   // the least gap between a vehicle and a column
        public const float GoodClearance = 0.20f;  // what an arm that has to turn is turned to give, where it can
        private const float ArmStep = 2f;          // degrees between the arm settings tried
        private const float PreferWithin = 20f;    // how much further an arm turns for GoodClearance than for MinClearance
        private const float MaxCrowdedSwing = 90f; // the biggest arm turn while a vehicle is near the pylon's rail point
        private const float CrowdDistance = 5f;
        private const float SweepStep = 0.05f, SweepReach = 8f;

        private struct Footprint
        {
            public string Name;
            public float HalfLength, HalfWidth;
        }

        // Taken symmetric about the hang point (a vehicle faces either way), so the longer end counts both ways
        private static readonly Footprint[] Footprints =
        {
            // collider 3.89 x 1.91 m, centred 0.19 m off the hang point; the wagon (3.06 x 1.91 m) fits inside it
            new Footprint { Name = "pod", HalfLength = 2.13f, HalfWidth = 0.96f },
            // frame 3.48 x 2.62 m (end posts and side rails), the widest thing on the rail
            new Footprint { Name = "Prawn carrier", HalfLength = 1.74f, HalfWidth = 1.31f },
        };

        private static readonly Dictionary<string, MonorailPylon> Pylons = new Dictionary<string, MonorailPylon>();
        private static readonly Dictionary<string, GameObject> Spans = new Dictionary<string, GameObject>();

        private static List<string> Links => Plugin.ModData.Links;

        private static string Key(string a, string b) => string.CompareOrdinal(a, b) < 0 ? $"{a}|{b}" : $"{b}|{a}";

        private static IEnumerable<string> NeighbourIds(string id)
        {
            foreach (var link in Links)
            {
                var bar = link.IndexOf('|');
                if (bar < 0)
                    continue;
                var a = link.Substring(0, bar);
                var b = link.Substring(bar + 1);
                if (a == id)
                    yield return b;
                else if (b == id)
                    yield return a;
            }
        }

        public static int PylonCount => Pylons.Count;

        public static int LinkCount(MonorailPylon p) => NeighbourIds(p.Id).Count();

        public static bool IsLinked(MonorailPylon a, MonorailPylon b) => Links.Contains(Key(a.Id, b.Id));

        // The loaded pylon linked to p other than notThis (null at the end of the line)
        public static MonorailPylon Other(MonorailPylon p, MonorailPylon notThis)
        {
            foreach (var id in NeighbourIds(p.Id))
                if ((notThis == null || id != notThis.Id) && Pylons.TryGetValue(id, out var other) && other != null)
                    return other;
            return null;
        }

        private static float _lastRegister;

        public static void Register(MonorailPylon p)
        {
            _lastRegister = Time.time;
            Pylons[p.Id] = p;
            RebuildAround(p);
        }

        // The pylon unloads: its rails go with it, the links stay saved
        public static void Unregister(MonorailPylon p)
        {
            if (p.Id == null || !Pylons.TryGetValue(p.Id, out var known) || known != p)
                return;
            Pylons.Remove(p.Id);
            foreach (var id in NeighbourIds(p.Id))
                DestroySpan(Key(p.Id, id));
        }

        // The pylon is being deconstructed: forget its links and fix its neighbours' mitres
        public static void Unlink(MonorailPylon p)
        {
            var neighbours = NeighbourIds(p.Id).ToList();
            foreach (var id in neighbours)
            {
                Links.Remove(Key(p.Id, id));
                DestroySpan(Key(p.Id, id));
            }
            foreach (var id in neighbours)
                if (Pylons.TryGetValue(id, out var n) && n != null)
                    RebuildAround(n);
        }

        // Drops links to pylons that are gone (saves from builds that kept the links of a deconstructed pylon). Pylons
        // are Global entities: once the load is over and no pylon has joined for 30 s, every one standing is in.
        public static void PruneMissing()
        {
            if (WaitScreen.IsWaiting || Time.timeSinceLevelLoad < 30f || Time.time - _lastRegister < 30f)
                return;
            var stale = Links.Where(link =>
            {
                var bar = link.IndexOf('|');
                return bar < 0 || !Pylons.ContainsKey(link.Substring(0, bar)) || !Pylons.ContainsKey(link.Substring(bar + 1));
            }).ToList();
            if (stale.Count == 0)
                return;
            var touched = new HashSet<MonorailPylon>();
            foreach (var link in stale)
            {
                Links.Remove(link);
                DestroySpan(link);
                foreach (var id in link.Split('|'))
                    if (Pylons.TryGetValue(id, out var p) && p != null)
                        touched.Add(p);
            }
            foreach (var p in touched)
                RebuildAround(p);
            Plugin.Logger.LogInfo($"Monorail: dropped {stale.Count} rail link(s) to pylons that no longer exist");
        }

        // Links p to the nearest pylon that can take a rail to it. Returns a message for the player.
        public static string TryAutoLink(MonorailPylon p)
        {
            PruneMissing();
            if (LinkCount(p) >= 2)
                return "This pylon already carries two rails";

            string best = null;
            var bestDist = float.MaxValue;
            foreach (var other in Pylons.Values)
            {
                if (other == null || other == p || !other.IsBuilt || IsLinked(p, other) || LinkCount(other) >= 2)
                    continue;
                var d = Vector3.Distance(p.transform.position, other.transform.position);
                if (d < bestDist && d <= MaxSpan + 5f)
                {
                    bestDist = d;
                    best = other.Id;
                }
            }
            if (best == null)
                return $"No free pylon within {MaxSpan:0} m";

            var target = Pylons[best];
            var targetName = $"the pylon you are linking to ({bestDist:0} m away)";
            var rotP = p.transform.rotation;
            var rotT = target.transform.rotation;

            // A pylon with one rail may turn its arm about its column for the new rail, if the vehicles would not clear
            // its column otherwise. Measured before anything turns: the gap at its neighbour's column and who rides on
            // that rail.
            var arms = new List<ArmTurn>();
            foreach (var x in new[] { p, target })
            {
                var n = LinkCount(x) == 1 ? Other(x, null) : null;
                if (n == null)
                    continue;    // no rail yet, or its neighbour isn't loaded: its arm stays
                var m = Other(n, x);
                var rx = x.RailPoint.position;
                var rn = n.RailPoint.position;
                var length = Vector3.Distance(rx, rn);
                arms.Add(new ArmTurn
                {
                    Pylon = x,
                    Neighbour = n,
                    Name = x == p ? "this pylon" : targetName,
                    Built = x.transform.rotation,
                    NeighbourGap = Clearance(n.transform.position, rn, m?.RailPoint.position, rx, out _),
                    Riders = MonorailVehicle.All
                        .Where(v => v != null && v.Track != null
                            && (v.Track.From == x && v.Track.To == n || v.Track.From == n && v.Track.To == x))
                        .Select(v => (v, v.Track.From == n ? v.Track.D : length - v.Track.D))
                        .ToList(),
                    // not on a rail at the moment (being built, or between snaps) but within snapping reach of this
                    // one: they go where the rail goes, or they might be left too far from it to ever snap
                    Loose = MonorailVehicle.All
                        .Where(v => v != null && v.Track == null && DistanceToSegment(v.transform.position, rn, rx) <= MonorailVehicle.SnapDistance)
                        .Select(v => (v, AlongSegment(v.transform.position, rn, rx)))
                        .ToList(),
                    Crowd = MonorailVehicle.All.FirstOrDefault(v => v != null && Vector3.Distance(v.transform.position, rx) < CrowdDistance),
                });
            }
            // a Prawn carrier with its deck out stands where it is: that rail may not move
            foreach (var a in arms)
                if (a.Riders.Any(r => !r.v.Stowed))
                {
                    a.Fixed = true;
                    a.Blocked = new Check
                    {
                        Pylon = a.Pylon,
                        Test = "deck out",
                        Message = $"{Cap(a.Name)} would have to turn its arm to clear its column, which moves its rail: "
                            + "slide the Prawn carrier's deck in, then click this pylon again",
                    };
                }

            // Sets the arms: the turning ones by their angle from the built rotation, a lone pylon perpendicular to the
            // new rail (both lone: aligned twice, as each one's rail point moves the other's target)
            void Apply()
            {
                p.transform.rotation = rotP;
                target.transform.rotation = rotT;
                foreach (var a in arms)
                    a.Pylon.transform.rotation = Quaternion.AngleAxis(a.Angle, Vector3.up) * a.Built;
                var loneP = LinkCount(p) == 0;
                var loneT = LinkCount(target) == 0;
                if (loneP)
                    AlignArm(p, target.RailPoint.position);
                if (loneT)
                    AlignArm(target, p.RailPoint.position);
                if (loneP && loneT)
                    AlignArm(p, target.RailPoint.position);
            }

            LinkReport report;
            try
            {
                Apply();
                report = Evaluate(p, target, targetName, arms);
                // The arms as built don't clear: try the arm settings, smallest turn first. The first one that passes
                // is taken, or a slightly bigger turn (up to PreferWithin more) that gives GoodClearance. Never a swing
                // past MaxCrowdedSwing while a vehicle stands near the pylon. Two rounds when both pylons may turn, as
                // each one's rail point moves the other's corner.
                for (var round = 0; round < 2 && !report.Ok && arms.Count > 0; round++)
                {
                    foreach (var a in arms.Where(x => !x.Fixed))
                    {
                        float? good = null, fair = null;
                        foreach (var angle in ArmAngles())
                        {
                            if (fair != null && Mathf.Abs(angle) > Mathf.Abs(fair.Value) + PreferWithin)
                                break;
                            a.Angle = angle;
                            Apply();
                            var r = Evaluate(p, target, targetName, arms);
                            if (r.OkAt(a.Pylon) && r.OkAt(a.Neighbour) && r.OkAt(null))
                            {
                                if (a.Crowd != null && Mathf.Abs(angle) > MaxCrowdedSwing)
                                {
                                    if (fair == null)
                                        a.Blocked = new Check
                                        {
                                            Pylon = a.Pylon,
                                            Test = "vehicle near a big swing",
                                            Message = $"{Cap(a.Name)} would have to swing its arm round to the other side of its "
                                                + $"column, moving its rail: move the {VehicleName(a.Crowd)} near it at least "
                                                + $"{CrowdDistance:0} m away, then click this pylon again",
                                        };
                                    break;
                                }
                                if (angle == 0f || r.GapAt(a.Pylon, p) >= GoodClearance)
                                {
                                    good = angle;
                                    break;
                                }
                                if (fair == null)
                                    fair = angle;
                            }
                            else if (angle != 0f && a.Blocked == null && r.OkAt(a.Pylon))
                                a.Blocked = r.Failures.FirstOrDefault(f => f.Pylon == a.Neighbour);
                        }
                        a.Angle = good ?? fair ?? 0f;
                    }
                    Apply();
                    report = Evaluate(p, target, targetName, arms);
                }
            }
            catch (System.Exception e)
            {
                // never leave a pylon at a trial angle: the game would save it, with its rail not rebuilt
                p.transform.rotation = rotP;
                target.transform.rotation = rotT;
                Plugin.Logger.LogError($"Monorail: laying a rail {p.Id} - {target.Id} failed, both pylons left as they were: {e}");
                return "Monorail: the rail couldn't be laid (an error, see the log)";
            }

            if (!report.Ok)
            {
                p.transform.rotation = rotP;
                target.transform.rotation = rotT;
                var shown = report.Failures[0];
                // the column is in the way and turning the arm would spoil the rail it already carries: say that
                var blocked = arms.FirstOrDefault(a => a.Pylon == shown.Pylon)?.Blocked;
                if (blocked != null && (shown.Test == "clearance" || shown.Test == "turn"))
                    shown = blocked;
                Plugin.Logger.LogInfo($"Monorail: rail {p.Id} - {target.Id} refused ({string.Join(", ", report.Failures.Select(f => f.Test))}"
                    + $"{(shown != report.Failures[0] ? $"; turning the arm fails: {shown.Test}" : "")}): {report.Numbers}");
                return shown.Message;
            }

            Links.Add(Key(p.Id, target.Id));
            RebuildAround(p);
            RebuildAround(target);
            var turned = arms.Where(a => a.Angle != 0f).ToList();
            foreach (var a in turned)
                MoveRiders(a);
            // every vehicle on a rail whose corner changed takes its new yaw now, not on its next move
            var touched = new HashSet<MonorailPylon> { p, target };
            foreach (var a in turned)
                touched.Add(a.Neighbour);
            foreach (var v in MonorailVehicle.All)
                if (v != null && v.Track != null && v.Track.IsValid && (touched.Contains(v.Track.From) || touched.Contains(v.Track.To)))
                    v.Place();
            Plugin.Logger.LogInfo($"Monorail: rail {p.Id} - {target.Id} laid: {report.Numbers}"
                + string.Concat(turned.Select(a => $", arm of {a.Pylon.Id} turned {a.Angle:0} degrees, {a.Riders.Count} vehicle(s) moved")));
            if (turned.Count == 0)
                return null;
            // an existing pylon can turn without a click (a new pylon links itself): always say so
            return "Monorail: rail laid. " + string.Join(" ", turned.Select(a =>
                $"{Cap(a.Name)} turned its arm {Mathf.Abs(a.Angle):0} degrees so the vehicles clear its column"
                + (a.Riders.Count > 0 ? $"; the {a.Riders.Count} vehicle(s) on its other rail moved with it." : ".")));
        }

        private static string VehicleName(MonorailVehicle v) =>
            v is MonorailPrawnCarrier ? "Prawn carrier" : v is MonorailPod ? "pod" : "wagon";

        private static float AlongSegment(Vector3 pos, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            return Mathf.Clamp01(Vector3.Dot(pos - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f)) * ab.magnitude;
        }

        private static float DistanceToSegment(Vector3 pos, Vector3 a, Vector3 b) =>
            Vector3.Distance(pos, a + (b - a).normalized * AlongSegment(pos, a, b));

        // 0, +2, -2, +4, ... +178, -178, 180
        private static IEnumerable<float> ArmAngles()
        {
            yield return 0f;
            for (var a = ArmStep; a < 180f; a += ArmStep)
            {
                yield return a;
                yield return -a;
            }
            yield return 180f;
        }

        private static string Cap(string s) => char.ToUpperInvariant(s[0]) + s.Substring(1);

        // A pylon with one rail whose arm may turn for a new rail
        private sealed class ArmTurn
        {
            public MonorailPylon Pylon, Neighbour;
            public string Name;               // for the player: "this pylon" or "the pylon you are linking to (...)"
            public Quaternion Built;          // its rotation before this link
            public float Angle;               // the turn about its column tried or chosen, degrees
            public float NeighbourGap;        // the gap at the neighbour's column before any turn
            public List<(MonorailVehicle v, float fromNeighbour)> Riders;
            public List<(MonorailVehicle v, float fromNeighbour)> Loose;   // off the rail but within snapping reach
            public MonorailVehicle Crowd;     // a vehicle within CrowdDistance of its rail point, or null
            public Check Blocked;             // why turning it fails, for the message
            public bool Fixed;                // it may not turn (a Prawn carrier's deck is out on its rail)
        }

        private sealed class Check
        {
            public MonorailPylon Pylon;       // the pylon whose column, turn or rail it is about (null: the new rail)
            public string Test, Message;
        }

        private sealed class LinkReport
        {
            public float Span, Slope, TurnA, TurnB, ArmA, ArmB, GapA, GapB;
            public string VehicleA, VehicleB;
            public string IdA, IdB;
            public readonly List<Check> Failures = new List<Check>();

            public bool Ok => Failures.Count == 0;
            public bool OkAt(MonorailPylon p) => Failures.All(f => f.Pylon != p);
            public float GapAt(MonorailPylon p, MonorailPylon a) => p == a ? GapA : GapB;

            public void Fail(MonorailPylon p, string test, string message) =>
                Failures.Add(new Check { Pylon = p, Test = test, Message = message });

            public string Numbers =>
                $"span {Span:0.0} m, slope {Slope:0.0}, turn {TurnA:0.0} at {IdA} / {TurnB:0.0} at {IdB}, "
                + $"arm-to-rail angle {ArmA:0} / {ArmB:0}, column gap {GapA:0.00} m ({VehicleA}) / {GapB:0.00} m ({VehicleB})";
        }

        // Every rule for a rail between a (the pylon clicked or just built) and b, with the arms as they are now
        private static LinkReport Evaluate(MonorailPylon a, MonorailPylon b, string nameB, List<ArmTurn> arms)
        {
            var ra = a.RailPoint.position;
            var rb = b.RailPoint.position;
            var prevA = Other(a, b)?.RailPoint.position;
            var prevB = Other(b, a)?.RailPoint.position;
            var d = rb - ra;
            var r = new LinkReport
            {
                IdA = a.Id,
                IdB = b.Id,
                Span = d.magnitude,
                Slope = SlopeOf(d),
                TurnA = Turn(prevA, ra, rb),
                TurnB = Turn(prevB, rb, ra),
                ArmA = ArmAngle(a, rb),
                ArmB = ArmAngle(b, ra),
            };
            r.GapA = Clearance(a.transform.position, ra, prevA, rb, out r.VehicleA);
            r.GapB = Clearance(b.transform.position, rb, prevB, ra, out r.VehicleB);
            // the player is at a (the pylon clicked or just built); b is "the pylon you are linking to"
            const string FixA = "move the pylon you are linking to so the line bends less at this one, or put a pylon in between";
            const string FixB = "move this pylon so the line bends less at the pylon you are linking to, or put a pylon in between";

            if (r.Span > MaxSpan)
                r.Fail(null, "span", $"Too far: {r.Span:0} m between the rail ends, {MaxSpan:0} m at most: put a pylon in between");
            else if (r.Span < MinSpan)
                r.Fail(null, "span", $"Too close: {r.Span:0.0} m between the rail ends, {MinSpan:0} m at least: move this pylon further away");
            if (r.Slope > MaxSlope)
                r.Fail(null, "slope", $"Too steep: {r.Slope:0} degrees, {MaxSlope:0} at most: raise or lower one of the pylons "
                    + "(Up/Down on its column), or put a pylon in between");
            if (r.TurnA > MaxTurn)
                r.Fail(a, "turn", $"Too sharp a turn at this pylon: {r.TurnA:0} degrees, {MaxTurn:0} at most: {FixA}");
            if (r.TurnB > MaxTurn)
                r.Fail(b, "turn", $"Too sharp a turn at {nameB}: {r.TurnB:0} degrees, {MaxTurn:0} at most: {FixB}");
            var turnsA = arms.Any(x => x.Pylon == a) ? ", whichever way its arm turns" : "";
            var turnsB = arms.Any(x => x.Pylon == b) ? ", whichever way its arm turns" : "";
            if (r.GapA < MinClearance)
                r.Fail(a, "clearance", $"A {r.VehicleA} would hit this pylon's column{turnsA}: {FixA}");
            if (r.GapB < MinClearance)
                r.Fail(b, "clearance", $"A {r.VehicleB} would hit the column of {nameB}{turnsB}: {FixB}");

            // a turned arm moves the end of the rail the pylon already carries: that rail and the corner at its other
            // end must still pass (a corner that was already tight from an older rule may not get tighter)
            foreach (var t in arms)
            {
                if (t.Angle == 0f)
                    continue;
                var x = t.Pylon;
                var n = t.Neighbour;
                var rx = x.RailPoint.position;
                var rn = n.RailPoint.position;
                var m = Other(n, x)?.RailPoint.position;
                var lead = $"{Cap(x == a ? "this pylon" : nameB)} would have to turn its arm to clear its column, but then ";
                var tail = ": " + (x == a ? FixA : FixB);
                var len = Vector3.Distance(rx, rn);
                if (len > MaxSpan || len < MinSpan)
                    r.Fail(n, "neighbour span", $"{lead}its other rail would be {len:0.0} m long{tail}");
                else if (SlopeOf(rx - rn) > MaxSlope)
                    r.Fail(n, "neighbour slope", $"{lead}its other rail would be too steep{tail}");
                else if (Turn(m, rn, rx) > MaxTurn)
                    r.Fail(n, "neighbour turn", $"{lead}its other rail would turn too sharply at the next pylon{tail}");
                else
                {
                    var gap = Clearance(n.transform.position, rn, m, rx, out var vehicle);
                    if (gap < MinClearance && gap < t.NeighbourGap - 0.01f)
                        r.Fail(n, "neighbour clearance", $"{lead}a {vehicle} would hit the next pylon's column{tail}");
                }
            }
            return r;
        }

        // Puts the vehicles on a pylon's rail back on it after its arm turned: each keeps its distance along the track
        // from the neighbour, whose end didn't move. One that would be past the turned pylon goes on round the
        // corner onto the new rail; the travel sense of its TrackPos is kept, so its facing and a call stay right.
        private static void MoveRiders(ArmTurn a)
        {
            var length = Vector3.Distance(a.Pylon.RailPoint.position, a.Neighbour.RailPoint.position);
            foreach (var (v, fromNeighbour) in a.Riders)
            {
                if (v == null || v.Track == null)
                    continue;
                var t = new TrackPos(v.Track.From, v.Track.To, 0f);
                if (!t.Move(v.Track.From == a.Neighbour ? fromNeighbour : length - fromNeighbour))
                    Plugin.Logger.LogWarning($"Monorail: a {VehicleName(v)} was put at the end of the line after pylon {a.Pylon.Id} turned its arm");
                v.Track = t;
                v.Place();
            }
            // one not on a rail goes to the same spot along the moved rail, so it can still snap to it
            foreach (var (v, fromNeighbour) in a.Loose)
            {
                if (v == null || v.Track != null)
                    continue;
                var t = new TrackPos(a.Neighbour, a.Pylon, 0f);
                t.Move(fromNeighbour);
                v.transform.position = t.Position;
            }
        }

        private static float SlopeOf(Vector3 d) => Mathf.Atan2(Mathf.Abs(d.y), new Vector3(d.x, 0f, d.z).magnitude) * Mathf.Rad2Deg;

        // The turn at rail point r between the rail from prev and the one to next (0 at the end of the line)
        private static float Turn(Vector3? prev, Vector3 r, Vector3? next) =>
            prev == null || next == null ? 0f : Vector3.Angle(r - prev.Value, next.Value - r);

        // For the log: the plan-view angle between p's arm (column to rail point) and the rail leaving it towards to
        private static float ArmAngle(MonorailPylon p, Vector3 to) =>
            Vector3.Angle(TrackPos.Flat(p.RailPoint.position - p.transform.position), TrackPos.Flat(to - p.RailPoint.position));

        // The smallest plan-view gap (m) between a column (a circle of ColumnRadius about column) and any vehicle
        // footprint passing rail point r on the rails from r towards a and b (null: the line ends at r), turned the way
        // TrackPos.SmoothDir turns it: towards the corner's bisector over the last 1.5 m (half the rail, if shorter).
        // Negative when they overlap. vehicle: the footprint that comes closest.
        private static float Clearance(Vector3 column, Vector3 r, Vector3? a, Vector3? b, out string vehicle)
        {
            var best = float.MaxValue;
            vehicle = Footprints[0].Name;
            var c = new Vector2(column.x, column.z);
            for (var i = 0; i < 2; i++)
            {
                var end = i == 0 ? a : b;
                var other = i == 0 ? b : a;
                if (end == null)
                    continue;
                var span = end.Value - r;
                var len = span.magnitude;
                var outDir = Flat2(span);
                if (len < 0.01f || outDir == Vector2.zero)
                    continue;
                var inDir = other == null ? outDir : Flat2(r - other.Value);
                if (inDir == Vector2.zero)
                    inDir = outDir;
                var turn = Vector2.SignedAngle(inDir, outDir);
                var blend = Mathf.Min(1.5f, len / 2f);
                var reach = Mathf.Min(len, SweepReach);
                var steps = Mathf.Max(1, Mathf.CeilToInt(reach / SweepStep));
                for (var k = 0; k <= steps; k++)
                {
                    var dist = reach * k / steps;
                    var yaw = other == null || dist >= blend ? outDir : Rotate(inDir, turn * (0.5f + 0.5f * dist / blend));
                    var at = r + span * (dist / len);
                    var rel = c - new Vector2(at.x, at.z);
                    var along = Mathf.Abs(Vector2.Dot(rel, yaw));
                    var across = Mathf.Abs(Vector2.Dot(rel, new Vector2(-yaw.y, yaw.x)));
                    foreach (var f in Footprints)
                    {
                        var dl = along - f.HalfLength;
                        var dw = across - f.HalfWidth;
                        var gap = (dl > 0f || dw > 0f ? new Vector2(Mathf.Max(dl, 0f), Mathf.Max(dw, 0f)).magnitude : Mathf.Max(dl, dw))
                            - ColumnRadius;
                        if (gap < best)
                        {
                            best = gap;
                            vehicle = f.Name;
                        }
                    }
                }
            }
            return best;
        }

        private static Vector2 Flat2(Vector3 v) => new Vector2(v.x, v.z).normalized;

        // counterclockwise, like Vector2.SignedAngle
        private static Vector2 Rotate(Vector2 v, float degrees)
        {
            var rad = degrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(rad);
            var sin = Mathf.Sin(rad);
            return new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
        }

        // Why p's rail point can't move to railPoint (telescoping), or null: its rails must stay within the span and
        // slope limits and the turn at p within MaxTurn
        public static string CheckHeight(MonorailPylon p, Vector3 railPoint)
        {
            var neighbours = NeighbourIds(p.Id).Select(id => Pylons.TryGetValue(id, out var n) ? n : null).Where(n => n != null).ToList();
            foreach (var n in neighbours)
            {
                var d = n.RailPoint.position - railPoint;
                var flat = new Vector3(d.x, 0f, d.z).magnitude;
                if (d.magnitude > MaxSpan)
                    return $"The rail to the next pylon would be longer than {MaxSpan:0} m";
                if (Mathf.Atan2(Mathf.Abs(d.y), flat) * Mathf.Rad2Deg > MaxSlope)
                    return $"Too steep: the rail to the next pylon would climb more than {MaxSlope:0} degrees";
            }
            if (neighbours.Count == 2
                && Vector3.Angle(railPoint - neighbours[0].RailPoint.position, neighbours[1].RailPoint.position - railPoint) > MaxTurn)
                return $"Too sharp a turn at this pylon: {MaxTurn:0} degrees at most";
            return null;
        }

        // Turns p about its column so its arm is perpendicular to the rail towards target, keeping the side
        // closer to where the arm points now
        private static void AlignArm(MonorailPylon p, Vector3 target)
        {
            var arm = p.RailPoint.position - p.transform.position;
            arm.y = 0f;
            var armLen = arm.magnitude;
            var toTarget = target - p.transform.position;
            toTarget.y = 0f;
            var dist = toTarget.magnitude;
            if (armLen < 0.01f || dist <= armLen)
                return;

            // RailPoint = foot + arm, rail along (target - RailPoint): perpendicular when cos(arm, toTarget) = armLen / dist
            var phi = Mathf.Acos(armLen / dist) * Mathf.Rad2Deg;
            var baseDir = toTarget / dist;
            var c1 = Quaternion.AngleAxis(phi, Vector3.up) * baseDir;
            var c2 = Quaternion.AngleAxis(-phi, Vector3.up) * baseDir;
            var wanted = Vector3.Angle(c1, arm) <= Vector3.Angle(c2, arm) ? c1 : c2;
            var turn = Vector3.SignedAngle(arm, wanted, Vector3.up);
            p.transform.rotation = Quaternion.AngleAxis(turn, Vector3.up) * p.transform.rotation;
        }

        // ------------------------------------------------------------------ queries

        // The closest rail point to pos, within maxDist
        public static TrackPos NearestPoint(Vector3 pos, float maxDist)
        {
            TrackPos best = null;
            var bestDist = maxDist;
            foreach (var (a, b) in LoadedLinks())
            {
                var pa = a.RailPoint.position;
                var ab = b.RailPoint.position - pa;
                var t = Mathf.Clamp(Vector3.Dot(pos - pa, ab) / ab.sqrMagnitude, 0f, 1f);
                var dist = Vector3.Distance(pos, pa + ab * t);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = new TrackPos(a, b, t * ab.magnitude);
                }
            }
            return best;
        }

        // The rail point closest to a ray (the player's aim): at most maxRay along it and maxDist off it
        public static TrackPos NearestToRay(Ray ray, float maxRay, float maxDist)
        {
            TrackPos best = null;
            var bestDist = maxDist;
            foreach (var (a, b) in LoadedLinks())
            {
                var pa = a.RailPoint.position;
                var ab = b.RailPoint.position - pa;
                var len = ab.magnitude;
                var u = ab / len;
                // closest points between the ray and the rail line, then clamped to the rail
                var w = pa - ray.origin;
                var bDot = Vector3.Dot(ray.direction, u);
                var denom = 1f - bDot * bDot;
                var s = denom < 1e-4f ? 0f : (bDot * Vector3.Dot(ray.direction, w) - Vector3.Dot(u, w)) / denom;
                s = Mathf.Clamp(s, 0f, len);
                var onRail = pa + u * s;
                var t = Mathf.Clamp(Vector3.Dot(onRail - ray.origin, ray.direction), 0f, maxRay);
                var dist = Vector3.Distance(onRail, ray.origin + ray.direction * t);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = new TrackPos(a, b, s);
                }
            }
            return best;
        }

        private static IEnumerable<(MonorailPylon, MonorailPylon)> LoadedLinks()
        {
            foreach (var link in Links)
            {
                var bar = link.IndexOf('|');
                if (bar < 0)
                    continue;
                if (Pylons.TryGetValue(link.Substring(0, bar), out var a) && a != null
                    && Pylons.TryGetValue(link.Substring(bar + 1), out var b) && b != null)
                    yield return (a, b);
            }
        }

        // ------------------------------------------------------------------ rail meshes

        public static void RebuildAround(MonorailPylon p)
        {
            foreach (var id in NeighbourIds(p.Id).ToList())
            {
                if (!Pylons.TryGetValue(id, out var n) || n == null)
                    continue;
                BuildSpan(p, n);
                // the neighbour's far rail shares its mitre with this one
                var far = Other(n, p);
                if (far != null)
                    BuildSpan(n, far);
            }
        }

        private static void DestroySpan(string key)
        {
            if (Spans.TryGetValue(key, out var go))
            {
                if (go != null)
                {
                    Object.Destroy(go.GetComponent<MeshFilter>().sharedMesh);
                    Object.Destroy(go);
                }
                Spans.Remove(key);
            }
        }

        private static void BuildSpan(MonorailPylon a, MonorailPylon b)
        {
            var key = Key(a.Id, b.Id);
            DestroySpan(key);
            if (!RailTemplate.Ready)
                return;

            var pa = a.RailPoint.position;
            var pb = b.RailPoint.position;
            var along = (pb - pa).normalized;
            var frame = Quaternion.LookRotation(along, Vector3.up);
            var side = frame * Vector3.right;
            var up = frame * Vector3.up;

            // mitre planes: the bisector at a joint, square at the end of the line
            var prev = Other(a, b);
            var next = Other(b, a);
            var nA = prev == null ? along : ((pa - prev.RailPoint.position).normalized + along).normalized;
            var nB = next == null ? along : (along + (next.RailPoint.position - pb).normalized).normalized;

            var go = new GameObject($"MonorailRail {key}");
            go.transform.position = pa;
            go.transform.rotation = Quaternion.identity;
            go.AddComponent<MeshFilter>().sharedMesh = RailTemplate.Stretch(pb - pa, along, side, up, nA, nB);
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = RailTemplate.Materials;
            var sky = go.AddComponent<SkyApplier>();
            sky.renderers = new Renderer[] { renderer };
            sky.anchorSky = Skies.Auto;
            Spans[key] = go;
        }

        // A hidden copy of the rail pieces from the bundle, measured once: the 1 m beam template (stretched along each
        // span) and the beam-end sleeve (placed at both ends). Older bundles only have the beam.
        private static class RailTemplate
        {
            private struct Vert
            {
                public float A, S, H;        // along, side, height in the template
                public Vector3 N;            // normal as (along, side, height)
                public Vector2 UV;
                public int Twin;             // the near-end vertex a far vertex stretches from (-1 when none)
            }

            private class Piece
            {
                public Vert[] Verts;
                public int[][] Triangles;    // per submesh
                public int[] Slot;           // submesh -> index in Materials
            }

            private static readonly string[] AssetNames =
                { "Assets/Monorail/Models/Monorail_Rail.fbx", "Monorail_Rail.fbx", "Monorail_Rail.prefab" };

            private static Piece _beam, _sleeve;
            private static Vector3 _alongT, _sideT;
            public static Material[] Materials;
            private static bool _tried;

            public static bool Ready
            {
                get
                {
                    if (!_tried)
                        Load();
                    return _beam != null;
                }
            }

            private static void Load()
            {
                _tried = true;
                var asset = AssetNames.Select(n => Plugin.AssetBundle.LoadAsset<GameObject>(n)).FirstOrDefault(a => a != null);
                if (asset == null)
                {
                    Plugin.Logger.LogError("Monorail_Rail is missing from the bundle: rails can't be drawn");
                    return;
                }
                var template = Object.Instantiate(asset);
                template.SetActive(false);
                Object.DontDestroyOnLoad(template);
                template.transform.position = Vector3.zero;
                MaterialUtils.ApplySNShaders(template);

                var filters = template.GetComponentsInChildren<MeshFilter>(true);
                var beam = filters.FirstOrDefault(f => f.name == "MR_RailBeam") ?? filters.FirstOrDefault();
                if (beam == null || !beam.sharedMesh.isReadable)
                {
                    Plugin.Logger.LogError("Monorail_Rail beam is missing or not readable (Read/Write in the import settings)");
                    return;
                }

                // the template runs 1 m along one horizontal axis from the rail line; find which and its sign
                var m = beam.transform.localToWorldMatrix;
                var pos = beam.sharedMesh.vertices.Select(v => m.MultiplyPoint3x4(v)).ToArray();
                var minX = pos.Min(p => p.x);
                var maxX = pos.Max(p => p.x);
                var minZ = pos.Min(p => p.z);
                var maxZ = pos.Max(p => p.z);
                _alongT = maxX - minX >= maxZ - minZ
                    ? (maxX > -minX ? Vector3.right : Vector3.left)
                    : (maxZ > -minZ ? Vector3.forward : Vector3.back);
                _sideT = Vector3.Cross(Vector3.up, _alongT);

                var materials = new List<Material>();
                _beam = MakePiece(beam, materials, true);
                var sleeve = filters.FirstOrDefault(f => f.name == "MR_RailSleeve");
                if (sleeve != null && sleeve.sharedMesh.isReadable)
                    _sleeve = MakePiece(sleeve, materials, false);
                Materials = materials.ToArray();
            }

            private static Piece MakePiece(MeshFilter mf, List<Material> materials, bool stretched)
            {
                var mesh = mf.sharedMesh;
                var m = mf.transform.localToWorldMatrix;
                var pos = mesh.vertices;
                var nrm = mesh.normals;
                var uv = mesh.uv;
                var verts = new Vert[pos.Length];
                for (var i = 0; i < pos.Length; i++)
                {
                    var p = m.MultiplyPoint3x4(pos[i]);
                    var n = m.MultiplyVector(nrm[i]).normalized;
                    var local = new Vector3(Vector3.Dot(n, _alongT), Vector3.Dot(n, _sideT), n.y);
                    verts[i] = new Vert
                    {
                        A = Vector3.Dot(p, _alongT),
                        S = Vector3.Dot(p, _sideT),
                        H = p.y,
                        N = stretched ? SectionNormal(local) : local,
                        UV = uv[i],
                        Twin = -1,
                    };
                }

                if (stretched)
                {
                    // twins: same section point, normal and V at the other end (the along part of the normal keeps the
                    // two end caps apart)
                    var near = new Dictionary<string, int>();
                    for (var i = 0; i < verts.Length; i++)
                        if (verts[i].A < 0.5f)
                            near[TwinKey(verts[i])] = i;
                    for (var i = 0; i < verts.Length; i++)
                        if (verts[i].A >= 0.5f && near.TryGetValue(TwinKey(verts[i]), out var twin))
                            verts[i].Twin = twin;
                }

                var shared = mf.GetComponent<MeshRenderer>().sharedMaterials;
                var piece = new Piece { Verts = verts, Triangles = new int[mesh.subMeshCount][], Slot = new int[mesh.subMeshCount] };
                for (var s = 0; s < mesh.subMeshCount; s++)
                {
                    piece.Triangles[s] = mesh.GetTriangles(s);
                    var mat = shared[Mathf.Min(s, shared.Length - 1)];
                    var slot = materials.IndexOf(mat);
                    if (slot < 0)
                    {
                        materials.Add(mat);
                        slot = materials.Count - 1;
                    }
                    piece.Slot[s] = slot;
                }
                return piece;
            }

            // A long face's normal lies in the section: drop any lean along the rail (smooth-shaded templates lean
            // towards the end caps, which would tilt the shading over the whole span). End caps keep theirs.
            private static Vector3 SectionNormal(Vector3 n) =>
                Mathf.Abs(n.x) >= 0.7f ? n : new Vector3(0f, n.y, n.z).normalized;

            // rounded to ints, so -0 and 0 match; the along part only tells the two end caps apart
            private static string TwinKey(Vert v) =>
                $"{R(v.S, 1000)}|{R(v.H, 1000)}|{(v.N.x >= 0.7f ? 1 : v.N.x <= -0.7f ? -1 : 0)}|{R(v.N.y, 100)}|{R(v.N.z, 100)}|{R(v.UV.y, 10000)}";

            private static int R(float x, float scale) => Mathf.RoundToInt(x * scale);

            // One span from the origin to span: the beam stretched, each end cut on its mitre plane (normals nA, nB),
            // and a sleeve at each end (the far one turned to face back along the rail)
            public static Mesh Stretch(Vector3 span, Vector3 along, Vector3 side, Vector3 up, Vector3 nA, Vector3 nB)
            {
                var length = span.magnitude;
                var vertices = new List<Vector3>();
                var normals = new List<Vector3>();
                var uvs = new List<Vector2>();
                var triangles = Materials.Select(_ => new List<int>()).ToArray();

                void AddTriangles(Piece piece, int first)
                {
                    for (var s = 0; s < piece.Triangles.Length; s++)
                        triangles[piece.Slot[s]].AddRange(piece.Triangles[s].Select(i => i + first));
                }

                AddTriangles(_beam, vertices.Count);
                foreach (var v in _beam.Verts)
                {
                    var far = v.A >= 0.5f;
                    var section = side * v.S + up * v.H;
                    // slide the end vertex along the rail onto the mitre plane through the rail point
                    var n = far ? nB : nA;
                    var dn = Vector3.Dot(along, n);
                    var shift = Mathf.Abs(dn) < 0.2f ? 0f : -Vector3.Dot(section, n) / dn;
                    vertices.Add((far ? span : Vector3.zero) + section + along * shift);
                    normals.Add((along * v.N.x + side * v.N.y + up * v.N.z).normalized);
                    var uv = v.UV;
                    if (far && v.Twin >= 0)
                    {
                        var u0 = _beam.Verts[v.Twin].UV.x;
                        uv.x = u0 + (uv.x - u0) * length;
                    }
                    uvs.Add(uv);
                }

                if (_sleeve != null)
                    foreach (var sign in new[] { 1f, -1f })
                    {
                        AddTriangles(_sleeve, vertices.Count);
                        var origin = sign > 0f ? Vector3.zero : span;
                        foreach (var v in _sleeve.Verts)
                        {
                            vertices.Add(origin + along * (sign * v.A) + side * (sign * v.S) + up * v.H);
                            normals.Add(along * (sign * v.N.x) + side * (sign * v.N.y) + up * v.N.z);
                            uvs.Add(v.UV);
                        }
                    }

                var mesh = new Mesh { name = "MonorailRail" };
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.subMeshCount = triangles.Length;
                for (var s = 0; s < triangles.Length; s++)
                    mesh.SetTriangles(triangles[s], s);
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
