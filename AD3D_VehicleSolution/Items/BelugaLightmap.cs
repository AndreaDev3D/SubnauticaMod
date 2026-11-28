#if SN
using AD3D_VehicleSolution.Runtime;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Items
{
    // Pilot: a baked lightmap on the Dugong's hull through MarmosetUBER's own lightmap slot (UWE_LIGHTMAP, _Lightmap,
    // _LightmapStrength). What the slot does was read from the game's compiled shader (see BelugaSettings and the docs'
    // "Lightmap pilot"); Runtime\LightmapProbe checks it on vanilla pieces in a run.
    //  - Load (at plugin load): Assets/Lightmap_Dugong.png, sRGB (as vanilla's lifepod lightmap) or linear, wrap and
    //    mipmaps as the settings say. No file: one log line and nothing else ever changes.
    //  - Set (from each Dugong's controller when it starts and whenever the "Dugong lightmap (pilot)" option changes):
    //    the model's opaque hull materials only (not glass, decals or screens, not a material any Seamoth renderer
    //    uses), and only where every renderer using the material has the UV set the lightmap is read with. Off puts
    //    back exactly what the material had. The prefab's materials are shared by every Dugong, so one Dugong's change
    //    is every Dugong's; each one still logs its own.
    public static class BelugaLightmap
    {
        public static Texture2D Texture { get; private set; }

        public static bool Wanted => Texture != null && Plugin.ModConfig != null && Plugin.ModConfig.LightmapPilot;

        private class Original
        {
            public bool keyword;
            public Texture lightmap;
            public Vector2 scale, offset;
            public float strength = float.NaN, enable = float.NaN;
        }

        private static readonly Dictionary<Material, Original> Originals = new Dictionary<Material, Original>();

        // something is still on: a Dugong starting with the option off then puts it back
        public static bool AnyApplied
        {
            get
            {
                DropDead();
                return Originals.Count > 0;
            }
        }

        // materials destroyed since (a scene change): Unity's == null is true for them
        private static void DropDead()
        {
            foreach (var dead in Originals.Keys.Where(m => m == null).ToList())
                Originals.Remove(dead);
        }

        private static void Log(string line)
        {
            Plugin.Logger.LogInfo("Dugong: " + line);
            BelugaDiagnostics.Append(line);
        }

        private static void Warn(string line)
        {
            Plugin.Logger.LogWarning("Dugong: " + line);
            BelugaDiagnostics.Append("WARNING " + line);
        }

        internal static string UvName(int channel) => channel == 0 ? "uv" : "uv" + (channel + 1);

        // Plugin, after the Dugong is registered. Never throws.
        public static void Load()
        {
            // Part of the pilot's diagnostics: how the game filters textures seen at a slant (read only, never changed)
            Plugin.Logger.LogInfo($"Dugong: QualitySettings.anisotropicFiltering is {QualitySettings.anisotropicFiltering}, colour space {QualitySettings.activeColorSpace} (read at load, not changed)");
            try
            {
                Texture = LoadTexture();
            }
            catch (Exception e)
            {
                Texture = null;
                Plugin.Logger.LogWarning($"Dugong: Assets/{S.LightmapFile} could not be read, no lightmap on the Dugong ({e.GetType().Name}: {e.Message})");
            }
        }

        private static Texture2D LoadTexture()
        {
            var file = Path.Combine(Plugin.PluginFolder, "Assets", S.LightmapFile);
            if (!File.Exists(file))
            {
                Plugin.Logger.LogInfo($"Dugong: Assets/{S.LightmapFile} is not there: no lightmap on the Dugong (the pilot option does nothing)");
                return null;
            }
            var mips = S.LightmapMipmaps;
            var linear = S.LightmapLinear;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mips, linear);
            if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(file)))
            {
                UnityEngine.Object.Destroy(texture);
                Plugin.Logger.LogWarning($"Dugong: Assets/{S.LightmapFile} is not a readable image: no lightmap on the Dugong");
                return null;
            }
            texture.name = Path.GetFileNameWithoutExtension(S.LightmapFile);
            texture.wrapMode = S.LightmapWrap;
            texture.filterMode = mips ? FilterMode.Trilinear : FilterMode.Bilinear;
            texture.anisoLevel = S.LightmapAnisoLevel;
            texture.Apply(mips, true);   // upload, drop the CPU copy (the probe reads through the GPU)
            var format = TextureProbe.Srgb(texture);
            Plugin.Logger.LogInfo($"Dugong: lightmap Assets/{S.LightmapFile}: {texture.width}x{texture.height}, {format}, {texture.mipmapCount} mip(s), {texture.filterMode}, {texture.wrapMode}, anisoLevel {texture.anisoLevel}; "
                + $"meant to be {(linear ? "linear" : "sRGB")}; read with {UvName(S.LightmapUvChannel)}, strength {S.LightmapStrength}");
            if ((linear && format.EndsWith("(sRGB)", StringComparison.Ordinal)) || (!linear && format.EndsWith("(linear)", StringComparison.Ordinal)))
                Plugin.Logger.LogWarning($"Dugong: the lightmap was asked {(linear ? "linear" : "sRGB")} but came out {format} (LoadImage may have changed it): in Linear colour space its values are read {(linear ? "darker" : "brighter")} than meant");
            return texture;
        }

        private static Mesh MeshOf(Renderer r) =>
            r is SkinnedMeshRenderer smr ? smr.sharedMesh
            : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;

        internal static bool HasUv(Mesh mesh, int channel) =>
            mesh != null && mesh.HasVertexAttribute(VertexAttribute.TexCoord0 + channel);

        // The materials of this Dugong's model that may carry the lightmap, with the renderers that use each, and the
        // ones left out (with why)
        internal static List<KeyValuePair<Material, List<Renderer>>> HullMaterials(BelugaController c, List<string> leftOut)
        {
            var found = new List<KeyValuePair<Material, List<Renderer>>>();
            if (c == null || c.art == null)
                return found;
            var seamoth = new HashSet<Material>();
            if (c.hiddenRenderers != null)
                foreach (var r in c.hiddenRenderers)
                    if (r != null)
                        foreach (var m in r.sharedMaterials)
                            if (m != null)
                                seamoth.Add(m);
            var users = new Dictionary<Material, List<Renderer>>();
            foreach (var r in c.art.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer))
                    continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null)
                        continue;
                    if (!users.TryGetValue(m, out var list))
                        users[m] = list = new List<Renderer>();
                    if (!list.Contains(r))
                        list.Add(r);
                }
            }
            foreach (var kv in users)
            {
                var m = kv.Key;
                if (BelugaShine.SeeThrough(m))
                    leftOut?.Add($"'{m.name}' (glass/decal/screen)");
                else if (seamoth.Contains(m))
                    leftOut?.Add($"'{m.name}' (a Seamoth renderer uses it too)");
                else if (!m.HasProperty(S.LightmapProperty))
                    leftOut?.Add($"'{m.name}' (shader '{(m.shader != null ? m.shader.name : "?")}' has no {S.LightmapProperty})");
                else
                    found.Add(kv);
            }
            return found;
        }

        // why: "spawned" or "option changed"
        public static void Set(BelugaController c, bool on, string why)
        {
            DropDead();
            var leftOut = new List<string>();
            var changed = new List<string>();
            foreach (var kv in HullMaterials(c, leftOut))
            {
                var m = kv.Key;
                if (on)
                {
                    var noUv = kv.Value.Where(r => !HasUv(MeshOf(r), S.LightmapUvChannel)).ToList();
                    if (noUv.Count > 0)
                    {
                        // without the UV set the shader would read the lightmap at garbage coordinates: no keyword
                        leftOut.Add($"'{m.name}' ({noUv.Count} of its {kv.Value.Count} renderer(s) have no {UvName(S.LightmapUvChannel)}: {string.Join(", ", noUv.Take(4).Select(r => r.name))})");
                        Restore(m);
                        continue;
                    }
                    Remember(m);
                    m.SetTexture(S.LightmapProperty, Texture);
                    m.SetTextureScale(S.LightmapProperty, Vector2.one);
                    m.SetTextureOffset(S.LightmapProperty, Vector2.zero);
                    if (m.HasProperty(S.LightmapStrengthProperty))
                        m.SetFloat(S.LightmapStrengthProperty, S.LightmapStrength);
                    if (m.HasProperty(S.LightmapEnableProperty))
                        m.SetFloat(S.LightmapEnableProperty, 1f);
                    m.EnableKeyword(S.LightmapKeyword);
                }
                else
                    Restore(m);
                changed.Add($"'{m.name}' ({kv.Value.Count} renderer(s))");
            }
            Log($"lightmap {(on ? "ON" : "OFF")} on {c.name} ({why}): {(changed.Count > 0 ? string.Join(", ", changed) : "no material")}"
                + (on ? $" with {S.LightmapProperty} '{Texture.name}', {S.LightmapStrengthProperty} {S.LightmapStrength}, {UvName(S.LightmapUvChannel)}" : " put back as they were")
                + $"; left out: {(leftOut.Count > 0 ? string.Join(", ", leftOut) : "none")}");
            if (on && changed.Count == 0)
                Warn("lightmap: no hull material could take the lightmap (see the line above): the pilot shows nothing");
        }

        private static void Remember(Material m)
        {
            if (Originals.ContainsKey(m))
                return;
            Originals[m] = new Original
            {
                keyword = m.IsKeywordEnabled(S.LightmapKeyword),
                lightmap = m.GetTexture(S.LightmapProperty),
                scale = m.GetTextureScale(S.LightmapProperty),
                offset = m.GetTextureOffset(S.LightmapProperty),
                strength = m.HasProperty(S.LightmapStrengthProperty) ? m.GetFloat(S.LightmapStrengthProperty) : float.NaN,
                enable = m.HasProperty(S.LightmapEnableProperty) ? m.GetFloat(S.LightmapEnableProperty) : float.NaN,
            };
        }

        private static void Restore(Material m)
        {
            if (!Originals.TryGetValue(m, out var o))
                return;   // never changed
            m.SetTexture(S.LightmapProperty, o.lightmap);
            m.SetTextureScale(S.LightmapProperty, o.scale);
            m.SetTextureOffset(S.LightmapProperty, o.offset);
            if (!float.IsNaN(o.strength))
                m.SetFloat(S.LightmapStrengthProperty, o.strength);
            if (!float.IsNaN(o.enable))
                m.SetFloat(S.LightmapEnableProperty, o.enable);
            if (o.keyword)
                m.EnableKeyword(S.LightmapKeyword);
            else
                m.DisableKeyword(S.LightmapKeyword);
            Originals.Remove(m);
        }
    }
}
#endif
