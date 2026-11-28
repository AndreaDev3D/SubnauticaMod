#if SN
using AD3D_HabitatSolution.Data;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace AD3D_HabitatSolution.ModularBase
{
    // PILOT: the doorways' membrane look (option "Door membrane look", Data/ModConfig.cs), live on every finished Bubble
    // Door and Dock Membrane. The look only: the blocker, the crossing and the dome's breath are the same in every look.
    //
    //   Current          the door's own material (the kit's HS_Membrane, or the plain Teal), as before
    //   Water surface    a copy of the moonpool's water material: the BaseMoonpool base piece's BaseWaterPlane renderer
    //                    (the air/water surface inside a moonpool below the sea level), taken from the piece the game
    //                    itself loads (Addressables, GeneratorPieces/BaseMoonpool.prefab); never instantiated
    //   Energy membrane  a copy of the Cyclops shield's material (SubRoot.shieldFX of the Cyclops) or of the precursor
    //                    doorway force field (precursor_doorway_portal.mat), tinted cyan; optionally a second material
    //                    slot with one of the game's refraction effects (the distortion)
    //
    // Nothing of the game's is shipped or changed: every borrowed material is copied once and the copy is shared by all
    // doorways (never per door, never per frame). What cannot be found falls back to the doors' own material, with one
    // log line. Each source is looked for only when its look is chosen, and everything found is written to the log
    // once (shader, queue, keywords, passes, every property), so one test run tells what the game gave.
    public static class MembraneLook
    {
        public const string MoonpoolKey = "Assets/Prefabs/Base/GeneratorPieces/BaseMoonpool.prefab";
        public const string RoomKey = "Assets/Prefabs/Base/GeneratorPieces/BaseRoom.prefab";
        public const string PortalKey = "Assets/Models/chassis/precursor/Materials/precursor_doorway_portal.mat";
        public const string ShockwaveKey = "Assets/Materials/vfx/shockwave_01_refract.mat";
        public const string GhostTrailKey = "Assets/Materials/vfx/smokeTrail_ghostLeviathan_refract.mat";

        // the Energy membrane's colour: the cyan of the Subnautica 2 doors
        public static readonly Color Cyan = new Color(0.25f, 0.92f, 1f);
        private const float ScrollSpeed = 0.03f;   // uv per second, only when the material has no scroll of its own

        private enum State { NotStarted, Loading, Ready, Failed }

        // one borrowed material, its copy and the texture scales it came with (the tiling option multiplies them)
        private sealed class Source
        {
            public readonly string Name;
            public State State;
            public Material Material;
            public string From;
            public string[] Textures = new string[0];
            public Vector2[] Scales = new Vector2[0];
            public string Scroll;                      // the texture scrolled by Tick, or null
            public Vector2 ScrollBase;

            public Source(string name) { Name = name; }
        }

        private static readonly Source Water = new Source("Water surface");
        private static readonly Source Shield = new Source("Energy membrane (Cyclops shield)");
        private static readonly Source Portal = new Source("Energy membrane (precursor force field)");
        private static readonly Source Shockwave = new Source("distortion (shockwave refraction)");
        private static readonly Source GhostTrail = new Source("distortion (ghost trail refraction)");
        private static readonly Source[] Sources = { Water, Shield, Portal, Shockwave, GhostTrail };

        // bumped whenever what a doorway should show changes; each doorway applies again when its own copy differs
        public static int Version { get; private set; } = 1;

        private static int _frame = -1;
        private static bool _configRead;
        private static MembraneLookChoice _look;
        private static MembraneEnergySource _source;
        private static MembraneDistortion _distortion;
        private static float _tiling = 1f;
        private static float _reportAt = -1f;
        private static int _applied, _appliedRenderers;
        // the LightmappedPrefabs the Cyclops shield copy was taken under: a new one (quit to the main menu and load
        // again) means the Cyclops scene, whose textures the copy points at, was torn down
        private static LightmappedPrefabs _lightmapped;

        public static MembraneLookChoice Chosen => _look;

        // what the doorways' renderers get now; null: their own material
        public static Material Primary
        {
            get
            {
                switch (_look)
                {
                    case MembraneLookChoice.WaterSurface: return Ready(Water);
                    case MembraneLookChoice.EnergyMembrane: return Energy;
                    default: return null;
                }
            }
        }

        // the distortion, drawn as an extra material slot over the last submesh (Energy membrane only)
        public static Material Overlay
        {
            get
            {
                if (_look != MembraneLookChoice.EnergyMembrane || Energy == null)
                    return null;
                switch (_distortion)
                {
                    case MembraneDistortion.Shockwave: return Ready(Shockwave);
                    case MembraneDistortion.GhostTrail: return Ready(GhostTrail);
                    default: return null;
                }
            }
        }

        // the door's own material is shown (the alpha breath runs on it only then)
        public static bool ShowsOwn => Primary == null;

        private static Material Energy => EnergySource != null ? EnergySource.Material : null;

        // the chosen source, else (it is missing) the other one, which Fail starts looking for
        private static Source EnergySource
        {
            get
            {
                var first = _source == MembraneEnergySource.PrecursorField ? Portal : Shield;
                var other = first == Portal ? Shield : Portal;
                return first.State == State.Ready ? first : other.State == State.Ready ? other : null;
            }
        }

        private static Material Ready(Source s) => s.State == State.Ready ? s.Material : null;

        // ---------------------------------------------------------------- every frame (from the finished doorways)

        public static void Tick()
        {
            if (_frame == Time.frameCount)
                return;
            _frame = Time.frameCount;
            var config = Plugin.ModConfig;
            var look = config != null ? config.DoorMembraneLook : MembraneLookChoice.Current;
            var source = config != null ? config.DoorMembraneEnergySource : MembraneEnergySource.CyclopsShield;
            var distortion = config != null ? config.DoorMembraneDistortion : MembraneDistortion.Shockwave;
            float tiling = config != null ? Mathf.Clamp(config.DoorMembraneTiling, 0.05f, 100f) : 1f;
            var lightmapped = LightmappedPrefabs.main;
            if (lightmapped != _lightmapped)   // (Unity's comparison: the old one destroyed on quit counts as null)
            {
                _lightmapped = lightmapped;
                ResetShield();
            }
            if (!_configRead || look != _look || source != _source || distortion != _distortion)
            {
                bool first = !_configRead;
                _configRead = true;
                _look = look;
                _source = source;
                _distortion = distortion;
                ModularBaseSystem.Log($"membrane look: '{LookName(look)}'" + (look == MembraneLookChoice.EnergyMembrane ? $" (source {source}, distortion {distortion})" : "") +
                    (first ? "" : " (changed in the options)"));
                StartNeeded();
                Changed();
            }
            if (!Mathf.Approximately(tiling, _tiling))
            {
                _tiling = tiling;
                foreach (var s in Sources)
                    ApplyTiling(s);
                ModularBaseSystem.Log($"membrane look: pattern tiling x{tiling:0.00}");
            }
            // the Energy membrane moves slowly when its material has no scroll of its own
            var energy = _look == MembraneLookChoice.EnergyMembrane ? EnergySource : null;
            if (energy != null && energy.Scroll != null && energy.Material != null)
                energy.Material.SetTextureOffset(energy.Scroll, energy.ScrollBase + new Vector2(0f, Time.time * ScrollSpeed % 1f));
            if (_reportAt >= 0f && Time.time >= _reportAt)
            {
                _reportAt = -1f;
                int doorways = 0;
                foreach (var p in PanelController.All)
                    if (p != null && p.IsDoorway && p.IsFinished)
                        doorways++;
                var primary = Primary;
                var overlay = Overlay;
                ModularBaseSystem.Log($"membrane look '{LookName(_look)}' (version {Version}): " +
                    (primary == null ? (_look == MembraneLookChoice.Current ? "the doors' own material" : "NOT AVAILABLE (yet): the doors keep their own material") : $"'{primary.name}' (shader '{ShaderName(primary)}', queue {primary.renderQueue})") +
                    (overlay != null ? $" + distortion '{overlay.name}' (shader '{ShaderName(overlay)}', queue {overlay.renderQueue})" : "") +
                    $"; applied to {_applied} of {doorways} finished doorway(s), {_appliedRenderers} renderer(s)");
            }
        }

        // a new LightmappedPrefabs: the Cyclops shield copy (found or failed) is forgotten and looked for again when
        // the Energy membrane needs it (a search still running is left to finish)
        private static void ResetShield()
        {
            if (Shield.State != State.Ready && Shield.State != State.Failed)
                return;
            ModularBaseSystem.Log($"membrane look: the game's lightmapped prefabs are new (a new game session): the Cyclops shield copy ({Shield.State}) is dropped and looked for again when needed");
            if (Shield.Material != null)
                UnityEngine.Object.Destroy(Shield.Material);
            Shield.Material = null;
            Shield.From = null;
            Shield.Scroll = null;
            Shield.Textures = new string[0];
            Shield.Scales = new Vector2[0];
            Shield.State = State.NotStarted;
            if (_configRead)
                StartNeeded();
            Changed();
        }

        private static void Changed()
        {
            Version++;
            _applied = 0;
            _appliedRenderers = 0;
            _reportAt = Time.time + 2f;
        }

        // ---------------------------------------------------------------- a doorway

        // renderers: the membrane's; own: each renderer's own materials (the door's copies). Allocates only here, on a
        // change of look.
        public static void Apply(Renderer[] renderers, Material[][] own)
        {
            var primary = Primary;
            var overlay = Overlay;
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null || own[i] == null)
                    continue;
                if (primary == null)
                    r.sharedMaterials = own[i];
                else
                {
                    int n = Mathf.Max(1, own[i].Length);
                    var materials = new Material[n + (overlay != null ? 1 : 0)];
                    for (int k = 0; k < n; k++)
                        materials[k] = primary;
                    if (overlay != null)
                        materials[n] = overlay;
                    r.sharedMaterials = materials;
                }
                _appliedRenderers++;
            }
            _applied++;
        }

        // ---------------------------------------------------------------- finding the game's materials

        private static void StartNeeded()
        {
            if (_look == MembraneLookChoice.WaterSurface)
                Start(Water, FindWater());
            else if (_look == MembraneLookChoice.EnergyMembrane)
            {
                if (_source == MembraneEnergySource.PrecursorField)
                    Start(Portal, FindPortal());
                else
                    Start(Shield, FindShield());
                if (_distortion == MembraneDistortion.Shockwave)
                    Start(Shockwave, FindMaterial(Shockwave, ShockwaveKey, false));
                else if (_distortion == MembraneDistortion.GhostTrail)
                    Start(GhostTrail, FindMaterial(GhostTrail, GhostTrailKey, false));
            }
        }

        private static void Start(Source s, IEnumerator search)
        {
            if (s.State != State.NotStarted)
                return;
            s.State = State.Loading;
            UWE.CoroutineHost.StartCoroutine(Safe(s, search));
        }

        // A search never lets a throw out: it fails, the doors keep their own material, one line in the log. Our own
        // nested steps (LoadPrefab, FindMaterial) are run here, not handed to Unity, so their throws are caught too.
        private static IEnumerator Safe(Source s, IEnumerator inner)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(inner);
            while (stack.Count > 0)
            {
                object current = null;
                bool moved;
                try
                {
                    var top = stack.Peek();
                    moved = top.MoveNext();
                    if (moved)
                        current = top.Current;
                }
                catch (Exception ex)
                {
                    if (s.State == State.Loading)
                        Fail(s, "the search threw: " + ex);
                    else
                        ModularBaseSystem.Warn($"membrane look: {s.Name}: the search threw after it ended ({s.State}): {ex}");
                    yield break;
                }
                if (!moved)
                {
                    stack.Pop();
                    continue;
                }
                if (current is IEnumerator nested && current.GetType().DeclaringType == typeof(MembraneLook))
                {
                    stack.Push(nested);
                    continue;
                }
                yield return current;
            }
            if (s.State == State.Loading)
                Fail(s, "the search ended without a material");
        }

        private static void Found(Source s, Material original, string from, Action<Material> adjust)
        {
            var copy = new Material(original) { name = "HabitatMembrane_" + original.name, hideFlags = HideFlags.DontUnloadUnusedAsset };
            var before = Describe(copy);
            adjust?.Invoke(copy);
            s.Material = copy;
            s.From = from;
            ReadTextures(s);
            ApplyTiling(s);
            s.State = State.Ready;
            ModularBaseSystem.Log($"membrane look: {s.Name} found: {from}\n  the game's material: {before}" +
                (adjust != null ? $"\n  our copy as used: {Describe(copy)}" : "") +
                (s.Scroll != null ? $"\n  scrolled by the mod along '{s.Scroll}' ({ScrollSpeed} uv/s): the material has no scroll speed of its own" : ""));
            Changed();
        }

        private static void Fail(Source s, string why)
        {
            s.State = State.Failed;
            ModularBaseSystem.Warn($"membrane look: {s.Name} NOT available: {why}. The doors keep their own material for it");
            // the Energy membrane: the other source instead (Start does nothing when it was looked for already)
            if (s == Shield)
                Start(Portal, FindPortal());
            else if (s == Portal)
                Start(Shield, FindShield());
            Changed();
        }

        // The moonpool's water: the BaseWaterPlane of the BaseMoonpool piece (its waterRender: the surface inside the
        // moonpool, shown while it is below the sea level); else a renderer of the piece with "water" in its name,
        // material or shader; else the flood water plane of a BaseRoom.
        private static IEnumerator FindWater()
        {
            var moonpool = new GameObject[1];
            yield return LoadPrefab(MoonpoolKey, moonpool);
            if (moonpool[0] != null)
            {
                ModularBaseSystem.Log("membrane look: the moonpool piece as the game loads it: " + Inventory(moonpool[0]));
                if (TryWaterPlane(moonpool[0], "BaseMoonpool", out var material, out var from) || TryWaterByName(moonpool[0], out material, out from))
                {
                    Found(Water, material, from, AdjustWater);
                    yield break;
                }
            }
            var room = new GameObject[1];
            yield return LoadPrefab(RoomKey, room);
            if (room[0] != null && TryWaterPlane(room[0], "BaseRoom", out var roomMaterial, out var roomFrom))
            {
                Found(Water, roomMaterial, roomFrom + " (the moonpool had none)", AdjustWater);
                yield break;
            }
            Fail(Water, $"no water plane in '{MoonpoolKey}'{(moonpool[0] == null ? " (it did not load)" : "")} nor in '{RoomKey}'{(room[0] == null ? " (it did not load)" : "")}");
        }

        private static IEnumerator LoadPrefab(string key, GameObject[] result)
        {
            AsyncOperationHandle<GameObject> op;
            try
            {
                op = AddressablesUtility.LoadAsync<GameObject>(key);
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn($"membrane look: loading '{key}' threw: {ex.Message}");
                yield break;
            }
            yield return op;
            if (op.Status == AsyncOperationStatus.Succeeded && op.Result != null)
                result[0] = op.Result;
            else
                ModularBaseSystem.Warn($"membrane look: '{key}' did not load ({op.Status})");
        }

        private static bool TryWaterPlane(GameObject piece, string what, out Material material, out string from)
        {
            material = null;
            from = null;
            var field = HarmonyLib.AccessTools.Field(typeof(BaseWaterPlane), "waterRender");
            var stay = HarmonyLib.AccessTools.Field(typeof(BaseWaterPlane), "waterPlaneStayVisible");
            foreach (var plane in piece.GetComponentsInChildren<BaseWaterPlane>(true))
            {
                var renderer = field != null ? field.GetValue(plane) as Renderer : null;
                if (renderer == null || renderer.sharedMaterial == null)
                    continue;
                material = renderer.sharedMaterial;
                from = $"{what} BaseWaterPlane '{Path(plane.transform, piece.transform)}' (stays visible {(stay != null ? stay.GetValue(plane) : "?")}), " +
                    $"its water renderer '{Path(renderer.transform, piece.transform)}' ({RendererLine(renderer)})";
                return true;
            }
            return false;
        }

        private static bool TryWaterByName(GameObject piece, out Material material, out string from)
        {
            material = null;
            from = null;
            foreach (var r in piece.GetComponentsInChildren<Renderer>(true))
            {
                var m = r.sharedMaterial;
                if (m == null)
                    continue;
                if (Has(r.name, "water") || Has(m.name, "water") || Has(ShaderName(m), "water"))
                {
                    if (Has(ShaderName(m), "clip") || Has(m.name, "clip"))
                        continue;
                    material = m;
                    from = $"BaseMoonpool renderer '{Path(r.transform, piece.transform)}' ({RendererLine(r)}): by its name (no BaseWaterPlane renderer)";
                    return true;
                }
            }
            return false;
        }

        // on our dome: no clip (the room's flood plane narrows it with the water level through _ClipedValue; 0 at the
        // middle of the room, where the doorway is), everything else as the game has it
        private static void AdjustWater(Material m)
        {
            if (m.HasProperty("_ClipedValue"))
                m.SetFloat("_ClipedValue", 0f);
        }

        // the Cyclops shield: a Cyclops in memory (one in the world, or the lightmapped prefab the game keeps), else the
        // Cyclops scene prefab asked of LightmappedPrefabs (the game loads it at the start; waited for at most 60 s)
        private static IEnumerator FindShield()
        {
            if (TryShield(out var material, out var from))
            {
                Found(Shield, material, from, AdjustEnergy);
                yield break;
            }
            var lightmapped = LightmappedPrefabs.main;
            if (lightmapped == null)
            {
                Fail(Shield, "no Cyclops in memory and no LightmappedPrefabs");
                yield break;
            }
            GameObject prefab = lightmapped.GetScenePrefab("Cyclops");
            if (prefab == null)
            {
                bool done = false;
                lightmapped.RequestScenePrefab("Cyclops", p => { prefab = p; done = true; });
                float until = Time.realtimeSinceStartup + 60f;
                while (!done && Time.realtimeSinceStartup < until)
                    yield return null;
            }
            if (prefab == null)
            {
                Fail(Shield, "the Cyclops prefab did not come (60 s)");
                yield break;
            }
            var sub = prefab.GetComponentInChildren<SubRoot>(true);
            if (sub == null || sub.shieldFX == null || sub.shieldFX.sharedMaterial == null)
            {
                Fail(Shield, $"the Cyclops prefab '{prefab.name}' has {(sub == null ? "no SubRoot" : sub.shieldFX == null ? "no shieldFX" : "no shield material")}");
                yield break;
            }
            Found(Shield, sub.shieldFX.sharedMaterial, ShieldLine(sub, prefab.transform, "the Cyclops scene prefab"), AdjustEnergy);
        }

        private static bool TryShield(out Material material, out string from)
        {
            material = null;
            from = null;
            foreach (var sub in Resources.FindObjectsOfTypeAll<SubRoot>())
            {
                if (sub == null || sub.isBase || sub.shieldFX == null || sub.shieldFX.sharedMaterial == null)
                    continue;
                material = sub.shieldFX.sharedMaterial;
                from = ShieldLine(sub, sub.transform.root, "a Cyclops in memory");
                return true;
            }
            return false;
        }

        private static string ShieldLine(SubRoot sub, Transform root, string what)
        {
            var fx = sub.shieldFX;
            var filter = fx.GetComponent<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;
            return $"{what} '{root.name}', SubRoot.shieldFX '{Path(fx.transform, root)}' ({RendererLine(fx)}; mesh '{(mesh != null ? mesh.name : "-")}' " +
                $"bounds {(mesh != null ? mesh.bounds.size.ToString("F1") : "-")} x scale {fx.transform.lossyScale.ToString("F2")}, readable {(mesh != null && mesh.isReadable)})";
        }

        private static IEnumerator FindPortal() => FindMaterial(Portal, PortalKey, true);

        private static IEnumerator FindMaterial(Source s, string key, bool energy)
        {
            AsyncOperationHandle<Material> op;
            try
            {
                op = AddressablesUtility.LoadAsync<Material>(key);
            }
            catch (Exception ex)
            {
                Fail(s, $"loading '{key}' threw: {ex.Message}");
                yield break;
            }
            yield return op;
            if (op.Status != AsyncOperationStatus.Succeeded || op.Result == null)
            {
                Fail(s, $"'{key}' did not load ({op.Status})");
                yield break;
            }
            Found(s, op.Result, $"'{key}' (Addressables)", energy ? AdjustEnergy : (Action<Material>)null);
        }

        // cyan, full strength, no impact flash; the colours keep their own brightness and alpha
        private static void AdjustEnergy(Material m)
        {
            if (m.HasProperty("_Intensity"))
                m.SetFloat("_Intensity", 1f);
            if (m.HasProperty("_ImpactIntensity"))
                m.SetFloat("_ImpactIntensity", 0f);
            foreach (var name in new[] { "_Color", "_TintColor", "_MainColor", "_GlowColor", "_EmissionColor", "_RimColor", "_FresnelColor" })
            {
                if (!m.HasProperty(name))
                    continue;
                var c = m.GetColor(name);
                float level = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                if (level <= 0.0001f)
                    continue;
                m.SetColor(name, new Color(Cyan.r * level, Cyan.g * level, Cyan.b * level, c.a));
            }
        }

        // ---------------------------------------------------------------- textures

        private static void ReadTextures(Source s)
        {
            var m = s.Material;
            var shader = m.shader;
            var names = new List<string>();
            var scales = new List<Vector2>();
            bool ownScroll = false;
            int count = shader != null ? shader.GetPropertyCount() : 0;
            for (int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                if (Has(name, "speed") || Has(name, "scroll"))
                    ownScroll = true;
                if (shader.GetPropertyType(i) != UnityEngine.Rendering.ShaderPropertyType.Texture || m.GetTexture(name) == null)
                    continue;
                names.Add(name);
                scales.Add(m.GetTextureScale(name));
            }
            s.Textures = names.ToArray();
            s.Scales = scales.ToArray();
            // only the energy materials are moved by the mod, and only along their main texture
            if ((s == Shield || s == Portal) && !ownScroll && m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)
            {
                s.Scroll = "_MainTex";
                s.ScrollBase = m.GetTextureOffset("_MainTex");
            }
        }

        private static void ApplyTiling(Source s)
        {
            if (s.Material == null)
                return;
            for (int i = 0; i < s.Textures.Length; i++)
                s.Material.SetTextureScale(s.Textures[i], s.Scales[i] * _tiling);
        }

        // ---------------------------------------------------------------- the log

        public static string LookName(MembraneLookChoice look) =>
            look == MembraneLookChoice.WaterSurface ? "Water surface" : look == MembraneLookChoice.EnergyMembrane ? "Energy membrane" : "Current";

        public static string StatusLine()
        {
            var sb = new StringBuilder($"membrane look '{LookName(_look)}' (version {Version}):");
            foreach (var s in Sources)
                sb.Append($" {s.Name} {s.State}{(s.Material != null ? $" '{s.Material.name}'" : "")};");
            return sb.ToString();
        }

        private static string ShaderName(Material m) => m != null && m.shader != null ? m.shader.name : "-";

        private static bool Has(string text, string part) => text != null && text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

        private static string Path(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var at = t; at != null && at != root; at = at.parent)
                parts.Add(at.name);
            parts.Reverse();
            return parts.Count == 0 ? t.name : string.Join("/", parts.ToArray());
        }

        private static string RendererLine(Renderer r)
        {
            var sb = new StringBuilder($"{r.GetType().Name}, layer {LayerMask.LayerToName(r.gameObject.layer)}, enabled {r.enabled}, active {r.gameObject.activeSelf}, materials");
            foreach (var m in r.sharedMaterials)
                sb.Append(m != null ? $" '{m.name}' ('{ShaderName(m)}', queue {m.renderQueue})" : " (none)");
            return sb.ToString();
        }

        // every renderer of a piece and every BaseWaterPlane in it (at most 60 renderers)
        private static string Inventory(GameObject piece)
        {
            var sb = new StringBuilder($"'{piece.name}'");
            var planes = piece.GetComponentsInChildren<BaseWaterPlane>(true);
            sb.Append($"; {planes.Length} BaseWaterPlane(s)");
            foreach (var p in planes)
                sb.Append($" '{Path(p.transform, piece.transform)}'");
            var renderers = piece.GetComponentsInChildren<Renderer>(true);
            sb.Append($"; {renderers.Length} renderer(s):");
            for (int i = 0; i < renderers.Length && i < 60; i++)
                sb.Append($"\n    '{Path(renderers[i].transform, piece.transform)}' {RendererLine(renderers[i])}");
            if (renderers.Length > 60)
                sb.Append($"\n    ... and {renderers.Length - 60} more");
            return sb.ToString();
        }

        // a material in full: shader, queue, tags, passes, keywords and every property with its value
        private static string Describe(Material m)
        {
            var shader = m.shader;
            var sb = new StringBuilder($"'{m.name}' shader '{ShaderName(m)}' (supported {(shader != null && shader.isSupported)}), queue {m.renderQueue}, " +
                $"RenderType '{m.GetTag("RenderType", false, "")}', passes {m.passCount}");
            for (int i = 0; i < m.passCount; i++)
                sb.Append(i == 0 ? " (" : ", ").Append(m.GetPassName(i)).Append(i == m.passCount - 1 ? ")" : "");
            sb.Append($", keywords [{string.Join(" ", m.shaderKeywords)}]; properties:");
            int count = shader != null ? shader.GetPropertyCount() : 0;
            for (int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                sb.Append(' ').Append(name).Append('=');
                switch (shader.GetPropertyType(i))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                        var c = m.GetColor(name);
                        sb.Append($"({c.r:0.###}, {c.g:0.###}, {c.b:0.###}, {c.a:0.###})");
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector:
                        sb.Append(m.GetVector(name).ToString("0.###"));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Texture:
                        var tex = m.GetTexture(name);
                        sb.Append(tex == null ? "none" : $"'{tex.name}' {tex.width}x{tex.height} {tex.dimension} scale {m.GetTextureScale(name).ToString("0.###")} offset {m.GetTextureOffset(name).ToString("0.###")}");
                        break;
                    default:
                        sb.Append(m.GetFloat(name).ToString("0.###"));
                        break;
                }
                sb.Append(';');
            }
            return sb.ToString();
        }
    }
}
#endif
