#if SN
using AD3D_VehicleSolution.Runtime;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Items
{
    // The Dugong's hull looked matt beside a Seamoth. MaterialUtils.ApplySNShaders gives every material the same
    // MarmosetUBER numbers (_SpecInt 1, _Shininess 4, _Fresnel 0.24, _SpecColor white), whatever the vehicle beside
    // it uses. The cloned Seamoth's own hull renderers are right there at conversion, so this reads the Seamoth hull's
    // material (its specular numbers, keywords and the mean of its specular map, read back from the GPU), writes it
    // next to ours into the report, and gives our opaque hull materials:
    //   _SpecInt   = the options slider "Dugong hull shine"   (live: BelugaController re-applies it when it moves)
    //   _Shininess = the options slider "Dugong hull gloss"
    //   _Fresnel   = Seamoth's x FresnelMultiplier;  _SpecColor = the Seamoth hull's (after SubName's default paint)
    // For the record only, the log still gives what the Seamoth-derived numbers would be:
    //   Seamoth's _SpecInt x (Seamoth map RGB / our map RGB)^SpecMapCompensation x SpecIntensityMultiplier, and
    //   Seamoth's _Shininess x (gloss(Seamoth alpha) / gloss(our alpha))^SpecMapCompensation x ShininessMultiplier,
    // over the whole maps as sampled (the bundle's meshes are not CPU-readable, so the texels the UVs use cannot be
    // told apart). gloss(a) = 1 - (1 - a)^2 is Marmoset Skyshop's, assumed for this game's UBER.
    // Glass, decals and screens (names with "glass"/"transparent"/"cutout", transparent queues) are untouched.
    public static class BelugaShine
    {
        private const string SpecInt = "_SpecInt", Shininess = "_Shininess", Fresnel = "_Fresnel", SpecColor = "_SpecColor", SpecTex = "_SpecTex";
        private static readonly string[] SpecKeywordParts = { "SPEC", "GLOSS", "FRESNEL", "REFLECT", "IBL" };

        private class Reading
        {
            public Material material;
            public float specInt = float.NaN, shininess = float.NaN, fresnel = float.NaN;
            public Color specColor, color;
            public bool hasSpecColor, specMap;
            public Texture specTex;
            public TextureProbe.Result probe;
            public float MapRgb => specMap && probe.ok ? (probe.mean.r + probe.mean.g + probe.mean.b) / (3f * 255f) : float.NaN;
            public float MapAlpha => specMap && probe.ok ? probe.mean.a / 255f : float.NaN;

            public string Numbers() =>
                $"_SpecInt {N(specInt)} _Shininess {N(shininess)} _Fresnel {N(fresnel)} _SpecColor {(hasSpecColor ? C(specColor) : "-")}";

            public string Map() =>
                !specMap ? "no MARMO_SPECMAP" : specTex == null ? "MARMO_SPECMAP but no _SpecTex" : $"_SpecTex '{specTex.name}' {specTex.width}x{specTex.height} {TextureProbe.Srgb(specTex)} {probe} (as sampled)";
        }

        private static string N(float f) => float.IsNaN(f) ? "-" : f.ToString("0.###");
        private static string C(Color c) => $"({c.r:0.##}, {c.g:0.##}, {c.b:0.##}, {c.a:0.##})";

        // glass, decals and screens: never given the hull's shine (nor the lightmap pilot)
        internal static bool SeeThrough(Material m)
        {
            var n = m.name.ToLowerInvariant();
            return m.renderQueue >= 2450 || m.IsKeywordEnabled("WBOIT") || m.IsKeywordEnabled("MARMO_ALPHA_CLIP")
                || n.Contains("glass") || n.Contains("transparent") || n.Contains("cutout");
        }

        private static Reading Read(Material m)
        {
            var r = new Reading { material = m };
            if (m.HasProperty(SpecInt)) r.specInt = m.GetFloat(SpecInt);
            if (m.HasProperty(Shininess)) r.shininess = m.GetFloat(Shininess);
            if (m.HasProperty(Fresnel)) r.fresnel = m.GetFloat(Fresnel);
            if (m.HasProperty(SpecColor)) { r.specColor = m.GetColor(SpecColor); r.hasSpecColor = true; }
            if (m.HasProperty("_Color")) r.color = m.GetColor("_Color");
            r.specMap = m.IsKeywordEnabled("MARMO_SPECMAP");
            r.specTex = m.HasProperty(SpecTex) ? m.GetTexture(SpecTex) : null;
            // read as the shader samples it, so two maps with different sRGB flags still compare
            r.probe = r.specTex != null ? TextureProbe.Read(r.specTex, null, true) : new TextureProbe.Result { error = "no _SpecTex" };
            return r;
        }

        // Returns the Seamoth hull renderer the values came from (its SkyApplier is the one to copy), or null.
        public static Renderer Apply(GameObject rootGo, IList<Renderer> seamothHull, GameObject art)
        {
            var root = rootGo.transform;

            // ------------------------------------------------ the Seamoth's hull material: the opaque one covering the most
            var area = new Dictionary<Material, float>();
            var firstRenderer = new Dictionary<Material, Renderer>();
            var users = new Dictionary<Material, int>();
            foreach (var r in seamothHull)
            {
                if (r == null)
                    continue;
                var size = Geometry.MeshBounds(new[] { r }, root, out var b) ? b.size : Vector3.zero;
                var surface = size.x * size.y + size.y * size.z + size.z * size.x;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || SeeThrough(m))
                        continue;
                    area[m] = (area.TryGetValue(m, out var a) ? a : 0f) + surface;
                    users[m] = (users.TryGetValue(m, out var u) ? u : 0) + 1;
                    if (!firstRenderer.ContainsKey(m))
                        firstRenderer[m] = r;
                }
            }
            if (area.Count == 0)
            {
                BelugaConversion.Warn("shine: no opaque Seamoth hull material found to take the shine from: the Dugong keeps Nautilus' defaults");
                return null;
            }
            foreach (var kv in area.OrderByDescending(kv => kv.Value))
                BelugaConversion.Detail($"shine: Seamoth opaque material '{kv.Key.name}' ({(kv.Key.shader != null ? kv.Key.shader.name : "?")}) on {users[kv.Key]} renderer(s), bounds surface {kv.Value:0.0} m2, first {Geometry.Path(firstRenderer[kv.Key].transform, root)}");
            var refMat = area.OrderByDescending(kv => kv.Value).First().Key;
            var refRenderer = firstRenderer[refMat];
            var seamoth = Read(refMat);

            // what the colour terminal's default paint (SubName.Awake) does to the Seamoth hull's specular colour
            var paintedSpec = PaintedSpecColor(rootGo, refRenderer, refMat, out var paintNote);
            BelugaConversion.Detail($"shine: Seamoth hull '{refMat.name}' on {Geometry.Path(refRenderer.transform, root)}: {seamoth.Numbers()}, _Color {C(seamoth.color)}; {seamoth.Map()}; renderQueue {refMat.renderQueue}");
            BelugaConversion.Detail($"shine: Seamoth hull keywords: {string.Join(" ", refMat.shaderKeywords)}");
            BelugaConversion.Detail("shine: SubName (colour terminal) on the Seamoth hull: " + paintNote);

            // ------------------------------------------------ ours: the opaque hull materials of the model
            var ours = new List<Material>();
            foreach (var r in art.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (m != null && !SeeThrough(m) && !ours.Contains(m))
                        ours.Add(m);
            if (ours.Count == 0)
            {
                BelugaConversion.Warn("shine: the model has no opaque hull material: nothing changed");
                return refRenderer;
            }
            var before = Read(ours[0]);
            BelugaConversion.Detail($"shine: Dugong hull '{ours[0].name}' ({(ours[0].shader != null ? ours[0].shader.name : "?")}) and {ours.Count - 1} more instance(s), as Nautilus left them: {before.Numbers()}, _Color {C(before.color)}; {before.Map()}");
            BelugaConversion.Detail($"shine: Dugong hull keywords: {string.Join(" ", ours[0].shaderKeywords)}");
            // both maps are read back into a linear target, i.e. as the shader samples them: in Linear colour space an
            // sRGB map's RGB comes back darker than in the file (our file averages RGB 71 / alpha 105; alpha is never converted)
            BelugaConversion.Log($"shine: colour space {QualitySettings.activeColorSpace}; maps read as sampled: Seamoth _SpecTex {TextureProbe.Srgb(seamoth.specTex)}, Dugong _SpecTex {TextureProbe.Srgb(before.specTex)}; VS_TrimSheet_Specular.png averages RGB 71, alpha 105 in the file");
            if (refMat.shader != ours[0].shader)
                BelugaConversion.Warn($"shine: the Seamoth hull's shader '{(refMat.shader != null ? refMat.shader.name : "?")}' is not ours '{(ours[0].shader != null ? ours[0].shader.name : "?")}': the numbers may not mean the same");

            var match = S.MatchSeamothShine;   // a setting: off reports only (the sliders still apply, from BelugaController)
            if (!match)
            {
                BelugaConversion.Log($"shine: MatchSeamothShine is off; Seamoth hull {seamoth.Numbers()} map RGB/alpha {N(seamoth.MapRgb * 255f)}/{N(seamoth.MapAlpha * 255f)} | Dugong {before.Numbers()} map {N(before.MapRgb * 255f)}/{N(before.MapAlpha * 255f)}");
                return refRenderer;
            }

            // ------------------------------------------------ the numbers
            float rgbRatio = 1f, glossRatio = 1f;
            var compensation = "none";
            bool rgbCapped = false, glossCapped = false;
            if (S.SpecMapCompensation > 0f)
            {
                if (float.IsNaN(seamoth.MapRgb) || float.IsNaN(before.MapRgb))
                    compensation = $"none (map not read: Seamoth {seamoth.Map()}; Dugong {before.Map()})";
                else
                {
                    rgbRatio = Ratio(seamoth.MapRgb, before.MapRgb, out rgbCapped);
                    glossRatio = Ratio(Gloss(seamoth.MapAlpha), Gloss(before.MapAlpha), out glossCapped);
                    compensation = $"map RGB {seamoth.MapRgb * 255f:0}/{before.MapRgb * 255f:0} -> x{rgbRatio:0.00}{(rgbCapped ? " (capped)" : "")}, gloss {Gloss(seamoth.MapAlpha):0.00}/{Gloss(before.MapAlpha):0.00} -> x{glossRatio:0.00}{(glossCapped ? " (capped)" : "")}, weight {S.SpecMapCompensation}";
                }
            }
            var shininessWanted = Pick(seamoth.shininess, before.shininess) * glossRatio * S.ShininessMultiplier;
            var shininessCapped = shininessWanted > S.MaxShininess;
            var specIntWanted = Pick(seamoth.specInt, before.specInt) * rgbRatio * S.SpecIntensityMultiplier;
            var specIntCapped = specIntWanted > S.MaxSpecInt;
            // the Seamoth-derived numbers are for the record only: _SpecInt and _Shininess come from the sliders
            var derived = $"_SpecInt {Mathf.Min(specIntWanted, S.MaxSpecInt):0.###} _Shininess {Mathf.Min(shininessWanted, S.MaxShininess):0.###}";
            Sliders(out var shine, out var gloss);
            var target = new Reading
            {
                specInt = shine,
                shininess = gloss,
                fresnel = Pick(seamoth.fresnel, before.fresnel) * S.FresnelMultiplier,
                specColor = paintedSpec ?? (seamoth.hasSpecColor ? seamoth.specColor : before.specColor),
                hasSpecColor = seamoth.hasSpecColor || before.hasSpecColor,
            };

            // keywords to do with specular light that the Seamoth hull has and ours lacks
            var lacking = refMat.shaderKeywords.Where(k => SpecKeywordParts.Any(k.Contains) && !ours[0].IsKeywordEnabled(k)).ToList();
            var copy = S.CopySeamothSpecKeywords;   // a setting: off logs only
            var copied = copy ? lacking : new List<string>();
            if (!copy && lacking.Count > 0)
                BelugaConversion.Log($"shine: specular keywords the Seamoth hull has and ours lacks (not copied, CopySeamothSpecKeywords is off): {string.Join(" ", lacking)}");

            foreach (var m in ours)
            {
                if (!float.IsNaN(target.specInt) && m.HasProperty(SpecInt)) m.SetFloat(SpecInt, target.specInt);
                if (!float.IsNaN(target.shininess) && m.HasProperty(Shininess)) m.SetFloat(Shininess, target.shininess);
                if (!float.IsNaN(target.fresnel) && m.HasProperty(Fresnel)) m.SetFloat(Fresnel, target.fresnel);
                if (target.hasSpecColor && m.HasProperty(SpecColor)) m.SetColor(SpecColor, target.specColor);
                foreach (var k in copied)
                    m.EnableKeyword(k);
            }
            if (copied.Count > 0)
                BelugaConversion.Log($"shine: keywords copied from the Seamoth hull: {string.Join(" ", copied)}");
            var onlySeamoth = refMat.shaderKeywords.Where(k => !ours[0].IsKeywordEnabled(k)).ToArray();
            var onlyOurs = ours[0].shaderKeywords.Where(k => !refMat.IsKeywordEnabled(k)).ToArray();
            BelugaConversion.Detail($"shine: keywords only the Seamoth hull has (now): {(onlySeamoth.Length > 0 ? string.Join(" ", onlySeamoth) : "none")}; only ours: {(onlyOurs.Length > 0 ? string.Join(" ", onlyOurs) : "none")}");
            CompareProperties(refMat, ours[0]);

            BelugaConversion.Log($"shine: Seamoth hull '{refMat.name}' {seamoth.Numbers()}{(paintedSpec.HasValue ? $" (painted {C(paintedSpec.Value)})" : "")}, map RGB {N(seamoth.MapRgb * 255f)} alpha {N(seamoth.MapAlpha * 255f)} | "
                + $"Dugong '{ours[0].name}' was {before.Numbers()}, map RGB {N(before.MapRgb * 255f)} alpha {N(before.MapAlpha * 255f)} | "
                + $"now {target.Numbers()} on {ours.Count} material(s) (_SpecInt / _Shininess from the sliders \"Dugong hull shine\" / \"Dugong hull gloss\"); "
                + $"for the record, the Seamoth-derived numbers would be {derived} (compensation: {compensation}{(rgbCapped || glossCapped || shininessCapped || specIntCapped ? ", capped" : "")}; whole maps, as sampled)");
            return refRenderer;
        }

        private static float Pick(float seamoth, float ours) => float.IsNaN(seamoth) ? ours : seamoth;

        // The options panel's "Dugong hull shine" / "Dugong hull gloss", kept inside their ranges
        public static void Sliders(out float shine, out float gloss)
        {
            var config = Plugin.ModConfig;
            shine = Mathf.Clamp(config != null ? config.HullShine : S.HullShineDefault, S.HullShineMin, S.MaxSpecInt);
            gloss = Mathf.Clamp(config != null ? config.HullGloss : S.HullGlossDefault, S.HullGlossMin, S.MaxShininess);
        }

        // Live, from each Dugong's controller when the sliders move: _SpecInt and _Shininess on its model's opaque hull
        // materials (the same rule as at conversion: every material under the model that is not glass/decal/screen).
        // Returns how many materials took them.
        public static int ApplySliders(Transform art, float shine, float gloss)
        {
            if (art == null)
                return 0;
            var done = new HashSet<Material>();
            foreach (var r in art.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || SeeThrough(m) || !done.Add(m))
                        continue;
                    if (m.HasProperty(SpecInt)) m.SetFloat(SpecInt, shine);
                    if (m.HasProperty(Shininess)) m.SetFloat(Shininess, gloss);
                }
            return done.Count;
        }

        private static float Gloss(float alpha)
        {
            var rough = 1f - Mathf.Clamp01(alpha);
            return Mathf.Max(0.01f, 1f - rough * rough);
        }

        // (theirs / ours)^weight, kept within 1/Max..Max
        private static float Ratio(float theirs, float ours, out bool capped)
        {
            var raw = theirs / Mathf.Max(ours, 0.005f);
            var max = Mathf.Max(1f, S.MaxSpecMapCompensation);
            var clamped = Mathf.Clamp(raw, 1f / max, max);
            capped = !Mathf.Approximately(raw, clamped);
            return Mathf.Pow(clamped, Mathf.Clamp01(S.SpecMapCompensation));
        }

        // SubName.SetColor (run from SubName.Awake with each ColorData's defaultHSB) writes the paint into the hull's
        // material: a specular property gets Lerp(colour, Lerp(0.39 grey, white, luminance), 1 - luminance / 2).
        private static Color? PaintedSpecColor(GameObject rootGo, Renderer refRenderer, Material refMat, out string note)
        {
            note = "none";
            var subName = rootGo.GetComponentInChildren<SubName>(true);
            if (subName == null || subName.rendererInfo == null)
                return null;
            var index = Array.IndexOf(refRenderer.sharedMaterials, refMat);
            var lines = new List<string>();
            Color? spec = null;
            for (var i = 0; i < subName.rendererInfo.Length; i++)
            {
                var data = subName.rendererInfo[i];
                if (data?.renderers == null)
                    continue;
                foreach (var rd in data.renderers)
                {
                    if (rd.renderer != refRenderer || (!rd.applyToAllMaterials && rd.materialIndex != index) || rd.colorProperties == null)
                        continue;
                    var colour = uGUI_ColorPicker.HSBToColor(data.defaultHSB);
                    foreach (var p in rd.colorProperties)
                    {
                        if (string.IsNullOrEmpty(p.name))
                            continue;
                        var value = colour;
                        if (p.isSpecular)
                        {
                            var luminance = 0.299f * colour.r + 0.587f * colour.g + 0.114f * colour.b;
                            var b = Color.Lerp(new Color(0.39f, 0.39f, 0.39f, 1f), Color.white, luminance);
                            value = Color.Lerp(colour, b, 1f - 0.5f * luminance);
                            if (p.name == SpecColor)
                                spec = value;
                        }
                        lines.Add($"colour {i} (HSB {Geometry.V(data.defaultHSB)}) -> {p.name}{(p.isSpecular ? " (specular)" : "")} {C(value)}");
                    }
                }
            }
            if (lines.Count > 0)
                note = string.Join("; ", lines);
            return spec;
        }

        // every number and colour of the shader, where the Seamoth hull and ours differ
        private static void CompareProperties(Material seamoth, Material ours)
        {
            var shader = seamoth.shader;
            if (shader == null)
                return;
            var diffs = new List<string>();
            for (var i = 0; i < shader.GetPropertyCount(); i++)
            {
                var name = shader.GetPropertyName(i);
                if (!ours.HasProperty(name))
                    continue;
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        var a = seamoth.GetFloat(name);
                        var b = ours.GetFloat(name);
                        if (!Mathf.Approximately(a, b))
                            diffs.Add($"{name} {a:0.###}/{b:0.###}");
                        break;
                    case ShaderPropertyType.Color:
                        var ca = seamoth.GetColor(name);
                        var cb = ours.GetColor(name);
                        if (ca != cb)
                            diffs.Add($"{name} {C(ca)}/{C(cb)}");
                        break;
                    case ShaderPropertyType.Texture:
                        var ta = seamoth.GetTexture(name);
                        var tb = ours.GetTexture(name);
                        if ((ta == null) != (tb == null))
                            diffs.Add($"{name} {(ta != null ? ta.name : "none")}/{(tb != null ? tb.name : "none")}");
                        break;
                }
            }
            BelugaConversion.Detail($"shine: shader values Seamoth/Dugong where they differ (after the change): {(diffs.Count > 0 ? string.Join(", ", diffs) : "none")}");
        }

        // The Seamoth's sky appliers, for the report: which one lights the hull, and with what
        public static SkyApplier HullSkyApplier(GameObject rootGo, Renderer hullRenderer)
        {
            var root = rootGo.transform;
            SkyApplier found = null;
            foreach (var sky in rootGo.GetComponentsInChildren<SkyApplier>(true))
            {
                var hasHull = hullRenderer != null && sky.renderers != null && sky.renderers.Contains(hullRenderer);
                BelugaConversion.Detail($"shine: Seamoth SkyApplier {Geometry.Path(sky.transform, root)}: {(sky.renderers != null ? sky.renderers.Length : 0)} renderers{(hasHull ? " (incl. the hull)" : "")}, anchorSky {sky.anchorSky}, dynamic {sky.dynamic}, emissiveFromPower {sky.emissiveFromPower}, customSkyPrefab {(sky.customSkyPrefab != null ? sky.customSkyPrefab.name : "none")}");
                if (hasHull && found == null)
                    found = sky;
            }
            return found;
        }
    }
}
#endif
