#if SN
using mset;
using System.Linq;
using UnityEngine;

namespace AD3D_HabitatSolution.ModularBase
{
    // How bright the Habitat Module rooms are (stage 4: the stage 3 rooms were far too bright).
    //
    // What lights a module's room:
    //   - the ambient light and reflections: the base-interior sky (Marmoset) that every part and every piece of
    //     furniture inside uses (SkyApplier -> SubRoot.interiorSky). The modules get their OWN copy of the game's
    //     BaseInterior sky, so dimming it never touches a vanilla base;
    //   - the two point lights under the ceiling (ModulePrefab "Lights");
    //   - the glow of the kit's light strips (the emissive of the kit materials, which ModuleParts copied for the kit).
    // The two temporary options in Data/ModConfig.cs scale these, in % of the stage 3 values, live on every module.
    // A vanilla base near the player is measured once and written to the log, so the values can be set by the game's.
    public static class HabitatLighting
    {
        // stage 3: lights 1.1, range 4.5, colour (1, 0.94, 0.85); the sky as the game made it; glow as ApplySNShaders set it
        public const float StageThreeLight = 1.1f;
        public const float LightRange = 4.5f;
        // Art review (kit last pass): a lamp under each of the four fixtures instead of two under fixtures 0 and 2, the
        // module's total kept: the lit lamps share what two lamps at StageThreeLight x the room light gave (at 50 %:
        // 2 x 0.55 = four x 0.275), so the room is as bright on average and the ceiling and walls more even. A lamp
        // under an open roof quarter (or the hatch) is off and the others take its share.
        public const int LampsPerModule = 4;
        private const float LampsTotal = 2f;
        public static float LampIntensity(int lit) => StageThreeLight * RoomFactor * LampsTotal / Mathf.Max(1, lit);

        private static Sky _sky;
        private static float _skyMaster = 1f, _skyDiff = 1f, _skySpec = 1f;
        private static int _room = -1, _glow = -1;
        private static float[] _glowDay, _glowNight;
        private static float _nextProbe;
        private static bool _probed;
        private static int _probes;

        // Without power (stage 4 fix pass A2): the game's bases dim their interior sky through LightingController; the
        // modules' shared sky copy (shown only for the habitat the player is in) fades to this share of the room light
        // setting while that habitat's relays are offline: a dim emergency level, not black. The ceiling lights go out
        // (ModuleController.EverySecond).
        public const float EmergencyShare = 0.2f, PowerFadeSeconds = 2f;
        private static float _power = 1f;
        private static int _powerFrame = -1;

        public static float RoomFactor => (Plugin.ModConfig != null ? Plugin.ModConfig.HabitatRoomLight : 50) / 100f;
        public static float GlowFactor => (Plugin.ModConfig != null ? Plugin.ModConfig.HabitatStripGlow : 40) / 100f;

        // The modules' own base-interior sky: a copy of the game's, beside it under MarmoSkies (null: use the game's).
        public static Sky InteriorSky(Sky baseInterior)
        {
            if (baseInterior == null)
                return null;
            if (_sky == null)
            {
                try
                {
                    var copy = Object.Instantiate(baseInterior.gameObject, baseInterior.transform.parent);
                    copy.name = "HabitatInteriorSky";
                    _sky = copy.GetComponent<Sky>();
                    if (_sky == null)
                    {
                        Object.Destroy(copy);
                        return null;
                    }
                    _skyMaster = baseInterior.MasterIntensity;
                    _skyDiff = baseInterior.DiffIntensity;
                    _skySpec = baseInterior.SpecIntensity;
                    ModularBaseSystem.Log($"light: the modules' own interior sky made from '{baseInterior.name}' (master {_skyMaster:0.###}, " +
                        $"diffuse {_skyDiff:0.###}, specular {_skySpec:0.###}, camera exposure {baseInterior.CamExposure:0.###})");
                    ApplySky();
                }
                catch (System.Exception ex)
                {
                    ModularBaseSystem.WarnLimited("light.sky", "light: could not copy the base-interior sky: " + ex.Message);
                    _sky = null;
                }
            }
            return _sky;
        }

        // every frame (from a finished module's Update): a changed option is applied at once; the vanilla base probe
        public static void Tick()
        {
            int room = Plugin.ModConfig != null ? Plugin.ModConfig.HabitatRoomLight : 50;
            int glow = Plugin.ModConfig != null ? Plugin.ModConfig.HabitatStripGlow : 40;
            if (room != _room || glow != _glow)
            {
                bool first = _room < 0;
                _room = room;
                _glow = glow;
                ApplySky();
                ApplyGlow();
                foreach (var m in ModuleController.All)
                    if (m != null)
                        ApplyTo(m);
                ModularBaseSystem.Log($"light: room light {room} % ({LampsPerModule} lamps a module at {LampIntensity(LampsPerModule):0.###}, sky master {_skyMaster * RoomFactor:0.###}), " +
                    $"strip glow {glow} %{(first ? "" : " (changed in the options)")}");
            }
            // once a frame (Tick runs from every finished module): fade the sky towards the player's habitat's power
            if (_powerFrame != Time.frameCount)
            {
                _powerFrame = Time.frameCount;
                float target = PlayerHabitatPowered() ? 1f : EmergencyShare;
                if (!Mathf.Approximately(_power, target))
                {
                    bool was = _power > EmergencyShare + 0.001f && _power < 0.999f;
                    _power = Mathf.MoveTowards(_power, target, (1f - EmergencyShare) * Time.deltaTime / PowerFadeSeconds);
                    ApplySky();
                    if (!was)
                        ModularBaseSystem.Log($"light: the player's habitat is {(target < 1f ? $"without power: its interior sky fades to {EmergencyShare:P0} of the room light" : "powered again: its interior sky comes back")}");
                }
            }
            if (!_probed && _probes < 30 && Time.time >= _nextProbe)
            {
                // every 10 s for the first 5 minutes with a module loaded, until a vanilla base is found
                _nextProbe = Time.time + 10f;
                _probes++;
                Probe();
            }
        }

        // the module's ceiling lamps: warm, at the room light setting, the module's total shared by the lamps left on
        // (ModuleController.PlaceLights turns off the ones under no fixture)
        public static void ApplyTo(ModuleController m)
        {
            if (m == null || m.Lights == null)
                return;
            var lights = m.Lights.GetComponentsInChildren<Light>(true);
            int lit = 0;
            foreach (var light in lights)
                if (light.gameObject.activeSelf)
                    lit++;
            float intensity = LampIntensity(lit);
            foreach (var light in lights)
            {
                light.intensity = intensity;
                light.range = LightRange;
                light.color = Dims.LightColor;
            }
        }

        private static void ApplySky()
        {
            if (_sky == null)
                return;
            float f = RoomFactor * _power;
            _sky.MasterIntensity = _skyMaster * f;
            _sky.DiffIntensity = _skyDiff;
            _sky.SpecIntensity = _skySpec;
        }

        // the habitat the player is in has power (any of its finished modules' relays not offline; the habitat's power is
        // pooled, so they agree); outside a habitat the shared sky is not shown inside: counted as powered
        private static bool PlayerHabitatPowered()
        {
            var habitat = HabitatSystem.PlayerHabitat;
            if (habitat == null)
                return true;
            bool any = false;
            foreach (var m in habitat.Modules)
            {
                if (m == null || !m.IsFinished || m.Relay == null)
                    continue;
                any = true;
                if (m.Relay.GetPowerStatus() != PowerSystem.Status.Offline)
                    return true;
            }
            return !any;
        }

        // the kit materials' glow (MarmosetUBER _GlowStrength / _GlowStrengthNight), from the values they were loaded with
        private static void ApplyGlow()
        {
            var materials = ModuleParts.KitMaterials;
            if (materials.Count == 0)
                return;
            if (_glowDay == null || _glowDay.Length != materials.Count)
            {
                _glowDay = new float[materials.Count];
                _glowNight = new float[materials.Count];
                for (int i = 0; i < materials.Count; i++)
                {
                    var mat = materials[i];
                    _glowDay[i] = mat != null && mat.HasProperty("_GlowStrength") ? mat.GetFloat("_GlowStrength") : -1f;
                    _glowNight[i] = mat != null && mat.HasProperty("_GlowStrengthNight") ? mat.GetFloat("_GlowStrengthNight") : -1f;
                }
            }
            float f = GlowFactor;
            for (int i = 0; i < materials.Count; i++)
            {
                var mat = materials[i];
                if (mat == null)
                    continue;
                if (_glowDay[i] >= 0f)
                    mat.SetFloat("_GlowStrength", _glowDay[i] * f);
                if (_glowNight[i] >= 0f)
                    mat.SetFloat("_GlowStrengthNight", _glowNight[i] * f);
            }
        }

        // a vanilla base's interior light, written to the log once (the game's numbers live in its prefabs, not its code)
        private static void Probe()
        {
            var player = Player.main;
            if (player == null)
                return;
            var bases = Object.FindObjectsOfType<Base>();
            var nearest = bases.Where(b => b != null).OrderBy(b => (b.transform.position - player.transform.position).sqrMagnitude).FirstOrDefault();
            if (nearest == null)
                return;
            var sub = nearest.GetComponent<SubRoot>();
            if (sub == null)
                return;
            _probed = true;
            var sb = new System.Text.StringBuilder($"light: a vanilla base for comparison ('{nearest.name}'):");
            var sky = sub.interiorSky;
            if (sky != null)
                sb.Append($" interior sky '{sky.name}' master {sky.MasterIntensity:0.###}, diffuse {sky.DiffIntensity:0.###}, specular {sky.SpecIntensity:0.###}, camera exposure {sky.CamExposure:0.###};");
            var control = sub.lightControl;
            if (control != null)
            {
                if (control.skies != null)
                    foreach (var s in control.skies)
                        if (s != null)
                            sb.Append($" state skies '{(s.sky != null ? s.sky.name : "null")}' master {string.Join("/", s.masterIntensities.Select(v => v.ToString("0.##")).ToArray())}" +
                                $" diffuse {string.Join("/", s.diffIntensities.Select(v => v.ToString("0.##")).ToArray())};");
                int n = control.lights != null ? control.lights.Length : 0;
                sb.Append($" {n} state light(s)");
                if (n > 0)
                {
                    var l = control.lights.FirstOrDefault(x => x != null && x.light != null);
                    if (l != null)
                        sb.Append($", e.g. intensities {string.Join("/", l.intensities.Select(v => v.ToString("0.##")).ToArray())}");
                }
                sb.Append(";");
            }
            var lights = nearest.GetComponentsInChildren<Light>(true);
            sb.Append($" {lights.Length} Light component(s) in the base");
            foreach (var group in lights.GroupBy(l => $"{l.type} intensity {l.intensity:0.##} range {l.range:0.#} colour ({l.color.r:0.##}, {l.color.g:0.##}, {l.color.b:0.##})").Take(6))
                sb.Append($"; {group.Count()} x {group.Key}");
            ModularBaseSystem.Log(sb.ToString());
        }
    }
}
#endif
