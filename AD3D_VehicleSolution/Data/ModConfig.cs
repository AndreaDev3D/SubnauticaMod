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
        public bool LightmapPilot { get; set; } = true;
    }
}
