#if SN
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // Every collider of a finished module that the player walks on or bumps into: floor, roof, corner posts, the walls
    // of its outer sides (solid, or round a window or doorway), an Arch's wall, and the static parts of the dividers it
    // owns (wall, door jambs and lintel, tail, node posts). It is deliberately NOT under the module:
    // Builder.CheckAsSubModule refuses a piece without allowedOnConstructables on anything under a Constructable
    // ("HasComponent<Constructable>" is GetComponentInParent), and BuilderTool aims at the Constructable above what it
    // hits. With the shell apart, the game's own interior items stand on the floor and hang on the walls (inner walls
    // too), and aiming at a wall from inside does not select the whole module. Made and destroyed by its
    // ModuleController, rebuilt whenever what it is made from changes, never saved.
    //
    // Revision 3: on an Open side there is no wall and the floor and roof reach the cell face, where the neighbour's
    // begin: one continuous floor, no slot, no step. The same on an Arch side (the Arch's wall stands on it).
    public class HabitatShell : MonoBehaviour
    {
        public ModuleController Module;
        private string _key;
        private Transform _content;
        public int Pieces { get; private set; }

        public static HabitatShell Create(ModuleController module)
        {
            var go = new GameObject($"HabitatShell {module.Id}");
            go.transform.SetPositionAndRotation(module.transform.position, module.transform.rotation);
            var shell = go.AddComponent<HabitatShell>();
            shell.Module = module;
            return shell;
        }

        // what the colliders are made from, as text: rebuilt when it changes
        private static string KeyOf(ModuleController m)
        {
            var sb = new StringBuilder();
            for (int s = 0; s < 4; s++)
                sb.Append(m.Sides[s]).Append(',');
            for (int k = 0; k < 4; k++)
                sb.Append(m.CornerPost[k] ? 'P' : 's');
            sb.Append($"|{m.FloorState}{m.FloorQuadrant}|{m.RoofState}{m.RoofQuadrant}|");
            for (int q = 0; q < 4; q++)
                sb.Append(m.FloorOpenQ[q] ? 'o' : '-').Append(m.RoofOpenQ[q] ? 'o' : '-');
            foreach (var f in m.ShellDividers)
                if (f != null)
                    sb.Append($"{f.Id}:{f.Kind}:{(f.ShowTail ? 1 : 0)}{(f.ShowNearPost ? 1 : 0)}{(f.ShowFarPost ? 1 : 0)}:{f.transform.position.GetHashCode()};");
            foreach (var f in ShellStairs(m))
            {
                BuilderSnap.StairsLowerSidesOpen(f, out bool outer, out bool far);
                sb.Append($"stairs {f.Id}:{f.transform.position.GetHashCode()}:{f.transform.rotation.GetHashCode()}:{(outer ? 'o' : '-')}{(far ? 'o' : '-')};");
            }
            return sb.ToString();
        }

        // the module's finished Stairs while a module stands below (their colliders are in this, the upper module's, shell)
        private static List<FittingController> ShellStairs(ModuleController m)
        {
            var list = new List<FittingController>();
            if (m.Below == null)
                return list;
            foreach (var f in m.FloorFittings)
                if (f != null && f.Kind == FittingKind.Stairs && f.IsFinished && f.Side >= 0)
                    list.Add(f);
            return list;
        }

        public void Rebuild(bool force = false)
        {
            var m = Module;
            if (m == null)
                return;
            string key = KeyOf(m);
            if (!force && key == _key && _content != null)
                return;
            _key = key;
            if (_content != null)
                Destroy(_content.gameObject);
            _content = new GameObject("Colliders").transform;
            _content.SetParent(transform, false);
            Pieces = 0;

            bool floorOpen = m.FloorState == SlabState.Open, roofOpen = m.RoofState == SlabState.Open;
            float y0 = floorOpen ? 0f : D.FloorTop, y1 = roofOpen ? D.RoofTop : D.Ceiling;

            // floor and roof: to the cell face where the side is shared, else to the wall's outer limit
            var e = new float[4];
            for (int s = 0; s < 4; s++)
                e[s] = m.Sides[s] == SideState.Open || m.Sides[s] == SideState.Arch ? D.Half : D.ShellOuter;
            if (!floorOpen)
                Slab("Floor", ShellKind.Floor, e, 0f, D.FloorTop, m.FloorState == SlabState.Hatch ? m.FloorQuadrant : -1,
                    m.FloorState == SlabState.Partial ? m.FloorOpenQ : null);
            if (!roofOpen)
                Slab("Roof", ShellKind.Roof, e, D.Ceiling, D.RoofTop, m.RoofState == SlabState.Hatch ? m.RoofQuadrant : -1,
                    m.RoofState == SlabState.Partial ? m.RoofOpenQ : null);

            // the corner posts (the post 1.8 .. 2.46 and the room's 0.4 x 0.4 corner column inside it, solid); a stub
            // corner (four modules round it) has nothing in the room
            for (int k = 0; k < 4; k++)
            {
                if (!m.CornerPost[k])
                    continue;
                float mid = (D.Post + D.ShellOuter) / 2f, size = D.ShellOuter - D.Post;
                Piece(_content, "Post", -1, ShellKind.Post, null, D.SideRotation(k) * new Vector3(mid, (y0 + y1) / 2f, mid), new Vector3(size, y1 - y0, size), D.SideRotation(k));
            }

            for (int s = 0; s < 4; s++)
            {
                var holder = new GameObject($"Side{s}_{m.Sides[s]}").transform;
                holder.SetParent(_content, false);
                holder.localRotation = D.SideRotation(s);
                switch (m.Sides[s])
                {
                    case SideState.Solid:
                        Wall(holder, s, -D.Post, D.Post, y0, y1);
                        break;
                    case SideState.Window:
                        Around(holder, s, D.WindowHalfWidth, D.WindowBottom, D.WindowTop, y0, y1);
                        break;
                    case SideState.Door:
                        // a Bubble Door, or (stage 5) a Dock Membrane with the Arch's opening
                        PanelController.Opening(m.Panels[s] != null ? m.Panels[s].Kind : PanelKind.Door, out float hw, out float d0, out float d1);
                        Around(holder, s, hw, d0, d1, y0, y1);
                        break;
                    case SideState.Arch:
                        Around(holder, s, D.ConnectionHalfWidth, D.FloorTop, D.ConnectionTop, y0, y1);
                        ArchSeam(holder, s, y0, y1);
                        break;
                    case SideState.Open:
                        OpenSeam(holder, s, y0, y1);
                        break;
                }
            }

            foreach (var f in m.ShellDividers)
                if (f != null)
                    Divider(f);
            foreach (var f in ShellStairs(m))
                Stairs(f);
        }

        // a slab from y0 to y1 over the module (extents per side), less a ladder opening in quadrant q (-1: none), or
        // (stage 4) less the open quarters: each opens only its field (to the half lines and the walls' inner faces),
        // keeping the lips out to the extents and, where the corner keeps its post, the corner column's square
        private void Slab(string name, ShellKind kind, float[] e, float y0, float y1, int q, bool[] openQ)
        {
            float x0 = -e[3], x1 = e[1], z0 = -e[2], z1 = e[0];
            float yc = (y0 + y1) / 2f, ys = y1 - y0;
            void Rect(float a0, float a1, float b0, float b1)
            {
                if (a1 - a0 > 0.001f && b1 - b0 > 0.001f)
                    Piece(_content, name, -1, kind, null, new Vector3((a0 + a1) / 2f, yc, (b0 + b1) / 2f), new Vector3(a1 - a0, ys, b1 - b0));
            }
            if (openQ != null)
            {
                for (int qi = 0; qi < 4; qi++)
                {
                    // in quadrant 0's frame the quarter is x -ex .. 0, z -ez .. 0; turned to quadrant qi (whole quarter
                    // turns keep rectangles rectangles)
                    var rq = D.SideRotation(qi);
                    float ex = e[(3 + qi) % 4], ez = e[(2 + qi) % 4], w = D.WallInner;
                    void QRect(float a0, float a1, float b0, float b1)
                    {
                        var p = rq * new Vector3(a0, 0f, b0);
                        var r = rq * new Vector3(a1, 0f, b1);
                        Rect(Mathf.Min(p.x, r.x), Mathf.Max(p.x, r.x), Mathf.Min(p.z, r.z), Mathf.Max(p.z, r.z));
                    }
                    if (!openQ[qi])
                    {
                        QRect(-ex, 0f, -ez, 0f);
                        continue;
                    }
                    QRect(-ex, -w, -ez, 0f);   // the lip (or the wall's foot) on the quadrant's -X side
                    QRect(-w, 0f, -ez, -w);    // and on its -Z side
                    if (Module.CornerPost[D.QuadrantCorner(qi)])
                        QRect(-w, -D.Post, -w, -D.Post);
                }
                return;
            }
            if (q < 0)
            {
                Rect(x0, x1, z0, z1);
                return;
            }
            var c = D.HatchCentre(q);
            float hx0 = c.x - D.HatchHalf, hx1 = c.x + D.HatchHalf, hz0 = c.z - D.HatchHalf, hz1 = c.z + D.HatchHalf;
            Rect(x0, hx0, z0, z1);
            Rect(hx1, x1, z0, z1);
            Rect(hx0, hx1, z0, hz0);
            Rect(hx0, hx1, hz1, z1);
        }

        // An Arch side: each module closes its own 4 cm from ShellOuter to the cell face beside and above the portal,
        // so the two Arch walls meet face to face (the floor and roof already reach the face). Colliders only.
        private void ArchSeam(Transform holder, int side, float y0, float y1)
        {
            float z0 = D.ShellOuter, z1 = D.Half, zc = (z0 + z1) / 2f, zs = z1 - z0;
            float h = y1 - y0, yc = (y0 + y1) / 2f;
            float x0 = D.ConnectionHalfWidth, x1 = D.ShellOuter;
            Piece(holder, "SeamJambLeft", side, ShellKind.Side, null, new Vector3(-(x0 + x1) / 2f, yc, zc), new Vector3(x1 - x0, h, zs));
            Piece(holder, "SeamJambRight", side, ShellKind.Side, null, new Vector3((x0 + x1) / 2f, yc, zc), new Vector3(x1 - x0, h, zs));
            Piece(holder, "SeamLintel", side, ShellKind.Side, null, new Vector3(0f, (D.ConnectionTop + y1) / 2f, zc), new Vector3(2f * x0, y1 - D.ConnectionTop, zs));
        }

        // An Open side: at each end where the corner keeps its post, the two modules' posts stop at ShellOuter, which
        // leaves an 8 cm slit to the sea across the cell face (x Post .. ShellOuter). Each module closes its own 4 cm,
        // as on an Arch side. The +x end is corner s, the -x end corner s-1. Colliders only.
        private void OpenSeam(Transform holder, int side, float y0, float y1)
        {
            var m = Module;
            float z0 = D.ShellOuter, z1 = D.Half, zc = (z0 + z1) / 2f, zs = z1 - z0;
            float h = y1 - y0, yc = (y0 + y1) / 2f;
            float x0 = D.Post, x1 = D.ShellOuter;
            if (m.CornerPost[side])
                Piece(holder, "SeamEndRight", side, ShellKind.Side, null, new Vector3((x0 + x1) / 2f, yc, zc), new Vector3(x1 - x0, h, zs));
            if (m.CornerPost[(side + 3) % 4])
                Piece(holder, "SeamEndLeft", side, ShellKind.Side, null, new Vector3(-(x0 + x1) / 2f, yc, zc), new Vector3(x1 - x0, h, zs));
        }

        private void Around(Transform holder, int side, float hw, float o0, float o1, float y0, float y1)
        {
            Wall(holder, side, -D.Post, -hw, y0, y1);
            Wall(holder, side, hw, D.Post, y0, y1);
            Wall(holder, side, -hw, hw, y0, o0);
            Wall(holder, side, -hw, hw, o1, y1);
        }

        // the whole slot thickness, from the inner face to the shell's outer limit (4 cm inside the cell face, where
        // the outside control plates stand proud of it)
        private void Wall(Transform holder, int side, float x0, float x1, float y0, float y1)
        {
            if (x1 - x0 < 0.001f || y1 - y0 < 0.001f)
                return;
            Piece(holder, "Wall", side, ShellKind.Side, null, new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, (D.WallInner + D.ShellOuter) / 2f),
                new Vector3(x1 - x0, y1 - y0, D.ShellOuter - D.WallInner));
        }

        // a divider's static parts, in its segment frame (+Z along the segment from its node)
        private void Divider(FittingController f)
        {
            var holder = new GameObject($"Divider {f.Id}").transform;
            holder.SetParent(_content, false);
            holder.position = f.transform.position;
            holder.rotation = f.transform.rotation * Quaternion.LookRotation(D.SegmentDir);
            float h = 2f * D.InnerHalfThick, y0 = D.FloorTop, y1 = D.Ceiling, yc = (y0 + y1) / 2f;
            void Along(string name, float a, float b, float lo, float hi) =>
                Piece(holder, name, -1, ShellKind.Divider, f, new Vector3(0f, (lo + hi) / 2f, (a + b) / 2f), new Vector3(h, hi - lo, b - a));
            if (f.Kind == FittingKind.Railing)
            {
                // stage 4: one rail from end to end (its posts inside it); see Guard for its height
                Guard(holder, "Railing", ShellKind.Divider, f, new Vector3(0f, 0f, D.Half / 2f), y0, 2f * D.RailingHalfThick, D.Half);
                return;
            }
            if (f.Kind == FittingKind.InnerDoor)
            {
                Along("Jamb", D.InnerStart, D.InnerDoorFrom, y0, y1);
                Along("Jamb", D.InnerDoorTo, D.InnerEnd, y0, y1);
                Along("Lintel", D.InnerDoorFrom, D.InnerDoorTo, D.InnerDoorTop, y1);
            }
            else
                Along("Wall", D.InnerStart, D.InnerEnd, y0, y1);
            if (f.ShowTail)
                Along("Tail", D.InnerEnd, D.TailEnd, y0, y1);
            float p = 2f * D.InnerPostRadius;
            if (f.ShowNearPost)
                Piece(holder, "NodePost", -1, ShellKind.Divider, f, new Vector3(0f, yc, 0f), new Vector3(p, y1 - y0, p));
            if (f.ShowFarPost)
                Piece(holder, "NodePost", -1, ShellKind.Divider, f, new Vector3(0f, yc, D.Half), new Vector3(p, y1 - y0, p));
        }

        // Stage 4: the Stairs' ramps, landings, side walls and upstairs guard (StairsLayout, in the stairs frame at the
        // piece; mirrored in X for the other hand: worked out mirrored, never with a negative scale)
        private static StairsLayout _stairs;

        private void Stairs(FittingController f)
        {
            if (_stairs == null)
                _stairs = StairsLayout.Interior();
            var holder = new GameObject($"Stairs {f.Id}").transform;
            holder.SetParent(_content, false);
            holder.SetPositionAndRotation(f.transform.position, f.transform.rotation);
            float sx = f.Mirror ? -1f : 1f;
            foreach (var box in _stairs.Boxes)
            {
                // a mirror in X keeps a turn about X (the ramps) as it is; the guard's collider is higher than its art
                var centre = new Vector3(sx * box.Centre.x, box.Centre.y, box.Centre.z);
                if (box.Part == StairsLayout.PartGuard)
                    Guard(holder, box.Name, ShellKind.Stairs, f, centre, centre.y - box.Size.y / 2f, box.Size.x, box.Size.z);
                else
                    Piece(holder, box.Name, -1, ShellKind.Stairs, f, centre, box.Size, box.Rotation);
            }
            // review fix R4: a lower-storey side the stairs stand against that is open to the next module, where the
            // stairs in use have no lining: closed by colliders all the same (the art shows the space under the flights
            // until a lined kit is in the bundle)
            BuilderSnap.StairsLowerSidesOpen(f, out bool outerOpen, out bool farOpen);
            var closures = StairsLayout.OpenSideClosures(StairsLayout.Lined, outerOpen, farOpen);
            foreach (var box in closures)
                Piece(holder, box.Name, -1, ShellKind.Stairs, f, new Vector3(sx * box.Centre.x, box.Centre.y, box.Centre.z), box.Size, box.Rotation);
            if (closures.Count > 0)
                ModularBaseSystem.WarnLimited($"stairs.unlined.{f.Id}", $"Stairs {f.Id}: the lower storey's {(outerOpen ? "outer side" : "")}{(outerOpen && farOpen ? " and " : "")}{(farOpen ? "far end" : "")} " +
                    "is open to the next module but the stairs in this bundle have no lining: closed by colliders only, the space under the flights shows");
        }

        // A railing's or the stairs guard's collider (fix pass B9, fix pass 2 N4). The art is 1.1 m high; a jump (1.0)
        // plus the step offset (0.3) clears that, so the player must be stopped higher, but a collider above the art
        // would be hit by every aim across the railing (Targeting takes non-trigger colliders on Default). So: the part
        // up to the art's height on Default (aimed at, like the art), and the part above it, up to 1.5 m, on a layer the
        // player's CharacterController collides with but that Targeting and the Builder's own raycasts skip
        // (GuardTopLayer). With no such layer, one Default collider of 1.32 m.
        private void Guard(Transform holder, string name, ShellKind kind, FittingController f, Vector3 centre, float bottom, float sizeX, float sizeZ)
        {
            int top = GuardTopLayer;
            float low = top >= 0 ? D.RailingHeight : D.RailingFallbackHeight;
            Piece(holder, name, -1, kind, f, new Vector3(centre.x, bottom + low / 2f, centre.z), new Vector3(sizeX, low, sizeZ));
            if (top < 0)
                return;
            float high = D.RailingColliderHeight - D.RailingHeight;
            Piece(holder, name + "Top", -1, kind, f, new Vector3(centre.x, bottom + D.RailingHeight + high / 2f, centre.z), new Vector3(sizeX, high, sizeZ));
            holder.GetChild(holder.childCount - 1).gameObject.layer = top;
        }

        // The layer for the guards' upper part: Trigger (Targeting's mask and the Builder's placeLayerMask both leave it
        // out), else NotUseable (Targeting.Filter drops non-trigger colliders on it; the Builder's raycasts do not), the
        // first one the physics matrix lets collide with the player's controller; -1 for none. Read once the player exists.
        private static int _guardTopLayer = int.MinValue;

        internal static int GuardTopLayer
        {
            get
            {
                if (_guardTopLayer != int.MinValue)
                    return _guardTopLayer;
                var player = Player.main;
                var layers = new List<int> { LayerID.Player };
                var controller = player != null ? player.GetComponentInChildren<CharacterController>(true) : null;
                if (controller != null && !layers.Contains(controller.gameObject.layer))
                    layers.Add(controller.gameObject.layer);
                int found = -1;
                foreach (int candidate in new[] { LayerID.Trigger, LayerID.NotUseable })
                    if (found < 0 && candidate >= 0 && layers.All(l => l >= 0 && !Physics.GetIgnoreLayerCollision(l, candidate)))
                        found = candidate;
                if (player == null)
                    return found;   // not cached: the controller's own layer is checked once the player exists
                _guardTopLayer = found;
                ModularBaseSystem.Log(found >= 0
                    ? $"railings: the part above the art (1.1 .. 1.5 m) is on layer '{LayerMask.LayerToName(found)}' (stops the player, not aimed at)"
                    : $"railings: no layer stops the player without being aimed at: one collider of {D.RailingFallbackHeight} m");
                return found;
            }
        }

        private void Piece(Transform parent, string name, int side, ShellKind kind, FittingController fitting, Vector3 center, Vector3 size) =>
            Piece(parent, name, side, kind, fitting, center, size, Quaternion.identity);

        private void Piece(Transform parent, string name, int side, ShellKind kind, FittingController fitting, Vector3 center, Vector3 size, Quaternion rotation)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rotation;
            var collider = go.AddComponent<BoxCollider>();
            collider.size = size;
            var piece = go.AddComponent<ShellPiece>();
            piece.Module = Module;
            piece.Side = side;
            piece.Kind = kind;
            piece.Fitting = fitting;
            Pieces++;
        }
    }

    public enum ShellKind { Side, Floor, Roof, Post, Divider, Stairs }

    // On every shell collider: which module, which side (-1: not a side) and what it is. It is an IObstacle so that
    // the game's base pieces cannot be built through module walls: Builder.FindObstacle (used by the base ghosts'
    // GetObstacles) counts terrain, IObstacle, the Cyclops and other Bases only. It never blocks a deconstruction.
    public class ShellPiece : MonoBehaviour, IObstacle
    {
        public ModuleController Module;
        public int Side;
        public ShellKind Kind;
        public FittingController Fitting;

        public bool IsDeconstructionObstacle() => false;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            return true;
        }
    }
}
#endif
