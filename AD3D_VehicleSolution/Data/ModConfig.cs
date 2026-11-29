using Nautilus.Json;
using Nautilus.Options.Attributes;

namespace AD3D_VehicleSolution.Data
{
    [Menu(PluginInfo.PLUGIN_NAME + " Settings")]
    public class ModConfig : ConfigFile
    {
        [Toggle("Write Dugong diagnostics",
            Tooltip = "On the first Dugong spawned, writes its whole hierarchy, what was switched off and where the pilot ended up to Dugong_diagnostics.txt next to the mod's DLL.")]
        public bool WriteDiagnostics { get; set; } = false;

        [Toggle("Live dashboard",
            Tooltip = "The Dugong's cockpit screen shows its name, status, power, hull, depth and speed while you pilot it or are near it. Off: the printed screen.")]
        public bool LiveDashboard { get; set; } = true;

        [Toggle("Dugong lightmap (pilot)",
            Tooltip = "Puts Assets/Lightmap_Dugong.png on the Dugong's hull as the game shader's lightmap (baked shadowing of the sky's light). Applies at once to every Dugong. Does nothing without the file.")]
        public bool LightmapPilot { get; set; } = false;   // off by default: the first bakes show square artefacts in game (user, 2026-11-29)

        [Slider("Dugong hull shine", BelugaSettings.HullShineMin, BelugaSettings.MaxSpecInt, DefaultValue = BelugaSettings.HullShineDefault, Step = 0.05f, Format = "{0:F2}",
            Tooltip = "How strongly the Dugong's hull reflects (MarmosetUBER _SpecInt). Applies at once to every Dugong.")]
        public float HullShine { get; set; } = BelugaSettings.HullShineDefault;

        [Slider("Dugong hull gloss", BelugaSettings.HullGlossMin, BelugaSettings.MaxShininess, DefaultValue = BelugaSettings.HullGlossDefault, Step = 0.05f, Format = "{0:F2}",
            Tooltip = "How sharp the Dugong's highlights and reflections are (MarmosetUBER _Shininess). Applies at once to every Dugong.")]
        public float HullGloss { get; set; } = BelugaSettings.HullGlossDefault;

        [Slider("Dugong hands forward/back", -BelugaSettings.HandSliderRange, BelugaSettings.HandSliderRange, DefaultValue = 0f, Step = BelugaSettings.HandSliderStep, Format = "{0:F3}",
            Tooltip = "Moves both of the pilot's hands on the sticks, in metres: + forward, - back (the elbows rise as the hands move back). On top of the built-in hold. Applies at once to every Dugong.")]
        public float HandsForward { get; set; } = 0f;

        [Slider("Dugong hands up/down", -BelugaSettings.HandSliderRange, BelugaSettings.HandSliderRange, DefaultValue = 0f, Step = BelugaSettings.HandSliderStep, Format = "{0:F3}",
            Tooltip = "Moves both of the pilot's hands on the sticks, in metres: + up, - down. On top of the built-in hold. Applies at once to every Dugong.")]
        public float HandsUp { get; set; } = 0f;
    }
}
