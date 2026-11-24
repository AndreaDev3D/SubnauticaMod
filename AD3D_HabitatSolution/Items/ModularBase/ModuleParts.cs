#if SN
using Nautilus.Utility;
using System.Collections.Generic;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // The visible parts of the kit. When the bundle holds the prefab Habitat_ModuleKit, each part is a copy of its child
    // MB_<Part> (origin at the module origin, as the dimensions table says); for any part it lacks, a plain box model of
    // the same sizes is drawn instead, so the art drops in without code changes. No part carries a collider: the code
    // makes them (HabitatShell, PanelPrefab).
    public static class ModuleParts
    {
        public const string KitName = "Habitat_ModuleKit";
        public const string Frame = "MB_Frame", Feet = "MB_Feet", Floor = "MB_Floor", Roof = "MB_Roof";
        public const string WallSolid = "MB_WallSolid", WallWindow = "MB_WallWindow", WallWindowGlass = "MB_WallWindowGlass";
        public const string WallDoor = "MB_WallDoor", WallDoorMembrane = "MB_WallDoorMembrane", WallConnection = "MB_WallConnection";
        public static readonly string[] All = { Frame, Feet, Floor, Roof, WallSolid, WallWindow, WallWindowGlass, WallDoor, WallDoorMembrane, WallConnection };

        public static readonly Vector3 MembranePivot = new Vector3(0f, (D.DoorBottom + D.DoorTop) / 2f, D.Membrane);

        private static GameObject _kit;
        private static bool _searched;
        private static Quaternion _wallFix = Quaternion.identity;
        private static readonly Dictionary<string, GameObject> _parts = new Dictionary<string, GameObject>();
        public static string KitState { get; private set; } = "not looked for yet";

        private static Material _navy, _white, _orange, _walkway, _glass, _teal, _plate;

        // ---------------------------------------------------------------- the kit art

        private static void LoadKit()
        {
            if (_searched)
                return;
            _searched = true;
            if (Plugin.AssetBundle == null)
            {
                KitState = "no bundle: every part is a plain box";
                return;
            }
            var asset = Plugin.AssetBundle.LoadAsset<GameObject>(KitName + ".prefab") ?? Plugin.AssetBundle.LoadAsset<GameObject>(KitName);
            if (asset == null)
            {
                KitState = $"{KitName} is not in the bundle: every part is a plain box";
                return;
            }
            // The prefab (Unity project, 2026-11-24): root Habitat_ModuleKit at identity with one child, the FBX turned
            // -90 deg about X (its axis conversion); the MB_ parts are under that child. Nothing is forced: every part's
            // module-space transform is taken relative to the kit ROOT (KitLocal), whatever the children carry.
            _kit = Object.Instantiate(asset);
            _kit.name = KitName + "(template)";
            _kit.SetActive(false);
            Object.DontDestroyOnLoad(_kit);
            MaterialUtils.ApplySNShaders(_kit, 4f, 1f, 1f, new Runtime.GlassModifier());
            foreach (var collider in _kit.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);

            var found = new List<string>();
            var missing = new List<string>();
            foreach (var name in All)
            {
                var part = FindDeep(_kit.transform, name);
                if (part != null)
                {
                    _parts[name] = part.gameObject;
                    found.Add(name);
                }
                else
                    missing.Add(name);
            }

            // the walls are modelled on one side: find which, so that side 0 ends up on +Z in module space
            string fix = "no MB_WallSolid to measure: walls taken as modelled on +Z";
            if (_parts.TryGetValue(WallSolid, out var wall) && TryCentre(wall, out var centre))
            {
                float yaw;
                if (Mathf.Abs(centre.z) >= Mathf.Abs(centre.x))
                    yaw = centre.z >= 0f ? 0f : 180f;
                else
                    yaw = centre.x >= 0f ? -90f : 90f;
                _wallFix = Quaternion.Euler(0f, yaw, 0f);
                fix = $"MB_WallSolid's centre is at {centre} in the kit: walls turned by {yaw:0} degrees to sit on +Z";
                // the contract: inner face 2.20 .. skin 2.46 deep, 0.30 .. 3.08 high: a centre near (0, 1.7, 2.33)
                if (Mathf.Abs(Mathf.Max(Mathf.Abs(centre.x), Mathf.Abs(centre.z)) - 2.33f) > 0.15f || centre.y < 1.3f || centre.y > 2.1f)
                    fix += " -- WARNING: not where the contract puts a wall (the kit's axes or scale are not what the code expects)";
            }
            if (_parts.TryGetValue(Frame, out var frame) && TryCentre(frame, out var frameCentre, out var frameSize))
            {
                fix += $"; MB_Frame size {frameSize}";
                if (Mathf.Abs(frameSize.y - D.Storey) > 0.1f || Mathf.Abs(frameSize.x - D.Cell) > 0.1f || Mathf.Abs(frameSize.z - D.Cell) > 0.1f)
                    fix += " -- WARNING: not 5.0 x 3.5 x 5.0 (x, y, z): the kit's axes or scale are not what the code expects";
            }
            KitState = $"{KitName} found: parts {string.Join(", ", found.ToArray())}" +
                (missing.Count > 0 ? $"; MISSING (plain boxes instead): {string.Join(", ", missing.ToArray())}" : "") + $". {fix}";
            ModularBaseSystem.Log("kit: " + KitState);
        }

        // a part's transform in kit-root (= module) space
        private static Matrix4x4 KitLocal(Transform part) => _kit.transform.worldToLocalMatrix * part.localToWorldMatrix;

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name)
                    return t;
            return null;
        }

        private static bool TryCentre(GameObject part, out Vector3 centre) => TryCentre(part, out centre, out _);

        // the part's mesh bounds in kit (= module) space, from the meshes (renderer bounds are empty while inactive)
        private static bool TryCentre(GameObject part, out Vector3 centre, out Vector3 size)
        {
            var bounds = new Bounds();
            bool any = false;
            foreach (var filter in part.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                    continue;
                var b = filter.sharedMesh.bounds;
                var m = KitLocal(filter.transform);
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    if (!any)
                    {
                        bounds = new Bounds(p, Vector3.zero);
                        any = true;
                    }
                    else
                        bounds.Encapsulate(p);
                }
            }
            centre = bounds.center;
            size = bounds.size;
            return any;
        }

        public static bool HasArt(string part)
        {
            LoadKit();
            return _parts.ContainsKey(part);
        }

        // ---------------------------------------------------------------- making a part

        // A holder named after the part (and side) under parent, turned to the side; inside it the art or the plain model.
        public static GameObject Create(string part, Transform parent, int side, out bool art)
        {
            LoadKit();
            var holder = new GameObject(side >= 0 ? $"{part}_{side}" : part);
            holder.transform.SetParent(parent, false);
            holder.transform.localRotation = side >= 0 ? D.SideRotation(side) : Quaternion.identity;
            var content = holder.transform;
            if (part == WallDoorMembrane)
            {
                // the membrane pulses about the middle of the doorway
                var pivot = new GameObject("Pivot").transform;
                pivot.SetParent(holder.transform, false);
                pivot.localPosition = MembranePivot;
                content = pivot;
            }

            art = _parts.TryGetValue(part, out var source);
            if (art)
            {
                var copy = Object.Instantiate(source);
                copy.name = part;
                var t = copy.transform;
                t.SetParent(content, false);
                // the part's own transform relative to the kit root is its module-space transform (the FBX child's
                // axis turn included); the wall fix turns a wall part modelled on another side onto +Z
                var m = KitLocal(source.transform);
                var local = m.rotation;
                var offset = (Vector3)m.GetColumn(3);
                var rotation = side >= 0 ? _wallFix * local : local;
                var position = side >= 0 ? _wallFix * offset : offset;
                t.localPosition = position - (content != holder.transform ? MembranePivot : Vector3.zero);
                t.localRotation = rotation;
                t.localScale = m.lossyScale;
                copy.SetActive(true);
            }
            else
            {
                Placeholder(part, content);
            }
            return holder;
        }

        private static void Placeholder(string part, Transform into)
        {
            var mesh = new KitMesh();
            switch (part)
            {
                case Frame:
                {
                    // revision 2: posts 0.7 x 0.7 (1.8 .. 2.495), each with the room's 0.4 x 0.4 corner column inside
                    const float postOuter = 2.495f;
                    float postSize = postOuter - D.Post, postMid = (D.Post + postOuter) / 2f;
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                            mesh.Box(Navy(), new Vector3(sx * postMid, D.Storey / 2f, sz * postMid), new Vector3(postSize, D.Storey, postSize));
                    float span = 2f * D.Post, beamDepth = D.BeamOuter - D.WallInner, beamMid = (D.BeamOuter + D.WallInner) / 2f;
                    for (int s = 0; s < 4; s++)
                    {
                        var r = D.SideRotation(s);
                        // top beam 3.05 .. 3.50, bottom beam 0 .. 0.35 (outside of the floor), between the posts
                        mesh.Box(Navy(), new Vector3(0f, (D.BeamBottom + D.RoofTop) / 2f, beamMid), new Vector3(span, D.RoofTop - D.BeamBottom, beamDepth), r);
                        mesh.Box(Navy(), new Vector3(0f, D.BottomBeamTop / 2f, beamMid), new Vector3(span, D.BottomBeamTop, beamDepth), r);
                        // the band 2.73 .. 3.05 with its V dip to 2.55 over the middle, 15 mm proud of the beam
                        const float bandFront = 2.475f, bandDepth = 0.06f;
                        mesh.Box(Orange(), new Vector3(0f, (D.BandBottom + D.BeamBottom) / 2f, bandFront - bandDepth / 2f), new Vector3(span, D.BeamBottom - D.BandBottom, bandDepth), r);
                        mesh.Box(Orange(), new Vector3(0f, (D.BandV + D.BandBottom) / 2f, bandFront - bandDepth / 2f), new Vector3(0.80f, D.BandBottom - D.BandV, bandDepth), r);
                    }
                    break;
                }
                case Feet:
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                            mesh.Box(Navy(), new Vector3(sx * 2.15f, D.FeetBottom / 2f, sz * 2.15f), new Vector3(0.60f, -D.FeetBottom, 0.60f));
                    break;
                case Floor:
                    mesh.Box(Navy(), new Vector3(0f, D.FloorTop / 2f, 0f), new Vector3(2f * D.WallInner, D.FloorTop, 2f * D.WallInner));
                    mesh.Quad(Walkway(), new Vector3(0f, D.FloorTop + 0.003f, 0f), Vector3.up, Vector3.forward, 1.0f, 2f * D.WallInner);
                    mesh.Quad(Walkway(), new Vector3(0f, D.FloorTop + 0.003f, 0f), Vector3.up, Vector3.right, 1.0f, 2f * D.WallInner);
                    break;
                case Roof:
                    mesh.Box(Navy(), new Vector3(0f, (D.Ceiling + D.RoofTop) / 2f, 0f), new Vector3(2f * D.WallInner, D.RoofTop - D.Ceiling, 2f * D.WallInner));
                    mesh.Quad(White(), new Vector3(0f, D.Ceiling - 0.003f, 0f), Vector3.down, Vector3.forward, 2f * D.WallInner, 2f * D.WallInner);
                    break;
                case WallSolid:
                    WallSlab(mesh, -D.Post, D.Post, D.FloorTop, D.BeamBottom);
                    break;
                case WallWindow:
                    WallAround(mesh, D.WindowHalfWidth, D.WindowBottom, D.WindowTop);
                    // a navy rim round the opening, proud of the wall on the outside
                    Rim(mesh, D.WindowHalfWidth, D.WindowBottom, D.WindowTop, D.WallOuter, D.WallOuter + 0.15f, 0.10f, true);
                    break;
                case WallWindowGlass:
                    mesh.Box(Glass(), new Vector3(0f, (D.WindowBottom + D.WindowTop) / 2f, D.WallOuter + 0.02f),
                        new Vector3(2f * D.WindowHalfWidth, D.WindowTop - D.WindowBottom, 0.04f));
                    break;
                case WallDoor:
                    WallAround(mesh, D.DoorHalfWidth, D.DoorBottom, D.DoorTop);
                    // the collar round the doorway and the threshold step outside
                    Rim(mesh, D.DoorHalfWidth, D.DoorBottom, D.DoorTop, D.WallOuter, D.DoorCollarOuter, 0.20f, false);
                    mesh.Box(Navy(), new Vector3(0f, (PanelPrefab.ThresholdBottom + D.FloorTop) / 2f, (D.WallOuter + D.DoorThresholdOuter) / 2f),
                        new Vector3(2f * D.DoorHalfWidth + 0.4f, D.FloorTop - PanelPrefab.ThresholdBottom, D.DoorThresholdOuter - D.WallOuter));
                    break;
                case WallDoorMembrane:
                    // edge on the membrane plane, bulging 0.12 outward (as the art will)
                    mesh.Dome(Teal(), 2f * D.DoorHalfWidth, D.DoorTop - D.DoorBottom, D.MembraneBulge, 10);
                    break;
                case WallConnection:
                    WallAround(mesh, D.ConnectionHalfWidth, D.FloorTop, D.ConnectionTop);
                    // the gasket sleeve lining the opening from the inner face to the cell face
                    Sleeve(mesh, D.ConnectionHalfWidth, D.FloorTop, D.ConnectionTop);
                    // the tunnel floor, flush with the room floor, to the cell face (covers the seam between modules;
                    // the placeholder bottom beam, 0 .. 0.35, still shows a 5 cm lip under it: the art has none)
                    mesh.Box(Walkway(), new Vector3(0f, D.FloorTop - 0.025f, (D.WallInner + D.Half) / 2f),
                        new Vector3(2f * D.ConnectionHalfWidth, 0.05f, D.Half - D.WallInner));
                    break;
            }
            mesh.Build(into, part);
        }

        private static void WallSlab(KitMesh mesh, float x0, float x1, float y0, float y1)
        {
            if (x1 - x0 < 0.001f || y1 - y0 < 0.001f)
                return;
            mesh.Box(White(), new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, (D.WallInner + D.WallOuter) / 2f),
                new Vector3(x1 - x0, y1 - y0, D.WallOuter - D.WallInner));
        }

        // a wall slot with a rectangular opening (half width hw, from y0 to y1)
        private static void WallAround(KitMesh mesh, float hw, float y0, float y1)
        {
            WallSlab(mesh, -D.Post, -hw, D.FloorTop, D.BeamBottom);
            WallSlab(mesh, hw, D.Post, D.FloorTop, D.BeamBottom);
            WallSlab(mesh, -hw, hw, D.FloorTop, y0);
            WallSlab(mesh, -hw, hw, y1, D.BeamBottom);
        }

        private static void Rim(KitMesh mesh, float hw, float y0, float y1, float z0, float z1, float t, bool bottom)
        {
            float zc = (z0 + z1) / 2f, zs = z1 - z0;
            mesh.Box(Navy(), new Vector3(-hw - t / 2f, (y0 + y1) / 2f + (bottom ? 0f : t / 2f), zc), new Vector3(t, y1 - y0 + (bottom ? 2f * t : t), zs));
            mesh.Box(Navy(), new Vector3(hw + t / 2f, (y0 + y1) / 2f + (bottom ? 0f : t / 2f), zc), new Vector3(t, y1 - y0 + (bottom ? 2f * t : t), zs));
            mesh.Box(Navy(), new Vector3(0f, y1 + t / 2f, zc), new Vector3(2f * hw, t, zs));
            if (bottom)
                mesh.Box(Navy(), new Vector3(0f, y0 - t / 2f, zc), new Vector3(2f * hw, t, zs));
        }

        private static void Sleeve(KitMesh mesh, float hw, float y0, float y1)
        {
            const float t = 0.10f;
            float zc = (D.WallInner + D.Half) / 2f, zs = D.Half - D.WallInner;
            mesh.Box(Navy(), new Vector3(-hw - t / 2f, (y0 + y1) / 2f, zc), new Vector3(t, y1 - y0, zs));
            mesh.Box(Navy(), new Vector3(hw + t / 2f, (y0 + y1) / 2f, zc), new Vector3(t, y1 - y0, zs));
            mesh.Box(Navy(), new Vector3(0f, y1 + t / 2f, zc), new Vector3(2f * hw + 2f * t, t, zs));
        }

        // ---------------------------------------------------------------- materials

        public static Material Navy() => _navy != null ? _navy : _navy = Opaque("MB_Navy", D.Navy);
        public static Material White() => _white != null ? _white : _white = Opaque("MB_OffWhite", D.OffWhite);
        public static Material Orange() => _orange != null ? _orange : _orange = Opaque("MB_Orange", D.Orange);
        public static Material Walkway() => _walkway != null ? _walkway : _walkway = Opaque("MB_Walkway", D.Walkway);
        public static Material PlateMaterial() => _plate != null ? _plate : _plate = Opaque("MB_Plate", D.PlateColor, 1.5f);

        public static Material Glass()
        {
            if (_glass == null)
            {
                if (MaterialUtils.GlassMaterial != null)
                    _glass = new Material(MaterialUtils.GlassMaterial) { name = "MB_Glass" };
                else
                    _glass = Transparent("MB_Glass", new Color(0.65f, 0.85f, 1f, 0.22f));
            }
            return _glass;
        }

        public static Material Teal() => _teal != null ? _teal : _teal = Transparent("MB_Membrane", D.Teal);

        private static Material Opaque(string name, Color color, float glow = 1f)
        {
            var material = new Material(MaterialUtils.Shaders.MarmosetUBER) { name = name };
            MaterialUtils.ApplyUBERShader(material, 2f, 0.4f, glow, MaterialUtils.MaterialType.Opaque);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
            return material;
        }

        private static Material Transparent(string name, Color color)
        {
            var material = new Material(MaterialUtils.Shaders.MarmosetUBER) { name = name };
            MaterialUtils.ApplyUBERShader(material, 6f, 1f, 1f, MaterialUtils.MaterialType.Transparent);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
            return material;
        }
    }

    // Boxes, quads and a shallow dome, grouped by material into one mesh per material. Every face is single sided,
    // front towards its normal.
    public sealed class KitMesh
    {
        private sealed class Part
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<Vector2> U = new List<Vector2>();
            public readonly List<int> T = new List<int>();
        }

        private readonly Dictionary<Material, Part> _parts = new Dictionary<Material, Part>();

        private Part Get(Material material)
        {
            if (!_parts.TryGetValue(material, out var part))
                _parts[material] = part = new Part();
            return part;
        }

        public void Quad(Material material, Vector3 center, Vector3 normal, Vector3 up, float width, float height) =>
            Quad(material, center, normal, up, width, height, Quaternion.identity);

        public void Quad(Material material, Vector3 center, Vector3 normal, Vector3 up, float width, float height, Quaternion rotation)
        {
            var p = Get(material);
            var right = Vector3.Cross(up, -normal);
            var r = right * (width / 2f);
            var u = up * (height / 2f);
            int i = p.V.Count;
            p.V.Add(rotation * (center - r - u));
            p.V.Add(rotation * (center - r + u));
            p.V.Add(rotation * (center + r + u));
            p.V.Add(rotation * (center + r - u));
            var n = rotation * normal;
            for (int k = 0; k < 4; k++)
                p.N.Add(n);
            p.U.Add(new Vector2(0f, 0f));
            p.U.Add(new Vector2(0f, 1f));
            p.U.Add(new Vector2(1f, 1f));
            p.U.Add(new Vector2(1f, 0f));
            p.T.Add(i); p.T.Add(i + 1); p.T.Add(i + 2);
            p.T.Add(i); p.T.Add(i + 2); p.T.Add(i + 3);
        }

        public void Box(Material material, Vector3 c, Vector3 s) => Box(material, c, s, Quaternion.identity);

        public void Box(Material material, Vector3 c, Vector3 s, Quaternion rotation)
        {
            var e = s / 2f;
            Quad(material, c + new Vector3(e.x, 0f, 0f), Vector3.right, Vector3.up, s.z, s.y, rotation);
            Quad(material, c - new Vector3(e.x, 0f, 0f), Vector3.left, Vector3.up, s.z, s.y, rotation);
            Quad(material, c + new Vector3(0f, 0f, e.z), Vector3.forward, Vector3.up, s.x, s.y, rotation);
            Quad(material, c - new Vector3(0f, 0f, e.z), Vector3.back, Vector3.up, s.x, s.y, rotation);
            Quad(material, c + new Vector3(0f, e.y, 0f), Vector3.up, Vector3.forward, s.x, s.z, rotation);
            Quad(material, c - new Vector3(0f, e.y, 0f), Vector3.down, Vector3.forward, s.x, s.z, rotation);
        }

        // a w x h sheet in the XY plane around the origin, bulging up to "bulge" towards +Z, both faces
        public void Dome(Material material, float w, float h, float bulge, int steps)
        {
            var p = Get(material);
            int start = p.V.Count;
            for (int j = 0; j <= steps; j++)
                for (int i = 0; i <= steps; i++)
                {
                    float u = i / (float)steps, v = j / (float)steps;
                    float a = 2f * u - 1f, b = 2f * v - 1f;
                    p.V.Add(new Vector3(a * w / 2f, b * h / 2f, bulge * (1f - a * a) * (1f - b * b)));
                    p.N.Add(Vector3.forward);
                    p.U.Add(new Vector2(u, v));
                }
            int row = steps + 1;
            for (int j = 0; j < steps; j++)
                for (int i = 0; i < steps; i++)
                {
                    int a = start + j * row + i, b = a + 1, c = a + row, d = c + 1;
                    // front (towards +Z) and back
                    p.T.Add(a); p.T.Add(c); p.T.Add(d); p.T.Add(a); p.T.Add(d); p.T.Add(b);
                    p.T.Add(a); p.T.Add(d); p.T.Add(c); p.T.Add(a); p.T.Add(b); p.T.Add(d);
                }
        }

        public void Build(Transform parent, string name)
        {
            foreach (var pair in _parts)
            {
                var go = new GameObject(name + "_" + pair.Key.name);
                go.transform.SetParent(parent, false);
                var mesh = new Mesh { name = go.name };
                mesh.SetVertices(pair.Value.V);
                mesh.SetNormals(pair.Value.N);
                mesh.SetUVs(0, pair.Value.U);
                mesh.SetTriangles(pair.Value.T, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = pair.Key;
            }
        }
    }
}
#endif
