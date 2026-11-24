#if SN
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // Every collider of a finished module that the player walks on or bumps into: floor, roof, corner posts and the wall
    // slots (solid, or the wall round a window, a doorway or a connection). It is deliberately NOT under the module:
    // Builder.CheckAsSubModule refuses a piece without allowedOnConstructables on anything under a Constructable
    // ("HasComponent<Constructable>" is GetComponentInParent), and BuilderTool aims at the Constructable above what it
    // hits. With the shell apart, the game's own interior items stand on the floor and hang on the walls, and aiming at a
    // wall from inside does not select the whole module. Made and destroyed by its ModuleController, never saved.
    public class HabitatShell : MonoBehaviour
    {
        public ModuleController Module;
        private readonly GameObject[] _sides = new GameObject[4];
        private readonly SideState[] _states = new SideState[4];

        public static HabitatShell Create(ModuleController module)
        {
            var go = new GameObject($"HabitatShell {module.Id}");
            go.transform.SetPositionAndRotation(module.transform.position, module.transform.rotation);
            var shell = go.AddComponent<HabitatShell>();
            shell.Module = module;
            var fixedPart = new GameObject("Fixed").transform;
            fixedPart.SetParent(go.transform, false);
            shell.Piece(fixedPart, "Floor", -1, new Vector3(0f, D.FloorTop / 2f, 0f), new Vector3(2f * D.ShellOuter, D.FloorTop, 2f * D.ShellOuter));
            shell.Piece(fixedPart, "Roof", -1, new Vector3(0f, (D.Ceiling + D.RoofTop) / 2f, 0f), new Vector3(2f * D.ShellOuter, D.RoofTop - D.Ceiling, 2f * D.ShellOuter));
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    // the corner column: the post (1.8 .. 2.5) and, inside, the room's 0.4 x 0.4 corner column, solid
                    shell.Piece(fixedPart, "Post", -1, new Vector3(sx * (D.Post + D.ShellOuter) / 2f, (D.FloorTop + D.Ceiling) / 2f, sz * (D.Post + D.ShellOuter) / 2f),
                        new Vector3(D.ShellOuter - D.Post, D.Ceiling - D.FloorTop, D.ShellOuter - D.Post));
            return shell;
        }

        public SideState Get(int side) => _states[side];

        public void SetSide(int side, SideState state)
        {
            if (_sides[side] != null && _states[side] == state)
                return;
            if (_sides[side] != null)
                Destroy(_sides[side]);
            _states[side] = state;
            var holder = new GameObject($"Side{side}_{state}").transform;
            holder.SetParent(transform, false);
            holder.localRotation = D.SideRotation(side);
            _sides[side] = holder.gameObject;
            switch (state)
            {
                case SideState.Solid:
                    Wall(holder, side, -D.Post, D.Post, D.FloorTop, D.Ceiling);
                    break;
                case SideState.Window:
                    Around(holder, side, D.WindowHalfWidth, D.WindowBottom, D.WindowTop);
                    break;
                case SideState.Door:
                    Around(holder, side, D.DoorHalfWidth, D.DoorBottom, D.DoorTop);
                    break;
                case SideState.Connection:
                    Around(holder, side, D.ConnectionHalfWidth, D.FloorTop, D.ConnectionTop);
                    SealSeam(holder, side);
                    break;
            }
        }

        // Every shell stops 4 cm inside the cell face (ShellOuter), so two joined modules leave an 8 cm slot between
        // them, open to the sea at its ends, that dropped items fall into. On a Connection side each module closes its
        // own 4 cm, from ShellOuter up to the cell face (2.50): the two strips meet face to face, they never overlap.
        // Floor and roof across the side, the walls round the portal, and the posts. (The real art's gasket sleeve
        // reaches 2.50 by itself; this is colliders only.)
        private void SealSeam(Transform holder, int side)
        {
            float z0 = D.ShellOuter, z1 = D.Half, zc = (z0 + z1) / 2f, zs = z1 - z0;
            float w = 2f * D.ShellOuter;   // up to the neighbouring sides' own limits: no overlap at the corners
            Piece(holder, "SeamFloor", side, new Vector3(0f, D.FloorTop / 2f, zc), new Vector3(w, D.FloorTop, zs));
            Piece(holder, "SeamRoof", side, new Vector3(0f, (D.Ceiling + D.RoofTop) / 2f, zc), new Vector3(w, D.RoofTop - D.Ceiling, zs));
            float h = D.Ceiling - D.FloorTop, yc = (D.FloorTop + D.Ceiling) / 2f;
            // posts and the walls beside the portal: from the portal's edge (1.5) to the side's limit (2.46), both ends
            float x0 = D.ConnectionHalfWidth, x1 = D.ShellOuter;
            Piece(holder, "SeamJambLeft", side, new Vector3(-(x0 + x1) / 2f, yc, zc), new Vector3(x1 - x0, h, zs));
            Piece(holder, "SeamJambRight", side, new Vector3((x0 + x1) / 2f, yc, zc), new Vector3(x1 - x0, h, zs));
            // above the portal
            Piece(holder, "SeamLintel", side, new Vector3(0f, (D.ConnectionTop + D.Ceiling) / 2f, zc), new Vector3(2f * x0, D.Ceiling - D.ConnectionTop, zs));
        }

        private void Around(Transform holder, int side, float hw, float y0, float y1)
        {
            Wall(holder, side, -D.Post, -hw, D.FloorTop, D.Ceiling);
            Wall(holder, side, hw, D.Post, D.FloorTop, D.Ceiling);
            Wall(holder, side, -hw, hw, D.FloorTop, y0);
            Wall(holder, side, -hw, hw, y1, D.Ceiling);
        }

        // the whole slot thickness, from the inner face to the shell's outer limit (4 cm inside the cell face, where
        // the outside control plates stand proud of it)
        private void Wall(Transform holder, int side, float x0, float x1, float y0, float y1)
        {
            if (x1 - x0 < 0.001f || y1 - y0 < 0.001f)
                return;
            Piece(holder, "Wall", side, new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, (D.WallInner + D.ShellOuter) / 2f),
                new Vector3(x1 - x0, y1 - y0, D.ShellOuter - D.WallInner));
        }

        private void Piece(Transform parent, string name, int side, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var collider = go.AddComponent<BoxCollider>();
            collider.center = center;
            collider.size = size;
            var piece = go.AddComponent<ShellPiece>();
            piece.Module = Module;
            piece.Side = side;
        }
    }

    // On every shell collider: which module and which side (-1: floor, roof or post). It is an IObstacle so that the
    // game's base pieces cannot be built through module walls: Builder.FindObstacle (used by the base ghosts'
    // GetObstacles) counts terrain, IObstacle, the Cyclops and other Bases only. It never blocks a deconstruction.
    public class ShellPiece : MonoBehaviour, IObstacle
    {
        public ModuleController Module;
        public int Side;

        public bool IsDeconstructionObstacle() => false;

        public bool CanDeconstruct(out string reason)
        {
            reason = null;
            return true;
        }
    }
}
#endif
