#if SN
using AD3D_VehicleSolution.Items;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Runtime
{
    // Diagnostics for the lightmap pilot, once per session while "Write Dugong diagnostics" is on (from a Dugong's
    // Update, the first try 10 s after it starts, then every LightmapProbeRetry s until vanilla pieces are found):
    //  - which vanilla renderers have a material with UWE_LIGHTMAP on (the lifepod and base pieces first), and for a
    //    few of them: the material, every lightmap value (texture, size, format, mips, filter, wrap, _Lightmap_ST,
    //    _LightmapStrength, _EnableLightmap, the exposure vectors on the material and as globals), the lightmap's
    //    mean/min/max per channel read back from the GPU, and the mesh's UV sets (which exist, their bounds, whether
    //    uv2 differs from uv, how much of each overlaps itself);
    //  - whether materials with a _Lightmap texture have the keyword on or off (does _EnableLightmap follow it);
    //  - the Dugong's side: its hull materials, whether their shader has _Lightmap, its meshes' UV sets, and one hull
    //    texture's filtering (with QualitySettings.anisotropicFiltering).
    // Every line goes to LogOutput.log ("Dugong: lightmap probe: ...") and to the diagnostics file.
    public static class LightmapProbe
    {
        private static bool _done, _oursDone;
        private static float _next = -1f;
        private static int _tries;

        private static readonly string[] Floats = { "_LightmapStrength", "_EnableLightmap", "_EmissionLM", "_EmissionLMNight", "_IBLreductionAtNight", "_AffectedByDayNightCycle", "_UweLocalLightScalar" };
        private static readonly string[] Vectors = { "_ExposureLM", "_ExposureIBL", "_UniformOcclusion" };

        private static void Write(string line)
        {
            Plugin.Logger.LogInfo("Dugong: lightmap probe: " + line);
            BelugaDiagnostics.Append("lightmap probe: " + line);
        }

        // BelugaController.Update
        public static void Tick(BelugaController c)
        {
            if (Plugin.ModConfig == null)
                return;
            if (!Plugin.ModConfig.WriteDiagnostics)
            {
                // turning the option off and on again probes again (e.g. once inside a base)
                if (_done || _next >= 0f)
                {
                    _done = _oursDone = false;
                    _next = -1f;
                    _tries = 0;
                }
                return;
            }
            if (_done)
                return;
            var now = Time.unscaledTime;
            if (_next < 0f)
            {
                _next = now + 10f;   // let the world around the player load first
                return;
            }
            if (now < _next)
                return;
            _next = now + S.LightmapProbeRetry;
            try
            {
                if (!_oursDone)
                {
                    _oursDone = true;
                    Ours(c);
                }
                if (Vanilla())
                    _done = true;
                else if (++_tries >= S.LightmapProbeTries)
                {
                    _done = true;
                    Write($"gave up after {_tries} tries: no renderer with {S.LightmapKeyword} loaded. Stand inside the lifepod or a base and turn the diagnostics option off and on to try again");
                }
            }
            catch (Exception e)
            {
                _done = true;
                Plugin.Logger.LogWarning($"Dugong: lightmap probe failed ({e.GetType().Name}: {e.Message})");
            }
        }

        // ------------------------------------------------------------------ vanilla

        private static int Rank(string path)
        {
            var p = path.ToLowerInvariant();
            if (p.Contains("escapepod") || p.Contains("lifepod") || p.Contains("life_pod") || p.Contains("escape_pod"))
                return 0;
            if (p.Contains("base"))
                return 1;
            return 2;
        }

        private static bool Vanilla()
        {
            var hits = new List<(Renderer r, int index, Material m, string path)>();
            var withTexture = new Dictionary<Material, bool>();   // materials with a _Lightmap texture: keyword on?
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || BelugaController.Is(r.transform.root))
                    continue;
                var mats = r.sharedMaterials;
                for (var i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || !m.HasProperty(S.LightmapProperty))
                        continue;
                    var on = m.IsKeywordEnabled(S.LightmapKeyword);
                    if (m.GetTexture(S.LightmapProperty) != null)
                        withTexture[m] = on;
                    if (on)
                        hits.Add((r, i, m, Geometry.Path(r.transform, null)));
                }
            }

            // does _EnableLightmap follow the keyword?
            var onEnable = withTexture.Where(kv => kv.Value).Select(kv => Enable(kv.Key)).GroupBy(v => v).Select(g => $"{g.Key} x{g.Count()}");
            var offEnable = withTexture.Where(kv => !kv.Value).Select(kv => Enable(kv.Key)).GroupBy(v => v).Select(g => $"{g.Key} x{g.Count()}");
            Write($"try {_tries + 1}: {hits.Count} renderer slot(s) with {S.LightmapKeyword} on, {hits.Select(h => h.m).Distinct().Count()} distinct material(s); "
                + $"materials with a {S.LightmapProperty} texture: {withTexture.Count(kv => kv.Value)} with the keyword (_EnableLightmap {string.Join(", ", onEnable)}), "
                + $"{withTexture.Count(kv => !kv.Value)} without it (_EnableLightmap {string.Join(", ", offEnable)}); "
                + $"globals {string.Join(", ", Vectors.Select(v => $"{v} {V4(Shader.GetGlobalVector(v))}"))}; colour space {QualitySettings.activeColorSpace}");
            if (hits.Count == 0)
                return false;

            var names = hits.GroupBy(h => h.m.name).OrderBy(g => g.Min(h => Rank(h.path))).ThenByDescending(g => g.Count())
                .Take(20).Select(g => $"'{g.Key}' x{g.Count()} (e.g. {g.First().path})");
            Write("materials with the keyword: " + string.Join("; ", names));

            var picked = hits.OrderBy(h => Rank(h.path)).GroupBy(h => h.m).Select(g => g.First()).Take(Mathf.Max(1, S.LightmapProbeCount));
            foreach (var h in picked)
                Describe(h.r, h.index, h.m, h.path);
            return true;
        }

        // What the shader really gets per renderer: the sky (mset.Sky.ApplyFast, from SkyApplier) writes
        // _AffectedByDayNightCycle, _ExposureIBL and _ExposureLM into the renderer's MaterialPropertyBlock, over the
        // material's values. Read only. (Unity 2019 has no HasFloat: 0 can also mean "not in the block".)
        private static readonly MaterialPropertyBlock ReadBlock = new MaterialPropertyBlock();

        private static string Block(Renderer r)
        {
            ReadBlock.Clear();
            r.GetPropertyBlock(ReadBlock);
            if (ReadBlock.isEmpty)
                return "property block: empty (the material's values above are what the shader gets)";
            return $"property block (the sky's, what the shader gets): _AffectedByDayNightCycle {ReadBlock.GetFloat("_AffectedByDayNightCycle"):0.###} (above 0: the sky's diffuse term, and with it the lightmap's R, is off), _Outdoors {ReadBlock.GetFloat("_Outdoors"):0.###}, "
                + string.Join(", ", Vectors.Select(v => $"{v} {V4(ReadBlock.GetVector(v))}"))
                + $", _GlowStrength {ReadBlock.GetFloat("_GlowStrength"):0.###}";
        }

        private static string Enable(Material m) => m.HasProperty(S.LightmapEnableProperty) ? m.GetFloat(S.LightmapEnableProperty).ToString("0.##") : "-";

        private static string V4(Vector4 v) => $"({v.x:0.###}, {v.y:0.###}, {v.z:0.###}, {v.w:0.###})";

        private static Mesh MeshOf(Renderer r) =>
            r is SkinnedMeshRenderer smr ? smr.sharedMesh
            : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;

        private static void Describe(Renderer r, int index, Material m, string path)
        {
            var sb = new StringBuilder();
            sb.Append($"'{path}' [{r.GetType().Name}] material {index} '{m.name}' shader '{(m.shader != null ? m.shader.name : "?")}' renderQueue {m.renderQueue}, Unity lightmapIndex {r.lightmapIndex}; ");
            var t = m.GetTexture(S.LightmapProperty);
            if (t == null)
                sb.Append($"{S.LightmapProperty} none; ");
            else
            {
                var mipCount = t is Texture2D t2 ? t2.mipmapCount : 1;
                sb.Append($"{S.LightmapProperty} '{t.name}' {t.width}x{t.height} {TextureProbe.Srgb(t)} {mipCount} mip(s) filter {t.filterMode} wrap {t.wrapMode} aniso {t.anisoLevel}; ");
            }
            sb.Append($"_ST scale {m.GetTextureScale(S.LightmapProperty)} offset {m.GetTextureOffset(S.LightmapProperty)}; ");
            sb.Append(string.Join(", ", Floats.Where(m.HasProperty).Select(f => $"{f} {m.GetFloat(f):0.###}")));
            var vectors = Vectors.Where(m.HasProperty).Select(v => $"{v} {V4(m.GetVector(v))}").ToList();
            sb.Append(vectors.Count > 0 ? "; on the material " + string.Join(", ", vectors) : "; no exposure vector on the material (globals above)");
            var main = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
            if (main != null)
                sb.Append($"; _MainTex '{main.name}' {main.width}x{main.height} aniso {main.anisoLevel} filter {main.filterMode}");
            sb.Append("; keywords " + string.Join(" ", m.shaderKeywords));
            Write(sb.ToString());
            Write("  " + Block(r));
            if (t != null)
            {
                // the file's values (sRGB or not, as stored) and what the shader samples
                Write($"  {S.LightmapProperty} '{t.name}' read back: as stored {TextureProbe.Read(t).Range()}; as sampled {TextureProbe.Read(t, null, true).Range()}");
            }
            Write("  " + Uvs(MeshOf(r), index));
        }

        // ------------------------------------------------------------------ the Dugong

        private static void Ours(BelugaController c)
        {
            Write($"QualitySettings.anisotropicFiltering {QualitySettings.anisotropicFiltering}, masterTextureLimit {QualitySettings.masterTextureLimit}, colour space {QualitySettings.activeColorSpace}; "
                + $"pilot option {(Plugin.ModConfig.LightmapPilot ? "on" : "off")}, Assets/{S.LightmapFile} {(BelugaLightmap.Texture != null ? $"loaded {BelugaLightmap.Texture.width}x{BelugaLightmap.Texture.height} {TextureProbe.Srgb(BelugaLightmap.Texture)}" : "not loaded")}");
            if (BelugaLightmap.Texture != null)
                Write($"  Dugong lightmap read back: as stored {TextureProbe.Read(BelugaLightmap.Texture).Range()}; as sampled {TextureProbe.Read(BelugaLightmap.Texture, null, true).Range()}");
            var leftOut = new List<string>();
            var hull = BelugaLightmap.HullMaterials(c, leftOut);
            Write($"Dugong hull materials that can take the lightmap: {(hull.Count > 0 ? string.Join(", ", hull.Select(kv => $"'{kv.Key.name}' on {kv.Value.Count} renderer(s), keyword {(kv.Key.IsKeywordEnabled(S.LightmapKeyword) ? "on" : "off")}")) : "none")}; left out: {(leftOut.Count > 0 ? string.Join(", ", leftOut) : "none")}");
            var first = hull.Select(kv => kv.Key).FirstOrDefault();
            var main = first != null && first.HasProperty("_MainTex") ? first.GetTexture("_MainTex") : null;
            if (main != null)
                Write($"Dugong hull texture '{main.name}' {main.width}x{main.height} anisoLevel {main.anisoLevel}, filter {main.filterMode}, {(main is Texture2D t2 ? t2.mipmapCount : 1)} mip(s), {TextureProbe.Srgb(main)} (anisotropicFiltering {QualitySettings.anisotropicFiltering})");
            foreach (var r in hull.SelectMany(kv => kv.Value).Distinct().Take(8))
            {
                var mats = r.sharedMaterials;
                var index = Array.FindIndex(mats, x => hull.Any(kv => kv.Key == x));
                Write($"  Dugong '{Geometry.Path(r.transform, c.transform)}': {Uvs(MeshOf(r), index)}; {Block(r)}");
            }
        }

        // ------------------------------------------------------------------ UV sets

        // Which UV sets the mesh has, and when it can be read: each one's bounds, whether uv2 differs from uv, and how
        // much of each overlaps itself on the triangles of the given submesh (a lightmap needs one non-overlapping set
        // inside 0..1)
        public static string Uvs(Mesh mesh, int submesh)
        {
            if (mesh == null)
                return "no mesh";
            var sb = new StringBuilder();
            sb.Append($"mesh '{mesh.name}' {mesh.vertexCount} vertices, {mesh.subMeshCount} submesh(es), readable {mesh.isReadable}; UV sets:");
            for (var c = 0; c < 4; c++)
            {
                var attr = VertexAttribute.TexCoord0 + c;
                sb.Append(mesh.HasVertexAttribute(attr) ? $" {BelugaLightmap.UvName(c)} (TEXCOORD{c}) {mesh.GetVertexAttributeDimension(attr)}D" : $" {BelugaLightmap.UvName(c)} none");
                sb.Append(c < 3 ? "," : "");
            }
            if (!mesh.isReadable)
            {
                sb.Append("; not readable from the CPU: no bounds or overlap");
                return sb.ToString();
            }
            int[] tris;
            if (submesh >= 0 && submesh < mesh.subMeshCount)
                tris = mesh.GetTriangles(submesh);
            else
                tris = mesh.triangles;
            var sets = new List<Vector2>[3];
            for (var c = 0; c < 3; c++)
            {
                if (!mesh.HasVertexAttribute(VertexAttribute.TexCoord0 + c))
                    continue;
                sets[c] = new List<Vector2>();
                mesh.GetUVs(c, sets[c]);
                if (sets[c].Count == 0)
                {
                    sets[c] = null;
                    continue;
                }
                sb.Append($"; {BelugaLightmap.UvName(c)} {Bounds(sets[c], tris)}, {Overlap(sets[c], tris)}");
            }
            if (sets[0] != null && sets[1] != null && sets[0].Count == sets[1].Count)
            {
                var differ = 0;
                for (var i = 0; i < sets[0].Count; i++)
                    if ((sets[0][i] - sets[1][i]).sqrMagnitude > 1e-8f)
                        differ++;
                sb.Append($"; uv2 differs from uv on {differ * 100f / Mathf.Max(1, sets[0].Count):0.#}% of the vertices");
            }
            sb.Append($" (on submesh {submesh}'s {tris.Length / 3} triangles)");
            return sb.ToString();
        }

        private static string Bounds(List<Vector2> uv, int[] tris)
        {
            if (tris.Length == 0)
                return "no triangles";
            Vector2 min = uv[tris[0]], max = min;
            foreach (var i in tris)
            {
                min = Vector2.Min(min, uv[i]);
                max = Vector2.Max(max, uv[i]);
            }
            var inside = min.x >= -0.001f && min.y >= -0.001f && max.x <= 1.001f && max.y <= 1.001f;
            return $"bounds ({min.x:0.###}, {min.y:0.###})..({max.x:0.###}, {max.y:0.###}){(inside ? " inside 0..1" : " OUTSIDE 0..1")}";
        }

        // Rasterises the triangles into a 128x128 grid over the set's bounds: the share of covered cells that more than
        // one triangle covers (0% = no overlap), and the share of the grid covered
        private static string Overlap(List<Vector2> uv, int[] tris)
        {
            const int G = 128;
            if (tris.Length < 3)
                return "no triangles";
            if (tris.Length / 3 > 200000)
                return "overlap not measured (over 200k triangles)";
            Vector2 min = uv[tris[0]], max = min;
            foreach (var i in tris)
            {
                min = Vector2.Min(min, uv[i]);
                max = Vector2.Max(max, uv[i]);
            }
            var size = max - min;
            if (size.x <= 1e-6f || size.y <= 1e-6f)
                return "all in one point or line";
            var grid = new byte[G * G];
            var degenerate = 0;
            for (var t = 0; t + 2 < tris.Length; t += 3)
            {
                var a = Div(uv[tris[t]] - min, size) * G;
                var b = Div(uv[tris[t + 1]] - min, size) * G;
                var c = Div(uv[tris[t + 2]] - min, size) * G;
                var area = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
                if (Mathf.Abs(area) < 1e-9f)
                {
                    degenerate++;
                    continue;
                }
                var x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), 0, G - 1);
                var x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))), 0, G - 1);
                var y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), 0, G - 1);
                var y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))), 0, G - 1);
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        var w0 = (b.x - p.x) * (c.y - p.y) - (c.x - p.x) * (b.y - p.y);
                        var w1 = (c.x - p.x) * (a.y - p.y) - (a.x - p.x) * (c.y - p.y);
                        var w2 = (a.x - p.x) * (b.y - p.y) - (b.x - p.x) * (a.y - p.y);
                        var inside = area > 0 ? (w0 >= 0 && w1 >= 0 && w2 >= 0) : (w0 <= 0 && w1 <= 0 && w2 <= 0);
                        if (inside && grid[y * G + x] < 255)
                            grid[y * G + x]++;
                    }
            }
            int covered = 0, twice = 0;
            foreach (var n in grid)
            {
                if (n >= 1) covered++;
                if (n >= 2) twice++;
            }
            return $"covers {covered * 100f / (G * G):0.#}% of its bounds, overlapping on {twice * 100f / Mathf.Max(1, covered):0.#}% of that{(degenerate > 0 ? $", {degenerate} zero-area triangle(s)" : "")}";
        }

        private static Vector2 Div(Vector2 a, Vector2 b) => new Vector2(a.x / b.x, a.y / b.y);
    }
}
#endif
